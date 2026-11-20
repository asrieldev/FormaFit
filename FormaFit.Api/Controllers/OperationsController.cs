using System.Security.Claims;
using System.Text;
using FormaFit.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FormaFit.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public class OperationsController(GymDbContext db) : ControllerBase
{
    private int CurrentId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("my/notifications")]
    public async Task<IActionResult> Notifications([FromQuery] bool unreadOnly = false)
    {
        var query = db.MemberNotifications.AsNoTracking().Where(x => x.MemberId == CurrentId);
        if (unreadOnly) query = query.Where(x => x.ReadAt == null);
        return Ok(await query.OrderByDescending(x => x.CreatedAt).Take(100).Select(x => new
        {
            x.Id, x.Type, x.Title, x.Message, x.ActionUrl, x.CreatedAt, x.ReadAt
        }).ToListAsync());
    }

    [HttpPost("my/notifications/{id:int}/read")]
    public async Task<IActionResult> ReadNotification(int id)
    {
        var notification = await db.MemberNotifications.SingleOrDefaultAsync(x => x.Id == id && x.MemberId == CurrentId);
        if (notification is null) return NotFound();
        notification.ReadAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpGet("me/deletion-request")]
    public async Task<IActionResult> MyDeletionRequest() => Ok(await db.AccountDeletionRequests.AsNoTracking()
        .Where(x => x.MemberId == CurrentId).OrderByDescending(x => x.RequestedAt)
        .Select(x => new { x.Id, x.Reason, x.Status, x.RequestedAt, x.ResolvedAt, x.ResolutionNote })
        .FirstOrDefaultAsync());

    [HttpPost("me/deletion-request")]
    public async Task<IActionResult> RequestDeletion(AccountDeletionRequestDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length < 5)
            return BadRequest(new { message = "Please provide a short reason for the account-deletion request" });
        if (await db.AccountDeletionRequests.AnyAsync(x => x.MemberId == CurrentId && x.Status == DeletionRequestStatus.Pending))
            return Conflict(new { message = "An account-deletion request is already pending" });
        var item = new AccountDeletionRequest { MemberId = CurrentId, Reason = request.Reason.Trim() };
        db.AccountDeletionRequests.Add(item);
        db.MemberNotifications.Add(new MemberNotification
        {
            MemberId = CurrentId, Type = NotificationType.Account, Title = "Deletion request received",
            Message = "Your account remains active while the gym reviews your request. You can cancel the request before it is resolved.",
            ActionUrl = "/?page=account"
        });
        await db.SaveChangesAsync();
        return Ok(new { item.Id, message = "Account-deletion request submitted" });
    }

    [HttpDelete("me/deletion-request")]
    public async Task<IActionResult> CancelDeletionRequest()
    {
        var request = await db.AccountDeletionRequests.OrderByDescending(x => x.RequestedAt)
            .FirstOrDefaultAsync(x => x.MemberId == CurrentId && x.Status == DeletionRequestStatus.Pending);
        if (request is null) return NotFound(new { message = "No pending deletion request was found" });
        request.Status = DeletionRequestStatus.Cancelled;
        request.ResolvedAt = DateTime.UtcNow;
        request.ResolvedByMemberId = CurrentId;
        request.ResolutionNote = "Cancelled by member";
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Admin"), HttpGet("admin/members/{id:int}")]
    public async Task<IActionResult> MemberDetails(int id)
    {
        var member = await db.Members.AsNoTracking().Where(x => x.Id == id).Select(x => new
        {
            x.Id, x.FirstName, x.LastName, x.Email, x.Phone, x.JoinedOn, x.IsActive, x.Role,
            Memberships = x.Memberships.OrderByDescending(m => m.StartsOn).Select(m => new { m.Id, Plan = m.Plan.Name, m.StartsOn, m.EndsOn, m.Status }),
            Payments = x.Memberships.SelectMany(m => m.Payments).OrderByDescending(p => p.PaidAt).Select(p => new { p.Id, p.Amount, p.PaidAt, p.Method, p.Status }),
            Bookings = x.Bookings.OrderByDescending(b => b.BookedAt).Select(b => new { b.Id, Class = b.Session.GymClass.Name, b.Session.StartsAt, b.Status, b.CheckedInAt }),
            Visits = x.GymVisits.OrderByDescending(v => v.CheckedInAt).Select(v => new { v.Id, v.CheckedInAt, v.CheckedOutAt, v.Method })
        }).SingleOrDefaultAsync();
        return member is null ? NotFound() : Ok(member);
    }

    [Authorize(Roles = "Admin"), HttpGet("admin/deletion-requests")]
    public async Task<IActionResult> DeletionRequests([FromQuery] DeletionRequestStatus? status = null)
    {
        var query = db.AccountDeletionRequests.AsNoTracking();
        if (status is not null) query = query.Where(x => x.Status == status);
        return Ok(await query.OrderByDescending(x => x.RequestedAt).Take(200).Select(x => new
        {
            x.Id, x.MemberId, Member = x.Member.FirstName + " " + x.Member.LastName,
            x.Member.Email, x.Reason, x.Status, x.RequestedAt, x.ResolvedAt, x.ResolutionNote
        }).ToListAsync());
    }

    [Authorize(Roles = "Admin"), HttpPost("admin/deletion-requests/{id:int}/resolve")]
    public async Task<IActionResult> ResolveDeletionRequest(int id, ResolveDeletionRequestDto request)
    {
        var item = await db.AccountDeletionRequests.Include(x => x.Member).SingleOrDefaultAsync(x => x.Id == id);
        if (item is null) return NotFound();
        if (item.Status != DeletionRequestStatus.Pending) return Conflict(new { message = "The request is already resolved" });
        if (request.Approve && item.MemberId == CurrentId) return Conflict(new { message = "You cannot approve deletion of the administrator account you are using" });

        item.Status = request.Approve ? DeletionRequestStatus.Approved : DeletionRequestStatus.Rejected;
        item.ResolvedAt = DateTime.UtcNow;
        item.ResolvedByMemberId = CurrentId;
        item.ResolutionNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (request.Approve) await DeactivateMemberAccess(item.MemberId);
        else db.MemberNotifications.Add(new MemberNotification
        {
            MemberId = item.MemberId, Type = NotificationType.Account, Title = "Deletion request reviewed",
            Message = item.ResolutionNote ?? "Your account-deletion request was not approved. Contact the gym if you need more information.",
            ActionUrl = "/?page=account"
        });
        AddAudit("Resolve deletion request", nameof(AccountDeletionRequest), item.Id, $"Approved={request.Approve}; MemberId={item.MemberId}");
        await db.SaveChangesAsync();
        return Ok(new { message = request.Approve ? "Request approved and member access deactivated; business records were retained" : "Request rejected" });
    }

    [Authorize(Roles = "Admin"), HttpGet("admin/audit-logs")]
    public async Task<IActionResult> AuditLogs([FromQuery] string? entityType = null, [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
    {
        var query = db.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(entityType)) query = query.Where(x => x.EntityType == entityType);
        if (from is not null) query = query.Where(x => x.CreatedAt >= from.Value.ToUniversalTime());
        if (to is not null) query = query.Where(x => x.CreatedAt <= to.Value.ToUniversalTime());
        return Ok(await query.OrderByDescending(x => x.CreatedAt).Take(500).ToListAsync());
    }

    [Authorize(Roles = "Admin"), HttpPost("admin/bookings/{id:int}/cancel")]
    public async Task<IActionResult> CancelBooking(int id, AdministrativeReasonDto request)
    {
        var booking = await db.Bookings.Include(x => x.Session).SingleOrDefaultAsync(x => x.Id == id);
        if (booking is null) return NotFound();
        if (booking.Status == BookingStatus.Cancelled) return Conflict(new { message = "Booking is already cancelled" });
        if (booking.Session.StartsAt <= DateTime.UtcNow) return Conflict(new { message = "Past bookings cannot be cancelled" });
        booking.Status = BookingStatus.Cancelled;
        db.MemberNotifications.Add(new MemberNotification
        {
            MemberId = booking.MemberId, Type = NotificationType.Booking, Title = "Booking cancelled by the gym",
            Message = string.IsNullOrWhiteSpace(request.Reason) ? "The gym cancelled your reservation." : request.Reason.Trim(),
            ActionUrl = "/?page=account"
        });
        AddAudit("Cancel booking", nameof(Booking), booking.Id, request.Reason?.Trim() ?? "No reason supplied");
        await db.SaveChangesAsync();
        return Ok(new { message = "Booking cancelled and member notified" });
    }

    [Authorize(Roles = "Admin"), HttpPost("admin/sessions/{id:int}/cancel")]
    public async Task<IActionResult> CancelSession(int id, AdministrativeReasonDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Reason)) return BadRequest(new { message = "A cancellation reason is required" });
        var session = await db.ClassSessions.Include(x => x.GymClass).Include(x => x.Bookings).Include(x => x.WaitlistEntries)
            .SingleOrDefaultAsync(x => x.Id == id);
        if (session is null) return NotFound();
        if (session.Status == ClassSessionStatus.Cancelled) return Conflict(new { message = "Session is already cancelled" });
        if (session.StartsAt <= DateTime.UtcNow) return Conflict(new { message = "Past sessions cannot be cancelled" });

        session.Status = ClassSessionStatus.Cancelled;
        session.CancelledAt = DateTime.UtcNow;
        session.CancellationReason = request.Reason.Trim();
        foreach (var booking in session.Bookings.Where(x => x.Status == BookingStatus.Confirmed))
        {
            booking.Status = BookingStatus.Cancelled;
            db.MemberNotifications.Add(new MemberNotification
            {
                MemberId = booking.MemberId, Type = NotificationType.Session, Title = $"{session.GymClass.Name} cancelled",
                Message = $"{session.StartsAt:u}: {session.CancellationReason}", ActionUrl = "/?page=schedule"
            });
        }
        foreach (var entry in session.WaitlistEntries.Where(x => x.Status == WaitlistStatus.Waiting))
        {
            entry.Status = WaitlistStatus.Cancelled;
            entry.CancelledAt = DateTime.UtcNow;
        }
        AddAudit("Cancel session", nameof(ClassSession), session.Id, session.CancellationReason);
        await db.SaveChangesAsync();
        return Ok(new { message = "Session cancelled; reservations and waitlist entries were closed and members were notified" });
    }

    [Authorize(Roles = "Admin"), HttpGet("admin/reports/export.csv")]
    public async Task<IActionResult> ExportReport([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
    {
        var start = from?.ToUniversalTime() ?? DateTime.UtcNow.AddDays(-30);
        var end = to?.ToUniversalTime() ?? DateTime.UtcNow;
        if (start > end) return BadRequest(new { message = "The report start must be before the end" });
        var rows = await db.Payments.AsNoTracking().Where(x => x.PaidAt >= start && x.PaidAt <= end)
            .OrderByDescending(x => x.PaidAt).Select(x => new
            {
                x.Id, Member = x.Membership.Member.FirstName + " " + x.Membership.Member.LastName,
                Plan = x.Membership.Plan.Name, x.Amount, x.PaidAt, x.Method, x.Status
            }).ToListAsync();
        var csv = new StringBuilder("Payment ID,Member,Plan,Amount EUR,Recorded at UTC,Method,Status\r\n");
        foreach (var row in rows)
            csv.AppendLine(string.Join(',', row.Id, Csv(row.Member), Csv(row.Plan), row.Amount.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture), row.PaidAt.ToString("O"), row.Method, row.Status));
        AddAudit("Export payment report", "Report", $"{start:O}:{end:O}", $"Rows={rows.Count}");
        await db.SaveChangesAsync();
        return File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv", $"formafit-payments-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    private async Task DeactivateMemberAccess(int memberId)
    {
        var now = DateTime.UtcNow;
        var member = await db.Members.Include(x => x.Memberships).SingleAsync(x => x.Id == memberId);
        member.IsActive = false;
        foreach (var membership in member.Memberships.Where(x => x.Status is MembershipStatus.Active or MembershipStatus.Pending))
        {
            membership.Status = MembershipStatus.Cancelled; membership.AutoRenew = false;
            membership.CancelAtPeriodEnd = false; membership.CancellationRequestedAt ??= now; membership.CancelledAt ??= now;
        }
        foreach (var booking in await db.Bookings.Where(x => x.MemberId == memberId && x.Status == BookingStatus.Confirmed && x.Session.StartsAt > now).ToListAsync()) booking.Status = BookingStatus.Cancelled;
        foreach (var entry in await db.SessionWaitlistEntries.Where(x => x.MemberId == memberId && x.Status == WaitlistStatus.Waiting).ToListAsync()) { entry.Status = WaitlistStatus.Cancelled; entry.CancelledAt = now; }
        foreach (var appointment in await db.TrainerAppointments.Where(x => x.MemberId == memberId && x.Status == TrainerAppointmentStatus.Confirmed && x.StartsAt > now).ToListAsync()) appointment.Status = TrainerAppointmentStatus.Cancelled;
        foreach (var visit in await db.GymVisits.Where(x => x.MemberId == memberId && x.CheckedOutAt == null).ToListAsync()) visit.CheckedOutAt = now;
    }

    private void AddAudit(string action, string entityType, object entityId, string details) => db.AuditLogs.Add(new AuditLog
    {
        ActorMemberId = CurrentId, Action = action, EntityType = entityType,
        EntityId = Convert.ToString(entityId, System.Globalization.CultureInfo.InvariantCulture) ?? "", Details = details
    });

    private static string Csv(string value) => $"\"{value.Replace("\"", "\"\"")}\"";
}

public record AccountDeletionRequestDto(string Reason);
public record ResolveDeletionRequestDto(bool Approve, string? Note);
public record AdministrativeReasonDto(string? Reason);

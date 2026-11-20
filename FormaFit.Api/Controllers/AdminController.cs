using FormaFit.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using System.Security.Claims;

namespace FormaFit.Api.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Roles = "Admin")]
public class AdminController(GymDbContext db) : ControllerBase
{
    private int CurrentId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet("reports/summary")]
    public async Task<IActionResult> ReportSummary([FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
    {
        var start = from?.ToUniversalTime() ?? DateTime.UtcNow.AddDays(-30);
        var end = to?.ToUniversalTime() ?? DateTime.UtcNow;
        if (start > end) return BadRequest(new { message = "The report start must be before the end" });
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var revenue = await db.Payments.Where(x => x.Status == PaymentStatus.Paid && x.PaidAt >= start && x.PaidAt <= end).SumAsync(x => (decimal?)x.Amount) ?? 0;
        var popularClasses = await db.Bookings.Where(x => x.BookedAt >= start && x.BookedAt <= end && x.Status != BookingStatus.Cancelled)
            .GroupBy(x => x.Session.GymClass.Name).Select(group => new { Name = group.Key, Bookings = group.Count() })
            .OrderByDescending(x => x.Bookings).Take(5).ToListAsync();
        var planDistribution = await db.Memberships.Where(x => x.Status == MembershipStatus.Active && x.EndsOn >= today)
            .GroupBy(x => x.Plan.Name).Select(group => new { Name = group.Key, Members = group.Count() }).ToListAsync();
        return Ok(new
        {
            From = start, To = end, RecordedRevenue = revenue,
            ActiveMembers = await db.Members.CountAsync(x => x.IsActive),
            ActiveMemberships = await db.Memberships.CountAsync(x => x.Status == MembershipStatus.Active && x.EndsOn >= today),
            ExpiredMemberships = await db.Memberships.CountAsync(x => x.Status == MembershipStatus.Expired || x.EndsOn < today),
            Trainers = await db.Trainers.CountAsync(x => x.IsActive),
            UpcomingSessions = await db.ClassSessions.CountAsync(x => x.StartsAt > DateTime.UtcNow && x.Status == ClassSessionStatus.Scheduled),
            Attendance = await db.Bookings.CountAsync(x => x.Status == BookingStatus.CheckedIn && x.CheckedInAt >= start && x.CheckedInAt <= end),
            PopularClasses = popularClasses, PlanDistribution = planDistribution
        });
    }

    [HttpGet("memberships")]
    public async Task<IActionResult> Memberships() => Ok(await db.Memberships.AsNoTracking()
        .OrderByDescending(x => x.StartsOn).Take(300).Select(x => new
        {
            x.Id,
            x.MemberId,
            Member = x.Member.FirstName + " " + x.Member.LastName,
            x.PlanId,
            Plan = x.Plan.Name,
            x.Plan.Price,
            x.StartsOn,
            x.EndsOn,
            x.Status,
            x.AutoRenew,
            x.CancelAtPeriodEnd,
            x.CancellationRequestedAt,
            x.CancelledAt
        }).ToListAsync());

    [HttpGet("members")]
    public async Task<IActionResult> Members([FromQuery] string? search = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 10, 200);
        var query = db.Members.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.FirstName.Contains(term) ||
                                     x.LastName.Contains(term) ||
                                     x.Email.Contains(term));
        }

        return Ok(await query.OrderByDescending(x => x.JoinedOn).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(x => new
        {
            x.Id,
            x.FirstName,
            x.LastName,
            x.Email,
            x.Phone,
            x.JoinedOn,
            x.IsActive,
            x.Role
        }).ToListAsync());
    }

    [HttpPost("members")]
    public async Task<IActionResult> CreateMember(CreateMemberRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.FirstName) || string.IsNullOrWhiteSpace(request.LastName) ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.Email) ||
            string.IsNullOrWhiteSpace(request.TemporaryPassword) || request.TemporaryPassword.Length < 12)
            return BadRequest(new { message = "Valid name, email and a temporary password of at least 12 characters are required" });
        var email = request.Email.Trim().ToLowerInvariant();
        if (await db.Members.AnyAsync(x => x.Email == email)) return Conflict(new { message = "Email already registered" });
        var member = new Member { FirstName = request.FirstName.Trim(), LastName = request.LastName.Trim(), Email = email, Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim() };
        member.PasswordHash = new PasswordHasher<Member>().HashPassword(member, request.TemporaryPassword);
        db.Members.Add(member);
        await db.SaveChangesAsync();
        AddAudit("Create member", nameof(Member), member.Id, $"Email={member.Email}; Role=Member");
        db.MemberNotifications.Add(new MemberNotification { MemberId = member.Id, Type = NotificationType.Account, Title = "Account created by the gym", Message = "Sign in with the temporary password supplied by the gym, then change it in My Space.", ActionUrl = "/?page=account" });
        await db.SaveChangesAsync();
        return Created($"/api/admin/members/{member.Id}", new { member.Id });
    }

    [HttpPut("members/{id:int}")]
    public async Task<IActionResult> UpdateMember(int id, UpdateMemberRequest request)
    {
        var member = await db.Members.FindAsync(id);
        if (member is null) return NotFound();
        if (string.IsNullOrWhiteSpace(request.FirstName) ||
            string.IsNullOrWhiteSpace(request.LastName)) return BadRequest();

        if (member.Role == Role.Admin && (!request.IsActive || request.Role != Role.Admin) &&
            await db.Members.CountAsync(x => x.Role == Role.Admin && x.IsActive) <= 1)
            return Conflict(new { message = "The last active administrator cannot be deactivated or demoted" });
        if (request.Role == Role.Trainer && !await db.Trainers.AnyAsync(x => x.MemberId == id && x.IsActive))
            return Conflict(new { message = "Link an active trainer profile before assigning the Trainer role" });

        var before = $"Role={member.Role}; Active={member.IsActive}";
        member.FirstName = request.FirstName.Trim();
        member.LastName = request.LastName.Trim();
        member.Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
        member.IsActive = request.IsActive;
        member.Role = request.Role;
        AddAudit("Update member", nameof(Member), id, $"{before}; NewRole={member.Role}; NewActive={member.IsActive}");
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("members/{id:int}")]
    public async Task<IActionResult> DeactivateMember(int id)
    {
        if (id == CurrentId)
            return Conflict(new { message = "You cannot deactivate the administrator account you are using" });

        var member = await db.Members
            .Include(x => x.Memberships)
            .SingleOrDefaultAsync(x => x.Id == id);
        if (member is null) return NotFound();

        var now = DateTime.UtcNow;
        member.IsActive = false;

        foreach (var membership in member.Memberships.Where(x =>
                     x.Status is MembershipStatus.Active or MembershipStatus.Pending))
        {
            membership.Status = MembershipStatus.Cancelled;
            membership.AutoRenew = false;
            membership.CancelAtPeriodEnd = false;
            membership.CancellationRequestedAt ??= now;
            membership.CancelledAt ??= now;
        }

        var bookings = await db.Bookings
            .Where(x => x.MemberId == id && x.Status == BookingStatus.Confirmed && x.Session.StartsAt > now)
            .ToListAsync();
        foreach (var booking in bookings) booking.Status = BookingStatus.Cancelled;

        var waitlistEntries = await db.SessionWaitlistEntries
            .Where(x => x.MemberId == id && x.Status == WaitlistStatus.Waiting)
            .ToListAsync();
        foreach (var entry in waitlistEntries)
        {
            entry.Status = WaitlistStatus.Cancelled;
            entry.CancelledAt = now;
        }

        var appointments = await db.TrainerAppointments
            .Where(x => x.MemberId == id && x.Status == TrainerAppointmentStatus.Confirmed && x.StartsAt > now)
            .ToListAsync();
        foreach (var appointment in appointments) appointment.Status = TrainerAppointmentStatus.Cancelled;

        var trainer = await db.Trainers.SingleOrDefaultAsync(x => x.MemberId == id);
        if (trainer is not null)
        {
            trainer.IsActive = false;
            var trainerAppointments = await db.TrainerAppointments
                .Where(x => x.TrainerId == trainer.Id && x.Status == TrainerAppointmentStatus.Confirmed && x.StartsAt > now)
                .ToListAsync();
            foreach (var appointment in trainerAppointments) appointment.Status = TrainerAppointmentStatus.Cancelled;
        }

        var openVisits = await db.GymVisits.Where(x => x.MemberId == id && x.CheckedOutAt == null).ToListAsync();
        foreach (var visit in openVisits) visit.CheckedOutAt = now;

        AddAudit("Deactivate member", nameof(Member), id, "Access, active subscriptions and future reservations cancelled; history retained");
        await db.SaveChangesAsync();
        return Ok(new
        {
            message = "Member deactivated. Current access, future bookings and active subscriptions were cancelled; history was retained.",
            deactivated = true
        });
    }

    [HttpGet("plans")]
    public async Task<IActionResult> Plans() => Ok(await db.MembershipPlans.AsNoTracking()
        .OrderBy(x => x.Price).Select(x => new
        {
            x.Id, x.Name, x.Price, x.DurationDays, x.Description, x.IsAvailable
        }).ToListAsync());

    [HttpPost("plans")]
    public async Task<IActionResult> CreatePlan(CreatePlanRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Price <= 0 || request.DurationDays < 1)
            return BadRequest(new { message = "Valid plan name, price and duration are required" });
        if (await db.MembershipPlans.AnyAsync(x => x.Name == request.Name.Trim()))
            return Conflict(new { message = "A membership plan with this name already exists" });
        var plan = new MembershipPlan
        {
            Name = request.Name.Trim(), Price = request.Price, DurationDays = request.DurationDays,
            Description = request.Description?.Trim() ?? "", IsAvailable = true
        };
        db.MembershipPlans.Add(plan);
        await db.SaveChangesAsync();
        AddAudit("Create plan", nameof(MembershipPlan), plan.Id, $"Name={plan.Name}; Price={plan.Price}; DurationDays={plan.DurationDays}");
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(Plans), new { id = plan.Id }, new { plan.Id });
    }

    [HttpPut("plans/{id:int}")]
    public async Task<IActionResult> UpdatePlan(int id, UpdatePlanRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Price <= 0 || request.DurationDays < 1)
            return BadRequest();
        var plan = await db.MembershipPlans.FindAsync(id);
        if (plan is null) return NotFound();
        var oldPrice = plan.Price;
        plan.Name = request.Name.Trim();
        plan.Price = request.Price;
        plan.DurationDays = request.DurationDays;
        plan.Description = request.Description?.Trim() ?? "";
        plan.IsAvailable = request.IsAvailable;
        AddAudit("Update plan", nameof(MembershipPlan), id, $"OldPrice={oldPrice}; NewPrice={plan.Price}; Available={plan.IsAvailable}");
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("plans/{id:int}")]
    public async Task<IActionResult> RemovePlan(int id)
    {
        var plan = await db.MembershipPlans
            .Include(x => x.Memberships)
            .SingleOrDefaultAsync(x => x.Id == id);
        if (plan is null) return NotFound();

        if (plan.Memberships.Count == 0)
        {
            db.MembershipPlans.Remove(plan);
            AddAudit("Delete membership plan", nameof(MembershipPlan), id,
                $"Name={plan.Name}; No membership history existed");
            await db.SaveChangesAsync();
            return Ok(new
            {
                message = "Membership plan permanently deleted because it had no subscription history.",
                removed = true,
                archived = false
            });
        }

        plan.IsAvailable = false;
        AddAudit("Archive membership plan", nameof(MembershipPlan), id,
            $"Name={plan.Name}; MembershipsRetained={plan.Memberships.Count}");
        await db.SaveChangesAsync();
        return Ok(new
        {
            message = "Membership plan archived. Existing subscriptions and payment history were retained.",
            removed = false,
            archived = true
        });
    }

    [HttpGet("trainers")]
    public async Task<IActionResult> Trainers() => Ok(await db.Trainers.AsNoTracking()
        .OrderBy(x => x.FullName).Select(x => new
        {
            x.Id, x.FullName, x.Email, x.Specialty, x.HireDate, x.IsActive, x.MemberId
        }).ToListAsync());

    [HttpPut("trainers/{id:int}")]
    public async Task<IActionResult> UpdateTrainer(int id, UpdateTrainerRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.FullName) ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(request.Email))
            return BadRequest();
        if (request.MemberId is not null && !await db.Members.AnyAsync(x => x.Id == request.MemberId))
            return BadRequest(new { message = "Linked member does not exist" });
        if (await db.Trainers.AnyAsync(x => x.Id != id && x.Email == request.Email.Trim().ToLower()))
            return Conflict(new { message = "Trainer email already exists" });

        var trainer = await db.Trainers.FindAsync(id);
        if (trainer is null) return NotFound();
        trainer.FullName = request.FullName.Trim();
        trainer.Email = request.Email.Trim().ToLowerInvariant();
        trainer.Specialty = request.Specialty?.Trim() ?? "";
        trainer.IsActive = request.IsActive;
        trainer.MemberId = request.MemberId;
        AddAudit("Update trainer", nameof(Trainer), id, $"Active={trainer.IsActive}; MemberId={trainer.MemberId}");
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("trainers/{id:int}")]
    public async Task<IActionResult> DeleteTrainer(int id, [FromQuery] int? replacementTrainerId = null)
    {
        var trainer = await db.Trainers.FindAsync(id);
        if (trainer is null) return NotFound();
        if (replacementTrainerId == id)
            return BadRequest(new { message = "Choose a different replacement trainer" });

        var sessions = await db.ClassSessions.Where(x => x.TrainerId == id).ToListAsync();
        var appointments = await db.TrainerAppointments.Where(x => x.TrainerId == id).ToListAsync();
        Trainer? replacement = null;
        if (sessions.Count > 0 || appointments.Count > 0)
        {
            if (replacementTrainerId is null)
                return BadRequest(new
                {
                    message = "This trainer has linked sessions or appointments. Choose a replacement trainer before deleting."
                });
            replacement = await db.Trainers.SingleOrDefaultAsync(x =>
                x.Id == replacementTrainerId && x.IsActive);
            if (replacement is null)
                return BadRequest(new { message = "The replacement trainer must be active" });
            foreach (var session in sessions) session.TrainerId = replacement.Id;
            foreach (var appointment in appointments) appointment.TrainerId = replacement.Id;
        }

        db.Trainers.Remove(trainer);
        AddAudit("Delete trainer", nameof(Trainer), id,
            $"Name={trainer.FullName}; ReplacementId={replacement?.Id}; Sessions={sessions.Count}; Appointments={appointments.Count}");
        await db.SaveChangesAsync();
        return Ok(new
        {
            message = replacement is null
                ? $"{trainer.FullName} was permanently deleted."
                : $"{trainer.FullName} was deleted and linked records were reassigned to {replacement.FullName}.",
            removed = true,
            reassignedSessions = sessions.Count,
            reassignedAppointments = appointments.Count
        });
    }

    [HttpGet("classes")]
    public async Task<IActionResult> Classes() => Ok(await db.GymClasses.AsNoTracking()
        .OrderBy(x => x.Name).Select(x => new
        {
            x.Id, x.Name, x.Description, x.Level, x.DurationMinutes, x.IsActive
        }).ToListAsync());

    [HttpPost("classes")]
    public async Task<IActionResult> CreateClass(CreateClassRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.DurationMinutes < 1)
            return BadRequest(new { message = "Valid class name and duration are required" });
        if (await db.GymClasses.AnyAsync(x => x.Name == request.Name.Trim()))
            return Conflict(new { message = "A gym class with this name already exists" });
        var gymClass = new GymClass
        {
            Name = request.Name.Trim(), Description = request.Description?.Trim() ?? "",
            Level = request.Level, DurationMinutes = request.DurationMinutes, IsActive = true
        };
        db.GymClasses.Add(gymClass);
        await db.SaveChangesAsync();
        AddAudit("Create class", nameof(GymClass), gymClass.Id, $"Name={gymClass.Name}; Duration={gymClass.DurationMinutes}");
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(Classes), new { id = gymClass.Id }, new { gymClass.Id });
    }

    [HttpPut("memberships/{id:int}/status")]
    public async Task<IActionResult> UpdateMembershipStatus(int id, UpdateMembershipStatusRequest request)
    {
        var membership = await db.Memberships.FindAsync(id);
        if (membership is null) return NotFound();
        if (request.Status == MembershipStatus.Active &&
            !await db.Payments.AnyAsync(x => x.MembershipId == id && x.Status == PaymentStatus.Paid))
            return Conflict(new { message = "A paid payment record is required before activation" });
        membership.Status = request.Status;
        AddAudit("Update membership status", nameof(Membership), id, $"Status={request.Status}");
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("memberships/{id:int}")]
    public async Task<IActionResult> RemoveMembership(int id)
    {
        var membership = await db.Memberships
            .Include(x => x.Payments)
            .SingleOrDefaultAsync(x => x.Id == id);
        if (membership is null) return NotFound();

        if (membership.Payments.Count == 0)
        {
            db.Memberships.Remove(membership);
            AddAudit("Remove unpaid membership", nameof(Membership), id, "No payment history existed");
            await db.SaveChangesAsync();
            return Ok(new { message = "Unpaid membership removed.", removed = true, archived = false });
        }

        var now = DateTime.UtcNow;
        membership.Status = MembershipStatus.Cancelled;
        membership.AutoRenew = false;
        membership.CancelAtPeriodEnd = false;
        membership.CancellationRequestedAt ??= now;
        membership.CancelledAt ??= now;
        AddAudit("Archive paid membership", nameof(Membership), id, "Cancelled with payment history retained");
        await db.SaveChangesAsync();
        return Ok(new
        {
            message = "Membership cancelled and archived because payment history must be retained.",
            removed = false,
            archived = true
        });
    }

    [HttpPut("classes/{id:int}")]
    public async Task<IActionResult> UpdateClass(int id, UpdateClassRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.DurationMinutes < 1)
            return BadRequest();
        var gymClass = await db.GymClasses.FindAsync(id);
        if (gymClass is null) return NotFound();
        gymClass.Name = request.Name.Trim();
        gymClass.Description = request.Description?.Trim() ?? "";
        gymClass.Level = request.Level;
        gymClass.DurationMinutes = request.DurationMinutes;
        gymClass.IsActive = request.IsActive;
        AddAudit("Update class", nameof(GymClass), id, $"Active={gymClass.IsActive}; Duration={gymClass.DurationMinutes}");
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpDelete("classes/{id:int}")]
    public async Task<IActionResult> RemoveClass(int id)
    {
        var gymClass = await db.GymClasses
            .Include(x => x.Sessions)
            .SingleOrDefaultAsync(x => x.Id == id);
        if (gymClass is null) return NotFound();

        if (gymClass.Sessions.Count == 0)
        {
            db.GymClasses.Remove(gymClass);
            AddAudit("Delete class", nameof(GymClass), id, $"Name={gymClass.Name}; No session history existed");
            await db.SaveChangesAsync();
            return Ok(new { message = "Class permanently deleted because it had no session history.", removed = true, archived = false });
        }

        gymClass.IsActive = false;
        AddAudit("Archive class", nameof(GymClass), id,
            $"Name={gymClass.Name}; SessionsRetained={gymClass.Sessions.Count}");
        await db.SaveChangesAsync();
        return Ok(new
        {
            message = "Class archived. Existing session, booking and attendance history was retained.",
            removed = false,
            archived = true
        });
    }

    [HttpGet("sessions")]
    public async Task<IActionResult> Sessions() => Ok(await db.ClassSessions.AsNoTracking()
        .OrderByDescending(x => x.StartsAt).Take(300).Select(x => new
        {
            x.Id,
            x.GymClassId,
            Class = x.GymClass.Name,
            x.TrainerId,
            Trainer = x.Trainer.FullName,
            x.StartsAt,
            x.Capacity,
            x.Room,
            x.Status,
            x.CancelledAt,
            x.CancellationReason,
            Booked = x.Bookings.Count(b => b.Status != BookingStatus.Cancelled)
        }).ToListAsync());

    [HttpPut("sessions/{id:int}")]
    public async Task<IActionResult> UpdateSession(int id, UpdateSessionRequest request)
    {
        if (request.StartsAt <= DateTime.UtcNow || request.Capacity < 1 || string.IsNullOrWhiteSpace(request.Room))
            return BadRequest();
        if (!await db.GymClasses.AnyAsync(x => x.Id == request.GymClassId && x.IsActive) ||
            !await db.Trainers.AnyAsync(x => x.Id == request.TrainerId && x.IsActive))
            return BadRequest(new { message = "Active class and trainer are required" });
        var session = await db.ClassSessions.Include(x => x.Bookings).SingleOrDefaultAsync(x => x.Id == id);
        if (session is null) return NotFound();
        if (session.Status != ClassSessionStatus.Scheduled)
            return Conflict(new { message = "Only scheduled sessions can be rescheduled" });
        var activeBookings = session.Bookings.Count(x => x.Status != BookingStatus.Cancelled);
        if (request.Capacity < activeBookings)
            return Conflict(new { message = "Capacity cannot be lower than current bookings" });
        var duration = await db.GymClasses.Where(x => x.Id == request.GymClassId).Select(x => x.DurationMinutes).SingleAsync();
        var endsAt = request.StartsAt.AddMinutes(duration);
        var conflict = await db.ClassSessions.Where(x => x.Id != id && x.Status == ClassSessionStatus.Scheduled)
            .Where(x => x.TrainerId == request.TrainerId || x.Room == request.Room.Trim())
            .AnyAsync(x => request.StartsAt < x.StartsAt.AddMinutes(x.GymClass.DurationMinutes) && endsAt > x.StartsAt);
        if (conflict) return Conflict(new { message = "The trainer or room is already assigned during this time" });
        var oldStart = session.StartsAt;
        session.GymClassId = request.GymClassId;
        session.TrainerId = request.TrainerId;
        session.StartsAt = request.StartsAt;
        session.Capacity = request.Capacity;
        session.Room = request.Room.Trim();
        foreach (var booking in session.Bookings.Where(x => x.Status == BookingStatus.Confirmed))
            db.MemberNotifications.Add(new MemberNotification { MemberId = booking.MemberId, Type = NotificationType.Session, Title = "Class rescheduled", Message = $"Your class moved from {oldStart:u} to {session.StartsAt:u} in {session.Room}.", ActionUrl = "/?page=schedule" });
        AddAudit("Reschedule session", nameof(ClassSession), id, $"From={oldStart:O}; To={session.StartsAt:O}; Trainer={session.TrainerId}; Room={session.Room}");
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpGet("bookings")]
    public async Task<IActionResult> Bookings() => Ok(await db.Bookings.AsNoTracking()
        .OrderByDescending(x => x.BookedAt).Take(500).Select(x => new
        {
            x.Id,
            x.MemberId,
            Member = x.Member.FirstName + " " + x.Member.LastName,
            x.SessionId,
            Class = x.Session.GymClass.Name,
            x.Session.StartsAt,
            x.BookedAt,
            x.Status,
            x.CheckedInAt
        }).ToListAsync());

    [HttpGet("payments")]
    public async Task<IActionResult> Payments() => Ok(await db.Payments.AsNoTracking()
        .OrderByDescending(x => x.PaidAt).Take(500).Select(x => new
        {
            x.Id,
            x.MembershipId,
            Member = x.Membership.Member.FirstName + " " + x.Membership.Member.LastName,
            Plan = x.Membership.Plan.Name,
            x.Amount,
            x.PaidAt,
            x.Method,
            x.Status
        }).ToListAsync());

    [HttpPost("payments/{id:int}/refund")]
    public async Task<IActionResult> RefundPayment(int id)
    {
        var payment = await db.Payments.Include(x => x.Membership)
            .SingleOrDefaultAsync(x => x.Id == id);
        if (payment is null) return NotFound();
        if (payment.Status != PaymentStatus.Paid)
            return Conflict(new { message = "Only a paid record can be refunded" });
        payment.Status = PaymentStatus.Refunded;
        var otherPaid = await db.Payments.AnyAsync(x => x.MembershipId == payment.MembershipId &&
            x.Id != id && x.Status == PaymentStatus.Paid);
        if (!otherPaid && payment.Membership.Status is MembershipStatus.Active or MembershipStatus.Pending)
        {
            payment.Membership.Status = MembershipStatus.Cancelled;
            payment.Membership.CancelledAt = DateTime.UtcNow;
            payment.Membership.CancelAtPeriodEnd = false;
            payment.Membership.AutoRenew = false;
        }
        AddAudit("Record refund", nameof(Payment), id, $"MembershipId={payment.MembershipId}; Amount={payment.Amount}");
        await db.SaveChangesAsync();
        return Ok(new { message = "Administrative refund recorded; external processor settlement is not performed" });
    }

    private void AddAudit(string action, string entityType, object entityId, string details) => db.AuditLogs.Add(new AuditLog
    {
        ActorMemberId = CurrentId, Action = action, EntityType = entityType,
        EntityId = Convert.ToString(entityId, System.Globalization.CultureInfo.InvariantCulture) ?? "", Details = details
    });
}

public record UpdateMemberRequest(
    string FirstName, string LastName, string? Phone, bool IsActive, Role Role);
public record CreateMemberRequest(string FirstName, string LastName, string Email, string? Phone, string TemporaryPassword);
public record UpdatePlanRequest(
    string Name, decimal Price, int DurationDays, string? Description, bool IsAvailable);
public record UpdateTrainerRequest(
    string FullName, string Email, string? Specialty, bool IsActive, int? MemberId);
public record UpdateClassRequest(
    string Name, string? Description, ClassLevel Level, int DurationMinutes, bool IsActive);
public record UpdateSessionRequest(
    int GymClassId, int TrainerId, DateTime StartsAt, int Capacity, string Room);
public record CreatePlanRequest(string Name, decimal Price, int DurationDays, string? Description);
public record CreateClassRequest(string Name, string? Description, ClassLevel Level, int DurationMinutes);
public record UpdateMembershipStatusRequest(MembershipStatus Status);

using System.Security.Claims;
using FormaFit.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FormaFit.Api.Controllers;

[ApiController]
[Route("api/trainer")]
[Authorize(Roles = "Trainer,Admin")]
public class TrainerController(GymDbContext db) : ControllerBase
{
    private int CurrentMemberId => int.Parse(
        User.FindFirstValue(ClaimTypes.NameIdentifier)
        ?? throw new InvalidOperationException("Authenticated member ID is missing"));

    [HttpGet("profile")]
    public async Task<IActionResult> Profile()
    {
        var query = db.Trainers.AsNoTracking();
        if (!User.IsInRole("Admin"))
        {
            query = query.Where(x => x.MemberId == CurrentMemberId);
        }

        var trainer = await query.Select(x => new
        {
            x.Id,
            x.FullName,
            x.Email,
            x.Specialty,
            x.HireDate,
            x.IsActive,
            x.MemberId
        }).FirstOrDefaultAsync();
        return trainer is null ? NotFound() : Ok(trainer);
    }

    [HttpGet("sessions")]
    public async Task<IActionResult> Sessions()
    {
        var query = db.ClassSessions.AsNoTracking();
        if (!User.IsInRole("Admin"))
        {
            query = query.Where(x => x.Trainer.MemberId == CurrentMemberId);
        }

        return Ok(await query.OrderBy(x => x.StartsAt).Select(x => new
        {
            x.Id,
            Class = x.GymClass.Name,
            x.StartsAt,
            x.Capacity,
            x.Room,
            x.Status,
            Confirmed = x.Bookings.Count(b => b.Status == BookingStatus.Confirmed),
            CheckedIn = x.Bookings.Count(b => b.Status == BookingStatus.CheckedIn)
        }).ToListAsync());
    }

    [HttpGet("sessions/{sessionId:int}/attendance")]
    public async Task<IActionResult> Attendance(int sessionId)
    {
        var session = await db.ClassSessions.AsNoTracking()
            .Where(x => x.Id == sessionId)
            .Where(x => User.IsInRole("Admin") || x.Trainer.MemberId == CurrentMemberId)
            .Select(x => new
            {
                x.Id,
                Class = x.GymClass.Name,
                x.StartsAt,
                x.Room,
                Attendees = x.Bookings
                    .Where(b => b.Status != BookingStatus.Cancelled)
                    .OrderBy(b => b.Member.LastName)
                    .Select(b => new
                    {
                        BookingId = b.Id,
                        b.Member.FirstName,
                        b.Member.LastName,
                        b.Status,
                        b.CheckedInAt
                    })
            }).SingleOrDefaultAsync();

        return session is null ? NotFound() : Ok(session);
    }
}

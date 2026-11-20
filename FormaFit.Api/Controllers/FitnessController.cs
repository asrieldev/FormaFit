using System.Data;
using System.Security.Claims;
using FormaFit.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FormaFit.Api.Controllers;

[ApiController, Route("api"), Authorize]
public class FitnessController(GymDbContext db) : ControllerBase
{
    private int CurrentId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [AllowAnonymous, HttpGet("trainers/{trainerId:int}/availability")]
    public async Task<IActionResult> TrainerAvailability(int trainerId, [FromQuery] DateOnly date,
        [FromQuery] int durationMinutes = 60)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (date < today || date > today.AddDays(30) || durationMinutes is not (30 or 60 or 90))
            return BadRequest(new { message = "Choose a date within 30 days and a 30, 60 or 90 minute duration" });
        var trainer = await db.Trainers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == trainerId && x.IsActive);
        if (trainer is null) return NotFound();
        var rules = await db.TrainerAvailabilityRules.AsNoTracking().Where(x => x.TrainerId == trainerId &&
            x.IsActive && x.DayOfWeek == date.DayOfWeek).OrderBy(x => x.StartsAt).ToListAsync();
        var windows = rules.Count > 0
            ? rules.Select(x => new { Start = date.ToDateTime(x.StartsAt, DateTimeKind.Utc), End = date.ToDateTime(x.EndsAt, DateTimeKind.Utc) }).ToList()
            : [new { Start = date.ToDateTime(new TimeOnly(8, 0), DateTimeKind.Utc), End = date.ToDateTime(new TimeOnly(19, 0), DateTimeKind.Utc) }];
        var dayStart = windows.Min(x => x.Start); var dayEnd = windows.Max(x => x.End);
        var appointments = await db.TrainerAppointments.AsNoTracking().Where(x => x.TrainerId == trainerId &&
            x.Status == TrainerAppointmentStatus.Confirmed && x.StartsAt < dayEnd &&
            x.StartsAt.AddMinutes(x.DurationMinutes) > dayStart).Select(x => new { x.StartsAt, x.DurationMinutes }).ToListAsync();
        var classes = await db.ClassSessions.AsNoTracking().Where(x => x.TrainerId == trainerId &&
            x.StartsAt < dayEnd && x.StartsAt.AddMinutes(x.GymClass.DurationMinutes) > dayStart)
            .Select(x => new { x.StartsAt, x.GymClass.DurationMinutes }).ToListAsync();
        var timeOff = await db.TrainerTimeOffEntries.AsNoTracking().Where(x => x.TrainerId == trainerId &&
            x.StartsAt < dayEnd && x.EndsAt > dayStart).Select(x => new { x.StartsAt, x.EndsAt }).ToListAsync();
        var slots = windows.SelectMany(window => Enumerable.Range(0, Math.Max(0, (int)((window.End-window.Start).TotalMinutes/30)))
            .Select(i => window.Start.AddMinutes(i * 30)).Where(start => start.AddMinutes(durationMinutes) <= window.End))
            .Where(start => start > DateTime.UtcNow.AddMinutes(30))
            .Where(start => !appointments.Any(x => start < x.StartsAt.AddMinutes(x.DurationMinutes) &&
                                                   start.AddMinutes(durationMinutes) > x.StartsAt))
            .Where(start => !classes.Any(x => start < x.StartsAt.AddMinutes(x.DurationMinutes) &&
                                              start.AddMinutes(durationMinutes) > x.StartsAt))
            .Where(start => !timeOff.Any(x => start < x.EndsAt && start.AddMinutes(durationMinutes) > x.StartsAt))
            .Select(start => new { StartsAt = start, EndsAt = start.AddMinutes(durationMinutes) }).ToList();
        return Ok(new { trainer.Id, trainer.FullName, Date = date, DurationMinutes = durationMinutes, Slots = slots });
    }

    [Authorize(Roles = "Member"), HttpGet("my/workout-plans")]
    public async Task<IActionResult> WorkoutPlans()
        => Ok(await db.WorkoutPlans.AsNoTracking()
            .Where(x => x.MemberId == CurrentId)
            .OrderByDescending(x => x.IsActive).ThenByDescending(x => x.CreatedAt)
            .Select(x => new
            {
                x.Id, x.Title, x.Goal, x.StartsOn, x.EndsOn, x.IsActive,
                Exercises = x.Exercises.OrderBy(e => e.SortOrder).ThenBy(e => e.Id).Select(e => new
                {
                    e.Id, e.Name, e.Category, e.Sets, e.Reps, e.DurationMinutes, e.Notes, e.SortOrder
                }).ToList()
            }).ToListAsync());

    [Authorize(Roles = "Member"), HttpPost("my/workout-plans")]
    public async Task<IActionResult> CreateWorkoutPlan(CreateWorkoutPlanRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 120 ||
            string.IsNullOrWhiteSpace(request.Goal) || request.Goal.Trim().Length > 300 ||
            request.StartsOn == default || (request.EndsOn is not null && request.EndsOn < request.StartsOn))
            return BadRequest(new { message = "Enter a title, goal, valid start date and optional end date" });

        var plan = new WorkoutPlan
        {
            MemberId = CurrentId, Title = request.Title.Trim(), Goal = request.Goal.Trim(),
            StartsOn = request.StartsOn, EndsOn = request.EndsOn
        };
        db.WorkoutPlans.Add(plan);
        await db.SaveChangesAsync();
        return Ok(new { plan.Id, message = "Workout plan created" });
    }

    [Authorize(Roles = "Member"), HttpPut("my/workout-plans/{id:int}")]
    public async Task<IActionResult> UpdateWorkoutPlan(int id, UpdateWorkoutPlanRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 120 ||
            string.IsNullOrWhiteSpace(request.Goal) || request.Goal.Trim().Length > 300 ||
            request.StartsOn == default || (request.EndsOn is not null && request.EndsOn < request.StartsOn))
            return BadRequest(new { message = "Enter a title, goal and valid dates" });
        var plan = await db.WorkoutPlans.SingleOrDefaultAsync(x => x.Id == id && x.MemberId == CurrentId);
        if (plan is null) return NotFound();
        plan.Title = request.Title.Trim(); plan.Goal = request.Goal.Trim(); plan.StartsOn = request.StartsOn;
        plan.EndsOn = request.EndsOn; plan.IsActive = request.IsActive;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Member"), HttpDelete("my/workout-plans/{id:int}")]
    public async Task<IActionResult> ArchiveWorkoutPlan(int id)
    {
        var plan = await db.WorkoutPlans.SingleOrDefaultAsync(x => x.Id == id && x.MemberId == CurrentId);
        if (plan is null) return NotFound();
        plan.IsActive = false;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Member"), HttpPost("my/workout-plans/{planId:int}/exercises")]
    public async Task<IActionResult> AddExercise(int planId, UpsertExerciseRequest request)
    {
        if (!ValidExercise(request)) return BadRequest(new { message = "Enter a valid exercise and targets" });
        if (!await db.WorkoutPlans.AnyAsync(x => x.Id == planId && x.MemberId == CurrentId && x.IsActive))
            return NotFound();
        var exercise = new WorkoutExercise
        {
            WorkoutPlanId = planId, Name = request.Name.Trim(), Category = request.Category?.Trim() ?? "",
            Sets = request.Sets, Reps = request.Reps, DurationMinutes = request.DurationMinutes,
            Notes = request.Notes?.Trim() ?? "", SortOrder = request.SortOrder
        };
        db.WorkoutExercises.Add(exercise);
        await db.SaveChangesAsync();
        return Ok(new { exercise.Id, message = "Exercise added" });
    }

    [Authorize(Roles = "Member"), HttpPut("my/workout-plans/{planId:int}/exercises/{id:int}")]
    public async Task<IActionResult> UpdateExercise(int planId, int id, UpsertExerciseRequest request)
    {
        if (!ValidExercise(request)) return BadRequest(new { message = "Enter a valid exercise and targets" });
        var exercise = await db.WorkoutExercises.SingleOrDefaultAsync(x => x.Id == id &&
            x.WorkoutPlanId == planId && x.WorkoutPlan.MemberId == CurrentId);
        if (exercise is null) return NotFound();
        exercise.Name = request.Name.Trim(); exercise.Category = request.Category?.Trim() ?? "";
        exercise.Sets = request.Sets; exercise.Reps = request.Reps;
        exercise.DurationMinutes = request.DurationMinutes; exercise.Notes = request.Notes?.Trim() ?? "";
        exercise.SortOrder = request.SortOrder;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Member"), HttpDelete("my/workout-plans/{planId:int}/exercises/{id:int}")]
    public async Task<IActionResult> DeleteExercise(int planId, int id)
    {
        var exercise = await db.WorkoutExercises.SingleOrDefaultAsync(x => x.Id == id &&
            x.WorkoutPlanId == planId && x.WorkoutPlan.MemberId == CurrentId);
        if (exercise is null) return NotFound();
        db.WorkoutExercises.Remove(exercise);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Member"), HttpGet("my/workouts")]
    public async Task<IActionResult> Workouts()
        => Ok(await db.WorkoutLogs.AsNoTracking().Where(x => x.MemberId == CurrentId)
            .OrderByDescending(x => x.ScheduledFor ?? x.CreatedAt).Take(100)
            .Select(x => new
            {
                x.Id, x.WorkoutPlanId, Plan = x.WorkoutPlan == null ? null : x.WorkoutPlan.Title,
                x.Title, x.ScheduledFor, x.StartedAt, x.CompletedAt, x.Status, x.DurationMinutes,
                x.CaloriesBurned, x.PerceivedEffort, x.Notes,
                Exercises = x.Exercises.OrderBy(e => e.SortOrder).ThenBy(e => e.Id).Select(e => new
                {
                    e.Id, e.ExerciseName, e.SetsCompleted, e.RepsCompleted, e.WeightKg,
                    e.DistanceKm, e.DurationMinutes, e.Notes
                }).ToList()
            }).ToListAsync());

    [Authorize(Roles = "Member"), HttpPost("my/workouts")]
    public async Task<IActionResult> ScheduleWorkout(ScheduleWorkoutRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 120)
            return BadRequest(new { message = "Workout title is required" });
        if (request.ScheduledFor is not null && request.ScheduledFor < DateTime.UtcNow.AddMinutes(-5))
            return BadRequest(new { message = "Scheduled workout cannot be in the past" });
        if (request.WorkoutPlanId is not null && !await db.WorkoutPlans.AnyAsync(x =>
                x.Id == request.WorkoutPlanId && x.MemberId == CurrentId && x.IsActive))
            return BadRequest(new { message = "Workout plan is not available" });

        var workout = new WorkoutLog
        {
            MemberId = CurrentId, WorkoutPlanId = request.WorkoutPlanId,
            Title = request.Title.Trim(), ScheduledFor = request.ScheduledFor,
            Notes = request.Notes?.Trim() ?? ""
        };
        db.WorkoutLogs.Add(workout);
        await db.SaveChangesAsync();
        return Ok(new { workout.Id, message = "Workout scheduled" });
    }

    [Authorize(Roles = "Member"), HttpPost("my/workouts/{id:int}/start")]
    public async Task<IActionResult> StartWorkout(int id)
    {
        var workout = await db.WorkoutLogs.SingleOrDefaultAsync(x => x.Id == id && x.MemberId == CurrentId);
        if (workout is null) return NotFound();
        if (workout.Status != WorkoutStatus.Planned)
            return Conflict(new { message = "Only a planned workout can be started" });
        workout.Status = WorkoutStatus.InProgress;
        workout.StartedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(new { message = "Workout started", workout.StartedAt });
    }

    [Authorize(Roles = "Member"), HttpPost("my/workouts/{id:int}/complete")]
    public async Task<IActionResult> CompleteWorkout(int id, CompleteWorkoutRequest request)
    {
        if (request.DurationMinutes is < 1 or > 600 || request.CaloriesBurned is < 0 or > 10000 ||
            request.PerceivedEffort is < 1 or > 10 || request.Notes?.Length > 2000 ||
            request.Exercises.Count > 50 || request.Exercises.Any(x => !ValidCompletedExercise(x)))
            return BadRequest(new { message = "Enter valid workout metrics and exercise details" });
        var workout = await db.WorkoutLogs.Include(x => x.Exercises)
            .SingleOrDefaultAsync(x => x.Id == id && x.MemberId == CurrentId);
        if (workout is null) return NotFound();
        if (workout.Status is WorkoutStatus.Completed or WorkoutStatus.Cancelled)
            return Conflict(new { message = "Workout is already closed" });

        workout.Status = WorkoutStatus.Completed;
        workout.StartedAt ??= DateTime.UtcNow.AddMinutes(-request.DurationMinutes);
        workout.CompletedAt = DateTime.UtcNow;
        workout.DurationMinutes = request.DurationMinutes;
        workout.CaloriesBurned = request.CaloriesBurned;
        workout.PerceivedEffort = request.PerceivedEffort;
        workout.Notes = request.Notes?.Trim() ?? "";
        db.WorkoutExerciseLogs.RemoveRange(workout.Exercises);
        workout.Exercises = request.Exercises.Select((x, index) => new WorkoutExerciseLog
        {
            ExerciseName = x.ExerciseName.Trim(), SetsCompleted = x.SetsCompleted,
            RepsCompleted = x.RepsCompleted, WeightKg = x.WeightKg, DistanceKm = x.DistanceKm,
            DurationMinutes = x.DurationMinutes, Notes = x.Notes?.Trim() ?? "", SortOrder = index
        }).ToList();
        await db.SaveChangesAsync();
        return Ok(new { message = "Workout completed and added to your activity history" });
    }

    [Authorize(Roles = "Member"), HttpPost("my/workouts/{id:int}/cancel")]
    public async Task<IActionResult> CancelWorkout(int id)
    {
        var workout = await db.WorkoutLogs.SingleOrDefaultAsync(x => x.Id == id && x.MemberId == CurrentId);
        if (workout is null) return NotFound();
        if (workout.Status is WorkoutStatus.Completed or WorkoutStatus.Cancelled)
            return Conflict(new { message = "Workout is already closed" });
        workout.Status = WorkoutStatus.Cancelled;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Member"), HttpGet("my/activity-summary")]
    public async Task<IActionResult> ActivitySummary()
    {
        var since = DateTime.UtcNow.Date.AddDays(-29);
        var workouts = await db.WorkoutLogs.AsNoTracking().Where(x => x.MemberId == CurrentId &&
                x.Status == WorkoutStatus.Completed && x.CompletedAt >= since)
            .Select(x => new { Date = x.CompletedAt!.Value.Date, x.DurationMinutes, x.CaloriesBurned }).ToListAsync();
        var classes = await db.Bookings.AsNoTracking().Where(x => x.MemberId == CurrentId &&
                x.Status == BookingStatus.CheckedIn && x.CheckedInAt >= since)
            .Select(x => new { Date = x.CheckedInAt!.Value.Date, Minutes = x.Session.GymClass.DurationMinutes }).ToListAsync();
        var activeDates = workouts.Select(x => x.Date).Concat(classes.Select(x => x.Date)).Distinct().OrderByDescending(x => x).ToHashSet();
        var streak = 0; var cursor = DateTime.UtcNow.Date;
        if (!activeDates.Contains(cursor)) cursor = cursor.AddDays(-1);
        while (activeDates.Contains(cursor)) { streak++; cursor = cursor.AddDays(-1); }
        var lastSeven = Enumerable.Range(0, 7).Select(offset => DateTime.UtcNow.Date.AddDays(offset - 6))
            .Select(date => new
            {
                Date = date.ToString("yyyy-MM-dd"),
                Workouts = workouts.Count(x => x.Date == date),
                Classes = classes.Count(x => x.Date == date),
                Minutes = workouts.Where(x => x.Date == date).Sum(x => x.DurationMinutes) +
                          classes.Where(x => x.Date == date).Sum(x => x.Minutes),
                Calories = workouts.Where(x => x.Date == date).Sum(x => x.CaloriesBurned)
            }).ToList();
        return Ok(new
        {
            PeriodDays = 30, CompletedWorkouts = workouts.Count, AttendedClasses = classes.Count,
            ActiveDays = activeDates.Count, CurrentStreak = streak,
            TotalMinutes = workouts.Sum(x => x.DurationMinutes) + classes.Sum(x => x.Minutes),
            TotalCalories = workouts.Sum(x => x.CaloriesBurned), LastSevenDays = lastSeven
        });
    }

    [Authorize(Roles = "Member"), HttpGet("my/trainer-appointments")]
    public async Task<IActionResult> TrainerAppointments()
        => Ok(await db.TrainerAppointments.AsNoTracking().Where(x => x.MemberId == CurrentId)
            .OrderByDescending(x => x.StartsAt).Take(100)
            .Select(x => new { x.Id, x.TrainerId, Trainer = x.Trainer.FullName, x.StartsAt,
                x.DurationMinutes, x.Goal, x.Notes, x.Status }).ToListAsync());

    [Authorize(Roles = "Member"), HttpPost("my/trainer-appointments")]
    public async Task<IActionResult> BookTrainer(BookTrainerRequest request)
    {
        if (request.StartsAt <= DateTime.UtcNow.AddMinutes(30) || request.StartsAt > DateTime.UtcNow.AddDays(90) ||
            request.DurationMinutes is not (30 or 60 or 90) || string.IsNullOrWhiteSpace(request.Goal) ||
            request.Goal.Trim().Length > 200 || request.Notes?.Length > 1000)
            return BadRequest(new { message = "Choose a time 30 minutes to 90 days ahead and a 30, 60 or 90 minute appointment" });
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (!await db.Memberships.AnyAsync(x => x.MemberId == CurrentId && x.Status == MembershipStatus.Active &&
                x.StartsOn <= today && x.EndsOn >= today))
            return BadRequest(new { message = "Active membership required to book a trainer" });
        if (!await db.Trainers.AnyAsync(x => x.Id == request.TrainerId && x.IsActive))
            return BadRequest(new { message = "Trainer is not available" });

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var end = request.StartsAt.AddMinutes(request.DurationMinutes);
        var trainerConflict = await db.TrainerAppointments.AnyAsync(x => x.TrainerId == request.TrainerId &&
            x.Status == TrainerAppointmentStatus.Confirmed && x.StartsAt < end &&
            x.StartsAt.AddMinutes(x.DurationMinutes) > request.StartsAt);
        var memberConflict = await db.TrainerAppointments.AnyAsync(x => x.MemberId == CurrentId &&
            x.Status == TrainerAppointmentStatus.Confirmed && x.StartsAt < end &&
            x.StartsAt.AddMinutes(x.DurationMinutes) > request.StartsAt);
        var classConflict = await db.ClassSessions.AnyAsync(x => x.TrainerId == request.TrainerId &&
            x.StartsAt < end && x.StartsAt.AddMinutes(x.GymClass.DurationMinutes) > request.StartsAt);
        if (trainerConflict || memberConflict || classConflict)
            return Conflict(new { message = "That time overlaps an existing trainer or member booking" });

        var appointment = new TrainerAppointment
        {
            MemberId = CurrentId, TrainerId = request.TrainerId, StartsAt = request.StartsAt,
            DurationMinutes = request.DurationMinutes, Goal = request.Goal.Trim(), Notes = request.Notes?.Trim() ?? ""
        };
        db.TrainerAppointments.Add(appointment);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return Ok(new { appointment.Id, message = "Trainer appointment confirmed" });
    }

    [Authorize(Roles = "Member"), HttpPost("my/trainer-appointments/{id:int}/cancel")]
    public async Task<IActionResult> CancelTrainerAppointment(int id)
    {
        var appointment = await db.TrainerAppointments.SingleOrDefaultAsync(x => x.Id == id && x.MemberId == CurrentId);
        if (appointment is null) return NotFound();
        if (appointment.Status != TrainerAppointmentStatus.Confirmed || appointment.StartsAt <= DateTime.UtcNow)
            return Conflict(new { message = "Appointment cannot be cancelled" });
        appointment.Status = TrainerAppointmentStatus.Cancelled;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Trainer"), HttpGet("trainer/appointments")]
    public async Task<IActionResult> AssignedTrainerAppointments()
    {
        var trainerId = await db.Trainers.Where(x => x.MemberId == CurrentId).Select(x => (int?)x.Id).SingleOrDefaultAsync();
        if (trainerId is null) return NotFound(new { message = "Trainer profile is not linked to this account" });
        return Ok(await db.TrainerAppointments.AsNoTracking().Where(x => x.TrainerId == trainerId)
            .OrderBy(x => x.StartsAt).Select(x => new
            {
                x.Id, Member = x.Member.FirstName + " " + x.Member.LastName, x.Member.Email,
                x.StartsAt, x.DurationMinutes, x.Goal, x.Notes, x.Status
            }).ToListAsync());
    }

    [Authorize(Roles = "Trainer"), HttpPost("trainer/appointments/{id:int}/complete")]
    public async Task<IActionResult> CompleteTrainerAppointment(int id)
    {
        var appointment = await db.TrainerAppointments.SingleOrDefaultAsync(x => x.Id == id &&
            x.Trainer.MemberId == CurrentId);
        if (appointment is null) return NotFound();
        if (appointment.Status != TrainerAppointmentStatus.Confirmed)
            return Conflict(new { message = "Appointment is already closed" });
        appointment.Status = TrainerAppointmentStatus.Completed;
        await db.SaveChangesAsync();
        return NoContent();
    }

    [Authorize(Roles = "Trainer,Admin"), HttpGet("trainer/availability-rules")]
    public async Task<IActionResult> AvailabilityRules([FromQuery] int? trainerId = null)
    {
        var resolved = await ResolveTrainerIdAsync(trainerId);
        if (resolved is null) return NotFound(new { message = "Trainer profile was not found" });
        return Ok(await db.TrainerAvailabilityRules.AsNoTracking().Where(x => x.TrainerId == resolved)
            .OrderBy(x => x.DayOfWeek).ThenBy(x => x.StartsAt)
            .Select(x => new { x.Id, x.TrainerId, x.DayOfWeek, x.StartsAt, x.EndsAt, x.IsActive }).ToListAsync());
    }

    [Authorize(Roles = "Trainer,Admin"), HttpPost("trainer/availability-rules")]
    public async Task<IActionResult> AddAvailabilityRule(CreateAvailabilityRuleRequest request)
    {
        var trainerId = await ResolveTrainerIdAsync(request.TrainerId);
        if (trainerId is null) return NotFound(new { message = "Trainer profile was not found" });
        if (request.StartsAt >= request.EndsAt || request.EndsAt - request.StartsAt < TimeSpan.FromMinutes(30))
            return BadRequest(new { message = "Availability window must be at least 30 minutes" });
        if (await db.TrainerAvailabilityRules.AnyAsync(x => x.TrainerId == trainerId && x.DayOfWeek == request.DayOfWeek &&
                x.IsActive && x.StartsAt < request.EndsAt && x.EndsAt > request.StartsAt))
            return Conflict(new { message = "Availability window overlaps an existing window" });
        var rule = new TrainerAvailabilityRule { TrainerId = trainerId.Value, DayOfWeek = request.DayOfWeek,
            StartsAt = request.StartsAt, EndsAt = request.EndsAt };
        db.TrainerAvailabilityRules.Add(rule); await db.SaveChangesAsync();
        return Ok(new { rule.Id, message = "Trainer availability added" });
    }

    [Authorize(Roles = "Trainer,Admin"), HttpDelete("trainer/availability-rules/{id:int}")]
    public async Task<IActionResult> DeleteAvailabilityRule(int id)
    {
        var query = db.TrainerAvailabilityRules.Where(x => x.Id == id);
        if (!User.IsInRole("Admin")) query = query.Where(x => x.Trainer.MemberId == CurrentId);
        var rule = await query.SingleOrDefaultAsync(); if (rule is null) return NotFound();
        db.TrainerAvailabilityRules.Remove(rule); await db.SaveChangesAsync(); return NoContent();
    }

    [Authorize(Roles = "Trainer,Admin"), HttpGet("trainer/time-off")]
    public async Task<IActionResult> TimeOff([FromQuery] int? trainerId = null)
    {
        var resolved = await ResolveTrainerIdAsync(trainerId);
        if (resolved is null) return NotFound(new { message = "Trainer profile was not found" });
        return Ok(await db.TrainerTimeOffEntries.AsNoTracking().Where(x => x.TrainerId == resolved && x.EndsAt >= DateTime.UtcNow)
            .OrderBy(x => x.StartsAt).Select(x => new { x.Id, x.TrainerId, x.StartsAt, x.EndsAt, x.Reason }).ToListAsync());
    }

    [Authorize(Roles = "Trainer,Admin"), HttpPost("trainer/time-off")]
    public async Task<IActionResult> AddTimeOff(CreateTimeOffRequest request)
    {
        var trainerId = await ResolveTrainerIdAsync(request.TrainerId);
        if (trainerId is null) return NotFound(new { message = "Trainer profile was not found" });
        if (request.StartsAt < DateTime.UtcNow || request.EndsAt <= request.StartsAt || request.Reason?.Length > 200)
            return BadRequest(new { message = "Enter a valid future time-off period" });
        if (await db.TrainerTimeOffEntries.AnyAsync(x => x.TrainerId == trainerId && x.StartsAt < request.EndsAt && x.EndsAt > request.StartsAt))
            return Conflict(new { message = "Time off overlaps an existing period" });
        var item = new TrainerTimeOff { TrainerId = trainerId.Value, StartsAt = request.StartsAt,
            EndsAt = request.EndsAt, Reason = request.Reason?.Trim() ?? "" };
        db.TrainerTimeOffEntries.Add(item); await db.SaveChangesAsync();
        return Ok(new { item.Id, message = "Trainer time off added" });
    }

    [Authorize(Roles = "Trainer,Admin"), HttpDelete("trainer/time-off/{id:int}")]
    public async Task<IActionResult> DeleteTimeOff(int id)
    {
        var query = db.TrainerTimeOffEntries.Where(x => x.Id == id);
        if (!User.IsInRole("Admin")) query = query.Where(x => x.Trainer.MemberId == CurrentId);
        var item = await query.SingleOrDefaultAsync(); if (item is null) return NotFound();
        db.TrainerTimeOffEntries.Remove(item); await db.SaveChangesAsync(); return NoContent();
    }

    [Authorize(Roles = "Member"), HttpGet("my/goals")]
    public async Task<IActionResult> Goals()
        => Ok(await db.FitnessGoals.AsNoTracking().Where(x => x.MemberId == CurrentId)
            .OrderBy(x => x.Status).ThenBy(x => x.TargetDate).Select(x => new
            {
                x.Id, x.Title, x.Metric, x.StartValue, x.CurrentValue, x.TargetValue, x.Unit,
                x.TargetDate, x.Status, x.CreatedAt, x.CompletedAt
            }).ToListAsync());

    [Authorize(Roles = "Member"), HttpPost("my/goals")]
    public async Task<IActionResult> CreateGoal(CreateGoalRequest request)
    {
        if (!ValidGoal(request.Title, request.Metric, request.Unit, request.StartValue,
                request.CurrentValue, request.TargetValue, request.TargetDate))
            return BadRequest(new { message = "Enter a valid fitness goal, values, unit and target date" });
        var goal = new FitnessGoal
        {
            MemberId = CurrentId, Title = request.Title.Trim(), Metric = request.Metric.Trim(),
            StartValue = request.StartValue, CurrentValue = request.CurrentValue,
            TargetValue = request.TargetValue, Unit = request.Unit.Trim(), TargetDate = request.TargetDate
        };
        db.FitnessGoals.Add(goal); await db.SaveChangesAsync();
        return Ok(new { goal.Id, message = "Fitness goal created" });
    }

    [Authorize(Roles = "Member"), HttpPut("my/goals/{id:int}")]
    public async Task<IActionResult> UpdateGoal(int id, UpdateGoalRequest request)
    {
        var goal = await db.FitnessGoals.SingleOrDefaultAsync(x => x.Id == id && x.MemberId == CurrentId);
        if (goal is null) return NotFound();
        if (goal.Status != FitnessGoalStatus.Active) return Conflict(new { message = "Closed goal cannot be changed" });
        if (request.CurrentValue is < -1000000 or > 1000000 ||
            request.TargetDate is not null && request.TargetDate < DateOnly.FromDateTime(goal.CreatedAt))
            return BadRequest(new { message = "Enter valid progress and target date" });
        goal.CurrentValue = request.CurrentValue; goal.TargetDate = request.TargetDate;
        if (request.MarkAchieved)
        {
            goal.Status = FitnessGoalStatus.Achieved; goal.CompletedAt = DateTime.UtcNow;
        }
        await db.SaveChangesAsync(); return NoContent();
    }

    [Authorize(Roles = "Member"), HttpDelete("my/goals/{id:int}")]
    public async Task<IActionResult> CancelGoal(int id)
    {
        var goal = await db.FitnessGoals.SingleOrDefaultAsync(x => x.Id == id && x.MemberId == CurrentId);
        if (goal is null) return NotFound();
        if (goal.Status != FitnessGoalStatus.Active) return Conflict(new { message = "Goal is already closed" });
        goal.Status = FitnessGoalStatus.Cancelled; await db.SaveChangesAsync(); return NoContent();
    }

    [Authorize(Roles = "Member"), HttpGet("my/measurements")]
    public async Task<IActionResult> Measurements()
        => Ok(await db.BodyMeasurements.AsNoTracking().Where(x => x.MemberId == CurrentId)
            .OrderByDescending(x => x.RecordedAt).Take(200).Select(x => new
            {
                x.Id, x.RecordedAt, x.WeightKg, x.BodyFatPercent, x.WaistCm, x.ChestCm, x.HipsCm, x.Notes
            }).ToListAsync());

    [Authorize(Roles = "Member"), HttpPost("my/measurements")]
    public async Task<IActionResult> AddMeasurement(CreateMeasurementRequest request)
    {
        if (request.RecordedAt > DateTime.UtcNow.AddMinutes(5) || request.RecordedAt < DateTime.UtcNow.AddYears(-10) ||
            !ValidOptional(request.WeightKg, 20, 500) || !ValidOptional(request.BodyFatPercent, 1, 80) ||
            !ValidOptional(request.WaistCm, 20, 300) || !ValidOptional(request.ChestCm, 20, 300) ||
            !ValidOptional(request.HipsCm, 20, 300) || request.Notes?.Length > 500 ||
            new decimal?[] { request.WeightKg, request.BodyFatPercent, request.WaistCm, request.ChestCm, request.HipsCm }.All(x => x is null))
            return BadRequest(new { message = "Add at least one valid body measurement" });
        var measurement = new BodyMeasurement
        {
            MemberId = CurrentId, RecordedAt = request.RecordedAt, WeightKg = request.WeightKg,
            BodyFatPercent = request.BodyFatPercent, WaistCm = request.WaistCm,
            ChestCm = request.ChestCm, HipsCm = request.HipsCm, Notes = request.Notes?.Trim() ?? ""
        };
        db.BodyMeasurements.Add(measurement); await db.SaveChangesAsync();
        return Ok(new { measurement.Id, message = "Measurement recorded" });
    }

    [Authorize(Roles = "Member"), HttpDelete("my/measurements/{id:int}")]
    public async Task<IActionResult> DeleteMeasurement(int id)
    {
        var measurement = await db.BodyMeasurements.SingleOrDefaultAsync(x => x.Id == id && x.MemberId == CurrentId);
        if (measurement is null) return NotFound();
        db.BodyMeasurements.Remove(measurement); await db.SaveChangesAsync(); return NoContent();
    }

    private static bool ValidExercise(UpsertExerciseRequest x) =>
        !string.IsNullOrWhiteSpace(x.Name) && x.Name.Trim().Length <= 120 &&
        (x.Category?.Length ?? 0) <= 80 && x.Sets is >= 0 and <= 100 && x.Reps is >= 0 and <= 1000 &&
        x.DurationMinutes is >= 0 and <= 600 && x.SortOrder is >= 0 and <= 1000 &&
        (x.Notes?.Length ?? 0) <= 500 && (x.Sets > 0 || x.Reps > 0 || x.DurationMinutes > 0);

    private static bool ValidCompletedExercise(CompleteExerciseRequest x) =>
        !string.IsNullOrWhiteSpace(x.ExerciseName) && x.ExerciseName.Trim().Length <= 120 &&
        x.SetsCompleted is >= 0 and <= 100 && x.RepsCompleted is >= 0 and <= 10000 &&
        x.WeightKg is >= 0 and <= 2000 && x.DistanceKm is >= 0 and <= 1000 &&
        x.DurationMinutes is >= 0 and <= 600 && (x.Notes?.Length ?? 0) <= 500;

    private static bool ValidGoal(string title, string metric, string unit, decimal start,
        decimal current, decimal target, DateOnly? targetDate) =>
        !string.IsNullOrWhiteSpace(title) && title.Trim().Length <= 120 &&
        !string.IsNullOrWhiteSpace(metric) && metric.Trim().Length <= 40 &&
        !string.IsNullOrWhiteSpace(unit) && unit.Trim().Length <= 20 &&
        start is >= -1000000 and <= 1000000 && current is >= -1000000 and <= 1000000 &&
        target is >= -1000000 and <= 1000000 && target != start &&
        (targetDate is null || targetDate >= DateOnly.FromDateTime(DateTime.UtcNow));

    private static bool ValidOptional(decimal? value, decimal min, decimal max) =>
        value is null || value >= min && value <= max;

    private async Task<int?> ResolveTrainerIdAsync(int? requested)
    {
        if (User.IsInRole("Admin") && requested is not null)
            return await db.Trainers.Where(x => x.Id == requested).Select(x => (int?)x.Id).SingleOrDefaultAsync();
        return await db.Trainers.Where(x => x.MemberId == CurrentId).Select(x => (int?)x.Id).SingleOrDefaultAsync();
    }
}

public sealed record CreateWorkoutPlanRequest(string Title, string Goal, DateOnly StartsOn, DateOnly? EndsOn);
public sealed record UpdateWorkoutPlanRequest(string Title, string Goal, DateOnly StartsOn, DateOnly? EndsOn, bool IsActive);
public sealed record UpsertExerciseRequest(string Name, string? Category, int Sets, int Reps, int DurationMinutes, string? Notes, int SortOrder);
public sealed record ScheduleWorkoutRequest(string Title, int? WorkoutPlanId, DateTime? ScheduledFor, string? Notes);
public sealed record CompleteWorkoutRequest(int DurationMinutes, int CaloriesBurned, int PerceivedEffort, string? Notes, List<CompleteExerciseRequest> Exercises);
public sealed record CompleteExerciseRequest(string ExerciseName, int SetsCompleted, int RepsCompleted, decimal WeightKg, decimal DistanceKm, int DurationMinutes, string? Notes);
public sealed record BookTrainerRequest(int TrainerId, DateTime StartsAt, int DurationMinutes, string Goal, string? Notes);
public sealed record CreateGoalRequest(string Title, string Metric, decimal StartValue, decimal CurrentValue, decimal TargetValue, string Unit, DateOnly? TargetDate);
public sealed record UpdateGoalRequest(decimal CurrentValue, DateOnly? TargetDate, bool MarkAchieved);
public sealed record CreateMeasurementRequest(DateTime RecordedAt, decimal? WeightKg, decimal? BodyFatPercent, decimal? WaistCm, decimal? ChestCm, decimal? HipsCm, string? Notes);
public sealed record CreateAvailabilityRuleRequest(int? TrainerId, DayOfWeek DayOfWeek, TimeOnly StartsAt, TimeOnly EndsAt);
public sealed record CreateTimeOffRequest(int? TrainerId, DateTime StartsAt, DateTime EndsAt, string? Reason);

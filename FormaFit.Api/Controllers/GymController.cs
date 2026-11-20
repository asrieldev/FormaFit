using System.Security.Claims;
using FormaFit.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
namespace FormaFit.Api.Controllers;
[ApiController,Route("api")]
public class GymController(GymDbContext db,IWebHostEnvironment environment):ControllerBase {
 private int CurrentId=>int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
 [HttpGet("plans")]public async Task<IActionResult> Plans()=>Ok(await db.MembershipPlans.Where(x=>x.IsAvailable).Select(x=>new{x.Id,x.Name,x.Price,x.DurationDays,x.Description}).ToListAsync());
 [HttpGet("classes")]public async Task<IActionResult> Classes()=>Ok(await db.GymClasses.Where(x=>x.IsActive).Select(x=>new{x.Id,x.Name,x.Description,x.Level,x.DurationMinutes}).ToListAsync());
 [HttpGet("trainers")]public async Task<IActionResult> Trainers()=>Ok(await db.Trainers.Where(x=>x.IsActive).OrderBy(x=>x.FullName).Select(x=>new{x.Id,x.FullName,x.Specialty,UpcomingSessions=x.Sessions.Count(s=>s.StartsAt>DateTime.UtcNow&&s.Status==ClassSessionStatus.Scheduled)}).ToListAsync());
 [HttpGet("sessions")]
 public async Task<IActionResult> Sessions([FromQuery]string? search=null,[FromQuery]ClassLevel? level=null,[FromQuery]DateOnly? date=null,[FromQuery]int? trainerId=null)
 {
  var query=db.ClassSessions.Where(x=>x.StartsAt>DateTime.UtcNow&&x.Status==ClassSessionStatus.Scheduled&&x.GymClass.IsActive&&x.Trainer.IsActive);
  if(!string.IsNullOrWhiteSpace(search)){var term=search.Trim();query=query.Where(x=>x.GymClass.Name.Contains(term));}
  if(level.HasValue)query=query.Where(x=>x.GymClass.Level==level.Value);
  if(date.HasValue){var start=date.Value.ToDateTime(TimeOnly.MinValue,DateTimeKind.Utc);var end=start.AddDays(1);query=query.Where(x=>x.StartsAt>=start&&x.StartsAt<end);}
  if(trainerId.HasValue)query=query.Where(x=>x.TrainerId==trainerId.Value);
  return Ok(await query.OrderBy(x=>x.StartsAt).Select(x=>new{x.Id,x.StartsAt,x.Capacity,x.Room,x.Status,Class=x.GymClass.Name,Description=x.GymClass.Description,Level=x.GymClass.Level,DurationMinutes=x.GymClass.DurationMinutes,TrainerId=x.TrainerId,Trainer=x.Trainer.FullName,Booked=x.Bookings.Count(b=>b.Status!=BookingStatus.Cancelled),Waitlisted=x.WaitlistEntries.Count(w=>w.Status==WaitlistStatus.Waiting)}).ToListAsync());
 }
 [Authorize,HttpGet("me")]public async Task<IActionResult> Me()=>Ok(await db.Members.Where(x=>x.Id==CurrentId).Select(x=>new{x.Id,x.FirstName,x.LastName,x.Email,x.Phone,x.JoinedOn}).SingleAsync());
 [Authorize,HttpGet("my/memberships")]public async Task<IActionResult> MyMemberships(){await RefreshMembershipStatesAsync();return Ok(await db.Memberships.Where(x=>x.MemberId==CurrentId).OrderByDescending(x=>x.StartsOn).Select(x=>new{x.Id,x.PlanId,Plan=x.Plan.Name,x.StartsOn,x.EndsOn,x.Status,x.AutoRenew,x.CancelAtPeriodEnd,x.CancellationRequestedAt,x.CancelledAt}).ToListAsync());}
 [Authorize,HttpGet("my/bookings")]public async Task<IActionResult> MyBookings()=>Ok(await db.Bookings.Where(x=>x.MemberId==CurrentId).OrderByDescending(x=>x.BookedAt).Select(x=>new{x.Id,x.Status,x.Session.StartsAt,Class=x.Session.GymClass.Name,x.Session.Room}).ToListAsync());
 [Authorize,HttpGet("my/waitlist")]public async Task<IActionResult> MyWaitlist()=>Ok(await db.SessionWaitlistEntries.Where(x=>x.MemberId==CurrentId).OrderByDescending(x=>x.JoinedAt).Select(x=>new{x.Id,x.SessionId,x.Status,x.JoinedAt,x.PromotedAt,Class=x.Session.GymClass.Name,x.Session.StartsAt,Trainer=x.Session.Trainer.FullName,x.Session.Room,Position=x.Status==WaitlistStatus.Waiting?x.Session.WaitlistEntries.Count(w=>w.Status==WaitlistStatus.Waiting&&(w.JoinedAt<x.JoinedAt||(w.JoinedAt==x.JoinedAt&&w.Id<=x.Id))):0}).ToListAsync());
 [Authorize,HttpGet("my/payments")]public async Task<IActionResult> MyPayments()=>Ok(await db.Payments.Where(x=>x.Membership.MemberId==CurrentId).OrderByDescending(x=>x.PaidAt).Select(x=>new{x.Id,x.Amount,x.PaidAt,x.Method,x.Status,Plan=x.Membership.Plan.Name}).ToListAsync());
 [Authorize,HttpGet("my/attendance")]public async Task<IActionResult> MyAttendance()=>Ok(await db.Bookings.Where(x=>x.MemberId==CurrentId&&x.Status==BookingStatus.CheckedIn).OrderByDescending(x=>x.CheckedInAt).Select(x=>new{x.Id,x.Status,x.CheckedInAt,x.Session.StartsAt,Class=x.Session.GymClass.Name,Trainer=x.Session.Trainer.FullName,x.Session.Room}).ToListAsync());
 [Authorize,HttpGet("my/dashboard")]
 public async Task<IActionResult> MyDashboard()
 {
  await RefreshMembershipStatesAsync();
  var now=DateTime.UtcNow;var today=DateOnly.FromDateTime(now);
  var membership=await db.Memberships.Where(x=>x.MemberId==CurrentId).OrderByDescending(x=>x.StartsOn).Select(x=>new{x.Id,Plan=x.Plan.Name,x.Plan.Price,x.StartsOn,x.EndsOn,x.Status}).FirstOrDefaultAsync();
  var bookings=db.Bookings.Where(x=>x.MemberId==CurrentId);
  var next=await bookings.Where(x=>x.Status==BookingStatus.Confirmed&&x.Session.StartsAt>now).OrderBy(x=>x.Session.StartsAt).Select(x=>new{x.Id,Class=x.Session.GymClass.Name,x.Session.StartsAt,x.Session.Room,Trainer=x.Session.Trainer.FullName}).FirstOrDefaultAsync();
  var latestPayment=await db.Payments.Where(x=>x.Membership.MemberId==CurrentId).OrderByDescending(x=>x.PaidAt).Select(x=>new{x.Id,x.Amount,x.PaidAt,x.Method,x.Status,Plan=x.Membership.Plan.Name}).FirstOrDefaultAsync();
  var attendedDates=await bookings.Where(x=>x.Status==BookingStatus.CheckedIn&&x.CheckedInAt!=null).Select(x=>x.CheckedInAt!.Value.Date).ToListAsync();
  var recommended=await db.ClassSessions.Where(x=>x.Status==ClassSessionStatus.Scheduled&&x.StartsAt>now&&x.GymClass.IsActive&&x.Trainer.IsActive&&!x.Bookings.Any(b=>b.MemberId==CurrentId&&b.Status!=BookingStatus.Cancelled)&&x.Bookings.Count(b=>b.Status!=BookingStatus.Cancelled)<x.Capacity).OrderBy(x=>x.StartsAt).Take(3).Select(x=>new{x.Id,Class=x.GymClass.Name,x.StartsAt,x.Room,Trainer=x.Trainer.FullName,Remaining=x.Capacity-x.Bookings.Count(b=>b.Status!=BookingStatus.Cancelled)}).ToListAsync();
  var visits=attendedDates.Count;var visitsLast7=attendedDates.Count(x=>x>=now.Date.AddDays(-6));
  var badges=new List<string>();if(visits>=1)badges.Add("First visit");if(visits>=5)badges.Add("Five sessions");if(visitsLast7>=3)badges.Add("Active week");
  var notices=new List<string>();
  if(membership==null)notices.Add("Choose a membership plan to begin booking.");
  else if(membership.Status==MembershipStatus.Pending)notices.Add("Your membership is pending activation.");
  else if(membership.Status==MembershipStatus.Active&&membership.EndsOn>=today&&membership.EndsOn<=today.AddDays(7))notices.Add("Your membership expires within seven days.");
  if(next!=null&&next.StartsAt<=now.AddDays(1))notices.Add("You have a class within the next 24 hours.");
  return Ok(new{Membership=membership,DaysRemaining=membership?.Status==MembershipStatus.Active?Math.Max(0,membership.EndsOn.DayNumber-today.DayNumber):0,UpcomingBookings=await bookings.CountAsync(x=>x.Status==BookingStatus.Confirmed&&x.Session.StartsAt>now),CompletedSessions=visits,CancelledBookings=await bookings.CountAsync(x=>x.Status==BookingStatus.Cancelled),VisitsLast7Days=visitsLast7,NextSession=next,LatestPayment=latestPayment,RecommendedSessions=recommended,Badges=badges,Notices=notices});
 }
 [Authorize,HttpPut("me")]public async Task<IActionResult> UpdateMe(UpdateProfile req){if(string.IsNullOrWhiteSpace(req.FirstName)||string.IsNullOrWhiteSpace(req.LastName)||req.FirstName.Length>80||req.LastName.Length>80||req.Phone?.Length>30)return BadRequest(new{message="Valid first and last names are required"});var member=await db.Members.FindAsync(CurrentId);if(member==null)return NotFound();member.FirstName=req.FirstName.Trim();member.LastName=req.LastName.Trim();member.Phone=string.IsNullOrWhiteSpace(req.Phone)?null:req.Phone.Trim();await db.SaveChangesAsync();return NoContent();}
 [Authorize,HttpPost("me/change-password")]
 public async Task<IActionResult> ChangePassword(ChangePassword req)
 {
  if(string.IsNullOrEmpty(req.CurrentPassword)||string.IsNullOrEmpty(req.NewPassword)||req.NewPassword.Length<12)return BadRequest(new{message="Current password and a new password of 12+ characters are required"});
  if(req.CurrentPassword==req.NewPassword)return BadRequest(new{message="The new password must be different"});
  var member=await db.Members.FindAsync(CurrentId);if(member==null)return NotFound();
  var hasher=new Microsoft.AspNetCore.Identity.PasswordHasher<Member>();
  if(hasher.VerifyHashedPassword(member,member.PasswordHash,req.CurrentPassword)==Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed)return BadRequest(new{message="Current password is incorrect"});
  member.PasswordHash=hasher.HashPassword(member,req.NewPassword);await db.SaveChangesAsync();return NoContent();
 }
 [Authorize,HttpGet("me/export")]
 public async Task<IActionResult> ExportMyData()
 {
  var member=await db.Members.Where(x=>x.Id==CurrentId).Select(x=>new{x.Id,x.FirstName,x.LastName,x.Email,x.Phone,x.JoinedOn,x.IsActive}).SingleAsync();
  var memberships=await db.Memberships.Where(x=>x.MemberId==CurrentId).Select(x=>new{x.Id,Plan=x.Plan.Name,x.StartsOn,x.EndsOn,x.Status,x.AutoRenew,x.CancelAtPeriodEnd,x.CancellationRequestedAt,x.CancelledAt}).ToListAsync();
  var payments=await db.Payments.Where(x=>x.Membership.MemberId==CurrentId).Select(x=>new{x.Id,x.Amount,x.PaidAt,x.Method,x.Status,Plan=x.Membership.Plan.Name}).ToListAsync();
  var bookings=await db.Bookings.Where(x=>x.MemberId==CurrentId).Select(x=>new{x.Id,x.BookedAt,x.Status,x.CheckedInAt,Class=x.Session.GymClass.Name,x.Session.StartsAt,x.Session.Room,Trainer=x.Session.Trainer.FullName}).ToListAsync();
  var trainerAppointments=await db.TrainerAppointments.Where(x=>x.MemberId==CurrentId).Select(x=>new{x.Id,Trainer=x.Trainer.FullName,x.StartsAt,x.DurationMinutes,x.Goal,x.Notes,x.Status}).ToListAsync();
  var workoutPlans=await db.WorkoutPlans.Where(x=>x.MemberId==CurrentId).Select(x=>new{x.Id,x.Title,x.Goal,x.StartsOn,x.EndsOn,x.IsActive,Exercises=x.Exercises.Select(e=>new{e.Name,e.Category,e.Sets,e.Reps,e.DurationMinutes,e.Notes})}).ToListAsync();
  var workouts=await db.WorkoutLogs.Where(x=>x.MemberId==CurrentId).Select(x=>new{x.Id,x.Title,x.ScheduledFor,x.StartedAt,x.CompletedAt,x.Status,x.DurationMinutes,x.CaloriesBurned,x.PerceivedEffort,x.Notes,Exercises=x.Exercises.Select(e=>new{e.ExerciseName,e.SetsCompleted,e.RepsCompleted,e.WeightKg,e.DistanceKm,e.DurationMinutes,e.Notes})}).ToListAsync();
  var waitlist=await db.SessionWaitlistEntries.Where(x=>x.MemberId==CurrentId).Select(x=>new{x.Id,x.Status,x.JoinedAt,x.PromotedAt,x.CancelledAt,Class=x.Session.GymClass.Name,x.Session.StartsAt}).ToListAsync();
  var goals=await db.FitnessGoals.Where(x=>x.MemberId==CurrentId).Select(x=>new{x.Id,x.Title,x.Metric,x.StartValue,x.CurrentValue,x.TargetValue,x.Unit,x.TargetDate,x.Status,x.CreatedAt,x.CompletedAt}).ToListAsync();
  var measurements=await db.BodyMeasurements.Where(x=>x.MemberId==CurrentId).Select(x=>new{x.Id,x.RecordedAt,x.WeightKg,x.BodyFatPercent,x.WaistCm,x.ChestCm,x.HipsCm,x.Notes}).ToListAsync();
  return Ok(new{ExportedAt=DateTime.UtcNow,Member=member,Memberships=memberships,Payments=payments,Bookings=bookings,Waitlist=waitlist,TrainerAppointments=trainerAppointments,WorkoutPlans=workoutPlans,Workouts=workouts,Goals=goals,Measurements=measurements});
 }
 [Authorize,HttpPost("my/memberships")]
 public async Task<IActionResult> RequestMembership(RequestMembership req)
 {
  var plan=await db.MembershipPlans.SingleOrDefaultAsync(x=>x.Id==req.PlanId&&x.IsAvailable);
  if(plan==null)return BadRequest(new{message="Membership plan is not available"});
  var today=DateOnly.FromDateTime(DateTime.UtcNow);
  if(await db.Memberships.AnyAsync(x=>x.MemberId==CurrentId&&
      (x.Status==MembershipStatus.Pending||
       (x.Status==MembershipStatus.Active&&x.EndsOn>=today))))
   return Conflict(new{message="You already have an active or pending membership"});
  var membership=new Membership{MemberId=CurrentId,PlanId=plan.Id,StartsOn=today,
   EndsOn=today.AddDays(plan.DurationDays-1),Status=MembershipStatus.Pending};
  db.Memberships.Add(membership);
  db.MemberNotifications.Add(new MemberNotification{MemberId=CurrentId,Type=NotificationType.Membership,Title="Membership requested",Message=$"Your {plan.Name} request is waiting for payment confirmation.",ActionUrl="/?page=account"});
  await db.SaveChangesAsync();
  return Ok(new{membership.Id,message="Membership request submitted for administrator activation"});
 }
 [Authorize,HttpPost("my/memberships/{id:int}/simulate-payment")]
 public async Task<IActionResult> SimulateMembershipPayment(int id)
 {
  if(!environment.IsDevelopment())return NotFound();
  var membership=await db.Memberships.Include(x=>x.Plan).SingleOrDefaultAsync(x=>x.Id==id&&x.MemberId==CurrentId);
  if(membership==null)return NotFound();
  if(membership.Status!=MembershipStatus.Pending)return Conflict(new{message="Only pending memberships can use the demo checkout"});
  if(await db.Payments.AnyAsync(x=>x.MembershipId==id&&x.Status==PaymentStatus.Paid))return Conflict(new{message="Membership already has a paid record"});
  db.Payments.Add(new Payment{MembershipId=id,Amount=membership.Plan.Price,Method=PaymentMethod.Simulated,Status=PaymentStatus.Paid});
  var today=DateOnly.FromDateTime(DateTime.UtcNow);
  if(membership.StartsOn<=today)membership.Status=MembershipStatus.Active;
  db.MemberNotifications.Add(new MemberNotification{MemberId=CurrentId,Type=NotificationType.Membership,Title="Membership activated",Message=$"Your {membership.Plan.Name} membership is now {membership.Status.ToString().ToLowerInvariant()}.",ActionUrl="/?page=account"});
  await db.SaveChangesAsync();
  return Ok(new{message=membership.Status==MembershipStatus.Active?"Development demo payment recorded and membership activated; no real money was processed":"Development demo payment recorded; scheduled membership will activate on its start date"});
 }
 [Authorize,HttpPost("my/memberships/{id:int}/cancel")]
 public async Task<IActionResult> CancelMembership(int id,CancelMembershipRequest request)
 {
  await RefreshMembershipStatesAsync();
  var membership=await db.Memberships.SingleOrDefaultAsync(x=>x.Id==id&&x.MemberId==CurrentId);
  if(membership==null)return NotFound();
  if(membership.Status is MembershipStatus.Cancelled or MembershipStatus.Expired)return Conflict(new{message="Membership is already closed"});
  var now=DateTime.UtcNow;var today=DateOnly.FromDateTime(now);
  membership.CancellationRequestedAt=now;membership.AutoRenew=false;
  if(membership.Status==MembershipStatus.Pending||!request.AtPeriodEnd)
  {
   membership.Status=MembershipStatus.Cancelled;membership.CancelAtPeriodEnd=false;membership.CancelledAt=now;
   if(membership.StartsOn<=today)membership.EndsOn=today;
  }
  else membership.CancelAtPeriodEnd=true;
  db.MemberNotifications.Add(new MemberNotification{MemberId=CurrentId,Type=NotificationType.Membership,Title=membership.CancelAtPeriodEnd?"Cancellation scheduled":"Membership cancelled",Message=membership.CancelAtPeriodEnd?$"Your membership remains active until {membership.EndsOn:yyyy-MM-dd}.":"Your membership has been cancelled.",ActionUrl="/?page=account"});
  await db.SaveChangesAsync();
  return Ok(new{message=membership.CancelAtPeriodEnd?$"Membership will end on {membership.EndsOn:yyyy-MM-dd}":"Membership cancelled",membership.Status,membership.CancelAtPeriodEnd,membership.EndsOn});
 }
 [Authorize,HttpPost("my/memberships/{id:int}/resume")]
 public async Task<IActionResult> ResumeMembership(int id)
 {
  await RefreshMembershipStatesAsync();
  var membership=await db.Memberships.SingleOrDefaultAsync(x=>x.Id==id&&x.MemberId==CurrentId);
  if(membership==null)return NotFound();
  if(membership.Status!=MembershipStatus.Active||!membership.CancelAtPeriodEnd)return Conflict(new{message="Only an active membership scheduled to cancel can be resumed"});
  membership.CancelAtPeriodEnd=false;membership.CancellationRequestedAt=null;membership.AutoRenew=true;
  await db.SaveChangesAsync();return Ok(new{message="Membership resumed"});
 }
 [Authorize,HttpPost("my/memberships/{id:int}/change-plan")]
 public async Task<IActionResult> ChangeMembershipPlan(int id,ChangeMembershipPlanRequest request)
 {
  await RefreshMembershipStatesAsync();
  var current=await db.Memberships.SingleOrDefaultAsync(x=>x.Id==id&&x.MemberId==CurrentId&&x.Status==MembershipStatus.Active);
  if(current==null)return NotFound();
  var plan=await db.MembershipPlans.SingleOrDefaultAsync(x=>x.Id==request.PlanId&&x.IsAvailable);
  if(plan==null)return BadRequest(new{message="Membership plan is not available"});
  if(current.PlanId==plan.Id)return Conflict(new{message="You already use this plan"});
  if(await db.Memberships.AnyAsync(x=>x.MemberId==CurrentId&&x.Status==MembershipStatus.Pending))return Conflict(new{message="A membership change is already pending"});
  current.AutoRenew=false;current.CancelAtPeriodEnd=true;current.CancellationRequestedAt=DateTime.UtcNow;
  var starts=current.EndsOn.AddDays(1);var next=new Membership{MemberId=CurrentId,PlanId=plan.Id,StartsOn=starts,EndsOn=starts.AddDays(plan.DurationDays-1),Status=MembershipStatus.Pending,AutoRenew=true};
  db.Memberships.Add(next);await db.SaveChangesAsync();return Ok(new{next.Id,message=$"Plan change scheduled for {starts:yyyy-MM-dd}; payment is required before activation"});
 }
 [Authorize,HttpPost("sessions/{sessionId:int}/book")]
 public async Task<IActionResult> Book(int sessionId)
 {
  await RefreshMembershipStatesAsync();
  var today=DateOnly.FromDateTime(DateTime.UtcNow);
  await using var tx=await db.Database.BeginTransactionAsync();

  // Serialize capacity decisions for this session across all API instances.
  // The lock is released automatically when the transaction commits or rolls back.
  await using(var command=db.Database.GetDbConnection().CreateCommand())
  {
   command.Transaction=db.Database.CurrentTransaction!.GetDbTransaction();
   command.CommandText="""
    DECLARE @result int;
    EXEC @result = sys.sp_getapplock
      @Resource = @resource,
      @LockMode = 'Exclusive',
      @LockOwner = 'Transaction',
      @LockTimeout = 10000;
    SELECT @result;
    """;
   var parameter=command.CreateParameter();
   parameter.ParameterName="@resource";
   parameter.Value=$"FormaFit:SessionBooking:{sessionId}";
   command.Parameters.Add(parameter);
   var lockResult=Convert.ToInt32(await command.ExecuteScalarAsync());
   if(lockResult<0)return Conflict(new{message="Session booking is busy; please retry"});
  }

  var s=await db.ClassSessions.Include(x=>x.GymClass).Include(x=>x.Trainer)
   .FirstOrDefaultAsync(x=>x.Id==sessionId);
  if(s==null)return NotFound();
  if(s.Status!=ClassSessionStatus.Scheduled||!s.GymClass.IsActive||!s.Trainer.IsActive)return BadRequest(new{message="Session is not available"});
  if(s.StartsAt<=DateTime.UtcNow)return BadRequest(new{message="Session has started"});
  if(!await db.Memberships.AnyAsync(x=>x.MemberId==CurrentId&&x.Status==MembershipStatus.Active&&x.StartsOn<=today&&x.EndsOn>=today))return BadRequest(new{message="Active membership required"});
  if(await db.Bookings.AnyAsync(x=>x.MemberId==CurrentId&&x.SessionId==sessionId&&x.Status!=BookingStatus.Cancelled))return Conflict(new{message="Already booked"});
  if(await db.Bookings.CountAsync(x=>x.SessionId==sessionId&&x.Status!=BookingStatus.Cancelled)>=s.Capacity)return Conflict(new{message="Session is full"});
  var booking=await db.Bookings.SingleOrDefaultAsync(x=>x.MemberId==CurrentId&&x.SessionId==sessionId&&x.Status==BookingStatus.Cancelled);
  if(booking==null)db.Bookings.Add(new Booking{MemberId=CurrentId,SessionId=sessionId});
  else{booking.Status=BookingStatus.Confirmed;booking.BookedAt=DateTime.UtcNow;booking.CheckedInAt=null;}
  var waiting=await db.SessionWaitlistEntries.SingleOrDefaultAsync(x=>x.MemberId==CurrentId&&x.SessionId==sessionId&&x.Status==WaitlistStatus.Waiting);
  if(waiting!=null){waiting.Status=WaitlistStatus.Promoted;waiting.PromotedAt=DateTime.UtcNow;}
  db.MemberNotifications.Add(new MemberNotification{MemberId=CurrentId,Type=NotificationType.Booking,Title="Booking confirmed",Message=$"Your place for {s.GymClass.Name} on {s.StartsAt:u} is confirmed.",ActionUrl="/?page=account"});
  await db.SaveChangesAsync();
  await tx.CommitAsync();
  return Ok(new{message="Booking confirmed"});
 }
 [Authorize,HttpPost("bookings/{id:int}/cancel")]public async Task<IActionResult> Cancel(int id){await using var tx=await db.Database.BeginTransactionAsync();var b=await db.Bookings.Include(x=>x.Session).ThenInclude(x=>x.GymClass).SingleOrDefaultAsync(x=>x.Id==id&&x.MemberId==CurrentId);if(b==null)return NotFound();if(b.Status!=BookingStatus.Confirmed||b.Session.StartsAt<=DateTime.UtcNow)return BadRequest(new{message="Booking cannot be cancelled"});b.Status=BookingStatus.Cancelled;db.MemberNotifications.Add(new MemberNotification{MemberId=CurrentId,Type=NotificationType.Booking,Title="Booking cancelled",Message=$"Your reservation for {b.Session.GymClass.Name} was cancelled.",ActionUrl="/?page=schedule"});await db.SaveChangesAsync();await PromoteWaitlistAsync(b.SessionId);await db.SaveChangesAsync();await tx.CommitAsync();return Ok(new{message="Booking cancelled"});}
 [Authorize,HttpPost("sessions/{sessionId:int}/waitlist")]
 public async Task<IActionResult> JoinWaitlist(int sessionId)
 {
  await RefreshMembershipStatesAsync();var today=DateOnly.FromDateTime(DateTime.UtcNow);
  if(!await db.Memberships.AnyAsync(x=>x.MemberId==CurrentId&&x.Status==MembershipStatus.Active&&x.StartsOn<=today&&x.EndsOn>=today))return BadRequest(new{message="Active membership required"});
  var session=await db.ClassSessions.Include(x=>x.GymClass).Include(x=>x.Trainer).SingleOrDefaultAsync(x=>x.Id==sessionId);
  if(session==null||session.Status!=ClassSessionStatus.Scheduled||session.StartsAt<=DateTime.UtcNow||!session.GymClass.IsActive||!session.Trainer.IsActive)return BadRequest(new{message="Session is not available"});
  if(await db.Bookings.AnyAsync(x=>x.MemberId==CurrentId&&x.SessionId==sessionId&&x.Status!=BookingStatus.Cancelled))return Conflict(new{message="You already booked this session"});
  if(await db.Bookings.CountAsync(x=>x.SessionId==sessionId&&x.Status!=BookingStatus.Cancelled)<session.Capacity)return Conflict(new{message="A place is available; book the session directly"});
  var entry=await db.SessionWaitlistEntries.SingleOrDefaultAsync(x=>x.MemberId==CurrentId&&x.SessionId==sessionId);
  if(entry?.Status==WaitlistStatus.Waiting)return Conflict(new{message="You are already on the waitlist"});
  if(entry==null){entry=new SessionWaitlistEntry{MemberId=CurrentId,SessionId=sessionId};db.SessionWaitlistEntries.Add(entry);}else{entry.Status=WaitlistStatus.Waiting;entry.JoinedAt=DateTime.UtcNow;entry.PromotedAt=null;entry.CancelledAt=null;}
  await db.SaveChangesAsync();var position=await db.SessionWaitlistEntries.CountAsync(x=>x.SessionId==sessionId&&x.Status==WaitlistStatus.Waiting&&x.JoinedAt<=entry.JoinedAt);return Ok(new{entry.Id,position,message="Added to the class waitlist"});
 }
 [Authorize,HttpPost("waitlist/{id:int}/cancel")]
 public async Task<IActionResult> LeaveWaitlist(int id){var entry=await db.SessionWaitlistEntries.SingleOrDefaultAsync(x=>x.Id==id&&x.MemberId==CurrentId);if(entry==null)return NotFound();if(entry.Status!=WaitlistStatus.Waiting)return Conflict(new{message="Waitlist entry is already closed"});entry.Status=WaitlistStatus.Cancelled;entry.CancelledAt=DateTime.UtcNow;await db.SaveChangesAsync();return NoContent();}
 [Authorize(Roles="Admin"),HttpPost("memberships")]public async Task<IActionResult> AddMembership(CreateMembership req){var plan=await db.MembershipPlans.FindAsync(req.PlanId);if(plan==null||!plan.IsAvailable||!await db.Members.AnyAsync(x=>x.Id==req.MemberId))return BadRequest();if(req.StartsOn==default)return BadRequest();var m=new Membership{MemberId=req.MemberId,PlanId=req.PlanId,StartsOn=req.StartsOn,EndsOn=req.StartsOn.AddDays(plan.DurationDays-1),Status=MembershipStatus.Pending};db.Memberships.Add(m);await db.SaveChangesAsync();return Ok(new{m.Id});}
 [Authorize(Roles="Admin"),HttpPost("payments")]public async Task<IActionResult> RecordPayment(CreatePayment req){if(req.Amount<=0)return BadRequest();var m=await db.Memberships.Include(x=>x.Plan).SingleOrDefaultAsync(x=>x.Id==req.MembershipId);if(m==null||m.Status==MembershipStatus.Cancelled)return BadRequest();if(req.Amount!=m.Plan.Price)return BadRequest(new{message="Payment must match the plan price"});if(await db.Payments.AnyAsync(x=>x.MembershipId==m.Id&&x.Status==PaymentStatus.Paid))return Conflict(new{message="Already paid"});db.Payments.Add(new Payment{MembershipId=m.Id,Amount=req.Amount,Method=req.Method,Status=PaymentStatus.Paid});if(m.StartsOn<=DateOnly.FromDateTime(DateTime.UtcNow))m.Status=MembershipStatus.Active;await db.SaveChangesAsync();return Ok();}
 [Authorize(Roles="Admin"),HttpPost("trainers")]public async Task<IActionResult> AddTrainer(CreateTrainer req){if(string.IsNullOrWhiteSpace(req.FullName)||!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(req.Email))return BadRequest();var t=new Trainer{FullName=req.FullName,Email=req.Email,Specialty=req.Specialty,MemberId=req.MemberId};db.Trainers.Add(t);await db.SaveChangesAsync();return Ok(new{t.Id});}
 [Authorize(Roles="Admin"),HttpPost("sessions")]
 public async Task<IActionResult> AddSession(CreateSession req){if(req.Capacity<1||req.StartsAt<=DateTime.UtcNow||string.IsNullOrWhiteSpace(req.Room))return BadRequest(new{message="Future start, room and positive capacity are required"});var gymClass=await db.GymClasses.SingleOrDefaultAsync(x=>x.Id==req.GymClassId&&x.IsActive);if(gymClass==null||!await db.Trainers.AnyAsync(x=>x.Id==req.TrainerId&&x.IsActive))return BadRequest(new{message="Active class and trainer are required"});var end=req.StartsAt.AddMinutes(gymClass.DurationMinutes);var room=req.Room.Trim();if(await db.ClassSessions.Where(x=>x.Status==ClassSessionStatus.Scheduled&&(x.TrainerId==req.TrainerId||x.Room==room)).AnyAsync(x=>req.StartsAt<x.StartsAt.AddMinutes(x.GymClass.DurationMinutes)&&end>x.StartsAt))return Conflict(new{message="The trainer or room is already assigned during this time"});var s=new ClassSession{GymClassId=req.GymClassId,TrainerId=req.TrainerId,StartsAt=req.StartsAt,Capacity=req.Capacity,Room=room};db.ClassSessions.Add(s);await db.SaveChangesAsync();db.AuditLogs.Add(new AuditLog{ActorMemberId=CurrentId,Action="Create session",EntityType=nameof(ClassSession),EntityId=s.Id.ToString(),Details=$"StartsAt={s.StartsAt:O}; Trainer={s.TrainerId}; Room={s.Room}"});await db.SaveChangesAsync();return Ok(new{s.Id});}
 [Authorize(Roles="Trainer,Admin"),HttpPost("bookings/{id:int}/checkin")]
 public async Task<IActionResult> CheckIn(int id){var b=await db.Bookings.Include(x=>x.Session).ThenInclude(x=>x.Trainer).SingleOrDefaultAsync(x=>x.Id==id);if(b==null)return NotFound();if(User.IsInRole("Trainer")&&b.Session.Trainer.MemberId!=CurrentId)return Forbid();if(b.Session.Status!=ClassSessionStatus.Scheduled||b.Status!=BookingStatus.Confirmed)return BadRequest(new{message="Only confirmed bookings for scheduled sessions can be checked in"});var now=DateTime.UtcNow;if(now<b.Session.StartsAt.AddMinutes(-60)||now>b.Session.StartsAt.AddHours(4))return Conflict(new{message="Check-in opens 60 minutes before class and closes four hours after the start"});b.Status=BookingStatus.CheckedIn;b.CheckedInAt=now;db.MemberNotifications.Add(new MemberNotification{MemberId=b.MemberId,Type=NotificationType.Booking,Title="Attendance recorded",Message="Your class check-in was recorded.",ActionUrl="/?page=account"});await db.SaveChangesAsync();return Ok();}
 [Authorize(Roles="Admin"),HttpGet("admin/overview")]public async Task<IActionResult> Overview()=>Ok(new{members=await db.Members.CountAsync(),activeMemberships=await db.Memberships.CountAsync(x=>x.Status==MembershipStatus.Active&&x.EndsOn>=DateOnly.FromDateTime(DateTime.UtcNow)),sessions=await db.ClassSessions.CountAsync(),bookings=await db.Bookings.CountAsync(x=>x.Status!=BookingStatus.Cancelled)});

 private async Task RefreshMembershipStatesAsync()
 {
  var today=DateOnly.FromDateTime(DateTime.UtcNow);var now=DateTime.UtcNow;
  var memberships=await db.Memberships.Include(x=>x.Payments).Where(x=>x.MemberId==CurrentId&&(x.Status==MembershipStatus.Active||x.Status==MembershipStatus.Pending)).ToListAsync();
  var changed=false;
  foreach(var membership in memberships)
  {
   if(membership.Status==MembershipStatus.Active&&membership.EndsOn<today)
   {
    membership.Status=membership.CancelAtPeriodEnd?MembershipStatus.Cancelled:MembershipStatus.Expired;
    if(membership.CancelAtPeriodEnd)membership.CancelledAt??=now;
    changed=true;
   }
   else if(membership.Status==MembershipStatus.Pending&&membership.StartsOn<=today&&membership.Payments.Any(x=>x.Status==PaymentStatus.Paid))
   {
    membership.Status=MembershipStatus.Active;changed=true;
   }
  }
  if(changed)await db.SaveChangesAsync();
 }

 private async Task PromoteWaitlistAsync(int sessionId)
 {
  var session=await db.ClassSessions.FindAsync(sessionId);
  if(session==null||session.StartsAt<=DateTime.UtcNow)return;
  var active=await db.Bookings.CountAsync(x=>x.SessionId==sessionId&&x.Status!=BookingStatus.Cancelled);
  if(active>=session.Capacity)return;
  var next=await db.SessionWaitlistEntries.Where(x=>x.SessionId==sessionId&&x.Status==WaitlistStatus.Waiting).OrderBy(x=>x.JoinedAt).ThenBy(x=>x.Id).FirstOrDefaultAsync();
  if(next==null)return;
  var booking=await db.Bookings.SingleOrDefaultAsync(x=>x.MemberId==next.MemberId&&x.SessionId==sessionId);
  if(booking==null)db.Bookings.Add(new Booking{MemberId=next.MemberId,SessionId=sessionId});
  else{booking.Status=BookingStatus.Confirmed;booking.BookedAt=DateTime.UtcNow;booking.CheckedInAt=null;}
  next.Status=WaitlistStatus.Promoted;next.PromotedAt=DateTime.UtcNow;
 }
}
public record CreateMembership(int MemberId,int PlanId,DateOnly StartsOn);
public record CreatePayment(int MembershipId,decimal Amount,PaymentMethod Method);
public record CreateTrainer(string FullName,string Email,string Specialty,int? MemberId);
public record CreateSession(int GymClassId,int TrainerId,DateTime StartsAt,int Capacity,string Room);
public record UpdateProfile(string FirstName,string LastName,string? Phone);
public record RequestMembership(int PlanId);
public record ChangePassword(string CurrentPassword,string NewPassword);
public record CancelMembershipRequest(bool AtPeriodEnd=true);
public record ChangeMembershipPlanRequest(int PlanId);

using FormaFit.Api.Models;
using Microsoft.EntityFrameworkCore;
namespace FormaFit.Api;
public class GymDbContext(DbContextOptions<GymDbContext> options):DbContext(options) {
 public DbSet<Member> Members=>Set<Member>(); public DbSet<Membership> Memberships=>Set<Membership>(); public DbSet<MembershipPlan> MembershipPlans=>Set<MembershipPlan>(); public DbSet<Payment> Payments=>Set<Payment>(); public DbSet<Trainer> Trainers=>Set<Trainer>(); public DbSet<GymClass> GymClasses=>Set<GymClass>(); public DbSet<ClassSession> ClassSessions=>Set<ClassSession>(); public DbSet<Booking> Bookings=>Set<Booking>(); public DbSet<TrainerAppointment> TrainerAppointments=>Set<TrainerAppointment>(); public DbSet<WorkoutPlan> WorkoutPlans=>Set<WorkoutPlan>(); public DbSet<WorkoutExercise> WorkoutExercises=>Set<WorkoutExercise>(); public DbSet<WorkoutLog> WorkoutLogs=>Set<WorkoutLog>(); public DbSet<WorkoutExerciseLog> WorkoutExerciseLogs=>Set<WorkoutExerciseLog>(); public DbSet<SessionWaitlistEntry> SessionWaitlistEntries=>Set<SessionWaitlistEntry>(); public DbSet<FitnessGoal> FitnessGoals=>Set<FitnessGoal>(); public DbSet<BodyMeasurement> BodyMeasurements=>Set<BodyMeasurement>(); public DbSet<PasswordResetToken> PasswordResetTokens=>Set<PasswordResetToken>(); public DbSet<GymVisit> GymVisits=>Set<GymVisit>(); public DbSet<TrainerAvailabilityRule> TrainerAvailabilityRules=>Set<TrainerAvailabilityRule>(); public DbSet<TrainerTimeOff> TrainerTimeOffEntries=>Set<TrainerTimeOff>(); public DbSet<MemberNotification> MemberNotifications=>Set<MemberNotification>(); public DbSet<AccountDeletionRequest> AccountDeletionRequests=>Set<AccountDeletionRequest>(); public DbSet<AuditLog> AuditLogs=>Set<AuditLog>();
 protected override void OnModelCreating(ModelBuilder b){
 b.Entity<Member>().HasIndex(x=>x.Email).IsUnique(); b.Entity<Trainer>().HasIndex(x=>x.Email).IsUnique();
 b.Entity<MembershipPlan>().Property(x=>x.Price).HasPrecision(12,2); b.Entity<Payment>().Property(x=>x.Amount).HasPrecision(12,2);
 b.Entity<Membership>().HasOne(x=>x.Member).WithMany(x=>x.Memberships).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<Membership>().HasOne(x=>x.Plan).WithMany(x=>x.Memberships).HasForeignKey(x=>x.PlanId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<Payment>().HasOne(x=>x.Membership).WithMany(x=>x.Payments).HasForeignKey(x=>x.MembershipId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<ClassSession>().HasOne(x=>x.GymClass).WithMany(x=>x.Sessions).HasForeignKey(x=>x.GymClassId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<ClassSession>().HasOne(x=>x.Trainer).WithMany(x=>x.Sessions).HasForeignKey(x=>x.TrainerId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<Booking>().HasOne(x=>x.Member).WithMany(x=>x.Bookings).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<Booking>().HasOne(x=>x.Session).WithMany(x=>x.Bookings).HasForeignKey(x=>x.SessionId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<Booking>().HasIndex(x=>new{x.MemberId,x.SessionId});
 b.Entity<TrainerAppointment>().HasOne(x=>x.Member).WithMany(x=>x.TrainerAppointments).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<TrainerAppointment>().HasOne(x=>x.Trainer).WithMany(x=>x.Appointments).HasForeignKey(x=>x.TrainerId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<TrainerAppointment>().HasIndex(x=>new{x.TrainerId,x.StartsAt});
 b.Entity<TrainerAppointment>().HasIndex(x=>new{x.MemberId,x.StartsAt});
 b.Entity<WorkoutPlan>().HasOne(x=>x.Member).WithMany(x=>x.WorkoutPlans).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Cascade);
 b.Entity<WorkoutExercise>().HasOne(x=>x.WorkoutPlan).WithMany(x=>x.Exercises).HasForeignKey(x=>x.WorkoutPlanId).OnDelete(DeleteBehavior.Cascade);
 b.Entity<WorkoutLog>().HasOne(x=>x.Member).WithMany(x=>x.WorkoutLogs).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Cascade);
 b.Entity<WorkoutLog>().HasOne(x=>x.WorkoutPlan).WithMany(x=>x.WorkoutLogs).HasForeignKey(x=>x.WorkoutPlanId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<WorkoutExerciseLog>().HasOne(x=>x.WorkoutLog).WithMany(x=>x.Exercises).HasForeignKey(x=>x.WorkoutLogId).OnDelete(DeleteBehavior.Cascade);
 b.Entity<WorkoutExerciseLog>().Property(x=>x.WeightKg).HasPrecision(8,2);
 b.Entity<WorkoutExerciseLog>().Property(x=>x.DistanceKm).HasPrecision(8,2);
 b.Entity<SessionWaitlistEntry>().HasOne(x=>x.Member).WithMany(x=>x.WaitlistEntries).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<SessionWaitlistEntry>().HasOne(x=>x.Session).WithMany(x=>x.WaitlistEntries).HasForeignKey(x=>x.SessionId).OnDelete(DeleteBehavior.Restrict);
 b.Entity<SessionWaitlistEntry>().HasIndex(x=>new{x.MemberId,x.SessionId}).IsUnique();
 b.Entity<FitnessGoal>().HasOne(x=>x.Member).WithMany(x=>x.FitnessGoals).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Cascade);
 b.Entity<FitnessGoal>().Property(x=>x.StartValue).HasPrecision(10,2); b.Entity<FitnessGoal>().Property(x=>x.CurrentValue).HasPrecision(10,2); b.Entity<FitnessGoal>().Property(x=>x.TargetValue).HasPrecision(10,2);
 b.Entity<BodyMeasurement>().HasOne(x=>x.Member).WithMany(x=>x.BodyMeasurements).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Cascade);
 b.Entity<BodyMeasurement>().Property(x=>x.WeightKg).HasPrecision(6,2); b.Entity<BodyMeasurement>().Property(x=>x.BodyFatPercent).HasPrecision(5,2); b.Entity<BodyMeasurement>().Property(x=>x.WaistCm).HasPrecision(6,2); b.Entity<BodyMeasurement>().Property(x=>x.ChestCm).HasPrecision(6,2); b.Entity<BodyMeasurement>().Property(x=>x.HipsCm).HasPrecision(6,2);
 b.Entity<PasswordResetToken>().HasOne(x=>x.Member).WithMany(x=>x.PasswordResetTokens).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Cascade); b.Entity<PasswordResetToken>().HasIndex(x=>x.TokenHash).IsUnique();
 b.Entity<GymVisit>().HasOne(x=>x.Member).WithMany(x=>x.GymVisits).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Restrict); b.Entity<GymVisit>().HasIndex(x=>x.TokenId).IsUnique(); b.Entity<GymVisit>().HasIndex(x=>new{x.MemberId,x.CheckedOutAt});
 b.Entity<TrainerAvailabilityRule>().HasOne(x=>x.Trainer).WithMany(x=>x.AvailabilityRules).HasForeignKey(x=>x.TrainerId).OnDelete(DeleteBehavior.Cascade); b.Entity<TrainerAvailabilityRule>().HasIndex(x=>new{x.TrainerId,x.DayOfWeek,x.StartsAt}).IsUnique();
 b.Entity<TrainerTimeOff>().HasOne(x=>x.Trainer).WithMany(x=>x.TimeOff).HasForeignKey(x=>x.TrainerId).OnDelete(DeleteBehavior.Cascade); b.Entity<TrainerTimeOff>().HasIndex(x=>new{x.TrainerId,x.StartsAt});
 b.Entity<MemberNotification>().HasOne(x=>x.Member).WithMany(x=>x.Notifications).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Cascade); b.Entity<MemberNotification>().HasIndex(x=>new{x.MemberId,x.ReadAt,x.CreatedAt});
 b.Entity<AccountDeletionRequest>().HasOne(x=>x.Member).WithMany(x=>x.DeletionRequests).HasForeignKey(x=>x.MemberId).OnDelete(DeleteBehavior.Restrict); b.Entity<AccountDeletionRequest>().HasIndex(x=>new{x.MemberId,x.Status});
 b.Entity<AuditLog>().HasIndex(x=>x.CreatedAt); b.Entity<AuditLog>().HasIndex(x=>new{x.EntityType,x.EntityId});
 }
}

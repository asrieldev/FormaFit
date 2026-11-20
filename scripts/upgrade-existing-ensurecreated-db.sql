/*
  FormaFit one-time compatibility upgrade for an existing EnsureCreated database.
  New installations do not need this file: EnsureCreated builds the complete schema.
  This script is intentionally idempotent and never drops or rewrites existing data.
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF COL_LENGTH('Memberships', 'AutoRenew') IS NULL
    ALTER TABLE [Memberships] ADD [AutoRenew] bit NOT NULL CONSTRAINT [DF_Memberships_AutoRenew] DEFAULT 1;
IF COL_LENGTH('Memberships', 'CancelAtPeriodEnd') IS NULL
    ALTER TABLE [Memberships] ADD [CancelAtPeriodEnd] bit NOT NULL CONSTRAINT [DF_Memberships_CancelAtPeriodEnd] DEFAULT 0;
IF COL_LENGTH('Memberships', 'CancellationRequestedAt') IS NULL
    ALTER TABLE [Memberships] ADD [CancellationRequestedAt] datetime2 NULL;
IF COL_LENGTH('Memberships', 'CancelledAt') IS NULL
    ALTER TABLE [Memberships] ADD [CancelledAt] datetime2 NULL;

IF OBJECT_ID(N'[WorkoutPlans]', N'U') IS NULL
BEGIN
    CREATE TABLE [WorkoutPlans] (
        [Id] int NOT NULL IDENTITY,
        [MemberId] int NOT NULL,
        [Title] nvarchar(120) NOT NULL,
        [Goal] nvarchar(300) NOT NULL,
        [StartsOn] date NOT NULL,
        [EndsOn] date NULL,
        [IsActive] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_WorkoutPlans] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_WorkoutPlans_Members_MemberId] FOREIGN KEY ([MemberId]) REFERENCES [Members] ([Id]) ON DELETE CASCADE
    );
    CREATE INDEX [IX_WorkoutPlans_MemberId] ON [WorkoutPlans] ([MemberId]);
END;

IF OBJECT_ID(N'[WorkoutExercises]', N'U') IS NULL
BEGIN
    CREATE TABLE [WorkoutExercises] (
        [Id] int NOT NULL IDENTITY,
        [WorkoutPlanId] int NOT NULL,
        [Name] nvarchar(120) NOT NULL,
        [Category] nvarchar(80) NOT NULL,
        [Sets] int NOT NULL,
        [Reps] int NOT NULL,
        [DurationMinutes] int NOT NULL,
        [Notes] nvarchar(500) NOT NULL,
        [SortOrder] int NOT NULL,
        CONSTRAINT [PK_WorkoutExercises] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_WorkoutExercises_WorkoutPlans_WorkoutPlanId] FOREIGN KEY ([WorkoutPlanId]) REFERENCES [WorkoutPlans] ([Id]) ON DELETE CASCADE
    );
    CREATE INDEX [IX_WorkoutExercises_WorkoutPlanId] ON [WorkoutExercises] ([WorkoutPlanId]);
END;

IF OBJECT_ID(N'[WorkoutLogs]', N'U') IS NULL
BEGIN
    CREATE TABLE [WorkoutLogs] (
        [Id] int NOT NULL IDENTITY,
        [MemberId] int NOT NULL,
        [WorkoutPlanId] int NULL,
        [Title] nvarchar(120) NOT NULL,
        [ScheduledFor] datetime2 NULL,
        [StartedAt] datetime2 NULL,
        [CompletedAt] datetime2 NULL,
        [Status] int NOT NULL,
        [DurationMinutes] int NOT NULL,
        [CaloriesBurned] int NOT NULL,
        [PerceivedEffort] int NOT NULL,
        [Notes] nvarchar(2000) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_WorkoutLogs] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_WorkoutLogs_Members_MemberId] FOREIGN KEY ([MemberId]) REFERENCES [Members] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_WorkoutLogs_WorkoutPlans_WorkoutPlanId] FOREIGN KEY ([WorkoutPlanId]) REFERENCES [WorkoutPlans] ([Id])
    );
    CREATE INDEX [IX_WorkoutLogs_MemberId] ON [WorkoutLogs] ([MemberId]);
    CREATE INDEX [IX_WorkoutLogs_WorkoutPlanId] ON [WorkoutLogs] ([WorkoutPlanId]);
END;

IF OBJECT_ID(N'[WorkoutExerciseLogs]', N'U') IS NULL
BEGIN
    CREATE TABLE [WorkoutExerciseLogs] (
        [Id] int NOT NULL IDENTITY,
        [WorkoutLogId] int NOT NULL,
        [ExerciseName] nvarchar(120) NOT NULL,
        [SetsCompleted] int NOT NULL,
        [RepsCompleted] int NOT NULL,
        [WeightKg] decimal(8,2) NOT NULL,
        [DistanceKm] decimal(8,2) NOT NULL,
        [DurationMinutes] int NOT NULL,
        [Notes] nvarchar(500) NOT NULL,
        [SortOrder] int NOT NULL,
        CONSTRAINT [PK_WorkoutExerciseLogs] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_WorkoutExerciseLogs_WorkoutLogs_WorkoutLogId] FOREIGN KEY ([WorkoutLogId]) REFERENCES [WorkoutLogs] ([Id]) ON DELETE CASCADE
    );
    CREATE INDEX [IX_WorkoutExerciseLogs_WorkoutLogId] ON [WorkoutExerciseLogs] ([WorkoutLogId]);
END;

IF OBJECT_ID(N'[TrainerAppointments]', N'U') IS NULL
BEGIN
    CREATE TABLE [TrainerAppointments] (
        [Id] int NOT NULL IDENTITY,
        [MemberId] int NOT NULL,
        [TrainerId] int NOT NULL,
        [StartsAt] datetime2 NOT NULL,
        [DurationMinutes] int NOT NULL,
        [Goal] nvarchar(200) NOT NULL,
        [Notes] nvarchar(1000) NOT NULL,
        [Status] int NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_TrainerAppointments] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TrainerAppointments_Members_MemberId] FOREIGN KEY ([MemberId]) REFERENCES [Members] ([Id]),
        CONSTRAINT [FK_TrainerAppointments_Trainers_TrainerId] FOREIGN KEY ([TrainerId]) REFERENCES [Trainers] ([Id])
    );
    CREATE INDEX [IX_TrainerAppointments_MemberId_StartsAt] ON [TrainerAppointments] ([MemberId], [StartsAt]);
    CREATE INDEX [IX_TrainerAppointments_TrainerId_StartsAt] ON [TrainerAppointments] ([TrainerId], [StartsAt]);
END;

IF OBJECT_ID(N'[SessionWaitlistEntries]', N'U') IS NULL
BEGIN
    CREATE TABLE [SessionWaitlistEntries] (
        [Id] int NOT NULL IDENTITY,
        [MemberId] int NOT NULL,
        [SessionId] int NOT NULL,
        [JoinedAt] datetime2 NOT NULL,
        [Status] int NOT NULL,
        [PromotedAt] datetime2 NULL,
        [CancelledAt] datetime2 NULL,
        CONSTRAINT [PK_SessionWaitlistEntries] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SessionWaitlistEntries_Members_MemberId] FOREIGN KEY ([MemberId]) REFERENCES [Members] ([Id]),
        CONSTRAINT [FK_SessionWaitlistEntries_ClassSessions_SessionId] FOREIGN KEY ([SessionId]) REFERENCES [ClassSessions] ([Id])
    );
    CREATE UNIQUE INDEX [IX_SessionWaitlistEntries_MemberId_SessionId] ON [SessionWaitlistEntries] ([MemberId], [SessionId]);
    CREATE INDEX [IX_SessionWaitlistEntries_SessionId] ON [SessionWaitlistEntries] ([SessionId]);
END;

IF OBJECT_ID(N'[FitnessGoals]', N'U') IS NULL
BEGIN
    CREATE TABLE [FitnessGoals] (
        [Id] int NOT NULL IDENTITY,
        [MemberId] int NOT NULL,
        [Title] nvarchar(120) NOT NULL,
        [Metric] nvarchar(40) NOT NULL,
        [StartValue] decimal(10,2) NOT NULL,
        [CurrentValue] decimal(10,2) NOT NULL,
        [TargetValue] decimal(10,2) NOT NULL,
        [Unit] nvarchar(20) NOT NULL,
        [TargetDate] date NULL,
        [Status] int NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CompletedAt] datetime2 NULL,
        CONSTRAINT [PK_FitnessGoals] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_FitnessGoals_Members_MemberId] FOREIGN KEY ([MemberId]) REFERENCES [Members] ([Id]) ON DELETE CASCADE
    );
    CREATE INDEX [IX_FitnessGoals_MemberId] ON [FitnessGoals] ([MemberId]);
END;

IF OBJECT_ID(N'[BodyMeasurements]', N'U') IS NULL
BEGIN
    CREATE TABLE [BodyMeasurements] (
        [Id] int NOT NULL IDENTITY,
        [MemberId] int NOT NULL,
        [RecordedAt] datetime2 NOT NULL,
        [WeightKg] decimal(6,2) NULL,
        [BodyFatPercent] decimal(5,2) NULL,
        [WaistCm] decimal(6,2) NULL,
        [ChestCm] decimal(6,2) NULL,
        [HipsCm] decimal(6,2) NULL,
        [Notes] nvarchar(500) NOT NULL,
        CONSTRAINT [PK_BodyMeasurements] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_BodyMeasurements_Members_MemberId] FOREIGN KEY ([MemberId]) REFERENCES [Members] ([Id]) ON DELETE CASCADE
    );
    CREATE INDEX [IX_BodyMeasurements_MemberId] ON [BodyMeasurements] ([MemberId]);
END;

IF OBJECT_ID(N'[PasswordResetTokens]', N'U') IS NULL
BEGIN
    CREATE TABLE [PasswordResetTokens] (
        [Id] int NOT NULL IDENTITY,
        [MemberId] int NOT NULL,
        [TokenHash] nvarchar(64) NOT NULL,
        [RequestedAt] datetime2 NOT NULL,
        [ExpiresAt] datetime2 NOT NULL,
        [UsedAt] datetime2 NULL,
        CONSTRAINT [PK_PasswordResetTokens] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_PasswordResetTokens_Members_MemberId] FOREIGN KEY ([MemberId]) REFERENCES [Members] ([Id]) ON DELETE CASCADE
    );
    CREATE UNIQUE INDEX [IX_PasswordResetTokens_TokenHash] ON [PasswordResetTokens] ([TokenHash]);
    CREATE INDEX [IX_PasswordResetTokens_MemberId] ON [PasswordResetTokens] ([MemberId]);
END;

IF OBJECT_ID(N'[GymVisits]', N'U') IS NULL
BEGIN
    CREATE TABLE [GymVisits] (
        [Id] int NOT NULL IDENTITY,
        [MemberId] int NOT NULL,
        [CheckedInAt] datetime2 NOT NULL,
        [CheckedOutAt] datetime2 NULL,
        [Method] nvarchar(30) NOT NULL,
        [TokenId] nvarchar(80) NOT NULL,
        CONSTRAINT [PK_GymVisits] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_GymVisits_Members_MemberId] FOREIGN KEY ([MemberId]) REFERENCES [Members] ([Id])
    );
    CREATE UNIQUE INDEX [IX_GymVisits_TokenId] ON [GymVisits] ([TokenId]);
    CREATE INDEX [IX_GymVisits_MemberId_CheckedOutAt] ON [GymVisits] ([MemberId], [CheckedOutAt]);
END;

IF OBJECT_ID(N'[TrainerAvailabilityRules]', N'U') IS NULL
BEGIN
    CREATE TABLE [TrainerAvailabilityRules] (
        [Id] int NOT NULL IDENTITY,
        [TrainerId] int NOT NULL,
        [DayOfWeek] int NOT NULL,
        [StartsAt] time NOT NULL,
        [EndsAt] time NOT NULL,
        [IsActive] bit NOT NULL,
        CONSTRAINT [PK_TrainerAvailabilityRules] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TrainerAvailabilityRules_Trainers_TrainerId] FOREIGN KEY ([TrainerId]) REFERENCES [Trainers] ([Id]) ON DELETE CASCADE
    );
    CREATE UNIQUE INDEX [IX_TrainerAvailabilityRules_TrainerId_DayOfWeek_StartsAt] ON [TrainerAvailabilityRules] ([TrainerId], [DayOfWeek], [StartsAt]);
END;

IF OBJECT_ID(N'[TrainerTimeOffEntries]', N'U') IS NULL
BEGIN
    CREATE TABLE [TrainerTimeOffEntries] (
        [Id] int NOT NULL IDENTITY,
        [TrainerId] int NOT NULL,
        [StartsAt] datetime2 NOT NULL,
        [EndsAt] datetime2 NOT NULL,
        [Reason] nvarchar(200) NOT NULL,
        CONSTRAINT [PK_TrainerTimeOffEntries] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_TrainerTimeOffEntries_Trainers_TrainerId] FOREIGN KEY ([TrainerId]) REFERENCES [Trainers] ([Id]) ON DELETE CASCADE
    );
    CREATE INDEX [IX_TrainerTimeOffEntries_TrainerId_StartsAt] ON [TrainerTimeOffEntries] ([TrainerId], [StartsAt]);
END;

IF COL_LENGTH(N'ClassSessions', N'Status') IS NULL
BEGIN
    ALTER TABLE [ClassSessions] ADD [Status] int NOT NULL CONSTRAINT [DF_ClassSessions_Status] DEFAULT 0;
    ALTER TABLE [ClassSessions] ADD [CancelledAt] datetime2 NULL;
    ALTER TABLE [ClassSessions] ADD [CancellationReason] nvarchar(500) NULL;
END;

IF OBJECT_ID(N'[MemberNotifications]', N'U') IS NULL
BEGIN
    CREATE TABLE [MemberNotifications] (
        [Id] int NOT NULL IDENTITY,
        [MemberId] int NOT NULL,
        [Type] int NOT NULL,
        [Title] nvarchar(140) NOT NULL,
        [Message] nvarchar(1000) NOT NULL,
        [ActionUrl] nvarchar(300) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [ReadAt] datetime2 NULL,
        CONSTRAINT [PK_MemberNotifications] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_MemberNotifications_Members_MemberId] FOREIGN KEY ([MemberId]) REFERENCES [Members] ([Id]) ON DELETE CASCADE
    );
    CREATE INDEX [IX_MemberNotifications_MemberId_ReadAt_CreatedAt] ON [MemberNotifications] ([MemberId], [ReadAt], [CreatedAt]);
END;

IF OBJECT_ID(N'[AccountDeletionRequests]', N'U') IS NULL
BEGIN
    CREATE TABLE [AccountDeletionRequests] (
        [Id] int NOT NULL IDENTITY,
        [MemberId] int NOT NULL,
        [Reason] nvarchar(500) NOT NULL,
        [Status] int NOT NULL,
        [RequestedAt] datetime2 NOT NULL,
        [ResolvedAt] datetime2 NULL,
        [ResolvedByMemberId] int NULL,
        [ResolutionNote] nvarchar(500) NULL,
        CONSTRAINT [PK_AccountDeletionRequests] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AccountDeletionRequests_Members_MemberId] FOREIGN KEY ([MemberId]) REFERENCES [Members] ([Id])
    );
    CREATE INDEX [IX_AccountDeletionRequests_MemberId_Status] ON [AccountDeletionRequests] ([MemberId], [Status]);
END;

IF OBJECT_ID(N'[AuditLogs]', N'U') IS NULL
BEGIN
    CREATE TABLE [AuditLogs] (
        [Id] int NOT NULL IDENTITY,
        [ActorMemberId] int NOT NULL,
        [Action] nvarchar(100) NOT NULL,
        [EntityType] nvarchar(80) NOT NULL,
        [EntityId] nvarchar(80) NOT NULL,
        [Details] nvarchar(2000) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_AuditLogs] PRIMARY KEY ([Id])
    );
    CREATE INDEX [IX_AuditLogs_CreatedAt] ON [AuditLogs] ([CreatedAt]);
    CREATE INDEX [IX_AuditLogs_EntityType_EntityId] ON [AuditLogs] ([EntityType], [EntityId]);
END;

COMMIT TRANSACTION;

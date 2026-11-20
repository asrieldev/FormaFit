# Database Design

## Entity relationship diagram

```mermaid
erDiagram
    MEMBER ||--o{ MEMBERSHIP : owns
    MEMBERSHIP_PLAN ||--o{ MEMBERSHIP : defines
    MEMBERSHIP ||--o{ PAYMENT : records
    MEMBER ||--o{ BOOKING : makes
    CLASS_SESSION ||--o{ BOOKING : receives
    GYM_CLASS ||--o{ CLASS_SESSION : schedules
    TRAINER ||--o{ CLASS_SESSION : leads
    MEMBER o|--o| TRAINER : may_link
    MEMBER ||--o{ MEMBER_NOTIFICATION : receives
    MEMBER ||--o{ ACCOUNT_DELETION_REQUEST : submits

    MEMBER { int Id PK string Email UK string PasswordHash string Role bool IsActive }
    MEMBERSHIP_PLAN { int Id PK decimal Price int DurationDays bool IsAvailable }
    MEMBERSHIP { int Id PK int MemberId FK int PlanId FK date StartsOn date EndsOn string Status }
    PAYMENT { int Id PK int MembershipId FK decimal Amount datetime PaidAt string Method string Status }
    TRAINER { int Id PK int MemberId FK string Email UK bool IsActive }
    GYM_CLASS { int Id PK string Name string Level int DurationMinutes bool IsActive }
    CLASS_SESSION { int Id PK int GymClassId FK int TrainerId FK datetime StartsAt int Capacity string Room string Status }
    BOOKING { int Id PK int MemberId FK int SessionId FK datetime BookedAt string Status datetime CheckedInAt }
    MEMBER_NOTIFICATION { int Id PK int MemberId FK string Type string Title datetime CreatedAt datetime ReadAt }
    ACCOUNT_DELETION_REQUEST { int Id PK int MemberId FK string Status datetime RequestedAt datetime ResolvedAt }
```

## Mapping and integrity

- Member and Trainer email indexes are unique.
- Money fields use `decimal(12,2)`.
- Booking has a composite lookup index on MemberId and SessionId.
- Foreign-key delete behavior is restrictive for historical memberships, payments, sessions and bookings.
- Booking resolves the many-to-many Member/ClassSession relationship while retaining status and check-in state.
- `DateOnly` is used for membership dates; session and audit timestamps are stored as UTC `DateTime` values by application convention.
- `AuditLog` deliberately stores identifiers and action metadata without passwords, tokens or payment-card data.

## Creation and evolution

`Program.cs` resolves `GymDbContext` and calls `Database.EnsureCreated()`. It then seeds three plans and three classes only when their tables are empty. It never calls `EnsureDeleted()` for the application database. Tests use a unique `FormaFitTests_<guid>` LocalDB database and delete only that isolated database during cleanup.

Because `EnsureCreated()` does not migrate an existing schema, `scripts/upgrade-existing-ensurecreated-db.sql` provides an idempotent additive compatibility path for the preserved coursework database. It is not an EF migration and must not be used as a competing database lifecycle manager. A commercial deployment requires a separately governed schema-evolution, backup and rollback process.

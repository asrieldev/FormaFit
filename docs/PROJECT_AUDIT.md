# FormaFit Project Audit

Date: 17 November 2026  
Workspace: `C:\FormaFit_Project\FormaFit`

## Executive summary

FormaFit is a runnable .NET 10 ASP.NET Core Web API with an HTML/CSS/JavaScript member-facing frontend, Entity Framework Core Code First, and SQL Server LocalDB. The current implementation satisfies the course's core architectural direction and contains all eight proposed domain entities. It is a solid starter, not yet the complete three-role gym management system described by the project proposal and master specification.

Local verification completed before this audit:

- Restored and built with .NET SDK 10.0.404.
- Updated Microsoft packages to 10.0.15; `dotnet list package --vulnerable --include-transitive` then reported no known vulnerable packages from the configured sources.
- Started successfully against SQL Server LocalDB.
- `EnsureCreated()` created `FormaFitDb` and all eight domain tables.
- Homepage, public plans, classes, sessions, and invalid-registration behavior were smoke-tested.

This is limited local evidence. Full CRUD, role, concurrency, persistence, accessibility, and browser end-to-end testing have not yet been completed.

## Sources inspected

- Current FormaFit source, `README.md`, `REVIEW.md`, project file, configuration, controllers, entities, `DbContext`, and frontend assets.
- Lecturer course brief (`Projets.pdf`). It requires Visual Studio, SQL Server, a browser/web-site/API/database architecture, C# Code First without manual SQL, at least four tables, and different relationship types.
- Team proposal (`GYM Management System Group Project.pdf`). It defines the Member, Trainer, and Administrator use cases and the eight-entity domain model.
- Lecturer `MusicDB.zip` example, extracted only into `C:\FormaFit_Project\tmp\reference\MusicDB` for inspection. It uses .NET 10, controller-based CRUD, `DbSet<T>`, SQL Server, a composite-key junction, DI, and `EnsureCreated()`.
- Basic-Fit's public app page and the two user-provided fitness UI images were reviewed only as product and visual references. No third-party branding or imagery is being copied.

## Current architecture

```mermaid
flowchart LR
    Browser[Responsive HTML/CSS/JavaScript] -->|same-origin HTTP| API[ASP.NET Core Controllers]
    API --> Auth[JWT bearer authentication]
    API --> EF[Entity Framework Core 10]
    EF --> SQL[(SQL Server LocalDB - FormaFitDb)]
```

Current projects:

- `FormaFit.Api`: ASP.NET Core API plus static frontend.
- No solution file.
- No automated test project.
- No Git repository was detected at the project root.

## Implemented functionality

### Domain and database

- Eight entities: Member, MembershipPlan, Membership, Payment, Trainer, GymClass, ClassSession, and Booking.
- One-to-many relationships and Booking as the member/session junction entity.
- Unique member and trainer email indexes.
- Decimal precision for prices and payment amounts.
- Restrictive deletion for historical membership, payment, session, and booking relationships.
- Automatic database creation through `EnsureCreated()`.
- Seeded membership plans and gym classes.

### Authentication and authorization

- Public member registration.
- Password hashing through `PasswordHasher<Member>`.
- JWT login with issuer, audience, signature, expiration, and role claims.
- Member-only private endpoints.
- Administrator endpoints for memberships, payments, trainers, sessions, and dashboard totals.
- Trainer/administrator check-in endpoint, including assigned-trainer enforcement.

### Business logic

- Booking requires an active membership.
- Booking checks start time, duplicates, and capacity.
- Booking runs in a serializable database transaction.
- Cancelled bookings can be reactivated.
- Payment must be positive and exactly match the selected plan.
- Paid membership activation and duplicate-paid-payment prevention.

### Frontend

- Public membership, class, and session views.
- Registration and login dialog.
- Member profile, memberships, and bookings.
- Session booking and cancellation.
- Responsive baseline styling.

## Reference comparison

FormaFit follows the lecturer example's essential pattern: C# entity classes, an EF Core context, SQL Server configuration, controller routes, dependency injection, and `EnsureCreated()`. It improves upon the example by using DTO-shaped responses, authentication, authorization, validation, relationship rules, capacity checks, transactions, and a browser frontend. Direct unrestricted entity CRUD from the example should not be copied because it would expose sensitive fields and permit overposting.

## Highest-priority defects and risks

1. **Incomplete role workflows.** There is no trainer dashboard or administrator CRUD interface. Several administrator operations are create-only, and member, plan, class, trainer, session, booking, and payment management are incomplete.
2. **Incomplete API surface.** The requested full CRUD, filtering, sorting, pagination, profile update, payment history, attendance lists, and account-status management are absent.
3. **JWT storage risk.** The frontend stores bearer tokens in `sessionStorage`, making them accessible to injected JavaScript. A same-origin secure HttpOnly cookie/BFF approach is preferable for a production design.
4. **No rate limiting or explicit security headers.** Login and registration have no anti-abuse throttling. CSP, frame protections, referrer policy, and related headers are not configured.
5. **Validation gaps.** Request records do not consistently use validation attributes; some null or malformed payloads may reach controller logic. Model fields such as room, specialty, class name, duration, and capacity need bounded validation.
6. **Database constraints are weaker than business rules.** The booking index is not unique; membership date ordering and positive durations/capacities are enforced only in application code or not at all. Database-level check constraints should backstop critical invariants.
7. **Session state is implicit.** `ClassSession` has no active/cancelled state, while the specification requires inactive sessions not to be bookable.
8. **Time-zone policy is undocumented.** Session timestamps are compared as UTC but input expectations and gym-local display rules are not explicit.
9. **`EnsureCreated()` cannot evolve an existing schema.** Model changes will not update `FormaFitDb`. The coursework database must be recreated manually only with explicit authorization, or a separate database name must be used for testing. Production should use controlled migrations.
10. **No automated tests.** Authentication, role authorization, booking capacity/concurrency, persistence, state transitions, validation, and API errors are unverified.
11. **No centralized service layer.** Controllers contain authentication, validation, transaction, and business rules directly. This limits isolated testing and reuse.
12. **Operational gaps.** No audit log, backup/restore procedure, health endpoint, structured deployment configuration, or production secret/session strategy exists.
13. **Legal and privacy gaps.** Privacy notice, terms, retention rules, export/correction/deletion workflows, and a clear implemented-versus-recommended GDPR checklist are missing.
14. **Frontend scope is member-only.** Required public pages, trainer/admin experiences, loading/error coverage, and accessibility verification remain incomplete.

## Implementation priorities

### Priority 1 - Safe, testable foundation

- Add solution and xUnit test projects.
- Introduce request/response DTOs with validation.
- Add centralized API exception handling and consistent problem details.
- Add database constraints and explicit session status in a way that does not destroy existing data.
- Add security headers and rate limiting.

### Priority 2 - Complete API and role workflows

- Implement administrator CRUD and overview APIs.
- Implement trainer session, attendance, and profile APIs.
- Complete member profile, payment-history, and booking-history APIs.
- Add filtering/pagination where collections can grow.

### Priority 3 - Complete connected UI

- Build public, member, trainer, and administrator views against real endpoints.
- Apply the approved FormaFit visual system using the supplied references as inspiration only.
- Ensure all controls are functional and all loading, empty, success, validation, unauthorized, and network states are covered.

### Priority 4 - Verification and documentation

- Execute build, unit tests, LocalDB integration tests, API smoke tests, role tests, persistence restart checks, and browser checks.
- Create the architecture, database, API, user, installation, test, security/privacy, and deployment documents required by the specification.

## Data-protection constraint

The existing LocalDB database was created during local verification. No database deletion or reset is authorized. Development changes must preserve it, use additive schema handling where possible, or use a separate isolated database for destructive tests.

## Completion criteria

FormaFit should be described as complete only after the solution builds without warnings, automated tests pass, the LocalDB integration suite passes in an isolated database, each role workflow is exercised, the responsive frontend is browser-tested, and documentation matches the executed evidence.

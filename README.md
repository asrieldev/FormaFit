# FormaFit — ASP.NET Core gym management

Academic project for ESIGELEC Web-Centric Development and ASP.NET.

## Architecture
Browser (responsive HTML/CSS/JavaScript) → ASP.NET Core Web API → EF Core Code First → SQL Server LocalDB.

## Requirements
Windows, Visual Studio 2022 (with .NET 10 support) or Visual Studio 2026, .NET 10 SDK, SQL Server LocalDB or SQL Server, internet connection for NuGet restore.

## Run
1. Open `FormaFit.sln` in Visual Studio.
2. Set a secure secret: in terminal from the project directory, run `dotnet user-secrets init` and `dotnet user-secrets set "JWT_SECRET" "REPLACE_WITH_RANDOM_SECRET_AT_LEAST_32_CHARS"`. **Note:** the current application reads `JWT_SECRET` from configuration; `dotnet user-secrets set "JWT_SECRET" ...` is supported in development.
3. If LocalDB is unavailable, edit the `GymDb` connection string in `appsettings.json` to point at your SQL Server instance.
4. Run `dotnet restore`, then `dotnet run` in `FormaFit.Api`.
5. Open the HTTPS localhost URL printed in the console. `index.html` is served by the same application as the API.
6. Database `FormaFitDb` and 23 mapped tables are generated automatically by `EnsureCreated()` for a new installation. For an existing development database, run the idempotent `scripts/upgrade-existing-ensurecreated-db.sql`; it preserves records and is not an EF migration.
7. Open `/openapi/v1.json` in development for the OpenAPI specification, or import API endpoints into Postman.

## Test
Run `dotnet restore FormaFit.sln`, `dotnet build FormaFit.sln --no-restore`, then `dotnet test FormaFit.sln --no-build --no-restore`. Integration tests create and remove only a uniquely named `FormaFitTests_<guid>` LocalDB database; they do not reset `FormaFitDb`.

## Domain
The 23-entity model covers accounts and recovery, subscription plans/payments, trainers and availability, classes, bookings/waitlists, personal-training appointments, workout plans/exercises/logs, fitness progress, digital gym visits, notifications, deletion requests and audit history. Foreign keys, ownership boundaries, unique indexes, explicit relationship mapping and decimal precision are configured in C#.

## Account setup
Public registration creates Member users only. Admin and Trainer roles must be assigned by a trusted operator (never expose public role elevation). For the coursework demo, a developer may use Visual Studio debugger or a **temporary, development-only C# seeding routine** to assign the Admin role to a known registered account; remove this before any deployment. Trainer access requires a linked Trainer.MemberId.

An opt-in Development-only administrator bootstrap is available through user secrets `DEVELOPMENT_ADMIN_EMAIL` and `DEVELOPMENT_ADMIN_PASSWORD`. It creates only a missing account and refuses to elevate an existing non-admin account. Never configure these values in committed settings or production.

An opt-in Development-only trainer bootstrap uses `DEVELOPMENT_TRAINER_EMAIL` and `DEVELOPMENT_TRAINER_PASSWORD` to create a missing Trainer account and linked Trainer profile. It refuses conflicting existing records.

## API
- POST `/api/auth/register`, `/api/auth/login`
- GET `/api/plans`, `/api/classes`, `/api/sessions`
- GET `/api/me`, `/api/my/memberships`, `/api/my/bookings`, `/api/my/waitlist` (authenticated)
- POST `/api/my/memberships/{id}/cancel`, `/resume`, `/change-plan` (authenticated)
- POST `/api/sessions/{id}/book`, `/waitlist`, `/api/bookings/{id}/cancel` (authenticated)
- GET/POST `/api/my/workout-plans`, `/api/my/workouts`, `/api/my/trainer-appointments`, `/api/my/goals`, `/api/my/measurements` (authenticated)
- POST `/api/memberships`, `/api/payments`, `/api/trainers`, `/api/sessions` (Admin)
- POST `/api/bookings/{id}/checkin` (Trainer/Admin)
- GET `/api/admin/overview` (Admin)
- DELETE `/api/admin/members/{id}`, `/api/admin/memberships/{id}` (Admin; safe deactivation/history preservation)

## Important limitations
This is a **startup-presentation-ready development prototype**, not a legally certified or independently security-audited commercial service. On 20 November 2026 it built with 0 warnings/errors and all 40 isolated LocalDB integration tests passed. The responsive website provides Member, Trainer and Administrator workspaces backed by the API. No real payment processor is connected: administrator payments and the Development-only simulated checkout represent test records only. There is no public administrator self-registration by design.

For a commercial launch, retain the course-required `EnsureCreated()` only for fresh databases or adopt an approved database lifecycle after the course review. Add a real PCI-compliant payment provider, verified email, account recovery, transactional notifications, formal privacy retention/deletion workflows, accessibility testing, backups, monitoring and independent security testing. Do not use `EnsureDeleted()` on live data.

## GDPR and EU launch checklist
Document lawful bases, data minimization and retention; publish privacy and cookie notices; provide data-subject access/correction/erasure/export procedures; assess processors and international transfers; implement security and incident response; review whether a DPIA is required. Avoid collecting medical/health details unless justified and legally reviewed. Obtain legal review before commercial deployment. For accessibility, test keyboard navigation, focus, screen-reader labels and contrast; assess applicable European Accessibility Act requirements.

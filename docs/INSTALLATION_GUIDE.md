# Installation Guide

## Prerequisites

- Windows with Visual Studio 2022/2026 supporting .NET 10, or .NET SDK 10.
- SQL Server LocalDB or another SQL Server instance.
- Internet access for the initial NuGet restore.

## Configure

1. Open `FormaFit.sln`.
2. Confirm `FormaFit.Api/appsettings.json` points `ConnectionStrings:GymDb` to the intended development SQL Server.
3. From `FormaFit.Api`, configure a secret without writing it to source:

```powershell
dotnet user-secrets set "JWT_SECRET" "a-random-development-secret-with-at-least-32-bytes"
```

Environment variable `JWT_SECRET` is also supported.

For an optional first Development-only administrator, choose a new email and a strong password:

```powershell
dotnet user-secrets set "DEVELOPMENT_ADMIN_EMAIL" "admin@example.test"
dotnet user-secrets set "DEVELOPMENT_ADMIN_PASSWORD" "replace-with-a-strong-12-character-password"
```

The bootstrap runs only in Development, creates the account only when the email is absent, and refuses to silently elevate an existing non-admin account. Remove these user secrets when the demonstration account is no longer needed.

For an optional linked Development-only trainer account and profile:

```powershell
dotnet user-secrets set "DEVELOPMENT_TRAINER_EMAIL" "trainer@example.test"
dotnet user-secrets set "DEVELOPMENT_TRAINER_PASSWORD" "replace-with-a-strong-12-character-password"
```

The trainer bootstrap also refuses conflicting existing accounts or profile links.

## Build and run

```powershell
dotnet restore FormaFit.sln
dotnet build FormaFit.sln --no-restore
dotnet run --project FormaFit.Api/FormaFit.Api.csproj
```

Open the URL printed by ASP.NET Core. On the first start, `EnsureCreated()` creates the database and 23 mapped tables and seeds plans/classes. It does not update an existing schema and never deletes the application database. Existing development databases can be extended non-destructively with `scripts/upgrade-existing-ensurecreated-db.sql`.

## Test

```powershell
dotnet test FormaFit.sln --no-build --no-restore
node --check FormaFit.Api/wwwroot/app.js
```

Integration tests create and delete only a unique `FormaFitTests_<guid>` LocalDB database.

## API exploration

Run with `ASPNETCORE_ENVIRONMENT=Development`, then open `/openapi/v1.json` or import it into Postman.

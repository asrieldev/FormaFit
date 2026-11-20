# Deployment Guide

FormaFit has a verified local Release artifact. Production infrastructure remains an operator responsibility and must not reuse the LocalDB/coursework configuration.

## Verified release evidence

On 18 November 2026, `dotnet publish FormaFit.Api\FormaFit.Api.csproj -c Release --no-restore -o output\release` passed. The application was started from the published directory and the homepage, `/health/live`, and `/health/ready` returned HTTP 200. The Dockerfile could not be built because Docker is not installed on this PC.

## Required production changes

1. Provision supported SQL Server infrastructure with encrypted connections, restricted service credentials, backups and restore tests.
2. The course-required `EnsureCreated()` is enabled for a new, empty production database. It does not evolve an existing schema; use the reviewed idempotent compatibility script and a tested backup for an existing installation. Do not introduce EF migrations into the same database.
3. Supply `ConnectionStrings__GymDb` and a rotated high-entropy `JWT_SECRET` through a managed secret store. Use `.env.production.example` only as a list of required names.
4. Set a real `AllowedHosts` value; Production rejects wildcards, placeholders and LocalDB.
5. Terminate HTTPS with a valid certificate, retain HSTS, and configure each trusted proxy through `TrustedProxies__0`, etc.
6. Browser sessions already use HttpOnly, SameSite=Strict cookies with same-origin protection for unsafe requests.
7. Route structured logs, including `ADMIN_AUDIT` events, to centralized retained storage.
8. Configure the orchestrator to use `/health/live` and `/health/ready`.
9. Complete security, privacy, accessibility, load and recovery testing.
10. Publish reviewed privacy/terms documents and operator contact details.

## Container package

`Dockerfile` builds and publishes the .NET 10 application, runs it as the image's non-root application user, and exposes port 8080. With Docker installed:

```powershell
docker build -t formafit:1.0 .
docker run --rm -p 8080:8080 --env-file .env.production formafit:1.0
```

## Release validation

- Restore, build and test the exact release commit.
- Scan direct and transitive packages.
- Apply schema changes to a staging copy and verify rollback.
- Exercise Member, Trainer and Admin workflows with non-production accounts.
- Verify headers, HTTPS, authentication expiry/revocation, authorization and error redaction.
- Confirm backup and restore evidence before production traffic.

## Rollback

Retain the previous application artifact and a compatible database backup. Application rollback must account for schema compatibility; never use `EnsureDeleted()` as a rollback mechanism.

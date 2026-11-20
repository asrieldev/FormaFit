# GDPR and Security Checklist

Date: 17 November 2026

This checklist separates controls present in the academic application from recommendations that require further engineering, operational decisions, or qualified legal review. It is not a claim of GDPR certification or legal compliance.

## Implemented and locally verified

- Passwords are hashed with ASP.NET Core's vetted `PasswordHasher<T>`; plaintext passwords are not stored.
- The API returns DTO-shaped projections and does not return password hashes.
- Member endpoints derive the member ID from the authenticated claim and restrict private profile, membership, and booking records to that member.
- Administrator and trainer operations use role-based authorization.
- Trainer check-in verifies that the trainer is assigned to the session.
- JWT issuer, audience, signing key, lifetime, and one-minute clock skew are validated.
- The JWT secret is required from configuration and must be at least 32 UTF-8 bytes; no secret is committed to source.
- HTTPS redirection and production HSTS are configured.
- API rate limiting is configured at 120 requests per minute per fixed window.
- Responses receive content-type sniffing, frame, referrer, and Content Security Policy headers.
- SQL Server access is performed through parameterized Entity Framework Core queries.
- Historical membership, payment, session, and booking relationships use restrictive delete behavior.
- The public privacy text states that the demonstration does not collect health, biometric, or bank-card data.
- Payment records are administrative records only; no card details or real payment processing are implemented.
- Local tests use a uniquely named isolated database and delete only that test database.

## Implemented but requiring stronger production treatment

- The browser uses a secure, HttpOnly, SameSite cookie for authentication. `sessionStorage` contains only a non-secret signed-in UI marker and role label; no bearer token is stored there. Production still requires independent session and CSRF review.
- The Content Security Policy permits inline styles for runtime capacity indicators. Replace inline styles with nonce/hash-based or class-based styling if a stricter policy is required.
- `EnsureCreated()` is suitable for the initial coursework database but does not evolve schemas. Production requires controlled EF Core migrations, backups, tested rollback, and change approval.
- Application logs use the ASP.NET Core defaults. Production needs a retention policy, access control, redaction review, and incident monitoring.

## Required before any real deployment

- Identify the controller and processor roles and document a lawful basis for each personal-data purpose.
- Publish operator identity, contact details, purposes, legal bases, recipients, retention periods, rights, and complaint routes in a reviewed privacy notice.
- Define and implement retention schedules for member profiles, inactive accounts, payments, attendance, security logs, and backups.
- Implement authenticated data access/export, profile correction, and account-deletion request workflows with exceptions for records that must legally be retained.
- Add verified email, secure account recovery, session revocation, administrator multi-factor authentication, and anti-automation controls.
- Replace browser-readable JWT storage with secure cookie/BFF sessions and add CSRF protection appropriate to that design.
- Add granular audit logging for role changes, member status changes, membership/payment changes, trainer assignment, session changes, check-ins, and data exports/deletions.
- Establish encrypted backups, restore testing, recovery objectives, secret rotation, vulnerability management, patching, and incident-response procedures.
- Perform penetration testing, dependency scanning in CI, static analysis, and authorization-boundary testing.
- Complete WCAG 2.2 AA testing with keyboard, screen reader, zoom, contrast, focus, motion, validation, and error-recovery checks.
- Review processors, hosting location, international transfers, contracts, and subprocessor disclosures.
- Assess whether a DPIA is required before collecting detailed attendance or introducing health, biometric, wearable, location, or profiling features.
- Implement consent management only for non-essential cookies or tracking actually introduced; do not display a meaningless banner when none exist.
- Obtain qualified EU legal review before a commercial launch.

## Data minimization decisions

- Keep identity and gym-administration fields limited to those defined in the domain model.
- Do not add health conditions, biometrics, precise location, wearable data, or free-text medical notes without a separately approved necessity, lawful-basis, security, and DPIA assessment.
- Do not store bank-card credentials. If online payments are later needed, use a regulated payment service provider and retain only necessary transaction references.
- Avoid exposing full member lists to trainers; return only members booked into sessions assigned to the authenticated trainer.

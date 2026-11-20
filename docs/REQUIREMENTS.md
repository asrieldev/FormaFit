# FormaFit Requirements

## Purpose

FormaFit is the ESIGELEC Web-Centric Development and ASP.NET gym-management project. It manages member accounts, membership plans, memberships, administrative payment records, trainers, classes, scheduled sessions, bookings, and attendance.

## Mandatory academic requirements

- C# and ASP.NET Core on .NET 10.
- Browser frontend consuming a REST API.
- Entity Framework Core Code First with Microsoft SQL Server.
- Database generated from C# using `EnsureCreated()` for the initial coursework database.
- At least four related tables with different relationship types; FormaFit uses eight.
- Visual Studio compatibility and OpenAPI/Postman-compatible endpoints.
- No manual SQL table-creation scripts.

## Roles and functional requirements

### Member

- Register, sign in and sign out.
- View and update their own profile.
- View public plans, classes and upcoming sessions.
- View their memberships and administrative payment history.
- Book an available future session with an active membership.
- Cancel their own confirmed future booking.

### Trainer

- View the linked trainer profile and assigned sessions.
- View attendance for assigned sessions.
- Check in confirmed members only for an assigned session.

### Administrator

- View operational totals, members, plans, trainers, classes, sessions, bookings and payments.
- Create memberships, payments, trainers and sessions.
- Update member status/role, plans, trainers, classes and sessions through protected APIs.
- Preserve historical membership and payment records.

## Business rules

- Public registration creates Member accounts only.
- Passwords are hashed; secrets are not stored in source.
- Membership end dates are derived from a positive plan duration.
- A valid active membership is required for booking.
- Past, inactive-class and inactive-trainer sessions cannot be booked.
- Capacity and duplicate active booking rules are enforced in a serializable transaction.
- Only a booking owner may cancel it.
- Only the assigned trainer or an administrator may check in a booking.
- Payment amounts must be positive and equal the selected plan price.
- Administrator routes require the Admin role.

## Non-functional requirements

- Responsive and keyboard-accessible interface targeting WCAG 2.2 AA practices.
- Structured API errors, HTTPS redirection, HSTS in production, rate limiting and security headers.
- Isolated automated tests that never delete `FormaFitDb`.
- No health, biometric or bank-card storage.
- Documentation must distinguish verified behavior from production recommendations.

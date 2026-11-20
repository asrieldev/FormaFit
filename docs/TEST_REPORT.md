# FormaFit Test Report

Date: 20 November 2026  
Environment: Windows, .NET SDK 10.0.404, ASP.NET Core runtime 10.0.15, SQL Server LocalDB

## Executed checks

| Check | Result | Evidence scope |
|---|---|---|
| `dotnet restore` | Passed | API and test dependencies restored |
| `dotnet build FormaFit.sln` | Passed after one corrected header API compile error | API and xUnit project compile |
| `dotnet test FormaFit.sln --no-build --no-restore` | Passed: 40, failed: 0, skipped: 0 | Isolated LocalDB integration suite |
| `node --check FormaFit.Api/wwwroot/app.js` | Passed | JavaScript syntax |
| NuGet vulnerability scan | API and test projects reported no vulnerable packages | Configured NuGet sources at execution time |
| Local startup | Passed | Existing `FormaFitDb` connected without deletion |
| Initial database generation | Passed | Test run created all 23 mapped entities with `EnsureCreated()` |
| Public API smoke checks | Passed | Homepage, plans, classes, sessions, and OpenAPI returned 200; invalid registration previously returned 400 |
| Mobile browser visual check | Passed with one defect found and fixed | Homepage, responsive navigation, live data, sign-in dialog |
| Browser console errors | None observed | Checked current local page |

## Automated tests currently present

1. Seeded public plan and class catalog.
2. Anonymous rejection from a private endpoint.
3. Registration, login, JWT authorization, and profile round trip.
4. Incorrect-password rejection.
5. Invalid-registration rejection.
6. Booking without a membership, valid booking after activation, and duplicate-booking rejection.
7. Member rejection from administrator endpoints.
8. Administrator membership creation, invalid payment rejection, valid payment activation and member payment visibility.
9. Session capacity enforcement.
10. Member cancellation of an owned future booking.
11. Assigned-trainer check-in authorization and rejection of an unassigned trainer.
12. EF Core model contains all 23 entities and 25 configured foreign-key relationships.
13. A member written in one database context is readable from a new database context.
14. Two simultaneous requests cannot overbook a capacity-one session.
15. An expired membership is rejected while a membership ending today remains valid.
16. A member can request one pending catalog membership and duplicate active/pending requests are rejected.
17. Liveness and SQL Server readiness endpoints report healthy.
18. Browser HttpOnly-cookie authentication works and unsafe cookie mutations require a matching origin.
19. Administrator catalog operations, report access and member attendance retrieval are authorized and database-backed.
20. Members can export their own data, change passwords only with the current password, and query filtered sessions.
21. Development-only checkout records a simulated payment and activates a pending membership.
22. Members can create workout plans and persist exercises.
23. Members can schedule, start and complete workouts with detailed exercise logs and activity totals.
24. Trainer appointment booking requires membership and prevents overlapping appointments.
25. Members can cancel/resume an active subscription and schedule a paid plan change.
26. Cancelling a full class automatically promotes the first waitlisted member.
27. Members can create and achieve a fitness goal and persist body measurements.
28. Public trainer availability returns bookable conflict-free time slots.
29. Development password recovery resets the password once and rejects token reuse.
30. Digital gym access passes are single-use and update live occupancy/check-out state.
31. Trainers can manage weekly working hours and time-off blocks that affect public availability.
32. Administrators can record a refund and close the unsupported membership.
33. Administrators can permanently remove an unpaid membership.
34. Paid memberships are cancelled and archived instead of deleting payment history.
35. Administrators can deactivate a member and cancel active access.
36. Members can submit and cancel account-deletion requests and receive persistent notifications.
37. Administrators can cancel a scheduled class, close reservations and waitlists, and notify affected members.
38. Administrator report export returns CSV and records an audit entry.
39. Trainer check-in is rejected outside the configured attendance window.
40. Administrators can create a Member account without exposing public role elevation.

The test factory creates a uniquely named `FormaFitTests_<guid>` LocalDB database. Cleanup calls `EnsureDeleted()` only for that isolated test database. The application database `FormaFitDb` is not reset or deleted.

## Not yet verified

- Full browser-driven administrator mutation coverage and all update endpoints.
- All API validation and error paths.
- Desktop/tablet visual regression and full WCAG 2.2 AA testing.
- A fresh automated screenshot of the new authenticated Health Summary was blocked because the in-app browser backend was unavailable; JavaScript syntax and all backing APIs passed.
- Production deployment, backup/restore, hosted monitoring and independent security/accessibility audits.

These items must not be described as passing until their implementations and tests are executed.

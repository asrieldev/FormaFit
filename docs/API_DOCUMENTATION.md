# API Documentation

Base path: `/api`. JSON enum values use names such as `Active`, `Card`, and `Confirmed`. In Development, the generated OpenAPI document is available at `/openapi/v1.json`.

## Public authentication and catalog

| Method | Route | Purpose |
|---|---|---|
| POST | `/auth/register` | Create a Member account; password minimum 12 characters |
| POST | `/auth/login` | Return a two-hour JWT for an active account |
| POST | `/auth/forgot-password`, `/auth/reset-password` | One-time 30-minute password recovery; token is returned only in Development |
| GET | `/plans` | Available membership plans |
| GET | `/classes` | Active gym classes |
| GET | `/sessions` | Future sessions with active class/trainer and live capacity |
| GET | `/trainers/{trainerId}/availability` | Conflict-free 30/60/90-minute trainer slots for the next 30 days |
| GET | `/occupancy` | Current gym occupancy, capacity and availability status |

## Authenticated member

| Method | Route | Purpose |
|---|---|---|
| GET / PUT | `/me` | Read or update own profile |
| GET | `/my/memberships` | Own membership history |
| POST | `/my/memberships/{id}/cancel` | Cancel now or at the end of the paid period |
| POST | `/my/memberships/{id}/resume` | Undo an end-of-period cancellation |
| POST | `/my/memberships/{id}/change-plan` | Schedule and require payment for the next plan |
| GET | `/my/bookings` | Own booking history |
| GET | `/my/waitlist` | Own waitlist positions and promotion history |
| GET | `/my/payments` | Own administrative payment history |
| POST | `/sessions/{sessionId}/book` | Book with membership, duplicate and capacity validation |
| POST | `/sessions/{sessionId}/waitlist` | Join a full class; first member is promoted after cancellation |
| POST | `/waitlist/{id}/cancel` | Leave an owned waiting entry |
| POST | `/bookings/{id}/cancel` | Cancel own confirmed future booking |
| GET / POST | `/my/workout-plans` | List or create reusable personal workout plans |
| POST / PUT / DELETE | `/my/workout-plans/{id}/exercises` | Manage plan exercises and targets |
| GET / POST | `/my/workouts` | List or schedule personal workouts |
| POST | `/my/workouts/{id}/start`, `/complete`, `/cancel` | Persist workout lifecycle, metrics and exercise results |
| GET | `/my/activity-summary` | Thirty-day totals, streak and seven-day activity series |
| GET / POST | `/my/trainer-appointments` | List or book an available trainer |
| POST | `/my/trainer-appointments/{id}/cancel` | Cancel an owned future appointment |
| GET / POST / PUT / DELETE | `/my/goals` | Create, update, achieve or cancel fitness goals |
| GET / POST / DELETE | `/my/measurements` | Track or remove owned body measurements |
| GET | `/my/access-pass` | Create a signed, single-use, five-minute gym-entry pass |
| GET | `/my/visits` | Own gym visit history |
| POST | `/my/access/checkout` | Close the member's current gym visit |
| GET | `/my/notifications` | List persistent member notifications; supports `unreadOnly=true` |
| POST | `/my/notifications/{id}/read` | Mark an owned notification as read |
| GET / POST / DELETE | `/me/deletion-request` | View, submit or cancel an account-deletion request while access remains active during review |

## Trainer or administrator

| Method | Route | Purpose |
|---|---|---|
| GET | `/trainer/profile` | Linked trainer profile, or administrator view |
| GET | `/trainer/sessions` | Assigned sessions; administrators see all |
| GET | `/trainer/sessions/{id}/attendance` | Non-cancelled attendance list |
| POST | `/bookings/{id}/checkin` | Assigned-trainer/administrator check-in from 60 minutes before to four hours after session start |
| GET | `/trainer/appointments` | Personal coaching appointments assigned to the linked trainer |
| POST | `/trainer/appointments/{id}/complete` | Complete an assigned personal appointment |
| GET / POST / DELETE | `/trainer/availability-rules` | Manage weekly trainer working windows |
| GET / POST / DELETE | `/trainer/time-off` | Manage trainer holidays and blocked periods |
| POST | `/access/checkin` | Validate a signed pass and record entry |
| POST | `/access/visits/{id}/checkout` | Staff checkout for an open visit |

## Administrator

| Method | Route | Purpose |
|---|---|---|
| GET | `/admin/overview` | Member, active membership, session and booking totals |
| GET / POST | `/admin/members` | Search/paginate members or create a Member account with a temporary password |
| GET / PUT / DELETE | `/admin/members/{id}` | Read full member history, update, or safely deactivate; deactivation cancels current access and future reservations while preserving history |
| GET / PUT | `/admin/plans`, `/admin/plans/{id}` | List and update plans |
| GET / PUT | `/admin/trainers`, `/admin/trainers/{id}` | List and update trainers |
| GET / PUT | `/admin/classes`, `/admin/classes/{id}` | List and update gym classes |
| GET / PUT | `/admin/sessions`, `/admin/sessions/{id}` | List and update sessions |
| GET | `/admin/bookings` | Recent booking monitoring |
| GET | `/admin/payments` | Recent payment monitoring |
| POST | `/memberships` | Create a pending membership |
| POST | `/payments` | Record exact plan payment and activate membership |
| POST | `/trainers` | Create trainer record, optionally linked to a member |
| POST | `/sessions` | Schedule a future session |
| POST | `/admin/payments/{id}/refund` | Record an administrative refund and close unsupported membership access |
| DELETE | `/admin/memberships/{id}` | Delete an unpaid membership, or cancel/archive it when payment history exists |
| POST | `/admin/bookings/{id}/cancel` | Cancel an eligible future booking, notify the member and audit the override |
| POST | `/admin/sessions/{id}/cancel` | Cancel a future session, close bookings/waitlists and notify affected members |
| GET / POST | `/admin/deletion-requests`, `/admin/deletion-requests/{id}/resolve` | Review and resolve privacy deletion requests |
| GET | `/admin/audit-logs` | Read filtered administrative audit history |
| GET | `/admin/reports/summary` | Date-bounded SQL report using optional `from` and `to` query parameters |
| GET | `/admin/reports/export.csv` | Export date-bounded, minimized recorded-payment rows and audit the export |

## Status behavior

- `200`/`204`: successful read or mutation.
- `400`: validation or state-transition failure.
- `401`: missing/invalid authentication.
- `403`: authenticated user lacks the required role or assignment.
- `404`: target does not exist or is outside the protected scope.
- `409`: duplicate booking/payment, full session, or conflicting capacity.
- `429`: fixed-window API limit exceeded.
- Unhandled errors use ASP.NET Core Problem Details through the exception handler.

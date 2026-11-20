# User Guide

## Public website

Open the application URL to browse membership plans, active classes and published sessions. The homepage uses only live API data. Privacy, terms and contact guidance appear near the footer.

## Member

1. Select **Sign in**, then **Create an account** if needed.
2. Register with a valid name, email and password of at least 12 characters.
3. Sign in to open **My space**.
4. Review memberships, payment records and booking history.
5. Choose a published session and select **Book**. An active paid membership is required.
6. Use **Cancel booking** before the session starts when the booking is Confirmed.

Public registration cannot create privileged roles. An administrator must activate memberships and assign Trainer/Admin roles through trusted operations.

## Trainer

The trainer's Member account must have the Trainer role and be linked through `Trainer.MemberId`. After sign-in, My space shows the trainer profile, assigned sessions and attendance. Select **Check in** only for a confirmed attendee in an assigned session.

## Administrator

After signing in with an Admin account, My space displays live totals, members and sessions plus forms to create memberships, record payments, add trainers and schedule sessions. Reference IDs for plans, trainers and classes are shown beside the forms. Additional list/update operations are available through the protected administrator API and OpenAPI/Postman.

## Common errors

- **Active membership required:** an administrator must create and pay the membership.
- **Already booked:** the member already has a non-cancelled booking for that session.
- **Session is full:** capacity has been reached.
- **Forbidden:** the account lacks the required role or trainer assignment.
- **Invalid credentials:** verify the email/password and confirm the account is active.

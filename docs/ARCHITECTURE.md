# Architecture

## Runtime architecture

```mermaid
flowchart LR
    B[Browser - HTML, CSS, JavaScript] -->|Same-origin JSON/HTTPS| A[ASP.NET Core Web API]
    A --> AU[JWT authentication and role authorization]
    A --> EF[Entity Framework Core]
    EF --> DB[(SQL Server LocalDB / SQL Server)]
    A --> O[OpenAPI in Development]
```

The static frontend is served from `FormaFit.Api/wwwroot`, so the website and API share an origin. Controllers expose DTO-shaped projections and never serialize password hashes. `GymDbContext` maps 23 entities to SQL Server, including subscription lifecycle, waitlists, trainer availability, training/activity, recovery tokens, progress, gym visits, notifications, deletion requests and audit logs.

## Project structure

```text
FormaFit/
├── FormaFit.Api/
│   ├── Controllers/
│   ├── Models/
│   ├── GymDbContext.cs
│   ├── Program.cs
│   └── wwwroot/
├── FormaFit.Tests/
├── docs/
└── FormaFit.sln
```

The current scale does not justify microservices. Controllers contain the business rules; a future production iteration can extract services when independent reuse or more complex workflows justify it.

## Authentication flow

```mermaid
sequenceDiagram
    participant Browser
    participant API
    participant SQL
    Browser->>API: POST /api/auth/login
    API->>SQL: Find active member by normalized email
    API->>API: Verify password hash
    API-->>Browser: Two-hour signed JWT with member and role claims
    Browser->>API: Authorized request with bearer token
    API->>API: Validate issuer, audience, signature, lifetime and role
    API->>SQL: Query only authorized records
    API-->>Browser: DTO-shaped JSON
```

The academic frontend currently keeps the short-lived token in `sessionStorage`. The documented production direction is a same-origin HttpOnly secure-cookie/BFF session with CSRF protection.

## Database lifecycle decision

`EnsureCreated()` is retained because it is explicitly required for the initial course demonstration. It creates a new database but does not evolve an existing schema. It must not be combined with migrations as competing managers of the same database. Production should adopt controlled EF Core migrations, backups and rollback planning on a separately governed database.

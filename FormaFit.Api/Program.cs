using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using FormaFit.Api;
using FormaFit.Api.Models;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.Net;

var builder = WebApplication.CreateBuilder(args);

var connection = builder.Configuration.GetConnectionString("GymDb")
    ?? throw new InvalidOperationException("GymDb connection missing");
var secret = builder.Configuration["JWT_SECRET"]
    ?? throw new InvalidOperationException(
        "Set JWT_SECRET (at least 32 characters) using user secrets or environment variables");

if (Encoding.UTF8.GetByteCount(secret) < 32)
{
    throw new InvalidOperationException("JWT_SECRET must be at least 32 UTF-8 bytes");
}

if (!builder.Environment.IsDevelopment())
{
    if (builder.Configuration["AllowedHosts"] is null or "" or "*" ||
        builder.Configuration["AllowedHosts"]!.Contains("CHANGE-ME", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Production AllowedHosts must list the deployed host names");
    if (connection.Contains("(localdb)", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("SQL Server LocalDB is not supported in Production");
}

builder.Services.AddDbContext<GymDbContext>(options => options.UseSqlServer(connection));
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            if (!context.Request.Headers.ContainsKey("Authorization") &&
                context.Request.Cookies.TryGetValue("FormaFit.Session", out var cookieToken))
                context.Token = cookieToken;
            return Task.CompletedTask;
        }
    };
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = "FormaFit",
        ValidateAudience = true,
        ValidAudience = "FormaFit.Web",
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromMinutes(1)
    };
});
builder.Services.AddAuthorization();
builder.Services.AddSingleton<IEmailDeliveryService, EmailDeliveryService>();
builder.Services.AddHostedService<MembershipLifecycleService>();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    foreach (var value in builder.Configuration.GetSection("TrustedProxies").Get<string[]>() ?? [])
        if (IPAddress.TryParse(value, out var address)) options.KnownProxies.Add(address);
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("api", limiter =>
    {
        limiter.PermitLimit = builder.Configuration.GetValue<int?>("RateLimiting:PermitLimit")
            ?? (builder.Environment.IsDevelopment() ? 1000 : 120);
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
        limiter.AutoReplenishment = true;
    });
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
        "font-src https://fonts.gstatic.com; img-src 'self' data:; " +
        "script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
    await next();
});

app.UseHttpsRedirection();
app.UseDefaultFiles();
app.UseStaticFiles();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseRateLimiter();
app.UseAuthentication();

// Cookie-authenticated unsafe requests must originate from this same deployment.
app.Use(async (context, next) =>
{
    if (context.Request.Cookies.ContainsKey("FormaFit.Session") &&
        !context.Request.Path.StartsWithSegments("/api/auth") &&
        !HttpMethods.IsGet(context.Request.Method) &&
        !HttpMethods.IsHead(context.Request.Method) &&
        !HttpMethods.IsOptions(context.Request.Method) &&
        !context.Request.Headers.ContainsKey("Authorization"))
    {
        var origin = context.Request.Headers.Origin.ToString();
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri) ||
            !string.Equals(originUri.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "Invalid request origin" });
            return;
        }
    }
    await next();
});

app.UseAuthorization();
app.Use(async (context, next) =>
{
    await next();
    if (context.User.IsInRole("Admin") &&
        !HttpMethods.IsGet(context.Request.Method) &&
        context.Request.Path.StartsWithSegments("/api"))
    {
        app.Logger.LogInformation(
            "ADMIN_AUDIT MemberId={MemberId} Method={Method} Path={Path} Status={Status}",
            context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
            context.Request.Method,
            context.Request.Path.Value,
            context.Response.StatusCode);
    }
});
app.MapControllers().RequireRateLimiting("api");
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = registration => registration.Tags.Contains("ready")
});
app.MapFallbackToFile("index.html");

// Course Code First requirement: create a new database and all application tables from C#.
// EnsureCreated does not evolve an existing schema. Production deployments should use
// a separately planned EF Core migrations strategy and must never delete user data.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
    if (builder.Configuration.GetValue("Database:UseEnsureCreated", true))
        db.Database.EnsureCreated();

    if (!db.MembershipPlans.Any())
    {
        db.MembershipPlans.AddRange(
            new MembershipPlan
            {
                Name = "Starter",
                Price = 29.00m,
                DurationDays = 30,
                Description = "Gym access and flexible training"
            },
            new MembershipPlan
            {
                Name = "Plus",
                Price = 49.00m,
                DurationDays = 30,
                Description = "Classes and gym access"
            },
            new MembershipPlan
            {
                Name = "Elite",
                Price = 79.00m,
                DurationDays = 30,
                Description = "All access and priority sessions"
            });
        db.SaveChanges();
    }

    if (!db.GymClasses.Any())
    {
        db.GymClasses.AddRange(
            new GymClass
            {
                Name = "Strength & Conditioning",
                Description = "Build power and confidence",
                Level = ClassLevel.AllLevels
            },
            new GymClass
            {
                Name = "Yoga Flow",
                Description = "Mobility, breath and balance",
                Level = ClassLevel.Beginner
            },
            new GymClass
            {
                Name = "HIIT Circuit",
                Description = "High energy group training",
                Level = ClassLevel.Intermediate
            });
        db.SaveChanges();
    }

    if (app.Environment.IsDevelopment())
    {
        var adminEmail = builder.Configuration["DEVELOPMENT_ADMIN_EMAIL"]?.Trim().ToLowerInvariant();
        var adminPassword = builder.Configuration["DEVELOPMENT_ADMIN_PASSWORD"];
        if (!string.IsNullOrWhiteSpace(adminEmail) && !string.IsNullOrWhiteSpace(adminPassword))
        {
            if (adminPassword.Length < 12)
            {
                throw new InvalidOperationException(
                    "DEVELOPMENT_ADMIN_PASSWORD must contain at least 12 characters");
            }

            var existingAdmin = db.Members.SingleOrDefault(x => x.Email == adminEmail);
            if (existingAdmin is null)
            {
                var admin = new Member
                {
                    FirstName = "Development",
                    LastName = "Administrator",
                    Email = adminEmail,
                    Role = Role.Admin
                };
                admin.PasswordHash = new PasswordHasher<Member>().HashPassword(admin, adminPassword);
                db.Members.Add(admin);
                db.SaveChanges();
            }
            else if (existingAdmin.Role != Role.Admin)
            {
                throw new InvalidOperationException(
                    "The configured development administrator email already belongs to a non-admin account");
            }
        }

        var trainerEmail = builder.Configuration["DEVELOPMENT_TRAINER_EMAIL"]?.Trim().ToLowerInvariant();
        var trainerPassword = builder.Configuration["DEVELOPMENT_TRAINER_PASSWORD"];
        if (!string.IsNullOrWhiteSpace(trainerEmail) && !string.IsNullOrWhiteSpace(trainerPassword))
        {
            if (trainerPassword.Length < 12)
            {
                throw new InvalidOperationException(
                    "DEVELOPMENT_TRAINER_PASSWORD must contain at least 12 characters");
            }

            var trainerMember = db.Members.SingleOrDefault(x => x.Email == trainerEmail);
            if (trainerMember is null)
            {
                trainerMember = new Member
                {
                    FirstName = "Development",
                    LastName = "Trainer",
                    Email = trainerEmail,
                    Role = Role.Trainer
                };
                trainerMember.PasswordHash = new PasswordHasher<Member>()
                    .HashPassword(trainerMember, trainerPassword);
                db.Members.Add(trainerMember);
                db.SaveChanges();
            }
            else if (trainerMember.Role != Role.Trainer)
            {
                throw new InvalidOperationException(
                    "The configured development trainer email already belongs to a non-trainer account");
            }

            var trainerProfile = db.Trainers.SingleOrDefault(x => x.Email == trainerEmail);
            if (trainerProfile is null)
            {
                db.Trainers.Add(new Trainer
                {
                    FullName = $"{trainerMember.FirstName} {trainerMember.LastName}",
                    Email = trainerEmail,
                    Specialty = "Strength and conditioning",
                    MemberId = trainerMember.Id
                });
                db.SaveChanges();
            }
            else if (trainerProfile.MemberId != trainerMember.Id)
            {
                throw new InvalidOperationException(
                    "The configured development trainer profile is linked to a different account");
            }
        }
    }
}

app.Run();

public partial class Program;

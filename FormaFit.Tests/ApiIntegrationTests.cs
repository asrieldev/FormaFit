using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FormaFit.Api;
using FormaFit.Api.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FormaFit.Tests;

public sealed class FormaFitFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _databaseName = $"FormaFitTests_{Guid.NewGuid():N}";
    private readonly string? _previousSecret;
    private readonly string? _previousConnection;

    public FormaFitFactory()
    {
        _previousSecret = Environment.GetEnvironmentVariable("JWT_SECRET");
        _previousConnection = Environment.GetEnvironmentVariable("ConnectionStrings__GymDb");
        Environment.SetEnvironmentVariable(
            "JWT_SECRET",
            "FormaFit-Integration-Test-Secret-Only-2026");
        Environment.SetEnvironmentVariable(
            "ConnectionStrings__GymDb",
            $"Server=(localdb)\\mssqllocaldb;Database={_databaseName};Trusted_Connection=True;TrustServerCertificate=True");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public new async Task DisposeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
        await db.Database.EnsureDeletedAsync();
        await base.DisposeAsync();
        Environment.SetEnvironmentVariable("JWT_SECRET", _previousSecret);
        Environment.SetEnvironmentVariable("ConnectionStrings__GymDb", _previousConnection);
    }
}

public class ApiIntegrationTests(FormaFitFactory factory) : IClassFixture<FormaFitFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Public_catalog_is_seeded()
    {
        var plans = await _client.GetFromJsonAsync<List<PlanResponse>>("/api/plans");
        var classes = await _client.GetFromJsonAsync<List<ClassResponse>>("/api/classes");
        var trainers = await _client.GetAsync("/api/trainers");

        Assert.Equal(3, plans?.Count);
        Assert.Equal(3, classes?.Count);
        Assert.Equal(HttpStatusCode.OK, trainers.StatusCode);
    }

    [Fact]
    public async Task Private_endpoint_rejects_anonymous_requests()
    {
        var response = await _client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Registration_login_and_profile_round_trip()
    {
        var email = $"member-{Guid.NewGuid():N}@example.test";
        var registration = await _client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Amina",
            lastName = "Martin",
            email,
            password = "Strong-Test-Password-2026!"
        });
        Assert.Equal(HttpStatusCode.OK, registration.StatusCode);

        var login = await _client.PostAsJsonAsync("/api/auth/login", new
        {
            email,
            password = "Strong-Test-Password-2026!"
        });
        login.EnsureSuccessStatusCode();
        var session = await login.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.NotNull(session?.Token);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
        var profile = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        var member = await profile.Content.ReadFromJsonAsync<MemberResponse>();
        Assert.Equal(email, member?.Email);
        Assert.Equal("Amina", member?.FirstName);
    }

    [Fact]
    public async Task Incorrect_password_is_rejected()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login", new
        {
            email = "nobody@example.test",
            password = "Definitely-Wrong-Password"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_registration_is_rejected()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "",
            lastName = "",
            email = "not-an-email",
            password = "short"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Booking_requires_membership_and_rejects_duplicates()
    {
        var (memberId, jwt) = await RegisterAndLoginAsync();
        int sessionId;
        int planId;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var gymClass = await db.GymClasses.FirstAsync();
            var trainer = new Trainer
            {
                FullName = "Test Coach",
                Email = $"coach-{Guid.NewGuid():N}@example.test",
                Specialty = "Integration testing"
            };
            db.Trainers.Add(trainer);
            await db.SaveChangesAsync();

            var session = new ClassSession
            {
                GymClassId = gymClass.Id,
                TrainerId = trainer.Id,
                StartsAt = DateTime.UtcNow.AddDays(2),
                Capacity = 5,
                Room = "Test Studio"
            };
            db.ClassSessions.Add(session);
            await db.SaveChangesAsync();
            sessionId = session.Id;
            planId = await db.MembershipPlans.Select(x => x.Id).FirstAsync();
        }

        using var firstRequest = AuthorizedPost($"/api/sessions/{sessionId}/book", jwt);
        var withoutMembership = await _client.SendAsync(firstRequest);
        Assert.Equal(HttpStatusCode.BadRequest, withoutMembership.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            db.Memberships.Add(new Membership
            {
                MemberId = memberId,
                PlanId = planId,
                StartsOn = DateOnly.FromDateTime(DateTime.UtcNow),
                EndsOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(29)),
                Status = MembershipStatus.Active
            });
            await db.SaveChangesAsync();
        }

        using var secondRequest = AuthorizedPost($"/api/sessions/{sessionId}/book", jwt);
        var booked = await _client.SendAsync(secondRequest);
        Assert.Equal(HttpStatusCode.OK, booked.StatusCode);

        using var duplicateRequest = AuthorizedPost($"/api/sessions/{sessionId}/book", jwt);
        var duplicate = await _client.SendAsync(duplicateRequest);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Member_cannot_access_administrator_endpoints()
    {
        var (_, jwt) = await RegisterAndLoginAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/overview");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Administrator_can_create_membership_and_record_valid_payment()
    {
        var (_, adminToken) = await RegisterAndLoginAsAsync(Role.Admin);
        var (memberId, memberToken) = await RegisterAndLoginAsync();
        int planId;
        decimal planPrice;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var plan = await db.MembershipPlans.AsNoTracking().FirstAsync();
            planId = plan.Id;
            planPrice = plan.Price;
        }

        using var adminClient = factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", adminToken);
        var membershipResponse = await adminClient.PostAsJsonAsync("/api/memberships", new
        {
            memberId,
            planId,
            startsOn = DateOnly.FromDateTime(DateTime.UtcNow)
        });
        membershipResponse.EnsureSuccessStatusCode();
        var membership = await membershipResponse.Content.ReadFromJsonAsync<IdResponse>();

        var invalidPayment = await adminClient.PostAsJsonAsync("/api/payments", new
        {
            membershipId = membership!.Id,
            amount = planPrice - 1,
            method = "Card"
        });
        Assert.Equal(HttpStatusCode.BadRequest, invalidPayment.StatusCode);

        var validPayment = await adminClient.PostAsJsonAsync("/api/payments", new
        {
            membershipId = membership.Id,
            amount = planPrice,
            method = "Card"
        });
        Assert.Equal(HttpStatusCode.OK, validPayment.StatusCode);

        using var memberClient = factory.CreateClient();
        memberClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", memberToken);
        var memberships = await memberClient.GetFromJsonAsync<List<MembershipResponse>>(
            "/api/my/memberships");
        var payments = await memberClient.GetFromJsonAsync<List<PaymentResponse>>(
            "/api/my/payments");
        Assert.Contains(memberships!, x => x.Status == "Active");
        Assert.Contains(payments!, x => x.Amount == planPrice && x.Status == "Paid");
    }

    [Fact]
    public async Task Session_capacity_is_enforced()
    {
        var (firstMemberId, firstToken) = await RegisterAndLoginAsync();
        var (secondMemberId, secondToken) = await RegisterAndLoginAsync();
        await ActivateMembershipAsync(firstMemberId);
        await ActivateMembershipAsync(secondMemberId);
        var sessionId = await CreateSessionAsync(capacity: 1);

        using var first = AuthorizedPost($"/api/sessions/{sessionId}/book", firstToken);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(first)).StatusCode);

        using var second = AuthorizedPost($"/api/sessions/{sessionId}/book", secondToken);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.SendAsync(second)).StatusCode);
    }

    [Fact]
    public async Task Concurrent_booking_attempts_cannot_overbook_a_session()
    {
        var (firstMemberId, firstToken) = await RegisterAndLoginAsync();
        var (secondMemberId, secondToken) = await RegisterAndLoginAsync();
        await ActivateMembershipAsync(firstMemberId);
        await ActivateMembershipAsync(secondMemberId);
        var sessionId = await CreateSessionAsync(capacity: 1);

        using var first = AuthorizedPost($"/api/sessions/{sessionId}/book", firstToken);
        using var second = AuthorizedPost($"/api/sessions/{sessionId}/book", secondToken);
        var responses = await Task.WhenAll(
            _client.SendAsync(first),
            _client.SendAsync(second));

        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.Equal(1, await db.Bookings.CountAsync(booking =>
            booking.SessionId == sessionId && booking.Status != BookingStatus.Cancelled));
    }

    [Fact]
    public async Task Expired_membership_cannot_book_but_membership_ending_today_can()
    {
        var (expiredMemberId, expiredToken) = await RegisterAndLoginAsync();
        var (validMemberId, validToken) = await RegisterAndLoginAsync();
        var sessionId = await CreateSessionAsync(capacity: 2);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var planId = await db.MembershipPlans.Select(plan => plan.Id).FirstAsync();
            db.Memberships.AddRange(
                new Membership
                {
                    MemberId = expiredMemberId,
                    PlanId = planId,
                    StartsOn = today.AddDays(-30),
                    EndsOn = today.AddDays(-1),
                    Status = MembershipStatus.Active
                },
                new Membership
                {
                    MemberId = validMemberId,
                    PlanId = planId,
                    StartsOn = today.AddDays(-29),
                    EndsOn = today,
                    Status = MembershipStatus.Active
                });
            await db.SaveChangesAsync();
        }

        using var expiredRequest = AuthorizedPost($"/api/sessions/{sessionId}/book", expiredToken);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.SendAsync(expiredRequest)).StatusCode);

        using var validRequest = AuthorizedPost($"/api/sessions/{sessionId}/book", validToken);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(validRequest)).StatusCode);
    }

    [Fact]
    public async Task Member_can_cancel_own_future_booking()
    {
        var (memberId, token) = await RegisterAndLoginAsync();
        await ActivateMembershipAsync(memberId);
        var sessionId = await CreateSessionAsync();

        using var bookingRequest = AuthorizedPost($"/api/sessions/{sessionId}/book", token);
        (await _client.SendAsync(bookingRequest)).EnsureSuccessStatusCode();

        using var memberClient = factory.CreateClient();
        memberClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);
        var bookings = await memberClient.GetFromJsonAsync<List<BookingResponse>>(
            "/api/my/bookings");
        var cancellation = await memberClient.PostAsync(
            $"/api/bookings/{bookings!.Single(x => x.Status == "Confirmed").Id}/cancel", null);

        Assert.Equal(HttpStatusCode.OK, cancellation.StatusCode);
        var updated = await memberClient.GetFromJsonAsync<List<BookingResponse>>(
            "/api/my/bookings");
        Assert.Contains(updated!, x => x.Status == "Cancelled");
    }

    [Fact]
    public async Task Trainer_can_check_in_only_assigned_session()
    {
        var (assignedMemberId, assignedToken) = await RegisterAndLoginAsAsync(Role.Trainer);
        var (otherTrainerMemberId, otherTrainerToken) = await RegisterAndLoginAsAsync(Role.Trainer);
        var (memberId, memberToken) = await RegisterAndLoginAsync();
        await ActivateMembershipAsync(memberId);
        int sessionId;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var assignedTrainer = new Trainer
            {
                FullName = "Assigned Coach",
                Email = $"assigned-{Guid.NewGuid():N}@example.test",
                Specialty = "Strength",
                MemberId = assignedMemberId
            };
            var otherTrainer = new Trainer
            {
                FullName = "Other Coach",
                Email = $"other-{Guid.NewGuid():N}@example.test",
                Specialty = "Mobility",
                MemberId = otherTrainerMemberId
            };
            db.Trainers.AddRange(assignedTrainer, otherTrainer);
            await db.SaveChangesAsync();
            var gymClassId = await db.GymClasses.Select(x => x.Id).FirstAsync();
            var session = new ClassSession
            {
                GymClassId = gymClassId,
                TrainerId = assignedTrainer.Id,
                StartsAt = DateTime.UtcNow.AddMinutes(30),
                Capacity = 5,
                Room = "Role Test Studio"
            };
            db.ClassSessions.Add(session);
            await db.SaveChangesAsync();
            sessionId = session.Id;
        }

        using var book = AuthorizedPost($"/api/sessions/{sessionId}/book", memberToken);
        (await _client.SendAsync(book)).EnsureSuccessStatusCode();
        int bookingId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            bookingId = await db.Bookings.Where(x => x.MemberId == memberId && x.SessionId == sessionId)
                .Select(x => x.Id).SingleAsync();
        }

        using var forbidden = AuthorizedPost($"/api/bookings/{bookingId}/checkin", otherTrainerToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(forbidden)).StatusCode);

        using var allowed = AuthorizedPost($"/api/bookings/{bookingId}/checkin", assignedToken);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(allowed)).StatusCode);

        using var attendanceRequest = new HttpRequestMessage(HttpMethod.Get, "/api/my/attendance");
        attendanceRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", memberToken);
        var attendance = await (await _client.SendAsync(attendanceRequest)).Content
            .ReadFromJsonAsync<List<BookingResponse>>();
        Assert.Contains(attendance!, item => item.Id == bookingId && item.Status == "CheckedIn");
    }

    [Fact]
    public void Database_model_contains_complete_entities_and_expected_relationships()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
        var entityTypes = db.Model.GetEntityTypes().ToList();

        Assert.Equal(23, entityTypes.Count);
        Assert.Equal(25, entityTypes.SelectMany(entity => entity.GetForeignKeys()).Count());
    }

    [Fact]
    public async Task Data_persists_across_database_contexts()
    {
        var email = $"persistence-{Guid.NewGuid():N}@example.test";

        using (var writeScope = factory.Services.CreateScope())
        {
            var db = writeScope.ServiceProvider.GetRequiredService<GymDbContext>();
            db.Members.Add(new Member
            {
                FirstName = "Persistence",
                LastName = "Check",
                Email = email,
                PasswordHash = "test-only-hash",
                Role = Role.Member
            });
            await db.SaveChangesAsync();
        }

        using var readScope = factory.Services.CreateScope();
        var readDb = readScope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.True(await readDb.Members.AnyAsync(member => member.Email == email));
    }

    [Fact]
    public async Task Member_can_request_one_pending_membership_from_the_catalog()
    {
        var (_, token) = await RegisterAndLoginAsync();
        var plan = (await _client.GetFromJsonAsync<List<PlanResponse>>("/api/plans"))!.First();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/my/memberships")
        {
            Content = JsonContent.Create(new { planId = plan.Id })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();

        using var duplicateRequest = new HttpRequestMessage(HttpMethod.Post, "/api/my/memberships")
        {
            Content = JsonContent.Create(new { planId = plan.Id })
        };
        duplicateRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var duplicate = await _client.SendAsync(duplicateRequest);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        using var listRequest = new HttpRequestMessage(HttpMethod.Get, "/api/my/memberships");
        listRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var memberships = await (await _client.SendAsync(listRequest)).Content
            .ReadFromJsonAsync<List<MembershipResponse>>();
        Assert.Contains(memberships!, membership => membership.Status == "Pending");
    }

    [Fact]
    public async Task Health_endpoints_report_live_and_database_ready()
    {
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/health/ready")).StatusCode);
    }

    [Fact]
    public async Task Browser_cookie_authentication_requires_same_origin_for_unsafe_requests()
    {
        using var browser = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true
        });
        var email = $"cookie-{Guid.NewGuid():N}@example.test";
        var password = "Strong-Cookie-Password-2026!";
        (await browser.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Cookie", lastName = "Member", email, password
        })).EnsureSuccessStatusCode();
        (await browser.PostAsJsonAsync("/api/auth/login", new { email, password }))
            .EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/me")).StatusCode);

        var blocked = await browser.PutAsJsonAsync("/api/me", new
        {
            firstName = "Blocked", lastName = "Origin", phone = "123"
        });
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);

        using var allowedRequest = new HttpRequestMessage(HttpMethod.Put, "/api/me")
        {
            Content = JsonContent.Create(new
            {
                firstName = "Allowed", lastName = "Origin", phone = "123"
            })
        };
        allowedRequest.Headers.Add("Origin", "http://localhost");
        Assert.Equal(HttpStatusCode.NoContent,
            (await browser.SendAsync(allowedRequest)).StatusCode);
    }

    [Fact]
    public async Task Administrator_can_create_catalog_records_and_control_membership_status()
    {
        var (_, adminToken) = await RegisterAndLoginAsAsync(Role.Admin);
        var (memberId, _) = await RegisterAndLoginAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
        var planId = await db.MembershipPlans.Select(x => x.Id).FirstAsync();
        var membership = new Membership
        {
            MemberId = memberId, PlanId = planId,
            StartsOn = DateOnly.FromDateTime(DateTime.UtcNow),
            EndsOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(29)),
            Status = MembershipStatus.Pending
        };
        db.Memberships.Add(membership);
        await db.SaveChangesAsync();

        using var planRequest = new HttpRequestMessage(HttpMethod.Post, "/api/admin/plans")
        {
            Content = JsonContent.Create(new
            {
                name = $"Test Plan {Guid.NewGuid():N}", price = 35m,
                durationDays = 30, description = "Integration test plan"
            })
        };
        planRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.Created, (await _client.SendAsync(planRequest)).StatusCode);

        using var classRequest = new HttpRequestMessage(HttpMethod.Post, "/api/admin/classes")
        {
            Content = JsonContent.Create(new
            {
                name = $"Test Class {Guid.NewGuid():N}", description = "Integration test class",
                level = "Beginner", durationMinutes = 45
            })
        };
        classRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.Created, (await _client.SendAsync(classRequest)).StatusCode);

        using var activateRequest = new HttpRequestMessage(
            HttpMethod.Put, $"/api/admin/memberships/{membership.Id}/status")
        {
            Content = JsonContent.Create(new { status = "Active" })
        };
        activateRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.SendAsync(activateRequest)).StatusCode);

        using var reportRequest = new HttpRequestMessage(HttpMethod.Get, "/api/admin/reports/summary");
        reportRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(reportRequest)).StatusCode);

        db.MembershipPlans.RemoveRange(await db.MembershipPlans
            .Where(x => x.Name.StartsWith("Test Plan ")).ToListAsync());
        db.GymClasses.RemoveRange(await db.GymClasses
            .Where(x => x.Name.StartsWith("Test Class ")).ToListAsync());
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Member_can_export_data_and_change_password_with_current_password()
    {
        var email = $"security-{Guid.NewGuid():N}@example.test";
        var oldPassword = "Old-Strong-Password-2026!";
        var newPassword = "New-Strong-Password-2026!";
        (await _client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Secure", lastName = "Member", email, password = oldPassword
        })).EnsureSuccessStatusCode();
        var login = await _client.PostAsJsonAsync("/api/auth/login", new { email, password = oldPassword });
        var session = await login.Content.ReadFromJsonAsync<LoginResponse>();

        using var exportRequest = new HttpRequestMessage(HttpMethod.Get, "/api/me/export");
        exportRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(exportRequest)).StatusCode);

        using var changeRequest = new HttpRequestMessage(HttpMethod.Post, "/api/me/change-password")
        {
            Content = JsonContent.Create(new { currentPassword = oldPassword, newPassword })
        };
        changeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(changeRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.PostAsJsonAsync("/api/auth/login", new { email, password = oldPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await _client.PostAsJsonAsync("/api/auth/login", new { email, password = newPassword })).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await _client.GetAsync("/api/sessions?search=Yoga&level=Beginner")).StatusCode);
    }

    [Fact]
    public async Task Development_demo_checkout_activates_pending_membership_without_real_payment_data()
    {
        var (memberId, token) = await RegisterAndLoginAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
        var planId = await db.MembershipPlans.Select(x => x.Id).FirstAsync();
        var membership = new Membership
        {
            MemberId = memberId, PlanId = planId,
            StartsOn = DateOnly.FromDateTime(DateTime.UtcNow),
            EndsOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(29)),
            Status = MembershipStatus.Pending
        };
        db.Memberships.Add(membership);
        await db.SaveChangesAsync();

        using var checkout = AuthorizedPost(
            $"/api/my/memberships/{membership.Id}/simulate-payment", token);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(checkout)).StatusCode);
        await db.Entry(membership).ReloadAsync();
        Assert.Equal(MembershipStatus.Active, membership.Status);
        Assert.True(await db.Payments.AnyAsync(x => x.MembershipId == membership.Id &&
            x.Method == PaymentMethod.Simulated && x.Status == PaymentStatus.Paid));

        using var dashboardRequest = new HttpRequestMessage(HttpMethod.Get, "/api/my/dashboard");
        dashboardRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var dashboardResponse = await _client.SendAsync(dashboardRequest);
        dashboardResponse.EnsureSuccessStatusCode();
        var dashboard = await dashboardResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("Active", dashboard.GetProperty("membership").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Member_can_create_plan_and_add_exercise()
    {
        var (_, token) = await RegisterAndLoginAsync();
        var start = DateOnly.FromDateTime(DateTime.UtcNow);
        var created = await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/my/workout-plans", token, new
        {
            title = "Startup strength", goal = "Build consistent full-body strength",
            startsOn = start, endsOn = start.AddDays(28)
        });
        created.EnsureSuccessStatusCode();
        var plan = await created.Content.ReadFromJsonAsync<IdResponse>();

        var exercise = await SendAuthorizedJsonAsync(HttpMethod.Post,
            $"/api/my/workout-plans/{plan!.Id}/exercises", token, new
            {
                name = "Goblet squat", category = "Strength", sets = 3, reps = 10,
                durationMinutes = 0, notes = "Controlled tempo", sortOrder = 1
            });
        exercise.EnsureSuccessStatusCode();

        var plans = await SendAuthorizedAsync(HttpMethod.Get, "/api/my/workout-plans", token);
        plans.EnsureSuccessStatusCode();
        var json = await plans.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("Goblet squat", json[0].GetProperty("exercises")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Member_can_schedule_complete_and_track_detailed_workout()
    {
        var (_, token) = await RegisterAndLoginAsync();
        var scheduled = await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/my/workouts", token, new
        {
            title = "Independent strength session", workoutPlanId = (int?)null,
            scheduledFor = DateTime.UtcNow.AddHours(2), notes = "Focus on technique"
        });
        scheduled.EnsureSuccessStatusCode();
        var workout = await scheduled.Content.ReadFromJsonAsync<IdResponse>();

        (await SendAuthorizedAsync(HttpMethod.Post, $"/api/my/workouts/{workout!.Id}/start", token))
            .EnsureSuccessStatusCode();
        var completed = await SendAuthorizedJsonAsync(HttpMethod.Post,
            $"/api/my/workouts/{workout.Id}/complete", token, new
            {
                durationMinutes = 45, caloriesBurned = 310, perceivedEffort = 7,
                notes = "Good energy", exercises = new[]
                {
                    new { exerciseName = "Deadlift", setsCompleted = 4, repsCompleted = 6,
                        weightKg = 60m, distanceKm = 0m, durationMinutes = 20, notes = "Clean reps" }
                }
            });
        completed.EnsureSuccessStatusCode();

        var summary = await SendAuthorizedAsync(HttpMethod.Get, "/api/my/activity-summary", token);
        summary.EnsureSuccessStatusCode();
        var json = await summary.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal(1, json.GetProperty("completedWorkouts").GetInt32());
        Assert.Equal(45, json.GetProperty("totalMinutes").GetInt32());
        Assert.Equal(310, json.GetProperty("totalCalories").GetInt32());
    }

    [Fact]
    public async Task Trainer_appointment_requires_membership_and_prevents_conflicts()
    {
        var (memberId, token) = await RegisterAndLoginAsync();
        int trainerId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var trainer = new Trainer
            {
                FullName = "Personal Coach", Email = $"personal-{Guid.NewGuid():N}@example.test",
                Specialty = "Personal training"
            };
            db.Trainers.Add(trainer);
            await db.SaveChangesAsync();
            trainerId = trainer.Id;
        }
        var startsAt = DateTime.UtcNow.AddDays(4).Date.AddHours(14);
        var payload = new { trainerId, startsAt, durationMinutes = 60, goal = "Movement assessment", notes = "Knee mobility" };
        Assert.Equal(HttpStatusCode.BadRequest,
            (await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/my/trainer-appointments", token, payload)).StatusCode);

        await ActivateMembershipAsync(memberId);
        var booked = await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/my/trainer-appointments", token, payload);
        booked.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,
            (await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/my/trainer-appointments", token, payload)).StatusCode);
        var appointment = await booked.Content.ReadFromJsonAsync<IdResponse>();
        Assert.Equal(HttpStatusCode.NoContent,
            (await SendAuthorizedAsync(HttpMethod.Post,
                $"/api/my/trainer-appointments/{appointment!.Id}/cancel", token)).StatusCode);
    }

    [Fact]
    public async Task Member_can_cancel_resume_and_schedule_plan_change()
    {
        var (memberId, token) = await RegisterAndLoginAsync();
        await ActivateMembershipAsync(memberId);
        int membershipId;
        int replacementPlanId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            membershipId = await db.Memberships.Where(x => x.MemberId == memberId).Select(x => x.Id).SingleAsync();
            var currentPlanId = await db.Memberships.Where(x => x.Id == membershipId).Select(x => x.PlanId).SingleAsync();
            replacementPlanId = await db.MembershipPlans.Where(x => x.Id != currentPlanId).Select(x => x.Id).FirstAsync();
        }

        var cancel = await SendAuthorizedJsonAsync(HttpMethod.Post,
            $"/api/my/memberships/{membershipId}/cancel", token, new { atPeriodEnd = true });
        cancel.EnsureSuccessStatusCode();
        (await SendAuthorizedAsync(HttpMethod.Post,
            $"/api/my/memberships/{membershipId}/resume", token)).EnsureSuccessStatusCode();
        var changed = await SendAuthorizedJsonAsync(HttpMethod.Post,
            $"/api/my/memberships/{membershipId}/change-plan", token, new { planId = replacementPlanId });
        changed.EnsureSuccessStatusCode();
        var replacement = await changed.Content.ReadFromJsonAsync<IdResponse>();

        using var verifyScope = factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<GymDbContext>();
        var current = await verify.Memberships.FindAsync(membershipId);
        var next = await verify.Memberships.FindAsync(replacement!.Id);
        Assert.True(current!.CancelAtPeriodEnd);
        Assert.False(current.AutoRenew);
        Assert.Equal(MembershipStatus.Pending, next!.Status);
        Assert.Equal(current.EndsOn.AddDays(1), next.StartsOn);
    }

    [Fact]
    public async Task Cancelling_class_booking_promotes_first_waitlisted_member()
    {
        var (firstId, firstToken) = await RegisterAndLoginAsync();
        var (secondId, secondToken) = await RegisterAndLoginAsync();
        await ActivateMembershipAsync(firstId);
        await ActivateMembershipAsync(secondId);
        var sessionId = await CreateSessionAsync(1);
        (await SendAuthorizedAsync(HttpMethod.Post, $"/api/sessions/{sessionId}/book", firstToken))
            .EnsureSuccessStatusCode();
        (await SendAuthorizedAsync(HttpMethod.Post, $"/api/sessions/{sessionId}/waitlist", secondToken))
            .EnsureSuccessStatusCode();
        int bookingId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            bookingId = await db.Bookings.Where(x => x.MemberId == firstId && x.SessionId == sessionId)
                .Select(x => x.Id).SingleAsync();
        }
        (await SendAuthorizedAsync(HttpMethod.Post, $"/api/bookings/{bookingId}/cancel", firstToken))
            .EnsureSuccessStatusCode();

        using var verifyScope = factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.True(await verify.Bookings.AnyAsync(x => x.MemberId == secondId &&
            x.SessionId == sessionId && x.Status == BookingStatus.Confirmed));
        Assert.True(await verify.SessionWaitlistEntries.AnyAsync(x => x.MemberId == secondId &&
            x.SessionId == sessionId && x.Status == WaitlistStatus.Promoted));
    }

    [Fact]
    public async Task Member_can_track_goal_and_body_measurement()
    {
        var (_, token) = await RegisterAndLoginAsync();
        var goalResponse = await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/my/goals", token, new
        {
            title = "Run a faster 5K", metric = "5K time", startValue = 32m,
            currentValue = 32m, targetValue = 27m, unit = "minutes",
            targetDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(3))
        });
        goalResponse.EnsureSuccessStatusCode();
        var goal = await goalResponse.Content.ReadFromJsonAsync<IdResponse>();
        Assert.Equal(HttpStatusCode.NoContent, (await SendAuthorizedJsonAsync(HttpMethod.Put,
            $"/api/my/goals/{goal!.Id}", token, new
            {
                currentValue = 27m, targetDate = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(3)),
                markAchieved = true
            })).StatusCode);

        var measurement = await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/my/measurements", token, new
        {
            recordedAt = DateTime.UtcNow, weightKg = 74.5m, bodyFatPercent = 18m,
            waistCm = 82m, chestCm = (decimal?)null, hipsCm = (decimal?)null, notes = "Morning measurement"
        });
        measurement.EnsureSuccessStatusCode();
        var goals = await SendAuthorizedAsync(HttpMethod.Get, "/api/my/goals", token);
        goals.EnsureSuccessStatusCode();
        var json = await goals.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("Achieved", json[0].GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK,
            (await SendAuthorizedAsync(HttpMethod.Get, "/api/my/measurements", token)).StatusCode);
    }

    [Fact]
    public async Task Trainer_availability_returns_conflict_free_slots()
    {
        int trainerId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var trainer = new Trainer
            {
                FullName = "Availability Coach", Email = $"availability-{Guid.NewGuid():N}@example.test",
                Specialty = "Scheduling"
            };
            db.Trainers.Add(trainer); await db.SaveChangesAsync(); trainerId = trainer.Id;
        }
        var date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));
        var response = await _client.GetAsync($"/api/trainers/{trainerId}/availability?date={date:yyyy-MM-dd}&durationMinutes=60");
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.True(json.GetProperty("slots").GetArrayLength() > 0);
    }

    [Fact]
    public async Task Development_password_recovery_resets_password_once()
    {
        var email = $"recovery-{Guid.NewGuid():N}@example.test";
        var oldPassword = "Recovery-Old-Password-2026!";
        var newPassword = "Recovery-New-Password-2026!";
        (await _client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Recovery", lastName = "Member", email, password = oldPassword
        })).EnsureSuccessStatusCode();
        var forgot = await _client.PostAsJsonAsync("/api/auth/forgot-password", new { email });
        Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        var body = await forgot.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var token = body.GetProperty("developmentResetToken").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));
        (await _client.PostAsJsonAsync("/api/auth/reset-password", new
        {
            email, token, newPassword
        })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _client.PostAsJsonAsync("/api/auth/login", new { email, password = oldPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await _client.PostAsJsonAsync("/api/auth/login", new { email, password = newPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _client.PostAsJsonAsync("/api/auth/reset-password", new { email, token, newPassword = oldPassword })).StatusCode);
    }

    [Fact]
    public async Task Digital_access_pass_is_single_use_and_updates_occupancy()
    {
        var (memberId, memberToken) = await RegisterAndLoginAsync();
        var (_, staffToken) = await RegisterAndLoginAsAsync(Role.Trainer);
        await ActivateMembershipAsync(memberId);
        var passResponse = await SendAuthorizedAsync(HttpMethod.Get, "/api/my/access-pass", memberToken);
        passResponse.EnsureSuccessStatusCode();
        var pass = await passResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var accessToken = pass.GetProperty("token").GetString();
        var checkin = await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/access/checkin", staffToken,
            new { token = accessToken });
        checkin.EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict,
            (await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/access/checkin", staffToken,
                new { token = accessToken })).StatusCode);
        var occupied = await _client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/occupancy");
        Assert.True(occupied.GetProperty("current").GetInt32() >= 1);
        Assert.Equal(HttpStatusCode.NoContent,
            (await SendAuthorizedAsync(HttpMethod.Post, "/api/my/access/checkout", memberToken)).StatusCode);
    }

    [Fact]
    public async Task Trainer_can_manage_working_hours_and_time_off()
    {
        var (trainerMemberId, token) = await RegisterAndLoginAsAsync(Role.Trainer);
        int trainerId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var trainer = new Trainer
            {
                FullName = "Schedule Owner", Email = $"schedule-{Guid.NewGuid():N}@example.test",
                Specialty = "Personal training", MemberId = trainerMemberId
            };
            db.Trainers.Add(trainer); await db.SaveChangesAsync(); trainerId = trainer.Id;
        }
        var date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5));
        var rule = await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/trainer/availability-rules", token, new
        {
            trainerId = (int?)null, dayOfWeek = date.DayOfWeek, startsAt = "10:00:00", endsAt = "12:00:00"
        });
        rule.EnsureSuccessStatusCode();
        var off = await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/trainer/time-off", token, new
        {
            trainerId = (int?)null,
            startsAt = date.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc),
            endsAt = date.ToDateTime(new TimeOnly(11, 0), DateTimeKind.Utc), reason = "Team meeting"
        });
        off.EnsureSuccessStatusCode();
        var availability = await _client.GetFromJsonAsync<System.Text.Json.JsonElement>(
            $"/api/trainers/{trainerId}/availability?date={date:yyyy-MM-dd}&durationMinutes=60");
        Assert.Single(availability.GetProperty("slots").EnumerateArray());
    }

    [Fact]
    public async Task Administrator_can_record_refund_and_close_membership()
    {
        var (_, adminToken) = await RegisterAndLoginAsAsync(Role.Admin);
        var (memberId, _) = await RegisterAndLoginAsync();
        int paymentId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var plan = await db.MembershipPlans.FirstAsync();
            var membership = new Membership
            {
                MemberId = memberId, PlanId = plan.Id, StartsOn = DateOnly.FromDateTime(DateTime.UtcNow),
                EndsOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(29)), Status = MembershipStatus.Active
            };
            db.Memberships.Add(membership); await db.SaveChangesAsync();
            var payment = new Payment { MembershipId = membership.Id, Amount = plan.Price,
                Method = PaymentMethod.Card, Status = PaymentStatus.Paid };
            db.Payments.Add(payment); await db.SaveChangesAsync(); paymentId = payment.Id;
        }
        (await SendAuthorizedAsync(HttpMethod.Post, $"/api/admin/payments/{paymentId}/refund", adminToken))
            .EnsureSuccessStatusCode();
        using var verifyScope = factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.Equal(PaymentStatus.Refunded, (await verify.Payments.FindAsync(paymentId))!.Status);
        Assert.Equal(MembershipStatus.Cancelled,
            await verify.Payments.Where(x => x.Id == paymentId).Select(x => x.Membership.Status).SingleAsync());
    }

    [Fact]
    public async Task Administrator_can_remove_an_unpaid_membership()
    {
        var (_, adminToken) = await RegisterAndLoginAsAsync(Role.Admin);
        var (memberId, _) = await RegisterAndLoginAsync();
        int membershipId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var plan = await db.MembershipPlans.FirstAsync();
            var membership = new Membership
            {
                MemberId = memberId,
                PlanId = plan.Id,
                StartsOn = DateOnly.FromDateTime(DateTime.UtcNow),
                EndsOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(plan.DurationDays - 1)),
                Status = MembershipStatus.Pending
            };
            db.Memberships.Add(membership);
            await db.SaveChangesAsync();
            membershipId = membership.Id;
        }

        (await SendAuthorizedAsync(HttpMethod.Delete,
            $"/api/admin/memberships/{membershipId}", adminToken)).EnsureSuccessStatusCode();

        using var verifyScope = factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.False(await verify.Memberships.AnyAsync(x => x.Id == membershipId));
    }

    [Fact]
    public async Task Administrator_archives_a_paid_membership_instead_of_deleting_its_history()
    {
        var (_, adminToken) = await RegisterAndLoginAsAsync(Role.Admin);
        var (memberId, _) = await RegisterAndLoginAsync();
        int membershipId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var plan = await db.MembershipPlans.FirstAsync();
            var membership = new Membership
            {
                MemberId = memberId,
                PlanId = plan.Id,
                StartsOn = DateOnly.FromDateTime(DateTime.UtcNow),
                EndsOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(plan.DurationDays - 1)),
                Status = MembershipStatus.Active
            };
            db.Memberships.Add(membership);
            await db.SaveChangesAsync();
            db.Payments.Add(new Payment
            {
                MembershipId = membership.Id,
                Amount = plan.Price,
                Method = PaymentMethod.Card,
                Status = PaymentStatus.Paid
            });
            await db.SaveChangesAsync();
            membershipId = membership.Id;
        }

        (await SendAuthorizedAsync(HttpMethod.Delete,
            $"/api/admin/memberships/{membershipId}", adminToken)).EnsureSuccessStatusCode();

        using var verifyScope = factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<GymDbContext>();
        var archived = await verify.Memberships.Include(x => x.Payments)
            .SingleAsync(x => x.Id == membershipId);
        Assert.Equal(MembershipStatus.Cancelled, archived.Status);
        Assert.NotEmpty(archived.Payments);
        Assert.False(archived.AutoRenew);
    }

    [Fact]
    public async Task Administrator_deletes_unused_classes_and_archives_classes_with_history()
    {
        var (_, adminToken) = await RegisterAndLoginAsAsync(Role.Admin);
        int unusedClassId;
        int historicalClassId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var unused = new GymClass { Name = $"Unused {Guid.NewGuid():N}", DurationMinutes = 45 };
            var historical = new GymClass { Name = $"Historical {Guid.NewGuid():N}", DurationMinutes = 60 };
            db.GymClasses.AddRange(unused, historical);
            await db.SaveChangesAsync();
            var trainerId = await db.Trainers.Select(x => x.Id).FirstAsync();
            db.ClassSessions.Add(new ClassSession
            {
                GymClassId = historical.Id,
                TrainerId = trainerId,
                StartsAt = DateTime.UtcNow.AddDays(14),
                Capacity = 10,
                Room = "Archive Test Studio"
            });
            await db.SaveChangesAsync();
            unusedClassId = unused.Id;
            historicalClassId = historical.Id;
        }

        (await SendAuthorizedAsync(HttpMethod.Delete,
            $"/api/admin/classes/{unusedClassId}", adminToken)).EnsureSuccessStatusCode();
        (await SendAuthorizedAsync(HttpMethod.Delete,
            $"/api/admin/classes/{historicalClassId}", adminToken)).EnsureSuccessStatusCode();

        using var verifyScope = factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.False(await verify.GymClasses.AnyAsync(x => x.Id == unusedClassId));
        Assert.False((await verify.GymClasses.FindAsync(historicalClassId))!.IsActive);
        Assert.True(await verify.ClassSessions.AnyAsync(x => x.GymClassId == historicalClassId));
    }

    [Fact]
    public async Task Administrator_deletes_unused_plans_and_archives_plans_with_history()
    {
        var (_, adminToken) = await RegisterAndLoginAsAsync(Role.Admin);
        var (memberId, _) = await RegisterAndLoginAsync();
        int unusedPlanId;
        int historicalPlanId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var unused = new MembershipPlan
            {
                Name = $"Unused {Guid.NewGuid():N}", Price = 19, DurationDays = 30
            };
            var historical = new MembershipPlan
            {
                Name = $"Historical {Guid.NewGuid():N}", Price = 39, DurationDays = 30
            };
            db.MembershipPlans.AddRange(unused, historical);
            await db.SaveChangesAsync();
            db.Memberships.Add(new Membership
            {
                MemberId = memberId,
                PlanId = historical.Id,
                StartsOn = DateOnly.FromDateTime(DateTime.UtcNow),
                EndsOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(29)),
                Status = MembershipStatus.Cancelled
            });
            await db.SaveChangesAsync();
            unusedPlanId = unused.Id;
            historicalPlanId = historical.Id;
        }

        (await SendAuthorizedAsync(HttpMethod.Delete,
            $"/api/admin/plans/{unusedPlanId}", adminToken)).EnsureSuccessStatusCode();
        (await SendAuthorizedAsync(HttpMethod.Delete,
            $"/api/admin/plans/{historicalPlanId}", adminToken)).EnsureSuccessStatusCode();

        using var verifyScope = factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.False(await verify.MembershipPlans.AnyAsync(x => x.Id == unusedPlanId));
        Assert.False((await verify.MembershipPlans.FindAsync(historicalPlanId))!.IsAvailable);
        Assert.True(await verify.Memberships.AnyAsync(x => x.PlanId == historicalPlanId));
    }

    [Fact]
    public async Task Administrator_can_delete_a_trainer_and_reassign_linked_records()
    {
        var (_, adminToken) = await RegisterAndLoginAsAsync(Role.Admin);
        var (memberId, _) = await RegisterAndLoginAsync();
        int removedTrainerId;
        int replacementTrainerId;
        int sessionId;
        int appointmentId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var removed = new Trainer
            {
                FullName = "Temporary Coach", Email = $"remove-{Guid.NewGuid():N}@example.test",
                Specialty = "Temporary specialty"
            };
            var replacement = new Trainer
            {
                FullName = "Replacement Coach", Email = $"replacement-{Guid.NewGuid():N}@example.test",
                Specialty = "Strength"
            };
            db.Trainers.AddRange(removed, replacement);
            await db.SaveChangesAsync();
            var gymClassId = await db.GymClasses.Select(x => x.Id).FirstAsync();
            var session = new ClassSession
            {
                GymClassId = gymClassId, TrainerId = removed.Id,
                StartsAt = DateTime.UtcNow.AddDays(10), Capacity = 12, Room = "Deletion Test"
            };
            var appointment = new TrainerAppointment
            {
                MemberId = memberId, TrainerId = removed.Id,
                StartsAt = DateTime.UtcNow.AddDays(11), DurationMinutes = 60, Goal = "Technique"
            };
            db.AddRange(session, appointment);
            await db.SaveChangesAsync();
            removedTrainerId = removed.Id;
            replacementTrainerId = replacement.Id;
            sessionId = session.Id;
            appointmentId = appointment.Id;
        }

        var response = await SendAuthorizedAsync(HttpMethod.Delete,
            $"/api/admin/trainers/{removedTrainerId}?replacementTrainerId={replacementTrainerId}", adminToken);
        response.EnsureSuccessStatusCode();

        using var verifyScope = factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.False(await verify.Trainers.AnyAsync(x => x.Id == removedTrainerId));
        Assert.Equal(replacementTrainerId, (await verify.ClassSessions.FindAsync(sessionId))!.TrainerId);
        Assert.Equal(replacementTrainerId, (await verify.TrainerAppointments.FindAsync(appointmentId))!.TrainerId);
        Assert.Contains(await verify.AuditLogs.ToListAsync(), x =>
            x.Action == "Delete trainer" && x.EntityId == removedTrainerId.ToString());
    }

    [Fact]
    public async Task Administrator_can_deactivate_a_member_and_cancel_active_access()
    {
        var (_, adminToken) = await RegisterAndLoginAsAsync(Role.Admin);
        var (memberId, _) = await RegisterAndLoginAsync();
        await ActivateMembershipAsync(memberId);

        (await SendAuthorizedAsync(HttpMethod.Delete,
            $"/api/admin/members/{memberId}", adminToken)).EnsureSuccessStatusCode();

        using var verifyScope = factory.Services.CreateScope();
        var verify = verifyScope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.False((await verify.Members.FindAsync(memberId))!.IsActive);
        Assert.All(await verify.Memberships.Where(x => x.MemberId == memberId).ToListAsync(),
            membership => Assert.Equal(MembershipStatus.Cancelled, membership.Status));
    }

    [Fact]
    public async Task Member_can_submit_and_cancel_account_deletion_request_with_notification()
    {
        var (memberId, token) = await RegisterAndLoginAsync();
        var created = await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/me/deletion-request", token,
            new { reason = "Please close my account after retention review" });
        created.EnsureSuccessStatusCode();

        var notifications = await SendAuthorizedAsync(HttpMethod.Get, "/api/my/notifications", token);
        notifications.EnsureSuccessStatusCode();
        Assert.Contains("Deletion request received", await notifications.Content.ReadAsStringAsync());

        (await SendAuthorizedAsync(HttpMethod.Delete, "/api/me/deletion-request", token)).EnsureSuccessStatusCode();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.Equal(DeletionRequestStatus.Cancelled,
            (await db.AccountDeletionRequests.SingleAsync(x => x.MemberId == memberId)).Status);
    }

    [Fact]
    public async Task Administrator_can_cancel_session_and_members_receive_persistent_notice()
    {
        var (_, adminToken) = await RegisterAndLoginAsAsync(Role.Admin);
        var (memberId, memberToken) = await RegisterAndLoginAsync();
        await ActivateMembershipAsync(memberId);
        var sessionId = await CreateSessionAsync();
        using (var booking = AuthorizedPost($"/api/sessions/{sessionId}/book", memberToken))
            (await _client.SendAsync(booking)).EnsureSuccessStatusCode();

        var cancelled = await SendAuthorizedJsonAsync(HttpMethod.Post, $"/api/admin/sessions/{sessionId}/cancel",
            adminToken, new { reason = "Coach unavailable" });
        cancelled.EnsureSuccessStatusCode();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.Equal(ClassSessionStatus.Cancelled, (await db.ClassSessions.FindAsync(sessionId))!.Status);
        Assert.Equal(BookingStatus.Cancelled,
            (await db.Bookings.SingleAsync(x => x.MemberId == memberId && x.SessionId == sessionId)).Status);
        Assert.Contains(await db.MemberNotifications.Where(x => x.MemberId == memberId).ToListAsync(),
            x => x.Type == NotificationType.Session && x.Message.Contains("Coach unavailable"));
    }

    [Fact]
    public async Task Administrator_report_export_is_csv_and_audited()
    {
        var (adminId, token) = await RegisterAndLoginAsAsync(Role.Admin);
        var response = await SendAuthorizedAsync(HttpMethod.Get, "/api/admin/reports/export.csv", token);
        response.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("Payment ID,Member,Plan", await response.Content.ReadAsStringAsync());

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
        Assert.True(await db.AuditLogs.AnyAsync(x => x.ActorMemberId == adminId && x.Action == "Export payment report"));
    }

    [Fact]
    public async Task Trainer_check_in_is_rejected_outside_attendance_window()
    {
        var (trainerMemberId, trainerToken) = await RegisterAndLoginAsAsync(Role.Trainer);
        var (memberId, memberToken) = await RegisterAndLoginAsync();
        await ActivateMembershipAsync(memberId);
        int sessionId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var trainer = new Trainer { FullName = "Window Coach", Email = $"window-{Guid.NewGuid():N}@example.test", MemberId = trainerMemberId };
            db.Trainers.Add(trainer); await db.SaveChangesAsync();
            var session = new ClassSession { GymClassId = await db.GymClasses.Select(x => x.Id).FirstAsync(), TrainerId = trainer.Id, StartsAt = DateTime.UtcNow.AddHours(5), Capacity = 4, Room = "Window Studio" };
            db.ClassSessions.Add(session); await db.SaveChangesAsync(); sessionId = session.Id;
        }
        using (var booking = AuthorizedPost($"/api/sessions/{sessionId}/book", memberToken))
            (await _client.SendAsync(booking)).EnsureSuccessStatusCode();
        int bookingId;
        using (var scope = factory.Services.CreateScope())
            bookingId = await scope.ServiceProvider.GetRequiredService<GymDbContext>().Bookings.Where(x => x.SessionId == sessionId && x.MemberId == memberId).Select(x => x.Id).SingleAsync();
        using var checkin = AuthorizedPost($"/api/bookings/{bookingId}/checkin", trainerToken);
        Assert.Equal(HttpStatusCode.Conflict, (await _client.SendAsync(checkin)).StatusCode);
    }

    [Fact]
    public async Task Administrator_can_create_member_without_public_role_elevation()
    {
        var (_, token) = await RegisterAndLoginAsAsync(Role.Admin);
        var email = $"admin-created-{Guid.NewGuid():N}@example.test";
        var response = await SendAuthorizedJsonAsync(HttpMethod.Post, "/api/admin/members", token, new
        {
            firstName = "Created", lastName = "Member", email, phone = "0600000000",
            temporaryPassword = "Temporary-Password-2026!"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
        var member = await db.Members.SingleAsync(x => x.Email == email);
        Assert.Equal(Role.Member, member.Role);
        Assert.True(await db.MemberNotifications.AnyAsync(x => x.MemberId == member.Id));
    }

    private async Task<(int MemberId, string Token)> RegisterAndLoginAsync()
        => await RegisterAndLoginAsAsync(Role.Member);

    private async Task<(int MemberId, string Token)> RegisterAndLoginAsAsync(Role role)
    {
        var email = $"member-{Guid.NewGuid():N}@example.test";
        var password = "Strong-Test-Password-2026!";
        var registration = await _client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Test",
            lastName = "Member",
            email,
            password
        });
        registration.EnsureSuccessStatusCode();
        var registered = await registration.Content.ReadFromJsonAsync<RegistrationResponse>();

        if (role != Role.Member)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
            var member = await db.Members.FindAsync(registered!.Id);
            member!.Role = role;
            await db.SaveChangesAsync();
        }

        var login = await _client.PostAsJsonAsync("/api/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();
        var session = await login.Content.ReadFromJsonAsync<LoginResponse>();
        return (registered!.Id, session!.Token);
    }

    private async Task ActivateMembershipAsync(int memberId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
        var planId = await db.MembershipPlans.Select(x => x.Id).FirstAsync();
        db.Memberships.Add(new Membership
        {
            MemberId = memberId,
            PlanId = planId,
            StartsOn = DateOnly.FromDateTime(DateTime.UtcNow),
            EndsOn = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(29)),
            Status = MembershipStatus.Active
        });
        await db.SaveChangesAsync();
    }

    private async Task<int> CreateSessionAsync(int capacity = 5)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GymDbContext>();
        var trainer = new Trainer
        {
            FullName = "Capacity Coach",
            Email = $"capacity-{Guid.NewGuid():N}@example.test",
            Specialty = "Testing"
        };
        db.Trainers.Add(trainer);
        await db.SaveChangesAsync();
        var gymClassId = await db.GymClasses.Select(x => x.Id).FirstAsync();
        var session = new ClassSession
        {
            GymClassId = gymClassId,
            TrainerId = trainer.Id,
            StartsAt = DateTime.UtcNow.AddDays(3),
            Capacity = capacity,
            Room = "Capacity Studio"
        };
        db.ClassSessions.Add(session);
        await db.SaveChangesAsync();
        return session.Id;
    }

    private static HttpRequestMessage AuthorizedPost(string path, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(HttpMethod method, string path, string token)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request);
    }

    private async Task<HttpResponseMessage> SendAuthorizedJsonAsync(HttpMethod method, string path,
        string token, object body)
    {
        using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(request);
    }

    private sealed record PlanResponse(int Id, string Name, decimal Price);
    private sealed record ClassResponse(int Id, string Name);
    private sealed record LoginResponse(string Token, string Name, string Role);
    private sealed record RegistrationResponse(int Id, string Email);
    private sealed record MemberResponse(int Id, string FirstName, string LastName, string Email);
    private sealed record IdResponse(int Id);
    private sealed record MembershipResponse(int Id, string Plan, string Status);
    private sealed record PaymentResponse(int Id, decimal Amount, string Status);
    private sealed record BookingResponse(int Id, string Status);
}

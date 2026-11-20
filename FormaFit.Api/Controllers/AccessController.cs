using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using FormaFit.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace FormaFit.Api.Controllers;

[ApiController, Route("api")]
public class AccessController(GymDbContext db, IConfiguration configuration) : ControllerBase
{
    private int CurrentId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [AllowAnonymous, HttpGet("occupancy")]
    public async Task<IActionResult> Occupancy()
    {
        var capacity = Math.Max(1, configuration.GetValue("Gym:Capacity", 150));
        var current = await db.GymVisits.CountAsync(x => x.CheckedOutAt == null);
        return Ok(new { Current = current, Capacity = capacity, Available = Math.Max(0, capacity - current),
            Status = current >= capacity ? "Full" : current >= capacity * .8 ? "Busy" : "Open" });
    }

    [Authorize(Roles = "Member"), HttpGet("my/access-pass")]
    public async Task<IActionResult> AccessPass()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (!await db.Memberships.AnyAsync(x => x.MemberId == CurrentId && x.Status == MembershipStatus.Active &&
                x.StartsOn <= today && x.EndsOn >= today))
            return BadRequest(new { message = "An active membership is required for gym access" });
        if (await db.GymVisits.AnyAsync(x => x.MemberId == CurrentId && x.CheckedOutAt == null))
            return Conflict(new { message = "You are already checked in" });
        var expires = DateTime.UtcNow.AddMinutes(5);
        var tokenId = Guid.NewGuid().ToString("N");
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configuration["JWT_SECRET"]!));
        var jwt = new JwtSecurityToken("FormaFit", "FormaFit.Access",
            [new Claim("member_id", CurrentId.ToString()), new Claim(JwtRegisteredClaimNames.Jti, tokenId)],
            expires: expires, signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return Ok(new { Token = new JwtSecurityTokenHandler().WriteToken(jwt), ExpiresAt = expires,
            message = "Present this five-minute digital pass at reception" });
    }

    [Authorize(Roles = "Trainer,Admin"), HttpPost("access/checkin")]
    public async Task<IActionResult> CheckIn(CheckInAccessRequest request)
    {
        ClaimsPrincipal principal;
        try
        {
            principal = new JwtSecurityTokenHandler().ValidateToken(request.Token,
                new TokenValidationParameters
                {
                    ValidateIssuer = true, ValidIssuer = "FormaFit",
                    ValidateAudience = true, ValidAudience = "FormaFit.Access",
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configuration["JWT_SECRET"]!)),
                    ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(15)
                }, out _);
        }
        catch
        {
            return BadRequest(new { message = "Access pass is invalid or expired" });
        }
        if (!int.TryParse(principal.FindFirstValue("member_id"), out var memberId))
            return BadRequest(new { message = "Access pass is invalid" });
        var tokenId = principal.FindFirstValue(JwtRegisteredClaimNames.Jti) ?? principal.FindFirstValue("jti");
        if (string.IsNullOrWhiteSpace(tokenId) || await db.GymVisits.AnyAsync(x => x.TokenId == tokenId))
            return Conflict(new { message = "Access pass has already been used" });
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (!await db.Memberships.AnyAsync(x => x.MemberId == memberId && x.Status == MembershipStatus.Active &&
                x.StartsOn <= today && x.EndsOn >= today))
            return BadRequest(new { message = "Member does not have active access" });
        if (await db.GymVisits.AnyAsync(x => x.MemberId == memberId && x.CheckedOutAt == null))
            return Conflict(new { message = "Member is already checked in" });
        var capacity = Math.Max(1, configuration.GetValue("Gym:Capacity", 150));
        if (await db.GymVisits.CountAsync(x => x.CheckedOutAt == null) >= capacity)
            return Conflict(new { message = "Gym is currently at capacity" });
        var visit = new GymVisit { MemberId = memberId, TokenId = tokenId };
        db.GymVisits.Add(visit); await db.SaveChangesAsync();
        return Ok(new { visit.Id, visit.CheckedInAt, message = "Gym check-in recorded" });
    }

    [Authorize(Roles = "Member"), HttpGet("my/visits")]
    public async Task<IActionResult> MyVisits() => Ok(await db.GymVisits.AsNoTracking()
        .Where(x => x.MemberId == CurrentId).OrderByDescending(x => x.CheckedInAt).Take(100)
        .Select(x => new { x.Id, x.CheckedInAt, x.CheckedOutAt, x.Method }).ToListAsync());

    [Authorize(Roles = "Member"), HttpPost("my/access/checkout")]
    public async Task<IActionResult> MyCheckout()
    {
        var visit = await db.GymVisits.Where(x => x.MemberId == CurrentId && x.CheckedOutAt == null)
            .OrderByDescending(x => x.CheckedInAt).FirstOrDefaultAsync();
        if (visit is null) return Conflict(new { message = "You are not currently checked in" });
        visit.CheckedOutAt = DateTime.UtcNow; await db.SaveChangesAsync(); return NoContent();
    }

    [Authorize(Roles = "Trainer,Admin"), HttpPost("access/visits/{id:int}/checkout")]
    public async Task<IActionResult> Checkout(int id)
    {
        var visit = await db.GymVisits.SingleOrDefaultAsync(x => x.Id == id);
        if (visit is null) return NotFound();
        if (visit.CheckedOutAt is not null) return Conflict(new { message = "Visit is already closed" });
        visit.CheckedOutAt = DateTime.UtcNow; await db.SaveChangesAsync(); return NoContent();
    }
}

public sealed record CheckInAccessRequest(string Token);

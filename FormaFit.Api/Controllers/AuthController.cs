using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using FormaFit.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
namespace FormaFit.Api.Controllers;
public record RegisterRequest(string FirstName,string LastName,string Email,string Password,string? Phone=null);
public record LoginRequest(string Email,string Password);
public record ForgotPasswordRequest(string Email);
public record ResetPasswordRequest(string Email,string Token,string NewPassword);
[ApiController,Route("api/auth")]
public class AuthController(GymDbContext db,IConfiguration config,IWebHostEnvironment environment,IEmailDeliveryService emailDelivery):ControllerBase {
 private static readonly PasswordHasher<Member> Hasher=new();
[HttpPost("register")] public async Task<IActionResult> Register(RegisterRequest req){if(string.IsNullOrWhiteSpace(req.FirstName)||string.IsNullOrWhiteSpace(req.LastName)||string.IsNullOrWhiteSpace(req.Email)||!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(req.Email)||string.IsNullOrWhiteSpace(req.Password)||req.Password.Length<12||req.Phone?.Length>30)return BadRequest(new{message="Valid name, email, optional phone, and password (12+ characters) required"});var email=req.Email.Trim().ToLowerInvariant();if(await db.Members.AnyAsync(x=>x.Email==email))return Conflict(new{message="Email already registered"});var m=new Member{FirstName=req.FirstName.Trim(),LastName=req.LastName.Trim(),Email=email,Phone=string.IsNullOrWhiteSpace(req.Phone)?null:req.Phone.Trim()};m.PasswordHash=Hasher.HashPassword(m,req.Password);db.Members.Add(m);await db.SaveChangesAsync();return Ok(new{id=m.Id,email=m.Email});}
 [HttpPost("login")]
 public async Task<IActionResult> Login(LoginRequest req)
 {
  if(string.IsNullOrWhiteSpace(req.Email)||string.IsNullOrEmpty(req.Password))return Unauthorized(new{message="Invalid credentials"});
  var m=await db.Members.SingleOrDefaultAsync(x=>x.Email==req.Email.Trim().ToLowerInvariant());
  if(m==null||!m.IsActive)return Unauthorized(new{message="Invalid credentials"});
  var verification=Hasher.VerifyHashedPassword(m,m.PasswordHash,req.Password);
  if(verification==PasswordVerificationResult.Failed)return Unauthorized(new{message="Invalid credentials"});
  if(verification==PasswordVerificationResult.SuccessRehashNeeded){m.PasswordHash=Hasher.HashPassword(m,req.Password);await db.SaveChangesAsync();}
  var claims=new[]{new Claim(ClaimTypes.NameIdentifier,m.Id.ToString()),new Claim(ClaimTypes.Name,m.FirstName),new Claim(ClaimTypes.Role,m.Role.ToString())};
  var key=new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config["JWT_SECRET"]!));
  var expires=DateTime.UtcNow.AddHours(2);
  var jwt=new JwtSecurityToken(issuer:"FormaFit",audience:"FormaFit.Web",claims:claims,expires:expires,signingCredentials:new SigningCredentials(key,SecurityAlgorithms.HmacSha256));
  var encoded=new JwtSecurityTokenHandler().WriteToken(jwt);
  Response.Cookies.Append("FormaFit.Session",encoded,new CookieOptions
  {
   HttpOnly=true,
   Secure=Request.IsHttps,
   SameSite=SameSiteMode.Strict,
   Expires=new DateTimeOffset(expires),
   IsEssential=true,
   Path="/"
  });
  // The token remains in the response for API/Postman clients. The browser UI uses only the HttpOnly cookie.
  return Ok(new{token=encoded,name=m.FirstName,role=m.Role.ToString()});
 }

 [HttpPost("logout")]
 public IActionResult Logout()
 {
  Response.Cookies.Delete("FormaFit.Session",new CookieOptions
  {
   HttpOnly=true,
   Secure=Request.IsHttps,
   SameSite=SameSiteMode.Strict,
   Path="/"
  });
  return NoContent();
 }

 [HttpPost("forgot-password")]
 public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request)
 {
  var email=request.Email?.Trim().ToLowerInvariant();
  var member=string.IsNullOrWhiteSpace(email)?null:await db.Members.SingleOrDefaultAsync(x=>x.Email==email&&x.IsActive);
  string? developmentToken=null;
  if(member!=null)
  {
   var now=DateTime.UtcNow;
   var existing=await db.PasswordResetTokens.Where(x=>x.MemberId==member.Id&&x.UsedAt==null&&x.ExpiresAt>now).ToListAsync();
   foreach(var item in existing)item.UsedAt=now;
   var token=WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
   var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
   db.PasswordResetTokens.Add(new PasswordResetToken{MemberId=member.Id,TokenHash=hash,ExpiresAt=now.AddMinutes(30)});
   await db.SaveChangesAsync();
   if(environment.IsDevelopment())developmentToken=token;
   else await emailDelivery.SendPasswordResetAsync(member.Email,token,HttpContext.RequestAborted);
  }
  return Accepted(new{message="If the account exists, password reset instructions have been prepared.",developmentResetToken=developmentToken});
 }

 [HttpPost("reset-password")]
 public async Task<IActionResult> ResetPassword(ResetPasswordRequest request)
 {
  if(string.IsNullOrWhiteSpace(request.Email)||string.IsNullOrWhiteSpace(request.Token)||string.IsNullOrEmpty(request.NewPassword)||request.NewPassword.Length<12)
   return BadRequest(new{message="Email, reset token and a password of 12+ characters are required"});
  var email=request.Email.Trim().ToLowerInvariant();
  var member=await db.Members.SingleOrDefaultAsync(x=>x.Email==email&&x.IsActive);
  if(member==null)return BadRequest(new{message="Reset token is invalid or expired"});
  var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Token)));
  var now=DateTime.UtcNow;
  var token=await db.PasswordResetTokens.SingleOrDefaultAsync(x=>x.MemberId==member.Id&&x.TokenHash==hash&&x.UsedAt==null&&x.ExpiresAt>now);
  if(token==null)return BadRequest(new{message="Reset token is invalid or expired"});
  member.PasswordHash=Hasher.HashPassword(member,request.NewPassword);token.UsedAt=now;
  var otherTokens=await db.PasswordResetTokens.Where(x=>x.MemberId==member.Id&&x.Id!=token.Id&&x.UsedAt==null).ToListAsync();
  foreach(var item in otherTokens)item.UsedAt=now;
  await db.SaveChangesAsync();return Ok(new{message="Password reset complete"});
 }
}

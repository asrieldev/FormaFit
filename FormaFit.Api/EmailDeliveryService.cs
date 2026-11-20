using System.Net;
using System.Net.Mail;

namespace FormaFit.Api;

public interface IEmailDeliveryService
{
    Task<bool> SendPasswordResetAsync(string recipient, string token, CancellationToken cancellationToken = default);
}

public sealed class EmailDeliveryService(
    IConfiguration configuration,
    ILogger<EmailDeliveryService> logger) : IEmailDeliveryService
{
    public async Task<bool> SendPasswordResetAsync(string recipient, string token,
        CancellationToken cancellationToken = default)
    {
        var host = configuration["Email:SmtpHost"];
        var sender = configuration["Email:FromAddress"];
        var baseUrl = configuration["PublicBaseUrl"]?.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(sender) ||
            string.IsNullOrWhiteSpace(baseUrl))
        {
            logger.LogWarning("Password reset email was not sent because SMTP or PublicBaseUrl is not configured");
            return false;
        }
        var link = $"{baseUrl}/?resetEmail={Uri.EscapeDataString(recipient)}&resetToken={Uri.EscapeDataString(token)}";
        using var message = new MailMessage(sender, recipient)
        {
            Subject = "Reset your FormaFit password",
            Body = $"A password reset was requested for your FormaFit account. Open this link within 30 minutes:\n\n{link}\n\nIf you did not request this, ignore this message."
        };
        using var client = new SmtpClient(host, configuration.GetValue("Email:SmtpPort", 587))
        {
            EnableSsl = configuration.GetValue("Email:UseTls", true)
        };
        var username = configuration["Email:Username"];
        if (!string.IsNullOrWhiteSpace(username))
            client.Credentials = new NetworkCredential(username, configuration["Email:Password"]);
        try
        {
            await client.SendMailAsync(message, cancellationToken);
            return true;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Password reset email delivery failed for {Recipient}", recipient);
            return false;
        }
    }
}

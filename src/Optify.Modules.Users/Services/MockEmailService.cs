using Microsoft.Extensions.Logging;

namespace Optify.Modules.Users.Services;

/// <summary>
/// A mock implementation of <see cref="IEmailService"/> intended for development.
/// <para>
/// Instead of connecting to an SMTP server or third-party provider (e.g., SendGrid, Azure ACS), 
/// this service logs the email contents directly to the application's console output. 
/// This allows developers to easily retrieve generated OTPs or password reset links 
/// during local testing.
/// </para>
/// </summary>
public class MockEmailService : IEmailService
{
    private readonly ILogger<MockEmailService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="MockEmailService"/> class.
    /// </summary>
    /// <param name="logger">The logger used to output the email contents to the console.</param>
    public MockEmailService(ILogger<MockEmailService> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Simulates sending an email by writing the recipient, subject, and body to the console log.
    /// </summary>
    /// <param name="toEmail">The recipient's email address.</param>
    /// <param name="subject">The subject line of the email.</param>
    /// <param name="body">The HTML or plain text body of the email.</param>
    /// <returns>A completed <see cref="Task"/>.</returns>
    public Task SendEmailAsync(string toEmail, string subject, string body)
    {
        _logger.LogWarning("==================================================");
        _logger.LogWarning("MOCK EMAIL SENT");
        _logger.LogWarning("==================================================");
        _logger.LogWarning("To:      {ToEmail}", toEmail);
        _logger.LogWarning("Subject: {Subject}", subject);
        _logger.LogWarning("--------------------------------------------------");
        _logger.LogWarning("Body:\n{Body}", body);
        _logger.LogWarning("==================================================");
        
        return Task.CompletedTask;
    }
}
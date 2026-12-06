
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MasCleaners.Configuration;
using MasCleaners.Interfaces.Email;
using Microsoft.Extensions.Options;
using MimeKit;
using System.Net.Mail;
using SmtpClient = MailKit.Net.Smtp.SmtpClient;

namespace MasCleaners.Services.Email
{
    public class SmtpEmailSender : IEmailSender
    {
        private readonly EmailConfig _emailConfig;
        private readonly ILogger<SmtpEmailSender> _logger;

        public SmtpEmailSender(
            IOptions<EmailConfig> emailConfig,
            ILogger<SmtpEmailSender> logger)
        {
            _emailConfig = emailConfig.Value;
            _logger = logger;
        }

        public async Task SendAsync(
            string recipient,
            string subject,
            string htmlBody)
        {
            if (string.IsNullOrWhiteSpace(recipient))
                throw new ArgumentException(
                    "Recipient email address is required.",
                    nameof(recipient));

            if (string.IsNullOrWhiteSpace(subject))
                throw new ArgumentException(
                    "Email subject is required.",
                    nameof(subject));

            if (string.IsNullOrWhiteSpace(htmlBody))
                throw new ArgumentException(
                    "Email content is required.",
                    nameof(htmlBody));

            ValidateConfiguration();

            var message = new MimeMessage();

            message.From.Add(new MailboxAddress(
                _emailConfig.FromName,
                _emailConfig.FromEmail));

            message.To.Add(MailboxAddress.Parse(recipient));

            message.Subject = subject;

            message.Body = new BodyBuilder
            {
                HtmlBody = htmlBody
            }.ToMessageBody();

            try
            {
                using var smtpClient = new SmtpClient();

                var secureSocketOption = _emailConfig.EnableSsl
                    ? SecureSocketOptions.StartTls
                    : SecureSocketOptions.None;

                await smtpClient.ConnectAsync(
                    _emailConfig.Host,
                    _emailConfig.Port,
                    secureSocketOption);

                await smtpClient.AuthenticateAsync(
                    _emailConfig.Username,
                    _emailConfig.Password);

                await smtpClient.SendAsync(message);

                await smtpClient.DisconnectAsync(true);

                _logger.LogInformation(
                    "SMTP email successfully sent to {Recipient}.",
                    recipient);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "SMTP email delivery failed for recipient {Recipient}.",
                    recipient);

                throw;
            }
        }

        private void ValidateConfiguration()
        {
            if (string.IsNullOrWhiteSpace(_emailConfig.Host))
                throw new InvalidOperationException(
                    "SMTP host is not configured.");

            if (_emailConfig.Port <= 0)
                throw new InvalidOperationException(
                    "SMTP port is invalid.");

            if (string.IsNullOrWhiteSpace(_emailConfig.Username))
                throw new InvalidOperationException(
                    "SMTP username is not configured.");

            if (string.IsNullOrWhiteSpace(_emailConfig.Password))
                throw new InvalidOperationException(
                    "SMTP password is not configured.");

            if (string.IsNullOrWhiteSpace(_emailConfig.FromEmail))
                throw new InvalidOperationException(
                    "Sender email address is not configured.");
        }
    }
}

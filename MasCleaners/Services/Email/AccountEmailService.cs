using MasCleaners.Interfaces.Email;

namespace MasCleaners.Services.Email
{
    public class AccountEmailService : IAccountEmailService
    {
        private readonly IEmailSender _emailSender;
        private readonly ILogger<AccountEmailService> _logger;

        public AccountEmailService(
            IEmailSender emailSender,
            ILogger<AccountEmailService> logger)
        {
            _emailSender = emailSender;
            _logger = logger;
        }

        // =============================================
        // EMAIL CONFIRMATION
        // =============================================

        public async Task SendEmailConfirmationAsync(
            string email,
            string confirmationLink)
        {
            var subject = "Confirm Your MAS Cleaners Account";

            var body = $"""
                <h2>Welcome to MAS Cleaners!</h2>
                <p>Thank you for creating an account with us.</p>
                <p>Please confirm your email address by clicking the link below:</p>
                <p>
                    <a href="{confirmationLink}">
                        Confirm Email Address
                    </a>
                </p>
                <p>If you did not create this account, you can ignore this email.</p>
                <p>From Mess to Fresh.</p>
                """;

            await SendAccountEmailAsync(email, subject, body);
        }

        // =============================================
        // PASSWORD RESET
        // =============================================

        public async Task SendPasswordResetAsync(
            string email,
            string resetLink)
        {
            var subject = "Reset Your MAS Cleaners Password";

            var body = $"""
                <h2>Password Reset Request</h2>
                <p>We received a request to reset your MAS Cleaners account password.</p>
                <p>Click the link below to choose a new password:</p>
                <p>
                    <a href="{resetLink}">
                        Reset Password
                    </a>
                </p>
                <p>If you did not request a password reset, please ignore this email.</p>
                """;

            await SendAccountEmailAsync(email, subject, body);
        }

        // =============================================
        // PASSWORD CHANGED
        // =============================================

        public async Task SendPasswordChangedNotificationAsync(
            string email,
            string customerName)
        {
            var subject = "Your MAS Cleaners Password Has Changed";

            var body = $"""
                <h2>Password Successfully Changed</h2>
                <p>Hello {System.Net.WebUtility.HtmlEncode(customerName)},</p>
                <p>Your MAS Cleaners account password has been successfully changed.</p>
                <p>If you did not make this change, please contact our support team immediately.</p>
                """;

            await SendAccountEmailAsync(email, subject, body);
        }

        // =============================================
        // EMAIL CHANGE CONFIRMATION
        // =============================================

        public async Task SendEmailChangeConfirmationAsync(
            string newEmail,
            string confirmationLink)
        {
            var subject = "Confirm Your New Email Address";

            var body = $"""
                <h2>Confirm Your New Email Address</h2>
                <p>You requested to change the email address associated with your MAS Cleaners account.</p>
                <p>Confirm your new email address by clicking below:</p>
                <p>
                    <a href="{confirmationLink}">
                        Confirm New Email
                    </a>
                </p>
                <p>If you did not request this change, please contact support.</p>
                """;

            await SendAccountEmailAsync(newEmail, subject, body);
        }

        // =============================================
        // EMAIL ADDRESS CHANGED
        // =============================================

        public async Task SendAccountEmailChangedNotificationAsync(
            string email,
            string customerName)
        {
            var subject = "Your MAS Cleaners Email Address Has Changed";

            var body = $"""
                <h2>Email Address Updated</h2>
                <p>Hello {System.Net.WebUtility.HtmlEncode(customerName)},</p>
                <p>Your MAS Cleaners account email address has been successfully updated.</p>
                <p>If you did not make this change, please contact our support team immediately.</p>
                """;

            await SendAccountEmailAsync(email, subject, body);
        }

        // =============================================
        // CENTRALIZED ACCOUNT EMAIL DELIVERY
        // =============================================

        private async Task SendAccountEmailAsync(
            string email,
            string subject,
            string body)
        {
            try
            {
                var htmlBody = $"""
                    <!DOCTYPE html>
                    <html>
                    <head>
                        <meta charset="utf-8">
                        <meta name="viewport" content="width=device-width, initial-scale=1">
                    </head>
                    <body style="margin:0;padding:30px;background-color:#f6f8fa;font-family:Arial,sans-serif;color:#092b4c;">
                        <div style="max-width:600px;margin:0 auto;background:#ffffff;border-radius:16px;padding:35px;">
                            <h1 style="color:#0f9d94;text-align:center;">MAS Cleaners</h1>
                            <div style="font-size:15px;line-height:1.7;">
                                {body}
                            </div>
                            <hr style="border:0;border-top:1px solid #e1e6eb;margin:30px 0;">
                            <p style="text-align:center;color:#7d8da1;font-size:13px;">
                                FROM MESS TO FRESH
                                <br>
                                MAS Cleaners
                            </p>
                        </div>
                    </body>
                    </html>
                    """;

                await _emailSender.SendAsync(
                    email,
                    subject,
                    htmlBody);

                _logger.LogInformation(
                    "Account email sent successfully. Subject: {Subject}",
                    subject);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Failed to send account email. Subject: {Subject}",
                    subject);

                throw;
            }
        }
    }
}
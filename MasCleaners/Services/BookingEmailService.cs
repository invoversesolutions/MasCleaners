
using MasCleaners.Interfaces.Email;
using MasCleaners.Models;
using System.Globalization;
using System.Net;

namespace MasCleaners.Services.Email
{
    public class BookingEmailService : IBookingEmailService
    {
        private readonly IEmailSender _emailSender;
        private readonly ILogger<BookingEmailService> _logger;

        public BookingEmailService(
            IEmailSender emailSender,
            ILogger<BookingEmailService> logger)
        {
            _emailSender = emailSender;
            _logger = logger;
        }

        // =============================================
        // BOOKING RECEIVED
        // =============================================

        public async Task SendBookingReceivedAsync(Booking booking,string recipientEmail)
        {
            var customerName = GetCustomerName(booking);

            var subject =
                $"Booking Received - {booking.BookingReference}";

            var body = BuildBookingEmail(
                booking,
                customerName,
                "Your booking has been received!",
                """
                Thank you for choosing MAS Cleaners. We have
                successfully received your booking request.
                Our team will review your booking and notify
                you once it has been confirmed.
                """,
                "Booking Pending",
                "#d97706");

            await SendAsync(recipientEmail, subject, body);
        }

        // =============================================
        // BOOKING CONFIRMED
        // =============================================

        public async Task SendBookingConfirmedAsync(Booking booking,string recipientEmail)
        {
            var customerName = GetCustomerName(booking);

            var subject =
                $"Booking Confirmed - {booking.BookingReference}";

            var body = BuildBookingEmail(
                booking,
                customerName,
                "Your booking is confirmed!",
                """
                Great news! Your booking has been approved
                by MAS Cleaners. We look forward to providing
                you with our professional cleaning services.
                """,
                "Booking Confirmed",
                "#0f9d94");

            await SendAsync(recipientEmail, subject, body);
        }

        // =============================================
        // BUILD BOOKING EMAIL
        // =============================================

        private static string BuildBookingEmail(Booking booking,string customerName,string heading,string message,string status,string statusColor)
        {
            var culture = CultureInfo.GetCultureInfo("en-ZA");

            var safeCustomerName =
                WebUtility.HtmlEncode(customerName);

            var safeReference =
                WebUtility.HtmlEncode(booking.BookingReference);

            var serviceRows = string.Join(
                string.Empty,
                booking.BookingItems.Select(item => $"""
                    <tr>
                        <td style="padding:12px;border-bottom:1px solid #e1e6eb;">
                            {WebUtility.HtmlEncode(item.ServiceName)}
                        </td>
                        <td style="padding:12px;text-align:center;border-bottom:1px solid #e1e6eb;">
                            {item.Quantity}
                        </td>
                        <td style="padding:12px;text-align:right;border-bottom:1px solid #e1e6eb;">
                            {item.TotalPrice.ToString("C2", culture)}
                        </td>
                    </tr>
                    """));

            var safeMessage = WebUtility.HtmlEncode(message)
                .Replace("\r\n", "<br>")
                .Replace("\n", "<br>");

            return $"""
                <!DOCTYPE html>
                <html>
                <head>
                    <meta charset="utf-8">
                    <meta name="viewport"
                          content="width=device-width, initial-scale=1">
                </head>

                <body style="
                    margin:0;
                    padding:30px 15px;
                    background-color:#f6f8fa;
                    font-family:Arial,sans-serif;
                    color:#092b4c;">

                    <div style="
                        max-width:650px;
                        margin:0 auto;
                        background:#ffffff;
                        border-radius:16px;
                        overflow:hidden;">

                        <div style="
                            padding:30px;
                            text-align:center;
                            background:#ffffff;">

                            <h1 style="
                                margin:0;
                                color:#0f9d94;
                                font-size:28px;">
                                MAS Cleaners
                            </h1>

                            <p style="
                                margin:8px 0 0;
                                color:#7d8da1;
                                font-size:12px;
                                letter-spacing:2px;">
                                FROM MESS TO FRESH
                            </p>
                        </div>

                        <div style="padding:30px;">

                            <h2 style="
                                margin-top:0;
                                color:#092b4c;">
                                {heading}
                            </h2>

                            <p>Hello {safeCustomerName},</p>

                            <p style="
                                line-height:1.7;
                                color:#526b88;">
                                {safeMessage}
                            </p>

                            <div style="
                                margin:25px 0;
                                padding:15px;
                                text-align:center;
                                background:#f6f8fa;
                                border-radius:10px;">

                                <span style="
                                    display:block;
                                    color:#7d8da1;
                                    font-size:12px;">
                                    BOOKING STATUS
                                </span>

                                <strong style="
                                    display:inline-block;
                                    margin-top:8px;
                                    color:{statusColor};
                                    font-size:16px;">
                                    {status}
                                </strong>
                            </div>

                            <h3 style="color:#092b4c;">
                                Booking Details
                            </h3>

                            <table style="
                                width:100%;
                                border-collapse:collapse;
                                font-size:14px;">

                                <tr>
                                    <td style="padding:10px 0;color:#7d8da1;">
                                        Booking Reference
                                    </td>
                                    <td style="
                                        padding:10px 0;
                                        text-align:right;
                                        font-weight:bold;">
                                        {safeReference}
                                    </td>
                                </tr>

                                <tr>
                                    <td style="padding:10px 0;color:#7d8da1;">
                                        Booking Date
                                    </td>
                                    <td style="padding:10px 0;text-align:right;">
                                        {booking.BookingDate.ToString("dd MMMM yyyy", culture)}
                                    </td>
                                </tr>

                                <tr>
                                    <td style="padding:10px 0;color:#7d8da1;">
                                        Booking Time
                                    </td>
                                    <td style="padding:10px 0;text-align:right;">
                                        {booking.BookingTime.ToString(@"hh\:mm")}
                                    </td>
                                </tr>

                            </table>

                            <h3 style="margin-top:25px;color:#092b4c;">
                                Services
                            </h3>

                            <table style="
                                width:100%;
                                border-collapse:collapse;
                                font-size:14px;">

                                <thead>
                                    <tr style="background:#f6f8fa;">
                                        <th style="padding:12px;text-align:left;">
                                            Service
                                        </th>
                                        <th style="padding:12px;text-align:center;">
                                            Qty
                                        </th>
                                        <th style="padding:12px;text-align:right;">
                                            Total
                                        </th>
                                    </tr>
                                </thead>

                                <tbody>
                                    {serviceRows}
                                </tbody>

                            </table>

                            <div style="
                                margin-top:20px;
                                padding:18px;
                                text-align:right;
                                background:#e8f8f6;
                                border-radius:10px;">

                                <span style="color:#526b88;">
                                    Booking Total
                                </span>

                                <h2 style="
                                    margin:5px 0 0;
                                    color:#07877f;">
                                    {booking.Total.ToString("C2", culture)}
                                </h2>
                            </div>

                            <p style="
                                margin-top:30px;
                                line-height:1.7;
                                color:#526b88;">
                                Thank you for choosing MAS Cleaners.
                                We appreciate your support.
                            </p>

                        </div>

                        <div style="
                            padding:20px;
                            text-align:center;
                            background:#f6f8fa;
                            color:#7d8da1;
                            font-size:12px;">

                            <p style="margin:0;">
                                FROM MESS TO FRESH
                            </p>

                            <p style="margin:8px 0 0;">
                                MAS Cleaners
                            </p>

                            <p style="margin:8px 0 0;">
                                +27 61 490 8391 |
                                info@mascleaners.co.za
                            </p>

                        </div>

                    </div>

                </body>
                </html>
                """;
        }

        // =============================================
        // CUSTOMER NAME
        // =============================================

        private static string GetCustomerName(Booking booking)
        {
            var customer = booking.Customer;

            var name = $"{customer.FirstName} {customer.LastName}".Trim();

            return string.IsNullOrWhiteSpace(name)
                ? "Valued Customer"
                : name;
        }

        // =============================================
        // CENTRALIZED EMAIL DELIVERY
        // =============================================

        private async Task SendAsync(string recipientEmail,string subject,string htmlBody)
        {
            try
            {
                await _emailSender.SendAsync(
                    recipientEmail,
                    subject,
                    htmlBody);

                _logger.LogInformation(
                    "Booking email sent successfully. Subject: {Subject}",
                    subject);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Failed to send booking email. Subject: {Subject}",
                    subject);

                throw;
            }
        }
    }
}

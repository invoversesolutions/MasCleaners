
using MasCleaners.Models;

namespace MasCleaners.Interfaces.Email
{
    public interface IBookingEmailService
    {
        Task SendBookingReceivedAsync(Booking booking, string recipientEmail);

        Task SendBookingConfirmedAsync(Booking booking, string recipientEmail);
    }
}

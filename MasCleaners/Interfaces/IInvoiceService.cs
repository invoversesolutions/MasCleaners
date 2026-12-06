using MasCleaners.Models;

namespace MasCleaners.Interfaces
{
    public interface IInvoiceService
    {
        Task<Invoice> CreateForPaidBookingAsync(
          int bookingId,
          string? createdByUserId = null);
    }
}


using MasCleaners.Interfaces;
using MasCleaners.Models;

namespace MasCleaners.Services
{
    public class InvoiceService : IInvoiceService
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly ILogger<InvoiceService> _logger;

        public InvoiceService(
            IUnitOfWork unitOfWork,
            ILogger<InvoiceService> logger)
        {
            _unitOfWork = unitOfWork;
            _logger = logger;
        }

        public async Task<Invoice> CreateForPaidBookingAsync(
            int bookingId,
            string? createdByUserId = null)
        {
            if (bookingId <= 0)
                throw new ArgumentException("Invalid booking ID.", nameof(bookingId));

            // Return an existing invoice instead of creating a duplicate.
            var existingInvoice = await _unitOfWork.Invoice.GetAsync(
                x => x.BookingId == bookingId);

            if (existingInvoice != null)
                return existingInvoice;

            var booking = await _unitOfWork.Booking.GetAsync(
                x => x.Id == bookingId,
                "Customer,Customer.ApplicationUser,BookingItems");

            if (booking == null)
                throw new InvalidOperationException(
                    $"Booking {bookingId} could not be found.");

            if (booking.PaymentStatus != PaymentStatus.Paid)
                throw new InvalidOperationException(
                    "An invoice can only be generated for a fully paid booking.");

            if (booking.Total < 0)
                throw new InvalidOperationException(
                    "The booking total is invalid.");

            var customer = booking.Customer;

            if (customer == null)
                throw new InvalidOperationException(
                    "The booking has no associated customer.");

            var invoiceDate = DateTime.UtcNow;

            // Retrieve the VAT setting effective on the invoice date.
            var vatSettings = await _unitOfWork.VatSetting.GetAllAsync();

            var vatSetting = vatSettings
                .Where(x => x.VatEffectiveDate <= invoiceDate.Date)
                .OrderByDescending(x => x.VatEffectiveDate)
                .FirstOrDefault();

            var isVatRegistered =
                vatSetting?.IsVatRegistered == true;

            var vatRate = isVatRegistered
                ? vatSetting!.VatRate
                : 0m;

            if (vatRate < 0m || vatRate >= 100m)
            {
                throw new InvalidOperationException(
                    $"Invalid VAT rate configured: {vatRate}.");
            }

            // Booking prices are VAT-inclusive.
            var grossTotal = Math.Round(
                booking.Total,
                2,
                MidpointRounding.AwayFromZero);

            var vatAmount = isVatRegistered
                ? Math.Round(
                    grossTotal * vatRate / (100m + vatRate),
                    2,
                    MidpointRounding.AwayFromZero)
                : 0m;

            var subtotalAmount = grossTotal - vatAmount;

            // Customer snapshot.
            var contactPerson =
                $"{customer.FirstName} {customer.LastName}".Trim();

            var customerName =
                customer.CustomerType == CustomerType.Company
                    ? string.IsNullOrWhiteSpace(contactPerson)
                        ? customer.CompanyName?.Trim() ?? "Company Customer"
                        : string.IsNullOrWhiteSpace(customer.CompanyName)
                            ? contactPerson
                            : $"{customer.CompanyName.Trim()} ({contactPerson})"
                    : string.IsNullOrWhiteSpace(contactPerson)
                        ? "Individual Customer"
                        : contactPerson;

            if (string.IsNullOrWhiteSpace(customerName))
                customerName = "Customer";

            // Generate a unique seven-digit invoice number.
            var invoiceNumber = await GenerateInvoiceNumberAsync();

            var invoice = new Invoice
            {
                InvoiceNumber = invoiceNumber,

                BookingId = booking.Id,
                CustomerId = customer.Id,

                CustomerName = customerName,
                CustomerEmail = customer.ApplicationUser?.Email,
                CustomerPhone = customer.PhoneNumber,
                CustomerVatNumber = customer.VatNumber,

                InvoiceDate = invoiceDate,
                IssuedDate = invoiceDate,

                SubtotalAmount = subtotalAmount,
                DiscountAmount = 0m,
                VatAmount = vatAmount,
                TotalAmount = grossTotal,

                IsVatRegisteredSnapshot = isVatRegistered,
                VatRateSnapshot = vatRate,

                VatEffectiveDateSnapshot =
                    isVatRegistered
                        ? vatSetting!.VatEffectiveDate
                        : null,

                VatRegistrationNumberSnapshot =
                    isVatRegistered
                        ? vatSetting!.VatRegistrationNumber
                        : null,

                PricesAreVatInclusive = true,

                Status = InvoiceStatus.Issued,
                PaymentStatus = InvoicePaymentStatus.Paid,

                CreatedByUserId = createdByUserId,
                CreatedDate = invoiceDate,

                InvoiceItems = booking.BookingItems.Select(item =>
                {
                    var lineTotal = Math.Round(
                        item.Quantity * item.UnitPrice,
                        2,
                        MidpointRounding.AwayFromZero);

                    var lineVat = isVatRegistered
                        ? Math.Round(
                            lineTotal * vatRate / (100m + vatRate),
                            2,
                            MidpointRounding.AwayFromZero)
                        : 0m;

                    return new InvoiceItem
                    {
                        Description = item.ServiceName,
                        Quantity = item.Quantity,
                        UnitPriceInclusive = item.UnitPrice,
                        DiscountAmount = 0m,
                        LineSubtotal = lineTotal - lineVat,
                        VatAmount = lineVat,
                        LineTotal = lineTotal,
                        VatRateSnapshot = vatRate,
                        IsVatApplicableSnapshot = isVatRegistered
                    };
                }).ToList()
            };

            await _unitOfWork.Invoice.AddAsync(invoice);
            await _unitOfWork.CommitAsync();

            _logger.LogInformation(
                "Invoice {InvoiceNumber} created for booking {BookingId}.",
                invoice.InvoiceNumber,
                bookingId);

            return invoice;
        }

        private async Task<string> GenerateInvoiceNumberAsync()
        {
            var invoices = await _unitOfWork.Invoice.GetAllAsync();

            var existingNumbers = invoices
                .Select(x => x.InvoiceNumber)
                .ToHashSet();

            string invoiceNumber;

            do
            {
                invoiceNumber = Random.Shared
                    .Next(1_000_000, 10_000_000)
                    .ToString();
            }
            while (existingNumbers.Contains(invoiceNumber));

            return invoiceNumber;
        }
    }
}

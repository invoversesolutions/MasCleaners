
using MasCleaners.Interfaces;
using MasCleaners.Models;
using MasCleaners.Services;
using MasCleaners.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;

namespace MasCleaners.Controllers
{
    public class PayFastController : Controller
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly PayFastService _payFastService;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<PayFastController> _logger;

        public PayFastController(
            IUnitOfWork unitOfWork,
            PayFastService payFastService,
            UserManager<ApplicationUser> userManager,
            ILogger<PayFastController> logger)
        {
            _unitOfWork = unitOfWork;
            _payFastService = payFastService;
            _userManager = userManager;
            _logger = logger;
        }

        // =====================================================
        // INITIATE PAYMENT
        // =====================================================

        [Authorize]
        [HttpGet]
        public async Task<IActionResult> Initiate(int bookingId)
        {
            var user = await _userManager.GetUserAsync(User);

            if (user == null)
                return Challenge();

            // Get the customer belonging to the logged-in user.
            var customer = await _unitOfWork.Customer.GetAsync(
                x => x.ApplicationUserId == user.Id,
                "ApplicationUser");

            if (customer == null)
                return NotFound("Customer account not found.");

            // Only allow payment for the customer's own booking.
            var booking = await _unitOfWork.Booking.GetAsync(
                x => x.Id == bookingId &&
                     x.CustomerId == customer.Id,
                "Customer,Customer.ApplicationUser");

            if (booking == null)
                return NotFound("Booking not found.");

            if (booking.PaymentStatus == PaymentStatus.Paid)
            {
                TempData["Info"] = "This booking has already been paid.";
                return RedirectToAction("Details", "Customer",
                    new { id = booking.Id });
            }

            // Calculate existing payments.
            var payments = await _unitOfWork.Payment.GetAllAsync(
                x => x.BookingId == booking.Id);

            decimal amountPaid = payments.Sum(x => x.Amount);

            decimal outstandingBalance =
                Math.Round(booking.Total - amountPaid, 2);

            if (outstandingBalance <= 0)
            {
                TempData["Info"] = "There is no outstanding balance.";
                return RedirectToAction("Details", "Customer",
                    new { id = booking.Id });
            }

            var email = customer.ApplicationUser?.Email ?? user.Email;

            if (string.IsNullOrWhiteSpace(email))
            {
                TempData["Error"] =
                    "A valid email address is required for payment.";

                return RedirectToAction("Details", "Customer",
                    new { id = booking.Id });
            }

            // Generate a unique MAS Cleaners payment reference.
            var paymentReference =
                "MASPF" + Guid.NewGuid().ToString("N").ToUpperInvariant();

            // Create the payment attempt before redirecting.
            var transaction = new PayFastTransaction
            {
                BookingId = booking.Id,
                PaymentReference = paymentReference,
                Amount = outstandingBalance,
                Status = PayFastTransactionStatus.Pending,
                CreatedDate = DateTime.UtcNow
            };

            await _unitOfWork.PayFastTransaction.AddAsync(transaction);
            await _unitOfWork.CommitAsync();

            // Prepare absolute callback URLs.
            var returnUrl = Url.Action(
                nameof(Success),
                "PayFast",
                new { reference = paymentReference },
                Request.Scheme);

            var cancelUrl = Url.Action(
                nameof(Cancel),
                "PayFast",
                new { reference = paymentReference },
                Request.Scheme);

            var notifyUrl = Url.Action(
                nameof(ITN),
                "PayFast",
                null,
                Request.Scheme);

            if (returnUrl == null ||
                cancelUrl == null ||
                notifyUrl == null)
            {
                _logger.LogError(
                    "Unable to generate PayFast callback URLs.");

                return StatusCode(500);
            }

            var fields = _payFastService.CreateCheckoutFields(
                customer.FirstName,
                customer.LastName,
                email,
                paymentReference,
                outstandingBalance,
                $"MAS Cleaners Booking #{booking.Id}",
                returnUrl,
                cancelUrl,
                notifyUrl);

            var model = new PayFastCheckoutVM
            {
                ProcessUrl = _payFastService.ProcessUrl,
                Fields = fields
            };

            return View("Checkout", model);
        }

        // =====================================================
        // PAYFAST ITN
        // =====================================================

        [AllowAnonymous]
        [HttpPost]
        [IgnoreAntiforgeryToken]
        public async Task<IActionResult> ITN()
        {
            if (!Request.HasFormContentType)
                return BadRequest();

            var form = await Request.ReadFormAsync();

            if (form.Count == 0)
                return BadRequest();

            try
            {
                // 1. Verify the notification signature.
                if (!_payFastService.VerifyNotificationSignature(form))
                {
                    _logger.LogWarning(
                        "PayFast ITN rejected: invalid signature.");

                    return BadRequest();
                }

                // 2. Verify the source IP.
                var remoteIp = HttpContext.Connection.RemoteIpAddress;

                if (!await _payFastService.IsValidPayFastIpAsync(remoteIp))
                {
                    _logger.LogWarning(
                        "PayFast ITN rejected: invalid source IP {IP}.",
                        remoteIp);

                    return BadRequest();
                }

                // 3. Verify merchant ID.
                var merchantId = form["merchant_id"].ToString();

                if (merchantId != _payFastService.MerchantId)
                {
                    _logger.LogWarning(
                        "PayFast ITN rejected: merchant ID mismatch.");

                    return BadRequest();
                }

                // 4. Validate notification with PayFast.
                if (!await _payFastService.ValidateNotificationAsync(form))
                {
                    _logger.LogWarning(
                        "PayFast ITN rejected: PayFast validation failed.");

                    return BadRequest();
                }

                var paymentReference =
                    form["m_payment_id"].ToString();

                var payFastPaymentId =
                    form["pf_payment_id"].ToString();

                var paymentStatus =
                    form["payment_status"].ToString();

                if (string.IsNullOrWhiteSpace(paymentReference) ||
                    string.IsNullOrWhiteSpace(payFastPaymentId))
                    return BadRequest();

                // 5. Find the original transaction.
                var transaction =
                    await _unitOfWork.PayFastTransaction.GetAsync(
                        x => x.PaymentReference == paymentReference,
                        "Booking");

                if (transaction == null)
                {
                    _logger.LogWarning(
                        "PayFast ITN rejected: unknown reference {Reference}.",
                        paymentReference);

                    return BadRequest();
                }

                // Duplicate notification: do not create another payment.
                if (transaction.Status == PayFastTransactionStatus.Completed)
                    return Content("OK");

                if (transaction.Status != PayFastTransactionStatus.Pending)
                    return BadRequest();

                // 6. Check the amount.
                if (!decimal.TryParse(
                    form["amount_gross"].ToString(),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out decimal receivedAmount))
                {
                    return BadRequest();
                }

                if (Math.Round(receivedAmount, 2) !=
                    Math.Round(transaction.Amount, 2))
                {
                    _logger.LogWarning(
                        "PayFast amount mismatch for {Reference}.",
                        paymentReference);

                    return BadRequest();
                }

                // Only COMPLETE notifications represent successful payments.
                if (!paymentStatus.Equals(
                    "COMPLETE",
                    StringComparison.OrdinalIgnoreCase))
                {
                    transaction.Status = PayFastTransactionStatus.Failed;
                    transaction.FailureReason =
                        $"PayFast payment status: {paymentStatus}";

                    await _unitOfWork.CommitAsync();

                    return Content("OK");
                }

                // Prevent reuse of a PayFast payment ID.
                var existingPayFastPayment =
                    await _unitOfWork.PayFastTransaction.GetAsync(
                        x => x.PayFastPaymentId == payFastPaymentId);

                if (existingPayFastPayment != null)
                    return BadRequest();

                var booking = transaction.Booking;

                if (booking == null)
                    return BadRequest();

                // Check the latest payment balance again.
                var existingPayments =
                    await _unitOfWork.Payment.GetAllAsync(
                        x => x.BookingId == booking.Id);

                var totalAlreadyPaid =
                    existingPayments.Sum(x => x.Amount);

                var currentOutstanding =
                    Math.Round(booking.Total - totalAlreadyPaid, 2);

                if (receivedAmount > currentOutstanding)
                {
                    _logger.LogWarning(
                        "PayFast payment exceeds outstanding balance for booking {BookingId}.",
                        booking.Id);

                    return BadRequest();
                }

                // 7. Create the verified payment record.
                var payment = new Payment
                {
                    BookingId = booking.Id,
                    Amount = receivedAmount,
                    PaymentMethod = PaymentMethod.PayFast,
                    TransactionReference = payFastPaymentId,
                    PaymentDate = DateTime.Today,
                    Notes = $"PayFast payment. Reference: {paymentReference}",
                    CreatedDate = DateTime.Now
                };

                await _unitOfWork.Payment.AddAsync(payment);

                // Link the payment to the transaction.
                transaction.Payment = payment;
                transaction.PayFastPaymentId = payFastPaymentId;
                transaction.Status = PayFastTransactionStatus.Completed;
                transaction.CompletedDate = DateTime.UtcNow;

                // 8. Update booking payment status.
                var totalPaidAfterPayment =
                    totalAlreadyPaid + receivedAmount;

                booking.PaymentStatus =
                    totalPaidAfterPayment >= booking.Total
                        ? PaymentStatus.Paid
                        : PaymentStatus.PartiallyPaid;

                await _unitOfWork.Booking.UpdateAsync(booking);

                await _unitOfWork.PayFastTransaction.UpdateAsync(transaction);

                // Persist the payment and status updates.
                await _unitOfWork.CommitAsync();

                _logger.LogInformation(
                    "PayFast payment successfully processed. Booking: {BookingId}, Reference: {Reference}, Amount: {Amount}",
                    booking.Id,
                    paymentReference,
                    receivedAmount);

                return Content("OK");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing PayFast ITN.");

                return StatusCode(500);
            }
        }

        // =====================================================
        // CUSTOMER RETURN
        // =====================================================

        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> Success(string reference)
        {
            var transaction =
                await _unitOfWork.PayFastTransaction.GetAsync(
                    x => x.PaymentReference == reference,
                    "Booking");

            if (transaction == null)
                return NotFound();

            return View("Result", transaction);
        }

        // =====================================================
        // CUSTOMER CANCEL
        // =====================================================

        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> Cancel(string reference)
        {
            var transaction =
                await _unitOfWork.PayFastTransaction.GetAsync(
                    x => x.PaymentReference == reference,
                    "Booking");

            if (transaction == null)
                return NotFound();

            // Do not mark it failed or cancelled here.
            // PayFast may still send a valid ITN notification.

            ViewBag.WasCancelled = true;

            return View("Result", transaction);
        }
    }
}

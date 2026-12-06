
using MasCleaners.Interfaces;
using MasCleaners.Models;
using MasCleaners.Services;
using MasCleaners.ViewModels;
using MasCleaners.ViewModels.Paystack;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Claims;
using System.Text.Json;

namespace MasCleaners.Controllers
{
    [Authorize]
    public class PaystackController : Controller
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly PaystackService _paystackService;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<PaystackController> _logger;
        private readonly IInvoiceService _invoiceService;

        public PaystackController(
            IUnitOfWork unitOfWork,
            PaystackService paystackService,
            UserManager<ApplicationUser> userManager,
            ILogger<PaystackController> logger,
            IInvoiceService invoiceService)
        {
            _unitOfWork = unitOfWork;
            _paystackService = paystackService;
            _userManager = userManager;
            _logger = logger;
            _invoiceService = invoiceService;
        }

        // =====================================================
        // INITIATE PAYMENT
        // =====================================================

        [HttpGet]
        public async Task<IActionResult> Initiate(int bookingId)
        {
            var userId = _userManager.GetUserId(User);

            if (string.IsNullOrWhiteSpace(userId))
                return Challenge();

            var customer = await _unitOfWork.Customer.GetAsync(
                x => x.ApplicationUserId == userId,
                "ApplicationUser");

            if (customer == null)
                return NotFound("Customer account was not found.");

            // Verify booking ownership.
            var booking = await _unitOfWork.Booking.GetAsync(
                x => x.Id == bookingId &&
                     x.CustomerId == customer.Id,
                "Customer,Customer.ApplicationUser");

            if (booking == null)
                return NotFound();

            if (booking.Status != BookingStatus.Confirmed)
            {
                TempData["Error"] =
                    "Only confirmed bookings can be paid online.";

                return RedirectToAction(
                    "BookingDetails",
                    "Customer",
                    new { id = bookingId });
            }

            if (booking.PaymentStatus == PaymentStatus.Paid)
            {
                TempData["Info"] =
                    "This booking has already been paid.";

                return RedirectToAction(
                    "BookingDetails",
                    "Customer",
                    new { id = bookingId });
            }

            if (booking.PaymentStatus == PaymentStatus.NotRequired)
            {
                return BadRequest(
                    "Payment is not required for this booking.");
            }

            // Calculate the outstanding balance.
            var payments = await _unitOfWork.Payment.GetAllAsync(
                x => x.BookingId == booking.Id);

            var totalPaid = payments.Sum(x => x.Amount);

            var outstanding = Math.Round(
                booking.Total - totalPaid,
                2);

            if (outstanding <= 0)
            {
                TempData["Info"] =
                    "There is no outstanding balance on this booking.";

                return RedirectToAction(
                    "BookingDetails",
                    "Customer",
                    new { id = booking.Id });
            }

            var email = customer.ApplicationUser?.Email
                ?? User.FindFirstValue(ClaimTypes.Email);

            if (string.IsNullOrWhiteSpace(email))
                return BadRequest("A valid email address is required.");

            var reference =
                $"MASPS-{Guid.NewGuid():N}".ToUpperInvariant();

            var transaction = new PaystackTransaction
            {
                BookingId = booking.Id,
                Reference = reference,
                Amount = outstanding,
                Currency = "ZAR",
                Status = PaystackTransactionStatus.Pending,
                CreatedDate = DateTime.UtcNow
            };

            await _unitOfWork.PaystackTransaction.AddAsync(transaction);
            await _unitOfWork.CommitAsync();

            try
            {
                var amountInCents = checked((long)Math.Round(
                    outstanding * 100m,
                    MidpointRounding.AwayFromZero));

                // Paystack appends the transaction reference
                // when redirecting the customer back to this URL.
                var callbackUrl = Url.Action(
                    nameof(Callback),
                    "Paystack",
                    null,
                    Request.Scheme,
                    Request.Host.Value);

                if (string.IsNullOrWhiteSpace(callbackUrl))
                {
                    throw new InvalidOperationException(
                        "Unable to generate the Paystack callback URL.");
                }

                var result =
                    await _paystackService.InitializeTransactionAsync(
                        email,
                        amountInCents,
                        reference,
                        callbackUrl,
                        booking.Id);

                if (result == null ||
                    string.IsNullOrWhiteSpace(result.AuthorizationUrl))
                {
                    throw new InvalidOperationException(
                        "Paystack did not return a checkout URL.");
                }

                // Validate the returned checkout URL.
                if (!Uri.TryCreate(
                    result.AuthorizationUrl,
                    UriKind.Absolute,
                    out var authorizationUri) ||
                    authorizationUri.Scheme != Uri.UriSchemeHttps ||
                    !string.Equals(
                        authorizationUri.Host,
                        "checkout.paystack.com",
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "Paystack returned an invalid checkout URL.");
                }

                transaction.AccessCode = result.AccessCode;

                await _unitOfWork.PaystackTransaction.UpdateAsync(transaction);
                await _unitOfWork.CommitAsync();

                return Redirect(result.AuthorizationUrl);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Could not initialize Paystack payment for booking {BookingId}.",
                    booking.Id);

                transaction.Status = PaystackTransactionStatus.Failed;
                transaction.FailureReason =
                    "Unable to initialize payment with Paystack.";

                await _unitOfWork.PaystackTransaction.UpdateAsync(transaction);
                await _unitOfWork.CommitAsync();

                TempData["Error"] =
                    "We could not start your payment. Please try again.";

                return RedirectToAction(
                    "BookingDetails",
                    "Customer",
                    new { id = booking.Id });
            }
        }



        [Authorize(Roles = "Customer")]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> InitiateNewBooking(BookingCreateVM model)
        {
            PaystackTransaction? transaction = null;
            Booking? booking = null;

            try
            {
                var userId = _userManager.GetUserId(User);

                if (string.IsNullOrWhiteSpace(userId))
                    return Challenge();

                // =========================================
                // LOAD CUSTOMER
                // =========================================

                var customer = await _unitOfWork.Customer.GetAsync(
                    x => x.ApplicationUserId == userId && x.IsActive,
                    "ApplicationUser,Addresses");

                if (customer == null)
                {
                    TempData["ErrorMessage"] = "Customer account was not found.";
                    return RedirectToAction("Index", "Cart");
                }

                // =========================================
                // LOAD ACTIVE CART
                // =========================================

                var cart = await _unitOfWork.Cart.GetAsync(
                    x => x.UserId == userId && x.IsActive,
                    "CartItems,CartItems.ServiceOption");

                if (cart == null || cart.CartItems == null || !cart.CartItems.Any())
                {
                    TempData["ErrorMessage"] = "Your cart is empty.";
                    return RedirectToAction("Index", "Cart");
                }

                // =========================================
                // VALIDATE DATE AND TIME
                // =========================================

                var today = DateTime.Today;

                if (!model.BookingDate.HasValue ||
                    model.BookingDate.Value.Date < today)
                {
                    ModelState.AddModelError(
                        nameof(model.BookingDate),
                        "Please select today or a future booking date.");
                }

                if (!model.BookingTime.HasValue)
                {
                    ModelState.AddModelError(
                        nameof(model.BookingTime),
                        "Please select a booking time.");
                }
                else
                {
                    var time = model.BookingTime.Value;

                    if (time < new TimeSpan(7, 0, 0) ||
                        time > new TimeSpan(15, 0, 0) ||
                        time.Ticks % TimeSpan.TicksPerHour != 0)
                    {
                        ModelState.AddModelError(
                            nameof(model.BookingTime),
                            "Please select a valid start time between 7:00 AM and 3:00 PM.");
                    }

                    if (model.BookingDate.HasValue &&
                        model.BookingDate.Value.Date == today &&
                        time <= DateTime.Now.TimeOfDay)
                    {
                        ModelState.AddModelError(
                            nameof(model.BookingTime),
                            "Please select a future booking time.");
                    }
                }

                // =========================================
                // VALIDATE CART ITEMS
                // =========================================

                if (cart.CartItems.Any(x =>
                    x.Quantity < 1 ||
                    x.ServiceOption == null ||
                    !x.ServiceOption.IsActive ||
                    x.ServiceOption.Price < 0))
                {
                    TempData["ErrorMessage"] =
                        "One or more services are no longer available. Please review your cart.";

                    return RedirectToAction("Index", "Cart");
                }

                // =========================================
                // VALIDATE SELECTED ADDRESSES
                // =========================================

                var selectedAddressIds = (model.SelectedAddressIds ?? new List<int>())
                    .Distinct()
                    .ToList();

                var customerAddresses = customer.Addresses
                    .Where(x => x.IsActive && selectedAddressIds.Contains(x.Id))
                    .ToList();

                if (customerAddresses.Count != selectedAddressIds.Count)
                {
                    ModelState.AddModelError(
                        nameof(model.SelectedAddressIds),
                        "One or more selected addresses are invalid.");
                }

                // =========================================
                // VALIDATE NEW ADDRESSES
                // =========================================

                foreach (var addressInput in
                         model.NewAddresses ?? new List<BookingAddressInputVM>())
                {
                    if (string.IsNullOrWhiteSpace(addressInput.AddressName) &&
                        string.IsNullOrWhiteSpace(addressInput.AddressLine1) &&
                        string.IsNullOrWhiteSpace(addressInput.City) &&
                        string.IsNullOrWhiteSpace(addressInput.Province))
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(addressInput.AddressName) ||
                        string.IsNullOrWhiteSpace(addressInput.AddressLine1) ||
                        string.IsNullOrWhiteSpace(addressInput.City) ||
                        string.IsNullOrWhiteSpace(addressInput.Province))
                    {
                        ModelState.AddModelError(
                            nameof(model.NewAddresses),
                            "Please complete all required fields for each new address.");
                    }
                }

                // =========================================
                // RETURN TO FORM IF INVALID
                // =========================================

                if (!ModelState.IsValid)
                {
                    model.IsAuthenticated = true;

                    model.AvailableAddresses = customer.Addresses
                        .Where(x => x.IsActive)
                        .ToList();

                    model.CartItems = cart.CartItems
                        .Where(x => x.ServiceOption != null)
                        .Select(x => new BookingCartItemVM
                        {
                            ServiceOptionId = x.ServiceOptionId,
                            ServiceName = x.ServiceOption!.Name,
                            Quantity = x.Quantity,
                            UnitPrice = x.ServiceOption.Price,
                            TotalPrice = x.ServiceOption.Price * x.Quantity
                        })
                        .ToList();

                    model.Subtotal = model.CartItems.Sum(x => x.TotalPrice);
                    model.Total = model.Subtotal;

                    return View("Create", model);
                }

                // =========================================
                // BUILD BOOKING ITEMS
                // =========================================

                var bookingItems = cart.CartItems.Select(item =>
                {
                    var service = item.ServiceOption!;

                    return new BookingItem
                    {
                        ServiceOptionId = service.Id,
                        ServiceName = service.Name,
                        Quantity = item.Quantity,
                        UnitPrice = service.Price,
                        TotalPrice = service.Price * item.Quantity
                    };
                }).ToList();

                var subtotal = bookingItems.Sum(x => x.TotalPrice);

                // =========================================
                // CREATE BOOKING
                // =========================================

                booking = new Booking
                {
                    BookingReference = $"MAS-{Guid.NewGuid():N}"
                        .Substring(0, 12)
                        .ToUpperInvariant(),

                    CustomerId = customer.Id,
                    BookingDate = model.BookingDate!.Value.Date,
                    BookingTime = model.BookingTime!.Value,
                    CustomerNotes = model.CustomerNotes?.Trim(),

                    Subtotal = subtotal,
                    Total = subtotal,

                    Status = BookingStatus.Pending,
                    PaymentStatus = PaymentStatus.Pending,

                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now,

                    BookingItems = bookingItems,
                    Addresses = customerAddresses
                };

                // =========================================
                // ADD NEW CUSTOMER ADDRESSES
                // =========================================

                foreach (var addressInput in
                         model.NewAddresses ?? new List<BookingAddressInputVM>())
                {
                    if (string.IsNullOrWhiteSpace(addressInput.AddressName) &&
                        string.IsNullOrWhiteSpace(addressInput.AddressLine1) &&
                        string.IsNullOrWhiteSpace(addressInput.City) &&
                        string.IsNullOrWhiteSpace(addressInput.Province))
                    {
                        continue;
                    }

                    var newAddress = new CustomerAddress
                    {
                        CustomerId = customer.Id,
                        AddressName = addressInput.AddressName.Trim(),
                        AddressLine1 = addressInput.AddressLine1.Trim(),
                        AddressLine2 = addressInput.AddressLine2?.Trim(),
                        City = addressInput.City.Trim(),
                        Province = addressInput.Province.Trim(),
                        PostalCode = addressInput.PostalCode?.Trim(),

                        IsActive = true,
                        IsDefault = false,

                        CreatedDate = DateTime.Now,
                        UpdatedDate = DateTime.Now
                    };

                    booking.Addresses.Add(newAddress);
                    customer.Addresses.Add(newAddress);
                }

                // =========================================
                // SAVE BOOKING AND CLOSE CART
                // =========================================

                await _unitOfWork.Booking.AddAsync(booking);

                cart.IsActive = false;

                await _unitOfWork.CommitAsync();

                _logger.LogInformation(
                    "New Paystack booking created. BookingId: {BookingId}, Reference: {BookingReference}",
                    booking.Id,
                    booking.BookingReference);

                // =========================================
                // GET CUSTOMER EMAIL
                // =========================================

                var email = customer.ApplicationUser?.Email
                    ?? User.FindFirstValue(ClaimTypes.Email);

                if (string.IsNullOrWhiteSpace(email))
                {
                    TempData["ErrorMessage"] =
                        "Your booking was saved, but a valid email address is required to start payment.";

                    return RedirectToAction(
                        "BookingDetails",
                        "Customer",
                        new { id = booking.Id });
                }

                // =========================================
                // CREATE PAYSTACK TRANSACTION
                // =========================================

                var outstanding = Math.Round(booking.Total, 2);

                if (outstanding <= 0)
                {
                    TempData["ErrorMessage"] =
                        "Your booking was saved, but its total is invalid for online payment.";

                    return RedirectToAction(
                        "BookingDetails",
                        "Customer",
                        new { id = booking.Id });
                }

                var reference = $"MASPS-{Guid.NewGuid():N}".ToUpperInvariant();

                transaction = new PaystackTransaction
                {
                    BookingId = booking.Id,
                    Reference = reference,
                    Amount = outstanding,
                    Currency = "ZAR",
                    Status = PaystackTransactionStatus.Pending,
                    CreatedDate = DateTime.UtcNow
                };

                await _unitOfWork.PaystackTransaction.AddAsync(transaction);
                await _unitOfWork.CommitAsync();

                // =========================================
                // INITIALIZE PAYSTACK
                // =========================================

                var amountInCents = checked((long)Math.Round(
                    outstanding * 100m,
                    MidpointRounding.AwayFromZero));

                var callbackUrl = Url.Action(
                    nameof(NewBookingCallback),
                    "Paystack",
                    null,
                    Request.Scheme,
                    Request.Host.Value);

                if (string.IsNullOrWhiteSpace(callbackUrl))
                {
                    throw new InvalidOperationException(
                        "Unable to generate the Paystack callback URL.");
                }

                var result = await _paystackService.InitializeTransactionAsync(
                    email,
                    amountInCents,
                    reference,
                    callbackUrl,
                    booking.Id);

                if (result == null ||
                    string.IsNullOrWhiteSpace(result.AuthorizationUrl))
                {
                    throw new InvalidOperationException(
                        "Paystack did not return a checkout URL.");
                }

                if (!Uri.TryCreate(
                        result.AuthorizationUrl,
                        UriKind.Absolute,
                        out var authorizationUri) ||
                    authorizationUri.Scheme != Uri.UriSchemeHttps ||
                    !string.Equals(
                        authorizationUri.Host,
                        "checkout.paystack.com",
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "Paystack returned an invalid checkout URL.");
                }

                transaction.AccessCode = result.AccessCode;

                await _unitOfWork.PaystackTransaction.UpdateAsync(transaction);
                await _unitOfWork.CommitAsync();

                _logger.LogInformation(
                    "Paystack initialized for booking {BookingId}. Reference: {Reference}",
                    booking.Id,
                    reference);

                return Redirect(result.AuthorizationUrl);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Failed to create booking or initialize Paystack payment.");

                // Only update the transaction created by this request.
                if (transaction != null &&
                    transaction.Status == PaystackTransactionStatus.Pending)
                {
                    transaction.Status = PaystackTransactionStatus.Failed;
                    transaction.FailureReason =
                        "Unable to initialize payment with Paystack.";

                    await _unitOfWork.PaystackTransaction.UpdateAsync(transaction);
                    await _unitOfWork.CommitAsync();
                }

                TempData["ErrorMessage"] = booking != null
                    ? "Your booking was saved, but we could not start your payment. Please try again from your booking details."
                    : "We could not complete your booking. Please try again.";

                if (booking != null)
                {
                    return RedirectToAction(
                        "BookingDetails",
                        "Customer",
                        new { id = booking.Id });
                }

                return RedirectToAction("Create");
            }
        }

        // =====================================================
        // CUSTOMER CALLBACK
        // =====================================================

        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> Callback(string reference)
        {
            if (string.IsNullOrWhiteSpace(reference))
                return BadRequest("Payment reference is required.");

            try
            {
                var transaction =
                    await _unitOfWork.PaystackTransaction.GetAsync(
                        x => x.Reference == reference,
                        "Booking");

                if (transaction == null)
                    return NotFound("Payment transaction was not found.");

                // Do not process a completed transaction again.
                if (transaction.Status ==
                    PaystackTransactionStatus.Completed)
                {
                    return RedirectToAction(
                        nameof(Result),
                        new { reference });
                }

                // Verify directly with Paystack.
                var verified =
                    await _paystackService.VerifyTransactionAsync(reference);

                if (verified == null)
                {
                    TempData["PaymentMessage"] =
                        "Your payment is awaiting confirmation. Please check again shortly.";

                    return RedirectToAction(
                        nameof(Result),
                        new { reference });
                }

                await ProcessVerifiedPaymentAsync(
                    transaction,
                    verified);

                return RedirectToAction(
                    nameof(Result),
                    new { reference });
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Paystack callback processing failed for reference {Reference}.",
                    reference);

                TempData["PaymentMessage"] =
                    "We encountered a problem confirming your payment. Please check your payment status again.";

                return RedirectToAction(
                    nameof(Result),
                    new { reference });
            }
        }


        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> NewBookingCallback(string reference)
        {
            if (string.IsNullOrWhiteSpace(reference))
            {
                TempData["Error"] = "The payment reference is missing.";
                return RedirectToAction(nameof(Result));
            }

            try
            {
                var transaction = await _unitOfWork.PaystackTransaction.GetAsync(
                    x => x.Reference == reference,
                    "Booking,Booking.Customer");

                if (transaction == null)
                {
                    _logger.LogWarning(
                        "New booking Paystack transaction not found. Reference: {Reference}",
                        reference);

                    TempData["Error"] = "We could not locate your payment transaction.";
                    return RedirectToAction(nameof(Result), new { reference });
                }

                // Prevent processing an already completed transaction again.
                if (transaction.Status == PaystackTransactionStatus.Completed)
                {
                    return RedirectToAction(nameof(Result), new { reference });
                }

                if (transaction.Booking == null)
                {
                    _logger.LogError(
                        "Booking was not found for Paystack reference {Reference}",
                        reference);

                    TempData["Error"] = "The booking associated with this payment could not be found.";
                    return RedirectToAction(nameof(Result), new { reference });
                }

                // Verify the transaction directly with Paystack.
                var verifiedTransaction =
                    await _paystackService.VerifyTransactionAsync(reference);

                if (verifiedTransaction == null)
                {
                    TempData["Error"] =
                        "We could not verify your payment yet. Please try again shortly.";

                    return RedirectToAction(nameof(Result), new { reference });
                }

                var processed = await ProcessNewBookingPaymentAsync(
                    transaction,
                    verifiedTransaction);

                if (processed)
                {
                    TempData["Success"] =
                        "Your payment was successfully received. Your booking is awaiting confirmation.";
                }
                else
                {
                    TempData["Error"] =
                        "Your payment has not been completed. Please contact MAS Cleaners if money was deducted.";
                }

                return RedirectToAction(nameof(NewResult), new { reference });
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error processing new booking Paystack callback. Reference: {Reference}",
                    reference);

                TempData["Error"] =
                    "We encountered a problem verifying your payment. Please contact MAS Cleaners if money was deducted.";

                return RedirectToAction(nameof(Result), new { reference });
            }
        }

        // =====================================================
        // PAYSTACK WEBHOOK
        // =====================================================

        [AllowAnonymous]
        [HttpPost]
        [IgnoreAntiforgeryToken]
        public async Task<IActionResult> Webhook()
        {
            using var memoryStream = new MemoryStream();

            await Request.Body.CopyToAsync(memoryStream);

            var rawBody = memoryStream.ToArray();

            var newSignature =
                Request.Headers["Paystack-Signature"].ToString();

            var legacySignature =
                Request.Headers["x-paystack-signature"].ToString();

            if (!_paystackService.VerifyWebhookSignature(
                rawBody,
                newSignature,
                legacySignature))
            {
                _logger.LogWarning(
                    "Paystack webhook rejected: invalid signature.");

                return Unauthorized();
            }

            try
            {
                using var document = JsonDocument.Parse(rawBody);

                var root = document.RootElement;

                var eventName = root.TryGetProperty(
                    "event",
                    out var eventElement)
                    ? eventElement.GetString()
                    : null;

                if (!string.Equals(
                    eventName,
                    "charge.success",
                    StringComparison.OrdinalIgnoreCase))
                {
                    return Ok();
                }

                if (!root.TryGetProperty("data", out var data) ||
                    !data.TryGetProperty(
                        "reference",
                        out var referenceElement))
                {
                    return BadRequest();
                }

                var reference = referenceElement.GetString();

                if (string.IsNullOrWhiteSpace(reference))
                    return BadRequest();

                var transaction =
                    await _unitOfWork.PaystackTransaction.GetAsync(
                        x => x.Reference == reference,
                        "Booking");

                if (transaction == null)
                {
                    _logger.LogWarning(
                        "Paystack webhook received unknown reference {Reference}.",
                        reference);

                    return Ok();
                }

                // Already completed: acknowledge duplicate notification.
                if (transaction.Status ==
                    PaystackTransactionStatus.Completed)
                {
                    return Ok();
                }

                // Never trust the webhook payload alone.
                var verified =
                    await _paystackService.VerifyTransactionAsync(reference);

                if (verified == null)
                    return StatusCode(500);

                await ProcessVerifiedPaymentAsync(
                    transaction,
                    verified);

                return Ok();
            }
            catch (DbUpdateException ex)
            {
                _logger.LogWarning(
                    ex,
                    "Possible duplicate Paystack notification.");

                // Allow Paystack to retry if the database operation
                // genuinely failed.
                return StatusCode(500);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Paystack webhook processing failed.");

                return StatusCode(500);
            }
        }

        // =====================================================
        // PROCESS VERIFIED PAYMENT
        // =====================================================

        private async Task ProcessVerifiedPaymentAsync(
            PaystackTransaction transaction,
            PaystackVerifyData verified)
        {
            if (transaction.Status ==
                PaystackTransactionStatus.Completed)
            {
                return;
            }

            if (transaction.Booking == null)
            {
                throw new InvalidOperationException(
                    "The booking associated with this transaction was not found.");
            }

            if (!string.Equals(
                verified.Reference,
                transaction.Reference,
                StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Paystack reference does not match.");
            }

            // -------------------------------------------------
            // CHECK PAYMENT STATUS
            // -------------------------------------------------

            if (!string.Equals(
                verified.Status,
                "success",
                StringComparison.OrdinalIgnoreCase))
            {
                // Do not mark a still-pending transaction as failed.
                if (string.Equals(
                    verified.Status,
                    "pending",
                    StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                var existingPayment =
                    await _unitOfWork.Payment.GetAllAsync(
                        x => x.BookingId == transaction.BookingId);

                // Do not overwrite a previous partial payment.
                if (!existingPayment.Any())
                {
                    transaction.Booking.PaymentStatus =
                        PaymentStatus.Failed;

                    await _unitOfWork.Booking.UpdateAsync(
                        transaction.Booking);
                }

                transaction.Status =
                    PaystackTransactionStatus.Failed;

                transaction.FailureReason =
                    verified.GatewayResponse ?? verified.Status;

                await _unitOfWork.PaystackTransaction.UpdateAsync(
                    transaction);

                await _unitOfWork.CommitAsync();

                return;
            }

            // -------------------------------------------------
            // VALIDATE AMOUNT AND CURRENCY
            // -------------------------------------------------

            var expectedCents = checked((long)Math.Round(
                transaction.Amount * 100m,
                MidpointRounding.AwayFromZero));

            if (verified.Amount != expectedCents ||
                !string.Equals(
                    verified.Currency,
                    transaction.Currency,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Paystack amount or currency does not match the stored transaction.");
            }

            var booking = transaction.Booking;

            if (booking.Status != BookingStatus.Confirmed)
            {
                throw new InvalidOperationException(
                    "The booking is no longer eligible for online payment.");
            }

            // -------------------------------------------------
            // CHECK FOR EXISTING PAYMENT BY REFERENCE
            // -------------------------------------------------

            var existingReferencePayment =
                await _unitOfWork.Payment.GetAsync(
                    x => x.TransactionReference == transaction.Reference);

            if (existingReferencePayment != null)
            {
                // Recover safely if a previous processing attempt
                // recorded the payment but did not complete the
                // Paystack transaction update.
                transaction.Payment = existingReferencePayment;
                transaction.PaymentId = existingReferencePayment.Id;
                transaction.PaystackTransactionId =
                    verified.Id.ToString(CultureInfo.InvariantCulture);

                transaction.Status =
                    PaystackTransactionStatus.Completed;

                transaction.CompletedDate ??= DateTime.UtcNow;
                transaction.FailureReason = null;

                await _unitOfWork.PaystackTransaction.UpdateAsync(
                    transaction);

                await _unitOfWork.CommitAsync();

                return;
            }

            // -------------------------------------------------
            // CHECK DUPLICATE PAYSTACK TRANSACTION ID
            // -------------------------------------------------

            var paystackId = verified.Id.ToString(
                CultureInfo.InvariantCulture);

            var duplicateTransaction =
                await _unitOfWork.PaystackTransaction.GetAsync(
                    x => x.PaystackTransactionId == paystackId);

            if (duplicateTransaction != null &&
                duplicateTransaction.Id != transaction.Id)
            {
                throw new InvalidOperationException(
                    "This Paystack transaction ID has already been processed.");
            }

            // -------------------------------------------------
            // CALCULATE OUTSTANDING BALANCE
            // -------------------------------------------------

            var existingPayments =
                await _unitOfWork.Payment.GetAllAsync(
                    x => x.BookingId == booking.Id);

            var totalAlreadyPaid =
                existingPayments.Sum(x => x.Amount);

            var outstanding = Math.Round(
                booking.Total - totalAlreadyPaid,
                2);

            if (outstanding <= 0 ||
                transaction.Amount > outstanding)
            {
                throw new InvalidOperationException(
                    "The payment exceeds the booking's current outstanding balance.");
            }

            // -------------------------------------------------
            // SAVE PAYMENT AND TRANSACTION ATOMICALLY
            // -------------------------------------------------

            await _unitOfWork.BeginTransactionAsync();

            try
            {
                var payment = new Payment
                {
                    BookingId = booking.Id,
                    Amount = transaction.Amount,
                    PaymentMethod = PaymentMethod.Paystack,
                    TransactionReference = transaction.Reference,
                    PaymentDate = verified.PaidAt?.Date
                        ?? DateTime.Today,
                    Notes =
                        $"Paystack payment. Reference: {transaction.Reference}",
                    CreatedDate = DateTime.Now
                };

                await _unitOfWork.Payment.AddAsync(payment);

                transaction.Payment = payment;
                transaction.PaystackTransactionId = paystackId;
                transaction.Status =
                    PaystackTransactionStatus.Completed;

                transaction.CompletedDate = DateTime.UtcNow;
                transaction.FailureReason = null;

                var totalPaidAfterPayment =
                    totalAlreadyPaid + transaction.Amount;

                booking.PaymentStatus =
                    totalPaidAfterPayment >= booking.Total
                        ? PaymentStatus.Paid
                        : PaymentStatus.PartiallyPaid;

                await _unitOfWork.Booking.UpdateAsync(booking);

                await _unitOfWork.PaystackTransaction.UpdateAsync(
                    transaction);

                await _unitOfWork.CommitAsync();

                await _unitOfWork.CommitTransactionAsync();

                _logger.LogInformation(
                    "Paystack payment processed successfully. Booking {BookingId}, reference {Reference}, amount {Amount}.",
                    booking.Id,
                    transaction.Reference,
                    transaction.Amount);
            }
            catch
            {
                await _unitOfWork.RollbackTransactionAsync();
                throw;
            }
        }


        private async Task<bool> ProcessNewBookingPaymentAsync(
            PaystackTransaction transaction,
            PaystackVerifyData verified)
        {
            if (transaction.Status == PaystackTransactionStatus.Completed)
                return true;

            var booking = transaction.Booking;

            if (booking == null)
            {
                _logger.LogError(
                    "Booking is missing for Paystack transaction {Reference}",
                    transaction.Reference);

                return false;
            }

            // Verify the reference.
            if (!string.Equals(
                verified.Reference,
                transaction.Reference,
                StringComparison.Ordinal))
            {
                _logger.LogWarning(
                    "Paystack reference mismatch. Expected {Expected}, received {Actual}",
                    transaction.Reference,
                    verified.Reference);

                return false;
            }


            // Paystack must report a successful transaction.
            if (!string.Equals(
                verified.Status,
                "success",
                StringComparison.OrdinalIgnoreCase))
            {
                var gatewayStatus = verified.Status?.Trim().ToLowerInvariant();

                switch (gatewayStatus)
                {
                    case "failed":
                        transaction.Status = PaystackTransactionStatus.Failed;
                        transaction.FailureReason =
                            verified.GatewayResponse ?? "Paystack payment failed.";

                        _logger.LogWarning(
                            "Paystack payment failed. Reference: {Reference}, Response: {Response}",
                            transaction.Reference,
                            verified.GatewayResponse);

                        break;

                    case "abandoned":
                    case "cancelled":
                    case "canceled":
                        transaction.Status = PaystackTransactionStatus.Cancelled;
                        transaction.FailureReason =
                            "The customer cancelled or abandoned the Paystack checkout.";

                        _logger.LogInformation(
                            "Paystack payment was abandoned or cancelled. Reference: {Reference}",
                            transaction.Reference);

                        break;

                    case "pending":
                    case "ongoing":
                        // Leave the transaction pending.
                        transaction.FailureReason =
                            "Payment is awaiting confirmation from Paystack.";

                        _logger.LogInformation(
                            "Paystack payment is still pending. Reference: {Reference}",
                            transaction.Reference);

                        break;

                    default:
                        // Unknown gateway statuses must not be treated as successful
                        // or incorrectly classified as cancelled.
                        _logger.LogWarning(
                            "Unrecognised Paystack status {Status} for reference {Reference}",
                            verified.Status,
                            transaction.Reference);

                        break;
                }

                await _unitOfWork.PaystackTransaction.UpdateAsync(transaction);
                await _unitOfWork.CommitAsync();

                return false;
            }

            // Verify the amount. Paystack returns the amount in the smallest
            // currency unit, so ZAR amounts are converted to cents.
            var expectedAmountInCents = checked(
                (long)Math.Round(
                    transaction.Amount * 100m,
                    MidpointRounding.AwayFromZero));

            if (verified.Amount != expectedAmountInCents)
            {
                _logger.LogWarning(
                    "Paystack amount mismatch for {Reference}. Expected {Expected}, received {Actual}",
                    transaction.Reference,
                    expectedAmountInCents,
                    verified.Amount);

                transaction.FailureReason = "The verified payment amount does not match the booking amount.";
                transaction.Status = PaystackTransactionStatus.Failed;

                await _unitOfWork.PaystackTransaction.UpdateAsync(transaction);
                await _unitOfWork.CommitAsync();

                return false;
            }

            // Verify currency.
            if (!string.Equals(
                verified.Currency,
                transaction.Currency,
                StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning(
                    "Paystack currency mismatch for {Reference}. Expected {Expected}, received {Actual}",
                    transaction.Reference,
                    transaction.Currency,
                    verified.Currency);

                transaction.FailureReason = "The verified payment currency does not match.";
                transaction.Status = PaystackTransactionStatus.Failed;

                await _unitOfWork.PaystackTransaction.UpdateAsync(transaction);
                await _unitOfWork.CommitAsync();

                return false;
            }

            // Check whether this payment has already been recorded.
            var existingPayment = await _unitOfWork.Payment.GetAsync(
                x => x.TransactionReference == transaction.Reference);

            if (existingPayment != null)
            {
                transaction.PaymentId = existingPayment.Id;
                transaction.PaystackTransactionId = verified.Id.ToString();
                transaction.Status = PaystackTransactionStatus.Completed;
                transaction.CompletedDate = verified.PaidAt ?? DateTime.UtcNow;
                transaction.FailureReason = null;

                await _unitOfWork.PaystackTransaction.UpdateAsync(transaction);
                await _unitOfWork.CommitAsync();

                return true;
            }

            // Prevent the same Paystack transaction from being recorded twice.
            var duplicateGatewayTransaction =
                await _unitOfWork.PaystackTransaction.GetAsync(
                    x => x.PaystackTransactionId == verified.Id.ToString()
                         && x.Id != transaction.Id);

            if (duplicateGatewayTransaction != null)
            {
                _logger.LogWarning(
                    "Paystack transaction ID {TransactionId} is already linked to another local transaction.",
                    verified.Id);

                return false;
            }

            // Calculate any payments already received for this booking.
            var existingPayments = await _unitOfWork.Payment.GetAllAsync(
                x => x.BookingId == booking.Id);

            var totalAlreadyPaid = existingPayments.Sum(x => x.Amount);

            var outstandingAmount = Math.Round(
                booking.Total - totalAlreadyPaid,
                2);

            if (outstandingAmount <= 0)
            {
                _logger.LogWarning(
                    "Booking {BookingId} has no outstanding balance, but Paystack transaction {Reference} was successful.",
                    booking.Id,
                    transaction.Reference);

                transaction.FailureReason =
                    "The booking has no outstanding balance. Payment requires reconciliation.";

                await _unitOfWork.PaystackTransaction.UpdateAsync(transaction);
                await _unitOfWork.CommitAsync();

                return false;
            }

            if (transaction.Amount > outstandingAmount)
            {
                _logger.LogWarning(
                    "Paystack transaction {Reference} exceeds booking {BookingId}'s outstanding balance.",
                    transaction.Reference,
                    booking.Id);

                transaction.FailureReason =
                    "The payment exceeds the outstanding booking balance and requires reconciliation.";

                await _unitOfWork.PaystackTransaction.UpdateAsync(transaction);
                await _unitOfWork.CommitAsync();

                return false;
            }

            await _unitOfWork.BeginTransactionAsync();

            try
            {
                var payment = new Models.Payment
                {
                    BookingId = booking.Id,
                    Amount = transaction.Amount,
                    PaymentMethod = PaymentMethod.Paystack,
                    TransactionReference = transaction.Reference,
                    PaymentDate = verified.PaidAt ?? DateTime.UtcNow,
                    Notes = "Online payment received through Paystack.",
                    CreatedDate = DateTime.UtcNow
                };

                await _unitOfWork.Payment.AddAsync(payment);

                // Update payment status only.
                // The booking itself must remain Pending until MAS Cleaners confirms it.
                var totalPaid = totalAlreadyPaid + transaction.Amount;

                booking.PaymentStatus =
                    totalPaid >= booking.Total
                        ? PaymentStatus.Paid
                        : PaymentStatus.PartiallyPaid;

                transaction.Payment = payment;
                transaction.PaystackTransactionId = verified.Id.ToString();
                transaction.Status = PaystackTransactionStatus.Completed;
                transaction.CompletedDate = verified.PaidAt ?? DateTime.UtcNow;
                transaction.FailureReason = null;

                await _unitOfWork.Booking.UpdateAsync(booking);
                await _unitOfWork.PaystackTransaction.UpdateAsync(transaction);

                await _unitOfWork.CommitAsync();
                await _unitOfWork.CommitTransactionAsync();

                // Generate an invoice only when the booking is fully paid.
                if (booking.PaymentStatus == PaymentStatus.Paid)
                {
                    try
                    {
                        var invoice = await _invoiceService.CreateForPaidBookingAsync(booking.Id, _userManager.GetUserId(User));
                    }
                    catch (Exception invoiceEx)
                    {
                        // Do not reverse a successfully verified payment because
                        // invoice generation failed.
                        _logger.LogError(
                            invoiceEx,
                            "Payment completed, but invoice generation failed for booking {BookingId}.",
                            booking.Id);
                    }
                }

                _logger.LogInformation(
                    "New booking payment successfully recorded. BookingId: {BookingId}, Reference: {Reference}, Amount: {Amount}",
                    booking.Id,
                    transaction.Reference,
                    transaction.Amount);

                return true;
            }
            catch
            {
                await _unitOfWork.RollbackTransactionAsync();
                throw;
            }
        }

        // =====================================================
        // PAYMENT RESULT
        // =====================================================

        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> Result(string reference)
        {
            if (string.IsNullOrWhiteSpace(reference))
                return BadRequest();

            var transaction =
                await _unitOfWork.PaystackTransaction.GetAsync(
                    x => x.Reference == reference,
                    "Booking");

            if (transaction == null)
                return NotFound();

            return View(transaction);
        }
        // =====================================================
        // PAYMENT RESULT
        // =====================================================

        [AllowAnonymous]
        [HttpGet]
        public async Task<IActionResult> NewResult(string reference)
        {
            if (string.IsNullOrWhiteSpace(reference))
                return BadRequest();

            var transaction =
                await _unitOfWork.PaystackTransaction.GetAsync(
                    x => x.Reference == reference,
                    "Booking");

            if (transaction == null)
                return NotFound();

            return View(transaction);
        }


    }
}

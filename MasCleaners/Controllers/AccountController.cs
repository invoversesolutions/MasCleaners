using MasCleaners.DataConnection;
using MasCleaners.Interfaces.Email;
using MasCleaners.Models;
using MasCleaners.Services;
using MasCleaners.ViewModels;
using MasCleaners.ViewModels.Account;
using MasCleaners.ViewModels.Customer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.Web.CodeGenerators.Mvc.Templates.BlazorIdentity.Pages;
using System.Text;

namespace MasCleaners.Controllers
{
    public class AccountController : Controller
    {
        // ======================================================
        // DEPENDENCIES
        // ======================================================

        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly SqlDbContext _context;
        private readonly ILogger<AccountController> _logger;
        private readonly CartService _cartService;
        private readonly IAccountEmailService _accountEmailService;

        public AccountController(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            SqlDbContext context,
            ILogger<AccountController> logger,CartService cartService, IAccountEmailService accountEmailService)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _context = context;
            _logger = logger;
            _cartService = cartService;
            _accountEmailService = accountEmailService;
        }
        // ======================================================
        // LOGIN - GET
        // ======================================================
        [HttpGet]
        public IActionResult Login(string? returnUrl = null)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToRoleDashboard();
            }
            var model = new LoginVM
            {
                ReturnUrl = returnUrl
            };

            return View(model);
        }
        // ======================================================
        // LOGIN - POST
        // ======================================================
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginVM model)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToRoleDashboard();
            }
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            try
            {
                var email = model.Email.Trim();

                var user = await _userManager.FindByEmailAsync(email);

                // Use a generic message so the form does not reveal
                // whether a particular email address has an account.
                if (user == null)
                {
                    _logger.LogWarning(
                        "Login failed because the account was not found.");

                    ModelState.AddModelError(
                        string.Empty,
                        "Invalid email address or password.");

                    return View(model);
                }

                //if (!user.IsActiveAccount())
                //{
                //    ModelState.AddModelError(
                //        string.Empty,
                //        "This account is currently inactive. Please contact support.");

                //    return View(model);
                //}

                var result = await _signInManager.PasswordSignInAsync(
                    user,
                    model.Password,
                    model.RememberMe,
                    lockoutOnFailure: true);

                if (result.Succeeded)
                {
                    if(User.IsInRole(StaticRoles.Role_Customer))
                    {
                        await _cartService.MigrateGuestCartAsync(user.Id, Request, Response);
                    }
        

                    _logger.LogInformation(
                        "User {UserId} signed in successfully.",
                        user.Id);

                    // Role-based destinations take precedence over ReturnUrl.
                    return RedirectToRoleDashboard(user);
                }

                if (result.IsLockedOut)
                {
                    _logger.LogWarning(
                        "Login attempt blocked because the account is locked.");

                    ModelState.AddModelError(
                        string.Empty,
                        "This account is temporarily locked. Please try again later.");

                    return View(model);
                }

                if (result.IsNotAllowed)
                {
                    if (!user.EmailConfirmed)
                    {
                        ModelState.AddModelError(
                            string.Empty,
                            "Please confirm your email address before signing in.");
                    }
                    else
                    {
                        ModelState.AddModelError(
                            string.Empty,
                            "Sign-in is not currently permitted for this account.");
                    }

                    return View(model);
                }

                _logger.LogWarning(
                    "Failed login attempt for user {UserId}.",
                    user.Id);

                ModelState.AddModelError(
                    string.Empty,
                    "Invalid email address or password.");

                return View(model);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred during login.");

                ModelState.AddModelError(
                    string.Empty,
                    "We could not sign you in right now. Please try again.");

                return View(model);
            }
        }
        // ======================================================
        // ROLE-BASED DASHBOARD REDIRECT
        // ======================================================
        private IActionResult RedirectToRoleDashboard(ApplicationUser? user = null)
        {
            // When called from the GET action, resolve the current user.
            if (user == null)
            {
                return RedirectToAction("Profile", "Account");
            }
            // Check the most privileged roles first.
            if (_userManager.IsInRoleAsync(user, StaticRoles.Role_Super)
                .GetAwaiter().GetResult())
            {
                return RedirectToAction("Index", "SuperDashboard");
            }

            if (_userManager.IsInRoleAsync(user, StaticRoles.Role_Admin)
                .GetAwaiter().GetResult())
            {
                return RedirectToAction("Index", "AdminDashboard");
            }

            if (_userManager.IsInRoleAsync(user, StaticRoles.Role_Compliance)
                .GetAwaiter().GetResult())
            {
                return RedirectToAction("Index", "ComplianceDashboard");
            }

            if (_userManager.IsInRoleAsync(user, StaticRoles.Role_Customer)
                .GetAwaiter().GetResult())
            {
                return RedirectToAction("Index", "Home");
            }

            _logger.LogWarning(
                "User {UserId} signed in but has no recognized application role.",
                user.Id);

            return RedirectToAction("AccessDenied", "Account");
        }

        // ======================================================
        // REGISTER - GET
        // ======================================================

        [HttpGet]
        public IActionResult Register()
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToAction("Index", "Home");
            }

            return View(new RegisterVM());
        }


        // ======================================================
        // REGISTER - POST
        // ======================================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(RegisterVM model)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                return RedirectToAction("Index", "Home");
            }

            if (!ModelState.IsValid)
            {
                return View(model);
            }

            // --------------------------------------------------
            // CHECK CUSTOMER ROLE
            // --------------------------------------------------

            if (!await _context.Roles.AnyAsync(
                role => role.Name == StaticRoles.Role_Customer))
            {
                _logger.LogError(
                    "Customer role is missing during registration.");

                ModelState.AddModelError(
                    string.Empty,
                    "Registration is temporarily unavailable. Please try again later.");

                return View(model);
            }

            // --------------------------------------------------
            // PREVENT DUPLICATE EMAIL
            // --------------------------------------------------

            var email = model.Email.Trim();

            var existingUser = await _userManager.FindByEmailAsync(email);

            if (existingUser != null)
            {
                ModelState.AddModelError(
                    nameof(model.Email),
                    "An account with this email address already exists.");

                return View(model);
            }

            await using var transaction =
                await _context.Database.BeginTransactionAsync();

            try
            {
                // ----------------------------------------------
                // CREATE IDENTITY USER
                // ----------------------------------------------

                var user = new ApplicationUser
                {
                    UserName = email,
                    Email = email,
                    PhoneNumber = model.PhoneNumber.Trim(),
                    EmailConfirmed = false
                };

                var createResult = await _userManager.CreateAsync(
                    user,
                    model.Password);

                if (!createResult.Succeeded)
                {
                    await transaction.RollbackAsync();

                    foreach (var error in createResult.Errors)
                    {
                        ModelState.AddModelError(
                            string.Empty,
                            error.Description);
                    }

                    return View(model);
                }

                // ----------------------------------------------
                // ASSIGN CUSTOMER ROLE ONLY
                // ----------------------------------------------

                var roleResult = await _userManager.AddToRoleAsync(
                    user,
                    StaticRoles.Role_Customer);

                if (!roleResult.Succeeded)
                {
                    await transaction.RollbackAsync();

                    foreach (var error in roleResult.Errors)
                    {
                        ModelState.AddModelError(
                            string.Empty,
                            error.Description);
                    }

                    _logger.LogError(
                        "Failed to assign Customer role to {Email}.",
                        email);

                    return View(model);
                }

                // ----------------------------------------------
                // CREATE CUSTOMER PROFILE
                // ----------------------------------------------

                var customer = new Customer
                {
                    ApplicationUserId = user.Id,
                    CustomerType = model.CustomerType,

                    FirstName = model.FirstName.Trim(),
                    LastName = model.LastName.Trim(),
                    PhoneNumber = model.PhoneNumber.Trim(),

                    CompanyName = model.CustomerType == CustomerType.Company
                        ? model.CompanyName?.Trim()
                        : null,

                    VatNumber = model.CustomerType == CustomerType.Company
                        ? model.VatNumber?.Trim()
                        : null,

                    IsActive = true,
                    CreatedDate = DateTime.Now,
                    UpdatedDate = DateTime.Now
                };

                _context.Customers.Add(customer);

                await _context.SaveChangesAsync();

                // ----------------------------------------------
                // COMMIT ACCOUNT AND PROFILE
                // ----------------------------------------------

                await transaction.CommitAsync();
                // ==============================================
                // REGISTRATION COMPLETED
                // ==============================================

                _logger.LogInformation(
                    "Customer account registered successfully: {Email}.",
                    email);

                // ==============================================
                // MIGRATE GUEST CART
                // ==============================================

                await _cartService.MigrateGuestCartAsync(
                    user.Id,
                    Request,
                    Response);

                // ==============================================
                // GENERATE EMAIL CONFIRMATION TOKEN
                // ==============================================

                var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);

                var encodedToken = WebEncoders.Base64UrlEncode(
                    Encoding.UTF8.GetBytes(token));

                // ==============================================
                // GENERATE CONFIRMATION URL
                // ==============================================

                var confirmationUrl = Url.Action(
                    nameof(ConfirmEmail),
                    "Account",
                    new
                    {
                        userId = user.Id,
                        token = encodedToken
                    },
                    Request.Scheme);

                // ==============================================
                // SEND CONFIRMATION EMAIL
                // ==============================================

                if (!string.IsNullOrWhiteSpace(confirmationUrl))
                {
                    try
                    {
                        await _accountEmailService.SendEmailConfirmationAsync(
                            email,
                            confirmationUrl);

                        _logger.LogInformation(
                            "Email confirmation message sent for {Email}.",
                            email);
                    }
                    catch (Exception emailEx)
                    {
                        // Registration must remain successful even if SMTP is unavailable.
                        _logger.LogError(
                            emailEx,
                            "Customer registered, but confirmation email could not be sent to {Email}.",
                            email);
                    }
                }

                // ==============================================
                // REDIRECT TO EMAIL CONFIRMATION NOTICE
                // ==============================================

                TempData["RegistrationEmail"] = email;

                return RedirectToAction(nameof(RegistrationConfirmation));
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();

                _logger.LogError(
                    ex,
                    "An error occurred while registering customer {Email}.",
                    email);

                ModelState.AddModelError(
                    string.Empty,
                    "We could not complete your registration. Please try again.");

                return View(model);
            }
        }
        [HttpGet]
        [AllowAnonymous]
        public IActionResult RegistrationConfirmation()
        {
            ViewBag.Email = TempData["RegistrationEmail"];

            return View();
        }
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> ConfirmEmail(string userId,string token)
        {
            if (string.IsNullOrWhiteSpace(userId) ||
                string.IsNullOrWhiteSpace(token))
            {
                return BadRequest("Invalid email confirmation link.");
            }

            var user = await _userManager.FindByIdAsync(userId);

            if (user == null)
            {
                return View("EmailConfirmationFailed");
            }

            if (user.EmailConfirmed)
            {
                return View("EmailAlreadyConfirmed");
            }

            try
            {
                var decodedToken = Encoding.UTF8.GetString(
                    WebEncoders.Base64UrlDecode(token));

                var result = await _userManager.ConfirmEmailAsync(
                    user,
                    decodedToken);

                if (result.Succeeded)
                {
                    _logger.LogInformation(
                        "Email address successfully confirmed for user {UserId}.",
                        user.Id);

                    return View("EmailConfirmed");
                }

                _logger.LogWarning(
                    "Email confirmation failed for user {UserId}.",
                    user.Id);

                return View("EmailConfirmationFailed");
            }
            catch (FormatException ex)
            {
                _logger.LogWarning(
                    ex,
                    "Invalid email confirmation token format for user {UserId}.",
                    user.Id);

                return View("EmailConfirmationFailed");
            }
        }
        // ======================================================
        // LOGOUT - POST
        // ======================================================
        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResendConfirmationEmail()
        {
            return View(new ResendConfirmationEmailVM());
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResendConfirmationEmail(
            ResendConfirmationEmailVM model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var email = model.Email.Trim();

            var user = await _userManager.FindByEmailAsync(email);

            // Only send a confirmation email if the account exists
            // and the email address has not yet been confirmed.
            if (user != null && !user.EmailConfirmed)
            {
                try
                {
                    var token = await _userManager
                        .GenerateEmailConfirmationTokenAsync(user);

                    var encodedToken = WebEncoders.Base64UrlEncode(
                        Encoding.UTF8.GetBytes(token));

                    var confirmationUrl = Url.Action(
                        nameof(ConfirmEmail),
                        "Account",
                        new
                        {
                            userId = user.Id,
                            token = encodedToken
                        },
                        Request.Scheme);

                    if (!string.IsNullOrWhiteSpace(confirmationUrl))
                    {
                        await _accountEmailService.SendEmailConfirmationAsync(
                            user.Email!,
                            confirmationUrl);

                        _logger.LogInformation(
                            "Confirmation email resent to user {UserId}.",
                            user.Id);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Failed to resend confirmation email.");
                }
            }

            return RedirectToAction(
                nameof(ResendConfirmationEmailConfirmation));
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResendConfirmationEmailConfirmation()
        {
            return View();
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ForgotPassword()
        {
            return View(new ForgotPasswordVM());
        }

        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordVM model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var email = model.Email.Trim();

            var user = await _userManager.FindByEmailAsync(email);

            // Only eligible, confirmed accounts receive reset instructions.
            if (user != null && user.EmailConfirmed)
            {
                try
                {
                    var token = await _userManager
                        .GeneratePasswordResetTokenAsync(user);

                    var encodedToken = WebEncoders.Base64UrlEncode(
                        Encoding.UTF8.GetBytes(token));

                    var resetUrl = Url.Action(
                        nameof(ResetPassword),
                        "Account",
                        new
                        {
                            email = user.Email,
                            token = encodedToken
                        },
                        Request.Scheme);

                    if (!string.IsNullOrWhiteSpace(resetUrl))
                    {
                        await _accountEmailService.SendPasswordResetAsync(
                            user.Email!,
                            resetUrl);

                        _logger.LogInformation(
                            "Password reset email sent to user {UserId}.",
                            user.Id);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(
                        ex,
                        "Failed to send password reset email.");
                }
            }

            return RedirectToAction(nameof(ForgotPasswordConfirmation));
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ForgotPasswordConfirmation()
        {
            return View();
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResetPassword(string email, string token)
        {
            if (string.IsNullOrWhiteSpace(email) ||
                string.IsNullOrWhiteSpace(token))
            {
                return RedirectToAction(nameof(ForgotPassword));
            }

            try
            {
                var decodedToken = Encoding.UTF8.GetString(
                    WebEncoders.Base64UrlDecode(token));

                var model = new ResetPasswordVM
                {
                    Email = email,
                    Token = decodedToken
                };

                return View(model);
            }
            catch (FormatException ex)
            {
                _logger.LogWarning(
                    ex,
                    "Invalid password reset token format.");

                return RedirectToAction(nameof(ForgotPassword));
            }
        }
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(
    ResetPasswordVM model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var user = await _userManager.FindByEmailAsync(
                model.Email.Trim());

            if (user == null)
            {
                return RedirectToAction(
                    nameof(ResetPasswordConfirmation));
            }

            var result = await _userManager.ResetPasswordAsync(
                user,
                model.Token,
                model.Password);

            if (result.Succeeded)
            {
                _logger.LogInformation(
                    "Password successfully reset for user {UserId}.",
                    user.Id);

                // Optionally send a password-changed notification.
                try
                {
                    var customerName = user.UserName ?? user.Email ?? "Customer";

                    await _accountEmailService.SendPasswordChangedNotificationAsync(
                        user.Email!,
                        customerName);
                }
                catch (Exception ex)
                {
                    // Password reset has already succeeded.
                    // An email notification failure must not undo it.
                    _logger.LogError(
                        ex,
                        "Password reset succeeded but notification email failed.");
                }

                return RedirectToAction(
                    nameof(ResetPasswordConfirmation));
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(
                    string.Empty,
                    error.Description);
            }

            return View(model);
        }

        [HttpGet]
        [AllowAnonymous]
        public IActionResult ResetPasswordConfirmation()
        {
            return View();
        }
        // ======================================================
        // LOGOUT - POST
        // ======================================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            var userEmail = User.Identity?.Name;

            await _signInManager.SignOutAsync();

            _logger.LogInformation(
                "User {Email} signed out successfully.",
                userEmail);

            return RedirectToAction("Index", "Home");
        }
        // ======================================================
        // CUSTOMER ACCOUNT OVERVIEW
        // ======================================================

        [HttpGet]
        [Authorize(Roles = StaticRoles.Role_Customer)]
        public IActionResult Profile()
        {
            return View();
        }
        // =========================================================
        // SECURITY SETTINGS
        // =========================================================
        [HttpGet]
        public async Task<IActionResult> SecuritySettings()
        {
            var user = await _userManager.GetUserAsync(User);

            if (user == null)
                return Challenge();

            var model = new CustomerSecuritySettingsVM
            {
                Email = user.Email ?? string.Empty,
                EmailConfirmed = user.EmailConfirmed,
                HasPassword = await _userManager.HasPasswordAsync(user),
                TwoFactorEnabled = user.TwoFactorEnabled
            };

            return View(model);
        }
        // =========================================================
        // CHANGE PASSWORD - GET
        // =========================================================
        [HttpGet]
        public async Task<IActionResult> ChangePassword()
        {
            var user = await _userManager.GetUserAsync(User);

            if (user == null)
                return Challenge();

            if (!await _userManager.HasPasswordAsync(user))
            {
                // Accounts created through external authentication
                // may not have a local password.
                return RedirectToAction(nameof(SecuritySettings));
            }

            return View(new CustomerChangePasswordVM());
        }


        // =========================================================
        // CHANGE PASSWORD - POST
        // =========================================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword(
            CustomerChangePasswordVM model)
        {
            if (!ModelState.IsValid)
                return View(model);

            var user = await _userManager.GetUserAsync(User);

            if (user == null)
                return Challenge();

            if (!await _userManager.HasPasswordAsync(user))
            {
                TempData["error"] =
                    "Your account does not currently have a password. Please use the password setup process.";

                return RedirectToAction(nameof(SecuritySettings));
            }

            var result = await _userManager.ChangePasswordAsync(
                user,
                model.CurrentPassword,
                model.NewPassword);

            if (!result.Succeeded)
            {
                foreach (var error in result.Errors)
                {
                    if (error.Code == "PasswordMismatch")
                    {
                        ModelState.AddModelError(
                            nameof(model.CurrentPassword),
                            "Your current password is incorrect.");
                    }
                    else
                    {
                        ModelState.AddModelError(string.Empty, error.Description);
                    }
                }

                return View(model);
            }

            // Refresh the sign-in cookie after the security change.
            await _signInManager.RefreshSignInAsync(user);

            TempData["success"] = "Your password has been changed successfully.";

            return RedirectToAction(nameof(SecuritySettings));
        }
    }
}
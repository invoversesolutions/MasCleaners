using MasCleaners.Configuration;
using MasCleaners.DataConnection;
using MasCleaners.Interfaces;
using MasCleaners.Interfaces.Email;
using MasCleaners.Models;
using MasCleaners.Repositories;
using MasCleaners.Services;
using MasCleaners.Services.Email;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Syncfusion.Licensing;

var builder = WebApplication.CreateBuilder(args);

SyncfusionLicenseProvider.RegisterLicense(builder.Configuration.GetSection("Syncfusion:Licensekey").Get<string>());
builder.Services.Configure<PayFastSettings>(builder.Configuration.GetSection("PayFast"));
builder.Services.Configure<PaystackSettings>(builder.Configuration.GetSection("Paystack"));
builder.Services.Configure<EmailConfig>(builder.Configuration.GetSection("EmailConfig"));


// =========================================================
// DATABASE
// =========================================================

builder.Services.AddDbContext<SqlDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString(
            "DefaultConnection")));


// =========================================================
// IDENTITY
// =========================================================

builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        // Password settings
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredLength = 8;

        // User settings
        options.User.RequireUniqueEmail = true;

        // Sign-in settings
        options.SignIn.RequireConfirmedAccount = true;
    })
    .AddEntityFrameworkStores<SqlDbContext>()
    .AddDefaultTokenProviders();

// ======================================================
// AUTHENTICATION COOKIE
// ======================================================

builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";

    options.Cookie.Name = "MASCleaners.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;

    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;
});
// =========================================================
// MVC
// =========================================================

builder.Services.AddControllersWithViews();


// =========================================================
// UNIT OF WORK
// =========================================================

builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<CartService>();
builder.Services.AddHttpClient<PayFastService>();
builder.Services.AddHttpClient<PaystackService>();
builder.Services.AddScoped<IInvoiceService, InvoiceService>();
builder.Services.AddScoped<IAccountEmailService, AccountEmailService>();
builder.Services.AddScoped<IBookingEmailService, BookingEmailService>();
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
var app = builder.Build();


// =========================================================
// HTTP REQUEST PIPELINE
// =========================================================

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");

    app.UseHsts();
}


app.UseHttpsRedirection();

app.UseRouting();


// =========================================================
// AUTHENTICATION
// =========================================================

app.UseAuthentication();


// =========================================================
// AUTHORIZATION
// =========================================================

app.UseAuthorization();


// =========================================================
// STATIC FILES
// =========================================================

app.MapStaticAssets();


// =========================================================
// DEFAULT ROUTE
// =========================================================

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();
// ======================================================
// SEED IDENTITY ROLES
// ======================================================

var startupLogger = app.Services
    .GetRequiredService<ILogger<Program>>();

await IdentitySeeder.SeedRolesAsync(
    app.Services,
    startupLogger);

// ======================================================
// SEED INITIAL SUPER USER
// ======================================================

await IdentitySeeder.SeedSuperUserAsync(
    app.Services,
    startupLogger);

app.Run();

using DriveHub.Models;
using DriveHub.Services;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
using Google.Cloud.Firestore;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 32 * 1024 * 1024;
});

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 32 * 1024 * 1024;
});

// ========================================
// MVC
// ========================================

builder.Services.AddControllersWithViews();

// External APIs
builder.Services.AddHttpClient<VehicleApiService>();

// ========================================
// FIREBASE CONFIGURATION
// ========================================

var projectId = builder.Configuration["Firebase:ProjectId"];

if (string.IsNullOrWhiteSpace(projectId))
{
    throw new InvalidOperationException(
        "Set Firebase:ProjectId using dotnet user-secrets before running.");
}

var credentialPath = builder.Configuration["Firebase:CredentialPath"];

if (string.IsNullOrWhiteSpace(credentialPath))
{
    credentialPath = Environment.GetEnvironmentVariable(
        "GOOGLE_APPLICATION_CREDENTIALS");
}

if (string.IsNullOrWhiteSpace(credentialPath) || !File.Exists(credentialPath))
{
    throw new InvalidOperationException(
        "Set Firebase:CredentialPath to your service account JSON file.");
}

var storageBucket = builder.Configuration["Firebase:StorageBucket"];

if (string.IsNullOrWhiteSpace(storageBucket))
{
    throw new InvalidOperationException(
        "Set Firebase:StorageBucket using dotnet user-secrets before running.");
}

var credential = CredentialFactory
    .FromFile<ServiceAccountCredential>(credentialPath)
    .ToGoogleCredential();

// Firestore database
builder.Services.AddSingleton(new FirestoreDbBuilder
{
    ProjectId = projectId,
    GoogleCredential = credential
}.Build());

builder.Services.AddSingleton(
    new FirebaseStorageService(credential, storageBucket));

// Firestore repositories
builder.Services.AddSingleton<PartRepository>();
builder.Services.AddSingleton<OrderRepository>();
builder.Services.AddSingleton<UserRepository>();
builder.Services.AddSingleton<CartRepository>();

// Firebase Admin SDK
builder.Services.AddSingleton(provider =>
{
    return FirebaseApp.DefaultInstance ??
        FirebaseApp.Create(new AppOptions
        {
            Credential = credential,
            ProjectId = projectId
        });
});

// ========================================
// AUTHENTICATION
// ========================================

builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";

        options.Cookie.Name = "DriveHub.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

        options.ExpireTimeSpan = AuthSession.Lifetime;
        options.SlidingExpiration = true;
    });

builder.Services.AddAuthorization();

builder.Services.Configure<StripeSettings>(builder.Configuration.GetSection("Stripe"));

// ========================================
// BUILD APPLICATION
// ========================================

var app = builder.Build();

// ========================================
// HTTP PIPELINE
// ========================================

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// Serve existing wwwroot files.
// JS modules import each other without a version query (e.g. "./firebase.js"),
// so tell browsers to re-check them on every load instead of reusing stale copies.
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        if (ctx.File.Name.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers.CacheControl = "no-cache";
        }
    }
});

app.UseRouting();

// Authentication must precede authorization
app.UseAuthentication();
app.UseAuthorization();

// ========================================
// ROUTING
// ========================================

app.MapStaticAssets();

app.MapControllers();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

// ========================================
// START APPLICATION
// ========================================

Console.WriteLine(
    $"Environment: {app.Environment.EnvironmentName}");

Console.WriteLine(
    $"Firebase Project ID configured: {!string.IsNullOrWhiteSpace(projectId)}");

app.Run();

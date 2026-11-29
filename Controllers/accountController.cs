using DriveHub.Models;
using DriveHub.Services;
using FirebaseAdmin;
using FirebaseAdmin.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace DriveHub.Controllers;

public class AccountController : Controller
{
    private readonly FirebaseAuth _firebaseAuth;
    private readonly UserRepository _users;

    public AccountController(FirebaseApp firebaseApp, UserRepository users)
    {
        _firebaseAuth = FirebaseAuth.GetAuth(firebaseApp);
        _users = users;
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Register(string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        return View();
    }

    [HttpGet]
    [AllowAnonymous]
    public IActionResult Login(string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = returnUrl;
        return View();
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Session([FromBody] SessionRequest request)
    {
        if (string.IsNullOrWhiteSpace(request?.IdToken))
        {
            return BadRequest(new { error = "A sign-in token is required." });
        }

        FirebaseToken verifiedToken;

        try
        {
            verifiedToken = await _firebaseAuth.VerifyIdTokenAsync(
                request.IdToken,
                checkRevoked: true);
        }
        catch (FirebaseAuthException)
        {
            return BadRequest(new { error = "Unable to verify your login." });
        }

        UserRecord firebaseUser;

        try
        {
            firebaseUser = await _firebaseAuth.GetUserAsync(verifiedToken.Uid);
        }
        catch (FirebaseAuthException)
        {
            return BadRequest(new { error = "Unable to retrieve your account." });
        }

        if (firebaseUser.Disabled)
        {
            return BadRequest(new { error = "This account is disabled." });
        }

        ApplicationUser? profile;
        var isRegistration = !string.IsNullOrWhiteSpace(request.Role);

        if (isRegistration)
        {
            if (!TryParseRole(request.Role, out var selectedRole))
            {
                return BadRequest(new { error = "Choose Buyer or Seller." });
            }

            profile = new ApplicationUser
            {
                Id = verifiedToken.Uid,
                FullName = string.IsNullOrWhiteSpace(request.FullName)
                    ? firebaseUser.DisplayName ?? ""
                    : request.FullName.Trim(),
                Email = firebaseUser.Email ?? "",
                Role = selectedRole
            };

            try
            {
                await _users.CreateAsync(profile);
                await _firebaseAuth.SetCustomUserClaimsAsync(
                    verifiedToken.Uid,
                    new Dictionary<string, object>
                    {
                        ["role"] = selectedRole.ToString()
                    });
            }
            catch (Exception)
            {
                return BadRequest(new { error = "Unable to save your account." });
            }
        }
        else
        {
            profile = await _users.GetAsync(verifiedToken.Uid);

            if (profile?.Role is null)
            {
                return BadRequest(new { error = "This account has no profile yet. Register again." });
            }
        }

        var roleName = profile.Role == UserRole.Seller ? "Seller" : "Buyer";

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, verifiedToken.Uid),
            new Claim(
                ClaimTypes.Name,
                string.IsNullOrWhiteSpace(profile.FullName)
                    ? firebaseUser.DisplayName ?? firebaseUser.Email ?? "Drive Hub User"
                    : profile.FullName),
            new Claim(ClaimTypes.Email, profile.Email ?? firebaseUser.Email ?? ""),
            new Claim(ClaimTypes.Role, roleName)
        };

        var identity = new ClaimsIdentity(
            claims,
            CookieAuthenticationDefaults.AuthenticationScheme);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties
            {
                IsPersistent = false,
                ExpiresUtc = DateTimeOffset.UtcNow.AddHours(2)
            });

        var redirectUrl = roleName == "Seller"
            ? Url.Action("Manage", "Parts")
            : Url.Action("Index", "Parts");

        return Json(new { redirectUrl });
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(
            CookieAuthenticationDefaults.AuthenticationScheme);

        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    [Authorize]
    public IActionResult Profile()
    {
        ViewBag.DisplayName = User.Identity?.Name;
        ViewBag.Email = User.FindFirst(ClaimTypes.Email)?.Value;
        ViewBag.Role = User.IsInRole("Seller") ? "Seller" : "Buyer";
        return View();
    }

    [HttpGet]
    public IActionResult AccessDenied()
    {
        return View();
    }

    private static bool TryParseRole(string? role, out UserRole parsed)
    {
        if (string.Equals(role, "Seller", StringComparison.OrdinalIgnoreCase))
        {
            parsed = UserRole.Seller;
            return true;
        }

        if (string.Equals(role, "Buyer", StringComparison.OrdinalIgnoreCase))
        {
            parsed = UserRole.Buyer;
            return true;
        }

        parsed = UserRole.Buyer;
        return false;
    }
}

public class SessionRequest
{
    public string IdToken { get; set; } = "";
    public string? Role { get; set; }
    public string? FullName { get; set; }
}

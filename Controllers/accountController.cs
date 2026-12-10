using System.ComponentModel.DataAnnotations;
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
    private readonly PartRepository _parts;
    private readonly FirebaseStorageService _storage;

    public AccountController(
        FirebaseApp firebaseApp,
        UserRepository users,
        PartRepository parts,
        FirebaseStorageService storage)
    {
        _firebaseAuth = FirebaseAuth.GetAuth(firebaseApp);
        _users = users;
        _parts = parts;
        _storage = storage;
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

    [HttpGet]
    [AllowAnonymous]
    public IActionResult ForgotPassword()
    {
        return View();
    }

    [HttpPost]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(string email)
    {
        email = email?.Trim() ?? "";

        if (string.IsNullOrWhiteSpace(email) || !new EmailAddressAttribute().IsValid(email))
        {
            return BadRequest(new { error = "Enter a valid email address." });
        }

        try
        {
            var user = await _firebaseAuth.GetUserByEmailAsync(email);
            if (user.Disabled)
            {
                return BadRequest(new { error = "This account is disabled." });
            }
        }
        catch (FirebaseAuthException ex) when (ex.AuthErrorCode == AuthErrorCode.UserNotFound)
        {
            return NotFound(new { error = "No account is registered with that email." });
        }
        catch (FirebaseAuthException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                error = "Unable to check that account right now. Try again."
            });
        }

        return Json(new { exists = true });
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
    public async Task<IActionResult> Profile()
    {
        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var profile = string.IsNullOrWhiteSpace(uid)
            ? null
            : await _users.GetAsync(uid);

        ViewBag.DisplayName = User.Identity?.Name;
        ViewBag.Email = User.FindFirst(ClaimTypes.Email)?.Value;
        ViewBag.Role = User.IsInRole("Seller") ? "Seller" : "Buyer";
        ViewBag.PhotoUrl = profile?.PhotoUrl ?? "";
        return View();
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<IActionResult> UpdateProfile(
        string? fullName,
        string? email,
        IFormFile? photo)
    {
        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(uid))
            return Forbid();

        var profile = await _users.GetAsync(uid);

        if (profile == null)
            return NotFound();

        fullName = fullName?.Trim() ?? "";
        email = email?.Trim() ?? "";

        var problem = ValidateProfile(fullName, email, photo);

        if (problem != null)
        {
            RememberProfileEditor(fullName, email, problem);
            return RedirectToAction(nameof(Profile));
        }

        StoredImage? stored = null;
        var hasPhoto = photo is { Length: > 0 };

        try
        {
            if (hasPhoto)
                stored = await _storage.UploadAvatarAsync(uid, photo!);

            await _firebaseAuth.UpdateUserAsync(new UserRecordArgs
            {
                Uid = uid,
                DisplayName = fullName,
                Email = email
            });

            await _users.UpdateProfileAsync(uid, fullName, email);

            if (stored != null)
            {
                await _users.UpdatePhotoAsync(uid, stored.Url, stored.Path);

                if (!string.IsNullOrWhiteSpace(profile.PhotoPath) &&
                    !string.Equals(profile.PhotoPath, stored.Path, StringComparison.Ordinal))
                {
                    try
                    {
                        await _storage.DeleteAsync(new[] { profile.PhotoPath });
                    }
                    catch (Exception)
                    {
                    }
                }

                profile.PhotoUrl = stored.Url;
                profile.PhotoPath = stored.Path;
            }

            profile.FullName = fullName;
            profile.Email = email;
            await SignInProfileAsync(profile);

            TempData["Success"] = "Your profile was updated.";
            return RedirectToAction(nameof(Profile));
        }
        catch (FirebaseAuthException ex) when (ex.AuthErrorCode == AuthErrorCode.EmailAlreadyExists)
        {
            if (stored != null)
                await _storage.DeleteAsync(new[] { stored.Path });

            RememberProfileEditor(fullName, email, "That email address is already in use.");
            return RedirectToAction(nameof(Profile));
        }
        catch (Exception)
        {
            if (stored != null)
                await _storage.DeleteAsync(new[] { stored.Path });

            RememberProfileEditor(fullName, email, "Your profile could not be updated. Please try again.");
            return RedirectToAction(nameof(Profile));
        }
    }

    [HttpPost]
    [Authorize]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemovePhoto()
    {
        var uid = User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(uid))
            return Forbid();

        var profile = await _users.GetAsync(uid);

        if (profile == null)
            return NotFound();

        await _users.UpdatePhotoAsync(uid, "", "");

        if (!string.IsNullOrWhiteSpace(profile.PhotoPath))
        {
            try
            {
                await _storage.DeleteAsync(new[] { profile.PhotoPath });
            }
            catch (Exception)
            {
            }
        }

        TempData["Success"] = "Your profile photo was removed.";
        return RedirectToAction(nameof(Profile));
    }

    [HttpGet]
    [Authorize]
    public IActionResult Delete()
    {
        ViewBag.IsSeller = User.IsInRole("Seller");
        return View();
    }

    [HttpPost]
    [Authorize]
    [ActionName("Delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed()
    {
        var uid = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrWhiteSpace(uid))
            return Forbid();

        var profile = await _users.GetAsync(uid);
        var storagePaths = new List<string>();

        if (User.IsInRole("Seller"))
        {
            try
            {
                var listings = await _parts.GetBySellerAsync(uid);
                storagePaths.AddRange(listings.SelectMany(part => part.ImagePaths));
                await _parts.DeleteBySellerAsync(uid);
            }
            catch (Exception)
            {
                TempData["Error"] = "Unable to delete your listings. Your account was not deleted. Try again.";
                return RedirectToAction(nameof(Delete));
            }
        }

        if (!string.IsNullOrWhiteSpace(profile?.PhotoPath))
            storagePaths.Add(profile.PhotoPath);

        try
        {
            await _storage.DeleteAsync(storagePaths);
        }
        catch (Exception)
        {
        }

        try
        {
            await _firebaseAuth.DeleteUserAsync(uid);
        }
        catch (FirebaseAuthException ex) when (ex.AuthErrorCode == AuthErrorCode.UserNotFound)
        {
        }
        catch (Exception)
        {
            TempData["Error"] = "Unable to delete your account. Try again.";
            return RedirectToAction(nameof(Delete));
        }

        try
        {
            await _users.DeleteAsync(uid);
        }
        catch (Exception)
        {
            TempData["Error"] = "Your login was removed, but the profile could not be deleted. Try again.";
            return RedirectToAction(nameof(Delete));
        }

        await HttpContext.SignOutAsync(
            CookieAuthenticationDefaults.AuthenticationScheme);

        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult AccessDenied()
    {
        return View();
    }

    private static string? ValidateProfile(
        string fullName,
        string email,
        IFormFile? photo)
    {
        if (fullName.Length < 2 || fullName.Length > 60)
            return "Full name must be between 2 and 60 characters.";

        if (string.IsNullOrWhiteSpace(email) ||
            email.Length > 60 ||
            !new EmailAddressAttribute().IsValid(email))
        {
            return "Enter a valid email address.";
        }

        if (photo is { Length: > 0 })
            return FirebaseStorageService.ValidateFile(photo);

        return null;
    }

    private void RememberProfileEditor(
        string fullName,
        string email,
        string error)
    {
        TempData["Error"] = error;
        TempData["OpenProfileEditor"] = true;
        TempData["ProfileName"] = fullName;
        TempData["ProfileEmail"] = email;
    }

    private async Task SignInProfileAsync(ApplicationUser profile)
    {
        var roleName = profile.Role == UserRole.Seller ? "Seller" : "Buyer";

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, profile.Id),
            new Claim(ClaimTypes.Name, profile.FullName),
            new Claim(ClaimTypes.Email, profile.Email),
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

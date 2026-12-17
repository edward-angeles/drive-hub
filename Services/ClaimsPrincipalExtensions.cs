using System.Security.Claims;

namespace DriveHub.Services;

public static class AuthSession
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);
}

public static class ClaimsPrincipalExtensions
{
    public static string? GetUserId(this ClaimsPrincipal user)
    {
        return user.FindFirstValue(ClaimTypes.NameIdentifier);
    }
}

using DriveHub.Models;
using Google.Cloud.Firestore;

namespace DriveHub.Services;

public class UserRepository(FirestoreDb db)
{
    private CollectionReference Users => db.Collection("users");

    public async Task<ApplicationUser?> GetAsync(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return null;

        var snapshot = await Users.Document(uid).GetSnapshotAsync();

        if (!snapshot.Exists)
            return null;

        return FromSnapshot(snapshot);
    }

    public async Task CreateAsync(ApplicationUser user)
    {
        await Users.Document(user.Id).SetAsync(ToData(user));
    }

    public async Task DeleteAsync(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid))
            return;

        await Users.Document(uid).DeleteAsync();
    }

    public async Task UpdateProfileAsync(
        string uid,
        string fullName,
        string email)
    {
        if (string.IsNullOrWhiteSpace(uid))
            throw new ArgumentException("User ID is required.");

        await Users.Document(uid).UpdateAsync(new Dictionary<string, object>
        {
            ["fullName"] = fullName ?? "",
            ["email"] = email ?? ""
        });
    }

    public async Task UpdatePhotoAsync(
        string uid,
        string photoUrl,
        string photoPath)
    {
        if (string.IsNullOrWhiteSpace(uid))
            throw new ArgumentException("User ID is required.");

        await Users.Document(uid).UpdateAsync(new Dictionary<string, object>
        {
            ["photoUrl"] = photoUrl ?? "",
            ["photoPath"] = photoPath ?? ""
        });
    }

    private static ApplicationUser FromSnapshot(DocumentSnapshot snapshot)
    {
        var data = snapshot.ToDictionary();

        T Get<T>(string key, T fallback = default!)
        {
            if (!data.TryGetValue(key, out var value) || value is null)
                return fallback;

            return (T)Convert.ChangeType(value, typeof(T));
        }

        var roleText = Get("role", "Buyer");
        UserRole? role = string.Equals(roleText, "Seller", StringComparison.OrdinalIgnoreCase)
            ? UserRole.Seller
            : UserRole.Buyer;

        return new ApplicationUser
        {
            Id = snapshot.Id,
            FullName = Get("fullName", ""),
            Email = Get("email", ""),
            Role = role,
            PhotoUrl = Get("photoUrl", ""),
            PhotoPath = Get("photoPath", "")
        };
    }

    private static Dictionary<string, object?> ToData(ApplicationUser user)
    {
        return new Dictionary<string, object?>
        {
            ["fullName"] = user.FullName,
            ["email"] = user.Email,
            ["role"] = user.Role == UserRole.Seller ? "Seller" : "Buyer",
            ["photoUrl"] = user.PhotoUrl ?? "",
            ["photoPath"] = user.PhotoPath ?? "",
            ["createdAt"] = Timestamp.FromDateTime(DateTime.UtcNow)
        };
    }
}

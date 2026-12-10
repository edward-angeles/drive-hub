using Google.Apis.Auth.OAuth2;
using Google.Cloud.Storage.V1;
using Microsoft.AspNetCore.Http;

namespace DriveHub.Services;

public sealed record StoredImage(string Path, string Url);

public class FirebaseStorageService
{
    public const long MaxImageBytes = 5 * 1024 * 1024;

    private static readonly HashSet<string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/jpg",
        "image/png",
        "image/webp"
    };

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg",
        ".jpeg",
        ".png",
        ".webp"
    };

    private readonly StorageClient _client;
    private readonly string _bucket;

    public FirebaseStorageService(GoogleCredential credential, string bucket)
    {
        _client = StorageClient.Create(credential);
        _bucket = bucket;
    }

    public static string? ValidateFile(IFormFile? file)
    {
        if (file == null || file.Length <= 0)
            return "Choose an image file.";

        if (file.Length > MaxImageBytes)
            return "Each image must be 5 MB or smaller.";

        if (string.IsNullOrWhiteSpace(file.ContentType) ||
            !AllowedTypes.Contains(file.ContentType))
        {
            return "Images must be JPEG, PNG, or WebP.";
        }

        var extension = Path.GetExtension(file.FileName);
        if (!AllowedExtensions.Contains(extension))
            return "Images must be JPEG, PNG, or WebP.";

        return null;
    }

    public async Task<StoredImage> UploadListingImageAsync(
        string partId,
        IFormFile file)
    {
        EnsureSafeId(partId, "part");

        var objectName =
            $"listings/{partId}/{Guid.NewGuid():N}{ExtensionFor(file)}";

        return await UploadAsync(objectName, file);
    }

    public async Task<StoredImage> UploadAvatarAsync(
        string uid,
        IFormFile file)
    {
        EnsureSafeId(uid, "user");

        var objectName = $"avatars/{uid}/avatar{ExtensionFor(file)}";

        return await UploadAsync(objectName, file);
    }

    public async Task DeleteAsync(IEnumerable<string>? paths)
    {
        if (paths == null)
            return;

        foreach (var path in paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.Ordinal))
        {
            if (!IsOwnedObject(path))
                continue;

            try
            {
                await _client.DeleteObjectAsync(_bucket, path);
            }
            catch (Google.GoogleApiException ex)
                when (ex.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
            {
            }
        }
    }

    private async Task<StoredImage> UploadAsync(
        string objectName,
        IFormFile file)
    {
        var token = Guid.NewGuid().ToString();

        var destination = new Google.Apis.Storage.v1.Data.Object
        {
            Bucket = _bucket,
            Name = objectName,
            ContentType = file.ContentType,
            Metadata = new Dictionary<string, string>
            {
                ["firebaseStorageDownloadTokens"] = token
            }
        };

        await using var stream = file.OpenReadStream();
        await _client.UploadObjectAsync(destination, stream);

        var encodedName = Uri.EscapeDataString(objectName);
        var url =
            $"https://firebasestorage.googleapis.com/v0/b/{_bucket}/o/{encodedName}?alt=media&token={token}";

        return new StoredImage(objectName, url);
    }

    private static string ExtensionFor(IFormFile file)
    {
        return file.ContentType.ToLowerInvariant() switch
        {
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => ".jpg"
        };
    }

    private static void EnsureSafeId(string id, string name)
    {
        if (string.IsNullOrWhiteSpace(id) ||
            id.Contains('/') ||
            id.Contains('\\') ||
            id.Contains(".."))
        {
            throw new ArgumentException($"A valid {name} id is required.");
        }
    }

    private static bool IsOwnedObject(string path)
    {
        return path.StartsWith("listings/", StringComparison.Ordinal) ||
            path.StartsWith("avatars/", StringComparison.Ordinal);
    }
}

using Microsoft.AspNetCore.Http;

namespace DriveHub.Services;

public static class ListingImages
{
    public const int MaxCount = 6;

    public sealed record Slot(string? ExistingPath, int? FileIndex);

    public static List<IFormFile> UsableFiles(IEnumerable<IFormFile>? files)
    {
        return (files ?? Enumerable.Empty<IFormFile>())
            .Where(file => file is { Length: > 0 })
            .ToList();
    }

    public static bool TryArrange(
        IReadOnlyList<string> ownedPaths,
        IReadOnlyList<IFormFile> files,
        IReadOnlyList<string>? imageOrder,
        IReadOnlyList<string>? keptPaths,
        out List<Slot> slots,
        out string? error)
    {
        slots = new List<Slot>();
        error = null;

        for (var index = 0; index < files.Count; index++)
        {
            var problem = FirebaseStorageService.ValidateFile(files[index]);
            if (problem == null)
                continue;

            error = $"Image {index + 1}: {problem}";
            return false;
        }

        var owned = new HashSet<string>(
            ownedPaths.Where(path => !string.IsNullOrWhiteSpace(path)),
            StringComparer.Ordinal);

        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        var seenFiles = new HashSet<int>();
        var order = (imageOrder ?? Array.Empty<string>())
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .ToList();

        if (order.Count > 0)
        {
            foreach (var entry in order)
            {
                if (entry.StartsWith("existing:", StringComparison.Ordinal))
                {
                    var path = entry["existing:".Length..];
                    if (owned.Contains(path) && seenPaths.Add(path))
                        slots.Add(new Slot(path, null));

                    continue;
                }

                if (!entry.StartsWith("new:", StringComparison.Ordinal) ||
                    !int.TryParse(entry["new:".Length..], out var index) ||
                    index < 0 ||
                    index >= files.Count ||
                    !seenFiles.Add(index))
                {
                    continue;
                }

                slots.Add(new Slot(null, index));
            }

            for (var index = 0; index < files.Count; index++)
            {
                if (seenFiles.Add(index))
                    slots.Add(new Slot(null, index));
            }
        }
        else
        {
            foreach (var path in keptPaths ?? Array.Empty<string>())
            {
                if (owned.Contains(path) && seenPaths.Add(path))
                    slots.Add(new Slot(path, null));
            }

            for (var index = 0; index < files.Count; index++)
                slots.Add(new Slot(null, index));
        }

        if (slots.Count == 0)
        {
            error = "Add at least one image.";
            return false;
        }

        if (slots.Count > MaxCount)
        {
            error = "A listing can have at most 6 images.";
            return false;
        }

        return true;
    }
}

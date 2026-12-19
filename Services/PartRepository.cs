
using DriveHub.Models;
using Google.Cloud.Firestore;

namespace DriveHub.Services;

public enum PartUpdateResult { Updated, NotFound, StockChanged }

public class PartRepository(FirestoreDb db)
{
    public const int MarketplaceLimit = 15;

    private CollectionReference Parts => db.Collection("parts");

    // Convert a Firestore document into a CarPart.
    private static CarPart FromSnapshot(DocumentSnapshot snapshot)
    {
        var data = snapshot.ToDictionary();

        return new CarPart
        {
            Id = snapshot.Id,
            SellerId = FirestoreValues.Get(data, "sellerId", ""),

            Name = FirestoreValues.Get(data, "name", ""),
            Manufacturer = FirestoreValues.Get(data, "manufacturer", ""),
            PartNumber = FirestoreValues.Get(data, "partNumber", ""),

            Category = (PartType)FirestoreValues.Get(data, "category", 0),
            Condition = (PartCondition)FirestoreValues.Get(data, "condition", 0),
            Grade = (CarPartGrade)FirestoreValues.Get(data, "grade", 0),

            QualityScore = FirestoreValues.Get(data, "qualityScore", 80),
            Price = FirestoreValues.Get(data, "priceCents", 0L) / 100m,
            Quantity = FirestoreValues.Get(data, "quantity", 0),
            WarrantyMonths = FirestoreValues.Get(data, "warrantyMonths", 0),
            MileageKm = FirestoreValues.GetNullableInt(data, "mileageKm"),
            Description = FirestoreValues.Get(data, "description", ""),
            Location = FirestoreValues.Get(data, "location", ""),

            VehicleYear = FirestoreValues.GetNullableInt(data, "vehicleYear"),
            VehicleMakeId = FirestoreValues.GetNullableInt(data, "vehicleMakeId"),
            VehicleMakeName = FirestoreValues.Get(data, "vehicleMakeName", ""),
            VehicleModelId = FirestoreValues.GetNullableInt(data, "vehicleModelId"),
            VehicleModelName = FirestoreValues.Get(data, "vehicleModelName", ""),

            ImageUrls = GetStringList(data, "imageUrls"),
            ImagePaths = GetStringList(data, "imagePaths")
        };
    }

    private static List<string> GetStringList(
        IDictionary<string, object> data,
        string key)
    {
        if (!data.TryGetValue(key, out var value) || value is null)
            return new List<string>();

        if (value is string text)
            return string.IsNullOrWhiteSpace(text)
                ? new List<string>()
                : new List<string> { text };

        if (value is not System.Collections.IEnumerable items)
            return new List<string>();

        var paths = new List<string>();

        foreach (var item in items)
        {
            if (item is string path && !string.IsNullOrWhiteSpace(path))
                paths.Add(path);
        }

        return paths;
    }

    // Convert a CarPart into Firestore fields.
    private static Dictionary<string, object?> ToData(CarPart part)
    {
        return new Dictionary<string, object?>
        {
            ["sellerId"] = part.SellerId,

            ["name"] = part.Name,
            ["manufacturer"] = part.Manufacturer,
            ["partNumber"] = part.PartNumber,

            ["category"] = (int)part.Category,
            ["condition"] = (int)part.Condition,
            ["grade"] = (int)part.Grade,

            ["qualityScore"] = part.QualityScore,
            ["priceCents"] = decimal.ToInt64(part.Price * 100m),
            ["quantity"] = part.Quantity,
            ["warrantyMonths"] = part.WarrantyMonths,
            ["mileageKm"] = part.MileageKm,
            ["description"] = part.Description,
            ["location"] = part.Location,

            ["vehicleYear"] = part.VehicleYear,
            ["vehicleMakeId"] = part.VehicleMakeId,
            ["vehicleMakeName"] = part.VehicleMakeName,
            ["vehicleModelId"] = part.VehicleModelId,
            ["vehicleModelName"] = part.VehicleModelName,

            ["imageUrls"] = part.ImageUrls ?? new List<string>(),
            ["imagePaths"] = part.ImagePaths ?? new List<string>()
        };
    }

    // PUBLIC MARKETPLACE
    // Apply all filters before the controller paginates. Firestore does not
    // support the case-insensitive substring search used by this marketplace.
    public async Task<List<CarPart>> GetMarketplaceAsync(
        string? search,
        PartType? category,
        int? vehicleYear,
        int? vehicleMakeId,
        int? vehicleModelId,
        PartCondition? condition,
        decimal? maxPrice,
        int? minQuality = null)
    {
        var snapshot = await Parts.GetSnapshotAsync();
        var parts = snapshot.Documents
            .Select(FromSnapshot)
            .Where(part => part.Quantity > 0)
            .Where(part => !category.HasValue || part.Category == category)
            .Where(part => !condition.HasValue || part.Condition == condition)
            .Where(part => !vehicleYear.HasValue || part.VehicleYear == vehicleYear)
            .Where(part => !vehicleMakeId.HasValue || part.VehicleMakeId == vehicleMakeId)
            .Where(part => !vehicleModelId.HasValue || part.VehicleModelId == vehicleModelId)
            .Where(part => !maxPrice.HasValue || part.Price <= maxPrice)
            .Where(part => !minQuality.HasValue || part.QualityScore >= minQuality);

        if (!string.IsNullOrWhiteSpace(search))
            parts = parts.Where(part => part.Matches(search.Trim()));

        return parts
            .OrderBy(part => part.Name)
            .ThenBy(part => part.Id)
            .ToList();
    }

    // PUBLIC PART DETAILS
    public async Task<CarPart?> GetAsync(string id)
    {
        var snapshot = await Parts.Document(id)
            .GetSnapshotAsync();

        return snapshot.Exists
            ? FromSnapshot(snapshot)
            : null;
    }

    // SELLER DASHBOARD
    public async Task<List<CarPart>> GetBySellerAsync(
        string sellerId)
    {
        if (string.IsNullOrWhiteSpace(sellerId))
            throw new ArgumentException("Seller ID is required.");

        var snapshot = await Parts
            .WhereEqualTo("sellerId", sellerId)
            .GetSnapshotAsync();

        return snapshot.Documents
            .Select(FromSnapshot)
            .OrderBy(part => part.Name)
            .ToList();
    }

    // CREATE SELLER-OWNED PART
    public async Task AddForSellerAsync(
        CarPart part,
        string sellerId)
    {
        if (string.IsNullOrWhiteSpace(sellerId))
            throw new ArgumentException("Seller ID is required.");

        part.SellerId = sellerId;

        if (string.IsNullOrWhiteSpace(part.Id))
            part.Id = Parts.Document().Id;

        await Parts.Document(part.Id).SetAsync(ToData(part));
    }

    public string NewId() => Parts.Document().Id;

    // UPDATE ONLY IF THE SELLER OWNS THE PART
    public async Task<PartUpdateResult> UpdateForSellerAsync(
        CarPart part,
        string sellerId,
        int originalQuantity)
    {
        if (string.IsNullOrWhiteSpace(sellerId))
            return PartUpdateResult.NotFound;

        var document = Parts.Document(part.Id);

        return await db.RunTransactionAsync(
            async transaction =>
            {
                var snapshot =
                    await transaction.GetSnapshotAsync(document);

                if (!snapshot.Exists)
                    return PartUpdateResult.NotFound;

                var existing = FromSnapshot(snapshot);

                if (existing.SellerId != sellerId)
                    return PartUpdateResult.NotFound;

                // A stale edit must not put units reserved or sold since the
                // form was opened back into available inventory.
                if (existing.Quantity != originalQuantity)
                    return PartUpdateResult.StockChanged;

                part.SellerId = existing.SellerId;

                var updated = ToData(part);
                updated["reservedQuantity"] = FirestoreValues.Get(snapshot.ToDictionary(), "reservedQuantity", 0L);
                transaction.Set(document, updated);

                return PartUpdateResult.Updated;
            });
    }

    // DELETE ONLY IF THE SELLER OWNS THE PART
    public async Task<bool> DeleteForSellerAsync(
        string id,
        string sellerId)
    {
        if (string.IsNullOrWhiteSpace(sellerId))
            return false;

        var document = Parts.Document(id);

        return await db.RunTransactionAsync(
            async transaction =>
            {
                var snapshot =
                    await transaction.GetSnapshotAsync(document);

                if (!snapshot.Exists)
                    return false;

                var existing = FromSnapshot(snapshot);

                if (existing.SellerId != sellerId)
                    return false;

                if (FirestoreValues.Get(snapshot.ToDictionary(), "reservedQuantity", 0L) > 0)
                    return false;

                transaction.Delete(document);

                return true;
            });
    }

    // Remove every listing owned by a seller. Order records are stored
    // separately and are left in place.
    public async Task DeleteBySellerAsync(string sellerId)
    {
        if (string.IsNullOrWhiteSpace(sellerId))
            return;

        const int batchSize = 450;

        var existing = await Parts.WhereEqualTo("sellerId", sellerId).GetSnapshotAsync();
        if (existing.Documents.Any(document =>
            FirestoreValues.Get(document.ToDictionary(), "reservedQuantity", 0L) > 0))
            throw new InvalidOperationException("A listing has an active checkout reservation.");

        while (true)
        {
            var deleted = await db.RunTransactionAsync(async transaction =>
            {
                var query = Parts.WhereEqualTo("sellerId", sellerId).Limit(batchSize);
                var snapshot = await transaction.GetSnapshotAsync(query);
                if (snapshot.Documents.Any(document =>
                    FirestoreValues.Get(document.ToDictionary(), "reservedQuantity", 0L) > 0))
                    throw new InvalidOperationException("A listing has an active checkout reservation.");
                foreach (var document in snapshot.Documents)
                    transaction.Delete(document.Reference);
                return snapshot.Count;
            });

            if (deleted < batchSize)
                return;
        }
    }
}


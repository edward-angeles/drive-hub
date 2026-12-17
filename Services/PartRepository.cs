
using DriveHub.Models;
using Google.Cloud.Firestore;

namespace DriveHub.Services;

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
    // Reads at most MarketplaceLimit documents. Equality filters and the
    // price ceiling run in Firestore. Text search can only see that page.
    public async Task<List<CarPart>> GetMarketplaceAsync(
        string? search,
        PartType? category,
        int? vehicleYear,
        int? vehicleMakeId,
        int? vehicleModelId,
        PartCondition? condition,
        decimal? maxPrice)
    {
        Query query = Parts;

        if (category.HasValue)
            query = query.WhereEqualTo("category", (int)category.Value);

        if (condition.HasValue)
            query = query.WhereEqualTo("condition", (int)condition.Value);

        if (vehicleYear.HasValue)
            query = query.WhereEqualTo("vehicleYear", vehicleYear.Value);

        if (vehicleMakeId.HasValue)
            query = query.WhereEqualTo("vehicleMakeId", vehicleMakeId.Value);

        if (vehicleModelId.HasValue)
            query = query.WhereEqualTo("vehicleModelId", vehicleModelId.Value);

        if (maxPrice.HasValue)
        {
            var cents = decimal.ToInt64(maxPrice.Value * 100m);
            query = query
                .WhereLessThanOrEqualTo("priceCents", cents)
                .OrderBy("priceCents");
        }

        query = query.Limit(MarketplaceLimit);

        var snapshot = await query.GetSnapshotAsync();
        var parts = snapshot.Documents
            .Select(FromSnapshot)
            .ToList();

        if (!string.IsNullOrWhiteSpace(search))
            parts = parts.Where(part => part.Matches(search)).ToList();

        return parts
            .Where(part => part.Quantity > 0)
            .OrderBy(part => part.Name)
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
    public async Task<bool> UpdateForSellerAsync(
        CarPart part,
        string sellerId)
    {
        if (string.IsNullOrWhiteSpace(sellerId))
            return false;

        var document = Parts.Document(part.Id);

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

                part.SellerId = existing.SellerId;

                transaction.Set(document, ToData(part));

                return true;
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

        while (true)
        {
            var snapshot = await Parts
                .WhereEqualTo("sellerId", sellerId)
                .Limit(batchSize)
                .GetSnapshotAsync();

            if (snapshot.Count == 0)
                return;

            var batch = db.StartBatch();

            foreach (var document in snapshot.Documents)
                batch.Delete(document.Reference);

            await batch.CommitAsync();

            if (snapshot.Count < batchSize)
                return;
        }
    }
}


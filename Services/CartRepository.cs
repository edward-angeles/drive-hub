using DriveHub.Models;
using Google.Cloud.Firestore;
namespace DriveHub.Services;
public class CartRepository(FirestoreDb db)
{
    private CollectionReference CartItems => db.Collection("cartItems");
    private static string DocId(string buyerUid, string partId) =>
    $"{buyerUid}_{partId}";

    // Convert a Firestore document into a CartItem.
    private static CartItem FromSnapshot(DocumentSnapshot snapshot)
    {
        var data = snapshot.ToDictionary();

        return new CartItem
        {
            Id = snapshot.Id,
            BuyerUid = FirestoreValues.Get(data, "buyerUid", ""),
            Quantity = FirestoreValues.Get(data, "quantity", 1),
            Price = FirestoreValues.Get(data, "priceCents", 0L) / 100m,
            PartName = FirestoreValues.Get(data, "partName", ""),
            PartId = FirestoreValues.Get(data, "partId", ""),
            ImageUrl = FirestoreValues.Get(data, "imageUrl", ""),
            SellerId = FirestoreValues.Get(data, "sellerId", ""),
            AddedAt = FirestoreValues.GetTimestamp(data, "addedAt") ?? DateTime.UtcNow,
            UpdatedAt = FirestoreValues.GetTimestamp(data, "updatedAt") ?? DateTime.UtcNow
        };
    }

    private static Dictionary<string, object?> ToData(CartItem item)
    {
        return new Dictionary<string, object?>
        {
            ["buyerUid"] = item.BuyerUid,
            ["partId"] = item.PartId,
            ["sellerId"] = item.SellerId,
            ["partName"] = item.PartName,
            ["imageUrl"] = item.ImageUrl ?? "",
            ["priceCents"] = decimal.ToInt64(item.Price * 100m),
            ["quantity"] = item.Quantity,
            ["addedAt"] = Timestamp.FromDateTime(item.AddedAt.ToUniversalTime()),
            ["updatedAt"] = Timestamp.FromDateTime(item.UpdatedAt.ToUniversalTime())
        };
    }

    public async Task <List<CartItem>> GetByBuyerUidAsync(string buyerUid)
    {
        if(string.IsNullOrEmpty(buyerUid))
        {
            throw new ArgumentException("Buyer UID cannot be null or empty.", nameof(buyerUid));
        }

        var query = CartItems.WhereEqualTo("buyerUid", buyerUid);
        var snapshot = await query.GetSnapshotAsync();

        return snapshot.Documents
            .Select(FromSnapshot)
            .OrderBy(item => item.AddedAt)
            .ToList();
    }

    public async Task<bool> UpdateQuantityForBuyerAsync(string buyerUid, string partId, int quantity)
    {
        if(string.IsNullOrWhiteSpace(buyerUid))
        {
            throw new ArgumentException("Buyer UID cannot be null or empty.", nameof(buyerUid));
        }

        if(string.IsNullOrWhiteSpace(partId))
        {
            throw new ArgumentException("Part ID cannot be null or empty.", nameof(partId));
        }

        var document = CartItems.Document(DocId(buyerUid, partId));
        return await db.RunTransactionAsync(
        async transaction =>
        {
            var snapshot =
                await transaction.GetSnapshotAsync(document);

            if (!snapshot.Exists)
                return false;

            var existing = FromSnapshot(snapshot);

            if (existing.BuyerUid != buyerUid)
                return false;

            existing.Quantity = quantity;
            existing.UpdatedAt = DateTime.UtcNow;

            transaction.Set(document, ToData(existing));

            return true;
        });
    }

    public async Task<bool> DeleteForBuyerAsync(string buyerUid, string partId)
    {
        if(string.IsNullOrWhiteSpace(buyerUid))
        {
            throw new ArgumentException("Buyer UID cannot be null or empty.", nameof(buyerUid));
        }

        if(string.IsNullOrWhiteSpace(partId))
        {
            throw new ArgumentException("Part ID cannot be null or empty.", nameof(partId));
        }

        var document = CartItems.Document(DocId(buyerUid, partId));
        return await db.RunTransactionAsync(
        async transaction =>
        {
            var snapshot =
                await transaction.GetSnapshotAsync(document);

            if (!snapshot.Exists)
                return false;

            var existing = FromSnapshot(snapshot);

            if (existing.BuyerUid != buyerUid)
                return false;

            transaction.Delete(document);

            return true;
        });
    }
     public async Task<int> AddAsync(string buyerUid, CarPart part, int quantity)
    {
        var document = CartItems.Document(DocId(buyerUid, part.Id));
        var snapshot = await document.GetSnapshotAsync();

        var existing = snapshot.Exists ? FromSnapshot(snapshot) : null;
        var current = existing?.Quantity ?? 0;
        var newQuantity = Math.Min(current + quantity, Math.Min(part.Quantity, 99));

        var item = new CartItem
        {
            BuyerUid = buyerUid,
            PartId = part.Id,
            SellerId = part.SellerId,
            PartName = part.Name,
            ImageUrl = part.ImageUrls.FirstOrDefault() ?? existing?.ImageUrl ?? "",
            Price = part.Price,
            Quantity = newQuantity,
            AddedAt = existing?.AddedAt ?? DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        await document.SetAsync(ToData(item));

        return newQuantity;
    }

    // EMPTY THE WHOLE CART (also useful after checkout)
    public async Task ClearAsync(string buyerUid)
    {
        var snapshot = await CartItems
            .WhereEqualTo("buyerUid", buyerUid)
            .GetSnapshotAsync();

        var batch = db.StartBatch();

        foreach (var document in snapshot.Documents)
            batch.Delete(document.Reference);

        await batch.CommitAsync();
    }


}

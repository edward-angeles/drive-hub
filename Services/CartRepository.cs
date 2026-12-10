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

        T Get<T>(string key, T fallback = default!)
        {
            if (!data.TryGetValue(key, out var value) ||
                value is null)
            {
                return fallback;
            }

            return (T)Convert.ChangeType(value, typeof(T));
        }

        DateTime GetDate(string key)
        {
            if(data.TryGetValue(key, out var value) && value is Timestamp timestamp)
            {
                return timestamp.ToDateTime();
            }
            else
            {
                return DateTime.UtcNow;
            }
        }

        return new CartItem
        {
            Id = snapshot.Id,
            BuyerUid = Get("buyerUid", ""),
            Quantity = Get("quantity", 1),
            Price = Get("priceCents",   0L)/ 100m,
            PartName = Get("partName", ""),
            PartId = Get("partId", ""),
            ImageUrl = Get("imageUrl", ""),
            SellerId = Get("sellerId", ""),
            AddedAt = GetDate("addedAt"),
            UpdatedAt = GetDate("updatedAt")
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

    public async Task<List<CartItem>> UpdateQuantityForBuyerAsync(string buyerUid)
    {
        var query = CartItems.WhereEqualTo("buyerUid", buyerUid);
        var snapshot = await query.GetSnapshotAsync();

        return snapshot.Documents
        .Select(FromSnapshot)
        .OrderBy(item => item.AddedAt)
        .ToList();
    }

    public async Task<CartItem?> GetAsync(string id)
    {
        var snapshot = await CartItems.Document(id).GetSnapshotAsync();
        return snapshot.Exists ? FromSnapshot(snapshot) : null;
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

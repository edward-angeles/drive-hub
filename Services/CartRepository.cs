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

        return new CartItem
        {
            Id = snapshot.Id,
            BuyerUid = Get("buyerUid", ""),
            Quantity = Get("quantity", 1),
            Price = Get("price", 0.01m),
            PartName = Get("partName", ""),
            PartId = Get("partId", ""),
            ImageUrl = Get("imageUrl", ""),
            SellerId = Get("sellerId", ""),
            AddedAt = Get("addedAt", DateTime.UtcNow),
            UpdatedAt = Get("updatedAt", DateTime.UtcNow)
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

    public async Task<List<CartItem>> GetCartItemsByBuyerUidAsync(string buyerUid)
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

    public async Task<bool> UpdateQuantityForBuyerAsync(string buyerUid, string partId, int quantity, CartItem cart)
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
}

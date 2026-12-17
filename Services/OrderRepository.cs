
using DriveHub.Models;
using Google.Cloud.Firestore;

namespace DriveHub.Services;

public class OrderRepository(FirestoreDb db)
{
    private CollectionReference Orders =>
        db.Collection("orders");

    private CollectionReference OrderItems =>
        db.Collection("orderItems");

    // Convert Firestore data into an Order.
    private static Order ReadOrder(DocumentSnapshot snapshot)
    {
        var data = snapshot.ToDictionary();

        return new Order
        {
            Id = snapshot.Id,
            OrderNumber = FirestoreValues.Get(data, "orderNumber", ""),
            BuyerId = FirestoreValues.Get(data, "buyerId", ""),

            ShippingStreet = FirestoreValues.Get(data, "shippingStreet", ""),
            ShippingCity = FirestoreValues.Get(data, "shippingCity", ""),
            ShippingProvince = FirestoreValues.Get(data, "shippingProvince", ""),
            ShippingPostalCode = FirestoreValues.Get(data, "shippingPostalCode", ""),

            MerchandiseTotalCents =
                FirestoreValues.Get(data, "merchandiseTotalCents", 0L),

            Currency = FirestoreValues.Get(data, "currency", "cad"),

            PaymentProvider = (PaymentProvider)
                FirestoreValues.Get(data, "paymentProvider", 0),

            PaymentStatus = (PaymentStatus)
                FirestoreValues.Get(data, "paymentStatus", 0),

            CheckoutMode = (CheckoutMode)
                FirestoreValues.Get(data, "checkoutMode", 0),

            StripeCheckoutSessionId =
                FirestoreValues.Get<string?>(data, "stripeCheckoutSessionId", null),

            StripePaymentIntentId =
                FirestoreValues.Get<string?>(data, "stripePaymentIntentId", null),

            CreatedAt = FirestoreValues.GetTimestamp(data, "createdAt")
                ?? DateTime.UtcNow,

            PaidAt = FirestoreValues.GetTimestamp(data, "paidAt")
        };
    }

    // Convert Order into Firestore fields.
    private static Dictionary<string, object?> OrderData(
        Order order)
    {
        return new Dictionary<string, object?>
        {
            ["orderNumber"] = order.OrderNumber,
            ["buyerId"] = order.BuyerId,

            ["shippingStreet"] = order.ShippingStreet,
            ["shippingCity"] = order.ShippingCity,
            ["shippingProvince"] = order.ShippingProvince,
            ["shippingPostalCode"] = order.ShippingPostalCode,

            ["merchandiseTotalCents"] =
                order.MerchandiseTotalCents,

            ["currency"] = order.Currency,

            ["paymentProvider"] = (int)order.PaymentProvider,
            ["paymentStatus"] = (int)order.PaymentStatus,
            ["checkoutMode"] = (int)order.CheckoutMode,

            ["stripeCheckoutSessionId"] =
                order.StripeCheckoutSessionId,

            ["stripePaymentIntentId"] =
                order.StripePaymentIntentId,

            ["createdAt"] =
                Timestamp.FromDateTime(
                    order.CreatedAt.ToUniversalTime()),

            ["paidAt"] = order.PaidAt.HasValue
                ? Timestamp.FromDateTime(
                    order.PaidAt.Value.ToUniversalTime())
                : null
        };
    }

    // Convert Firestore data into an OrderItem.
    private static OrderItem ReadItem(DocumentSnapshot snapshot)
    {
        var data = snapshot.ToDictionary();

        return new OrderItem
        {
            Id = snapshot.Id,
            OrderId = FirestoreValues.Get(data, "orderId", ""),
            PartId = FirestoreValues.Get(data, "partId", ""),
            SellerId = FirestoreValues.Get(data, "sellerId", ""),
            PartName = FirestoreValues.Get(data, "partName", ""),

            UnitPriceCents = FirestoreValues.Get(data, "unitPriceCents", 0L),
            Quantity = FirestoreValues.Get(data, "quantity", 1),

            FulfillmentStatus = (FulfillmentStatus)
                FirestoreValues.Get(data, "fulfillmentStatus", 0),

            InventoryAdjusted = data.ContainsKey("inventoryAdjusted") &&
                FirestoreValues.Get(data, "inventoryAdjusted", false)
        };
    }

    private static Dictionary<string, object> ItemData(
        OrderItem item)
    {
        return new Dictionary<string, object>
        {
            ["orderId"] = item.OrderId,
            ["partId"] = item.PartId,
            ["sellerId"] = item.SellerId,
            ["partName"] = item.PartName,
            ["unitPriceCents"] = item.UnitPriceCents,
            ["quantity"] = item.Quantity,
            ["fulfillmentStatus"] =
                (int)item.FulfillmentStatus,
            ["inventoryAdjusted"] = item.InventoryAdjusted
        };
    }

    // SAVE A NEW ORDER AND ITS ITEMS TOGETHER.
    //
    // Internal persistence method only.
    // The checkout service must validate prices,
    // stock, ownership and payment information first.
    //
    // Inventory is NOT decremented here.
    public async Task<string> AddAsync(
        Order order,
        List<OrderItem> items)
    {
        if (string.IsNullOrWhiteSpace(order.BuyerId))
            throw new ArgumentException(
                "Buyer ID is required.");

        if (items == null || items.Count == 0)
            throw new ArgumentException(
                "An order must contain at least one item.");

        if (items.Count > 100)
            throw new ArgumentException(
                "Too many items in one order.");

        if (order.PaymentStatus != PaymentStatus.Pending)
            throw new InvalidOperationException(
                "New orders must start as Pending.");

        if (order.PaidAt != null)
            throw new InvalidOperationException(
                "New orders cannot have a paid date.");

        if (order.PaymentProvider == PaymentProvider.Simulation &&
            order.CheckoutMode != CheckoutMode.Simulation)
            throw new InvalidOperationException(
                "Invalid simulation payment configuration.");

        if (order.PaymentProvider == PaymentProvider.Stripe &&
            order.CheckoutMode == CheckoutMode.Simulation)
            throw new InvalidOperationException(
                "Invalid Stripe payment configuration.");

        long total = 0;

        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.PartId) ||
                string.IsNullOrWhiteSpace(item.SellerId) ||
                string.IsNullOrWhiteSpace(item.PartName))
                throw new ArgumentException(
                    "Order item information is incomplete.");

            if (item.Quantity <= 0 ||
                item.UnitPriceCents < 0)
                throw new ArgumentException(
                    "Invalid item quantity or price.");

            total = checked(
                total + checked(
                    item.UnitPriceCents * item.Quantity));
        }

        if (order.MerchandiseTotalCents != total)
            throw new InvalidOperationException(
                "Order total does not match item totals.");

        var orderDoc = Orders.Document();

        order.Id = orderDoc.Id;
        order.CreatedAt = DateTime.UtcNow;

        if (string.IsNullOrWhiteSpace(order.OrderNumber))
            order.OrderNumber = await NextOrderNumberAsync();

        var batch = db.StartBatch();

        batch.Set(orderDoc, OrderData(order));

        foreach (var item in items)
        {
            var itemDoc = OrderItems.Document();

            item.Id = itemDoc.Id;
            item.OrderId = order.Id;
            item.FulfillmentStatus =
                FulfillmentStatus.Pending;

            batch.Set(itemDoc, ItemData(item));
        }

        await batch.CommitAsync();

        return order.Id;
    }

    private async Task<string> NextOrderNumberAsync()
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var number = Random.Shared
                .Next(100_000_000, 1_000_000_000)
                .ToString();

            var existing = await Orders
                .WhereEqualTo("orderNumber", number)
                .Limit(1)
                .GetSnapshotAsync();

            if (existing.Count == 0)
                return number;
        }

        throw new InvalidOperationException(
            "Could not create a unique order number.");
    }

    public async Task<Order?> GetAsync(string orderId)
    {
        if (string.IsNullOrWhiteSpace(orderId))
            return null;

        var snapshot = await Orders.Document(orderId)
            .GetSnapshotAsync();

        return snapshot.Exists ? ReadOrder(snapshot) : null;
    }

    public async Task<Order?> GetByCheckoutSessionAsync(
        string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return null;

        var snapshot = await Orders
            .WhereEqualTo("stripeCheckoutSessionId", sessionId)
            .Limit(1)
            .GetSnapshotAsync();

        return snapshot.Documents
            .Select(ReadOrder)
            .FirstOrDefault();
    }

    public async Task<bool> MarkPaidAsync(
        string orderId,
        string sessionId,
        string? paymentIntentId)
    {
        if (string.IsNullOrWhiteSpace(orderId))
            return false;

        var document = Orders.Document(orderId);
        var snapshot = await document.GetSnapshotAsync();

        if (!snapshot.Exists)
            return false;

        var order = ReadOrder(snapshot);
        order.PaymentStatus = PaymentStatus.Paid;
        order.PaidAt = DateTime.UtcNow;
        order.StripeCheckoutSessionId = sessionId;
        order.StripePaymentIntentId = paymentIntentId;

        await document.SetAsync(OrderData(order));
        return true;
    }

    public async Task<Order?> GetForBuyerAsync(
        string orderId,
        string buyerId)
    {
        if (string.IsNullOrWhiteSpace(orderId) ||
            string.IsNullOrWhiteSpace(buyerId))
            return null;

        var snapshot = await Orders.Document(orderId)
            .GetSnapshotAsync();

        if (!snapshot.Exists)
            return null;

        var order = ReadOrder(snapshot);

        return order.BuyerId == buyerId
            ? order
            : null;
    }

    public async Task<List<Order>> GetByBuyerAsync(
        string buyerId)
    {
        if (string.IsNullOrWhiteSpace(buyerId))
            return new List<Order>();

        var snapshot = await Orders
            .WhereEqualTo("buyerId", buyerId)
            .GetSnapshotAsync();

        return snapshot.Documents
            .Select(ReadOrder)
            .OrderByDescending(o => o.CreatedAt)
            .ToList();
    }

    public async Task<List<OrderItem>> GetItemsAsync(
        string orderId)
    {
        if (string.IsNullOrWhiteSpace(orderId))
            return new List<OrderItem>();

        var snapshot = await OrderItems
            .WhereEqualTo("orderId", orderId)
            .GetSnapshotAsync();

        return snapshot.Documents
            .Select(ReadItem)
            .ToList();
    }

    public async Task<List<OrderItem>> GetItemsForBuyerAsync(
        string orderId,
        string buyerId)
    {
        var order = await GetForBuyerAsync(
            orderId, buyerId);

        if (order == null)
            return new List<OrderItem>();

        return await GetItemsAsync(orderId);
    }

    public async Task<List<OrderItem>> GetBySellerAsync(
        string sellerId)
    {
        if (string.IsNullOrWhiteSpace(sellerId))
            return new List<OrderItem>();

        var snapshot = await OrderItems
            .WhereEqualTo("sellerId", sellerId)
            .GetSnapshotAsync();

        return snapshot.Documents
            .Select(ReadItem)
            .ToList();
    }
 
    // Subtract this line from the part once. Older lines have no
    // inventoryAdjusted field, so this leaves them alone. Payment
    // calls it; seller confirmation handles a line payment missed.
    public async Task ApplySaleToStockAsync(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return;

        var itemDoc = OrderItems.Document(itemId);

        await db.RunTransactionAsync(async transaction =>
        {
            var itemSnapshot =
                await transaction.GetSnapshotAsync(itemDoc);

            if (!itemSnapshot.Exists)
                return;

            var item = ReadItem(itemSnapshot);

            if (!itemSnapshot.ContainsField("inventoryAdjusted") ||
                item.InventoryAdjusted ||
                item.FulfillmentStatus == FulfillmentStatus.Cancelled)
                return;

            var partDoc = db.Collection("parts").Document(item.PartId);
            var partSnapshot =
                await transaction.GetSnapshotAsync(partDoc);

            if (!partSnapshot.Exists)
                return;

            transaction.Update(partDoc, "quantity",
                RemainingStock(partSnapshot, item.Quantity));
            transaction.Update(itemDoc,
                new Dictionary<string, object>
                {
                    ["inventoryAdjusted"] = true
                });
        });
    }

    private static long RemainingStock(
        DocumentSnapshot part,
        int sold)
    {
        long current = part.ContainsField("quantity")
            ? part.GetValue<long>("quantity")
            : 0;

        return Math.Max(0, current - sold);
    }

    public async Task<bool> UpdateFulfillmentAsync(
        string itemId,
        string sellerId,
        FulfillmentStatus newStatus)
    {
        if (string.IsNullOrWhiteSpace(itemId) ||
            string.IsNullOrWhiteSpace(sellerId))
            return false;

        if (!Enum.IsDefined(newStatus))
            return false;

        var itemDoc = OrderItems.Document(itemId);

        return await db.RunTransactionAsync(
            async transaction =>
            {
                var itemSnapshot =
                    await transaction.GetSnapshotAsync(itemDoc);

                if (!itemSnapshot.Exists)
                    return false;

                var item = ReadItem(itemSnapshot);

                if (item.SellerId != sellerId)
                    return false;

                var orderDoc = Orders.Document(item.OrderId);

                var orderSnapshot =
                    await transaction.GetSnapshotAsync(orderDoc);

                if (!orderSnapshot.Exists)
                    return false;

                var order = ReadOrder(orderSnapshot);

                // Never fulfill an unpaid order.
                if (order.PaymentStatus != PaymentStatus.Paid)
                    return false;

                // Prevent changing finished/cancelled items.
                if (item.FulfillmentStatus ==
                        FulfillmentStatus.Completed ||
                    item.FulfillmentStatus ==
                        FulfillmentStatus.Cancelled)
                    return false;

                bool allowed =
                    item.FulfillmentStatus ==
                        FulfillmentStatus.Pending &&
                    (newStatus == FulfillmentStatus.Confirmed ||
                     newStatus == FulfillmentStatus.Cancelled)
                    ||
                    item.FulfillmentStatus ==
                        FulfillmentStatus.Confirmed &&
                    (newStatus == FulfillmentStatus.Completed ||
                     newStatus == FulfillmentStatus.Cancelled);

                if (!allowed)
                    return false;

                var tracked =
                    itemSnapshot.ContainsField("inventoryAdjusted");
                var alreadyAdjusted =
                    tracked && item.InventoryAdjusted;

                // Payment normally takes the stock. Confirming a line
                // that was never adjusted still has to reduce it, or
                // the seller dashboard and product list stay unchanged.
                var takeStock =
                    (newStatus == FulfillmentStatus.Confirmed ||
                     newStatus == FulfillmentStatus.Completed) &&
                    !alreadyAdjusted;
                var restoreStock =
                    newStatus == FulfillmentStatus.Cancelled &&
                    alreadyAdjusted;

                DocumentReference? partDoc = null;
                DocumentSnapshot? partSnapshot = null;

                if (takeStock || restoreStock)
                {
                    partDoc = db.Collection("parts")
                        .Document(item.PartId);
                    partSnapshot =
                        await transaction.GetSnapshotAsync(partDoc);
                }

                var itemUpdate = new Dictionary<string, object>
                {
                    ["fulfillmentStatus"] = (int)newStatus
                };

                if (partDoc != null &&
                    partSnapshot != null &&
                    partSnapshot.Exists)
                {
                    long quantity = partSnapshot.ContainsField("quantity")
                        ? partSnapshot.GetValue<long>("quantity")
                        : 0;

                    if (takeStock)
                    {
                        transaction.Update(partDoc, "quantity",
                            RemainingStock(partSnapshot, item.Quantity));
                        itemUpdate["inventoryAdjusted"] = true;
                    }
                    else if (restoreStock)
                    {
                        transaction.Update(partDoc, "quantity",
                            quantity + item.Quantity);
                        itemUpdate["inventoryAdjusted"] = false;
                    }
                }

                transaction.Update(itemDoc, itemUpdate);

                return true;
            });
    }
}

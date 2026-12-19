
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

            ReservationVersion = FirestoreValues.Get(data, "reservationVersion", 0),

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

            ["reservationVersion"] = order.ReservationVersion,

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
                FirestoreValues.Get(data, "inventoryAdjusted", false),
            CartUpdatedAt = FirestoreValues.GetTimestamp(data, "cartUpdatedAt")
        };
    }

    private static Dictionary<string, object?> ItemData(
        OrderItem item)
    {
        return new Dictionary<string, object?>
        {
            ["orderId"] = item.OrderId,
            ["partId"] = item.PartId,
            ["sellerId"] = item.SellerId,
            ["partName"] = item.PartName,
            ["unitPriceCents"] = item.UnitPriceCents,
            ["quantity"] = item.Quantity,
            ["fulfillmentStatus"] =
                (int)item.FulfillmentStatus,
            ["inventoryAdjusted"] = item.InventoryAdjusted,
            ["cartUpdatedAt"] = item.CartUpdatedAt.HasValue
                ? Timestamp.FromDateTime(item.CartUpdatedAt.Value.ToUniversalTime())
                : null
        };
    }

    // The Stripe session id is the document id, making retries converge on
    // exactly one immutable order. Inventory is reserved in the same transaction.
    public async Task<bool> ReserveCheckoutAsync(string sessionId, string buyerId, IReadOnlyList<CartItem> cart)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(buyerId) ||
            cart.Count is < 1 or > 100 || cart.Select(item => item.PartId).Distinct().Count() != cart.Count)
            return false;

        var number = await NextOrderNumberAsync();
        var orderDoc = Orders.Document(sessionId);
        var itemDocs = cart.Select((_, index) => OrderItems.Document($"{sessionId}_{index}")).ToList();
        var partDocs = cart.Select(item => db.Collection("parts").Document(item.PartId)).ToList();
        var cartDocs = cart.Select(item => db.Collection("cartItems").Document(item.Id)).ToList();

        return await db.RunTransactionAsync(async transaction =>
        {
            var existing = await transaction.GetSnapshotAsync(orderDoc);
            if (existing.Exists)
                return ReadOrder(existing).BuyerId == buyerId;

            var partSnapshots = new List<DocumentSnapshot>();
            var cartSnapshots = new List<DocumentSnapshot>();
            foreach (var doc in partDocs) partSnapshots.Add(await transaction.GetSnapshotAsync(doc));
            foreach (var doc in cartDocs) cartSnapshots.Add(await transaction.GetSnapshotAsync(doc));

            for (var i = 0; i < cart.Count; i++)
            {
                var line = cart[i];
                var part = partSnapshots[i];
                var currentCart = cartSnapshots[i];
                if (!part.Exists || !currentCart.Exists || line.Quantity is < 1 or > 99)
                    return false;
                var partData = part.ToDictionary();
                var cartData = currentCart.ToDictionary();
                var cents = decimal.ToInt64(line.Price * 100m);
                if (line.Price <= 0 ||
                    FirestoreValues.Get(partData, "sellerId", "") != line.SellerId ||
                    FirestoreValues.Get(partData, "priceCents", 0L) != cents ||
                    FirestoreValues.Get(partData, "quantity", 0L) < line.Quantity ||
                    FirestoreValues.Get(cartData, "buyerUid", "") != buyerId ||
                    FirestoreValues.Get(cartData, "quantity", 0) != line.Quantity ||
                    FirestoreValues.Get(cartData, "priceCents", 0L) != cents ||
                    FirestoreValues.GetTimestamp(cartData, "updatedAt") != line.UpdatedAt)
                    return false;
            }

            var order = new Order
            {
                Id = sessionId,
                OrderNumber = number,
                BuyerId = buyerId,
                MerchandiseTotalCents = cart.Sum(item => decimal.ToInt64(item.Price * 100m) * item.Quantity),
                PaymentStatus = PaymentStatus.Pending,
                PaymentProvider = PaymentProvider.Stripe,
                CheckoutMode = CheckoutMode.StripeTest,
                StripeCheckoutSessionId = sessionId,
                ReservationVersion = 1,
                CreatedAt = DateTime.UtcNow
            };
            transaction.Set(orderDoc, OrderData(order));
            for (var i = 0; i < cart.Count; i++)
            {
                var line = cart[i];
                var reserved = FirestoreValues.Get(partSnapshots[i].ToDictionary(), "reservedQuantity", 0L);
                transaction.Update(partDocs[i], new Dictionary<string, object>
                {
                    ["quantity"] = RemainingStock(partSnapshots[i], line.Quantity),
                    ["reservedQuantity"] = checked(reserved + line.Quantity)
                });
                transaction.Set(itemDocs[i], ItemData(new OrderItem
                {
                    Id = itemDocs[i].Id,
                    OrderId = sessionId,
                    PartId = line.PartId,
                    SellerId = line.SellerId,
                    PartName = line.PartName,
                    Quantity = line.Quantity,
                    UnitPriceCents = decimal.ToInt64(line.Price * 100m),
                    InventoryAdjusted = true,
                    CartUpdatedAt = line.UpdatedAt
                }));
            }
            return true;
        });
    }

    public async Task<Order?> CompleteCheckoutAsync(string sessionId, string buyerId, long totalCents, string? paymentIntentId)
    {
        var orderDoc = Orders.Document(sessionId);
        var items = await GetItemsAsync(sessionId);
        if (items.Count == 0) return null;
        var cartDocs = items.Select(item => db.Collection("cartItems").Document($"{buyerId}_{item.PartId}")).ToList();

        return await db.RunTransactionAsync(async transaction =>
        {
            var snapshot = await transaction.GetSnapshotAsync(orderDoc);
            if (!snapshot.Exists) return null;
            var order = ReadOrder(snapshot);
            if (order.BuyerId != buyerId || order.MerchandiseTotalCents != totalCents ||
                order.StripeCheckoutSessionId != sessionId ||
                order.PaymentStatus is not (PaymentStatus.Pending or PaymentStatus.Paid))
                return null;
            var currentCart = new List<DocumentSnapshot>();
            foreach (var doc in cartDocs) currentCart.Add(await transaction.GetSnapshotAsync(doc));
            var partDocs = items.Select(item => db.Collection("parts").Document(item.PartId)).ToList();
            var currentParts = new List<DocumentSnapshot>();
            if (order.PaymentStatus == PaymentStatus.Pending && order.ReservationVersion >= 1)
            {
                foreach (var doc in partDocs) currentParts.Add(await transaction.GetSnapshotAsync(doc));
                for (var i = 0; i < items.Count; i++)
                {
                    if (!currentParts[i].Exists ||
                        FirestoreValues.Get(currentParts[i].ToDictionary(), "reservedQuantity", 0L) < items[i].Quantity)
                        return null;
                }
            }
            if (order.PaymentStatus == PaymentStatus.Pending)
            {
                order.PaymentStatus = PaymentStatus.Paid;
                order.PaidAt = DateTime.UtcNow;
                order.StripePaymentIntentId = paymentIntentId;
                transaction.Set(orderDoc, OrderData(order));
                if (order.ReservationVersion >= 1)
                {
                    for (var i = 0; i < items.Count; i++)
                    {
                        var reserved = FirestoreValues.Get(currentParts[i].ToDictionary(), "reservedQuantity", 0L);
                        transaction.Update(partDocs[i], "reservedQuantity", reserved - items[i].Quantity);
                    }
                }
            }
            for (var i = 0; i < items.Count; i++)
            {
                if (!currentCart[i].Exists || !items[i].CartUpdatedAt.HasValue) continue;
                var data = currentCart[i].ToDictionary();
                if (FirestoreValues.Get(data, "buyerUid", "") == buyerId &&
                    FirestoreValues.GetTimestamp(data, "updatedAt") == items[i].CartUpdatedAt)
                    transaction.Delete(cartDocs[i]);
            }
            return order;
        });
    }

    public async Task ReleaseCheckoutAsync(string sessionId)
    {
        var orderDoc = Orders.Document(sessionId);
        var items = await GetItemsAsync(sessionId);
        await db.RunTransactionAsync(async transaction =>
        {
            var orderSnapshot = await transaction.GetSnapshotAsync(orderDoc);
            if (!orderSnapshot.Exists) return;
            var order = ReadOrder(orderSnapshot);
            if (order.PaymentStatus != PaymentStatus.Pending) return;
            var itemDocs = items.Select(item => OrderItems.Document(item.Id)).ToList();
            var partDocs = items.Select(item => db.Collection("parts").Document(item.PartId)).ToList();
            var itemSnapshots = new List<DocumentSnapshot>();
            var partSnapshots = new List<DocumentSnapshot>();
            foreach (var doc in itemDocs) itemSnapshots.Add(await transaction.GetSnapshotAsync(doc));
            foreach (var doc in partDocs) partSnapshots.Add(await transaction.GetSnapshotAsync(doc));
            if (order.ReservationVersion >= 1)
            {
                for (var i = 0; i < items.Count; i++)
                {
                    if (!itemSnapshots[i].Exists || !partSnapshots[i].Exists ||
                        FirestoreValues.Get(partSnapshots[i].ToDictionary(), "reservedQuantity", 0L) < items[i].Quantity)
                        throw new InvalidOperationException("Unable to release an inconsistent inventory reservation.");
                }
            }
            transaction.Update(orderDoc, "paymentStatus", (int)PaymentStatus.Cancelled);
            for (var i = 0; i < items.Count; i++)
            {
                if (!itemSnapshots[i].Exists) continue;
                var item = ReadItem(itemSnapshots[i]);
                if (item.InventoryAdjusted && partSnapshots[i].Exists)
                {
                    var quantity = FirestoreValues.Get(partSnapshots[i].ToDictionary(), "quantity", 0L);
                    var update = new Dictionary<string, object> { ["quantity"] = quantity + item.Quantity };
                    if (order.ReservationVersion >= 1)
                    {
                        var reserved = FirestoreValues.Get(partSnapshots[i].ToDictionary(), "reservedQuantity", 0L);
                        update["reservedQuantity"] = reserved - item.Quantity;
                    }
                    transaction.Update(partDocs[i], update);
                }
                transaction.Update(itemDocs[i], new Dictionary<string, object>
                {
                    ["inventoryAdjusted"] = false,
                    ["fulfillmentStatus"] = (int)FulfillmentStatus.Cancelled
                });
            }
        });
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

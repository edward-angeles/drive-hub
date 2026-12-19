using DriveHub.Services;
using Google.Api.Gax;
using Google.Cloud.Firestore;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FIRESTORE_EMULATOR_HOST")))
    throw new InvalidOperationException("Set FIRESTORE_EMULATOR_HOST; these tests must never run against a real project.");

var db = new FirestoreDbBuilder
{
    ProjectId = "drivehub-regression-tests",
    EmulatorDetection = EmulatorDetection.EmulatorOnly
}.Build();
var prefix = Guid.NewGuid().ToString("N");
var parts = db.Collection("parts");
var carts = db.Collection("cartItems");
var partId = $"{prefix}_part";
var part = parts.Document(partId);
await part.SetAsync(new Dictionary<string, object>
{
    ["sellerId"] = "seller", ["name"] = "Rare Brake", ["manufacturer"] = "Example",
    ["partNumber"] = "ABC-123", ["category"] = 0, ["condition"] = 1,
    ["qualityScore"] = 90, ["priceCents"] = 2500L, ["quantity"] = 1L
});

var orders = new OrderRepository(db);
var cartRepository = new CartRepository(db);
foreach (var buyer in new[] { $"{prefix}_buyer1", $"{prefix}_buyer2" })
{
    await carts.Document($"{buyer}_{partId}").SetAsync(new Dictionary<string, object>
    {
        ["buyerUid"] = buyer, ["partId"] = partId, ["sellerId"] = "seller",
        ["partName"] = "Rare Brake", ["priceCents"] = 2500L, ["quantity"] = 1,
        ["addedAt"] = Timestamp.GetCurrentTimestamp(), ["updatedAt"] = Timestamp.GetCurrentTimestamp()
    });
}
var buyer1 = $"{prefix}_buyer1";
var buyer2 = $"{prefix}_buyer2";
var cart1 = await cartRepository.GetByBuyerUidAsync(buyer1);
var cart2 = await cartRepository.GetByBuyerUidAsync(buyer2);
var session1 = $"{prefix}_session1";
var session2 = $"{prefix}_session2";
var reservations = await Task.WhenAll(
    orders.ReserveCheckoutAsync(session1, buyer1, cart1),
    orders.ReserveCheckoutAsync(session2, buyer2, cart2));
Check(reservations.Count(success => success) == 1, "exactly one buyer reserves the last unit");
Check((await part.GetSnapshotAsync()).GetValue<long>("quantity") == 0, "stock cannot go negative");
var listingRepository = new PartRepository(db);
Check((await part.GetSnapshotAsync()).GetValue<long>("reservedQuantity") == 1, "active reservations are recorded on the listing");
Check(!await listingRepository.DeleteForSellerAsync(partId, "seller"), "a listing with an active reservation cannot be deleted");
var accountDeletionBlocked = false;
try { await listingRepository.DeleteBySellerAsync("seller"); }
catch (InvalidOperationException) { accountDeletionBlocked = true; }
Check(accountDeletionBlocked && (await part.GetSnapshotAsync()).Exists, "seller account deletion preserves listings with active reservations");
var staleEdit = await listingRepository.GetAsync(partId) ?? throw new InvalidOperationException("Missing listing.");
staleEdit.Quantity = 1;
Check(await listingRepository.UpdateForSellerAsync(staleEdit, "seller", 1) == PartUpdateResult.StockChanged,
    "a stale seller edit cannot restore reserved stock");
staleEdit.Quantity = 0;
Check(await listingRepository.UpdateForSellerAsync(staleEdit, "seller", 0) == PartUpdateResult.Updated &&
      (await part.GetSnapshotAsync()).GetValue<long>("reservedQuantity") == 1,
    "an ordinary listing edit preserves its active reservations");
var winner = reservations[0] ? buyer1 : buyer2;
var winnerSession = reservations[0] ? session1 : session2;
var winnerCart = carts.Document($"{winner}_{partId}");
Check(await orders.CompleteCheckoutAsync(winnerSession, winner, 2400, "pi_test") == null, "a mismatched payment amount is rejected");
await winnerCart.UpdateAsync("updatedAt", Timestamp.FromDateTime(DateTime.UtcNow.AddMinutes(1)));
var completed = await Task.WhenAll(
    orders.CompleteCheckoutAsync(winnerSession, winner, 2500, "pi_test"),
    orders.CompleteCheckoutAsync(winnerSession, winner, 2500, "pi_test"));
Check(completed.All(order => order?.PaymentStatus == DriveHub.Models.PaymentStatus.Paid), "completion retries return the same paid order");
Check((await part.GetSnapshotAsync()).GetValue<long>("reservedQuantity") == 0, "payment clears the reservation counter once");
Check((await orders.GetItemsAsync(winnerSession)).Count == 1, "completion does not duplicate order items");
Check((await winnerCart.GetSnapshotAsync()).Exists, "completion preserves a cart changed after checkout");
await orders.ReleaseCheckoutAsync(winnerSession);
Check((await part.GetSnapshotAsync()).GetValue<long>("quantity") == 0, "expiration cannot restore paid inventory");

await part.UpdateAsync("quantity", 1L);
var secondCart = await cartRepository.GetByBuyerUidAsync(winner);
var expiredSession = $"{prefix}_expired";
Check(await orders.ReserveCheckoutAsync(expiredSession, winner, secondCart), "available stock can be reserved");
await Task.WhenAll(orders.ReleaseCheckoutAsync(expiredSession), orders.ReleaseCheckoutAsync(expiredSession));
Check((await part.GetSnapshotAsync()).GetValue<long>("quantity") == 1, "expiration restores stock exactly once");
Check((await part.GetSnapshotAsync()).GetValue<long>("reservedQuantity") == 0, "expiration clears the reservation counter");

await part.UpdateAsync("priceCents", 2600L);
Check(!await orders.ReserveCheckoutAsync($"{prefix}_stale", winner, secondCart), "a changed listing price cannot be purchased from a stale cart");
await part.UpdateAsync("priceCents", 2500L);
var finalSession = $"{prefix}_final";
Check(await orders.ReserveCheckoutAsync(finalSession, winner, secondCart), "an unchanged cart can reserve stock");
Check(await orders.CompleteCheckoutAsync(finalSession, winner, 2500, "pi_test") != null, "a matching payment completes the order");
Check(!(await winnerCart.GetSnapshotAsync()).Exists, "completion removes unchanged purchased cart lines");

await part.UpdateAsync("quantity", 1L);
var webhookBuyer = $"{prefix}_webhook_buyer";
await carts.Document($"{webhookBuyer}_{partId}").SetAsync(new Dictionary<string, object>
{
    ["buyerUid"] = webhookBuyer, ["partId"] = partId, ["sellerId"] = "seller",
    ["partName"] = "Rare Brake", ["priceCents"] = 2500L, ["quantity"] = 1,
    ["addedAt"] = Timestamp.GetCurrentTimestamp(), ["updatedAt"] = Timestamp.GetCurrentTimestamp()
});
var webhookSession = $"{prefix}_webhook";
Check(await orders.ReserveCheckoutAsync(webhookSession, webhookBuyer, await cartRepository.GetByBuyerUidAsync(webhookBuyer)), "webhook scenario reserves stock");
const string webhookSecret = "whsec_test_only_not_a_real_secret";
var payload = PaidPayload(webhookSession, webhookBuyer, 2500);
var controller = new DriveHub.Controllers.PaymentController(Options.Create(new DriveHub.Models.StripeSettings
{
    SecretKey = "sk_test_dummy", PublishableKey = "pk_test_dummy", WebhookSecret = webhookSecret
}), cartRepository, orders);
controller.ControllerContext = new ControllerContext { HttpContext = WebhookContext(payload, "invalid") };
Check(await controller.Webhook(CancellationToken.None) is BadRequestResult, "an invalid webhook signature is rejected");
Check((await orders.GetAsync(webhookSession))?.PaymentStatus == DriveHub.Models.PaymentStatus.Pending, "invalid webhooks cannot complete orders");
controller.ControllerContext = new ControllerContext { HttpContext = WebhookContext(payload, Sign(payload, webhookSecret)) };
Check(await controller.Webhook(CancellationToken.None) is OkResult, "a signed paid webhook is accepted");
Check((await orders.GetAsync(webhookSession))?.PaymentStatus == DriveHub.Models.PaymentStatus.Paid, "the webhook completes payment without a browser return");
Check(await listingRepository.DeleteForSellerAsync(partId, "seller"), "a listing can be deleted after its reservation is completed");

var legacyPartId = $"{prefix}_legacy_part";
var legacyBuyer = $"{prefix}_legacy_buyer";
var legacySession = $"{prefix}_legacy_session";
await parts.Document(legacyPartId).SetAsync(new Dictionary<string, object>
{
    ["sellerId"] = "legacy_seller", ["name"] = "Legacy part", ["priceCents"] = 100L, ["quantity"] = 2L
});
var legacyOrder = new DriveHub.Models.Order
{
    BuyerId = legacyBuyer, MerchandiseTotalCents = 100, StripeCheckoutSessionId = legacySession
};
await orders.AddAsync(legacyOrder, new List<DriveHub.Models.OrderItem>
{
    new() { PartId = legacyPartId, SellerId = "legacy_seller", PartName = "Legacy part", Quantity = 1, UnitPriceCents = 100 }
});
var legacyPayload = PaidPayload(legacySession, legacyBuyer, 100);
controller.ControllerContext = new ControllerContext { HttpContext = WebhookContext(legacyPayload, Sign(legacyPayload, webhookSecret)) };
Check(await controller.Webhook(CancellationToken.None) is OkResult, "a paid legacy checkout is recovered");
controller.ControllerContext = new ControllerContext { HttpContext = WebhookContext(legacyPayload, Sign(legacyPayload, webhookSecret)) };
Check(await controller.Webhook(CancellationToken.None) is OkResult &&
      (await parts.Document(legacyPartId).GetSnapshotAsync()).GetValue<long>("quantity") == 1 &&
      (await orders.GetAsync(legacyOrder.Id))?.PaymentStatus == DriveHub.Models.PaymentStatus.Paid,
    "legacy payment retries do not duplicate orders or stock adjustments");

var multiSeller = $"{prefix}_multi_seller";
var multiPartId = $"{prefix}_multi_part";
var multiPart = parts.Document(multiPartId);
await multiPart.SetAsync(new Dictionary<string, object>
{
    ["sellerId"] = multiSeller, ["name"] = "Two units", ["manufacturer"] = "Example", ["partNumber"] = "TWO",
    ["category"] = 0, ["condition"] = 0, ["priceCents"] = 100L, ["quantity"] = 2L
});
var multiBuyer1 = $"{prefix}_multi_buyer1";
var multiBuyer2 = $"{prefix}_multi_buyer2";
foreach (var buyer in new[] { multiBuyer1, multiBuyer2 })
{
    await carts.Document($"{buyer}_{multiPartId}").SetAsync(new Dictionary<string, object>
    {
        ["buyerUid"] = buyer, ["partId"] = multiPartId, ["sellerId"] = multiSeller,
        ["partName"] = "Two units", ["priceCents"] = 100L, ["quantity"] = 1,
        ["addedAt"] = Timestamp.GetCurrentTimestamp(), ["updatedAt"] = Timestamp.GetCurrentTimestamp()
    });
}
var multiSession1 = $"{prefix}_multi_session1";
var multiSession2 = $"{prefix}_multi_session2";
Check(await orders.ReserveCheckoutAsync(multiSession1, multiBuyer1, await cartRepository.GetByBuyerUidAsync(multiBuyer1)) &&
      await orders.ReserveCheckoutAsync(multiSession2, multiBuyer2, await cartRepository.GetByBuyerUidAsync(multiBuyer2)),
    "independent checkouts reserve separate units");
Check((await multiPart.GetSnapshotAsync()).GetValue<long>("reservedQuantity") == 2, "multiple reservations are counted together");
Check(await orders.CompleteCheckoutAsync(multiSession1, multiBuyer1, 100, "pi_test") != null &&
      (await multiPart.GetSnapshotAsync()).GetValue<long>("reservedQuantity") == 1,
    "completing one order preserves the other reservation");
Check(!await listingRepository.DeleteForSellerAsync(multiPartId, multiSeller), "another active reservation still prevents deletion");
await orders.ReleaseCheckoutAsync(multiSession2);
Check((await multiPart.GetSnapshotAsync()).GetValue<long>("reservedQuantity") == 0 &&
      (await multiPart.GetSnapshotAsync()).GetValue<long>("quantity") == 1,
    "expiration releases only its own reserved unit");
await listingRepository.DeleteBySellerAsync(multiSeller);
Check(!(await multiPart.GetSnapshotAsync()).Exists, "seller account deletion works after reservations are resolved");

var batch = db.StartBatch();
for (var i = 0; i < 20; i++)
{
    batch.Set(parts.Document($"{prefix}_catalog_{i:D2}"), new Dictionary<string, object>
    {
        ["name"] = $"{prefix} generic {i}", ["sellerId"] = "seller", ["priceCents"] = 100L,
        ["quantity"] = 1L, ["category"] = 0, ["condition"] = 0, ["qualityScore"] = 50
    });
}
batch.Set(parts.Document($"{prefix}_catalog_zz"), new Dictionary<string, object>
{
    ["name"] = $"{prefix} unique target", ["sellerId"] = "seller", ["priceCents"] = 100L,
    ["quantity"] = 1L, ["category"] = 0, ["condition"] = 1, ["qualityScore"] = 90
});
await batch.CommitAsync();
var marketplace = new PartRepository(db);
var found = await marketplace.GetMarketplaceAsync($"{prefix} unique target", null, null, null, null, DriveHub.Models.PartCondition.Used, 2m, 80);
Check(found.Count == 1 && found[0].Name.EndsWith("unique target"), "search and filters consider listings beyond the first page");
var compare = new DriveHub.Controllers.CompareController(marketplace);
var compareResult = await compare.Index(new[] { found[0].Id, found[0].Id, "invalid/id" });
Check(compareResult is Microsoft.AspNetCore.Mvc.ViewResult { Model: List<DriveHub.Models.CarPart> compared } && compared.Count == 1,
    "comparison ignores duplicates and invalid ids");
Console.WriteLine("All isolated Firestore smoke checks passed.");

static void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException($"Failed: {name}");
    Console.WriteLine($"PASS {name}");
}

static DefaultHttpContext WebhookContext(string payload, string signature)
{
    var context = new DefaultHttpContext();
    context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(payload));
    context.Request.Headers["Stripe-Signature"] = signature;
    return context;
}

static string PaidPayload(string sessionId, string buyerId, long totalCents) => JsonSerializer.Serialize(new
{
    id = "evt_test", @object = "event", api_version = "2026-03-25.dahlia",
    type = "checkout.session.completed",
    data = new { @object = new { id = sessionId, @object = "checkout.session", currency = "cad",
        amount_total = totalCents, payment_status = "paid", payment_intent = "pi_test",
        metadata = new Dictionary<string, string> { ["buyer_id"] = buyerId } } }
});

static string Sign(string payload, string webhookSecret)
{
    var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    var signedPayload = $"{timestamp}.{payload}";
    var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(webhookSecret), Encoding.UTF8.GetBytes(signedPayload))).ToLowerInvariant();
    return $"t={timestamp},v1={signature}";
}

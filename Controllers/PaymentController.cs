using DriveHub.Models;
using DriveHub.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Checkout;

namespace DriveHub.Controllers;

[Authorize]
public class PaymentController : Controller
{
    private readonly StripeSettings _settings;
    private readonly StripeClient? _stripe;
    private readonly bool _stripeConfigured;
    private readonly CartRepository _cart;
    private readonly OrderRepository _orders;

    public PaymentController(
        IOptions<StripeSettings> settings,
        CartRepository cart,
        OrderRepository orders)
    {
        _settings = settings.Value;
        _stripeConfigured =
            !string.IsNullOrWhiteSpace(_settings.SecretKey) &&
            !string.IsNullOrWhiteSpace(_settings.PublishableKey) &&
            !string.IsNullOrWhiteSpace(_settings.WebhookSecret);

        if (_stripeConfigured)
            _stripe = new StripeClient(_settings.SecretKey);

        _cart = cart;
        _orders = orders;
    }

    [HttpGet]
    public async Task<IActionResult> Checkout()
    {
        var buyerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(buyerId))
            return Challenge();

        var items = await _cart.GetByBuyerUidAsync(buyerId);
        var subtotal = Subtotal(items);

        return View(new CheckoutPage
        {
            Items = items,
            Subtotal = subtotal,
            Tax = 0,
            Total = subtotal,
            PublishableKey = _settings.PublishableKey,
            StripeConfigured = _stripeConfigured,
            CheckoutMessage = _stripeConfigured
                ? ""
                : "Checkout is temporarily unavailable. Stripe test keys and webhook are not configured."
        });
    }

    [HttpPost("/api/create-checkout-session")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateCheckoutSession()
    {
        if (!_stripeConfigured || _stripe is null)
        {
            return StatusCode(503, new
            {
                error = "Stripe test keys and webhook are not configured."
            });
        }

        var buyerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(buyerId))
            return Unauthorized(new { error = "Sign in to pay for your cart." });

        var items = await _cart.GetByBuyerUidAsync(buyerId);
        if (items.Count == 0)
            return BadRequest(new { error = "Your cart is empty." });
        if (items.Count > 100)
            return BadRequest(new { error = "Your cart contains too many different items." });

        var lineItems = items.Select(item => new SessionLineItemOptions
        {
            Quantity = item.Quantity,
            PriceData = new SessionLineItemPriceDataOptions
            {
                Currency = "cad",
                UnitAmount = ToCents(item.Price),
                ProductData = new SessionLineItemPriceDataProductDataOptions
                {
                    Name = PartName(item.PartName)
                }
            }
        }).ToList();

        var options = new SessionCreateOptions
        {
            UiMode = "form",
            Mode = "payment",
            ExpiresAt = DateTime.UtcNow.AddMinutes(31),
            AllowedPaymentMethodTypes = new List<string> { "card" },
            Metadata = new Dictionary<string, string>
            {
                ["buyer_id"] = buyerId
            },
            BillingAddressCollection = "required",
            PhoneNumberCollection = new SessionPhoneNumberCollectionOptions
            {
                Enabled = false
            },
            AutomaticTax = new SessionAutomaticTaxOptions
            {
                Enabled = false
            },
            SubmitType = "pay",
            IntegrationIdentifier = "custom_embedded_web_0001",
            LineItems = lineItems,
            ReturnUrl = $"{Request.Scheme}://{Request.Host}/Payment/Success?session_id={{CHECKOUT_SESSION_ID}}"
        };

        try
        {
            var session = await _stripe.V1.Checkout.Sessions.CreateAsync(options);
            try
            {
                if (!await _orders.ReserveCheckoutAsync(session.Id, buyerId, items))
                {
                    await _stripe.V1.Checkout.Sessions.ExpireAsync(session.Id);
                    return Conflict(new { error = "Your cart or inventory changed. Review your cart before checking out." });
                }
            }
            catch
            {
                // Never send the client secret for a session without a reservation.
                try { await _stripe.V1.Checkout.Sessions.ExpireAsync(session.Id); }
                catch (StripeException) { }
                throw;
            }
            return Json(new Dictionary<string, string?>
            {
                ["client_secret"] = session.ClientSecret
            });
        }
        catch (StripeException)
        {
            return StatusCode(503, new { error = "Unable to start checkout. Please try again." });
        }
    }

    [HttpGet]
    public async Task<IActionResult> Success(string? session_id)
    {
        if (!_stripeConfigured || _stripe is null)
            return View(new CheckoutSuccessPage());

        var buyerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(buyerId))
            return Challenge();

        if (string.IsNullOrWhiteSpace(session_id))
            return View(new CheckoutSuccessPage());

        Session session;
        try
        {
            session = await _stripe.V1.Checkout.Sessions.GetAsync(session_id);
        }
        catch (StripeException)
        {
            return View(new CheckoutSuccessPage());
        }

        var sessionBuyer = session.Metadata != null &&
            session.Metadata.TryGetValue("buyer_id", out var recordedBuyer)
            ? recordedBuyer
            : null;

        if (!string.Equals(sessionBuyer, buyerId, StringComparison.Ordinal) ||
            session.PaymentStatus != "paid")
        {
            return View(new CheckoutSuccessPage());
        }

        var order = await CompletePaidSessionAsync(session);
        if (order == null)
            return View(new CheckoutSuccessPage { NeedsReview = true });

        return View(new CheckoutSuccessPage
        {
            Paid = true,
            OrderNumber = order.OrderNumber
        });
    }

    [AllowAnonymous]
    [HttpPost("/api/stripe/webhook")]
    public async Task<IActionResult> Webhook(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_settings.WebhookSecret))
            return StatusCode(503);
        string payload;
        using (var reader = new StreamReader(Request.Body))
            payload = await reader.ReadToEndAsync(cancellationToken);
        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(payload, Request.Headers["Stripe-Signature"],
                _settings.WebhookSecret, throwOnApiVersionMismatch: false);
        }
        catch (StripeException)
        {
            return BadRequest();
        }
        if (stripeEvent.Data.Object is not Session session)
            return Ok();
        if (stripeEvent.Type is "checkout.session.expired" or "checkout.session.async_payment_failed")
            await _orders.ReleaseCheckoutAsync(session.Id);
        else if (stripeEvent.Type is "checkout.session.completed" or "checkout.session.async_payment_succeeded")
        {
            if (session.PaymentStatus == "paid" && await CompletePaidSessionAsync(session) == null)
                return StatusCode(500);
        }
        return Ok();
    }

    private async Task<Order?> CompletePaidSessionAsync(Session session)
    {
        if (session.PaymentStatus != "paid" || session.Currency != "cad" || !session.AmountTotal.HasValue ||
            session.Metadata == null || !session.Metadata.TryGetValue("buyer_id", out var buyerId))
            return null;

        var order = await _orders.CompleteCheckoutAsync(session.Id, buyerId, session.AmountTotal.Value, session.PaymentIntentId);
        if (order != null)
            return order;

        // Earlier versions stored orders under generated IDs rather than the
        // Stripe session ID. Do not recreate them or use a buyer's current cart.
        var legacy = await _orders.GetByCheckoutSessionAsync(session.Id);
        if (legacy == null || legacy.Id == session.Id || legacy.BuyerId != buyerId ||
            legacy.MerchandiseTotalCents != session.AmountTotal.Value ||
            legacy.PaymentStatus is not (PaymentStatus.Pending or PaymentStatus.Paid))
            return null;

        foreach (var item in await _orders.GetItemsAsync(legacy.Id))
            await _orders.ApplySaleToStockAsync(item.Id);

        if (legacy.PaymentStatus == PaymentStatus.Pending)
        {
            await _orders.MarkPaidAsync(legacy.Id, session.Id, session.PaymentIntentId);
            legacy.PaymentStatus = PaymentStatus.Paid;
        }
        return legacy;
    }

    private static decimal Subtotal(IReadOnlyList<CartItem> items) =>
        items.Sum(item => item.Price * item.Quantity);

    private static string PartName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "Part" : name;

    private static long ToCents(decimal amount) =>
        (long)decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);
}

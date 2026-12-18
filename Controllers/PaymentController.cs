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
            !string.IsNullOrWhiteSpace(_settings.PublishableKey);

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
                : "Checkout is temporarily unavailable. Stripe test keys are not configured."
        });
    }

    [HttpPost("/api/create-checkout-session")]
    public async Task<IActionResult> CreateCheckoutSession()
    {
        if (!_stripeConfigured || _stripe is null)
        {
            return StatusCode(503, new
            {
                error = "Stripe is not configured. Add Stripe test keys and try again."
            });
        }

        var buyerId = User.GetUserId();
        if (string.IsNullOrWhiteSpace(buyerId))
            return Unauthorized(new { error = "Sign in to pay for your cart." });

        var items = await _cart.GetByBuyerUidAsync(buyerId);
        if (items.Count == 0)
            return BadRequest(new { error = "Your cart is empty." });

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
            return Json(new Dictionary<string, string?>
            {
                ["client_secret"] = session.ClientSecret
            });
        }
        catch (StripeException ex)
        {
            return StatusCode(500, new { error = ex.Message });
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

        var existing = await _orders.GetByCheckoutSessionAsync(session.Id);
        if (existing != null)
        {
            if (existing.PaymentStatus != PaymentStatus.Paid)
                await _orders.MarkPaidAsync(existing.Id, session.Id, session.PaymentIntentId);

            await ApplyStockAsync(existing.Id);

            return View(new CheckoutSuccessPage
            {
                Paid = true,
                OrderNumber = existing.OrderNumber
            });
        }

        var items = await _cart.GetByBuyerUidAsync(buyerId);
        if (items.Count == 0)
            return View(new CheckoutSuccessPage());

        var orderItems = items.Select(item => new OrderItem
        {
            PartId = item.PartId,
            SellerId = item.SellerId,
            PartName = PartName(item.PartName),
            Quantity = item.Quantity,
            UnitPriceCents = ToCents(item.Price)
        }).ToList();

        var subtotalCents = orderItems.Sum(item => item.UnitPriceCents * item.Quantity);

        var order = new Order
        {
            BuyerId = buyerId,
            MerchandiseTotalCents = subtotalCents,
            Currency = "cad",
            PaymentProvider = PaymentProvider.Stripe,
            PaymentStatus = PaymentStatus.Pending,
            CheckoutMode = CheckoutMode.StripeTest,
            StripeCheckoutSessionId = session.Id
        };

        var orderId = await _orders.AddAsync(order, orderItems);

        await ApplyStockAsync(orderId);

        await _cart.ClearAsync(buyerId);
        await _orders.MarkPaidAsync(orderId, session.Id, session.PaymentIntentId);

        return View(new CheckoutSuccessPage
        {
            Paid = true,
            OrderNumber = order.OrderNumber
        });
    }

    private async Task ApplyStockAsync(string orderId)
    {
        var items = await _orders.GetItemsAsync(orderId);

        foreach (var item in items)
            await _orders.ApplySaleToStockAsync(item.Id);
    }

    private static decimal Subtotal(IReadOnlyList<CartItem> items) =>
        items.Sum(item => item.Price * item.Quantity);

    private static string PartName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "Part" : name;

    private static long ToCents(decimal amount) =>
        (long)decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero);
}

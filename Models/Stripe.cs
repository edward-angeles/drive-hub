namespace DriveHub.Models;

public class StripeSettings
{
    public string PublishableKey { get; set; } = "";
    public string SecretKey { get; set; } = "";
    public string WebhookSecret { get; set; } = "";
}

public class CheckoutPage
{
    public List<CartItem> Items { get; set; } = [];

    public decimal Subtotal { get; set; }

    public decimal Tax { get; set; }

    public decimal Total { get; set; }

    public string PublishableKey { get; set; } = "";

    public bool StripeConfigured { get; set; }

    public string CheckoutMessage { get; set; } = "";
}

public class CheckoutSuccessPage
{
    public bool Paid { get; set; }
    public bool NeedsReview { get; set; }

    public string OrderNumber { get; set; } = "";
}

# Stripe integration

Embedded Checkout form for one-time part purchases. Remaining setup lives in this file.

## Values to Replace

Line items are built from the signed-in buyer's cart, so there is no `price_...` placeholder. `return_url` points at the payment success page.

**Files:**

- [Controllers/PaymentController.cs](Controllers/PaymentController.cs)

| Field | Current Value | What to Set |
|-------|--------------|-------------|
| mode | payment | Keep `"payment"` for one-time parts. Use `"subscription"` only if you add a recurring product. `payment_method_collection` (`always`) is sent only when mode is `subscription`. |
| return_url | `{origin}/Payment/Success?session_id={CHECKOUT_SESSION_ID}` | The confirmation page. Keep the `{CHECKOUT_SESSION_ID}` token. |
| line_items | Cart lines in CAD | Prices come from each cart item. The charged amount is the cart subtotal. |

## Configured Parameters

These parameters were configured in Checkout Studio and are already set.

**Files containing these parameters:**

- [Controllers/PaymentController.cs](Controllers/PaymentController.cs)

| Parameter | Value |
|-----------|-------|
| ui_mode | form |
| billing_address_collection | required |
| phone_number_collection | `{ "enabled": false }` |
| automatic_tax | `{ "enabled": true }` |
| submit_type | pay |
| integration_identifier | custom_embedded_web_0001 |

`saved_payment_method_options` is not sent. Checkout Studio had asked to save the card, and Stripe then requires a Customer. DriveHub does not save payment details, so the session is a guest payment: no Customer, and no checkbox to store the card.

`name_collection` is not set. It is not part of the current Checkout Studio configuration.

## Setup and next steps

### Environment

Keys are read from [appsettings.json](appsettings.json) under `Stripe`, matching [Models/Stripe.cs](Models/Stripe.cs):

- `Stripe:PublishableKey` — browser publishable key
- `Stripe:SecretKey` — server secret key

This app does not use a `.env` file or Vite, so do not rename these to `VITE_` or `STRIPE_SECRET_KEY` unless the code is changed to match. `Stripe.net` is referenced from [DriveHub.csproj](DriveHub.csproj). Stripe.js loads from `https://js.stripe.com/dahlia/stripe.js` on the checkout page only.

### Project structure

- [Controllers/PaymentController.cs](Controllers/PaymentController.cs) — loads the cart for `GET /Payment/Checkout` and creates the session at `POST /api/create-checkout-session`
- [Views/Payment/Checkout.cshtml](Views/Payment/Checkout.cshtml) — order summary, then the embedded form in `#checkout-form`
- [Models/Stripe.cs](Models/Stripe.cs) — `StripeSettings` and `CheckoutPage`
- [Program.cs](Program.cs) — binds the `Stripe` configuration section
- [Views/Shared/_Layout.cshtml](Views/Shared/_Layout.cshtml) — optional `Head` section for Stripe.js

### How it works

1. A signed-in buyer opens `/Payment/Checkout`.
2. The page lists that buyer's cart at the top: each part, quantity, line amount, and the subtotal. There is no tax line, shipping line, or extra button.
3. The browser asks `/api/create-checkout-session` for a `client_secret`.
4. The server sends the same cart lines, in CAD, and returns the client secret. The amount charged is the cart subtotal.
5. Stripe's embedded form mounts under the summary. The billing address is collected in that form. The form's own pay button confirms the payment.
6. A declined card stays on this page. `insufficient_funds` shows "insufficient funds". Other card declines show "card was denied".
7. After a successful payment, Stripe sends the customer to `/Payment/Success?session_id={CHECKOUT_SESSION_ID}`.

### Stripe Tax

`automatic_tax` stays enabled because that is the Checkout Studio setting. The checkout summary and the order total do not add a separate tax line. Stripe Tax does not add an amount until this account has a head office address and an active registration.

### Orders

`GET /Payment/Success` checks the Checkout Session. When `payment_status` is `paid` and the session `buyer_id` matches the signed-in buyer, it creates one order, stores the session id, marks it paid, reduces each part's stock, and clears the cart. Refreshing the page finds the existing session id and does not create a second order or reduce stock again. The order number is a 9-digit number.

### Testing

Use test-mode keys and [test cards](https://docs.stripe.com/testing#cards):

| Scenario | Card number |
|----------|-------------|
| Payment succeeds | 4242424242424242 |
| Authentication required | 4000002500003155 |
| Card denied | 4000000000000002 |
| Insufficient funds | 4000000000009995 |

Use any future expiry, any CVC, and any postal code. The cart must contain at least one part, and you must be signed in.

### Next steps

- Confirm a test payment from a cart with one or more parts. The success page shows the order number and links to the buyer's orders.
- A denied card stays on checkout and does not change stock. `4000000000009995` shows "insufficient funds". `4000000000000002` shows "card was denied".
- If Stripe returns an error that automatic tax is not activated, set the head office address in the Stripe Dashboard.

### Resources

- https://support.stripe.com
- https://docs.stripe.com/mcp
- https://docs.stripe.com/checkout/form/quickstart
- https://docs.stripe.com/testing

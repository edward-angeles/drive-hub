# Stripe test checkout

Checkout uses Stripe test keys and a signed webhook. Shipping and refunds are not implemented.

## Configuration

Set these with .NET user secrets, never in source control:

```powershell
dotnet user-secrets set "Stripe:PublishableKey" "<test publishable key>"
dotnet user-secrets set "Stripe:SecretKey" "<test secret key>"
dotnet user-secrets set "Stripe:WebhookSecret" "<webhook signing secret>"
```

Configure the Stripe test-mode webhook to deliver `checkout.session.completed`,
`checkout.session.async_payment_succeeded`, `checkout.session.async_payment_failed`,
and `checkout.session.expired` to
`/api/stripe/webhook` at the publicly accessible application origin. For local
development, use the Stripe CLI to forward these events to
`http://localhost:5109/api/stripe/webhook` and use the CLI listener's signing
secret. Stripe must be able to deliver events while the application is running;
for anything beyond a demo, the endpoint needs a reliably available deployment.
Checkout is disabled until the keys and webhook signing secret are configured.

## Behavior

The app creates a Stripe session, then atomically validates the cart and reserves
stock before exposing the session to the buyer. A session expires after about
31 minutes. A verified payment event marks its existing order paid and clears
only cart lines that have not changed. A verified expiration event releases
reserved stock. The browser's success page is an additional idempotent recovery
path, not the sole payment confirmation mechanism. Only card payments are offered.

Run the app in the Development environment to load user secrets. Test with a
separate Firestore project or emulator and Stripe test-mode credentials. Do not
use real payment keys for this student project.

## Isolated regression checks

With a local Firestore emulator running, execute:

```powershell
$env:FIRESTORE_EMULATOR_HOST = "127.0.0.1:8089"
dotnet run --project tests/DriveHub.Smoke/DriveHub.Smoke.csproj
```

The smoke project explicitly requires an emulator and exercises search,
concurrent reservation, repeat payment completion, and reservation expiration.
These checks do not replace an end-to-end Stripe test with a working webhook.

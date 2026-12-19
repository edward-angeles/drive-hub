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

## Running locally

On the development machine used for this audit, the Stripe CLI is installed
and the test keys and listener signing secret are saved in .NET user secrets.
Those machine-local settings are not included in the repository. The app and
listener must both be running for checkout; the listener is not automatically
started after a restart.

To start a listener, install the Stripe CLI if needed and run `stripe login`
for the same Stripe account as the test keys. In a separate terminal, run:

```powershell
stripe listen --events checkout.session.completed,checkout.session.async_payment_succeeded,checkout.session.async_payment_failed,checkout.session.expired --forward-to http://localhost:5109/api/stripe/webhook
```

Save the signing secret displayed by that listener as `Stripe:WebhookSecret`
using the command above, then restart the app so it loads the setting. If the
listener's signing secret changes, update the user secret and restart the app.
Keep the listener running while testing. Run the app with its `http` launch
profile in Development; adjust the forwarding URL if the app uses another port.

Stripe's test card `4242 4242 4242 4242`, a future expiry and any three-digit
CVC simulate a successful payment without charging real money. Test orders
still change the connected Firestore data, so use a separate test project or
emulator.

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

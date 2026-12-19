# Bug-fix audit

This document records the student-project fixes built on team `main` after the
map update. Shipping and refunds are intentionally out of scope.

## Resolved findings

| Area | Finding | Resolution |
| --- | --- | --- |
| Checkout | A paid session used the buyer's current cart, which could have changed or become empty. | Create an immutable order snapshot before exposing the Stripe session; clear only unchanged cart lines after payment. |
| Checkout | Simultaneous success requests could create duplicate orders or adjust stock twice. | Use the Stripe session ID as the order ID and complete payment transactionally and idempotently. |
| Checkout | Closing the browser before returning could leave a paid session without a completed order. | Process signed Stripe webhook events; retain the success page as a recovery path. |
| Inventory | Multiple buyers could purchase the same last unit, and expired carts left no safe stock-release path. | Reserve stock in a transaction before returning the client secret; release it once on a verified expiration or asynchronous failure. |
| Inventory | A stale seller edit could restore units reserved during checkout. | Reject edits if the available stock changed after the form was opened. |
| Inventory | A seller could delete a listing or account while its listing was reserved. | Track active reservations and prevent deletion until they finish or expire; preserve that counter across listing edits. |
| Existing orders | Orders created before this change used different document IDs and could not be found by the new completion path. | Recover matching legacy orders by Stripe session, buyer and amount without creating another order; stock adjustments remain idempotent. |
| Authentication | A clean checkout omitted the ignored Firebase browser module, and password reset lacked an exported Firebase function. | Include the configuration-free client module in source control and export the reset function. |
| Navigation | Signing in from a part discarded its return URL. | Preserve local return URLs through login and registration; reject non-local redirect destinations. |
| Marketplace | Search and stock filtering happened after the first 15 documents, hiding matches and preventing further browsing. | Apply filters before pagination and provide next/previous navigation. |
| Marketplace | Condition, maximum price and minimum quality filters were advertised but absent. | Add the filters to the marketplace form. |
| Compare | The comparison page was a placeholder. | Allow selection and side-by-side comparison of up to three listings. |
| Map | The map searched an address but did not show the listing's area. | Let sellers optionally provide a broad location and display it as an approximate area; older listings need no location. |

## Final audit performed

- `dotnet build DriveHub.csproj`: passed with zero warnings and errors.
- `dotnet run --project tests/DriveHub.Smoke/DriveHub.Smoke.csproj` against an
  isolated Firestore emulator: all 36 checks passed. These cover concurrent
  reservations, stale edits, deletion, payment retries, expiry, legacy orders,
  webhook signature handling, marketplace filtering and comparison lookup.
- Browser checks: marketplace filter values, compare selection, details map,
  empty-address validation, local login return URL and Firebase reset export.
  The map's seller and searched areas were also checked using a mocked geocoder.
- The live Firebase project was read for page rendering; the regression checks
  wrote only to the local emulator. No Stripe test payment was created.
- After the initial audit, the Stripe CLI and listener signing secret were set
  up locally using the existing test keys. The local webhook endpoint returned
  HTTP 400 for an intentionally invalid signature. No genuine Stripe event or
  end-to-end payment was tested during that setup.

## Still required before declaring end-to-end verification complete

- Keep the Stripe webhook reachable as described in
  [Stripe setup](./STRIPE_INTEGRATION_TODO.md); each machine or deployment needs
  its own configuration. Run a real **test-mode** payment, browser-abandonment
  and expiration flow with the listener.
- Verify sign-in, registration, password reset, seller listing edits, and the
  signed-in compare flow using authorized test accounts. These were not tested
  end to end in the audit.
- Previously duplicated or mismatched orders are not automatically repaired;
  review such existing records manually. The legacy recovery path deliberately
  refuses a buyer or amount mismatch.
- Marketplace substring search currently reads the catalog before filtering and
  paginating. This is suitable for the current student-project catalog, but
  Firestore read costs grow with the number of listings.
- Reservations depend on webhook delivery. An unavailable endpoint can leave
  stock reserved until Stripe retries the event; reliable hosting is required
  beyond a local demonstration.

# ZeroCoolVenue — Curated Vendor Marketplace Requirements Brief (Stage 1)

- **Status**: `Approved`
- **Feature**: Venue-Curated Vendor Add-Ons ("Marketplace")
- **Reference Website**: `https://oasisgrandhall.com/` *(existing storefront routes keep 100% visual parity; new vendor marketplace routes have no Oasis reference counterpart and are verified via deterministic CSS checks ZC1001–ZC1005 + bUnit)*
- **Starting Slice**: `slice-75.md` *(following `slice-74.md` `Done`)*

---

## 1. Core Goal & Boundaries

- **Venue-Curated Add-On Catalog**: Each venue owner invites and approves outside service providers (caterers, bartenders/alcohol service, security, decorators, rentals/chair treatments, retail/sellers, other). Customers add approved offerings as line items to their package booking in **one payment to the venue**.
- **Not an Open Marketplace**:
  - No public vendor directory, no cross-venue vendor discovery, no vendor self-registration, no public reviews/ratings.
  - A vendor appears on a venue's public site **only** after that venue invites and approves them (and approves/shows the offering).
- **Money Flow (Venue is Merchant of Record)**:
  - The venue collects 100% of package + add-on funds in one Stripe Checkout charge through its existing Stripe configuration (`StripeApiKeys` / `StripeConnect` / `Stub`) and settles with vendors offline.
  - ZeroCoolVenue collects only its SaaS fee. No split payouts, no vendor Stripe Connect onboarding/KYC, no commission, no 1099 handling in this phase.

---

## 2. Inspect-First Architecture Decisions (Approved)

1. **Vendor Identity & Multi-Venue Scoping**:
   - Add `AppRoles.Vendor` (`"Vendor"`) and `AppPolicies.RequireVendor` (`VendorAccessAuthorizationHandler`).
   - Vendor `ApplicationUser` records have `TenantId = null` (avoiding global `RequireUniqueEmail` conflicts when one vendor is invited to multiple venues over time), linked 1:1 to a platform-level `VendorAccount` (nullable `UserId` for venue-managed-on-behalf profiles without login) and per-venue `VenueVendor : ITenantEntity` records holding independent approval state (`Invited → PendingSetup → Approved → Suspended / Removed`).
   - Because `Vendor` users have `TenantId = null` and are not `Administrator`, `SameTenantAuthorizationHandler` automatically blocks them from `RequireAdministrator`, `RequireVenueAdmin`, `RequireVenueCustomer`, and `RequireTenantAccess`.
   - `AuthService.LoginAsync` permits `Vendor` login on a venue host only when a non-removed `VenueVendor` exists for the resolved `TenantId`.
2. **Checkout Amount with Add-Ons (Approved)**:
   - Venues with no approved vendors or checkouts with zero add-ons behave **100% identically to today** (flat deposit checkout).
   - Checkouts with add-ons charge **full package price + sum of add-on leg totals** in one itemized Stripe Checkout session (falling back to deposit + add-ons if the package has no fixed `PriceCents`).
   - `ReservationVendorLeg : ITenantEntity` stores immutable price/input snapshots and independent `LegStatus` (`PendingVendorConfirmation`, `Confirmed`, `Declined`, `Expired`, `Cancelled`), decoupled from `EventReservation.Status` and `Payment.Status`.
3. **Refunds & Per-Guest Final-Count Adjustments (Approved)**:
   - Extend `IPaymentProvider` with `CreateRefundAsync` (`POST /v1/refunds` with `Idempotency-Key` for Stripe; deterministic stub for `StubPaymentProvider`).
   - Downward per-guest final-count adjustments issue a partial Stripe refund (when already paid) or reduce remaining balance.
   - Upward per-guest final-count adjustments record a `BalanceAdjustment` ledger entry + increase `EventReservation.TotalContractCents` and generate a Stripe Checkout delta payment link (because existing Stripe Checkout sessions do not store off-session payment mandates).
4. **Private Compliance Document Storage**:
   - Public vendor photos reuse existing media storage (`IGalleryMediaService`).
   - Compliance documents (COI PDFs, liquor liability, bartender licenses) are stored outside `wwwroot` (private storage path), validated for PDF/PNG/JPEG magic bytes, and served only through an authorized download endpoint (`VenueAdmin` or owning `Vendor` on the same tenant).
5. **Schema Migrations & Localization**:
   - Follow the existing additive, idempotent `Npgsql*SchemaStatements` pattern in `DatabaseInitializer.cs` (zero EF migrations in repo; safe on existing venues and reservations with 0 legs).
   - Extend existing `ContentTranslation` (`LocalizableEntityTypes.VenueVendor`, `LocalizableEntityTypes.VendorOffering`) cleanly with English fallback during Slices 76–78.

---

## 3. Configurable Policy Defaults (Must Remain Behind Policy/Config Seams)

1. **Partial-Failure Policy** (`VendorMarketplacePolicyOptions.PartialFailurePolicy`):
   - Default: `VenueConfirmedVendorLegsPending` — package confirms at checkout; vendor legs pend confirmation for `VendorConfirmationHoldHours` (default `48`). Decline or expiry refunds that leg in full via the venue's Stripe flow, notifies customer & venue, allows venue to offer a substitute vendor, and flags the booking `NonCompliant` if the failed leg satisfied a hard requirement.
2. **Credential Model** (`VendorMarketplacePolicyOptions.CredentialPolicyMode`):
   - Default: `CompanyAndNamedIndividual` — COI and liquor liability attach to the vendor business (`VenueVendor`); bartender licenses attach to named individuals (`VendorRosterPerson`). A bartending leg confirms only if at least one rostered individual with a license valid on the event date is assigned, or a logged venue waiver exists. Venue verifies documents (never auto-verified/OCR).
3. **Per-Leg Cancellation Policy** (`VendorMarketplacePolicyOptions.DefaultCancellationPolicy`):
   - Default seed template (per venue, shown before payment): >30 days before event = 100% refund; 14–30 days = 50% refund; <14 days = 0% refund. Vendor-initiated decline/cancellation always refunds 100% regardless of window.
4. **Oklahoma Alcohol Legal-Copy Guardrail**:
   - Oklahoma Marissa Murrow Act (effective July 1, 2026) ABLE Event Bartender License & venue security rules are encoded strictly as configurable seed templates and document tracking. UI copy must clearly state the software tracks venue rules/documents and does **not** certify legal or insurance compliance (flagged for attorney/insurance review before launch).

---

## 4. Vertical-Slice Roadmap (`slice-75` – `slice-82`)

| Slice | Type | Risk | Capability |
| :--- | :--- | :--- | :--- |
| `slice-75.md` | `Logic` | `High` | Data model, EF config + tenant filters, idempotent PostgreSQL DDL, `Vendor` role/policy seam, configurable policy seams |
| `slice-76.md` | `UI` | `High` | Vendor invitations, accounts, profile setup, venue approval/suspend/remove, venue-on-behalf editing, `/vendor` portal shell, `VenueVendor` localization |
| `slice-77.md` | `UI` | `Low` | Vendor offerings CRUD (flat/per-hour/per-guest+min/quantity, lead time, capacity), venue visibility control, `VendorOffering` localization |
| `slice-78.md` | `UI` | `High` | Public approved add-on catalog & itemized Stripe checkout line items (multiples incl. multiple caterers, price snapshots, pending legs) |
| `slice-79.md` | `UI` | `High` | Request-to-book notifications, idempotent accept/decline (portal + signed email link), `IPaymentProvider.CreateRefundAsync`, 48h expiry job, substitute vendor & non-compliant flag |
| `slice-80.md` | `UI` | `High` | Data-driven per-venue requirements rules engine, seed alcohol template, hard-block vs deadline, quantity formulas, re-evaluation, logged waivers & acknowledgments |
| `slice-81.md` | `UI` | `High` | Private compliance document uploads, expiry-vs-event-date validation, venue verification checklist, named-individual bartender licenses, T-45/30/14/7 reminders, incomplete-requirements view |
| `slice-82.md` | `UI` | `High` | Per-guest final-count deadline & recalculation (refund / balance delta checkout), settlement ledger (paid marking, printable/CSV export), event-day vendor roster |

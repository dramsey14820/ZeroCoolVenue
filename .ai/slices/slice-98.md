# Slice 98: Public Tour Guided Self-Registration, Payment Login Gate & Anonymous Package Modeler (UI)

- **Type**: `UI`
- **Status**: `Done`
- **Risk**: `High` (adds `SavedPackageModel` entity, `IPackageModelerService`, `/api/portal/package-models`, `/api/tours/register-and-book`, and public-to-authenticated registration/login handoffs)
- **Owner / Stage**: Stage 2 (Gemini High) -> Stage 3 Red (`qwen2.5-coder:7b`, `8192`) -> Stage 4 Green (Gemini High in chat) -> Stage 5 (`verify-slice.ps1` build, tests, CSS checks `ZC1001`-`ZC1005`) -> Stage 6 (`qwen3:8b` `16384` -> Gemini High Pass-2 Security Audit)

---

## 1. Scope & Target Files

### In Scope
1. **Public Tour Guided Self-Registration (`/book-a-tour`)**:
   - When an authenticated visitor opens `/book-a-tour`, pre-fill their name/email if empty and allow direct booking (linked to their `CustomerUserId`), showing a portal link on confirmation.
   - When an unauthenticated visitor submits a tour request on `/book-a-tour`, display a guided self-registration card (`TourGuidedRegistrationPanel`) summarizing their chosen date/slot and routing them to `/register?ReturnUrl=...&fullName=...&email=...` (or `/login?ReturnUrl=...&email=...`) with their chosen tour date, slot, event type, preferred date, guest count, and phone preserved in `ReturnUrl`.
   - Enhance `Register.razor` and `Login.razor` to accept optional `fullName` / `email` query pre-fill parameters so returning visitors only need to enter a password.
   - Add atomic API endpoint `POST /api/tours/register-and-book` (validates slot availability first, registers `VenueCustomer` via `IAuthService`, and books the tour linked to the new `CustomerUserId`).
   - Preserve 100% backward compatibility with existing anonymous `POST /api/tours/book` tests and legacy `BookTourUiTests`.
2. **Payment Login Gate Hardening (`/payment`, `/pay-retainer`, `/api/payments/checkout`)**:
   - Verify and maintain strict `AppPolicies.RequireTenantAccess` on `/payment`, `/pay-retainer`, and `POST /api/payments/checkout`.
   - Add `AuthNavigationHelper.BuildRegisterUrl(...)` and a secondary **Create Account** link (`data-testid="signin-required-register"`) to `SignInRequired.razor` (keeping `Sign In` as the primary first `a.btn-luxury` link).
   - Support `/payment?modelId={Guid}` on `PaymentPage` to pre-fill event date, event type, package, guest count, duration, alcohol toggle, and vendor add-ons from an authenticated user's saved package model.
3. **Anonymous Event Package Modeler (`/package-builder`) + Register-to-Save to `/portal`**:
   - New `SavedPackageModel : ITenantEntity` (`saved_package_models` table in `AppDbContext` and idempotent `NpgsqlSavedPackageModelsSchemaStatements` in `DatabaseInitializer`).
   - New `IPackageModelerService`, `PackageModelerService`, `PackageModelerEndpoints` (`/api/portal/package-models`, authorized with `AppPolicies.RequireTenantAccess`, strictly scoped to `CustomerUserId == CurrentUser.UserId` and active `TenantId`; server-side authoritative price calculation via `VendorOfferingPricingCalculator`).
   - New public `/package-builder` (`PackageBuilder.razor` + `.razor.cs` + `.razor.css`) accessible without login: interactive selection of event date, event type, guest count, duration hours, alcohol service toggle, venue space, base event package, and approved vendor add-ons with live itemized estimate.
   - Clicking **Save Package Estimate** while anonymous opens a guided self-registration panel encoding the modeled configuration in `ReturnUrl` via `PackageModelQueryCodec` and directing to `/register` or `/login`; once signed in, restores every selection and persists to `saved_package_models`.
   - Add **Build & Estimate Your Package** CTA on `/weddings-events` (`PricingPackagesAndTerms.razor`) and **My Saved Package Estimates** panel (`SavedPackagesPanel.razor`) inside `/portal` (`CustomerPortal.razor`) with load, proceed-to-payment, and delete actions.

### Out of Scope
- Public venue self-registration (`/register-venue`, Slice 99).
- Open vendor marketplace self-registration or availability calendar (Slices 100–103).
- Web MFA (Slices 104–105).

### Target Files
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/AuthNavigationHelper.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/SignInRequired.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Register.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Auth/Login.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/TourModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/TourGuidedRegistrationPanel.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/TourGuidedRegistrationPanel.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/BookTour.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Tours/BookTour.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/PackageModeler/PackageModelerModels.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/PackageModeler/PackageModelQueryCodec.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/PackageModeler/PackageBuilder.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/PackageModeler/PackageBuilder.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/PackageModeler/PackageBuilder.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/PackageModeler/SavedPackagesPanel.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/PackageModeler/SavedPackagesPanel.razor.css`
- `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor.cs`
- `src/ZeroCoolVenue.Shared.UI/Features/Portal/CustomerPortal.razor`
- `src/ZeroCoolVenue.Shared.UI/Features/Storefront/Pricing/PricingPackagesAndTerms.razor`
- `src/ZeroCoolVenue.Shared.UI/_Imports.razor`
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/Entities/SavedPackageModel.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/AppDbContext.cs`
- `src/ZeroCoolVenue.Web/Infrastructure/Persistence/DatabaseInitializer.cs`
- `src/ZeroCoolVenue.Web/Features/Tours/TourBookingService.cs`
- `src/ZeroCoolVenue.Web/Features/Tours/TourEndpoints.cs`
- `src/ZeroCoolVenue.Web/Features/PackageModeler/PackageModelerService.cs`
- `src/ZeroCoolVenue.Web/Features/PackageModeler/PackageModelerEndpoints.cs`
- `src/ZeroCoolVenue.Web/Program.cs`
- `tests/ZeroCoolVenue.Tests/Features/PackageModeler/Slice98PackageModelerAndTourRegistrationTests.cs`
- `tests/ZeroCoolVenue.Tests/Features/PackageModeler/Slice98UiTests.cs`

---

## 2. Contracts & Data Schema

### Entity: `SavedPackageModel : ITenantEntity` (`saved_package_models`)
- `Id` (`Guid`), `TenantId` (`Guid`, FK `tenants`), `CustomerUserId` (`Guid`, FK `users`)
- `Name` (`varchar(150)`), `EventDate` (`date?`), `EventType` (`varchar(80)?`)
- `GuestCount` (`int`), `EventDurationHours` (`numeric(5,2)`), `IncludesAlcoholService` (`bool`)
- `SpaceId` (`Guid?`), `SpaceName` (`varchar(150)?`)
- `PackageId` (`Guid?`), `PackageName` (`varchar(150)?`), `PackagePriceCents` (`int`)
- `SelectedAddOnsJson` (`jsonb` / `text`, default `'[]'`), `AddOnsTotalCents` (`int`), `EstimatedTotalCents` (`int`)
- `Notes` (`varchar(1000)?`), `CreatedAtUtc`, `UpdatedAtUtc`
- Index: `(tenant_id, customer_user_id, updated_at_utc DESC)`

### Endpoints
- `POST /api/tours/register-and-book` (AllowAnonymous): validates slot, registers `VenueCustomer`, books tour linked to new `CustomerUserId`, returns `201 Created` (`TourBookingResponse`) or `400`/`409`.
- `GET /api/portal/package-models` (`RequireTenantAccess`): lists current user's saved models for active tenant.
- `GET /api/portal/package-models/{id:guid}` (`RequireTenantAccess`): gets one owned model (`404` if not owned or cross-tenant).
- `POST /api/portal/package-models` (`RequireTenantAccess`): validates tenant space/package/vendor offerings, computes totals server-side, persists model (`201 Created`).
- `DELETE /api/portal/package-models/{id:guid}` (`RequireTenantAccess`): deletes owned model (`204 No Content` / `404`).

---

## 3. Behavior (Gherkin Acceptance Criteria)

```gherkin
Feature: Guided Tour Self-Registration, Payment Login Gate, and Anonymous Package Modeler

  Scenario: Unauthenticated visitor on Book a Tour is guided to self-register or sign in while preserving slot selection
    Given an unauthenticated visitor on "/book-a-tour" selects an available date and tour slot and fills out their details
    When they submit the tour reservation form
    Then the tour is not booked anonymously
    And a guided self-registration panel displays their selected visit summary with pre-filled "/register" and "/login" links preserving their tour selection

  Scenario: Register-and-book API atomically creates a VenueCustomer account and links the booked tour
    Given an available private tour slot on an active venue
    When a guest posts valid registration and tour details to "/api/tours/register-and-book"
    Then the response is 201 Created and sets an authenticated customer session
    And the created TourBooking and Lead are linked to the new CustomerUserId and visible in "/api/portal/overview"

  Scenario: Payment page and checkout endpoint require authentication and offer one-click registration
    Given an anonymous user navigates to "/payment" or posts to "/api/payments/checkout"
    Then "/payment" renders SignInRequired with both Sign In and Create Account links preserving ReturnUrl
    And "/api/payments/checkout" returns 401 Unauthorized

  Scenario: Anonymous user can model packages and vendor add-ons live and is guided to register when saving
    Given an unauthenticated visitor opens "/package-builder"
    When they select a venue space, an event package, guest count, and approved vendor add-ons
    Then the live estimate summary calculates the package and vendor add-on subtotal without requiring login
    And clicking "Save Package Estimate" opens the guided self-registration panel with ReturnUrl encoding their modeled selections

  Scenario: Authenticated customer saves, views, loads into payment, and deletes package models with strict tenant and user isolation
    Given an authenticated customer on Tenant A saves a package model via "/api/portal/package-models"
    When they open "/portal" or call "/api/portal/package-models"
    Then their saved model is listed with server-calculated pricing
    And another user on Tenant A or a user on Tenant B receives 404 or 403 when accessing or deleting that model
    And deleting the model removes it cleanly
```

---

## 4. Subtasks

- [x] **Stage 2**: Slice 98 technical mini-spec written (`Type: UI`, `Risk: High`)
- [x] **Stage 3 (Red)**: Generate failing xUnit + bUnit tests via local Ollama (`qwen2.5-coder:7b`, `8192`)
- [x] **Stage 4 (Green)**: Implement persistence, services, endpoints, and pure-CSS Blazor UI components
- [x] **Stage 5 (Verify)**: `dotnet build -c Release -warnaserror`, full `dotnet test` (558/558), deterministic CSS checks (`ZC1001`-`ZC1005`) green
- [x] **Stage 6 (Review)**: Pass-1 local diff review (`qwen3:8b`, `16384`) + Pass-2 Gemini High security audit (hardened `AuthNavigationHelper.BuildAuthUrl` relative path sanitization, `PackageModelerService` role/tenant defense-in-depth, and `Notes` length validation)
- [x] **Post-Commit**: Commit slice and run `.\.ai\update-repo-map.ps1`

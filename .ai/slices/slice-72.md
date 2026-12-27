# Slice 72: Public UI Chrome String Table & Regional Fallback Localizer

- **Type**: `Logic`
- **Status**: `Done`
- **Risk**: `Low` *(reuses existing `ui_string_translations` table from Slice 69; no auth policy, schema, or tenant-boundary changes; adds read-cached public chrome localizer and wires fixed UI strings in public storefront components)*
- **Owner / Stage**: Stage 2 (Gemini Mini-Spec) -> Stages 3–5 (Local Ollama) -> Stage 6 (Two-Tier Review)

---

## 1. Scope & Target Files

### In Scope
- Strongly-typed public UI chrome string keys (`UiStringKeys`), admin/editor DTOs (`UiStringEntryDto`, `UpsertUiStringRequest`), `IUiStringLocalizer` contract, and optional `IServiceProvider` Razor helper (`UiStringServiceProviderExtensions`) in `ZeroCoolVenue.Shared.UI`.
- Complete, idiomatic built-in UI chrome string table (`UiStringDefaults`) covering all 4 initial platform languages — **English (`en-US`)**, **US Spanish (`es-US`)**, **Bengali (`bn`)**, and **Nepali (`ne`)** — strictly for fixed public interface text (navigation aria labels, language switcher labels, account sign-out, footer boilerplate, 404 page, tour booking labels/buttons, availability checker labels/buttons, payment labels/buttons, gallery controls, and pricing availability boilerplate).
- `UiStringLocalizer` service implementing `IUiStringLocalizer`:
  - Async `PreloadAsync(CancellationToken)` loading active `SupportedLanguages` and `UiStringTranslations` via `AsNoTracking()` into a shared `IMemoryCache` snapshot (never blocking async calls inside Razor).
  - Synchronous O(1) lookup (`this[key]`, `Get(key, cultureCode?)`, `Format(key, args)`) walking the regional fallback chain from `LocalizationFallbackResolver.BuildChain` (e.g., `es-HN -> es-US -> en-US`) and checking DB override -> built-in default at each hop, falling back to `en-US` last so a visitor never sees a blank UI label.
  - `GetUiStringsForCultureAsync` and `UpsertUiStringAsync` (with blank-value override clearing and immediate `InvalidateCache()`) ready for Slice 73 platform-admin language management.
- Register `IUiStringLocalizer` in `Program.cs` and call `PreloadAsync` in `LanguageResolutionMiddleware` and `TenantCircuitHandler` so both SSR and InteractiveServer renders have warm DB override snapshots.
- Wire fixed public UI chrome strings (never venue-provided content) into public storefront chrome and interactive pages using optional `IServiceProvider` resolution so `en-US` renders character-identically to today and all existing bUnit tests remain unaffected.
- Unit, SQLite integration, and bUnit tests verifying 4-language completeness (including Bengali and Devanagari Unicode scripts), regional fallback (`es-HN -> es-US -> en-US`), DB override precedence & cache invalidation, and localized public chrome rendering.

### Out of Scope
- Translating the CMS admin/editor interface (`/admin/*`, `/superadmin/*`, `/portal/*`) — remains English per requirements.
- Machine or AI translation of any kind, or auto-translating venue-provided content.
- SuperAdmin language & UI-string management UI (`/superadmin/languages`) — Slice 73.
- Bengali/Devanagari web font loading (`@font-face` / Google Fonts) and Spanish layout polish — Slice 74.

### Target Files
- **Create**:
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`
  - `src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringDefaults.cs`
  - `src/ZeroCoolVenue.Web/Features/Localization/UiStringLocalizer.cs`
  - `tests/ZeroCoolVenue.Tests/Features/Localization/UiStringLocalizerTests.cs`
- **Modify**:
  - `src/ZeroCoolVenue.Web/Program.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/LanguageResolutionMiddleware.cs`
  - `src/ZeroCoolVenue.Web/Infrastructure/Tenancy/TenantCircuitHandler.cs`
  - `src/ZeroCoolVenue.Shared.UI/Layout/SiteHeader.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/SiteFooter.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/MainLayout.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/LanguageSwitcher.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/AccountPanel.razor`
  - `src/ZeroCoolVenue.Shared.UI/Layout/PageNotFound.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Tours/BookTour.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Pipeline/Availability.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Payments/PaymentPage.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/PublicGallery.razor`
  - `src/ZeroCoolVenue.Shared.UI/Features/Storefront/WeddingsEvents.razor`

---

## 2. Data Contracts / Interfaces / Schema

### Required Namespaces & Packages
- `ZeroCoolVenue.Shared.UI.Features.Localization`
- `ZeroCoolVenue.Web.Features.Localization`
- `Microsoft.Extensions.Caching.Memory`
- `Microsoft.EntityFrameworkCore`

### DTOs & Contracts (`src/ZeroCoolVenue.Shared.UI/Features/Localization/UiStringModels.cs`)
```csharp
namespace ZeroCoolVenue.Shared.UI.Features.Localization;

public static class UiStringKeys
{
    // Navigation & Chrome
    public const string NavPrimaryAria = "nav.primary_aria";
    public const string NavAccountMenuAria = "nav.account_menu_aria";
    public const string NavAccount = "nav.account";
    public const string NavToggleMenu = "nav.toggle_menu";
    public const string NavMobileAria = "nav.mobile_aria";
    public const string NavCloseMenu = "nav.close_menu";
    public const string NavMobilePrimaryAria = "nav.mobile_primary_aria";
    public const string LangLabel = "lang.label";
    public const string LangSelectAria = "lang.select_aria";
    public const string LangAvailableAria = "lang.available_aria";
    public const string AccountSignOut = "account.sign_out";

    // Footer
    public const string FooterContactUs = "footer.contact_us";
    public const string FooterAllRightsReserved = "footer.all_rights_reserved";
    public const string FooterOpenInMapsFormat = "footer.open_in_maps";

    // 404 Page Not Found
    public const string NotFoundEyebrow = "notfound.eyebrow";
    public const string NotFoundHeading = "notfound.heading";
    public const string NotFoundMessage = "notfound.message";
    public const string NotFoundReturnHome = "notfound.return_home";
    public const string CommonSignIn = "common.sign_in";

    // Shared Public Form Labels
    public const string FormFullName = "form.full_name";
    public const string FormEmail = "form.email";
    public const string FormPhone = "form.phone";
    public const string FormPhoneOptional = "form.phone_optional";
    public const string FormEventType = "form.event_type";
    public const string FormEventDate = "form.event_date";
    public const string FormPreferredEventDate = "form.preferred_event_date";
    public const string FormPreferredEventDateOptional = "form.preferred_event_date_optional";
    public const string FormGuestCount = "form.guest_count";
    public const string FormNotesOptional = "form.notes_optional";
    public const string FormTellUsAboutEvent = "form.tell_us_about_event";
    public const string FormRequiredNote = "form.required_note";

    // Book a Tour
    public const string TourEyebrow = "tour.eyebrow";
    public const string TourHeroHeading = "tour.hero_heading";
    public const string TourHeroLead = "tour.hero_lead";
    public const string TourConfirmedHeading = "tour.confirmed_heading";
    public const string TourDateLabel = "tour.date_label";
    public const string TourSlotAvailable = "tour.slot_available";
    public const string TourSlotSelected = "tour.slot_selected";
    public const string TourSlotBooked = "tour.slot_booked";
    public const string TourSlotNoticeRequired = "tour.slot_notice_required";
    public const string TourReserveHeading = "tour.reserve_heading";
    public const string TourSubmitBtn = "tour.submit_btn";

    // Availability
    public const string AvailabilityEyebrow = "availability.eyebrow";
    public const string AvailabilityHeading = "availability.heading";
    public const string AvailabilityLead = "availability.lead";
    public const string AvailabilityStepCheck = "availability.step_check";
    public const string AvailabilityTargetDate = "availability.target_date";
    public const string AvailabilityCheckBtn = "availability.check_btn";
    public const string AvailabilityBookTourBtn = "availability.book_tour_btn";
    public const string AvailabilityCreateAccountBtn = "availability.create_account_btn";
    public const string AvailabilityNearbyDates = "availability.nearby_dates";
    public const string AvailabilityStepInquiry = "availability.step_inquiry";
    public const string AvailabilitySendRequestBtn = "availability.send_request_btn";
    public const string AvailabilityInquiryReceived = "availability.inquiry_received";

    // Payment
    public const string PaymentEyebrow = "payment.eyebrow";
    public const string PaymentHeading = "payment.heading";
    public const string PaymentLead = "payment.lead";
    public const string PaymentChoiceEyebrow = "payment.choice_eyebrow";
    public const string PaymentChoiceDeposit = "payment.choice_deposit";
    public const string PaymentChoiceBalance = "payment.choice_balance";
    public const string PaymentDetailsEyebrow = "payment.details_eyebrow";
    public const string PaymentPayToday = "payment.pay_today";
    public const string PaymentSignature = "payment.signature";
    public const string PaymentSummaryEyebrow = "payment.summary_eyebrow";
    public const string PaymentSummaryTitle = "payment.summary_title";
    public const string PaymentPayNowBtn = "payment.pay_now_btn";
    public const string PaymentContinueCheckout = "payment.continue_checkout";

    // Gallery & Pricing Chrome
    public const string GalleryEyebrow = "gallery.eyebrow";
    public const string GalleryPrevPhoto = "gallery.prev_photo";
    public const string GalleryNextPhoto = "gallery.next_photo";
    public const string GalleryEmpty = "gallery.empty";
    public const string GalleryAll = "gallery.all";
    public const string GalleryCheckAvailability = "gallery.check_availability";
    public const string GalleryBookTour = "gallery.book_tour";
    public const string PricingDateAvailability = "pricing.date_availability";
    public const string PricingDateAvailableHeading = "pricing.date_available_heading";
    public const string PricingDateReservedHeading = "pricing.date_reserved_heading";
    public const string PricingReserveDate = "pricing.reserve_date";
    public const string PricingInquireDate = "pricing.inquire_date";
    public const string PricingFindAnotherDate = "pricing.find_another_date";
    public const string PricingNearbyAvailable = "pricing.nearby_available";
}

public sealed record UiStringEntryDto(
    string Key,
    string Category,
    string EnglishDefault,
    string? BuiltInValue,
    string? OverrideValue,
    string EffectiveValue,
    string ResolvedFromCulture);

public sealed record UpsertUiStringRequest(
    string CultureCode,
    string StringKey,
    string? Value);

public interface IUiStringLocalizer
{
    string this[string key] { get; }
    string Get(string key, string? cultureCode = null);
    string Format(string key, params object[] args);
    Task PreloadAsync(CancellationToken cancellationToken = default);
    Task<LocalizationResult<IReadOnlyList<UiStringEntryDto>>> GetUiStringsForCultureAsync(
        string cultureCode,
        CancellationToken cancellationToken = default);
    Task<LocalizationResult<UiStringEntryDto>> UpsertUiStringAsync(
        UpsertUiStringRequest request,
        CancellationToken cancellationToken = default);
    void InvalidateCache();
}
```

### Existing Persistence Entity (from Slice 69 — no DDL changes needed)
- `AppDbContext.UiStringTranslations` (`ui_string_translations`: `Id`, `CultureCode`, `StringKey`, `Value`, `UpdatedAtUtc`, unique index on `(CultureCode, StringKey)`).

---

## 3. Behavioral Acceptance Criteria (Gherkin)

```gherkin
Feature: Public UI Chrome String Table and Regional Fallback Localizer

  Scenario: Built-in UI chrome string table covers all keys in en-US, es-US, bn, and ne
    Given the built-in UiStringDefaults string table
    When every key in UiStringDefaults.AllKeys is inspected across en-US, es-US, bn, and ne
    Then every key returns a non-empty translation in all four languages
    And bn values contain Bengali script characters and ne values contain Devanagari script characters
    And en-US values match the existing storefront English chrome labels exactly

  Scenario: Regional variant resolves overrides via es-HN -> es-US -> en-US fallback chain
    Given active languages en-US, es-US, and es-HN (with ParentCultureCode = es-US)
    And a DB override in ui_string_translations for es-HN on footer.contact_us = "Escríbenos"
    And a DB override for es-US on payment.pay_now_btn = "Pagar Hoy"
    When IUiStringLocalizer resolves strings for es-HN after PreloadAsync
    Then footer.contact_us returns "Escríbenos" (from es-HN DB override)
    And payment.pay_now_btn returns "Pagar Hoy" (inherited from es-US DB override)
    And tour.submit_btn returns the built-in es-US Spanish label (falling back from es-HN to es-US)
    And an unknown language without overrides falls back cleanly to en-US

  Scenario: Upserting and clearing DB overrides updates cache immediately
    Given a preloaded UiStringLocalizer serving built-in es-US strings
    When UpsertUiStringAsync saves a custom override for es-US on footer.contact_us
    Then PreloadAsync and Get return the custom override immediately
    When UpsertUiStringAsync is called with a blank value for es-US on footer.contact_us
    Then the override row is removed and Get reverts to the built-in es-US translation

  Scenario: Public storefront chrome renders localized labels without altering venue content
    Given a venue with en-US, es-US, bn, and ne enabled
    When SiteFooter, LanguageSwitcher, AccountPanel, PageNotFound, and Availability render for es-US, bn, and ne
    Then fixed UI chrome labels render in the active language (Spanish, Bengali, or Nepali)
    And venue-provided fields such as VenueName and FooterDescription render unaltered without auto-translation
    And English-only / unregistered localizer renders produce the exact existing English markup
```

---

## 4. Implementation Subtasks

- [x] **Red**: Generate xUnit + FluentAssertions + NSubstitute + bUnit tests covering all Gherkin scenarios (`qwen2.5-coder:7b`, `num_ctx: 8192`)
- [x] **Green**: Implement `UiStringModels.cs`, `UiStringDefaults.cs`, `UiStringLocalizer.cs`, DI/middleware/circuit preload wiring, and public storefront chrome `.razor` bindings
- [x] **Verify**: Pass `.\.ai\verify-slice.ps1 -SlicePath .ai\slices\slice-72.md -SkipVisual` (build `-warnaserror`, full `dotnet test`, CSS checks ZC1001–ZC1005)
- [x] **Pass-1 Review**: Run local `qwen3:8b` (`Review`) and `gemma4:e4b` (`Review2`) on `git diff --staged`
- [x] **Commit & Repo-Map**: Commit `slice-72` and refresh `.ai/repo-map.md`

using System.Globalization;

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
    public const string PaymentProceedTitle = "payment.proceed_title";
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

public static class UiStringServiceProviderExtensions
{
    public static string LocalizeUi(this IServiceProvider? serviceProvider, string key)
    {
        if (serviceProvider?.GetService(typeof(IUiStringLocalizer)) is IUiStringLocalizer localizer)
        {
            return localizer[key];
        }

        return UiStringDefaults.GetEnglishDefault(key);
    }

    public static string LocalizeUiFormat(this IServiceProvider? serviceProvider, string key, params object[] args)
    {
        if (serviceProvider?.GetService(typeof(IUiStringLocalizer)) is IUiStringLocalizer localizer)
        {
            return localizer.Format(key, args);
        }

        var template = UiStringDefaults.GetEnglishDefault(key);
        return args.Length == 0
            ? template
            : string.Format(CultureInfo.CurrentCulture, template, args);
    }
}

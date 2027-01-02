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

    // Post-Event Review Submission Form & Dead-Link States
    public const string ReviewFormEyebrow = "review.form_eyebrow";
    public const string ReviewFormHeadingFormat = "review.form_heading";
    public const string ReviewFormSubtitle = "review.form_subtitle";
    public const string ReviewFormEventDateLabel = "review.form_event_date";
    public const string ReviewFormPackageLabel = "review.form_package";
    public const string ReviewFormSpaceLabel = "review.form_space";
    public const string ReviewFormRatingLegend = "review.form_rating_legend";
    public const string ReviewFormRatingStarFormat = "review.form_rating_star";
    public const string ReviewFormRatingRequiredError = "review.form_rating_required";
    public const string ReviewFormTextLabel = "review.form_text_label";
    public const string ReviewFormTextPlaceholder = "review.form_text_placeholder";
    public const string ReviewFormTextRequiredError = "review.form_text_required";
    public const string ReviewFormCharactersFormat = "review.form_characters";
    public const string ReviewFormDisplayNameLegend = "review.form_display_name_legend";
    public const string ReviewFormDisplayInitialOptionFormat = "review.form_display_initial_option";
    public const string ReviewFormDisplayFullOptionFormat = "review.form_display_full_option";
    public const string ReviewFormDisplayAnonymousOption = "review.form_display_anonymous_option";
    public const string ReviewFormConsentLabel = "review.form_consent_label";
    public const string ReviewFormConsentRequiredError = "review.form_consent_required";
    public const string ReviewFormSubmitBtn = "review.form_submit_btn";
    public const string ReviewFormSubmittingBtn = "review.form_submitting_btn";
    public const string ReviewFormLoading = "review.form_loading";
    public const string ReviewFormReturnHome = "review.form_return_home";
    public const string ReviewSubmittedHeading = "review.submitted_heading";
    public const string ReviewSubmittedPendingBody = "review.submitted_pending_body";
    public const string ReviewSubmittedPublishedBody = "review.submitted_published_body";
    public const string ReviewStateAlreadySubmittedHeading = "review.state_already_submitted_heading";
    public const string ReviewStateAlreadySubmittedBody = "review.state_already_submitted_body";
    public const string ReviewStateExpiredHeading = "review.state_expired_heading";
    public const string ReviewStateExpiredBody = "review.state_expired_body";
    public const string ReviewStateRevokedHeading = "review.state_revoked_heading";
    public const string ReviewStateRevokedBody = "review.state_revoked_body";
    public const string ReviewStateOptedOutHeading = "review.state_opted_out_heading";
    public const string ReviewStateOptedOutBody = "review.state_opted_out_body";
    public const string ReviewStateInvalidHeading = "review.state_invalid_heading";
    public const string ReviewStateInvalidBody = "review.state_invalid_body";

    // Post-Event Review Emails & Signed Opt-Out Page
    public const string ReviewEmailRequestSubjectFormat = "review.email_request_subject";
    public const string ReviewEmailRequestHeadingFormat = "review.email_request_heading";
    public const string ReviewEmailGreetingFormat = "review.email_greeting";
    public const string ReviewEmailRequestBodyFormat = "review.email_request_body";
    public const string ReviewEmailPackageLineFormat = "review.email_package_line";
    public const string ReviewEmailCtaLabel = "review.email_cta_label";
    public const string ReviewEmailExpiryNoteFormat = "review.email_expiry_note";
    public const string ReviewEmailOptOutIntro = "review.email_optout_intro";
    public const string ReviewEmailOptOutLinkLabel = "review.email_optout_link_label";
    public const string ReviewEmailReminderSubjectFormat = "review.email_reminder_subject";
    public const string ReviewEmailReminderHeadingFormat = "review.email_reminder_heading";
    public const string ReviewEmailReminderBodyFormat = "review.email_reminder_body";
    public const string ReviewEmailReminderFooterNote = "review.email_reminder_footer_note";
    public const string ReviewOptOutEyebrow = "review.optout_eyebrow";
    public const string ReviewOptOutLoading = "review.optout_loading";
    public const string ReviewOptOutConfirmedHeading = "review.optout_confirmed_heading";
    public const string ReviewOptOutConfirmedBodyFormat = "review.optout_confirmed_body";
    public const string ReviewOptOutAlreadyHeading = "review.optout_already_heading";
    public const string ReviewOptOutAlreadyBodyFormat = "review.optout_already_body";
    public const string ReviewOptOutInvalidHeading = "review.optout_invalid_heading";
    public const string ReviewOptOutInvalidBody = "review.optout_invalid_body";

    // Public Reviews CMS Section Chrome
    public const string ReviewPublicDefaultEyebrow = "review.public_default_eyebrow";
    public const string ReviewPublicDefaultHeading = "review.public_default_heading";
    public const string ReviewPublicVerifiedBadge = "review.public_verified_badge";
    public const string ReviewPublicFeaturedBadge = "review.public_featured_badge";
    public const string ReviewPublicManualSourceFormat = "review.public_manual_source";
    public const string ReviewPublicAggregateSummaryFormat = "review.public_aggregate_summary";
    public const string ReviewPublicAggregateSingleSummaryFormat = "review.public_aggregate_single";
    public const string ReviewPublicStarRowLabelFormat = "review.public_star_row";
    public const string ReviewPublicEmptyHeading = "review.public_empty_heading";
    public const string ReviewPublicEmptyBody = "review.public_empty_body";
    public const string ReviewPublicPrevPage = "review.public_prev_page";
    public const string ReviewPublicNextPage = "review.public_next_page";
    public const string ReviewPublicPageIndicatorFormat = "review.public_page_indicator";

    // Customer Review Photos (Slice 125)
    public const string ReviewFormPhotosLegend = "review.form_photos_legend";
    public const string ReviewFormPhotosHintFormat = "review.form_photos_hint";
    public const string ReviewFormPhotosAddLabel = "review.form_photos_add";
    public const string ReviewFormPhotosRemoveBtn = "review.form_photos_remove";
    public const string ReviewFormPhotosLimitErrorFormat = "review.form_photos_limit_error";
    public const string ReviewFormPhotosSizeErrorFormat = "review.form_photos_size_error";
    public const string ReviewFormPhotosTypeError = "review.form_photos_type_error";
    public const string ReviewPublicPhotoAltFormat = "review.public_photo_alt";

    // Day-of Event Sheet Chrome (Slice 129)
    public const string EventSheetEyebrow = "eventsheet.eyebrow";
    public const string EventSheetHeading = "eventsheet.heading";
    public const string EventSheetVenueTimeLabelFormat = "eventsheet.venue_time_label";
    public const string EventSheetStateDraft = "eventsheet.state_draft";
    public const string EventSheetStateFinalized = "eventsheet.state_finalized";
    public const string EventSheetStateArchived = "eventsheet.state_archived";
    public const string EventSheetFinalizeBtn = "eventsheet.finalize_btn";
    public const string EventSheetUnfinalizeBtn = "eventsheet.unfinalize_btn";
    public const string EventSheetReadOnlyNotice = "eventsheet.readonly_notice";
    public const string EventSheetArchivedNotice = "eventsheet.archived_notice";
    public const string EventSheetRentalWindowHeading = "eventsheet.rental_window_heading";
    public const string EventSheetRentalStartLabel = "eventsheet.rental_start_label";
    public const string EventSheetRentalEndLabel = "eventsheet.rental_end_label";
    public const string EventSheetAllDayNotesLabel = "eventsheet.all_day_notes_label";
    public const string EventSheetTimelineHeading = "eventsheet.timeline_heading";
    public const string EventSheetAddTimelineItemBtn = "eventsheet.add_timeline_item_btn";
    public const string EventSheetTimelineEmpty = "eventsheet.timeline_empty";
    public const string EventSheetDayOffsetLabel = "eventsheet.day_offset_label";
    public const string EventSheetStartTimeLabel = "eventsheet.start_time_label";
    public const string EventSheetDurationMinutesLabel = "eventsheet.duration_minutes_label";
    public const string EventSheetItemTitleLabel = "eventsheet.item_title_label";
    public const string EventSheetCategoryLabel = "eventsheet.category_label";
    public const string EventSheetOwnerLabel = "eventsheet.owner_label";
    public const string EventSheetLocationLabel = "eventsheet.location_label";
    public const string EventSheetVisibilityLabel = "eventsheet.visibility_label";
    public const string EventSheetExclusiveLabel = "eventsheet.exclusive_label";
    public const string EventSheetCategoryLoadIn = "eventsheet.cat_load_in";
    public const string EventSheetCategorySetup = "eventsheet.cat_setup";
    public const string EventSheetCategoryCeremony = "eventsheet.cat_ceremony";
    public const string EventSheetCategoryReception = "eventsheet.cat_reception";
    public const string EventSheetCategoryMealService = "eventsheet.cat_meal_service";
    public const string EventSheetCategoryEntertainment = "eventsheet.cat_entertainment";
    public const string EventSheetCategoryTeardown = "eventsheet.cat_teardown";
    public const string EventSheetCategoryOther = "eventsheet.cat_other";
    public const string EventSheetOwnerVenue = "eventsheet.owner_venue";
    public const string EventSheetOwnerCouple = "eventsheet.owner_couple";
    public const string EventSheetOwnerVendor = "eventsheet.owner_vendor";
    public const string EventSheetOwnerOther = "eventsheet.owner_other";
    public const string EventSheetVisibilityShared = "eventsheet.vis_shared";
    public const string EventSheetVisibilityVenueOnly = "eventsheet.vis_venue_only";
    public const string EventSheetContactVisVenueOnly = "eventsheet.contact_vis_venue_only";
    public const string EventSheetContactVisVenueCouple = "eventsheet.contact_vis_venue_couple";
    public const string EventSheetContactVisAllParticipants = "eventsheet.contact_vis_all_participants";
    public const string EventSheetContactVisShareable = "eventsheet.contact_vis_shareable";
    public const string EventSheetGuestCountHeading = "eventsheet.guest_count_heading";
    public const string EventSheetBookedGuestsLabel = "eventsheet.booked_guests_label";
    public const string EventSheetFinalGuestsLabel = "eventsheet.final_guests_label";
    public const string EventSheetLayoutHeading = "eventsheet.layout_heading";
    public const string EventSheetTablesCountLabel = "eventsheet.tables_count_label";
    public const string EventSheetTablesTypeLabel = "eventsheet.tables_type_label";
    public const string EventSheetChairsCountLabel = "eventsheet.chairs_count_label";
    public const string EventSheetHeadTableNotesLabel = "eventsheet.head_table_notes_label";
    public const string EventSheetChairsWarningFormat = "eventsheet.chairs_warning";
    public const string EventSheetDiagramsHeading = "eventsheet.diagrams_heading";
    public const string EventSheetUploadDiagramBtn = "eventsheet.upload_diagram_btn";
    public const string EventSheetContactsHeading = "eventsheet.contacts_heading";
    public const string EventSheetAddContactBtn = "eventsheet.add_contact_btn";
    public const string EventSheetSaveBtn = "eventsheet.save_btn";
    public const string EventSheetDuplicateBtn = "eventsheet.duplicate_btn";
    public const string EventSheetDeleteBtn = "eventsheet.delete_btn";
    public const string EventSheetMoveUpBtn = "eventsheet.move_up_btn";
    public const string EventSheetMoveDownBtn = "eventsheet.move_down_btn";
    public const string EventSheetOpenBtn = "eventsheet.open_btn";

    // Event-Type Templates (Slice 131)
    public const string EventSheetTemplatesNavLabel = "eventsheet.templates_nav";
    public const string EventSheetTemplatesHeading = "eventsheet.templates_heading";
    public const string EventSheetTemplatesPlatformHeading = "eventsheet.templates_platform_heading";
    public const string EventSheetTemplatesVenueHeading = "eventsheet.templates_venue_heading";
    public const string EventSheetTemplatesCreateHeading = "eventsheet.templates_create_heading";
    public const string EventSheetTemplatesCopyBtn = "eventsheet.templates_copy_btn";
    public const string EventSheetTemplatesEditBtn = "eventsheet.templates_edit_btn";
    public const string EventSheetTemplatesDuplicateBtn = "eventsheet.templates_duplicate_btn";
    public const string EventSheetTemplatesApplyHeading = "eventsheet.templates_apply_heading";
    public const string EventSheetTemplatesSelectLabel = "eventsheet.templates_select_label";
    public const string EventSheetTemplatesEventStartLabel = "eventsheet.templates_event_start_label";
    public const string EventSheetTemplatesModeLabel = "eventsheet.templates_mode_label";
    public const string EventSheetTemplatesModeAppend = "eventsheet.templates_mode_append";
    public const string EventSheetTemplatesModeReplace = "eventsheet.templates_mode_replace";
    public const string EventSheetTemplatesConfirmReplaceLabel = "eventsheet.templates_confirm_replace_label";
    public const string EventSheetTemplatesApplyBtn = "eventsheet.templates_apply_btn";
    public const string EventSheetTemplateNameWedding = "eventsheet.tpl_name_wedding";
    public const string EventSheetTemplateNameQuinceanera = "eventsheet.tpl_name_quinceanera";
    public const string EventSheetTemplateNameCorporate = "eventsheet.tpl_name_corporate";
    public const string EventSheetTemplateNameParty = "eventsheet.tpl_name_party";
    public const string EventSheetTemplateNameBlank = "eventsheet.tpl_name_blank";
    public const string EventSheetTemplateItemVenueOpensLoadIn = "eventsheet.tpl_item_venue_opens_load_in";
    public const string EventSheetTemplateItemRoomSetupWalkthrough = "eventsheet.tpl_item_room_setup_walkthrough";
    public const string EventSheetTemplateItemGuestArrivalSeating = "eventsheet.tpl_item_guest_arrival_seating";
    public const string EventSheetTemplateItemCeremony = "eventsheet.tpl_item_ceremony";
    public const string EventSheetTemplateItemCocktailHourPhotos = "eventsheet.tpl_item_cocktail_hour_photos";
    public const string EventSheetTemplateItemDinnerService = "eventsheet.tpl_item_dinner_service";
    public const string EventSheetTemplateItemToastsDancing = "eventsheet.tpl_item_toasts_dancing";
    public const string EventSheetTemplateItemTeardownClearOut = "eventsheet.tpl_item_teardown_clear_out";
    public const string EventSheetTemplateItemCourtPresentation = "eventsheet.tpl_item_court_presentation";
    public const string EventSheetTemplateItemWaltzToast = "eventsheet.tpl_item_waltz_toast";
    public const string EventSheetTemplateItemOpenDancing = "eventsheet.tpl_item_open_dancing";
    public const string EventSheetTemplateItemAvLoadIn = "eventsheet.tpl_item_av_load_in";
    public const string EventSheetTemplateItemRegistrationCheckIn = "eventsheet.tpl_item_registration_check_in";
    public const string EventSheetTemplateItemKeynoteSession = "eventsheet.tpl_item_keynote_session";
    public const string EventSheetTemplateItemNetworkingMeal = "eventsheet.tpl_item_networking_meal";
    public const string EventSheetTemplateItemClosingRemarks = "eventsheet.tpl_item_closing_remarks";
    public const string EventSheetTemplateItemWelcomeDrinks = "eventsheet.tpl_item_welcome_drinks";
    public const string EventSheetVendorsHeading = "eventsheet.vendors_heading";
    public const string EventSheetVendorsEmpty = "eventsheet.vendors_empty";
    public const string EventSheetVendorsAddBtn = "eventsheet.vendors_add_btn";
    public const string EventSheetVendorsManualBadge = "eventsheet.vendors_manual_badge";
    public const string EventSheetVendorsMarketplaceBadge = "eventsheet.vendors_marketplace_badge";
    public const string EventSheetVendorsDepartedBadge = "eventsheet.vendors_departed_badge";
    public const string EventSheetVendorsNameLabel = "eventsheet.vendors_name_label";
    public const string EventSheetVendorsOfferingLabel = "eventsheet.vendors_offering_label";
    public const string EventSheetVendorsArrivalLabel = "eventsheet.vendors_arrival_label";
    public const string EventSheetVendorsSetupReadyLabel = "eventsheet.vendors_setup_ready_label";
    public const string EventSheetVendorsTeardownStartLabel = "eventsheet.vendors_teardown_start_label";
    public const string EventSheetVendorsDepartureLabel = "eventsheet.vendors_departure_label";
    public const string EventSheetVendorsLoadInNotesLabel = "eventsheet.vendors_load_in_notes_label";
    public const string EventSheetVendorsContactNameLabel = "eventsheet.vendors_contact_name_label";
    public const string EventSheetVendorsContactPhoneLabel = "eventsheet.vendors_contact_phone_label";
    public const string EventSheetVendorsContactEmailLabel = "eventsheet.vendors_contact_email_label";
    public const string EventSheetVendorsEditBtn = "eventsheet.vendors_edit_btn";
    public const string EventSheetVendorsCancelBtn = "eventsheet.vendors_cancel_btn";
    public const string EventSheetWarningsHeading = "eventsheet.warnings_heading";
    public const string EventSheetWarningsDisclaimer = "eventsheet.warnings_disclaimer";
    public const string EventSheetWarningsNone = "eventsheet.warnings_none";
    public const string EventSheetWarningsUnackCountFormat = "eventsheet.warnings_unack_count_format";
    public const string EventSheetWarningsAckSectionHeading = "eventsheet.warnings_ack_section_heading";
    public const string EventSheetWarningsAckReasonLabel = "eventsheet.warnings_ack_reason_label";
    public const string EventSheetWarningsAckReasonPlaceholder = "eventsheet.warnings_ack_reason_placeholder";
    public const string EventSheetWarningsAckBtn = "eventsheet.warnings_ack_btn";
    public const string EventSheetWarningsAckByFormat = "eventsheet.warnings_ack_by_format";

    // Couple & Vendor Shared Views (Slice 134)
    public const string EventSheetCoupleHeading = "eventsheet.couple_heading";
    public const string EventSheetCouplePortalBadge = "eventsheet.couple_portal_badge";
    public const string EventSheetCoupleEditLinkBadge = "eventsheet.couple_edit_link_badge";
    public const string EventSheetCoupleEditLinkNotice = "eventsheet.couple_edit_link_notice";
    public const string EventSheetCoupleScopeHint = "eventsheet.couple_scope_hint";
    public const string EventSheetCoupleLayoutWishesHeading = "eventsheet.couple_layout_wishes_heading";
    public const string EventSheetCoupleLinksHeading = "eventsheet.couple_links_heading";
    public const string EventSheetCoupleLinksDisclaimer = "eventsheet.couple_links_disclaimer";
    public const string EventSheetCoupleLinksCreateBtn = "eventsheet.couple_links_create_btn";
    public const string EventSheetCoupleLinksRevokeBtn = "eventsheet.couple_links_revoke_btn";
    public const string EventSheetCoupleLinksEmpty = "eventsheet.couple_links_empty";
    public const string EventSheetCoupleLinksLabelField = "eventsheet.couple_links_label_field";
    public const string EventSheetVendorHeading = "eventsheet.vendor_heading";
    public const string EventSheetVendorOwnEntryHeading = "eventsheet.vendor_own_entry_heading";
    public const string EventSheetVendorProfileNote = "eventsheet.vendor_profile_note";
    public const string EventSheetBackToPortal = "eventsheet.back_to_portal";
    public const string EventSheetBackToVendorRequests = "eventsheet.back_to_vendor_requests";

    // Read-Only Share Link (Slice 135)
    public const string EventSheetReadOnlyHeading = "eventsheet.readonly_heading";
    public const string EventSheetReadOnlyBadge = "eventsheet.readonly_badge";
    public const string EventSheetShareLinkNotice = "eventsheet.sharelink_notice";
    public const string EventSheetReadOnlyLinksHeading = "eventsheet.readonly_links_heading";
    public const string EventSheetReadOnlyLinksDisclaimer = "eventsheet.readonly_links_disclaimer";
    public const string EventSheetReadOnlyLinksCreateBtn = "eventsheet.readonly_links_create_btn";
    public const string EventSheetReadOnlyLinksRegenerateBtn = "eventsheet.readonly_links_regenerate_btn";
    public const string EventSheetReadOnlyLinksEmpty = "eventsheet.readonly_links_empty";
    public const string EventSheetReadOnlyLinksCreatedHint = "eventsheet.readonly_links_created_hint";
    public const string EventSheetReadOnlyContactsEmpty = "eventsheet.readonly_contacts_empty";
    public const string EventSheetReadOnlyExpiresFormat = "eventsheet.readonly_expires_format";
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
    public static string LocalizeUi(this IServiceProvider? serviceProvider, string key, string? cultureCode = null)
    {
        if (serviceProvider?.GetService(typeof(IUiStringLocalizer)) is IUiStringLocalizer localizer)
        {
            return string.IsNullOrWhiteSpace(cultureCode)
                ? localizer[key]
                : localizer.Get(key, cultureCode);
        }

        if (!string.IsNullOrWhiteSpace(cultureCode)
            && UiStringDefaults.TryGetBuiltIn(cultureCode, key, out var builtIn))
        {
            return builtIn;
        }

        return UiStringDefaults.GetEnglishDefault(key);
    }

    public static string LocalizeUiFormat(this IServiceProvider? serviceProvider, string key, params object[] args) =>
        LocalizeUiFormatForCulture(serviceProvider, key, cultureCode: null, args);

    public static string LocalizeUiFormatForCulture(
        this IServiceProvider? serviceProvider,
        string key,
        string? cultureCode,
        params object[] args)
    {
        var template = serviceProvider.LocalizeUi(key, cultureCode);
        if (args.Length == 0)
        {
            return template;
        }

        try
        {
            var formatProvider = string.IsNullOrWhiteSpace(cultureCode)
                ? CultureInfo.CurrentCulture
                : TryGetCulture(cultureCode);
            return string.Format(formatProvider, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    private static CultureInfo TryGetCulture(string cultureCode)
    {
        try
        {
            return CultureInfo.GetCultureInfo(cultureCode.Trim());
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }
}

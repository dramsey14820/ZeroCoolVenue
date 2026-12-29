namespace ZeroCoolVenue.Shared.UI.Features.Setup;

public static class SetupProgressStates
{
    public const string NotStarted = "NotStarted";
    public const string InSetup = "InSetup";
    public const string AwaitingReview = "AwaitingReview";
    public const string ChangesRequested = "ChangesRequested";
    public const string Live = "Live";

    public static readonly IReadOnlyList<string> All =
    [
        NotStarted,
        InSetup,
        AwaitingReview,
        ChangesRequested,
        Live
    ];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class SetupStepKeys
{
    public const string VenueBasics = "venue-basics";
    public const string StartingDesign = "starting-design";
    public const string PhotosHero = "photos-hero";
    public const string PhotosGallery = "photos-gallery";
    public const string PhotosLogo = "photos-logo";
    public const string Packages = "packages";
    public const string AddOns = "addons";
    public const string Contract = "contract";
    public const string Vendors = "vendors";
    public const string Languages = "languages";
    public const string Payments = "payments";
    public const string ReviewGoLive = "review-go-live";

    public static readonly IReadOnlyList<string> DefaultOrder =
    [
        VenueBasics,
        StartingDesign,
        PhotosHero,
        PhotosGallery,
        PhotosLogo,
        Packages,
        AddOns,
        Contract,
        Vendors,
        Languages,
        Payments,
        ReviewGoLive
    ];
}

public static class SetupStepStatuses
{
    public const string NotStarted = "NotStarted";
    public const string InProgress = "InProgress";
    public const string Complete = "Complete";
    public const string Skipped = "Skipped";
    public const string Blocked = "Blocked";
    public const string NotAvailableYet = "NotAvailableYet";

    public static readonly IReadOnlyList<string> All =
    [
        NotStarted,
        InProgress,
        Complete,
        Skipped,
        Blocked,
        NotAvailableYet
    ];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class SetupStepClassifications
{
    public const string Required = "Required";
    public const string Recommended = "Recommended";
    public const string Optional = "Optional";

    public static readonly IReadOnlyList<string> All = [Required, Recommended, Optional];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class SetupDependencyFeatures
{
    public const string None = "None";
    public const string Presets = "Presets";
    public const string Marketplace = "Marketplace";

    public static readonly IReadOnlyList<string> All = [None, Presets, Marketplace];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class SetupCompletionSources
{
    public const string Automatic = "Automatic";
    public const string ManualAttestation = "ManualAttestation";
}

public static class GoLiveGateModes
{
    public const string ReviewRequired = "ReviewRequired";
    public const string FirstGoLiveOnly = "FirstGoLiveOnly";
    public const string AutoApprove = "AutoApprove";

    public static readonly IReadOnlyList<string> All = [ReviewRequired, FirstGoLiveOnly, AutoApprove];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class GoLiveReviewDecisions
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string ChangesRequested = "ChangesRequested";
}

public static class StripeConnectionStates
{
    public const string NotConnected = "NotConnected";
    public const string Incomplete = "Incomplete";
    public const string Connected = "Connected";
    public const string ActionNeeded = "ActionNeeded";
    public const string Disconnected = "Disconnected";
}

public static class DoneForYouScopes
{
    public const string WholeSetup = "WholeSetup";
    public const string SpecificSteps = "SpecificSteps";
}

public static class DoneForYouStatuses
{
    public const string Requested = "Requested";
    public const string Quoted = "Quoted";
    public const string AcceptedPaid = "AcceptedPaid";
    public const string InProgress = "InProgress";
    public const string Done = "Done";
    public const string Declined = "Declined";

    public static readonly IReadOnlyList<string> All =
    [
        Requested,
        Quoted,
        AcceptedPaid,
        InProgress,
        Done,
        Declined
    ];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class OnboardingActorTypes
{
    public const string Owner = "Owner";
    public const string Staff = "Staff";
    public const string Admin = "Admin";
    public const string Vendor = "Vendor";
}

public static class OnboardingTimeSources
{
    public const string Automatic = "Automatic";
    public const string Manual = "Manual";
    public const string ReviewQueue = "ReviewQueue";
}

public static class SupportTouchChannels
{
    public const string Call = "Call";
    public const string Text = "Text";
    public const string Email = "Email";
    public const string InPerson = "InPerson";
    public const string System = "System";

    public static readonly IReadOnlyList<string> All = [Call, Text, Email, InPerson, System];

    public static bool IsValid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && All.Contains(value.Trim(), StringComparer.Ordinal);
}

public static class SupportTouchInitiators
{
    public const string Owner = "Owner";
    public const string Platform = "Platform";
    public const string System = "System";
}

public static class SetupMediaSlots
{
    public const string Hero = "Hero";
    public const string Gallery = "Gallery";
    public const string Logo = "Logo";
}

public sealed class SelfServeSetupPolicyOptions
{
    public const string SectionName = "SelfServeSetup";

    public string DefaultGoLiveGateMode { get; set; } = GoLiveGateModes.FirstGoLiveOnly;
    public int RecommendedGalleryPhotoCount { get; set; } = 5;
    public bool AllowDeferredContractAtGoLive { get; set; } = true;
    public bool AllowPendingVendorsAtGoLive { get; set; } = true;
    public bool BlockGoLiveOnMissingTranslations { get; set; }
    public string ProgressFormula { get; set; } = "EqualWeightRequiredAndRecommended";
    public bool DoneForYouEnabled { get; set; } = true;
    public int? DoneForYouDisplayPriceCents { get; set; }
    public bool StaffCanCommitOwnerActions { get; set; }
    public int[] StallReminderDays { get; set; } = [3, 10];
    public int AbandonedAfterDays { get; set; } = 14;
    public int IdleGapExclusionMinutes { get; set; } = 15;
    public int TargetPlatformMinutesPerVenue { get; set; } = 120;
    public string? PrivateContractRootPath { get; set; }
}

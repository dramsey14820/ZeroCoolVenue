namespace ZeroCoolVenue.Shared.UI.Features.Vendors;

public sealed record VendorDocumentDto(
    Guid Id,
    Guid VenueVendorId,
    string VendorDisplayName,
    Guid? VendorRosterPersonId,
    string? RosterPersonName,
    string DocumentType,
    string? CustomTypeLabel,
    string CredentialScope,
    string OriginalFileName,
    string ContentType,
    DateOnly? ExpiresOn,
    string VerificationStatus,
    VendorDocumentVerificationChecklistDto? VerificationChecklist,
    string? RejectionReason,
    Guid? UploadedByUserId,
    DateTimeOffset UploadedAtUtc,
    Guid? VerifiedByUserId,
    DateTimeOffset? VerifiedAtUtc,
    DateTimeOffset? LastReminderSentAtUtc,
    int? LastReminderDaysThreshold);

public sealed record VendorDocumentVerificationChecklistDto(
    bool DocumentReadable,
    bool BusinessOrPersonMatches,
    bool CoverageOrLicenseTypeMatches,
    bool ExpiryDateConfirmed,
    string? Notes = null);

public sealed record VerifyVendorDocumentRequest(
    bool Approve,
    bool DocumentReadable,
    bool BusinessOrPersonMatches,
    bool CoverageOrLicenseTypeMatches,
    bool ExpiryDateConfirmed,
    string? RejectionReason = null,
    string? Notes = null);

public sealed record UploadVendorDocumentRequest(
    string DocumentType,
    string? CustomTypeLabel,
    Guid? VendorRosterPersonId,
    DateOnly? ExpiresOn,
    string OriginalFileName,
    string ContentType,
    byte[] FileBytes);

public sealed record VendorRosterPersonDto(
    Guid Id,
    Guid VenueVendorId,
    string VendorDisplayName,
    string FullName,
    string RoleOrLicenseType,
    string? LicenseNumber,
    DateOnly? LicenseExpiresOn,
    string VerificationStatus,
    Guid? VerifiedByUserId,
    DateTimeOffset? VerifiedAtUtc,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpsertVendorRosterPersonRequest(
    string FullName,
    string RoleOrLicenseType,
    string? LicenseNumber,
    DateOnly? LicenseExpiresOn,
    bool IsActive = true);

public sealed record VerifyRosterPersonRequest(
    bool Approve,
    string? Reason = null);

public sealed record DownloadedComplianceDocument(
    byte[] FileBytes,
    string ContentType,
    string OriginalFileName);

public sealed record DocumentEventDateEvaluation(
    string StatusForEvent,
    bool IsValidForEvent,
    bool IsExpiredBeforeEvent,
    string Message);

public sealed record UpcomingEventLegComplianceDto(
    Guid LegId,
    Guid VenueVendorId,
    string VendorName,
    string OfferingName,
    string Category,
    string LegStatus,
    Guid? AssignedRosterPersonId,
    string? AssignedRosterPersonName,
    bool HasIncompleteItems,
    IReadOnlyList<string> Issues);

public sealed record UpcomingEventComplianceItemDto(
    Guid ReservationId,
    DateOnly EventDate,
    int DaysUntilEvent,
    string PackageName,
    string CustomerName,
    string ComplianceStatus,
    bool HasIncompleteRequirements,
    IReadOnlyList<UpcomingEventLegComplianceDto> Legs);

public sealed record DocumentReminderSweepResult(
    int RemindersSent,
    int UpcomingEventsInspected);

public sealed record VendorComplianceOverviewDto(
    IReadOnlyList<VendorDocumentDto> Documents,
    IReadOnlyList<VendorRosterPersonDto> Roster);

public static class VendorDocumentEventStatuses
{
    public const string ValidForEvent = "ValidForEvent";
    public const string ExpiredBeforeEvent = "ExpiredBeforeEvent";
    public const string Missing = "Missing";
    public const string PendingVerification = "PendingVerification";
    public const string Rejected = "Rejected";
}

public static class VendorDocumentComplianceEvaluator
{
    public const int MaxDocumentBytes = 10 * 1024 * 1024;

    private static readonly HashSet<string> AllowedDocumentTypes = new(StringComparer.Ordinal)
    {
        VendorDocumentTypes.CertificateOfInsurance,
        VendorDocumentTypes.LiquorLiability,
        VendorDocumentTypes.BartenderLicense,
        VendorDocumentTypes.OtherLicense
    };

    public static bool IsAllowedDocumentType(string? documentType) =>
        !string.IsNullOrWhiteSpace(documentType) && AllowedDocumentTypes.Contains(documentType.Trim());

    /// <summary>
    /// Evaluates a document's validity strictly against the target event date (never the upload date).
    /// </summary>
    public static DocumentEventDateEvaluation EvaluateDocumentAgainstEventDate(
        string? verificationStatus,
        DateOnly? expiresOn,
        DateOnly eventDate,
        string documentLabel)
    {
        var label = string.IsNullOrWhiteSpace(documentLabel) ? "Document" : documentLabel.Trim();

        if (string.IsNullOrWhiteSpace(verificationStatus)
            || string.Equals(verificationStatus, VendorDocumentStatuses.Missing, StringComparison.Ordinal))
        {
            return new DocumentEventDateEvaluation(
                VendorDocumentEventStatuses.Missing,
                IsValidForEvent: false,
                IsExpiredBeforeEvent: false,
                Message: $"{label} is missing.");
        }

        if (string.Equals(verificationStatus, VendorDocumentStatuses.Rejected, StringComparison.Ordinal))
        {
            return new DocumentEventDateEvaluation(
                VendorDocumentEventStatuses.Rejected,
                IsValidForEvent: false,
                IsExpiredBeforeEvent: false,
                Message: $"{label} was rejected by the venue and must be re-uploaded.");
        }

        if (expiresOn.HasValue && expiresOn.Value < eventDate)
        {
            return new DocumentEventDateEvaluation(
                VendorDocumentEventStatuses.ExpiredBeforeEvent,
                IsValidForEvent: false,
                IsExpiredBeforeEvent: true,
                Message: $"{label} expires on {expiresOn.Value:yyyy-MM-dd}, before event date {eventDate:yyyy-MM-dd}.");
        }

        if (!string.Equals(verificationStatus, VendorDocumentStatuses.Verified, StringComparison.Ordinal))
        {
            return new DocumentEventDateEvaluation(
                VendorDocumentEventStatuses.PendingVerification,
                IsValidForEvent: false,
                IsExpiredBeforeEvent: false,
                Message: $"{label} is uploaded and awaiting venue human verification.");
        }

        return new DocumentEventDateEvaluation(
            VendorDocumentEventStatuses.ValidForEvent,
            IsValidForEvent: true,
            IsExpiredBeforeEvent: false,
            Message: expiresOn.HasValue
                ? $"{label} verified and valid through {expiresOn.Value:yyyy-MM-dd}."
                : $"{label} verified for {eventDate:yyyy-MM-dd}.");
    }

    /// <summary>
    /// Resolves the active T-N reminder threshold (e.g. T-45, T-30, T-14, T-7) for an event <paramref name="daysUntilEvent"/> days away.
    /// Returns null if the event is outside all configured reminder windows or already in the past.
    /// </summary>
    public static int? ResolveReminderThreshold(int daysUntilEvent, IReadOnlyList<int> configuredThresholds)
    {
        ArgumentNullException.ThrowIfNull(configuredThresholds);

        if (daysUntilEvent < 0 || configuredThresholds.Count == 0)
        {
            return null;
        }

        int? matched = null;
        foreach (var threshold in configuredThresholds)
        {
            if (threshold >= 0 && daysUntilEvent <= threshold)
            {
                if (!matched.HasValue || threshold < matched.Value)
                {
                    matched = threshold;
                }
            }
        }

        return matched;
    }

    /// <summary>
    /// Validates compliance document magic bytes (PDF, PNG, JPEG only) and returns canonical (Extension, ContentType).
    /// </summary>
    public static (bool IsValid, string Extension, string CanonicalContentType, string? ErrorMessage) ValidateFileMagicBytes(
        string? fileName,
        byte[]? fileBytes)
    {
        if (fileBytes is null || fileBytes.Length < 4)
        {
            return (false, string.Empty, string.Empty, "Uploaded document file is empty or too small.");
        }

        if (fileBytes.Length > MaxDocumentBytes)
        {
            return (false, string.Empty, string.Empty, "Compliance document exceeds the 10 MB size limit.");
        }

        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();

        // PDF: %PDF- (25 50 44 46 2D)
        if (fileBytes.Length >= 5
            && fileBytes[0] == 0x25 && fileBytes[1] == 0x50 && fileBytes[2] == 0x44 && fileBytes[3] == 0x46 && fileBytes[4] == 0x2D)
        {
            if (ext is not ("" or ".pdf"))
            {
                return (false, string.Empty, string.Empty, "File extension does not match PDF document contents.");
            }

            return (true, ".pdf", "application/pdf", null);
        }

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (fileBytes.Length >= 8
            && fileBytes[0] == 0x89 && fileBytes[1] == 0x50 && fileBytes[2] == 0x4E && fileBytes[3] == 0x47
            && fileBytes[4] == 0x0D && fileBytes[5] == 0x0A && fileBytes[6] == 0x1A && fileBytes[7] == 0x0A)
        {
            if (ext is not ("" or ".png"))
            {
                return (false, string.Empty, string.Empty, "File extension does not match PNG image contents.");
            }

            return (true, ".png", "image/png", null);
        }

        // JPEG: FF D8 FF
        if (fileBytes[0] == 0xFF && fileBytes[1] == 0xD8 && fileBytes[2] == 0xFF)
        {
            if (ext is not ("" or ".jpg" or ".jpeg"))
            {
                return (false, string.Empty, string.Empty, "File extension does not match JPEG image contents.");
            }

            return (true, ".jpg", "image/jpeg", null);
        }

        return (false, string.Empty, string.Empty, "Only valid PDF, PNG, or JPEG compliance documents are accepted.");
    }
}

public interface IVendorComplianceService
{
    Task<VendorResult<VendorComplianceOverviewDto>> GetMyComplianceOverviewAsync(
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorComplianceOverviewDto>> GetAdminComplianceOverviewAsync(
        Guid? venueVendorId = null,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorDocumentDto>> UploadMyDocumentAsync(
        UploadVendorDocumentRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorDocumentDto>> UploadDocumentAsAdminAsync(
        Guid venueVendorId,
        UploadVendorDocumentRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<DownloadedComplianceDocument>> DownloadDocumentAsync(
        Guid documentId,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorDocumentDto>> VerifyDocumentAsAdminAsync(
        Guid documentId,
        VerifyVendorDocumentRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorRosterPersonDto>> AddMyRosterPersonAsync(
        UpsertVendorRosterPersonRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorRosterPersonDto>> AddRosterPersonAsAdminAsync(
        Guid venueVendorId,
        UpsertVendorRosterPersonRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<VendorRosterPersonDto>> VerifyRosterPersonAsAdminAsync(
        Guid venueVendorId,
        Guid personId,
        VerifyRosterPersonRequest request,
        CancellationToken cancellationToken = default);

    Task<VendorResult<IReadOnlyList<UpcomingEventComplianceItemDto>>> GetUpcomingIncompleteEventsAsync(
        bool incompleteOnly = false,
        CancellationToken cancellationToken = default);

    Task<VendorResult<DocumentReminderSweepResult>> SendDueRemindersForCurrentTenantAsync(
        CancellationToken cancellationToken = default);

    Task<DocumentReminderSweepResult> SendDueRemindersForAllTenantsAsync(
        CancellationToken cancellationToken = default);
}

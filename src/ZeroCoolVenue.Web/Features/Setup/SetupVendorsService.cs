using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupVendorsService : ISetupVendorsService
{
    private const int MaxAttestationNoteLength = 500;

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly IVendorManagementService _vendorManagementService;
    private readonly IVendorOfferingService _vendorOfferingService;
    private readonly IVendorComplianceService _vendorComplianceService;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SetupVendorsService> _logger;

    public SetupVendorsService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IVendorManagementService vendorManagementService,
        IVendorOfferingService vendorOfferingService,
        IVendorComplianceService vendorComplianceService,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        TimeProvider timeProvider,
        ILogger<SetupVendorsService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(vendorManagementService);
        ArgumentNullException.ThrowIfNull(vendorOfferingService);
        ArgumentNullException.ThrowIfNull(vendorComplianceService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _vendorManagementService = vendorManagementService;
        _vendorOfferingService = vendorOfferingService;
        _vendorComplianceService = vendorComplianceService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<SetupVendorsOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        return await BuildOverviewAsync(tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupInviteVendorResultDto>> InviteVendorFromSetupAsync(
        InviteVendorRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupInviteVendorResultDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (_, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupInviteVendorResultDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to invite vendors for this venue.");
        }

        var inviteResult = await _vendorManagementService.InviteVendorAsync(request, cancellationToken);
        if (!inviteResult.Succeeded || inviteResult.Value is null)
        {
            return SetupResult.Fail<SetupInviteVendorResultDto>(
                inviteResult.StatusCode,
                inviteResult.ErrorMessage ?? "Unable to send vendor invitation.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var stepState = await dbContext.VenueSetupStepStates
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(
                    s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.Vendors,
                    cancellationToken);

            if (stepState is not null
                && string.Equals(stepState.CompletionSource, SetupCompletionSources.ManualAttestation, StringComparison.Ordinal))
            {
                stepState.Status = SetupStepStatuses.Complete;
                stepState.CompletionSource = SetupCompletionSources.Automatic;
                stepState.AttestationNote = null;
                stepState.UpdatedAtUtc = nowUtc;
            }

            dbContext.SetupAuditEntries.Add(new SetupAuditEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ActorUserId = _currentUserService.UserId,
                ActorRole = actorRole,
                IsAdminAssist = _currentUserService.IsAdministrator,
                Action = "VendorInvitedFromSetup",
                TargetType = "VenueVendor",
                TargetKey = inviteResult.Value.VenueVendorId.ToString("D"),
                Summary = $"Invited vendor '{request.InviteeName?.Trim()}' ({request.Category?.Trim()}) from setup checklist.",
                MetadataJson = JsonSerializer.Serialize(new
                {
                    venueVendorId = inviteResult.Value.VenueVendorId,
                    inviteId = inviteResult.Value.InviteId,
                    category = request.Category
                }),
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        LogVendorInvitedFromSetup(_logger, tenantId, inviteResult.Value.VenueVendorId);

        var overviewResult = await BuildOverviewAsync(tenantId, cancellationToken);
        if (!overviewResult.Succeeded || overviewResult.Value is null)
        {
            return SetupResult.Fail<SetupInviteVendorResultDto>(
                overviewResult.StatusCode,
                overviewResult.ErrorMessage ?? "Vendor invited, but overview refresh failed.");
        }

        return SetupResult.Ok(
            new SetupInviteVendorResultDto(inviteResult.Value, overviewResult.Value),
            StatusCodes.Status201Created);
    }

    public async Task<SetupResult<SetupVendorsOverviewDto>> ApproveVendorFromSetupAsync(
        Guid venueVendorId,
        bool visibleOnStorefront = true,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        if (venueVendorId == Guid.Empty)
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                StatusCodes.Status400BadRequest,
                "A valid vendor ID is required.");
        }

        var (isOwner, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        if (!CanApproveVendors(isOwner, canEdit))
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                StatusCodes.Status403Forbidden,
                "Only a Venue Owner can approve vendors for the storefront.");
        }

        var approveResult = await _vendorManagementService.SetVendorApprovalStatusAsync(
            venueVendorId,
            new SetVendorApprovalStatusRequest(VenueVendorApprovalStatuses.Approved, visibleOnStorefront),
            cancellationToken);

        if (!approveResult.Succeeded || approveResult.Value is null)
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                approveResult.StatusCode,
                approveResult.ErrorMessage ?? "Unable to approve vendor.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            dbContext.SetupAuditEntries.Add(new SetupAuditEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ActorUserId = _currentUserService.UserId,
                ActorRole = actorRole,
                IsAdminAssist = _currentUserService.IsAdministrator,
                Action = "VendorApprovedFromSetup",
                TargetType = "VenueVendor",
                TargetKey = venueVendorId.ToString("D"),
                Summary = $"Approved vendor '{approveResult.Value.DisplayName}' from setup checklist.",
                MetadataJson = JsonSerializer.Serialize(new
                {
                    venueVendorId,
                    visibleOnStorefront
                }),
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        LogVendorApprovedFromSetup(_logger, tenantId, venueVendorId);
        return await BuildOverviewAsync(tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupVendorsOverviewDto>> AttestNoOutsideVendorsAsync(
        AttestNoOutsideVendorsRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (_, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to update vendor setup status for this venue.");
        }

        var vendorsResult = await _vendorManagementService.GetVenueVendorsAsync(null, cancellationToken);
        if (!vendorsResult.Succeeded || vendorsResult.Value is null)
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                vendorsResult.StatusCode,
                vendorsResult.ErrorMessage ?? "Unable to check current venue vendors.");
        }

        var hasActiveVendors = vendorsResult.Value.Any(
            v => !string.Equals(v.ApprovalStatus, VenueVendorApprovalStatuses.Removed, StringComparison.Ordinal));
        if (hasActiveVendors)
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                StatusCodes.Status400BadRequest,
                "Cannot attest 'no outside vendors' while active or invited vendors exist for this venue.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var note = NormalizeOptional(request?.Note, MaxAttestationNoteLength);

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var stepState = await dbContext.VenueSetupStepStates
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(
                    s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.Vendors,
                    cancellationToken);

            if (stepState is null)
            {
                stepState = new VenueSetupStepState
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    StepKey = SetupStepKeys.Vendors,
                    Status = SetupStepStatuses.Complete,
                    CompletionSource = SetupCompletionSources.ManualAttestation,
                    CompletedAtUtc = nowUtc,
                    CompletedByUserId = _currentUserService.UserId,
                    CompletedByRole = actorRole,
                    AttestationNote = note,
                    UpdatedAtUtc = nowUtc
                };
                dbContext.VenueSetupStepStates.Add(stepState);
            }
            else
            {
                stepState.Status = SetupStepStatuses.Complete;
                stepState.CompletionSource = SetupCompletionSources.ManualAttestation;
                stepState.CompletedAtUtc = nowUtc;
                stepState.CompletedByUserId = _currentUserService.UserId;
                stepState.CompletedByRole = actorRole;
                stepState.AttestationNote = note;
                stepState.BlockedReason = null;
                stepState.UpdatedAtUtc = nowUtc;
            }

            dbContext.SetupAuditEntries.Add(new SetupAuditEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ActorUserId = _currentUserService.UserId,
                ActorRole = actorRole,
                IsAdminAssist = _currentUserService.IsAdministrator,
                Action = "NoOutsideVendorsAttested",
                TargetType = "SetupStep",
                TargetKey = SetupStepKeys.Vendors,
                Summary = "Confirmed this venue does not use outside preferred vendors.",
                MetadataJson = JsonSerializer.Serialize(new { note }),
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        LogNoOutsideVendorsAttested(_logger, tenantId);
        return await BuildOverviewAsync(tenantId, cancellationToken);
    }

    public async Task<SetupResult<SetupVendorsOverviewDto>> ClearNoOutsideVendorsAttestationAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (_, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to update vendor setup status for this venue.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            var stepState = await dbContext.VenueSetupStepStates
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(
                    s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.Vendors,
                    cancellationToken);

            if (stepState is not null
                && string.Equals(stepState.CompletionSource, SetupCompletionSources.ManualAttestation, StringComparison.Ordinal))
            {
                stepState.Status = SetupStepStatuses.NotStarted;
                stepState.CompletionSource = null;
                stepState.CompletedAtUtc = null;
                stepState.CompletedByUserId = null;
                stepState.CompletedByRole = null;
                stepState.AttestationNote = null;
                stepState.UpdatedAtUtc = nowUtc;
            }

            dbContext.SetupAuditEntries.Add(new SetupAuditEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ActorUserId = _currentUserService.UserId,
                ActorRole = actorRole,
                IsAdminAssist = _currentUserService.IsAdministrator,
                Action = "NoOutsideVendorsCleared",
                TargetType = "SetupStep",
                TargetKey = SetupStepKeys.Vendors,
                Summary = "Cleared 'no outside vendors' attestation.",
                MetadataJson = "{}",
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);
        }

        LogNoOutsideVendorsCleared(_logger, tenantId);
        return await BuildOverviewAsync(tenantId, cancellationToken);
    }

    private async Task<SetupResult<SetupVendorsOverviewDto>> BuildOverviewAsync(
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        Tenant? tenant;
        VenueSetupStepState? stepState;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await dbContext.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
            if (tenant is null)
            {
                return SetupResult.Fail<SetupVendorsOverviewDto>(
                    StatusCodes.Status404NotFound,
                    "Venue tenant was not found.");
            }

            stepState = await dbContext.VenueSetupStepStates
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    s => s.TenantId == tenantId && s.StepKey == SetupStepKeys.Vendors,
                    cancellationToken);
        }

        var vendorsResult = await _vendorManagementService.GetVenueVendorsAsync(null, cancellationToken);
        if (!vendorsResult.Succeeded || vendorsResult.Value is null)
        {
            return SetupResult.Fail<SetupVendorsOverviewDto>(
                vendorsResult.StatusCode,
                vendorsResult.ErrorMessage ?? "Unable to load venue vendors.");
        }

        var offeringsResult = await _vendorOfferingService.GetAdminOfferingsAsync(null, includeInactive: true, cancellationToken);
        var offerings = offeringsResult.Succeeded && offeringsResult.Value is not null
            ? offeringsResult.Value
            : [];

        var complianceResult = await _vendorComplianceService.GetAdminComplianceOverviewAsync(null, cancellationToken);
        var documents = complianceResult.Succeeded && complianceResult.Value is not null
            ? complianceResult.Value.Documents
            : [];

        var offeringsByVendor = offerings
            .GroupBy(o => o.VenueVendorId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var docsByVendor = documents
            .GroupBy(d => d.VenueVendorId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var activeVendors = vendorsResult.Value
            .Where(v => !string.Equals(v.ApprovalStatus, VenueVendorApprovalStatuses.Removed, StringComparison.Ordinal))
            .ToList();

        var items = new List<SetupVendorStatusItemDto>(activeVendors.Count);
        foreach (var vendor in activeVendors)
        {
            var vendorOfferings = offeringsByVendor.GetValueOrDefault(vendor.Id) ?? [];
            var vendorDocs = docsByVendor.GetValueOrDefault(vendor.Id) ?? [];
            var complianceSummary = BuildComplianceSummary(vendorDocs);
            var isPending = string.Equals(vendor.ApprovalStatus, VenueVendorApprovalStatuses.Invited, StringComparison.Ordinal)
                || string.Equals(vendor.ApprovalStatus, VenueVendorApprovalStatuses.PendingSetup, StringComparison.Ordinal);

            items.Add(new SetupVendorStatusItemDto(
                VenueVendorId: vendor.Id,
                BusinessName: vendor.BusinessName,
                DisplayName: vendor.DisplayName,
                PrimaryCategory: vendor.PrimaryCategory,
                ContactName: vendor.ContactName,
                Email: vendor.Email,
                ApprovalStatus: vendor.ApprovalStatus,
                IsVisibleOnStorefront: vendor.IsVisibleOnStorefront,
                LatestInviteStatus: vendor.LatestInvite?.Status,
                InviteExpiresAtUtc: vendor.LatestInvite?.ExpiresAtUtc,
                TotalOfferingsCount: vendorOfferings.Count,
                ActiveOfferingsCount: vendorOfferings.Count(o => o.IsActive),
                Compliance: complianceSummary,
                SetupReadinessLabel: BuildReadinessLabel(vendor, vendorOfferings.Count),
                IsPendingOnboarding: isPending));
        }

        var attestedNone = activeVendors.Count == 0
            && stepState is not null
            && string.Equals(stepState.Status, SetupStepStatuses.Complete, StringComparison.Ordinal)
            && string.Equals(stepState.CompletionSource, SetupCompletionSources.ManualAttestation, StringComparison.Ordinal);

        var approvedCount = items.Count(i => string.Equals(i.ApprovalStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal));
        var pendingCount = items.Count(i => i.IsPendingOnboarding);
        var isStepComplete = items.Count > 0 || attestedNone;

        var completionNote = items.Count > 0
            ? pendingCount > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{items.Count} vendor(s) invited or connected ({pendingCount} pending onboarding — won't block go-live).")
                : string.Create(CultureInfo.InvariantCulture, $"{items.Count} vendor(s) connected.")
            : attestedNone
                ? "Confirmed no outside vendors needed."
                : "Invite at least one preferred vendor—or confirm that you don't use outside vendors.";

        var (isOwner, canEdit, _) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);

        return SetupResult.Ok(new SetupVendorsOverviewDto(
            TenantId: tenant.Id,
            VenueName: tenant.Name,
            VenueSlug: tenant.Slug,
            IsOwner: isOwner,
            CanEdit: canEdit,
            CanApproveVendors: CanApproveVendors(isOwner, canEdit),
            AllowPendingVendorsAtGoLive: _policyOptions.AllowPendingVendorsAtGoLive,
            AttestedNoOutsideVendors: attestedNone,
            AttestedAtUtc: attestedNone ? stepState?.CompletedAtUtc : null,
            AttestationNote: attestedNone ? stepState?.AttestationNote : null,
            IsStepComplete: isStepComplete,
            StepCompletionNote: completionNote,
            TotalVendorCount: items.Count,
            ApprovedVendorCount: approvedCount,
            PendingVendorCount: pendingCount,
            TotalOfferingsCount: items.Sum(i => i.TotalOfferingsCount),
            VerifiedDocumentsCount: items.Sum(i => i.Compliance.VerifiedDocuments),
            Vendors: items));
    }

    private static SetupVendorComplianceSummaryDto BuildComplianceSummary(List<VendorDocumentDto> docs)
    {
        if (docs.Count == 0)
        {
            return new SetupVendorComplianceSummaryDto(0, 0, 0, 0, "NotUploaded", "No documents uploaded");
        }

        var verified = docs.Count(d => string.Equals(d.VerificationStatus, VendorDocumentStatuses.Verified, StringComparison.Ordinal));
        var pending = docs.Count(d => string.Equals(d.VerificationStatus, VendorDocumentStatuses.Uploaded, StringComparison.Ordinal));
        var issues = docs.Count(d =>
            string.Equals(d.VerificationStatus, VendorDocumentStatuses.Rejected, StringComparison.Ordinal)
            || string.Equals(d.VerificationStatus, VendorDocumentStatuses.Expired, StringComparison.Ordinal));

        if (issues > 0)
        {
            return new SetupVendorComplianceSummaryDto(
                docs.Count, verified, pending, issues, "NeedsAttention",
                string.Create(CultureInfo.InvariantCulture, $"{issues} rejected/expired"));
        }

        if (pending > 0)
        {
            return new SetupVendorComplianceSummaryDto(
                docs.Count, verified, pending, issues, "PendingReview",
                string.Create(CultureInfo.InvariantCulture, $"{pending} awaiting verification"));
        }

        return new SetupVendorComplianceSummaryDto(
            docs.Count, verified, pending, issues, "Verified",
            string.Create(CultureInfo.InvariantCulture, $"{verified} verified"));
    }

    private static string BuildReadinessLabel(VenueVendorSummaryDto vendor, int offeringsCount) =>
        vendor.ApprovalStatus switch
        {
            VenueVendorApprovalStatuses.Approved when vendor.IsVisibleOnStorefront && offeringsCount > 0 =>
                "Ready on Storefront",
            VenueVendorApprovalStatuses.Approved =>
                "Approved (add offerings when ready)",
            VenueVendorApprovalStatuses.PendingSetup =>
                "Awaiting Owner Approval",
            VenueVendorApprovalStatuses.Invited =>
                "Invite Sent — Pending Acceptance",
            VenueVendorApprovalStatuses.Suspended =>
                "Suspended",
            _ => vendor.ApprovalStatus
        };

    private bool TryGetTenantId(out Guid tenantId)
    {
        if (_tenantContext.IsResolved && !_tenantContext.IsPlatformRoot && _tenantContext.TenantId.HasValue)
        {
            tenantId = _tenantContext.TenantId.Value;
            return true;
        }

        tenantId = Guid.Empty;
        return false;
    }

    private bool CanApproveVendors(bool isOwner, bool canEdit) =>
        isOwner || (_policyOptions.StaffCanCommitOwnerActions && canEdit);

    private async Task<(bool IsOwner, bool CanEdit, string ActorRole)> ResolveActorCapabilitiesAsync(
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        if (_currentUserService.IsAdministrator)
        {
            return (IsOwner: true, CanEdit: true, ActorRole: AppRoles.Administrator);
        }

        if (!_currentUserService.UserId.HasValue)
        {
            return (IsOwner: false, CanEdit: false, ActorRole: "Unknown");
        }

        var membership = await _membershipService.GetMembershipAsync(
            _currentUserService.UserId.Value,
            tenantId,
            cancellationToken);

        if (membership is null || !membership.IsActive)
        {
            return (IsOwner: false, CanEdit: false, ActorRole: "None");
        }

        return (
            IsOwner: VenueMembershipRoles.IsOwner(membership.Role),
            CanEdit: VenueMembershipRoles.CanWrite(membership.Role),
            ActorRole: membership.Role);
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Invited vendor {VenueVendorId} from setup checklist for tenant {TenantId}")]
    private static partial void LogVendorInvitedFromSetup(ILogger logger, Guid tenantId, Guid venueVendorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Approved vendor {VenueVendorId} from setup checklist for tenant {TenantId}")]
    private static partial void LogVendorApprovedFromSetup(ILogger logger, Guid tenantId, Guid venueVendorId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Recorded 'no outside vendors' attestation for tenant {TenantId}")]
    private static partial void LogNoOutsideVendorsAttested(ILogger logger, Guid tenantId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cleared 'no outside vendors' attestation for tenant {TenantId}")]
    private static partial void LogNoOutsideVendorsCleared(ILogger logger, Guid tenantId);
}

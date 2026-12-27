using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed class SharedVendorRelationshipService : ISharedVendorRelationshipService
{
    public const string PerVenueVerificationNotice =
        "Vendor compliance documents are visible across linked locations, while document verification and venue approval remain strictly per venue.";

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly TimeProvider _timeProvider;

    public SharedVendorRelationshipService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _timeProvider = timeProvider;
    }

    public async Task<VendorResult<IReadOnlyList<SiblingVenueVendorCandidateDto>>> GetSiblingApprovedVendorsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VendorResult.Fail<IReadOnlyList<SiblingVenueVendorCandidateDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VendorResult.Fail<IReadOnlyList<SiblingVenueVendorCandidateDto>>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        var currentTenantId = _tenantContext.TenantId.Value;
        var accessibleVenues = await _membershipService.GetUserVenuesAsync(
            _currentUserService.UserId.Value,
            includeInactiveTenants: false,
            cancellationToken);

        var siblingTenantIds = accessibleVenues
            .Where(v => v.TenantId != currentTenantId)
            .Select(v => v.TenantId)
            .Distinct()
            .ToList();

        if (siblingTenantIds.Count == 0)
        {
            return VendorResult.Ok<IReadOnlyList<SiblingVenueVendorCandidateDto>>([]);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var alreadyActiveAccountIds = (await dbContext.VenueVendors
            .AsNoTracking()
            .Where(v => v.ApprovalStatus != VenueVendorApprovalStatuses.Removed)
            .Select(v => v.VendorAccountId)
            .ToListAsync(cancellationToken)).ToHashSet();

        var siblingVendors = await dbContext.VenueVendors
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .Include(v => v.Tenant)
            .Where(v => siblingTenantIds.Contains(v.TenantId)
                        && v.ApprovalStatus == VenueVendorApprovalStatuses.Approved
                        && v.VendorAccount != null
                        && v.Tenant != null)
            .ToListAsync(cancellationToken);

        var eligible = siblingVendors
            .Where(v => !alreadyActiveAccountIds.Contains(v.VendorAccountId))
            .GroupBy(v => v.VendorAccountId)
            .Select(g => g.OrderByDescending(v => v.ApprovedAtUtc ?? v.CreatedAtUtc).First())
            .ToList();

        if (eligible.Count == 0)
        {
            return VendorResult.Ok<IReadOnlyList<SiblingVenueVendorCandidateDto>>([]);
        }

        var sourceVendorIds = eligible.Select(v => v.Id).ToList();
        var accountIds = eligible.Select(v => v.VendorAccountId).ToList();

        var offeringCounts = await dbContext.VendorOfferings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(o => sourceVendorIds.Contains(o.VenueVendorId) && o.IsActive)
            .GroupBy(o => o.VenueVendorId)
            .Select(g => new { VenueVendorId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.VenueVendorId, x => x.Count, cancellationToken);

        var docCounts = await dbContext.VendorDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(d => d.VenueVendor)
            .Where(d => d.VenueVendor != null
                        && accountIds.Contains(d.VenueVendor.VendorAccountId)
                        && siblingTenantIds.Contains(d.TenantId))
            .GroupBy(d => d.VenueVendor!.VendorAccountId)
            .Select(g => new { VendorAccountId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.VendorAccountId, x => x.Count, cancellationToken);

        var results = eligible
            .OrderBy(v => v.VendorAccount!.BusinessName, StringComparer.OrdinalIgnoreCase)
            .Select(v => new SiblingVenueVendorCandidateDto(
                SourceVenueVendorId: v.Id,
                SourceTenantId: v.TenantId,
                SourceVenueName: v.Tenant!.Name,
                VendorAccountId: v.VendorAccountId,
                BusinessName: v.VendorAccount!.BusinessName,
                ContactName: v.VendorAccount.ContactName,
                Email: v.VendorAccount.Email,
                PrimaryCategory: v.PrimaryCategory,
                HasLoginAccount: v.VendorAccount.UserId.HasValue,
                ActiveOfferingsCount: offeringCounts.GetValueOrDefault(v.Id),
                DocumentCount: docCounts.GetValueOrDefault(v.VendorAccountId),
                ApprovedAtUtc: v.ApprovedAtUtc))
            .ToList();

        return VendorResult.Ok<IReadOnlyList<SiblingVenueVendorCandidateDto>>(results);
    }

    public async Task<VendorResult<ApproveSiblingVendorResponse>> LinkOrApproveFromSiblingVenueAsync(
        ApproveSiblingVendorRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VendorResult.Fail<ApproveSiblingVendorResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return VendorResult.Fail<ApproveSiblingVendorResponse>(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.");
        }

        var currentTenantId = _tenantContext.TenantId.Value;
        var currentUserId = _currentUserService.UserId.Value;

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var sourceVendor = await dbContext.VenueVendors
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(v => v.Id == request.SourceVenueVendorId, cancellationToken);

        if (sourceVendor is null || sourceVendor.VendorAccount is null)
        {
            return VendorResult.Fail<ApproveSiblingVendorResponse>(
                StatusCodes.Status404NotFound,
                "Source vendor relationship was not found.");
        }

        if (sourceVendor.TenantId == currentTenantId)
        {
            return VendorResult.Fail<ApproveSiblingVendorResponse>(
                StatusCodes.Status400BadRequest,
                "Source vendor already belongs to the active venue.");
        }

        // Strict cross-owner isolation: caller must be a member of the source sibling venue (or Platform Admin).
        if (!_currentUserService.IsAdministrator)
        {
            var canSeeSource = await _membershipService.HasAccessAsync(
                currentUserId,
                sourceVendor.TenantId,
                VenueMembershipRoles.ReadOnly,
                cancellationToken);

            if (!canSeeSource)
            {
                return VendorResult.Fail<ApproveSiblingVendorResponse>(
                    StatusCodes.Status403Forbidden,
                    "You can only pre-fill vendors approved at your own sibling locations.");
            }
        }

        if (!string.Equals(sourceVendor.ApprovalStatus, VenueVendorApprovalStatuses.Approved, StringComparison.Ordinal))
        {
            return VendorResult.Fail<ApproveSiblingVendorResponse>(
                StatusCodes.Status400BadRequest,
                "Only vendors approved at a sibling location can be pre-filled via this shortcut.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var existingAtTarget = await dbContext.VenueVendors
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(v => v.VendorAccountId == sourceVendor.VendorAccountId, cancellationToken);

        if (existingAtTarget is not null
            && !string.Equals(existingAtTarget.ApprovalStatus, VenueVendorApprovalStatuses.Removed, StringComparison.Ordinal))
        {
            return VendorResult.Fail<ApproveSiblingVendorResponse>(
                StatusCodes.Status409Conflict,
                "This vendor already has an active relationship at the current venue.");
        }

        var targetStatus = request.ApproveImmediately
            ? VenueVendorApprovalStatuses.Approved
            : VenueVendorApprovalStatuses.PendingSetup;
        var visibleOnStorefront = request.ApproveImmediately && request.MakeVisibleOnStorefront;
        var loadInNotes = string.IsNullOrWhiteSpace(request.LoadInNotesOverride)
            ? sourceVendor.LoadInNotes
            : request.LoadInNotesOverride.Trim();

        VenueVendor targetVendor;
        if (existingAtTarget is not null)
        {
            targetVendor = existingAtTarget;
            targetVendor.PrimaryCategory = sourceVendor.PrimaryCategory;
            targetVendor.ApprovalStatus = targetStatus;
            targetVendor.DisplayNameOverride = sourceVendor.DisplayNameOverride;
            targetVendor.DescriptionOverride = sourceVendor.DescriptionOverride;
            targetVendor.PhotoUrlsJson = sourceVendor.PhotoUrlsJson;
            targetVendor.LoadInNotes = loadInNotes;
            targetVendor.ManagedByVenue = sourceVendor.ManagedByVenue;
            targetVendor.IsVisibleOnStorefront = visibleOnStorefront;
            targetVendor.ApprovedAtUtc = request.ApproveImmediately ? nowUtc : null;
            targetVendor.ApprovedByUserId = request.ApproveImmediately ? currentUserId : null;
            targetVendor.SuspendedOrRemovedAtUtc = null;
            targetVendor.UpdatedAtUtc = nowUtc;
        }
        else
        {
            // Reuse the EXACT existing VendorAccountId — no duplicate ApplicationUser or VendorAccount.
            targetVendor = new VenueVendor
            {
                Id = Guid.NewGuid(),
                TenantId = currentTenantId,
                VendorAccountId = sourceVendor.VendorAccountId,
                PrimaryCategory = sourceVendor.PrimaryCategory,
                ApprovalStatus = targetStatus,
                DisplayNameOverride = sourceVendor.DisplayNameOverride,
                DescriptionOverride = sourceVendor.DescriptionOverride,
                PhotoUrlsJson = sourceVendor.PhotoUrlsJson,
                LoadInNotes = loadInNotes,
                ManagedByVenue = sourceVendor.ManagedByVenue,
                IsVisibleOnStorefront = visibleOnStorefront,
                ApprovedAtUtc = request.ApproveImmediately ? nowUtc : null,
                ApprovedByUserId = request.ApproveImmediately ? currentUserId : null,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };
            dbContext.VenueVendors.Add(targetVendor);
        }

        var copiedOfferings = 0;
        if (request.CopyOfferings)
        {
            var sourceOfferings = await dbContext.VendorOfferings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(o => o.VenueVendorId == sourceVendor.Id && o.IsActive)
                .OrderBy(o => o.SortOrder)
                .ToListAsync(cancellationToken);

            foreach (var srcOffering in sourceOfferings)
            {
                dbContext.VendorOfferings.Add(new VendorOffering
                {
                    Id = Guid.NewGuid(),
                    TenantId = currentTenantId,
                    VenueVendorId = targetVendor.Id,
                    Name = srcOffering.Name,
                    Description = srcOffering.Description,
                    Category = srcOffering.Category,
                    PricingModel = srcOffering.PricingModel,
                    UnitPriceCents = srcOffering.UnitPriceCents,
                    MinimumGuestCount = srcOffering.MinimumGuestCount,
                    MinimumChargeCents = srcOffering.MinimumChargeCents,
                    MaxQuantity = srcOffering.MaxQuantity,
                    LeadTimeDays = srcOffering.LeadTimeDays,
                    FinalCountDeadlineDaysBeforeEvent = srcOffering.FinalCountDeadlineDaysBeforeEvent,
                    CapacityNote = srcOffering.CapacityNote,
                    IsVisibleOnStorefront = visibleOnStorefront && srcOffering.IsVisibleOnStorefront,
                    IsActive = true,
                    SortOrder = srcOffering.SortOrder,
                    CreatedAtUtc = nowUtc,
                    UpdatedAtUtc = nowUtc
                });
                copiedOfferings++;
            }
        }

        var carriedDocs = 0;
        if (request.CopyDocumentsForVerification)
        {
            var sourceDocs = await dbContext.VendorDocuments
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(d => d.VenueVendorId == sourceVendor.Id
                            && d.CredentialScope == VendorCredentialScopes.Company)
                .ToListAsync(cancellationToken);

            var existingStorageKeys = (await dbContext.VendorDocuments
                .AsNoTracking()
                .Where(d => d.VenueVendorId == targetVendor.Id)
                .Select(d => d.StorageKey)
                .ToListAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var srcDoc in sourceDocs)
            {
                if (!existingStorageKeys.Add(srcDoc.StorageKey))
                {
                    continue;
                }

                // Carry over the vendor-owned document file reference, resetting verification status to Uploaded
                // so the new location performs its own explicit per-venue verification (e.g., additional-insured check).
                dbContext.VendorDocuments.Add(new VendorDocument
                {
                    Id = Guid.NewGuid(),
                    TenantId = currentTenantId,
                    VenueVendorId = targetVendor.Id,
                    VendorRosterPersonId = null,
                    DocumentType = srcDoc.DocumentType,
                    CustomTypeLabel = srcDoc.CustomTypeLabel,
                    CredentialScope = srcDoc.CredentialScope,
                    OriginalFileName = srcDoc.OriginalFileName,
                    ContentType = srcDoc.ContentType,
                    StorageKey = srcDoc.StorageKey,
                    ExpiresOn = srcDoc.ExpiresOn,
                    VerificationStatus = VendorDocumentStatuses.Uploaded,
                    VerificationChecklistJson = "{}",
                    RejectionReason = null,
                    UploadedByUserId = srcDoc.UploadedByUserId ?? currentUserId,
                    UploadedAtUtc = srcDoc.UploadedAtUtc,
                    VerifiedByUserId = null,
                    VerifiedAtUtc = null
                });
                carriedDocs++;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var summary = MapSummary(targetVendor, sourceVendor.VendorAccount);
        return VendorResult.Ok(
            new ApproveSiblingVendorResponse(
                VenueVendor: summary,
                OfferingsCopiedCount: copiedOfferings,
                DocumentsCarriedOverCount: carriedDocs,
                VerificationNote: PerVenueVerificationNotice),
            StatusCodes.Status201Created);
    }

    public async Task<VendorResult<IReadOnlyList<SharedVendorDocumentViewDto>>> GetSharedVendorDocumentsAsync(
        Guid venueVendorId,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return VendorResult.Fail<IReadOnlyList<SharedVendorDocumentViewDto>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var currentTenantId = _tenantContext.TenantId.Value;
        HashSet<Guid> callerTenantIds = [currentTenantId];
        var isPlatformAdmin = _currentUserService.IsAdministrator;
        if (!isPlatformAdmin && _currentUserService.UserId.HasValue)
        {
            var accessible = await _membershipService.GetUserVenuesAsync(
                _currentUserService.UserId.Value,
                includeInactiveTenants: true,
                cancellationToken);
            foreach (var v in accessible)
            {
                callerTenantIds.Add(v.TenantId);
            }
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        // Current venue must have an active relationship with this vendor (global query filter scopes to currentTenantId).
        var currentVendor = await dbContext.VenueVendors
            .AsNoTracking()
            .Include(v => v.VendorAccount)
            .FirstOrDefaultAsync(
                v => v.Id == venueVendorId && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                cancellationToken);

        if (currentVendor is null || currentVendor.VendorAccount is null)
        {
            return VendorResult.Fail<IReadOnlyList<SharedVendorDocumentViewDto>>(
                StatusCodes.Status404NotFound,
                "Vendor not found for this venue.");
        }

        var accountId = currentVendor.VendorAccountId;
        var allDocsForAccount = await dbContext.VendorDocuments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(d => d.VenueVendor)
            .ThenInclude(v => v!.Tenant)
            .Where(d => d.VenueVendor != null
                        && d.VenueVendor.VendorAccountId == accountId
                        && d.VenueVendor.ApprovalStatus != VenueVendorApprovalStatuses.Removed)
            .ToListAsync(cancellationToken);

        var dtos = allDocsForAccount
            .OrderByDescending(d => d.TenantId == currentTenantId)
            .ThenByDescending(d => d.UploadedAtUtc)
            .Select(d =>
            {
                var isSameOwnerOrAdmin = isPlatformAdmin || callerTenantIds.Contains(d.TenantId);
                return new SharedVendorDocumentViewDto(
                    DocumentId: d.Id,
                    SourceTenantId: isSameOwnerOrAdmin ? d.TenantId : Guid.Empty,
                    SourceVenueName: isSameOwnerOrAdmin
                        ? (d.VenueVendor?.Tenant?.Name ?? string.Empty)
                        : "Vendor-Submitted Document",
                    VendorAccountId: accountId,
                    BusinessName: currentVendor.VendorAccount.BusinessName,
                    DocumentType: d.DocumentType,
                    CustomTypeLabel: d.CustomTypeLabel,
                    OriginalFileName: d.OriginalFileName,
                    ContentType: d.ContentType,
                    ExpiresOn: d.ExpiresOn,
                    VerificationStatus: isSameOwnerOrAdmin ? d.VerificationStatus : VendorDocumentStatuses.Uploaded,
                    IsCurrentVenueDocument: d.TenantId == currentTenantId,
                    UploadedAtUtc: d.UploadedAtUtc);
            })
            .ToList();

        return VendorResult.Ok<IReadOnlyList<SharedVendorDocumentViewDto>>(dtos);
    }

    private static VenueVendorSummaryDto MapSummary(VenueVendor v, VendorAccount account)
    {
        IReadOnlyList<string> photoUrls;
        try
        {
            photoUrls = JsonSerializer.Deserialize<List<string>>(v.PhotoUrlsJson) ?? [];
        }
        catch (JsonException)
        {
            photoUrls = [];
        }

        var displayName = !string.IsNullOrWhiteSpace(v.DisplayNameOverride)
            ? v.DisplayNameOverride
            : account.BusinessName;
        var effectiveDesc = !string.IsNullOrWhiteSpace(v.DescriptionOverride)
            ? v.DescriptionOverride
            : account.Description;

        return new VenueVendorSummaryDto(
            Id: v.Id,
            VendorAccountId: account.Id,
            HasLoginAccount: account.UserId.HasValue,
            BusinessName: account.BusinessName,
            DisplayName: displayName,
            ContactName: account.ContactName,
            Email: account.Email,
            Phone: account.Phone,
            WebsiteUrl: account.WebsiteUrl,
            Description: account.Description,
            EffectiveDescription: effectiveDesc,
            LogoUrl: account.LogoUrl,
            PrimaryCategory: v.PrimaryCategory,
            ApprovalStatus: v.ApprovalStatus,
            DisplayNameOverride: v.DisplayNameOverride,
            DescriptionOverride: v.DescriptionOverride,
            PhotoUrls: photoUrls,
            LoadInNotes: v.LoadInNotes,
            ManagedByVenue: v.ManagedByVenue,
            IsVisibleOnStorefront: v.IsVisibleOnStorefront,
            ApprovedAtUtc: v.ApprovedAtUtc,
            SuspendedOrRemovedAtUtc: v.SuspendedOrRemovedAtUtc,
            CreatedAtUtc: v.CreatedAtUtc,
            UpdatedAtUtc: v.UpdatedAtUtc,
            LatestInvite: null);
    }
}

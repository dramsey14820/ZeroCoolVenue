using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupGoLiveService : ISetupGoLiveService
{
    private const int MaxSubmissionNoteLength = 2000;

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly ISetupChecklistService _checklistService;
    private readonly ISetupLanguagesService _languagesService;
    private readonly ITenantResolver _tenantResolver;
    private readonly INotificationService _notificationService;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly NotificationOptions _notificationOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SetupGoLiveService> _logger;

    public SetupGoLiveService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        ISetupChecklistService checklistService,
        ISetupLanguagesService languagesService,
        ITenantResolver tenantResolver,
        INotificationService notificationService,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        IOptions<NotificationOptions> notificationOptions,
        TimeProvider timeProvider,
        ILogger<SetupGoLiveService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(checklistService);
        ArgumentNullException.ThrowIfNull(languagesService);
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(notificationOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _checklistService = checklistService;
        _languagesService = languagesService;
        _tenantResolver = tenantResolver;
        _notificationService = notificationService;
        _policyOptions = policyOptions.Value;
        _notificationOptions = notificationOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<SetupGoLiveOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupGoLiveOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var checklistResult = await _checklistService.GetChecklistAsync(cancellationToken);
        if (!checklistResult.Succeeded || checklistResult.Value is null)
        {
            return SetupResult.Fail<SetupGoLiveOverviewDto>(
                checklistResult.StatusCode,
                checklistResult.ErrorMessage ?? "Unable to load setup checklist.");
        }

        var languagesResult = await _languagesService.GetOverviewAsync(cancellationToken);
        var languagesOverview = languagesResult.Succeeded ? languagesResult.Value : null;

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var overview = await BuildOverviewAsync(
            dbContext,
            tenantId,
            checklistResult.Value,
            languagesOverview,
            cancellationToken);

        return overview is null
            ? SetupResult.Fail<SetupGoLiveOverviewDto>(StatusCodes.Status404NotFound, "Venue tenant was not found.")
            : SetupResult.Ok(overview);
    }

    public async Task<SetupResult<RequestGoLiveResponse>> RequestGoLiveAsync(
        RequestGoLiveRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<RequestGoLiveResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (isOwner, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        var canCommit = isOwner || (_policyOptions.StaffCanCommitOwnerActions && canEdit);
        if (!canCommit)
        {
            return SetupResult.Fail<RequestGoLiveResponse>(
                StatusCodes.Status403Forbidden,
                "Only a Venue Owner can submit a go-live request.");
        }

        var checklistResult = await _checklistService.GetChecklistAsync(cancellationToken);
        if (!checklistResult.Succeeded || checklistResult.Value is null)
        {
            return SetupResult.Fail<RequestGoLiveResponse>(
                checklistResult.StatusCode,
                checklistResult.ErrorMessage ?? "Unable to load setup checklist.");
        }

        var languagesResult = await _languagesService.GetOverviewAsync(cancellationToken);
        var languagesOverview = languagesResult.Succeeded ? languagesResult.Value : null;

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var overview = await BuildOverviewAsync(
            dbContext,
            tenantId,
            checklistResult.Value,
            languagesOverview,
            cancellationToken);

        if (overview is null)
        {
            return SetupResult.Fail<RequestGoLiveResponse>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        if (overview.HasPendingReview)
        {
            return SetupResult.Fail<RequestGoLiveResponse>(
                StatusCodes.Status409Conflict,
                "A go-live review request is already pending for this venue.");
        }

        if (overview.Blockers.Count > 0)
        {
            var blockerNames = string.Join(", ", overview.Blockers.Select(b => b.Title));
            return SetupResult.Fail<RequestGoLiveResponse>(
                StatusCodes.Status400BadRequest,
                $"Complete all required steps before requesting go-live: {blockerNames}.");
        }

        var tenant = await dbContext.Tenants
            .Include(t => t.Domains)
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<RequestGoLiveResponse>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var progress = await SetupGoLivePublishingHelper.EnsureProgressRowAsync(
            dbContext,
            tenant,
            nowUtc,
            cancellationToken);

        var submissionNote = SetupGoLivePublishingHelper.NormalizeOptional(request?.SubmissionNote, MaxSubmissionNoteLength);
        var snapshotPayload = new GoLiveChecklistSnapshotPayload(
            ProgressPercent: overview.ProgressPercent,
            CompletedApplicableCount: overview.CompletedApplicableCount,
            TotalApplicableCount: overview.TotalApplicableCount,
            ContractDeferred: overview.ContractDeferred,
            PendingVendorCount: overview.PendingVendorCount,
            TranslationNeededCount: overview.TranslationNeededCount,
            PlaceholderWarningCount: overview.PlaceholderWarningCount,
            RemainingRecommendedCount: overview.RemainingRecommendedCount,
            SubmissionNote: submissionNote,
            Warnings: overview.Warnings);

        var snapshotJson = SetupGoLivePublishingHelper.SerializeSnapshot(snapshotPayload);
        var effectiveGateMode = overview.EffectiveGateMode;
        var requiresReview = overview.RequiresPlatformReviewOnNextGoLive;

        GoLiveReview review;
        bool wentLiveImmediately;

        if (!requiresReview)
        {
            wentLiveImmediately = true;
            var autoNote = string.IsNullOrWhiteSpace(submissionNote)
                ? "Auto-approved per active go-live gate policy."
                : $"Auto-approved per active go-live gate policy. Owner note: {submissionNote}";

            review = new GoLiveReview
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                RequestedByUserId = _currentUserService.UserId,
                RequestedAtUtc = nowUtc,
                Decision = GoLiveReviewDecisions.Approved,
                DecidedByUserId = _currentUserService.UserId,
                DecidedAtUtc = nowUtc,
                Note = SetupGoLivePublishingHelper.NormalizeOptional(autoNote, MaxSubmissionNoteLength),
                GateModeApplied = effectiveGateMode,
                ChecklistSnapshotJson = snapshotJson
            };
            dbContext.GoLiveReviews.Add(review);

            await SetupGoLivePublishingHelper.PublishTenantForGoLiveAsync(
                dbContext,
                tenant,
                progress,
                effectiveGateMode,
                _currentUserService.UserId,
                _currentUserService.FullName,
                actorRole,
                nowUtc,
                cancellationToken);

            dbContext.SetupAuditEntries.Add(new SetupAuditEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ActorUserId = _currentUserService.UserId,
                ActorRole = actorRole,
                IsAdminAssist = _currentUserService.IsAdministrator,
                Action = "GoLiveAutoApproved",
                TargetType = "GoLiveReview",
                TargetKey = review.Id.ToString("N"),
                Summary = $"Venue went live immediately under '{effectiveGateMode}' gate mode.",
                MetadataJson = JsonSerializer.Serialize(new { effectiveGateMode, warningCount = overview.Warnings.Count }),
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);
            SetupGoLivePublishingHelper.EvictTenantCaches(_tenantResolver, tenant);

            var ownerEmail = await SetupGoLivePublishingHelper.ResolveOwnerNotificationEmailAsync(dbContext, tenant, cancellationToken);
            if (!string.IsNullOrWhiteSpace(ownerEmail))
            {
                await DispatchOwnerApprovedNotificationAsync(tenant, ownerEmail, review.Note, cancellationToken);
            }

            var slugLog = tenant.Slug;
            LogGoLiveAutoApproved(_logger, slugLog, effectiveGateMode);
        }
        else
        {
            wentLiveImmediately = false;
            review = new GoLiveReview
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                RequestedByUserId = _currentUserService.UserId,
                RequestedAtUtc = nowUtc,
                Decision = GoLiveReviewDecisions.Pending,
                GateModeApplied = effectiveGateMode,
                Note = submissionNote,
                ChecklistSnapshotJson = snapshotJson
            };
            dbContext.GoLiveReviews.Add(review);

            progress.State = SetupProgressStates.AwaitingReview;
            progress.GateModeApplied = effectiveGateMode;
            progress.LastActivityAtUtc = nowUtc;
            progress.UpdatedAtUtc = nowUtc;

            dbContext.SetupAuditEntries.Add(new SetupAuditEntry
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ActorUserId = _currentUserService.UserId,
                ActorRole = actorRole,
                IsAdminAssist = _currentUserService.IsAdministrator,
                Action = "GoLiveRequested",
                TargetType = "GoLiveReview",
                TargetKey = review.Id.ToString("N"),
                Summary = $"Submitted go-live review request under '{effectiveGateMode}' gate mode.",
                MetadataJson = JsonSerializer.Serialize(new { effectiveGateMode, warningCount = overview.Warnings.Count }),
                CreatedAtUtc = nowUtc
            });

            await dbContext.SaveChangesAsync(cancellationToken);

            await DispatchPlatformReviewRequestedNotificationsAsync(
                dbContext,
                tenant,
                overview.Warnings,
                submissionNote,
                cancellationToken);

            var slugLog = tenant.Slug;
            LogGoLiveRequested(_logger, slugLog, effectiveGateMode, overview.Warnings.Count);
        }

        var refreshedChecklist = await _checklistService.GetChecklistAsync(cancellationToken);
        var refreshedOverview = refreshedChecklist.Succeeded && refreshedChecklist.Value is not null
            ? await BuildOverviewAsync(dbContext, tenantId, refreshedChecklist.Value, languagesOverview, cancellationToken)
            : overview;

        var reviewDto = SetupGoLivePublishingHelper.MapReviewHistoryItem(review);
        return SetupResult.Ok(new RequestGoLiveResponse(
            WentLiveImmediately: wentLiveImmediately,
            SetupState: progress.State,
            EffectiveGateMode: effectiveGateMode,
            Review: reviewDto,
            Overview: refreshedOverview ?? overview));
    }

    private async Task<SetupGoLiveOverviewDto?> BuildOverviewAsync(
        AppDbContext dbContext,
        Guid tenantId,
        SetupChecklistSummaryDto checklist,
        SetupLanguagesOverviewDto? languagesOverview,
        CancellationToken cancellationToken)
    {
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
        if (tenant is null)
        {
            return null;
        }

        var progress = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId, cancellationToken);

        var reviews = (await dbContext.GoLiveReviews
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId)
            .ToListAsync(cancellationToken))
            .OrderByDescending(r => r.RequestedAtUtc)
            .ToList();

        var pendingVendorCount = await dbContext.VenueVendors
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(
                v => v.TenantId == tenantId
                     && v.ApprovalStatus != VenueVendorApprovalStatuses.Approved
                     && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                cancellationToken);

        var unconfirmedSamplePhotoCount = await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(
                m => m.TenantId == tenantId && m.IsPublished && m.IsSample && m.StockConfirmedAtUtc == null,
                cancellationToken);

        var sampleOrDraftPackageCount = await dbContext.EventPackages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(p => p.TenantId == tenantId && (p.IsSample || p.IsDraft), cancellationToken);

        var stripeConnection = await dbContext.VenueStripeConnections
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);

        var contractDeferred = progress?.ContractDeferred ?? false;
        var translationNeededCount = languagesOverview?.TotalTranslationNeededCount ?? 0;
        var placeholderCopyCount = languagesOverview?.PlaceholderCopyWarningCount ?? 0;
        var totalPlaceholderCount = unconfirmedSamplePhotoCount + sampleOrDraftPackageCount + placeholderCopyCount;

        var blockers = new List<SetupGoLiveBlockerDto>();
        foreach (var step in checklist.Steps)
        {
            if (string.Equals(step.StepKey, SetupStepKeys.ReviewGoLive, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(step.Classification, SetupStepClassifications.Required, StringComparison.Ordinal)
                && !string.Equals(step.Status, SetupStepStatuses.Complete, StringComparison.Ordinal)
                && !string.Equals(step.Status, SetupStepStatuses.NotAvailableYet, StringComparison.Ordinal))
            {
                blockers.Add(new SetupGoLiveBlockerDto(
                    StepKey: step.StepKey,
                    Title: step.Title,
                    Reason: step.BlockedReason ?? step.SummaryNote ?? "Required step is not yet complete.",
                    RouteHref: step.RouteHref));
            }
        }

        var warnings = new List<SetupGoLiveWarningDto>();

        if (contractDeferred)
        {
            if (!_policyOptions.AllowDeferredContractAtGoLive)
            {
                blockers.Add(new SetupGoLiveBlockerDto(
                    SetupStepKeys.Contract,
                    "Rental Contract Template",
                    "Current platform policy requires a rental contract upload before going live.",
                    "/admin/setup/contract"));
            }
            else
            {
                warnings.Add(new SetupGoLiveWarningDto(
                    SetupGoLiveWarningCategories.Contract,
                    "Warning",
                    "Rental contract deferred",
                    "You deferred uploading your rental contract template. You can upload it anytime after going live.",
                    "/admin/setup/contract"));
            }
        }

        if (pendingVendorCount > 0)
        {
            if (!_policyOptions.AllowPendingVendorsAtGoLive)
            {
                blockers.Add(new SetupGoLiveBlockerDto(
                    SetupStepKeys.Vendors,
                    "Preferred Vendors",
                    string.Create(CultureInfo.InvariantCulture, $"{pendingVendorCount} vendor(s) are still pending approval."),
                    "/admin/setup/vendors"));
            }
            else
            {
                warnings.Add(new SetupGoLiveWarningDto(
                    SetupGoLiveWarningCategories.Vendors,
                    "Warning",
                    string.Create(CultureInfo.InvariantCulture, $"{pendingVendorCount} vendor(s) still pending onboarding"),
                    "Pending vendors will remain hidden from public visitors until approved; they do not block go-live.",
                    "/admin/setup/vendors"));
            }
        }

        if (translationNeededCount > 0)
        {
            if (_policyOptions.BlockGoLiveOnMissingTranslations)
            {
                blockers.Add(new SetupGoLiveBlockerDto(
                    SetupStepKeys.Languages,
                    "Site Languages",
                    string.Create(CultureInfo.InvariantCulture, $"{translationNeededCount} content area(s) still need translation."),
                    "/admin/setup/languages"));
            }
            else
            {
                warnings.Add(new SetupGoLiveWarningDto(
                    SetupGoLiveWarningCategories.Translations,
                    "Warning",
                    string.Create(CultureInfo.InvariantCulture, $"{translationNeededCount} content area(s) marked translation needed"),
                    "Visitors browsing untranslated sections will see your English default copy until translations are published.",
                    "/admin/setup/languages"));
            }
        }

        if (totalPlaceholderCount > 0)
        {
            warnings.Add(new SetupGoLiveWarningDto(
                SetupGoLiveWarningCategories.Placeholders,
                "Warning",
                string.Create(CultureInfo.InvariantCulture, $"{totalPlaceholderCount} sample or placeholder item(s) still present"),
                "Review remaining sample photos, draft/sample packages, or placeholder copy before or shortly after launch.",
                "/admin/setup/design"));
        }

        if (checklist.RecommendedRemainingCount > 0)
        {
            warnings.Add(new SetupGoLiveWarningDto(
                SetupGoLiveWarningCategories.RecommendedSteps,
                "Info",
                string.Create(CultureInfo.InvariantCulture, $"{checklist.RecommendedRemainingCount} recommended step(s) still unaddressed"),
                "Recommended steps improve visitor trust and conversions but do not block launch.",
                "/admin/setup"));
        }

        if (stripeConnection is not null
            && string.Equals(stripeConnection.State, StripeConnectionStates.Connected, StringComparison.Ordinal)
            && !stripeConnection.IsLiveMode)
        {
            warnings.Add(new SetupGoLiveWarningDto(
                SetupGoLiveWarningCategories.PaymentsMode,
                "Info",
                "Stripe is connected in Test Mode",
                "No real customer cards will be charged until live Stripe credentials are active.",
                "/admin/setup/payments"));
        }

        var previewLinks = BuildPreviewLinks(languagesOverview);
        var effectiveGateMode = SetupChecklistService.ResolveEffectiveGoLiveGateMode(tenant, _policyOptions);
        var platformDefaultGateMode = GoLiveGateModes.IsValid(_policyOptions.DefaultGoLiveGateMode)
            ? _policyOptions.DefaultGoLiveGateMode.Trim()
            : GoLiveGateModes.FirstGoLiveOnly;

        var hasPreviouslyGoneLive = tenant.IsSitePublished || progress?.GoLiveAtUtc.HasValue == true;
        var requiresReviewOnNextGoLive = effectiveGateMode switch
        {
            GoLiveGateModes.ReviewRequired => true,
            GoLiveGateModes.AutoApprove => false,
            _ => !hasPreviouslyGoneLive
        };

        var history = reviews.Select(SetupGoLivePublishingHelper.MapReviewHistoryItem).ToList();
        var latestReview = history.FirstOrDefault();
        var hasPendingReview = reviews.Any(r => string.Equals(r.Decision, GoLiveReviewDecisions.Pending, StringComparison.Ordinal));

        var (isOwner, canEdit, _) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        var canCommit = isOwner || (_policyOptions.StaffCanCommitOwnerActions && canEdit);

        string? cannotRequestReason = null;
        if (!canCommit)
        {
            cannotRequestReason = "Only a Venue Owner can submit a go-live request.";
        }
        else if (hasPendingReview)
        {
            cannotRequestReason = "A go-live review request is already pending review.";
        }
        else if (blockers.Count > 0)
        {
            cannotRequestReason = "Complete all required steps above before requesting go-live.";
        }

        return new SetupGoLiveOverviewDto(
            TenantId: tenant.Id,
            VenueName: tenant.Name,
            VenueSlug: tenant.Slug,
            SetupState: checklist.State,
            IsSitePublished: tenant.IsSitePublished,
            SitePublishedAtUtc: tenant.SitePublishedAtUtc,
            GoLiveAtUtc: progress?.GoLiveAtUtc,
            ProgressPercent: checklist.ProgressPercent,
            CompletedApplicableCount: checklist.CompletedApplicableCount,
            TotalApplicableCount: checklist.TotalApplicableCount,
            EffectiveGateMode: effectiveGateMode,
            TenantGateModeOverride: tenant.GoLiveGateModeOverride,
            PlatformDefaultGateMode: platformDefaultGateMode,
            RequiresPlatformReviewOnNextGoLive: requiresReviewOnNextGoLive,
            IsOwner: isOwner,
            CanEdit: canEdit,
            CanRequestGoLive: cannotRequestReason is null,
            HasPendingReview: hasPendingReview,
            CannotRequestReason: cannotRequestReason,
            ContractDeferred: contractDeferred,
            PendingVendorCount: pendingVendorCount,
            TranslationNeededCount: translationNeededCount,
            PlaceholderWarningCount: totalPlaceholderCount,
            RemainingRecommendedCount: checklist.RecommendedRemainingCount,
            Blockers: blockers,
            Warnings: warnings,
            PreviewLinks: previewLinks,
            LatestReview: latestReview,
            ReviewHistory: history);
    }

    private static List<SetupGoLivePreviewLinkDto> BuildPreviewLinks(SetupLanguagesOverviewDto? languagesOverview)
    {
        if (languagesOverview is null || languagesOverview.SupportedLanguages.Count == 0)
        {
            return
            [
                new SetupGoLivePreviewLinkDto("en-US", "English (US)", string.Empty, "/?preview=true", true, false)
            ];
        }

        var enabled = languagesOverview.SupportedLanguages
            .Where(l => l.IsEnabled || l.IsDefault)
            .OrderByDescending(l => l.IsDefault)
            .ThenBy(l => l.EnglishName, StringComparer.OrdinalIgnoreCase)
            .Select(l =>
            {
                var prefix = l.IsDefault || string.IsNullOrWhiteSpace(l.UrlPrefix)
                    ? string.Empty
                    : l.UrlPrefix.Trim().Trim('/');
                var path = string.IsNullOrEmpty(prefix)
                    ? "/?preview=true"
                    : $"/{prefix}/?preview=true";
                return new SetupGoLivePreviewLinkDto(
                    CultureCode: l.CultureCode,
                    LanguageName: l.EnglishName,
                    UrlPrefix: prefix,
                    PreviewPath: path,
                    IsDefault: l.IsDefault,
                    IsRtl: l.IsRtl);
            })
            .ToList();

        if (enabled.Count == 0)
        {
            enabled.Add(new SetupGoLivePreviewLinkDto("en-US", "English (US)", string.Empty, "/?preview=true", true, false));
        }

        return enabled;
    }

    private async Task DispatchPlatformReviewRequestedNotificationsAsync(
        AppDbContext dbContext,
        Tenant tenant,
        IReadOnlyList<SetupGoLiveWarningDto> warnings,
        string? submissionNote,
        CancellationToken cancellationToken)
    {
        var adminEmails = await (
            from user in dbContext.Users.AsNoTracking()
            join userRole in dbContext.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
            join role in dbContext.Roles.AsNoTracking() on userRole.RoleId equals role.Id
            where user.IsActive
                  && role.Name == AppRoles.Administrator
                  && !string.IsNullOrWhiteSpace(user.Email)
            select user.Email!)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (adminEmails.Count == 0 && !string.IsNullOrWhiteSpace(_notificationOptions.DefaultFromEmail))
        {
            adminEmails.Add(_notificationOptions.DefaultFromEmail);
        }

        var warningsSummary = warnings.Count == 0
            ? "No warnings"
            : string.Join("; ", warnings.Select(w => w.Title));

        var tokens = new Dictionary<string, string>
        {
            ["VenueName"] = tenant.Name,
            ["VenueSlug"] = tenant.Slug,
            ["WarningsSummary"] = warningsSummary,
            ["SubmissionNote"] = submissionNote ?? string.Empty,
            ["ReviewQueueUrl"] = "/superadmin/go-live"
        };

        foreach (var email in adminEmails)
        {
            try
            {
                await _notificationService.SendPlatformEmailAsync(
                    new SendTemplatedEmailRequest(email, NotificationTemplates.SetupGoLiveRequested, tokens),
                    tenant.Id,
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                var slug = tenant.Slug;
                LogGoLiveNotificationWarning(_logger, NotificationTemplates.SetupGoLiveRequested, slug, ex);
            }
        }
    }

    private async Task DispatchOwnerApprovedNotificationAsync(
        Tenant tenant,
        string ownerEmail,
        string? note,
        CancellationToken cancellationToken)
    {
        var tokens = new Dictionary<string, string>
        {
            ["VenueName"] = tenant.Name,
            ["ReviewerNote"] = note ?? string.Empty,
            ["SiteUrl"] = string.Empty
        };

        try
        {
            await _notificationService.SendTemplatedEmailForTenantAsync(
                tenant.Id,
                new SendTemplatedEmailRequest(ownerEmail, NotificationTemplates.SetupGoLiveApproved, tokens),
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var slug = tenant.Slug;
            LogGoLiveNotificationWarning(_logger, NotificationTemplates.SetupGoLiveApproved, slug, ex);
        }
    }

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

    [LoggerMessage(Level = LogLevel.Information, Message = "Venue '{Slug}' submitted go-live review under gate '{GateMode}' with {WarningCount} warning(s).")]
    private static partial void LogGoLiveRequested(ILogger logger, string slug, string gateMode, int warningCount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Venue '{Slug}' went live immediately under gate '{GateMode}'.")]
    private static partial void LogGoLiveAutoApproved(ILogger logger, string slug, string gateMode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to send go-live notification '{TemplateType}' for venue '{Slug}'.")]
    private static partial void LogGoLiveNotificationWarning(ILogger logger, string templateType, string slug, Exception ex);
}

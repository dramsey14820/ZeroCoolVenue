using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed class SetupChecklistService : ISetupChecklistService
{
    private const int MaxSkipNoteLength = 500;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly TimeProvider _timeProvider;

    public SetupChecklistService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _policyOptions = policyOptions.Value;
        _timeProvider = timeProvider;
    }

    public async Task<SetupResult<SetupChecklistSummaryDto>> GetChecklistAsync(
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || _tenantContext.IsPlatformRoot || !_tenantContext.TenantId.HasValue)
        {
            return SetupResult.Fail<SetupChecklistSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var summary = await EvaluateAndSyncAsync(dbContext, tenantId, cancellationToken);
        if (summary is null)
        {
            return SetupResult.Fail<SetupChecklistSummaryDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        return SetupResult.Ok(summary);
    }

    public async Task<SetupResult<SetupResumeInfoDto>> GetResumeInfoAsync(
        CancellationToken cancellationToken = default)
    {
        var checklistResult = await GetChecklistAsync(cancellationToken);
        if (!checklistResult.Succeeded || checklistResult.Value is null)
        {
            return SetupResult.Fail<SetupResumeInfoDto>(
                checklistResult.StatusCode,
                checklistResult.ErrorMessage ?? "Unable to determine setup status.");
        }

        var summary = checklistResult.Value;
        var shouldLandOnSetup = !summary.IsSitePublished
            && !string.Equals(summary.State, SetupProgressStates.Live, StringComparison.Ordinal);

        return SetupResult.Ok(new SetupResumeInfoDto(
            ShouldLandOnSetup: shouldLandOnSetup,
            State: summary.State,
            ProgressPercent: summary.ProgressPercent,
            NextStepKey: summary.RecommendedNextStepKey,
            NextStepTitle: summary.RecommendedNextStepTitle,
            NextStepRoute: shouldLandOnSetup ? "/admin/setup" : "/admin"));
    }

    public async Task<SetupResult<SetupChecklistSummaryDto>> SkipRecommendedStepAsync(
        string stepKey,
        SkipSetupStepRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || _tenantContext.IsPlatformRoot || !_tenantContext.TenantId.HasValue)
        {
            return SetupResult.Fail<SetupChecklistSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var normalizedKey = stepKey?.Trim().ToLowerInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedKey))
        {
            return SetupResult.Fail<SetupChecklistSummaryDto>(
                StatusCodes.Status400BadRequest,
                "Step key is required.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var (isOwner, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        _ = isOwner;
        if (!canEdit)
        {
            return SetupResult.Fail<SetupChecklistSummaryDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to modify setup steps for this venue.");
        }

        var definition = await dbContext.SetupStepDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.StepKey == normalizedKey && d.IsActive, cancellationToken);

        if (definition is null)
        {
            return SetupResult.Fail<SetupChecklistSummaryDto>(
                StatusCodes.Status404NotFound,
                $"Setup step '{normalizedKey}' was not found.");
        }

        if (!string.Equals(definition.Classification, SetupStepClassifications.Recommended, StringComparison.Ordinal))
        {
            return SetupResult.Fail<SetupChecklistSummaryDto>(
                StatusCodes.Status400BadRequest,
                "Only Recommended steps can be skipped. Required steps must be completed before going live.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var note = NormalizeOptional(request?.Note, MaxSkipNoteLength);

        var stepState = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.StepKey == normalizedKey, cancellationToken);

        if (stepState is null)
        {
            stepState = new VenueSetupStepState
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                StepKey = normalizedKey,
                Status = SetupStepStatuses.Skipped,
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
            stepState.Status = SetupStepStatuses.Skipped;
            stepState.CompletionSource = SetupCompletionSources.ManualAttestation;
            stepState.CompletedAtUtc = nowUtc;
            stepState.CompletedByUserId = _currentUserService.UserId;
            stepState.CompletedByRole = actorRole;
            stepState.AttestationNote = note;
            stepState.UpdatedAtUtc = nowUtc;
        }

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "StepSkipped",
            TargetType = "SetupStep",
            TargetKey = normalizedKey,
            Summary = $"Skipped recommended step '{normalizedKey}'.",
            MetadataJson = JsonSerializer.Serialize(new { note }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var summary = await EvaluateAndSyncAsync(dbContext, tenantId, cancellationToken);
        return summary is null
            ? SetupResult.Fail<SetupChecklistSummaryDto>(StatusCodes.Status404NotFound, "Venue tenant was not found.")
            : SetupResult.Ok(summary);
    }

    public async Task<SetupResult<SetupChecklistSummaryDto>> UnskipStepAsync(
        string stepKey,
        CancellationToken cancellationToken = default)
    {
        if (!_tenantContext.IsResolved || _tenantContext.IsPlatformRoot || !_tenantContext.TenantId.HasValue)
        {
            return SetupResult.Fail<SetupChecklistSummaryDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var normalizedKey = stepKey?.Trim().ToLowerInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedKey))
        {
            return SetupResult.Fail<SetupChecklistSummaryDto>(
                StatusCodes.Status400BadRequest,
                "Step key is required.");
        }

        var tenantId = _tenantContext.TenantId.Value;
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var (_, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        if (!canEdit)
        {
            return SetupResult.Fail<SetupChecklistSummaryDto>(
                StatusCodes.Status403Forbidden,
                "You do not have permission to modify setup steps for this venue.");
        }

        var definition = await dbContext.SetupStepDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.StepKey == normalizedKey && d.IsActive, cancellationToken);

        if (definition is null)
        {
            return SetupResult.Fail<SetupChecklistSummaryDto>(
                StatusCodes.Status404NotFound,
                $"Setup step '{normalizedKey}' was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var stepState = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.StepKey == normalizedKey, cancellationToken);

        if (stepState is not null && string.Equals(stepState.Status, SetupStepStatuses.Skipped, StringComparison.Ordinal))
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
            Action = "StepUnskipped",
            TargetType = "SetupStep",
            TargetKey = normalizedKey,
            Summary = $"Re-included recommended step '{normalizedKey}'.",
            MetadataJson = "{}",
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        var summary = await EvaluateAndSyncAsync(dbContext, tenantId, cancellationToken);
        return summary is null
            ? SetupResult.Fail<SetupChecklistSummaryDto>(StatusCodes.Status404NotFound, "Venue tenant was not found.")
            : SetupResult.Ok(summary);
    }

    private async Task<SetupChecklistSummaryDto?> EvaluateAndSyncAsync(
        AppDbContext dbContext,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return null;
        }

        var definitions = await dbContext.SetupStepDefinitions
            .AsNoTracking()
            .Where(d => d.IsActive)
            .OrderBy(d => d.SortOrder)
            .ToListAsync(cancellationToken);

        if (definitions.Count == 0)
        {
            await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(dbContext, _timeProvider, cancellationToken);
            definitions = await dbContext.SetupStepDefinitions
                .AsNoTracking()
                .Where(d => d.IsActive)
                .OrderBy(d => d.SortOrder)
                .ToListAsync(cancellationToken);
        }

        var nowUtc = _timeProvider.GetUtcNow();

        var progress = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.TenantId == tenantId, cancellationToken);

        var progressCreated = false;
        if (progress is null)
        {
            progress = new VenueSetupProgress
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                State = tenant.IsSitePublished ? SetupProgressStates.Live : SetupProgressStates.NotStarted,
                ProgressPercent = tenant.IsSitePublished ? 100 : 0,
                GateModeApplied = tenant.IsSitePublished ? GoLiveGateModes.AutoApprove : null,
                StartedAtUtc = tenant.CreatedAtUtc,
                LastActivityAtUtc = tenant.IsSitePublished ? (tenant.SitePublishedAtUtc ?? tenant.CreatedAtUtc) : nowUtc,
                GoLiveAtUtc = tenant.IsSitePublished ? (tenant.SitePublishedAtUtc ?? tenant.CreatedAtUtc) : null,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };
            dbContext.VenueSetupProgress.Add(progress);
            progressCreated = true;
        }

        var existingStepStates = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId)
            .ToDictionaryAsync(s => s.StepKey, StringComparer.Ordinal, cancellationToken);

        // Live data queries (single-tenant scoped via IgnoreQueryFilters + explicit TenantId)
        var mediaList = await dbContext.GalleryMedia
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => m.TenantId == tenantId && m.IsPublished)
            .Select(m => new { m.IsSample, m.StockConfirmedAtUtc, m.MediaSlot, m.UsageScope })
            .ToListAsync(cancellationToken);

        var packages = await dbContext.EventPackages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .Select(p => new { p.IsActive, p.IsSample, p.IsDraft })
            .ToListAsync(cancellationToken);

        var hasActiveAddOn = await dbContext.VenueAddOns
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(a => a.TenantId == tenantId && a.IsActive && !a.IsSample && !a.IsDraft, cancellationToken);

        var hasCurrentContract = await dbContext.ContractTemplates
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(c => c.TenantId == tenantId && c.IsCurrent, cancellationToken);

        var vendorCount = await dbContext.VenueVendors
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(
                v => v.TenantId == tenantId
                     && v.ApprovalStatus != VenueVendorApprovalStatuses.Removed,
                cancellationToken);

        var stripeConnection = await dbContext.VenueStripeConnections
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId, cancellationToken);

        var hasActiveDfy = await dbContext.DoneForYouRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(
                d => d.TenantId == tenantId
                     && d.Status != DoneForYouStatuses.Done
                     && d.Status != DoneForYouStatuses.Declined,
                cancellationToken);

        var heroMedia = mediaList.Where(m => string.Equals(m.MediaSlot, SetupMediaSlots.Hero, StringComparison.Ordinal)).ToList();
        var confirmedHeroExists = heroMedia.Any(m => !m.IsSample || m.StockConfirmedAtUtc.HasValue)
            || HasConfiguredHeroImage(tenant.HomePageConfigJson);
        var unconfirmedSampleHeroOnly = !confirmedHeroExists && heroMedia.Any(m => m.IsSample && !m.StockConfirmedAtUtc.HasValue);

        var confirmedGalleryCount = mediaList.Count(m =>
            (!m.IsSample || m.StockConfirmedAtUtc.HasValue)
            && !string.Equals(m.MediaSlot, SetupMediaSlots.Logo, StringComparison.Ordinal));

        var hasLogo = HasConfiguredLogoUrl(tenant.ThemeJson)
            || mediaList.Any(m => string.Equals(m.MediaSlot, SetupMediaSlots.Logo, StringComparison.Ordinal));

        var realActivePackages = packages.Count(p => p.IsActive && !p.IsSample && !p.IsDraft);
        var draftOrSamplePackages = packages.Count(p => p.IsSample || p.IsDraft);

        var evaluatedSteps = new List<(SetupStepDefinition Definition, string Status, string? CompletionSource, string? BlockedReason, string? SummaryNote)>(definitions.Count);

        foreach (var def in definitions)
        {
            existingStepStates.TryGetValue(def.StepKey, out var persisted);
            var isManuallySkipped = persisted is not null
                && string.Equals(def.Classification, SetupStepClassifications.Recommended, StringComparison.Ordinal)
                && string.Equals(persisted.Status, SetupStepStatuses.Skipped, StringComparison.Ordinal);
            var hasManualAttestation = persisted is not null
                && string.Equals(persisted.CompletionSource, SetupCompletionSources.ManualAttestation, StringComparison.Ordinal)
                && string.Equals(persisted.Status, SetupStepStatuses.Complete, StringComparison.Ordinal);

            var (status, source, blockedReason, summaryNote) = EvaluateStep(
                def,
                tenant,
                progress,
                confirmedHeroExists,
                unconfirmedSampleHeroOnly,
                confirmedGalleryCount,
                hasLogo,
                realActivePackages,
                draftOrSamplePackages,
                hasActiveAddOn,
                hasCurrentContract,
                vendorCount,
                stripeConnection,
                isManuallySkipped,
                hasManualAttestation);

            evaluatedSteps.Add((def, status, source, blockedReason, summaryNote));
        }

        // First pass to know whether all required steps except review-go-live are complete
        var preCalc = SetupProgressCalculator.Calculate(
            evaluatedSteps.Select(e => new SetupStepEvaluationInput(e.Definition.StepKey, e.Definition.Classification, e.Status)).ToList(),
            _policyOptions);

        // Finalize review-go-live status based on preCalc.CanRequestGoLive and tenant live status
        for (var i = 0; i < evaluatedSteps.Count; i++)
        {
            var entry = evaluatedSteps[i];
            if (!string.Equals(entry.Definition.StepKey, SetupStepKeys.ReviewGoLive, StringComparison.Ordinal))
            {
                continue;
            }

            if (tenant.IsSitePublished || string.Equals(progress.State, SetupProgressStates.Live, StringComparison.Ordinal))
            {
                evaluatedSteps[i] = (entry.Definition, SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, "Your venue website is live.");
            }
            else if (string.Equals(progress.State, SetupProgressStates.AwaitingReview, StringComparison.Ordinal))
            {
                evaluatedSteps[i] = (entry.Definition, SetupStepStatuses.InProgress, null, null, "Submitted and awaiting go-live review.");
            }
            else if (string.Equals(progress.State, SetupProgressStates.ChangesRequested, StringComparison.Ordinal))
            {
                evaluatedSteps[i] = (entry.Definition, SetupStepStatuses.InProgress, null, null, "Changes requested—review feedback and resubmit.");
            }
            else if (!preCalc.CanRequestGoLive)
            {
                evaluatedSteps[i] = (entry.Definition, SetupStepStatuses.Blocked, null, "Complete all required steps before requesting go-live.", "Finish the required steps above to unlock go-live.");
            }
            else
            {
                evaluatedSteps[i] = (entry.Definition, SetupStepStatuses.NotStarted, null, null, "All required steps are complete—ready to preview and go live.");
            }
        }

        var calculation = SetupProgressCalculator.Calculate(
            evaluatedSteps.Select(e => new SetupStepEvaluationInput(e.Definition.StepKey, e.Definition.Classification, e.Status)).ToList(),
            _policyOptions);

        var anyStateMutated = progressCreated;

        foreach (var entry in evaluatedSteps)
        {
            if (!existingStepStates.TryGetValue(entry.Definition.StepKey, out var persisted))
            {
                persisted = new VenueSetupStepState
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    StepKey = entry.Definition.StepKey,
                    Status = entry.Status,
                    CompletionSource = entry.CompletionSource,
                    CompletedAtUtc = string.Equals(entry.Status, SetupStepStatuses.Complete, StringComparison.Ordinal) ? nowUtc : null,
                    BlockedReason = entry.BlockedReason,
                    UpdatedAtUtc = nowUtc
                };
                dbContext.VenueSetupStepStates.Add(persisted);
                existingStepStates[entry.Definition.StepKey] = persisted;
                anyStateMutated = true;
            }
            else if (!string.Equals(persisted.Status, entry.Status, StringComparison.Ordinal)
                     || !string.Equals(persisted.BlockedReason, entry.BlockedReason, StringComparison.Ordinal))
            {
                persisted.Status = entry.Status;
                persisted.BlockedReason = entry.BlockedReason;
                if (string.Equals(entry.Status, SetupStepStatuses.Complete, StringComparison.Ordinal))
                {
                    persisted.CompletionSource = entry.CompletionSource ?? SetupCompletionSources.Automatic;
                    persisted.CompletedAtUtc ??= nowUtc;
                }
                else if (!string.Equals(entry.Status, SetupStepStatuses.Skipped, StringComparison.Ordinal))
                {
                    persisted.CompletionSource = null;
                    persisted.CompletedAtUtc = null;
                }

                persisted.UpdatedAtUtc = nowUtc;
                anyStateMutated = true;
            }
        }

        // Sync progress state without ever demoting an already-Live venue
        var targetProgressState = progress.State;
        if (tenant.IsSitePublished)
        {
            targetProgressState = SetupProgressStates.Live;
        }
        else if (!string.Equals(progress.State, SetupProgressStates.AwaitingReview, StringComparison.Ordinal)
                 && !string.Equals(progress.State, SetupProgressStates.ChangesRequested, StringComparison.Ordinal)
                 && !string.Equals(progress.State, SetupProgressStates.Live, StringComparison.Ordinal))
        {
            targetProgressState = calculation.CompletedApplicableCount > 0
                ? SetupProgressStates.InSetup
                : SetupProgressStates.NotStarted;
        }

        if (!string.Equals(progress.State, targetProgressState, StringComparison.Ordinal)
            || progress.ProgressPercent != calculation.ProgressPercent
            || progress.HasActiveDoneForYou != hasActiveDfy)
        {
            progress.State = targetProgressState;
            progress.ProgressPercent = calculation.ProgressPercent;
            progress.HasActiveDoneForYou = hasActiveDfy;
            progress.LastActivityAtUtc = nowUtc;
            progress.UpdatedAtUtc = nowUtc;
            anyStateMutated = true;
        }

        if (anyStateMutated)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var (isOwner, canEdit, _) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        var effectiveGateMode = ResolveEffectiveGoLiveGateMode(tenant, _policyOptions);

        var stepDtos = evaluatedSteps.Select(entry =>
        {
            var meta = SetupStepCatalog.GetMetadata(entry.Definition.StepKey);
            existingStepStates.TryGetValue(entry.Definition.StepKey, out var stateRow);
            var canSkip = string.Equals(entry.Definition.Classification, SetupStepClassifications.Recommended, StringComparison.Ordinal);

            return new SetupStepItemDto(
                StepKey: entry.Definition.StepKey,
                Title: meta.Title,
                Description: meta.Description,
                Classification: entry.Definition.Classification,
                Status: entry.Status,
                EstimatedMinutes: entry.Definition.EstimatedMinutes,
                SortOrder: entry.Definition.SortOrder,
                DependencyFeature: entry.Definition.DependencyFeature,
                CompletionSource: stateRow?.CompletionSource ?? entry.CompletionSource,
                CompletedAtUtc: stateRow?.CompletedAtUtc,
                BlockedReason: entry.BlockedReason,
                RouteHref: meta.RouteHref,
                ActionLabel: meta.ActionLabel,
                CanSkip: canSkip,
                IsOwnerOnlyCommit: meta.IsOwnerOnlyCommit,
                CountsTowardProgress: SetupProgressCalculator.CountsTowardProgress(entry.Definition.Classification, entry.Status),
                SummaryNote: entry.SummaryNote);
        }).ToList();

        var nextStepDto = calculation.RecommendedNextStepKey is not null
            ? stepDtos.FirstOrDefault(s => string.Equals(s.StepKey, calculation.RecommendedNextStepKey, StringComparison.Ordinal))
            : null;

        return new SetupChecklistSummaryDto(
            TenantId: tenant.Id,
            VenueName: tenant.Name,
            VenueSlug: tenant.Slug,
            State: progress.State,
            IsSitePublished: tenant.IsSitePublished,
            ProgressPercent: calculation.ProgressPercent,
            CompletedApplicableCount: calculation.CompletedApplicableCount,
            TotalApplicableCount: calculation.TotalApplicableCount,
            RequiredRemainingCount: calculation.RequiredRemainingCount,
            RecommendedRemainingCount: calculation.RecommendedRemainingCount,
            CanRequestGoLive: calculation.CanRequestGoLive,
            IsOwner: isOwner,
            CanEdit: canEdit,
            HasActiveDoneForYou: progress.HasActiveDoneForYou,
            EffectiveGoLiveGateMode: effectiveGateMode,
            RecommendedNextStepKey: nextStepDto?.StepKey,
            RecommendedNextStepTitle: nextStepDto?.Title,
            RecommendedNextStepRoute: nextStepDto?.RouteHref,
            LastActivityAtUtc: progress.LastActivityAtUtc,
            GoLiveAtUtc: progress.GoLiveAtUtc,
            Steps: stepDtos);
    }

    private (string Status, string? Source, string? BlockedReason, string? SummaryNote) EvaluateStep(
        SetupStepDefinition def,
        Tenant tenant,
        VenueSetupProgress progress,
        bool confirmedHeroExists,
        bool unconfirmedSampleHeroOnly,
        int confirmedGalleryCount,
        bool hasLogo,
        int realActivePackages,
        int draftOrSamplePackages,
        bool hasActiveAddOn,
        bool hasCurrentContract,
        int vendorCount,
        VenueStripeConnection? stripeConnection,
        bool isManuallySkipped,
        bool hasManualAttestation)
    {
        switch (def.StepKey)
        {
            case SetupStepKeys.VenueBasics:
            {
                var fieldsFilled = CountFilled(
                    tenant.Name,
                    tenant.ContactEmail,
                    tenant.AddressLine,
                    tenant.CityStateZip,
                    tenant.TimeZoneId);
                if (fieldsFilled == 5)
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, "Venue profile basics are filled in.");
                }

                return fieldsFilled > 0
                    ? (SetupStepStatuses.InProgress, null, null, $"{fieldsFilled} of 5 basic venue fields completed.")
                    : (SetupStepStatuses.NotStarted, null, null, "Add your venue name, contact email, address, and timezone.");
            }

            case SetupStepKeys.StartingDesign:
            {
                if (hasManualAttestation)
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.ManualAttestation, null, "Starting design confirmed.");
                }

                if (tenant.IsSitePublished || HasNonEmptyJsonObject(tenant.ThemeJson))
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, "Brand styling configured (starter presets coming soon).");
                }

                return (SetupStepStatuses.NotStarted, null, null, "Customize colors & fonts or confirm blank start (starter presets coming soon).");
            }

            case SetupStepKeys.PhotosHero:
            {
                if (confirmedHeroExists)
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, "Main hero photo is set.");
                }

                if (unconfirmedSampleHeroOnly)
                {
                    return (SetupStepStatuses.InProgress, null, null, "Replace or explicitly confirm your sample hero photo.");
                }

                return (SetupStepStatuses.NotStarted, null, null, "Upload a hero photo for the top of your venue site.");
            }

            case SetupStepKeys.PhotosGallery:
            {
                var target = Math.Max(1, _policyOptions.RecommendedGalleryPhotoCount);
                if (confirmedGalleryCount >= target)
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, string.Create(CultureInfo.InvariantCulture, $"{confirmedGalleryCount} published gallery photos ready."));
                }

                if (isManuallySkipped)
                {
                    return (SetupStepStatuses.Skipped, SetupCompletionSources.ManualAttestation, null, "Skipped for now—you can add more gallery photos anytime.");
                }

                if (confirmedGalleryCount > 0)
                {
                    return (SetupStepStatuses.InProgress, null, null, string.Create(CultureInfo.InvariantCulture, $"{confirmedGalleryCount} of {target} recommended gallery photos uploaded."));
                }

                return (SetupStepStatuses.NotStarted, null, null, string.Create(CultureInfo.InvariantCulture, $"Upload at least {target} real photos of your venue."));
            }

            case SetupStepKeys.PhotosLogo:
            {
                return hasLogo
                    ? (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, "Venue logo uploaded.")
                    : (SetupStepStatuses.NotStarted, null, null, "Optional—your venue name displays nicely if you don't upload a logo.");
            }

            case SetupStepKeys.Packages:
            {
                if (realActivePackages > 0)
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, string.Create(CultureInfo.InvariantCulture, $"{realActivePackages} bookable package(s) ready."));
                }

                if (draftOrSamplePackages > 0)
                {
                    return (SetupStepStatuses.InProgress, null, null, "Publish at least one real (non-sample) package before going live.");
                }

                return (SetupStepStatuses.NotStarted, null, null, "Add at least one real event package with pricing.");
            }

            case SetupStepKeys.AddOns:
            {
                if (hasActiveAddOn)
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, "Venue extras configured.");
                }

                if (isManuallySkipped)
                {
                    return (SetupStepStatuses.Skipped, SetupCompletionSources.ManualAttestation, null, "Skipped for now.");
                }

                return (SetupStepStatuses.NotStarted, null, null, "Optional extras like chairs, linens, or extra hours.");
            }

            case SetupStepKeys.Contract:
            {
                if (hasCurrentContract)
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, "Current rental contract template uploaded.");
                }

                if (progress.ContractDeferred || isManuallySkipped)
                {
                    return (SetupStepStatuses.Skipped, SetupCompletionSources.ManualAttestation, null, "Contract upload deferred until after launch.");
                }

                return (SetupStepStatuses.NotStarted, null, null, "Upload your venue rental contract PDF/DOCX or defer for now.");
            }

            case SetupStepKeys.Vendors:
            {
                if (vendorCount > 0)
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, string.Create(CultureInfo.InvariantCulture, $"{vendorCount} vendor(s) connected or invited."));
                }

                if (hasManualAttestation)
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.ManualAttestation, null, "Confirmed no outside vendors needed.");
                }

                if (isManuallySkipped)
                {
                    return (SetupStepStatuses.Skipped, SetupCompletionSources.ManualAttestation, null, "Skipped for now.");
                }

                return (SetupStepStatuses.NotStarted, null, null, "Invite preferred vendors or skip if you don't list outside vendors.");
            }

            case SetupStepKeys.Languages:
            {
                var enabledLanguageCount = CountEnabledLanguages(tenant.LocalizationConfigJson);
                if (hasManualAttestation && enabledLanguageCount <= 1)
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.ManualAttestation, null, "Single-language site confirmed.");
                }

                if (enabledLanguageCount > 1)
                {
                    return (
                        SetupStepStatuses.Complete,
                        SetupCompletionSources.Automatic,
                        null,
                        string.Create(CultureInfo.InvariantCulture, $"{enabledLanguageCount} site languages enabled."));
                }

                if (HasNonEmptyJsonObject(tenant.LocalizationConfigJson))
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, "Language settings configured.");
                }

                if (hasManualAttestation)
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.ManualAttestation, null, "Single-language site confirmed.");
                }

                if (isManuallySkipped)
                {
                    return (SetupStepStatuses.Skipped, SetupCompletionSources.ManualAttestation, null, "Skipped for now (English default active).");
                }

                return (SetupStepStatuses.NotStarted, null, null, "English is active by default; enable additional languages if needed.");
            }

            case SetupStepKeys.Payments:
            {
                if (stripeConnection is not null)
                {
                    if (string.Equals(stripeConnection.State, StripeConnectionStates.Connected, StringComparison.Ordinal)
                        && stripeConnection.ChargesEnabled)
                    {
                        return (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, stripeConnection.IsLiveMode ? "Stripe Live account connected and ready for charges." : "Stripe Test account connected and ready for charges.");
                    }

                    if (string.Equals(stripeConnection.State, StripeConnectionStates.ActionNeeded, StringComparison.Ordinal))
                    {
                        return (SetupStepStatuses.Blocked, null, "Stripe needs additional verification details before accepting charges.", "Action required in Stripe before accepting payments.");
                    }

                    if (string.Equals(stripeConnection.State, StripeConnectionStates.Incomplete, StringComparison.Ordinal))
                    {
                        return (SetupStepStatuses.InProgress, null, null, "Finish Stripe onboarding to enable customer payments.");
                    }

                    return (SetupStepStatuses.NotStarted, null, null, "Connect your venue's Stripe account to take customer payments.");
                }

                // Already-live legacy tenants with a configured Stripe/Stub provider in ProviderConfigJson count as complete.
                if (tenant.IsSitePublished && HasConfiguredLegacyPaymentProvider(tenant.ProviderConfigJson))
                {
                    return (SetupStepStatuses.Complete, SetupCompletionSources.Automatic, null, "Legacy payment provider configured on live venue.");
                }

                return (SetupStepStatuses.NotStarted, null, null, "Connect your venue's Stripe account to take customer payments.");
            }

            case SetupStepKeys.ReviewGoLive:
                return (SetupStepStatuses.NotStarted, null, null, null);

            default:
                return isManuallySkipped
                    ? (SetupStepStatuses.Skipped, SetupCompletionSources.ManualAttestation, null, "Skipped for now.")
                    : (SetupStepStatuses.NotStarted, null, null, null);
        }
    }

    public static string ResolveEffectiveGoLiveGateMode(Tenant tenant, SelfServeSetupPolicyOptions options)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(options);

        if (GoLiveGateModes.IsValid(tenant.GoLiveGateModeOverride))
        {
            return tenant.GoLiveGateModeOverride!.Trim();
        }

        return GoLiveGateModes.IsValid(options.DefaultGoLiveGateMode)
            ? options.DefaultGoLiveGateMode.Trim()
            : GoLiveGateModes.FirstGoLiveOnly;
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

        var isOwner = VenueMembershipRoles.IsOwner(membership.Role);
        var canEdit = VenueMembershipRoles.CanWrite(membership.Role);
        return (isOwner, canEdit, membership.Role);
    }

    private static int CountFilled(params string?[] values)
    {
        var count = 0;
        foreach (var v in values)
        {
            if (!string.IsNullOrWhiteSpace(v))
            {
                count++;
            }
        }

        return count;
    }

    private static bool HasNonEmptyJsonObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.EnumerateObject().Any();
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasConfiguredHeroImage(string? homePageConfigJson)
    {
        if (string.IsNullOrWhiteSpace(homePageConfigJson))
        {
            return false;
        }

        try
        {
            var config = JsonSerializer.Deserialize<HomePageContentDto>(homePageConfigJson, JsonOptions);
            return !string.IsNullOrWhiteSpace(config?.Hero?.BackgroundImageUrl);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasConfiguredLogoUrl(string? themeJson)
    {
        if (string.IsNullOrWhiteSpace(themeJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(themeJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "LogoUrl", StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(prop.Value.GetString()))
                {
                    return true;
                }
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasConfiguredLegacyPaymentProvider(string? providerConfigJson)
    {
        if (string.IsNullOrWhiteSpace(providerConfigJson))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(providerConfigJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!string.Equals(prop.Name, "Payments", StringComparison.OrdinalIgnoreCase)
                    || prop.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (var inner in prop.Value.EnumerateObject())
                {
                    if (string.Equals(inner.Name, "Provider", StringComparison.OrdinalIgnoreCase)
                        && inner.Value.ValueKind == JsonValueKind.String)
                    {
                        var provider = inner.Value.GetString();
                        if (string.Equals(provider, PaymentProviders.StripeConnect, StringComparison.Ordinal)
                            || string.Equals(provider, PaymentProviders.StripeApiKeys, StringComparison.Ordinal)
                            || string.Equals(provider, PaymentProviders.Stub, StringComparison.Ordinal))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static int CountEnabledLanguages(string? localizationConfigJson)
    {
        if (string.IsNullOrWhiteSpace(localizationConfigJson))
        {
            return 1;
        }

        try
        {
            using var doc = JsonDocument.Parse(localizationConfigJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return 1;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "EnabledCultureCodes", StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.Array)
                {
                    var distinct = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ZeroCoolVenue.Shared.UI.Features.Localization.LocalizationDefaults.DefaultCultureCode
                    };
                    foreach (var item in prop.Value.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            var code = item.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(code))
                            {
                                distinct.Add(code);
                            }
                        }
                    }

                    return distinct.Count;
                }
            }

            return 1;
        }
        catch (JsonException)
        {
            return 1;
        }
    }

    private static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.SitePublishing;
using ZeroCoolVenue.Web.Features.Cms;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

internal sealed record GoLiveChecklistSnapshotPayload(
    int ProgressPercent,
    int CompletedApplicableCount,
    int TotalApplicableCount,
    bool ContractDeferred,
    int PendingVendorCount,
    int TranslationNeededCount,
    int PlaceholderWarningCount,
    int RemainingRecommendedCount,
    string? SubmissionNote,
    IReadOnlyList<SetupGoLiveWarningDto> Warnings);

internal static class SetupGoLivePublishingHelper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static string SerializeSnapshot(GoLiveChecklistSnapshotPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    public static GoLiveChecklistSnapshotPayload DeserializeSnapshot(string? json)
    {
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<GoLiveChecklistSnapshotPayload>(json, JsonOptions);
                if (parsed is not null)
                {
                    return parsed with
                    {
                        Warnings = parsed.Warnings ?? []
                    };
                }
            }
            catch (JsonException)
            {
                // Fall back to empty snapshot if legacy/malformed JSON is encountered.
            }
        }

        return new GoLiveChecklistSnapshotPayload(
            ProgressPercent: 0,
            CompletedApplicableCount: 0,
            TotalApplicableCount: 0,
            ContractDeferred: false,
            PendingVendorCount: 0,
            TranslationNeededCount: 0,
            PlaceholderWarningCount: 0,
            RemainingRecommendedCount: 0,
            SubmissionNote: null,
            Warnings: []);
    }

    public static SetupGoLiveReviewHistoryItemDto MapReviewHistoryItem(GoLiveReview review)
    {
        ArgumentNullException.ThrowIfNull(review);
        var snapshot = DeserializeSnapshot(review.ChecklistSnapshotJson);
        return new SetupGoLiveReviewHistoryItemDto(
            Id: review.Id,
            TenantId: review.TenantId,
            Decision: review.Decision,
            GateModeApplied: review.GateModeApplied,
            RequestedByUserId: review.RequestedByUserId,
            RequestedAtUtc: review.RequestedAtUtc,
            DecidedByUserId: review.DecidedByUserId,
            DecidedAtUtc: review.DecidedAtUtc,
            Note: review.Note,
            ProgressPercentAtSubmission: snapshot.ProgressPercent,
            WarningCountAtSubmission: snapshot.Warnings.Count);
    }

    public static async Task<VenueSetupProgress> EnsureProgressRowAsync(
        AppDbContext dbContext,
        Tenant tenant,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var progress = await dbContext.VenueSetupProgress
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.TenantId == tenant.Id, cancellationToken);

        if (progress is not null)
        {
            return progress;
        }

        progress = new VenueSetupProgress
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            State = tenant.IsSitePublished ? SetupProgressStates.Live : SetupProgressStates.InSetup,
            ProgressPercent = tenant.IsSitePublished ? 100 : 0,
            StartedAtUtc = tenant.CreatedAtUtc,
            LastActivityAtUtc = nowUtc,
            GoLiveAtUtc = tenant.IsSitePublished ? (tenant.SitePublishedAtUtc ?? tenant.CreatedAtUtc) : null,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };
        dbContext.VenueSetupProgress.Add(progress);
        return progress;
    }

    public static async Task PublishTenantForGoLiveAsync(
        AppDbContext dbContext,
        Tenant tenant,
        VenueSetupProgress progress,
        string gateModeApplied,
        Guid? actorUserId,
        string? actorName,
        string actorRole,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(tenant);
        ArgumentNullException.ThrowIfNull(progress);

        if (!string.IsNullOrWhiteSpace(tenant.SiteDraftJson))
        {
            var draftPayload = TryDeserializeDraftSnapshot(tenant.SiteDraftJson);
            if (draftPayload is not null)
            {
                ApplyDraftSnapshotToTenant(tenant, draftPayload, nowUtc);
                await RecordPublishedVersionSnapshotAsync(
                    dbContext,
                    tenant.Id,
                    draftPayload,
                    actorUserId,
                    actorName,
                    nowUtc,
                    cancellationToken);
            }

            tenant.SiteDraftJson = null;
            tenant.SiteDraftUpdatedAtUtc = null;
        }

        tenant.IsSitePublished = true;
        tenant.SitePublishedAtUtc = nowUtc;

        progress.State = SetupProgressStates.Live;
        progress.GoLiveAtUtc ??= nowUtc;
        progress.GateModeApplied = gateModeApplied;
        progress.ProgressPercent = 100;
        progress.LastActivityAtUtc = nowUtc;
        progress.UpdatedAtUtc = nowUtc;

        var reviewStep = await dbContext.VenueSetupStepStates
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                s => s.TenantId == tenant.Id && s.StepKey == SetupStepKeys.ReviewGoLive,
                cancellationToken);

        if (reviewStep is null)
        {
            dbContext.VenueSetupStepStates.Add(new VenueSetupStepState
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                StepKey = SetupStepKeys.ReviewGoLive,
                Status = SetupStepStatuses.Complete,
                CompletionSource = SetupCompletionSources.Automatic,
                CompletedAtUtc = nowUtc,
                CompletedByUserId = actorUserId,
                CompletedByRole = actorRole,
                UpdatedAtUtc = nowUtc
            });
        }
        else
        {
            reviewStep.Status = SetupStepStatuses.Complete;
            reviewStep.CompletionSource = SetupCompletionSources.Automatic;
            reviewStep.CompletedAtUtc ??= nowUtc;
            reviewStep.CompletedByUserId = actorUserId;
            reviewStep.CompletedByRole = actorRole;
            reviewStep.BlockedReason = null;
            reviewStep.UpdatedAtUtc = nowUtc;
        }
    }

    public static void EvictTenantCaches(ITenantResolver tenantResolver, Tenant tenant)
    {
        ArgumentNullException.ThrowIfNull(tenantResolver);
        ArgumentNullException.ThrowIfNull(tenant);

        tenantResolver.EvictSlug(tenant.Slug);
        foreach (var domain in tenant.Domains)
        {
            if (!string.IsNullOrWhiteSpace(domain.HostName))
            {
                tenantResolver.EvictHost(domain.HostName);
            }
        }
    }

    public static async Task<string?> ResolveOwnerNotificationEmailAsync(
        AppDbContext dbContext,
        Tenant tenant,
        CancellationToken cancellationToken)
    {
        var ownerCandidates = await (
            from membership in dbContext.UserVenueMemberships.AsNoTracking()
            join user in dbContext.Users.AsNoTracking() on membership.UserId equals user.Id
            where membership.TenantId == tenant.Id
                  && membership.IsActive
                  && membership.Role == VenueMembershipRoles.Owner
                  && user.IsActive
                  && !string.IsNullOrWhiteSpace(user.Email)
            select new { membership.IsPrimaryOwner, membership.CreatedAtUtc, Email = user.Email! })
            .ToListAsync(cancellationToken);

        var primaryEmail = ownerCandidates
            .OrderByDescending(c => c.IsPrimaryOwner)
            .ThenBy(c => c.CreatedAtUtc)
            .Select(c => c.Email)
            .FirstOrDefault();

        if (!string.IsNullOrWhiteSpace(primaryEmail))
        {
            return primaryEmail.Trim();
        }

        return string.IsNullOrWhiteSpace(tenant.ContactEmail)
            ? null
            : tenant.ContactEmail.Trim();
    }

    public static string BuildVenueHostUrl(Tenant tenant, TenancyOptions tenancyOptions, bool preview)
    {
        var primaryHost = ResolvePrimaryHostName(tenant);
        var host = !string.IsNullOrWhiteSpace(primaryHost)
            ? primaryHost
            : $"{tenant.Slug}.{(string.IsNullOrWhiteSpace(tenancyOptions.PlatformBaseDomain) ? "zerocoolvenue.com" : tenancyOptions.PlatformBaseDomain.Trim())}";

        return preview
            ? $"https://{host}/?preview=true"
            : $"https://{host}/";
    }

    public static string? ResolvePrimaryHostName(Tenant tenant)
    {
        var primary = tenant.Domains
            .OrderByDescending(d => d.IsPrimary)
            .ThenBy(d => d.HostName, StringComparer.OrdinalIgnoreCase)
            .Select(d => d.HostName)
            .FirstOrDefault(h => !string.IsNullOrWhiteSpace(h));

        return primary?.Trim();
    }

    public static string? NormalizeOptional(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }

    private static SiteSnapshotPayload? TryDeserializeDraftSnapshot(string draftJson)
    {
        try
        {
            return JsonSerializer.Deserialize<SiteSnapshotPayload>(draftJson, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void ApplyDraftSnapshotToTenant(
        Tenant tenant,
        SiteSnapshotPayload payload,
        DateTimeOffset nowUtc)
    {
        var style = payload.Style;
        tenant.Name = string.IsNullOrWhiteSpace(payload.VenueName) ? style.VenueTitle.Trim() : payload.VenueName.Trim();
        tenant.TimeZoneId = string.IsNullOrWhiteSpace(payload.TimeZoneId) ? tenant.TimeZoneId : payload.TimeZoneId.Trim();
        tenant.ContactPhone = payload.ContactPhone?.Trim() ?? string.Empty;
        tenant.ContactEmail = payload.ContactEmail?.Trim() ?? string.Empty;
        tenant.AddressLine = payload.AddressLine?.Trim() ?? string.Empty;
        tenant.CityStateZip = payload.CityStateZip?.Trim() ?? string.Empty;

        var themeConfig = new TenantThemeConfig(
            Tagline: style.Tagline,
            PrimaryColor: style.PrimaryColor,
            SecondaryColor: style.SecondaryColor,
            AccentColor: style.AccentColor,
            TextColor: style.TextColor,
            HeadingFont: style.HeadingFont,
            BodyFont: style.BodyFont,
            LogoUrl: style.LogoUrl,
            FaviconUrl: style.FaviconUrl,
            HeaderByline: style.HeaderByline,
            SurfaceWarmColor: style.SurfaceWarmColor,
            ErrorColor: style.ErrorColor,
            ButtonShape: style.ButtonShape,
            EnableAnimations: style.EnableAnimations,
            HeroOverlayOpacity: style.HeroOverlayOpacity,
            TourBannerOverlayOpacity: style.TourBannerOverlayOpacity,
            FilmSectionBg: style.FilmSectionBg,
            AboutSectionBg: style.AboutSectionBg,
            ExperiencesSectionBg: style.ExperiencesSectionBg,
            GallerySectionBg: style.GallerySectionBg,
            FooterBg: style.FooterBg,
            HeaderVariant: style.HeaderVariant,
            FooterVariant: style.FooterVariant,
            IncludeInOwnerPublicDirectory: payload.IncludeInOwnerPublicDirectory);

        var bookingRules = new TenantBookingRules(
            AllowedDaysOfWeek: payload.BookingRules.AllowedDaysOfWeek.Distinct().Order().ToList(),
            StartHourLocal: payload.BookingRules.StartHourLocal,
            EndHourLocal: payload.BookingRules.EndHourLocal,
            SlotDurationMinutes: payload.BookingRules.SlotDurationMinutes,
            MinLeadHours: payload.BookingRules.MinLeadHours);

        var paymentRules = new TenantPaymentRules(
            DepositAmountCents: payload.PaymentRules.DepositAmountCents,
            DepositNonRefundable: payload.PaymentRules.DepositNonRefundable,
            BalanceDueDaysBeforeEvent: payload.PaymentRules.BalanceDueDaysBeforeEvent);

        tenant.ThemeJson = JsonSerializer.Serialize(themeConfig);
        tenant.BookingRulesJson = JsonSerializer.Serialize(bookingRules);
        tenant.PaymentRulesJson = JsonSerializer.Serialize(paymentRules);
        tenant.HomePageConfigJson = JsonSerializer.Serialize(payload.HomePageContent);
        tenant.SiteNavigationJson = CmsDefaults.SerializePublishedNavigationEnvelope(payload.Navigation, nowUtc);
    }

    private static async Task RecordPublishedVersionSnapshotAsync(
        AppDbContext dbContext,
        Guid tenantId,
        SiteSnapshotPayload payload,
        Guid? actorUserId,
        string? actorName,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var existingSnapshots = await dbContext.SiteVersionSnapshots
            .IgnoreQueryFilters()
            .Where(s => s.TenantId == tenantId)
            .OrderByDescending(s => s.VersionNumber)
            .ToListAsync(cancellationToken);

        var nextVersion = (existingSnapshots.FirstOrDefault()?.VersionNumber ?? 0) + 1;
        var snapshot = new SiteVersionSnapshot
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            VersionNumber = nextVersion,
            Label = $"Go-Live published version #{nextVersion}",
            SnapshotJson = JsonSerializer.Serialize(payload),
            CreatedByUserId = actorUserId,
            CreatedByName = string.IsNullOrWhiteSpace(actorName) ? "System" : actorName.Trim(),
            CreatedAtUtc = nowUtc
        };

        dbContext.SiteVersionSnapshots.Add(snapshot);
        existingSnapshots.Add(snapshot);

        if (existingSnapshots.Count > SitePublishingConstants.MaxRetainedVersions)
        {
            var excess = existingSnapshots
                .OrderByDescending(s => s.VersionNumber)
                .Skip(SitePublishingConstants.MaxRetainedVersions)
                .ToList();
            dbContext.SiteVersionSnapshots.RemoveRange(excess);
        }
    }
}

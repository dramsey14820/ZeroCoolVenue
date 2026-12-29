using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Notifications;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupDoneForYouService : ISetupDoneForYouService
{
    private const int MaxContactValueLength = 254;
    private const int MaxOwnerNoteLength = 1000;
    private const int MaxRecentAuditEntries = 25;

    private static readonly HashSet<string> AllowedContactPreferences = new(StringComparer.Ordinal)
    {
        SupportTouchChannels.Call,
        SupportTouchChannels.Text,
        SupportTouchChannels.Email,
        SupportTouchChannels.InPerson
    };

    private static readonly HashSet<string> ValidStepKeys = new(SetupStepKeys.DefaultOrder, StringComparer.Ordinal);

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly IVenueMembershipService _membershipService;
    private readonly INotificationService _notificationService;
    private readonly SelfServeSetupPolicyOptions _policyOptions;
    private readonly NotificationOptions _notificationOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SetupDoneForYouService> _logger;

    public SetupDoneForYouService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        IVenueMembershipService membershipService,
        INotificationService notificationService,
        IOptions<SelfServeSetupPolicyOptions> policyOptions,
        IOptions<NotificationOptions> notificationOptions,
        TimeProvider timeProvider,
        ILogger<SetupDoneForYouService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(membershipService);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(policyOptions);
        ArgumentNullException.ThrowIfNull(notificationOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _membershipService = membershipService;
        _notificationService = notificationService;
        _policyOptions = policyOptions.Value;
        _notificationOptions = notificationOptions.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<SetupDoneForYouOverviewDto>> GetOverviewAsync(
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<SetupDoneForYouOverviewDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<SetupDoneForYouOverviewDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var (isOwner, canEdit, _) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        var canCommit = isOwner || (_policyOptions.StaffCanCommitOwnerActions && canEdit);

        var requests = (await dbContext.DoneForYouRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId)
            .ToListAsync(cancellationToken))
            .OrderByDescending(r => r.RequestedAtUtc)
            .Select(MapRequest)
            .ToList();

        var activeRequest = requests.FirstOrDefault(r => r.IsActive);

        var rawStepDefinitions = await dbContext.SetupStepDefinitions
            .AsNoTracking()
            .Where(d => d.IsActive && d.StepKey != SetupStepKeys.ReviewGoLive)
            .OrderBy(d => d.SortOrder)
            .ToListAsync(cancellationToken);

        var stepDefinitions = rawStepDefinitions
            .Select(d => new SetupDoneForYouStepOptionDto(d.StepKey, ResolveStepDisplayTitle(d.StepKey, d.TitleKey), d.Classification))
            .ToList();

        var recentAudits = (await dbContext.SetupAuditEntries
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId)
            .ToListAsync(cancellationToken))
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(MaxRecentAuditEntries)
            .Select(a => new SetupAuditEntryDto(
                a.Id,
                a.ActorUserId,
                a.ActorRole,
                a.IsAdminAssist,
                a.Action,
                a.TargetType,
                a.TargetKey,
                a.Summary,
                a.CreatedAtUtc))
            .ToList();

        string? cannotSubmitReason = null;
        if (!_policyOptions.DoneForYouEnabled)
        {
            cannotSubmitReason = "Done-For-You setup assistance is currently unavailable.";
        }
        else if (!canCommit)
        {
            cannotSubmitReason = "Only a Venue Owner can submit a Done-For-You request.";
        }
        else if (activeRequest is not null)
        {
            cannotSubmitReason = "A Done-For-You request is already active for this venue.";
        }

        return SetupResult.Ok(new SetupDoneForYouOverviewDto(
            TenantId: tenant.Id,
            VenueName: tenant.Name,
            VenueSlug: tenant.Slug,
            DoneForYouEnabled: _policyOptions.DoneForYouEnabled,
            DisplayPriceCents: _policyOptions.DoneForYouDisplayPriceCents,
            HasActiveDoneForYou: activeRequest is not null,
            IsOwner: isOwner,
            CanEdit: canEdit,
            CanSubmitRequest: cannotSubmitReason is null,
            CannotSubmitReason: cannotSubmitReason,
            ActiveRequest: activeRequest,
            RequestHistory: requests,
            AvailableSteps: stepDefinitions,
            RecentAuditEntries: recentAudits));
    }

    public async Task<SetupResult<DoneForYouRequestDto>> CreateRequestAsync(
        CreateDoneForYouRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        if (!_policyOptions.DoneForYouEnabled)
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status400BadRequest,
                "Done-For-You setup assistance is currently disabled.");
        }

        var (isOwner, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        var canCommit = isOwner || (_policyOptions.StaffCanCommitOwnerActions && canEdit);
        if (!canCommit)
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status403Forbidden,
                "Only a Venue Owner can submit a Done-For-You request.");
        }

        var scope = request.Scope?.Trim() ?? string.Empty;
        if (!string.Equals(scope, DoneForYouScopes.WholeSetup, StringComparison.Ordinal)
            && !string.Equals(scope, DoneForYouScopes.SpecificSteps, StringComparison.Ordinal))
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status400BadRequest,
                "Scope must be WholeSetup or SpecificSteps.");
        }

        List<string> selectedSteps = [];
        if (string.Equals(scope, DoneForYouScopes.SpecificSteps, StringComparison.Ordinal))
        {
            selectedSteps = (request.StepKeys ?? [])
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Select(k => k.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (selectedSteps.Count == 0 || selectedSteps.Any(k => !ValidStepKeys.Contains(k)))
            {
                return SetupResult.Fail<DoneForYouRequestDto>(
                    StatusCodes.Status400BadRequest,
                    "Select at least one valid setup step when requesting SpecificSteps assistance.");
            }
        }

        var contactPreference = request.ContactPreference?.Trim() ?? string.Empty;
        if (!AllowedContactPreferences.Contains(contactPreference))
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status400BadRequest,
                "ContactPreference must be Call, Text, Email, or InPerson.");
        }

        var contactValue = SetupGoLivePublishingHelper.NormalizeOptional(request.ContactValue, MaxContactValueLength);
        if (string.IsNullOrWhiteSpace(contactValue))
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status400BadRequest,
                "Please provide a phone number or email address so we can reach you.");
        }

        var ownerNotes = SetupGoLivePublishingHelper.NormalizeOptional(request.Notes, MaxOwnerNoteLength);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
        if (tenant is null)
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status404NotFound,
                "Venue tenant was not found.");
        }

        var existingStatuses = await dbContext.DoneForYouRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId)
            .Select(r => r.Status)
            .ToListAsync(cancellationToken);

        if (existingStatuses.Any(DoneForYouStatusHelper.IsActive))
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status409Conflict,
                "A Done-For-You request is already active for this venue.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var entity = new DoneForYouRequest
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            RequestedByUserId = _currentUserService.UserId,
            RequestedAtUtc = nowUtc,
            Scope = scope,
            StepKeysJson = JsonSerializer.Serialize(selectedSteps),
            ContactPreference = contactPreference,
            ContactValue = contactValue,
            Status = DoneForYouStatuses.Requested,
            PlatformNotes = ownerNotes,
            UpdatedAtUtc = nowUtc
        };
        dbContext.DoneForYouRequests.Add(entity);

        var progress = await SetupGoLivePublishingHelper.EnsureProgressRowAsync(dbContext, tenant, nowUtc, cancellationToken);
        progress.HasActiveDoneForYou = true;
        progress.LastActivityAtUtc = nowUtc;
        progress.UpdatedAtUtc = nowUtc;

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "DoneForYouRequested",
            TargetType = "DoneForYouRequest",
            TargetKey = entity.Id.ToString("N"),
            Summary = $"Requested Done-For-You assistance ({FormatScopeSummary(scope, selectedSteps)}).",
            MetadataJson = JsonSerializer.Serialize(new
            {
                requestId = entity.Id,
                scope,
                stepKeys = selectedSteps,
                contactPreference,
                notes = ownerNotes
            }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        await DispatchAdminNotificationAsync(
            dbContext,
            tenant,
            FormatScopeSummary(scope, selectedSteps),
            $"{contactPreference}: {contactValue}",
            ownerNotes,
            cancellationToken);

        var slugLog = tenant.Slug;
        LogDoneForYouRequested(_logger, slugLog, scope, selectedSteps.Count);

        return SetupResult.Ok(MapRequest(entity));
    }

    public async Task<SetupResult<DoneForYouRequestDto>> WithdrawRequestAsync(
        Guid requestId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetTenantId(out var tenantId))
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var (isOwner, canEdit, actorRole) = await ResolveActorCapabilitiesAsync(tenantId, cancellationToken);
        var canCommit = isOwner || (_policyOptions.StaffCanCommitOwnerActions && canEdit);
        if (!canCommit)
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status403Forbidden,
                "Only a Venue Owner can withdraw a Done-For-You request.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entity = await dbContext.DoneForYouRequests
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.Id == requestId && r.TenantId == tenantId, cancellationToken);
        if (entity is null)
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status404NotFound,
                "Done-For-You request was not found.");
        }

        if (!DoneForYouStatusHelper.CanOwnerWithdraw(entity.Status))
        {
            return SetupResult.Fail<DoneForYouRequestDto>(
                StatusCodes.Status409Conflict,
                "Only Requested or Quoted Done-For-You requests can be withdrawn.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        entity.Status = DoneForYouStatuses.Declined;
        entity.UpdatedAtUtc = nowUtc;

        var otherActiveExists = (await dbContext.DoneForYouRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.Id != requestId)
            .Select(r => r.Status)
            .ToListAsync(cancellationToken))
            .Any(DoneForYouStatusHelper.IsActive);

        var tenant = await dbContext.Tenants
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
        if (tenant is not null)
        {
            var progress = await SetupGoLivePublishingHelper.EnsureProgressRowAsync(dbContext, tenant, nowUtc, cancellationToken);
            progress.HasActiveDoneForYou = otherActiveExists;
            progress.LastActivityAtUtc = nowUtc;
            progress.UpdatedAtUtc = nowUtc;
        }

        dbContext.SetupAuditEntries.Add(new SetupAuditEntry
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = _currentUserService.UserId,
            ActorRole = actorRole,
            IsAdminAssist = _currentUserService.IsAdministrator,
            Action = "DoneForYouWithdrawn",
            TargetType = "DoneForYouRequest",
            TargetKey = entity.Id.ToString("N"),
            Summary = "Venue Owner withdrew Done-For-You assistance request.",
            MetadataJson = JsonSerializer.Serialize(new { requestId = entity.Id }),
            CreatedAtUtc = nowUtc
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        return SetupResult.Ok(MapRequest(entity));
    }

    internal static DoneForYouRequestDto MapRequest(DoneForYouRequest entity)
    {
        var stepKeys = ParseStepKeys(entity.StepKeysJson);
        return new DoneForYouRequestDto(
            Id: entity.Id,
            TenantId: entity.TenantId,
            Scope: entity.Scope,
            StepKeys: stepKeys,
            ContactPreference: entity.ContactPreference,
            ContactValue: entity.ContactValue,
            Status: entity.Status,
            IsActive: DoneForYouStatusHelper.IsActive(entity.Status),
            QuoteAmountCents: entity.QuoteAmountCents,
            QuoteNote: entity.QuoteNote,
            PlatformNotes: entity.PlatformNotes,
            RequestedByUserId: entity.RequestedByUserId,
            RequestedAtUtc: entity.RequestedAtUtc,
            UpdatedAtUtc: entity.UpdatedAtUtc);
    }

    internal static IReadOnlyList<string> ParseStepKeys(string? stepKeysJson)
    {
        if (string.IsNullOrWhiteSpace(stepKeysJson))
        {
            return [];
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<List<string>>(stepKeysJson);
            return parsed is null
                ? []
                : parsed.Where(k => !string.IsNullOrWhiteSpace(k)).ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string FormatScopeSummary(string scope, List<string> stepKeys) =>
        string.Equals(scope, DoneForYouScopes.SpecificSteps, StringComparison.Ordinal) && stepKeys.Count > 0
            ? $"SpecificSteps ({string.Join(", ", stepKeys)})"
            : DoneForYouScopes.WholeSetup;

    private static string ResolveStepDisplayTitle(string stepKey, string titleKey) => stepKey switch
    {
        SetupStepKeys.VenueBasics => "Venue Basics",
        SetupStepKeys.StartingDesign => "Starting Design & Colors",
        SetupStepKeys.PhotosHero => "Hero Photo",
        SetupStepKeys.PhotosGallery => "Gallery Photos",
        SetupStepKeys.PhotosLogo => "Venue Logo",
        SetupStepKeys.Packages => "Packages & Pricing",
        SetupStepKeys.AddOns => "Extras & Add-Ons",
        SetupStepKeys.Contract => "Rental Contract Template",
        SetupStepKeys.Vendors => "Preferred Vendors",
        SetupStepKeys.Languages => "Site Languages",
        SetupStepKeys.Payments => "Stripe Payments",
        _ => string.IsNullOrWhiteSpace(titleKey) ? stepKey : titleKey
    };

    private async Task DispatchAdminNotificationAsync(
        AppDbContext dbContext,
        Tenant tenant,
        string scopeSummary,
        string contactSummary,
        string? notes,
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

        var tokens = new Dictionary<string, string>
        {
            ["VenueName"] = tenant.Name,
            ["ScopeSummary"] = scopeSummary,
            ["ContactSummary"] = contactSummary,
            ["Notes"] = notes ?? string.Empty,
            ["QueueUrl"] = "/superadmin/done-for-you"
        };

        foreach (var email in adminEmails)
        {
            try
            {
                await _notificationService.SendPlatformEmailAsync(
                    new SendTemplatedEmailRequest(email, NotificationTemplates.SetupDoneForYouRequested, tokens),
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
                LogDoneForYouNotificationWarning(_logger, slug, ex);
            }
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Venue '{Slug}' requested Done-For-You setup ({Scope}, {StepCount} steps).")]
    private static partial void LogDoneForYouRequested(ILogger logger, string slug, string scope, int stepCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to send Done-For-You notification for venue '{Slug}'.")]
    private static partial void LogDoneForYouNotificationWarning(ILogger logger, string slug, Exception ex);
}

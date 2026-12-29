using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SupportTouchService : ISupportTouchService
{
    private static readonly HashSet<string> ValidStepKeys = new(SetupStepKeys.DefaultOrder, StringComparer.Ordinal);
    private static readonly HashSet<string> ValidInitiators = new(StringComparer.Ordinal)
    {
        SupportTouchInitiators.Owner,
        SupportTouchInitiators.Platform,
        SupportTouchInitiators.System
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ICurrentUserService _currentUser;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SupportTouchService> _logger;

    public SupportTouchService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ICurrentUserService currentUser,
        TimeProvider timeProvider,
        ILogger<SupportTouchService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(currentUser);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _currentUser = currentUser;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<SetupResult<SupportTouchDto>> LogSupportTouchAsync(
        LogSupportTouchRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsPlatformAdmin(out var adminUserId))
        {
            return SetupResult.Fail<SupportTouchDto>(
                StatusCodes.Status403Forbidden,
                "Only Platform Administrators can log onboarding support touches.");
        }

        if (!SupportTouchChannels.IsValid(request.Channel))
        {
            return SetupResult.Fail<SupportTouchDto>(
                StatusCodes.Status400BadRequest,
                "A valid support touch channel is required.");
        }

        if (string.IsNullOrWhiteSpace(request.InitiatedBy) || !ValidInitiators.Contains(request.InitiatedBy.Trim()))
        {
            return SetupResult.Fail<SupportTouchDto>(
                StatusCodes.Status400BadRequest,
                "InitiatedBy must be Owner, Platform, or System.");
        }

        if (string.IsNullOrWhiteSpace(request.Topic))
        {
            return SetupResult.Fail<SupportTouchDto>(
                StatusCodes.Status400BadRequest,
                "A short topic summary is required.");
        }

        if (request.Minutes is < 0 or > 1440)
        {
            return SetupResult.Fail<SupportTouchDto>(
                StatusCodes.Status400BadRequest,
                "Support touch minutes must be between 0 and 1440.");
        }

        string? normalizedStepKey = null;
        if (!string.IsNullOrWhiteSpace(request.StepKey))
        {
            var trimmedStep = request.StepKey.Trim();
            if (!ValidStepKeys.Contains(trimmedStep))
            {
                return SetupResult.Fail<SupportTouchDto>(
                    StatusCodes.Status400BadRequest,
                    $"Unknown setup step key '{request.StepKey}'.");
            }

            normalizedStepKey = trimmedStep;
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == request.TenantId, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<SupportTouchDto>(
                StatusCodes.Status404NotFound,
                "Target venue was not found.");
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var touch = new SupportTouch
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            OccurredAtUtc = request.OccurredAtUtc ?? nowUtc,
            Channel = request.Channel.Trim(),
            StepKey = normalizedStepKey,
            Topic = SetupGoLivePublishingHelper.NormalizeOptional(request.Topic, 200) ?? string.Empty,
            Minutes = request.Minutes,
            InitiatedBy = request.InitiatedBy.Trim(),
            IsResolved = request.IsResolved,
            Note = SetupGoLivePublishingHelper.NormalizeOptional(request.Note, 1000),
            LoggedByUserId = adminUserId,
            CreatedAtUtc = nowUtc
        };

        dbContext.SupportTouches.Add(touch);
        await dbContext.SaveChangesAsync(cancellationToken);

        LogSupportTouchRecorded(_logger, touch.Id, tenant.Id, touch.Channel, touch.Minutes);
        return SetupResult.Ok(MapDto(touch, tenant.Name), StatusCodes.Status201Created);
    }

    public async Task<SetupResult<IReadOnlyList<SupportTouchDto>>> GetVenueSupportTouchesAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        if (!IsPlatformAdmin(out _))
        {
            return SetupResult.Fail<IReadOnlyList<SupportTouchDto>>(
                StatusCodes.Status403Forbidden,
                "Only Platform Administrators can view onboarding support touches.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

        if (tenant is null)
        {
            return SetupResult.Fail<IReadOnlyList<SupportTouchDto>>(
                StatusCodes.Status404NotFound,
                "Target venue was not found.");
        }

        var rows = await dbContext.SupportTouches
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .ToListAsync(cancellationToken);

        IReadOnlyList<SupportTouchDto> ordered = rows
            .OrderByDescending(s => s.OccurredAtUtc)
            .Select(s => MapDto(s, tenant.Name))
            .ToList();

        return SetupResult.Ok(ordered);
    }

    public async Task<SetupResult<SupportTouchDto>> MarkResolvedAsync(
        Guid supportTouchId,
        bool isResolved,
        CancellationToken cancellationToken = default)
    {
        if (!IsPlatformAdmin(out _))
        {
            return SetupResult.Fail<SupportTouchDto>(
                StatusCodes.Status403Forbidden,
                "Only Platform Administrators can update onboarding support touches.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var touch = await dbContext.SupportTouches
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Id == supportTouchId, cancellationToken);

        if (touch is null)
        {
            return SetupResult.Fail<SupportTouchDto>(
                StatusCodes.Status404NotFound,
                "Support touch record was not found.");
        }

        touch.IsResolved = isResolved;
        await dbContext.SaveChangesAsync(cancellationToken);

        var venueName = await dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == touch.TenantId)
            .Select(t => t.Name)
            .FirstOrDefaultAsync(cancellationToken) ?? "Unknown Venue";

        return SetupResult.Ok(MapDto(touch, venueName));
    }

    private bool IsPlatformAdmin(out Guid adminUserId)
    {
        if (_currentUser.IsAuthenticated && _currentUser.IsAdministrator && _currentUser.UserId.HasValue)
        {
            adminUserId = _currentUser.UserId.Value;
            return true;
        }

        adminUserId = Guid.Empty;
        return false;
    }

    private static SupportTouchDto MapDto(SupportTouch touch, string venueName) =>
        new(
            Id: touch.Id,
            TenantId: touch.TenantId,
            VenueName: venueName,
            OccurredAtUtc: touch.OccurredAtUtc,
            Channel: touch.Channel,
            StepKey: touch.StepKey,
            Topic: touch.Topic,
            Minutes: touch.Minutes,
            InitiatedBy: touch.InitiatedBy,
            IsResolved: touch.IsResolved,
            Note: touch.Note,
            LoggedByUserId: touch.LoggedByUserId,
            CreatedAtUtc: touch.CreatedAtUtc);

    [LoggerMessage(Level = LogLevel.Information, Message = "Support touch {SupportTouchId} logged for tenant {TenantId} ({Channel}, {Minutes} min).")]
    private static partial void LogSupportTouchRecorded(ILogger logger, Guid supportTouchId, Guid tenantId, string channel, int minutes);
}

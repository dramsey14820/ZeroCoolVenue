using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Calendar;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Calendar;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Calendar;

public sealed partial class CalendarSyncService : ICalendarSyncService
{
    private const string CalendarJsonSection = "Calendar";

    private static readonly HashSet<string> SupportedProviders = new(StringComparer.Ordinal)
    {
        CalendarProviders.Stub,
        CalendarProviders.GoogleCalendar,
        CalendarProviders.MicrosoftGraph
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICalendarProviderFactory _providerFactory;
    private readonly CalendarOptions _options;
    private readonly IDataProtector _protector;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<CalendarSyncService> _logger;

    public CalendarSyncService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICalendarProviderFactory providerFactory,
        IOptions<CalendarOptions> options,
        IDataProtectionProvider dataProtectionProvider,
        TimeProvider timeProvider,
        ILogger<CalendarSyncService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(providerFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _providerFactory = providerFactory;
        _options = options.Value;
        _protector = dataProtectionProvider.CreateProtector(CalendarProviderFactory.SecretProtectorPurpose);
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<CalendarResult<CalendarConfigResponse>> GetConfigAsync(
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        if (tenant is null)
        {
            return CalendarResult.Fail<CalendarConfigResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var config = ParseCalendarConfig(tenant);
        return CalendarResult.Ok(MapConfig(config));
    }

    public async Task<CalendarResult<CalendarConfigResponse>> UpdateConfigAsync(
        UpdateCalendarConfigRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await GetActiveTenantAsync(dbContext, asNoTracking: false, cancellationToken);
        if (tenant is null)
        {
            return CalendarResult.Fail<CalendarConfigResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var provider = request.Provider?.Trim() ?? string.Empty;
        if (!SupportedProviders.Contains(provider))
        {
            return CalendarResult.Fail<CalendarConfigResponse>(
                StatusCodes.Status400BadRequest,
                "Provider must be Stub, GoogleCalendar, or MicrosoftGraph.");
        }

        var calendarId = NormalizeOptional(request.CalendarId);
        if (calendarId is not null && (calendarId.Length > 256 || calendarId.Contains('\r', StringComparison.Ordinal) || calendarId.Contains('\n', StringComparison.Ordinal)))
        {
            return CalendarResult.Fail<CalendarConfigResponse>(
                StatusCodes.Status400BadRequest,
                "CalendarId must be 256 characters or fewer without newline characters.");
        }

        var existing = ParseCalendarConfig(tenant);
        var protectedToken = !string.IsNullOrWhiteSpace(request.AccessToken)
            ? _protector.Protect(request.AccessToken.Trim())
            : existing.ProtectedAccessToken;

        var requiresExternalAuth = !string.Equals(provider, CalendarProviders.Stub, StringComparison.Ordinal);
        if (requiresExternalAuth)
        {
            if (string.IsNullOrWhiteSpace(calendarId))
            {
                return CalendarResult.Fail<CalendarConfigResponse>(
                    StatusCodes.Status400BadRequest,
                    $"{provider} requires a valid CalendarId.");
            }

            if (string.IsNullOrWhiteSpace(protectedToken))
            {
                return CalendarResult.Fail<CalendarConfigResponse>(
                    StatusCodes.Status400BadRequest,
                    $"{provider} requires an AccessToken.");
            }
        }

        var updatedConfig = new TenantCalendarConfig(
            Provider: provider,
            CalendarId: calendarId ?? (string.Equals(provider, CalendarProviders.Stub, StringComparison.Ordinal) ? tenant.Slug : null),
            SyncBusySlots: request.SyncBusySlots,
            SyncConfirmedTours: request.SyncConfirmedTours,
            ProtectedAccessToken: protectedToken);

        tenant.ProviderConfigJson = MergeCalendarSection(tenant.ProviderConfigJson, updatedConfig);
        await dbContext.SaveChangesAsync(cancellationToken);

        return CalendarResult.Ok(MapConfig(updatedConfig));
    }

    public async Task<IReadOnlyList<CalendarBusySlot>> GetBusySlotsAsync(
        DateTimeOffset rangeStartUtc,
        DateTimeOffset rangeEndUtc,
        CancellationToken cancellationToken = default)
    {
        Tenant? tenant;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        }

        if (tenant is null)
        {
            return [];
        }

        var config = ParseCalendarConfig(tenant);
        if (!config.SyncBusySlots)
        {
            return [];
        }

        try
        {
            var provider = _providerFactory.CreateProvider(config);
            return await provider.GetBusySlotsAsync(rangeStartUtc, rangeEndUtc, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCalendarSyncWarning(_logger, "GetBusySlots", tenant.Id, config.Provider, ex);
            return [];
        }
    }

    public async Task<CalendarSyncEventResponse> SyncTourBookedAsync(
        CalendarEventRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Tenant? tenant;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        }

        if (tenant is null)
        {
            return new CalendarSyncEventResponse(_options.DefaultProvider, false, null, "Active tenant not resolved.");
        }

        var config = ParseCalendarConfig(tenant);
        if (!config.SyncConfirmedTours)
        {
            return new CalendarSyncEventResponse(config.Provider, false, null, "Calendar sync for confirmed tours is disabled.");
        }

        try
        {
            var provider = _providerFactory.CreateProvider(config);
            return await provider.CreateEventAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCalendarSyncWarning(_logger, "CreateEvent", tenant.Id, config.Provider, ex);
            return new CalendarSyncEventResponse(config.Provider, false, null, ex.Message);
        }
    }

    public async Task<bool> DeleteSyncedEventAsync(
        string externalEventId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(externalEventId))
        {
            return false;
        }

        Tenant? tenant;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        }

        if (tenant is null)
        {
            return false;
        }

        var config = ParseCalendarConfig(tenant);
        try
        {
            var provider = _providerFactory.CreateProvider(config);
            return await provider.DeleteEventAsync(externalEventId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCalendarSyncWarning(_logger, "DeleteEvent", tenant.Id, config.Provider, ex);
            return false;
        }
    }

    public async Task<CalendarResult<CalendarTestConnectionResponse>> TestConnectionAsync(
        CancellationToken cancellationToken = default)
    {
        Tenant? tenant;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await GetActiveTenantAsync(dbContext, asNoTracking: true, cancellationToken);
        }

        if (tenant is null)
        {
            return CalendarResult.Fail<CalendarTestConnectionResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant was not found.");
        }

        var config = ParseCalendarConfig(tenant);
        var nowUtc = _timeProvider.GetUtcNow();

        try
        {
            var provider = _providerFactory.CreateProvider(config);
            var busySlots = await provider.GetBusySlotsAsync(nowUtc, nowUtc.AddHours(24), cancellationToken);
            return CalendarResult.Ok(new CalendarTestConnectionResponse(
                Provider: provider.ProviderName,
                Succeeded: true,
                BusySlotCount: busySlots.Count,
                ErrorMessage: null,
                TestedAtUtc: nowUtc));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCalendarSyncWarning(_logger, "TestConnection", tenant.Id, config.Provider, ex);
            return CalendarResult.Ok(new CalendarTestConnectionResponse(
                Provider: config.Provider,
                Succeeded: false,
                BusySlotCount: 0,
                ErrorMessage: ex.Message,
                TestedAtUtc: nowUtc));
        }
    }

    private async Task<Tenant?> GetActiveTenantAsync(
        AppDbContext dbContext,
        bool asNoTracking,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return null;
        }

        var tenantId = _tenantContext.TenantId.Value;
        IQueryable<Tenant> query = dbContext.Tenants;
        if (asNoTracking)
        {
            query = query.AsNoTracking();
        }

        return await query.FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
    }

    private TenantCalendarConfig ParseCalendarConfig(Tenant tenant)
    {
        var fallback = new TenantCalendarConfig(
            Provider: _options.DefaultProvider,
            CalendarId: tenant.Slug,
            SyncBusySlots: true,
            SyncConfirmedTours: true,
            ProtectedAccessToken: null);

        if (string.IsNullOrWhiteSpace(tenant.ProviderConfigJson))
        {
            return fallback;
        }

        try
        {
            var root = JsonNode.Parse(tenant.ProviderConfigJson) as JsonObject;
            if (root is null || !root.TryGetPropertyValue(CalendarJsonSection, out var sectionNode) || sectionNode is null)
            {
                return fallback;
            }

            var parsed = sectionNode.Deserialize<TenantCalendarConfig>(JsonOptions);
            if (parsed is null)
            {
                return fallback;
            }

            var provider = string.IsNullOrWhiteSpace(parsed.Provider) ? _options.DefaultProvider : parsed.Provider.Trim();
            var calendarId = string.IsNullOrWhiteSpace(parsed.CalendarId) && string.Equals(provider, CalendarProviders.Stub, StringComparison.Ordinal)
                ? tenant.Slug
                : parsed.CalendarId;

            return parsed with { Provider = provider, CalendarId = calendarId };
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    private static string MergeCalendarSection(string existingJson, TenantCalendarConfig calendarConfig)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(string.IsNullOrWhiteSpace(existingJson) ? "{}" : existingJson) as JsonObject
                   ?? new JsonObject();
        }
        catch (JsonException)
        {
            root = new JsonObject();
        }

        root[CalendarJsonSection] = JsonSerializer.SerializeToNode(calendarConfig);
        return root.ToJsonString();
    }

    private static CalendarConfigResponse MapConfig(TenantCalendarConfig config) =>
        new(
            Provider: config.Provider,
            CalendarId: config.CalendarId,
            SyncBusySlots: config.SyncBusySlots,
            SyncConfirmedTours: config.SyncConfirmedTours,
            HasAccessToken: !string.IsNullOrWhiteSpace(config.ProtectedAccessToken));

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Calendar {Operation} failed for tenant {TenantId} using provider {Provider}")]
    private static partial void LogCalendarSyncWarning(ILogger logger, string operation, Guid tenantId, string provider, Exception exception);
}

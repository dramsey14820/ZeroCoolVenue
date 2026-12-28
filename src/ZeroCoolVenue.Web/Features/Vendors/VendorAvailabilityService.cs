using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.Vendors;

public sealed partial class VendorAvailabilityService : IVendorAvailabilityService
{
    private const int MinEventsPerDay = 1;
    private const int MaxEventsPerDayLimit = 20;
    private const int MinCalendarYear = 2000;
    private const int MaxCalendarYear = 2100;

    private static readonly HashSet<string> AllowedOverrideStatuses = new(
        VendorAvailabilityOverrideStatuses.All,
        StringComparer.Ordinal);

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ICurrentUserService _currentUserService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<VendorAvailabilityService> _logger;

    public VendorAvailabilityService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ICurrentUserService currentUserService,
        TimeProvider timeProvider,
        ILogger<VendorAvailabilityService> logger)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _currentUserService = currentUserService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<VendorResult<VendorAvailabilityScheduleResponse>> GetMyScheduleAsync(
        CancellationToken cancellationToken = default)
    {
        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail<VendorAvailabilityScheduleResponse>(authError.Value.StatusCode, authError.Value.Message);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var accountId = await ResolveVendorAccountIdAsync(dbContext, userId, cancellationToken);
        if (!accountId.HasValue)
        {
            return VendorResult.Fail<VendorAvailabilityScheduleResponse>(
                StatusCodes.Status404NotFound,
                "Vendor marketplace profile not found.");
        }

        return VendorResult.Ok(await BuildScheduleResponseAsync(dbContext, accountId.Value, cancellationToken));
    }

    public async Task<VendorResult<VendorAvailabilityScheduleResponse>> UpdateMyWeeklyScheduleAsync(
        UpdateVendorWeeklyAvailabilityRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail<VendorAvailabilityScheduleResponse>(authError.Value.StatusCode, authError.Value.Message);
        }

        if (request.Days is null || request.Days.Count == 0 || request.Days.Count > 7)
        {
            return VendorResult.Fail<VendorAvailabilityScheduleResponse>(
                StatusCodes.Status400BadRequest,
                "Provide between 1 and 7 day-of-week availability rules.");
        }

        var validatedDays = new Dictionary<int, VendorWeeklyAvailabilityDayDto>();
        foreach (var day in request.Days)
        {
            if (day.DayOfWeek is < 0 or > 6)
            {
                return VendorResult.Fail<VendorAvailabilityScheduleResponse>(
                    StatusCodes.Status400BadRequest,
                    "DayOfWeek must be between 0 (Sunday) and 6 (Saturday).");
            }

            if (day.MaxEventsPerDay is < MinEventsPerDay or > MaxEventsPerDayLimit)
            {
                return VendorResult.Fail<VendorAvailabilityScheduleResponse>(
                    StatusCodes.Status400BadRequest,
                    $"MaxEventsPerDay must be between {MinEventsPerDay} and {MaxEventsPerDayLimit}.");
            }

            var timeError = ValidateTimeRange(day.StartTime, day.EndTime, out var normalizedStart, out var normalizedEnd);
            if (timeError is not null)
            {
                return VendorResult.Fail<VendorAvailabilityScheduleResponse>(StatusCodes.Status400BadRequest, timeError);
            }

            validatedDays[day.DayOfWeek] = new VendorWeeklyAvailabilityDayDto(
                DayOfWeek: day.DayOfWeek,
                IsAvailable: day.IsAvailable,
                StartTime: day.IsAvailable ? normalizedStart : null,
                EndTime: day.IsAvailable ? normalizedEnd : null,
                MaxEventsPerDay: day.MaxEventsPerDay);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var accountId = await ResolveVendorAccountIdAsync(dbContext, userId, cancellationToken);
        if (!accountId.HasValue)
        {
            return VendorResult.Fail<VendorAvailabilityScheduleResponse>(
                StatusCodes.Status404NotFound,
                "Vendor marketplace profile not found.");
        }

        var existingRows = await dbContext.VendorWeeklyAvailabilities
            .Where(w => w.VendorAccountId == accountId.Value)
            .ToListAsync(cancellationToken);

        var existingByDow = existingRows.ToDictionary(w => w.DayOfWeek);
        var now = _timeProvider.GetUtcNow();

        foreach (var (_, dto) in validatedDays)
        {
            if (existingByDow.TryGetValue(dto.DayOfWeek, out var existing))
            {
                existing.IsAvailable = dto.IsAvailable;
                existing.StartTime = dto.StartTime;
                existing.EndTime = dto.EndTime;
                existing.MaxEventsPerDay = dto.MaxEventsPerDay;
                existing.UpdatedAtUtc = now;
            }
            else
            {
                dbContext.VendorWeeklyAvailabilities.Add(new VendorWeeklyAvailability
                {
                    Id = Guid.NewGuid(),
                    VendorAccountId = accountId.Value,
                    DayOfWeek = dto.DayOfWeek,
                    IsAvailable = dto.IsAvailable,
                    StartTime = dto.StartTime,
                    EndTime = dto.EndTime,
                    MaxEventsPerDay = dto.MaxEventsPerDay,
                    UpdatedAtUtc = now
                });
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        LogWeeklyScheduleUpdated(_logger, accountId.Value, validatedDays.Count);

        return VendorResult.Ok(await BuildScheduleResponseAsync(dbContext, accountId.Value, cancellationToken));
    }

    public async Task<VendorResult<VendorAvailabilityOverrideDto>> UpsertMyOverrideAsync(
        UpsertVendorAvailabilityOverrideRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail<VendorAvailabilityOverrideDto>(authError.Value.StatusCode, authError.Value.Message);
        }

        if (request.Date.Year is < MinCalendarYear or > MaxCalendarYear)
        {
            return VendorResult.Fail<VendorAvailabilityOverrideDto>(
                StatusCodes.Status400BadRequest,
                $"Date year must be between {MinCalendarYear} and {MaxCalendarYear}.");
        }

        var status = request.Status?.Trim() ?? string.Empty;
        if (!AllowedOverrideStatuses.Contains(status))
        {
            return VendorResult.Fail<VendorAvailabilityOverrideDto>(
                StatusCodes.Status400BadRequest,
                $"Status must be one of: {string.Join(", ", VendorAvailabilityOverrideStatuses.All)}.");
        }

        if (request.MaxEventsOverride.HasValue
            && request.MaxEventsOverride.Value is < MinEventsPerDay or > MaxEventsPerDayLimit)
        {
            return VendorResult.Fail<VendorAvailabilityOverrideDto>(
                StatusCodes.Status400BadRequest,
                $"MaxEventsOverride must be between {MinEventsPerDay} and {MaxEventsPerDayLimit}.");
        }

        if (!string.IsNullOrWhiteSpace(request.Note) && request.Note.Trim().Length > 300)
        {
            return VendorResult.Fail<VendorAvailabilityOverrideDto>(
                StatusCodes.Status400BadRequest,
                "Note must be 300 characters or fewer.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var accountId = await ResolveVendorAccountIdAsync(dbContext, userId, cancellationToken);
        if (!accountId.HasValue)
        {
            return VendorResult.Fail<VendorAvailabilityOverrideDto>(
                StatusCodes.Status404NotFound,
                "Vendor marketplace profile not found.");
        }

        var now = _timeProvider.GetUtcNow();
        var normalizedNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        var effectiveMaxOverride = string.Equals(status, VendorAvailabilityOverrideStatuses.Available, StringComparison.Ordinal)
            ? request.MaxEventsOverride
            : null;

        var existing = await dbContext.VendorAvailabilityOverrides
            .FirstOrDefaultAsync(
                o => o.VendorAccountId == accountId.Value && o.Date == request.Date,
                cancellationToken);

        if (existing is not null)
        {
            existing.Status = status;
            existing.MaxEventsOverride = effectiveMaxOverride;
            existing.Note = normalizedNote;
            existing.UpdatedAtUtc = now;
            await dbContext.SaveChangesAsync(cancellationToken);
            return VendorResult.Ok(MapOverride(existing));
        }

        var created = new VendorAvailabilityOverride
        {
            Id = Guid.NewGuid(),
            VendorAccountId = accountId.Value,
            Date = request.Date,
            Status = status,
            MaxEventsOverride = effectiveMaxOverride,
            Note = normalizedNote,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        dbContext.VendorAvailabilityOverrides.Add(created);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return VendorResult.Fail<VendorAvailabilityOverrideDto>(
                StatusCodes.Status409Conflict,
                "An availability override for this date was updated concurrently. Please retry.");
        }

        return VendorResult.Ok(MapOverride(created), StatusCodes.Status201Created);
    }

    public async Task<VendorResult> DeleteMyOverrideAsync(
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail(authError.Value.StatusCode, authError.Value.Message);
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var accountId = await ResolveVendorAccountIdAsync(dbContext, userId, cancellationToken);
        if (!accountId.HasValue)
        {
            return VendorResult.Fail(StatusCodes.Status404NotFound, "Vendor marketplace profile not found.");
        }

        var existing = await dbContext.VendorAvailabilityOverrides
            .FirstOrDefaultAsync(
                o => o.VendorAccountId == accountId.Value && o.Date == date,
                cancellationToken);

        if (existing is null)
        {
            return VendorResult.Fail(StatusCodes.Status404NotFound, "Availability override not found for this date.");
        }

        dbContext.VendorAvailabilityOverrides.Remove(existing);
        await dbContext.SaveChangesAsync(cancellationToken);
        return VendorResult.Ok();
    }

    public async Task<VendorResult<VendorCalendarMonthResponse>> GetMyCalendarMonthAsync(
        int year,
        int month,
        CancellationToken cancellationToken = default)
    {
        var authError = ValidateVendorCaller(out var userId);
        if (authError is not null)
        {
            return VendorResult.Fail<VendorCalendarMonthResponse>(authError.Value.StatusCode, authError.Value.Message);
        }

        if (year is < MinCalendarYear or > MaxCalendarYear || month is < 1 or > 12)
        {
            return VendorResult.Fail<VendorCalendarMonthResponse>(
                StatusCodes.Status400BadRequest,
                $"Year must be between {MinCalendarYear} and {MaxCalendarYear}, and month must be between 1 and 12.");
        }

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var accountId = await ResolveVendorAccountIdAsync(dbContext, userId, cancellationToken);
        if (!accountId.HasValue)
        {
            return VendorResult.Fail<VendorCalendarMonthResponse>(
                StatusCodes.Status404NotFound,
                "Vendor marketplace profile not found.");
        }

        var daysInMonth = DateTime.DaysInMonth(year, month);
        var firstDay = new DateOnly(year, month, 1);
        var lastDay = new DateOnly(year, month, daysInMonth);
        var now = _timeProvider.GetUtcNow();

        var weeklyByDow = (await dbContext.VendorWeeklyAvailabilities
            .AsNoTracking()
            .Where(w => w.VendorAccountId == accountId.Value)
            .ToListAsync(cancellationToken))
            .ToDictionary(w => w.DayOfWeek);

        var overridesByDate = (await dbContext.VendorAvailabilityOverrides
            .AsNoTracking()
            .Where(o => o.VendorAccountId == accountId.Value && o.Date >= firstDay && o.Date <= lastDay)
            .ToListAsync(cancellationToken))
            .ToDictionary(o => o.Date);

        var candidateLegs = await dbContext.ReservationVendorLegs
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(l => l.Reservation)
            .Include(l => l.Tenant)
            .Include(l => l.VenueVendor)
            .Where(l =>
                l.VenueVendor != null
                && l.VenueVendor.VendorAccountId == accountId.Value
                && l.Reservation != null
                && l.Reservation.EventDate >= firstDay
                && l.Reservation.EventDate <= lastDay
                && (l.Reservation.Status == ReservationStatuses.DateHeld
                    || l.Reservation.Status == ReservationStatuses.Contracted)
                && (l.LegStatus == VendorLegStatuses.Confirmed
                    || l.LegStatus == VendorLegStatuses.PendingVendorConfirmation))
            .ToListAsync(cancellationToken);

        var activeLegsByDate = candidateLegs
            .Where(l => IsActiveBlockingLeg(l, now))
            .GroupBy(l => l.Reservation!.EventDate)
            .ToDictionary(g => g.Key, g => g.ToList());

        var days = new List<VendorCalendarDayDto>(daysInMonth);
        for (var dayNum = 1; dayNum <= daysInMonth; dayNum++)
        {
            var currentDate = new DateOnly(year, month, dayNum);
            var dow = (int)currentDate.DayOfWeek;
            weeklyByDow.TryGetValue(dow, out var weekly);
            overridesByDate.TryGetValue(currentDate, out var dateOverride);
            activeLegsByDate.TryGetValue(currentDate, out var dayLegs);

            var bookedEvents = dayLegs is null
                ? []
                : dayLegs
                    .Select(l => new VendorCalendarBookedEventDto(
                        ReservationId: l.ReservationId,
                        TenantId: l.TenantId,
                        VenueName: l.Tenant?.Name ?? string.Empty,
                        OfferingName: l.OfferingNameSnapshot,
                        LegStatus: l.LegStatus))
                    .ToList();

            var distinctReservationCount = dayLegs is null
                ? 0
                : dayLegs.Select(l => l.ReservationId).Distinct().Count();

            var eval = EvaluateSingleDay(
                accountId.Value,
                currentDate,
                weekly,
                dateOverride,
                distinctReservationCount);

            days.Add(new VendorCalendarDayDto(
                Date: currentDate,
                IsAvailable: eval.IsAvailable,
                Reason: eval.Reason,
                WeeklyAvailable: weekly?.IsAvailable ?? true,
                OverrideStatus: dateOverride?.Status,
                OverrideNote: dateOverride?.Note,
                MaxEventsPerDay: eval.MaxEventsPerDay,
                BookedEventCount: eval.BookedEventCount,
                BookedEvents: bookedEvents));
        }

        return VendorResult.Ok(new VendorCalendarMonthResponse(
            VendorAccountId: accountId.Value,
            Year: year,
            Month: month,
            Days: days));
    }

    public async Task<IReadOnlyDictionary<Guid, VendorDateAvailabilityDto>> EvaluateForDateAsync(
        IReadOnlyCollection<Guid> vendorAccountIds,
        DateOnly eventDate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(vendorAccountIds);

        var distinctIds = vendorAccountIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        if (distinctIds.Count == 0)
        {
            return new Dictionary<Guid, VendorDateAvailabilityDto>();
        }

        var dow = (int)eventDate.DayOfWeek;
        var now = _timeProvider.GetUtcNow();

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var weeklyByAccount = (await dbContext.VendorWeeklyAvailabilities
            .AsNoTracking()
            .Where(w => distinctIds.Contains(w.VendorAccountId) && w.DayOfWeek == dow)
            .ToListAsync(cancellationToken))
            .ToDictionary(w => w.VendorAccountId);

        var overridesByAccount = (await dbContext.VendorAvailabilityOverrides
            .AsNoTracking()
            .Where(o => distinctIds.Contains(o.VendorAccountId) && o.Date == eventDate)
            .ToListAsync(cancellationToken))
            .ToDictionary(o => o.VendorAccountId);

        var candidateLegs = await dbContext.ReservationVendorLegs
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(l => l.Reservation)
            .Include(l => l.VenueVendor)
            .Where(l =>
                l.VenueVendor != null
                && distinctIds.Contains(l.VenueVendor.VendorAccountId)
                && l.Reservation != null
                && l.Reservation.EventDate == eventDate
                && (l.Reservation.Status == ReservationStatuses.DateHeld
                    || l.Reservation.Status == ReservationStatuses.Contracted)
                && (l.LegStatus == VendorLegStatuses.Confirmed
                    || l.LegStatus == VendorLegStatuses.PendingVendorConfirmation))
            .ToListAsync(cancellationToken);

        var activeBookingCountByAccount = candidateLegs
            .Where(l => IsActiveBlockingLeg(l, now))
            .GroupBy(l => l.VenueVendor!.VendorAccountId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(l => l.ReservationId).Distinct().Count());

        var results = new Dictionary<Guid, VendorDateAvailabilityDto>(distinctIds.Count);
        foreach (var accountId in distinctIds)
        {
            weeklyByAccount.TryGetValue(accountId, out var weekly);
            overridesByAccount.TryGetValue(accountId, out var dateOverride);
            var bookedCount = activeBookingCountByAccount.GetValueOrDefault(accountId);

            results[accountId] = EvaluateSingleDay(
                accountId,
                eventDate,
                weekly,
                dateOverride,
                bookedCount);
        }

        return results;
    }

    private static VendorDateAvailabilityDto EvaluateSingleDay(
        Guid vendorAccountId,
        DateOnly date,
        VendorWeeklyAvailability? weekly,
        VendorAvailabilityOverride? dateOverride,
        int distinctBookedEvents)
    {
        var baseMax = Math.Clamp(weekly?.MaxEventsPerDay ?? 1, MinEventsPerDay, MaxEventsPerDayLimit);

        if (dateOverride is not null)
        {
            if (string.Equals(dateOverride.Status, VendorAvailabilityOverrideStatuses.Unavailable, StringComparison.Ordinal))
            {
                return new VendorDateAvailabilityDto(
                    vendorAccountId,
                    date,
                    IsAvailable: false,
                    Reason: VendorAvailabilityReasons.BlackoutDate,
                    MaxEventsPerDay: 0,
                    BookedEventCount: distinctBookedEvents,
                    Message: "Vendor is unavailable on this date.");
            }

            if (string.Equals(dateOverride.Status, VendorAvailabilityOverrideStatuses.Booked, StringComparison.Ordinal))
            {
                return new VendorDateAvailabilityDto(
                    vendorAccountId,
                    date,
                    IsAvailable: false,
                    Reason: VendorAvailabilityReasons.ManuallyBlocked,
                    MaxEventsPerDay: 0,
                    BookedEventCount: distinctBookedEvents,
                    Message: "Vendor is booked on this date.");
            }

            if (string.Equals(dateOverride.Status, VendorAvailabilityOverrideStatuses.Available, StringComparison.Ordinal))
            {
                var effectiveMax = Math.Clamp(
                    dateOverride.MaxEventsOverride ?? baseMax,
                    MinEventsPerDay,
                    MaxEventsPerDayLimit);

                return EvaluateBookingCapacity(vendorAccountId, date, effectiveMax, distinctBookedEvents);
            }
        }

        if (weekly is not null && !weekly.IsAvailable)
        {
            return new VendorDateAvailabilityDto(
                vendorAccountId,
                date,
                IsAvailable: false,
                Reason: VendorAvailabilityReasons.ClosedDayOfWeek,
                MaxEventsPerDay: 0,
                BookedEventCount: distinctBookedEvents,
                Message: $"Vendor does not normally operate on {date.DayOfWeek}s.");
        }

        return EvaluateBookingCapacity(vendorAccountId, date, baseMax, distinctBookedEvents);
    }

    private static VendorDateAvailabilityDto EvaluateBookingCapacity(
        Guid vendorAccountId,
        DateOnly date,
        int maxEventsPerDay,
        int distinctBookedEvents)
    {
        if (distinctBookedEvents >= maxEventsPerDay)
        {
            return new VendorDateAvailabilityDto(
                vendorAccountId,
                date,
                IsAvailable: false,
                Reason: VendorAvailabilityReasons.AlreadyBooked,
                MaxEventsPerDay: maxEventsPerDay,
                BookedEventCount: distinctBookedEvents,
                Message: "Vendor is already booked on this date.");
        }

        return new VendorDateAvailabilityDto(
            vendorAccountId,
            date,
            IsAvailable: true,
            Reason: VendorAvailabilityReasons.Available,
            MaxEventsPerDay: maxEventsPerDay,
            BookedEventCount: distinctBookedEvents,
            Message: null);
    }

    private static bool IsActiveBlockingLeg(ReservationVendorLeg leg, DateTimeOffset nowUtc)
    {
        if (string.Equals(leg.LegStatus, VendorLegStatuses.Confirmed, StringComparison.Ordinal))
        {
            return true;
        }

        return string.Equals(leg.LegStatus, VendorLegStatuses.PendingVendorConfirmation, StringComparison.Ordinal)
            && leg.HoldExpiresAtUtc > nowUtc;
    }

    private static async Task<VendorAvailabilityScheduleResponse> BuildScheduleResponseAsync(
        AppDbContext dbContext,
        Guid vendorAccountId,
        CancellationToken cancellationToken)
    {
        var weeklyRows = await dbContext.VendorWeeklyAvailabilities
            .AsNoTracking()
            .Where(w => w.VendorAccountId == vendorAccountId)
            .ToListAsync(cancellationToken);

        var byDow = weeklyRows.ToDictionary(w => w.DayOfWeek);
        var normalizedDays = new List<VendorWeeklyAvailabilityDayDto>(7);
        for (var dow = 0; dow <= 6; dow++)
        {
            if (byDow.TryGetValue(dow, out var row))
            {
                normalizedDays.Add(new VendorWeeklyAvailabilityDayDto(
                    DayOfWeek: dow,
                    IsAvailable: row.IsAvailable,
                    StartTime: row.StartTime,
                    EndTime: row.EndTime,
                    MaxEventsPerDay: row.MaxEventsPerDay));
            }
            else
            {
                normalizedDays.Add(new VendorWeeklyAvailabilityDayDto(
                    DayOfWeek: dow,
                    IsAvailable: true,
                    StartTime: null,
                    EndTime: null,
                    MaxEventsPerDay: 1));
            }
        }

        var overrides = await dbContext.VendorAvailabilityOverrides
            .AsNoTracking()
            .Where(o => o.VendorAccountId == vendorAccountId)
            .OrderBy(o => o.Date)
            .ToListAsync(cancellationToken);

        return new VendorAvailabilityScheduleResponse(
            VendorAccountId: vendorAccountId,
            WeeklyDays: normalizedDays,
            Overrides: overrides.Select(MapOverride).ToList());
    }

    private static VendorAvailabilityOverrideDto MapOverride(VendorAvailabilityOverride entity) =>
        new(
            Id: entity.Id,
            Date: entity.Date,
            Status: entity.Status,
            MaxEventsOverride: entity.MaxEventsOverride,
            Note: entity.Note,
            UpdatedAtUtc: entity.UpdatedAtUtc);

    private (int StatusCode, string Message)? ValidateVendorCaller(out Guid userId)
    {
        userId = Guid.Empty;
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return (StatusCodes.Status401Unauthorized, "Vendor authentication is required.");
        }

        if (!_currentUserService.IsInRole(AppRoles.Vendor))
        {
            return (StatusCodes.Status403Forbidden, "Only vendor accounts can manage vendor availability.");
        }

        userId = _currentUserService.UserId.Value;
        return null;
    }

    private static async Task<Guid?> ResolveVendorAccountIdAsync(
        AppDbContext dbContext,
        Guid userId,
        CancellationToken cancellationToken) =>
        await dbContext.VendorAccounts
            .AsNoTracking()
            .Where(a => a.UserId == userId)
            .Select(a => (Guid?)a.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private static string? ValidateTimeRange(
        string? startTime,
        string? endTime,
        out string? normalizedStart,
        out string? normalizedEnd)
    {
        normalizedStart = null;
        normalizedEnd = null;

        var hasStart = !string.IsNullOrWhiteSpace(startTime);
        var hasEnd = !string.IsNullOrWhiteSpace(endTime);

        if (!hasStart && !hasEnd)
        {
            return null;
        }

        if (hasStart != hasEnd)
        {
            return "Both StartTime and EndTime must be provided together in HH:mm format.";
        }

        if (!TimeOnly.TryParseExact(startTime!.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || !TimeOnly.TryParseExact(endTime!.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
        {
            return "StartTime and EndTime must be valid 24-hour times in HH:mm format.";
        }

        if (start >= end)
        {
            return "StartTime must be earlier than EndTime.";
        }

        normalizedStart = start.ToString("HH:mm", CultureInfo.InvariantCulture);
        normalizedEnd = end.ToString("HH:mm", CultureInfo.InvariantCulture);
        return null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Updated weekly availability for vendor account {VendorAccountId} ({DaysCount} day rules).")]
    private static partial void LogWeeklyScheduleUpdated(ILogger logger, Guid vendorAccountId, int daysCount);
}

using System.Net.Mail;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Calendar;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Tours;

public sealed partial class TourBookingService : ITourBookingService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly TenantBookingRules DefaultBookingRules = new(
        AllowedDaysOfWeek: [1, 2, 3, 4, 5, 6],
        StartHourLocal: 11,
        EndHourLocal: 19,
        SlotDurationMinutes: 60,
        MinLeadHours: 48);

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly ITourSlotEngine _slotEngine;
    private readonly INotificationService _notificationService;
    private readonly ICalendarSyncService _calendarSyncService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TourBookingService> _logger;
    private readonly IAuthService? _authService;

    public TourBookingService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        ITourSlotEngine slotEngine,
        INotificationService notificationService,
        ICalendarSyncService calendarSyncService,
        TimeProvider timeProvider,
        ILogger<TourBookingService> logger,
        IAuthService? authService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(slotEngine);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(calendarSyncService);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _slotEngine = slotEngine;
        _notificationService = notificationService;
        _calendarSyncService = calendarSyncService;
        _timeProvider = timeProvider;
        _logger = logger;
        _authService = authService;
    }

    public async Task<TourResult<TourDaySlotsResponse>> GetAvailableSlotsAsync(
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        Tenant? tenant;
        HashSet<DateTimeOffset> confirmedStarts;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return TourResult.Fail<TourDaySlotsResponse>(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
            }

            confirmedStarts = await GetConfirmedSlotStartsAsync(dbContext, date, tenant.TimeZoneId, cancellationToken);
        }

        var rules = DeserializeBookingRules(tenant.BookingRulesJson);
        var (dayRangeStartUtc, dayRangeEndUtc) = GetDayUtcBounds(date, tenant.TimeZoneId);
        var externalBusySlots = await _calendarSyncService.GetBusySlotsAsync(dayRangeStartUtc, dayRangeEndUtc, cancellationToken);
        var response = _slotEngine.GenerateDaySlots(
            date,
            tenant.TimeZoneId,
            rules,
            _timeProvider.GetUtcNow(),
            confirmedStarts,
            externalBusySlots);

        return TourResult.Ok(response);
    }

    public Task<TourResult<TourBookingResponse>> BookTourAsync(
        BookTourRequest request,
        CancellationToken cancellationToken = default) =>
        BookTourCoreAsync(request, explicitCustomerUserId: null, cancellationToken);

    public async Task<TourResult<TourBookingResponse>> RegisterAndBookTourAsync(
        RegisterAndBookTourRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_authService is null)
        {
            return TourResult.Fail<TourBookingResponse>(
                StatusCodes.Status500InternalServerError,
                "Customer registration service is unavailable.");
        }

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
        {
            return TourResult.Fail<TourBookingResponse>(
                StatusCodes.Status400BadRequest,
                "Password must be at least 8 characters.");
        }

        var bookRequest = new BookTourRequest(
            TourStartUtc: request.TourStartUtc,
            FullName: request.FullName,
            Email: request.Email,
            Phone: request.Phone,
            EventType: request.EventType,
            PreferredEventDate: request.PreferredEventDate,
            GuestCountRange: request.GuestCountRange,
            Notes: request.Notes);

        var validationError = ValidateBookTourRequest(bookRequest);
        if (validationError is not null)
        {
            return TourResult.Fail<TourBookingResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        Tenant? tenant;
        var normalizedStartUtc = request.TourStartUtc.ToUniversalTime();
        await using (var checkContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await ResolveActiveTenantAsync(checkContext, cancellationToken);
            if (tenant is null)
            {
                return TourResult.Fail<TourBookingResponse>(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
            }

            if (!tenant.IsSitePublished)
            {
                return TourResult.Fail<TourBookingResponse>(
                    StatusCodes.Status403Forbidden,
                    "This venue is not live yet and is not accepting tour bookings.");
            }

            var rules = DeserializeBookingRules(tenant.BookingRulesJson);
            if (!_slotEngine.IsValidSlotStart(
                    normalizedStartUtc,
                    tenant.TimeZoneId,
                    rules,
                    _timeProvider.GetUtcNow(),
                    out _,
                    out var slotValidationError))
            {
                return TourResult.Fail<TourBookingResponse>(
                    StatusCodes.Status400BadRequest,
                    slotValidationError ?? "Invalid tour slot selected.");
            }

            var alreadyBooked = await checkContext.TourBookings
                .AsNoTracking()
                .AnyAsync(
                    b => b.Status == TourBookingStatuses.Confirmed && b.TourStartUtc == normalizedStartUtc,
                    cancellationToken);

            if (alreadyBooked)
            {
                return TourResult.Fail<TourBookingResponse>(
                    StatusCodes.Status409Conflict,
                    "The selected private tour slot is no longer available. Please choose another time.");
            }
        }

        var registrationResult = await _authService.RegisterCustomerAsync(
            new RegisterCustomerRequest(request.FullName.Trim(), request.Email.Trim(), request.Password),
            cancellationToken);

        if (!registrationResult.Succeeded || registrationResult.User is null)
        {
            return TourResult.Fail<TourBookingResponse>(
                registrationResult.StatusCode,
                registrationResult.ErrorMessage ?? "Unable to create customer account.");
        }

        return await BookTourCoreAsync(bookRequest, registrationResult.User.UserId, cancellationToken);
    }

    private async Task<TourResult<TourBookingResponse>> BookTourCoreAsync(
        BookTourRequest request,
        Guid? explicitCustomerUserId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        Tenant? tenant;
        await using (var readContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await ResolveActiveTenantAsync(readContext, cancellationToken);
        }

        if (tenant is null)
        {
            return TourResult.Fail<TourBookingResponse>(StatusCodes.Status404NotFound, "Active venue tenant not resolved.");
        }

        if (!tenant.IsSitePublished)
        {
            return TourResult.Fail<TourBookingResponse>(
                StatusCodes.Status403Forbidden,
                "This venue is not live yet and is not accepting tour bookings.");
        }

        var validationError = ValidateBookTourRequest(request);
        if (validationError is not null)
        {
            return TourResult.Fail<TourBookingResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        var rules = DeserializeBookingRules(tenant.BookingRulesJson);
        var nowUtc = _timeProvider.GetUtcNow();
        var normalizedStartUtc = request.TourStartUtc.ToUniversalTime();

        if (!_slotEngine.IsValidSlotStart(
                normalizedStartUtc,
                tenant.TimeZoneId,
                rules,
                nowUtc,
                out var slotEndUtc,
                out var slotValidationError))
        {
            return TourResult.Fail<TourBookingResponse>(
                StatusCodes.Status400BadRequest,
                slotValidationError ?? "Invalid tour slot selected.");
        }

        var linkedCustomerId = explicitCustomerUserId ?? ResolveLinkedCustomerUserId(tenant.Id);
        var trimmedFullName = request.FullName.Trim();
        var trimmedEmail = request.Email.Trim();
        var trimmedPhone = NormalizeOptional(request.Phone, 40);

        Lead lead;
        TourBooking booking;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        await using (var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken))
        {
            var alreadyBooked = await dbContext.TourBookings
                .AsNoTracking()
                .AnyAsync(
                    b => b.Status == TourBookingStatuses.Confirmed && b.TourStartUtc == normalizedStartUtc,
                    cancellationToken);

            if (alreadyBooked)
            {
                await transaction.RollbackAsync(cancellationToken);
                return TourResult.Fail<TourBookingResponse>(
                    StatusCodes.Status409Conflict,
                    "The selected private tour slot is no longer available. Please choose another time.");
            }

            lead = new Lead
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                CustomerUserId = linkedCustomerId,
                FullName = trimmedFullName,
                Email = trimmedEmail,
                Phone = trimmedPhone,
                EventType = NormalizeOptional(request.EventType, 80),
                PreferredEventDate = request.PreferredEventDate,
                GuestCountRange = NormalizeOptional(request.GuestCountRange, 60),
                Notes = NormalizeOptional(request.Notes, 2000),
                Source = LeadSources.TourBooking,
                Status = LeadStatuses.TourScheduled,
                CreatedAtUtc = nowUtc
            };

            booking = new TourBooking
            {
                Id = Guid.NewGuid(),
                TenantId = tenant.Id,
                LeadId = lead.Id,
                CustomerUserId = linkedCustomerId,
                TourStartUtc = normalizedStartUtc,
                TourEndUtc = slotEndUtc,
                Status = TourBookingStatuses.Confirmed,
                CreatedAtUtc = nowUtc
            };

            dbContext.Leads.Add(lead);
            dbContext.TourBookings.Add(booking);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
            {
                await transaction.RollbackAsync(cancellationToken);
                LogSlotRaceConflict(_logger, tenant.Id, normalizedStartUtc);
                return TourResult.Fail<TourBookingResponse>(
                    StatusCodes.Status409Conflict,
                    "The selected private tour slot was just booked by another guest. Please choose another time.");
            }
        }

        var localLabel = _slotEngine.FormatLocalTourLabel(booking.TourStartUtc, booking.TourEndUtc, tenant.TimeZoneId);
        await TrySyncTourToCalendarAsync(tenant, lead, booking, cancellationToken);
        var (emailSent, smsSent) = await TryDispatchConfirmationsAsync(
            tenant,
            trimmedFullName,
            trimmedEmail,
            trimmedPhone,
            localLabel,
            cancellationToken);

        var response = new TourBookingResponse(
            BookingId: booking.Id,
            LeadId: lead.Id,
            TourStartUtc: booking.TourStartUtc,
            TourEndUtc: booking.TourEndUtc,
            LocalTourLabel: localLabel,
            TimeZoneId: tenant.TimeZoneId,
            Status: booking.Status,
            FullName: lead.FullName,
            Email: lead.Email,
            Phone: lead.Phone,
            EmailConfirmationSent: emailSent,
            SmsConfirmationSent: smsSent,
            CreatedAtUtc: booking.CreatedAtUtc);

        return TourResult.Ok(response, StatusCodes.Status201Created);
    }

    public async Task<TourResult<IReadOnlyList<AdminTourBookingResponse>>> GetAdminToursAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return TourResult.Fail<IReadOnlyList<AdminTourBookingResponse>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        IQueryable<TourBooking> query = dbContext.TourBookings
            .AsNoTracking()
            .Include(b => b.Lead);

        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalizedStatus = status.Trim();
            query = query.Where(b => b.Status == normalizedStatus);
        }

        var bookings = await query.ToListAsync(cancellationToken);
        var ordered = bookings
            .OrderBy(b => b.TourStartUtc)
            .Select(b => MapAdminBooking(b, tenant.TimeZoneId))
            .ToList();

        return TourResult.Ok<IReadOnlyList<AdminTourBookingResponse>>(ordered);
    }

    public async Task<TourResult<AdminTourBookingResponse>> CancelTourAsync(
        Guid bookingId,
        CancellationToken cancellationToken = default)
    {
        Tenant? tenant;
        TourBooking? booking;
        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return TourResult.Fail<AdminTourBookingResponse>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant not resolved.");
            }

            booking = await dbContext.TourBookings
                .Include(b => b.Lead)
                .FirstOrDefaultAsync(b => b.Id == bookingId, cancellationToken);

            if (booking is null)
            {
                return TourResult.Fail<AdminTourBookingResponse>(
                    StatusCodes.Status404NotFound,
                    "Tour booking not found.");
            }

            if (!string.Equals(booking.Status, TourBookingStatuses.Confirmed, StringComparison.Ordinal))
            {
                return TourResult.Fail<AdminTourBookingResponse>(
                    StatusCodes.Status409Conflict,
                    $"Only confirmed tour bookings can be cancelled (current status: {booking.Status}).");
            }

            booking.Status = TourBookingStatuses.Cancelled;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        if (!string.IsNullOrWhiteSpace(booking.ExternalCalendarEventId))
        {
            await _calendarSyncService.DeleteSyncedEventAsync(booking.ExternalCalendarEventId, cancellationToken);
        }

        return TourResult.Ok(MapAdminBooking(booking, tenant.TimeZoneId));
    }

    private async Task<Tenant?> ResolveActiveTenantAsync(
        AppDbContext dbContext,
        CancellationToken cancellationToken)
    {
        if (!_tenantContext.IsResolved || !_tenantContext.TenantId.HasValue)
        {
            return null;
        }

        var tenantId = _tenantContext.TenantId.Value;
        return await dbContext.Tenants
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == tenantId && t.IsActive, cancellationToken);
    }

    private static async Task<HashSet<DateTimeOffset>> GetConfirmedSlotStartsAsync(
        AppDbContext dbContext,
        DateOnly date,
        string timeZoneId,
        CancellationToken cancellationToken)
    {
        if (dbContext.Database.IsNpgsql())
        {
            var tz = TourSlotEngine.ResolveTimeZone(timeZoneId);
            var dayStartLocal = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var dayEndLocal = date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            var rangeStartUtc = new DateTimeOffset(dayStartLocal, tz.GetUtcOffset(dayStartLocal)).ToUniversalTime().AddHours(-2);
            var rangeEndUtc = new DateTimeOffset(dayEndLocal, tz.GetUtcOffset(dayEndLocal)).ToUniversalTime().AddHours(2);

            var starts = await dbContext.TourBookings
                .AsNoTracking()
                .Where(b => b.Status == TourBookingStatuses.Confirmed
                            && b.TourStartUtc >= rangeStartUtc
                            && b.TourStartUtc <= rangeEndUtc)
                .Select(b => b.TourStartUtc)
                .ToListAsync(cancellationToken);

            return starts.Select(s => s.ToUniversalTime()).ToHashSet();
        }

        var allConfirmed = await dbContext.TourBookings
            .AsNoTracking()
            .Where(b => b.Status == TourBookingStatuses.Confirmed)
            .Select(b => b.TourStartUtc)
            .ToListAsync(cancellationToken);

        return allConfirmed.Select(s => s.ToUniversalTime()).ToHashSet();
    }

    private Guid? ResolveLinkedCustomerUserId(Guid tenantId)
    {
        if (!_currentUserService.IsAuthenticated || !_currentUserService.UserId.HasValue)
        {
            return null;
        }

        if (_currentUserService.TenantId != tenantId)
        {
            return null;
        }

        return _currentUserService.Roles.Contains(AppRoles.VenueCustomer, StringComparer.Ordinal)
            ? _currentUserService.UserId.Value
            : null;
    }

    private async Task TrySyncTourToCalendarAsync(
        Tenant tenant,
        Lead lead,
        TourBooking booking,
        CancellationToken cancellationToken)
    {
        var location = string.Join(
            ", ",
            new[] { tenant.AddressLine, tenant.CityStateZip }.Where(s => !string.IsNullOrWhiteSpace(s)));

        var description = $"Private venue tour with {lead.FullName} ({lead.Email})" +
            (string.IsNullOrWhiteSpace(lead.EventType) ? string.Empty : $" — {lead.EventType}");

        var syncResult = await _calendarSyncService.SyncTourBookedAsync(
            new CalendarEventRequest(
                Title: $"Private Tour: {lead.FullName}",
                Description: description,
                StartUtc: booking.TourStartUtc,
                EndUtc: booking.TourEndUtc,
                TimeZoneId: tenant.TimeZoneId,
                Location: location,
                AttendeeEmail: lead.Email,
                AttendeeName: lead.FullName),
            cancellationToken);

        if (syncResult.Synced && !string.IsNullOrWhiteSpace(syncResult.ExternalEventId))
        {
            booking.ExternalCalendarEventId = syncResult.ExternalEventId;
            await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            var persisted = await dbContext.TourBookings
                .FirstOrDefaultAsync(b => b.Id == booking.Id, cancellationToken);
            if (persisted is not null)
            {
                persisted.ExternalCalendarEventId = syncResult.ExternalEventId;
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }
    }

    private static (DateTimeOffset StartUtc, DateTimeOffset EndUtc) GetDayUtcBounds(DateOnly date, string timeZoneId)
    {
        var tz = TourSlotEngine.ResolveTimeZone(timeZoneId);
        var dayStartLocal = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var dayEndLocal = date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startUtc = new DateTimeOffset(dayStartLocal, tz.GetUtcOffset(dayStartLocal)).ToUniversalTime().AddHours(-2);
        var endUtc = new DateTimeOffset(dayEndLocal, tz.GetUtcOffset(dayEndLocal)).ToUniversalTime().AddHours(2);
        return (startUtc, endUtc);
    }

    private async Task<(bool EmailSent, bool SmsSent)> TryDispatchConfirmationsAsync(
        Tenant tenant,
        string fullName,
        string email,
        string? phone,
        string localTourLabel,
        CancellationToken cancellationToken)
    {
        var venueAddress = string.Join(
            ", ",
            new[] { tenant.AddressLine, tenant.CityStateZip }.Where(s => !string.IsNullOrWhiteSpace(s)));

        var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GuestName"] = fullName,
            ["TourDateTime"] = localTourLabel,
            ["VenueAddress"] = venueAddress
        };

        var emailSent = false;
        try
        {
            var emailResult = await _notificationService.SendTemplatedEmailAsync(
                new SendTemplatedEmailRequest(email, NotificationTemplates.TourConfirmation, tokens, fullName),
                cancellationToken);
            emailSent = emailResult.Succeeded && string.Equals(emailResult.Value?.Status, "Sent", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogNotificationDispatchFailed(_logger, "Email", tenant.Id, ex);
        }

        var smsSent = false;
        if (!string.IsNullOrWhiteSpace(phone) && E164PhoneRegex().IsMatch(phone))
        {
            try
            {
                var smsResult = await _notificationService.SendTemplatedSmsAsync(
                    new SendTemplatedSmsRequest(phone, NotificationTemplates.TourConfirmation, tokens),
                    cancellationToken);
                smsSent = smsResult.Succeeded && string.Equals(smsResult.Value?.Status, "Sent", StringComparison.Ordinal);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogNotificationDispatchFailed(_logger, "Sms", tenant.Id, ex);
            }
        }

        return (emailSent, smsSent);
    }

    private AdminTourBookingResponse MapAdminBooking(TourBooking booking, string timeZoneId) =>
        new(
            BookingId: booking.Id,
            LeadId: booking.LeadId,
            CustomerUserId: booking.CustomerUserId,
            TourStartUtc: booking.TourStartUtc,
            TourEndUtc: booking.TourEndUtc,
            LocalTourLabel: _slotEngine.FormatLocalTourLabel(booking.TourStartUtc, booking.TourEndUtc, timeZoneId),
            Status: booking.Status,
            FullName: booking.Lead?.FullName ?? string.Empty,
            Email: booking.Lead?.Email ?? string.Empty,
            Phone: booking.Lead?.Phone,
            EventType: booking.Lead?.EventType,
            PreferredEventDate: booking.Lead?.PreferredEventDate,
            GuestCountRange: booking.Lead?.GuestCountRange,
            Notes: booking.Lead?.Notes,
            CreatedAtUtc: booking.CreatedAtUtc);

    private static string? ValidateBookTourRequest(BookTourRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length < 2 || request.FullName.Trim().Length > 150)
        {
            return "Full name must be between 2 and 150 characters.";
        }

        if (!IsValidEmail(request.Email))
        {
            return "A valid email address is required.";
        }

        if (!string.IsNullOrWhiteSpace(request.Phone) && request.Phone.Trim().Length > 40)
        {
            return "Phone number must be 40 characters or fewer.";
        }

        if (!string.IsNullOrWhiteSpace(request.Notes) && request.Notes.Trim().Length > 2000)
        {
            return "Notes must be 2000 characters or fewer.";
        }

        return null;
    }

    private static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var trimmed = email.Trim();
        if (trimmed.Length > 254 || trimmed.Contains('\r', StringComparison.Ordinal) || trimmed.Contains('\n', StringComparison.Ordinal))
        {
            return false;
        }

        return MailAddress.TryCreate(trimmed, out var parsed)
               && string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase);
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

    private static TenantBookingRules DeserializeBookingRules(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return DefaultBookingRules;
        }

        try
        {
            return JsonSerializer.Deserialize<TenantBookingRules>(json, JsonOptions) ?? DefaultBookingRules;
        }
        catch (JsonException)
        {
            return DefaultBookingRules;
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        if (ex.InnerException is PostgresException pgEx
            && string.Equals(pgEx.SqlState, PostgresErrorCodes.UniqueViolation, StringComparison.Ordinal))
        {
            return true;
        }

        if (ex.InnerException is not null
            && string.Equals(ex.InnerException.GetType().Name, "SqliteException", StringComparison.Ordinal)
            && ex.InnerException.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    [GeneratedRegex(@"^\+[1-9]\d{7,14}$", RegexOptions.CultureInvariant)]
    private static partial Regex E164PhoneRegex();

    [LoggerMessage(Level = LogLevel.Information, Message = "Concurrent private tour booking conflict for tenant {TenantId} at {TourStartUtc}")]
    private static partial void LogSlotRaceConflict(ILogger logger, Guid tenantId, DateTimeOffset tourStartUtc);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Post-commit {Channel} confirmation failed for tenant {TenantId}")]
    private static partial void LogNotificationDispatchFailed(ILogger logger, string channel, Guid tenantId, Exception exception);
}

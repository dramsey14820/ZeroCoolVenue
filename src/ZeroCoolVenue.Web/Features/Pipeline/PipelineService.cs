using System.Net.Mail;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Calendar;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web.Features.Tours;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Features.Pipeline;

public sealed class PipelineService : IPipelineService
{
    private const int NearbySearchWindowDays = 14;
    private const int MaxNearbyDates = 6;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly TenantPaymentRules DefaultPaymentRules = new(
        DepositAmountCents: 50000,
        DepositNonRefundable: true,
        BalanceDueDaysBeforeEvent: 30);

    private static readonly HashSet<string> ValidLeadStatuses = new(StringComparer.Ordinal)
    {
        LeadStatuses.New,
        LeadStatuses.TourScheduled,
        LeadStatuses.ProposalSent,
        LeadStatuses.Booked,
        LeadStatuses.Closed
    };

    private static readonly HashSet<string> ValidReservationStatuses = new(StringComparer.Ordinal)
    {
        ReservationStatuses.PendingDeposit,
        ReservationStatuses.DateHeld,
        ReservationStatuses.Contracted,
        ReservationStatuses.Completed,
        ReservationStatuses.Cancelled,
        ReservationStatuses.NoShow
    };

    private readonly IDbContextFactory<AppDbContext> _dbContextFactory;
    private readonly ITenantContext _tenantContext;
    private readonly ICurrentUserService _currentUserService;
    private readonly ICalendarSyncService _calendarSyncService;
    private readonly TimeProvider _timeProvider;
    private readonly ILanguageContext? _languageContext;
    private readonly IEventSheetLifecycleService? _eventSheetLifecycleService;

    public PipelineService(
        IDbContextFactory<AppDbContext> dbContextFactory,
        ITenantContext tenantContext,
        ICurrentUserService currentUserService,
        ICalendarSyncService calendarSyncService,
        TimeProvider timeProvider,
        ILanguageContext? languageContext = null,
        IEventSheetLifecycleService? eventSheetLifecycleService = null)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(tenantContext);
        ArgumentNullException.ThrowIfNull(currentUserService);
        ArgumentNullException.ThrowIfNull(calendarSyncService);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _dbContextFactory = dbContextFactory;
        _tenantContext = tenantContext;
        _currentUserService = currentUserService;
        _calendarSyncService = calendarSyncService;
        _timeProvider = timeProvider;
        _languageContext = languageContext;
        _eventSheetLifecycleService = eventSheetLifecycleService;
    }

    public async Task<PipelineResult<DateAvailabilityResponse>> CheckDateAvailabilityAsync(
        DateOnly date,
        CancellationToken cancellationToken = default)
    {
        Tenant? tenant;
        List<DateOnly> reservedDatesList;
        DateOnly todayLocal;
        DateOnly windowAnchor;
        DateOnly windowStart;
        DateOnly windowEnd;
        TimeZoneInfo tz;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return PipelineResult.Fail<DateAvailabilityResponse>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant not resolved.");
            }

            tz = TourSlotEngine.ResolveTimeZone(tenant.TimeZoneId);
            var localNow = TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), tz);
            todayLocal = DateOnly.FromDateTime(localNow.DateTime);

            windowAnchor = date < todayLocal ? todayLocal : date;
            windowStart = windowAnchor.AddDays(-NearbySearchWindowDays);
            if (windowStart < todayLocal)
            {
                windowStart = todayLocal;
            }

            windowEnd = windowAnchor.AddDays(NearbySearchWindowDays);

            reservedDatesList = await dbContext.EventReservations
                .AsNoTracking()
                .Where(r => (r.Status == ReservationStatuses.DateHeld || r.Status == ReservationStatuses.Contracted)
                            && r.EventDate >= windowStart
                            && r.EventDate <= windowEnd)
                .Select(r => r.EventDate)
                .ToListAsync(cancellationToken);
        }

        var reservedDates = reservedDatesList.ToHashSet();

        var (windowStartUtc, windowEndUtc) = GetUtcRangeForDateSpan(windowStart, windowEnd, tz);
        var busySlots = await _calendarSyncService.GetBusySlotsAsync(windowStartUtc, windowEndUtc, cancellationToken);
        var externalBusyDates = ExtractBusyLocalDates(busySlots, tz);

        string? unavailableReason = null;
        if (date < todayLocal)
        {
            unavailableReason = DateUnavailableReasons.PastDate;
        }
        else if (reservedDates.Contains(date))
        {
            unavailableReason = DateUnavailableReasons.Reserved;
        }
        else if (externalBusyDates.Contains(date))
        {
            unavailableReason = DateUnavailableReasons.ExternalCalendarBusy;
        }

        var isAvailable = unavailableReason is null;
        var nearbyDates = isAvailable
            ? (IReadOnlyList<DateOnly>)[]
            : FindNearbyAvailableDates(windowAnchor, todayLocal, windowStart, windowEnd, reservedDates, externalBusyDates, date);

        return PipelineResult.Ok(new DateAvailabilityResponse(
            RequestedDate: date,
            IsAvailable: isAvailable,
            UnavailableReason: unavailableReason,
            NearbyAvailableDates: nearbyDates,
            TimeZoneId: tz.Id));
    }

    public async Task<PipelineResult<MonthAvailabilityResponse>> GetMonthAvailabilityAsync(
        int year,
        int month,
        CancellationToken cancellationToken = default)
    {
        if (year < 2000 || year > 2100 || month < 1 || month > 12)
        {
            return PipelineResult.Fail<MonthAvailabilityResponse>(
                StatusCodes.Status400BadRequest,
                "Year must be between 2000 and 2100 and month must be between 1 and 12.");
        }

        var monthStart = new DateOnly(year, month, 1);
        var monthEnd = new DateOnly(year, month, DateTime.DaysInMonth(year, month));

        Tenant? tenant;
        List<DateOnly> reservedDatesList;
        TimeZoneInfo tz;

        await using (var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken))
        {
            tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
            if (tenant is null)
            {
                return PipelineResult.Fail<MonthAvailabilityResponse>(
                    StatusCodes.Status404NotFound,
                    "Active venue tenant not resolved.");
            }

            tz = TourSlotEngine.ResolveTimeZone(tenant.TimeZoneId);

            reservedDatesList = await dbContext.EventReservations
                .AsNoTracking()
                .Where(r => (r.Status == ReservationStatuses.DateHeld || r.Status == ReservationStatuses.Contracted)
                            && r.EventDate >= monthStart
                            && r.EventDate <= monthEnd)
                .Select(r => r.EventDate)
                .ToListAsync(cancellationToken);
        }

        var (windowStartUtc, windowEndUtc) = GetUtcRangeForDateSpan(monthStart, monthEnd, tz);
        var busySlots = await _calendarSyncService.GetBusySlotsAsync(windowStartUtc, windowEndUtc, cancellationToken);
        var externalBusyDates = ExtractBusyLocalDates(busySlots, tz);

        var combined = reservedDatesList
            .Concat(externalBusyDates.Where(d => d >= monthStart && d <= monthEnd))
            .Distinct()
            .OrderBy(d => d)
            .ToList();

        return PipelineResult.Ok(new MonthAvailabilityResponse(
            Year: year,
            Month: month,
            ReservedDates: combined,
            TimeZoneId: tz.Id));
    }

    public async Task<PipelineResult<InquiryResponse>> SubmitInquiryAsync(
        SubmitInquiryRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return PipelineResult.Fail<InquiryResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        if (!tenant.IsSitePublished)
        {
            return PipelineResult.Fail<InquiryResponse>(
                StatusCodes.Status403Forbidden,
                "This venue is not live yet and is not accepting public inquiries.");
        }

        var validationError = ValidateInquiry(request);
        if (validationError is not null)
        {
            return PipelineResult.Fail<InquiryResponse>(StatusCodes.Status400BadRequest, validationError);
        }

        var nowUtc = _timeProvider.GetUtcNow();
        var lead = new Lead
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            CustomerUserId = ResolveLinkedCustomerUserId(tenant.Id),
            FullName = request.FullName.Trim(),
            Email = request.Email.Trim(),
            Phone = NormalizeOptional(request.Phone, 40),
            EventType = NormalizeOptional(request.EventType, 80),
            PreferredEventDate = request.PreferredEventDate,
            GuestCountRange = NormalizeOptional(request.GuestCountRange, 60),
            Notes = NormalizeOptional(request.Notes, 2000),
            Source = LeadSources.Inquiry,
            Status = LeadStatuses.New,
            CreatedAtUtc = nowUtc
        };

        dbContext.Leads.Add(lead);
        await dbContext.SaveChangesAsync(cancellationToken);

        return PipelineResult.Ok(
            new InquiryResponse(
                LeadId: lead.Id,
                FullName: lead.FullName,
                Email: lead.Email,
                Phone: lead.Phone,
                EventType: lead.EventType,
                PreferredEventDate: lead.PreferredEventDate,
                GuestCountRange: lead.GuestCountRange,
                Notes: lead.Notes,
                Source: lead.Source,
                Status: lead.Status,
                CreatedAtUtc: lead.CreatedAtUtc),
            StatusCodes.Status201Created);
    }

    public async Task<PipelineResult<IReadOnlyList<AdminLeadResponse>>> GetLeadsAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return PipelineResult.Fail<IReadOnlyList<AdminLeadResponse>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        IQueryable<Lead> query = dbContext.Leads.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status))
        {
            var trimmed = status.Trim();
            query = query.Where(l => l.Status == trimmed);
        }

        var leads = await query.ToListAsync(cancellationToken);
        var ordered = leads
            .OrderByDescending(l => l.CreatedAtUtc)
            .Select(MapLead)
            .ToList();

        return PipelineResult.Ok<IReadOnlyList<AdminLeadResponse>>(ordered);
    }

    public async Task<PipelineResult<AdminLeadResponse>> UpdateLeadStatusAsync(
        Guid leadId,
        UpdateLeadStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return PipelineResult.Fail<AdminLeadResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var status = request.Status?.Trim() ?? string.Empty;
        if (!ValidLeadStatuses.Contains(status))
        {
            return PipelineResult.Fail<AdminLeadResponse>(
                StatusCodes.Status400BadRequest,
                "Status must be New, TourScheduled, ProposalSent, Booked, or Closed.");
        }

        var lead = await dbContext.Leads.FirstOrDefaultAsync(l => l.Id == leadId, cancellationToken);
        if (lead is null)
        {
            return PipelineResult.Fail<AdminLeadResponse>(
                StatusCodes.Status404NotFound,
                "Lead not found.");
        }

        lead.Status = status;
        await dbContext.SaveChangesAsync(cancellationToken);

        return PipelineResult.Ok(MapLead(lead));
    }

    public async Task<PipelineResult<IReadOnlyList<AdminReservationResponse>>> GetReservationsAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return PipelineResult.Fail<IReadOnlyList<AdminReservationResponse>>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        IQueryable<EventReservation> query = dbContext.EventReservations
            .AsNoTracking()
            .Include(r => r.Lead);

        if (!string.IsNullOrWhiteSpace(status))
        {
            var trimmed = status.Trim();
            query = query.Where(r => r.Status == trimmed);
        }

        var reservations = await query
            .OrderBy(r => r.EventDate)
            .ToListAsync(cancellationToken);

        return PipelineResult.Ok<IReadOnlyList<AdminReservationResponse>>(
            reservations.Select(MapReservation).ToList());
    }

    public async Task<PipelineResult<AdminReservationResponse>> CreateReservationAsync(
        CreateReservationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var status = string.IsNullOrWhiteSpace(request.Status)
            ? ReservationStatuses.PendingDeposit
            : request.Status.Trim();

        if (!ValidReservationStatuses.Contains(status))
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status400BadRequest,
                "Status must be PendingDeposit, DateHeld, Contracted, Completed, Cancelled, or NoShow.");
        }

        if (request.TotalContractCents < 0 || request.DepositPaidCents < 0)
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status400BadRequest,
                "Contract and deposit amounts cannot be negative.");
        }

        var lead = await dbContext.Leads.FirstOrDefaultAsync(l => l.Id == request.LeadId, cancellationToken);
        if (lead is null)
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status404NotFound,
                "Lead not found for this venue.");
        }

        var packageName = NormalizeOptional(request.PackageName, 150) ?? "Custom Event";
        if (request.PackageId.HasValue)
        {
            var package = await dbContext.EventPackages
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == request.PackageId.Value, cancellationToken);

            if (package is null)
            {
                return PipelineResult.Fail<AdminReservationResponse>(
                    StatusCodes.Status400BadRequest,
                    "Selected event package does not exist for this venue.");
            }

            if (string.IsNullOrWhiteSpace(request.PackageName))
            {
                packageName = package.Name;
            }
        }

        var isBlockingStatus = IsDateBlockingStatus(status);
        if (isBlockingStatus)
        {
            var conflict = await dbContext.EventReservations
                .AsNoTracking()
                .AnyAsync(
                    r => r.EventDate == request.EventDate
                         && (r.Status == ReservationStatuses.DateHeld || r.Status == ReservationStatuses.Contracted),
                    cancellationToken);

            if (conflict)
            {
                return PipelineResult.Fail<AdminReservationResponse>(
                    StatusCodes.Status409Conflict,
                    "This event date is already held or contracted by another reservation.");
            }
        }

        var paymentRules = DeserializePaymentRules(tenant.PaymentRulesJson);
        var balanceDueDate = isBlockingStatus
            ? request.EventDate.AddDays(-Math.Max(0, paymentRules.BalanceDueDaysBeforeEvent))
            : (DateOnly?)null;

        var reservation = new EventReservation
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            LeadId = lead.Id,
            CustomerUserId = lead.CustomerUserId,
            EventDate = request.EventDate,
            SelectedSpaceIdsJson = JsonSerializer.Serialize(request.SelectedSpaceIds?.Distinct().ToList() ?? []),
            PackageId = request.PackageId,
            PackageName = packageName,
            SelectedOptionsJson = JsonSerializer.Serialize(
                request.SelectedOptions?.Where(o => !string.IsNullOrWhiteSpace(o)).Select(o => o.Trim()).ToList() ?? []),
            Status = status,
            TotalContractCents = request.TotalContractCents,
            DepositPaidCents = request.DepositPaidCents,
            BalanceDueDate = balanceDueDate,
            BookingLocale = NormalizeOptional(_languageContext?.CurrentCultureCode, 20),
            CreatedAtUtc = _timeProvider.GetUtcNow(),
            Lead = lead
        };

        if (isBlockingStatus)
        {
            lead.Status = LeadStatuses.Booked;
        }

        dbContext.EventReservations.Add(reservation);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status409Conflict,
                "This event date was just reserved by another booking.");
        }

        if (_eventSheetLifecycleService is not null
            && EventSheetBackfiller.ConfirmedReservationStatuses.Contains(status))
        {
            await _eventSheetLifecycleService.EnsureSheetForReservationAsync(reservation.Id, cancellationToken);
        }

        return PipelineResult.Ok(MapReservation(reservation), StatusCodes.Status201Created);
    }

    public async Task<PipelineResult<AdminReservationResponse>> UpdateReservationStatusAsync(
        Guid reservationId,
        UpdateReservationStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var status = request.Status?.Trim() ?? string.Empty;
        if (!ValidReservationStatuses.Contains(status))
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status400BadRequest,
                "Status must be PendingDeposit, DateHeld, Contracted, Completed, Cancelled, or NoShow.");
        }

        var reservation = await dbContext.EventReservations
            .Include(r => r.Lead)
            .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);

        if (reservation is null)
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status404NotFound,
                "Event reservation not found.");
        }

        var isBlockingStatus = IsDateBlockingStatus(status);
        if (isBlockingStatus)
        {
            var conflict = await dbContext.EventReservations
                .AsNoTracking()
                .AnyAsync(
                    r => r.Id != reservation.Id
                         && r.EventDate == reservation.EventDate
                         && (r.Status == ReservationStatuses.DateHeld || r.Status == ReservationStatuses.Contracted),
                    cancellationToken);

            if (conflict)
            {
                return PipelineResult.Fail<AdminReservationResponse>(
                    StatusCodes.Status409Conflict,
                    "Another reservation already holds or contracts this event date.");
            }

            var paymentRules = DeserializePaymentRules(tenant.PaymentRulesJson);
            reservation.BalanceDueDate ??= reservation.EventDate.AddDays(-Math.Max(0, paymentRules.BalanceDueDaysBeforeEvent));

            if (reservation.Lead is not null)
            {
                reservation.Lead.Status = LeadStatuses.Booked;
            }
        }

        reservation.Status = status;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status409Conflict,
                "Another reservation already holds or contracts this event date.");
        }

        if (_eventSheetLifecycleService is not null)
        {
            if (EventSheetBackfiller.ConfirmedReservationStatuses.Contains(status))
            {
                await _eventSheetLifecycleService.EnsureSheetForReservationAsync(reservation.Id, cancellationToken);
            }
            else if (string.Equals(status, ReservationStatuses.Cancelled, StringComparison.Ordinal)
                     || string.Equals(status, ReservationStatuses.NoShow, StringComparison.Ordinal))
            {
                await _eventSheetLifecycleService.ArchiveSheetForReservationAsync(
                    reservation.Id,
                    $"Booking status changed to {status}",
                    cancellationToken);
            }
        }

        return PipelineResult.Ok(MapReservation(reservation));
    }

    public async Task<PipelineResult<AdminReservationResponse>> RescheduleReservationAsync(
        Guid reservationId,
        RescheduleReservationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var tenant = await ResolveActiveTenantAsync(dbContext, cancellationToken);
        if (tenant is null)
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status404NotFound,
                "Active venue tenant not resolved.");
        }

        var reservation = await dbContext.EventReservations
            .Include(r => r.Lead)
            .FirstOrDefaultAsync(r => r.Id == reservationId, cancellationToken);

        if (reservation is null)
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status404NotFound,
                "Event reservation not found.");
        }

        if (string.Equals(reservation.Status, ReservationStatuses.Cancelled, StringComparison.Ordinal)
            || string.Equals(reservation.Status, ReservationStatuses.NoShow, StringComparison.Ordinal)
            || string.Equals(reservation.Status, ReservationStatuses.Completed, StringComparison.Ordinal))
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status409Conflict,
                $"Cannot reschedule a reservation in status '{reservation.Status}'.");
        }

        if (reservation.EventDate == request.NewEventDate)
        {
            return PipelineResult.Ok(MapReservation(reservation));
        }

        var tz = TourSlotEngine.ResolveTimeZone(tenant.TimeZoneId);
        var todayLocal = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), tz).DateTime);
        if (request.NewEventDate < todayLocal)
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status400BadRequest,
                "Cannot reschedule a reservation to a past event date.");
        }

        var isBlockingStatus = IsDateBlockingStatus(reservation.Status);
        if (isBlockingStatus)
        {
            var conflict = await dbContext.EventReservations
                .AsNoTracking()
                .AnyAsync(
                    r => r.Id != reservation.Id
                         && r.EventDate == request.NewEventDate
                         && (r.Status == ReservationStatuses.DateHeld || r.Status == ReservationStatuses.Contracted),
                    cancellationToken);

            if (conflict)
            {
                return PipelineResult.Fail<AdminReservationResponse>(
                    StatusCodes.Status409Conflict,
                    "Another reservation already holds or contracts the requested new event date.");
            }
        }

        var previousDate = reservation.EventDate;
        reservation.EventDate = request.NewEventDate;
        if (isBlockingStatus)
        {
            var paymentRules = DeserializePaymentRules(tenant.PaymentRulesJson);
            reservation.BalanceDueDate = request.NewEventDate.AddDays(-Math.Max(0, paymentRules.BalanceDueDaysBeforeEvent));
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            return PipelineResult.Fail<AdminReservationResponse>(
                StatusCodes.Status409Conflict,
                "Another reservation already holds or contracts the requested new event date.");
        }

        if (_eventSheetLifecycleService is not null)
        {
            var reasonText = string.IsNullOrWhiteSpace(request.Reason)
                ? "Booking rescheduled"
                : $"Booking rescheduled ({NormalizeOptional(request.Reason, 200)})";
            await _eventSheetLifecycleService.SyncReservationDetailsToSheetAsync(
                reservation.Id,
                previousEventDate: previousDate,
                changeSource: reasonText,
                cancellationToken: cancellationToken);
        }

        return PipelineResult.Ok(MapReservation(reservation));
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

    private static (DateTimeOffset StartUtc, DateTimeOffset EndUtc) GetUtcRangeForDateSpan(
        DateOnly startDate,
        DateOnly endDate,
        TimeZoneInfo tz)
    {
        var startLocal = startDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var endLocal = endDate.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startUtc = new DateTimeOffset(startLocal, tz.GetUtcOffset(startLocal)).ToUniversalTime().AddHours(-2);
        var endUtc = new DateTimeOffset(endLocal, tz.GetUtcOffset(endLocal)).ToUniversalTime().AddHours(2);
        return (startUtc, endUtc);
    }

    private static HashSet<DateOnly> ExtractBusyLocalDates(IReadOnlyList<CalendarBusySlot> busySlots, TimeZoneInfo tz)
    {
        var busyDates = new HashSet<DateOnly>();
        foreach (var slot in busySlots)
        {
            if (slot.EndUtc <= slot.StartUtc)
            {
                continue;
            }

            var localStart = TimeZoneInfo.ConvertTime(slot.StartUtc.ToUniversalTime(), tz);
            var localEndInclusive = TimeZoneInfo.ConvertTime(slot.EndUtc.ToUniversalTime().AddTicks(-1), tz);
            var startDate = DateOnly.FromDateTime(localStart.DateTime);
            var endDate = DateOnly.FromDateTime(localEndInclusive.DateTime);

            for (var cursor = startDate; cursor <= endDate; cursor = cursor.AddDays(1))
            {
                busyDates.Add(cursor);
            }
        }

        return busyDates;
    }

    private static List<DateOnly> FindNearbyAvailableDates(
        DateOnly anchor,
        DateOnly todayLocal,
        DateOnly windowStart,
        DateOnly windowEnd,
        HashSet<DateOnly> reservedDates,
        HashSet<DateOnly> externalBusyDates,
        DateOnly excludedRequestedDate)
    {
        var results = new List<DateOnly>(MaxNearbyDates);
        for (var offset = 1; offset <= NearbySearchWindowDays && results.Count < MaxNearbyDates; offset++)
        {
            var forward = anchor.AddDays(offset);
            if (forward >= todayLocal
                && forward <= windowEnd
                && forward != excludedRequestedDate
                && !reservedDates.Contains(forward)
                && !externalBusyDates.Contains(forward))
            {
                results.Add(forward);
            }

            if (results.Count >= MaxNearbyDates)
            {
                break;
            }

            var backward = anchor.AddDays(-offset);
            if (backward >= todayLocal
                && backward >= windowStart
                && backward != excludedRequestedDate
                && !reservedDates.Contains(backward)
                && !externalBusyDates.Contains(backward))
            {
                results.Add(backward);
            }
        }

        results.Sort();
        return results;
    }

    private static bool IsDateBlockingStatus(string status) =>
        string.Equals(status, ReservationStatuses.DateHeld, StringComparison.Ordinal)
        || string.Equals(status, ReservationStatuses.Contracted, StringComparison.Ordinal);

    private static string? ValidateInquiry(SubmitInquiryRequest request)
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

    private static TenantPaymentRules DeserializePaymentRules(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return DefaultPaymentRules;
        }

        try
        {
            return JsonSerializer.Deserialize<TenantPaymentRules>(json, JsonOptions) ?? DefaultPaymentRules;
        }
        catch (JsonException)
        {
            return DefaultPaymentRules;
        }
    }

    private static AdminLeadResponse MapLead(Lead lead) =>
        new(
            Id: lead.Id,
            CustomerUserId: lead.CustomerUserId,
            FullName: lead.FullName,
            Email: lead.Email,
            Phone: lead.Phone,
            EventType: lead.EventType,
            PreferredEventDate: lead.PreferredEventDate,
            GuestCountRange: lead.GuestCountRange,
            Notes: lead.Notes,
            Source: lead.Source,
            Status: lead.Status,
            CreatedAtUtc: lead.CreatedAtUtc);

    private static AdminReservationResponse MapReservation(EventReservation reservation) =>
        new(
            Id: reservation.Id,
            LeadId: reservation.LeadId,
            CustomerUserId: reservation.CustomerUserId,
            GuestFullName: reservation.Lead?.FullName ?? string.Empty,
            GuestEmail: reservation.Lead?.Email ?? string.Empty,
            EventDate: reservation.EventDate,
            SelectedSpaceIds: DeserializeGuidList(reservation.SelectedSpaceIdsJson),
            PackageId: reservation.PackageId,
            PackageName: reservation.PackageName,
            SelectedOptions: DeserializeStringList(reservation.SelectedOptionsJson),
            Status: reservation.Status,
            TotalContractCents: reservation.TotalContractCents,
            DepositPaidCents: reservation.DepositPaidCents,
            BalanceDueDate: reservation.BalanceDueDate,
            CreatedAtUtc: reservation.CreatedAtUtc);

    private static List<Guid> DeserializeGuidList(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<Guid>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static List<string> DeserializeStringList(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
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
}

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using ZeroCoolVenue.Shared.UI.Features.Storefront;

namespace ZeroCoolVenue.Shared.UI.Features.Tours;

public partial class BookTour
{
    private static readonly string[] WeekdayLabels = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    [SupplyParameterFromQuery(Name = "date")]
    private string? DateQuery { get; set; }

    private BookTourInput _bookingInput = new();
    private StorefrontVenueProfileResponse? _profile;
    private TourDaySlotsResponse? _daySlots;
    private TourBookingResponse? _confirmation;
    private DateOnly _selectedDate;
    private int _displayYear;
    private int _displayMonth;
    private string? _errorMessage;

    private string DisplayMonthName =>
        CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(_displayMonth);

    private int LeadingEmptyDays =>
        (int)new DateOnly(_displayYear, _displayMonth, 1).DayOfWeek;

    private int DaysInDisplayMonth =>
        DateTime.DaysInMonth(_displayYear, _displayMonth);

    private TourSlotResponse? SelectedSlot =>
        _daySlots?.Slots.FirstOrDefault(s =>
            s.IsAvailable
            && string.Equals(
                s.StartUtc.ToString("O", CultureInfo.InvariantCulture),
                _bookingInput.TourStartUtcIso,
                StringComparison.Ordinal));

    protected override async Task OnInitializedAsync()
    {
        _selectedDate = ParseDateOrDefault(DateQuery, TimeProvider);
        _displayYear = _selectedDate.Year;
        _displayMonth = _selectedDate.Month;

        var snapshotResult = await StorefrontCatalogService.GetStorefrontSnapshotAsync(CancellationToken.None);
        if (snapshotResult.Succeeded)
        {
            _profile = snapshotResult.Value?.Profile;
        }

        await LoadSlotsAsync();
    }

    private void NavigateMonth(int deltaMonths)
    {
        var current = new DateOnly(_displayYear, _displayMonth, 1).AddMonths(deltaMonths);
        _displayYear = current.Year;
        _displayMonth = current.Month;
    }

    private void StepYear(int deltaYears)
    {
        _displayYear = Math.Clamp(_displayYear + deltaYears, 2024, 2035);
    }

    private async Task SelectCalendarDayAsync(int day)
    {
        var date = new DateOnly(_displayYear, _displayMonth, day);
        if (date == _selectedDate)
        {
            return;
        }

        _selectedDate = date;
        _errorMessage = null;
        _bookingInput.TourStartUtcIso = string.Empty;
        await LoadSlotsAsync();
    }

    private async Task HandleDateChangedAsync(ChangeEventArgs args)
    {
        var rawValue = args.Value?.ToString();
        if (!DateOnly.TryParseExact(rawValue, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            return;
        }

        _selectedDate = parsedDate;
        _displayYear = parsedDate.Year;
        _displayMonth = parsedDate.Month;
        _errorMessage = null;
        _bookingInput.TourStartUtcIso = string.Empty;
        await LoadSlotsAsync();
    }

    private void SelectSlot(TourSlotResponse slot)
    {
        if (!slot.IsAvailable)
        {
            return;
        }

        _bookingInput.TourStartUtcIso = slot.StartUtc.ToString("O", CultureInfo.InvariantCulture);
        _errorMessage = null;
    }

    private async Task LoadSlotsAsync()
    {
        var slotsResult = await TourBookingService.GetAvailableSlotsAsync(_selectedDate, CancellationToken.None);
        if (!slotsResult.Succeeded || slotsResult.Value is null)
        {
            _errorMessage = slotsResult.ErrorMessage ?? "Unable to load tour availability.";
            return;
        }

        _daySlots = slotsResult.Value;
        var currentValid = SelectedSlot is not null;
        if (!currentValid)
        {
            var firstAvailable = _daySlots.Slots.FirstOrDefault(s => s.IsAvailable);
            _bookingInput.TourStartUtcIso = firstAvailable is not null
                ? firstAvailable.StartUtc.ToString("O", CultureInfo.InvariantCulture)
                : string.Empty;
        }
    }

    private async Task HandleBookTourAsync()
    {
        _errorMessage = null;
        _confirmation = null;

        if (!DateTimeOffset.TryParse(
                _bookingInput.TourStartUtcIso,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var tourStartUtc))
        {
            _errorMessage = "Please select an available tour time slot.";
            return;
        }

        var result = await TourBookingService.BookTourAsync(
            new BookTourRequest(
                TourStartUtc: tourStartUtc,
                FullName: _bookingInput.FullName,
                Email: _bookingInput.Email,
                Phone: _bookingInput.Phone,
                EventType: _bookingInput.EventType,
                PreferredEventDate: _bookingInput.PreferredEventDate,
                GuestCountRange: _bookingInput.GuestCountRange,
                Notes: _bookingInput.Notes),
            CancellationToken.None);

        if (!result.Succeeded || result.Value is null)
        {
            _errorMessage = result.ErrorMessage ?? "Unable to complete your tour booking.";
            await LoadSlotsAsync();
            return;
        }

        _confirmation = result.Value;
        _bookingInput = new BookTourInput();
        await LoadSlotsAsync();
    }

    private static DateOnly ParseDateOrDefault(string? rawDate, TimeProvider timeProvider)
    {
        if (!string.IsNullOrWhiteSpace(rawDate)
            && DateOnly.TryParseExact(rawDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return parsed;
        }

        return DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime.AddDays(3));
    }

    private static string FormatTimeZoneLabel(string? timeZoneId)
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return "Local Time";
        }

        return timeZoneId.Trim() switch
        {
            "America/Chicago" or "Central Standard Time" => "Central Time",
            "America/New_York" or "Eastern Standard Time" => "Eastern Time",
            "America/Denver" or "Mountain Standard Time" => "Mountain Time",
            "America/Los_Angeles" or "Pacific Standard Time" => "Pacific Time",
            var other => other
        };
    }

    private static string FormatTourHoursSummary(string? summary)
    {
        if (string.IsNullOrWhiteSpace(summary))
        {
            return string.Empty;
        }

        return summary
            .Replace("America/Chicago", "Central Time", StringComparison.Ordinal)
            .Replace("America/New_York", "Eastern Time", StringComparison.Ordinal)
            .Replace("America/Denver", "Mountain Time", StringComparison.Ordinal)
            .Replace("America/Los_Angeles", "Pacific Time", StringComparison.Ordinal);
    }

    private sealed class BookTourInput
    {
        [Required(ErrorMessage = "Please select a tour time slot.")]
        public string TourStartUtcIso { get; set; } = string.Empty;

        [Required(ErrorMessage = "Full name is required.")]
        [StringLength(150, MinimumLength = 2)]
        public string FullName { get; set; } = string.Empty;

        [Required(ErrorMessage = "Email address is required.")]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [StringLength(40)]
        public string? Phone { get; set; }

        [StringLength(80)]
        public string? EventType { get; set; }

        public DateOnly? PreferredEventDate { get; set; }

        [StringLength(60)]
        public string? GuestCountRange { get; set; }

        [StringLength(2000)]
        public string? Notes { get; set; }
    }
}

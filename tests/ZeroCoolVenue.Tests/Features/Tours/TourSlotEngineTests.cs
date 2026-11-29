using FluentAssertions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Web.Features.Tours;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Tours;

public sealed class TourSlotEngineTests
{
    private static readonly TenantBookingRules OasisRules = new(
        AllowedDaysOfWeek: [1, 2, 3, 4, 5, 6],
        StartHourLocal: 11,
        EndHourLocal: 19,
        SlotDurationMinutes: 60,
        MinLeadHours: 48);

    private readonly TourSlotEngine _engine = new();

    [Fact]
    public void GenerateDaySlots_OasisDefaults_EnforcesSundayClosedLeadTimeAndHourlySlots()
    {
        // Arrange: Tuesday 2026-12-01 12:00 PM CST (18:00 UTC)
        var utcNow = new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);
        var sunday = new DateOnly(2026, 12, 6);
        var within48Hours = new DateOnly(2026, 12, 2); // Wednesday (23h-31h away)
        var beyond48Hours = new DateOnly(2026, 12, 4); // Friday (>48h away)

        // Act
        var sundaySlots = _engine.GenerateDaySlots(sunday, "America/Chicago", OasisRules, utcNow, new HashSet<DateTimeOffset>());
        var nearSlots = _engine.GenerateDaySlots(within48Hours, "America/Chicago", OasisRules, utcNow, new HashSet<DateTimeOffset>());
        var openSlots = _engine.GenerateDaySlots(beyond48Hours, "America/Chicago", OasisRules, utcNow, new HashSet<DateTimeOffset>());

        // Assert
        sundaySlots.IsClosedDay.Should().BeTrue();
        sundaySlots.Slots.Should().BeEmpty();

        nearSlots.IsClosedDay.Should().BeFalse();
        nearSlots.Slots.Should().HaveCount(9);
        nearSlots.Slots.Should().OnlyContain(s => !s.IsAvailable && s.UnavailableReason == TourSlotUnavailableReasons.NoticeRequired);

        openSlots.IsClosedDay.Should().BeFalse();
        openSlots.Slots.Should().HaveCount(9);
        openSlots.Slots.Should().OnlyContain(s => s.IsAvailable && s.UnavailableReason == null);
        openSlots.Slots[0].LocalStartLabel.Should().Be("11:00 AM");
        openSlots.Slots[^1].LocalStartLabel.Should().Be("7:00 PM");
    }

    [Fact]
    public void GenerateDaySlots_ConfirmedSlot_IsMarkedAlreadyBooked()
    {
        // Arrange
        var utcNow = new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);
        var friday = new DateOnly(2026, 12, 4);
        var bookedUtc = new DateTimeOffset(2026, 12, 4, 17, 0, 0, TimeSpan.Zero); // 11:00 AM CST

        // Act
        var result = _engine.GenerateDaySlots(
            friday,
            "America/Chicago",
            OasisRules,
            utcNow,
            new HashSet<DateTimeOffset> { bookedUtc });

        // Assert
        var firstSlot = result.Slots.Single(s => s.StartUtc == bookedUtc);
        firstSlot.IsAvailable.Should().BeFalse();
        firstSlot.UnavailableReason.Should().Be(TourSlotUnavailableReasons.AlreadyBooked);
        result.Slots.Count(s => s.IsAvailable).Should().Be(8);
    }

    [Fact]
    public void GenerateDaySlots_DstSpringForwardGap_SkipsInvalidLocalTime()
    {
        // Arrange: 2026-03-08 is US DST spring-forward Sunday (02:00 AM does not exist in America/Chicago)
        var utcNow = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var dstRules = new TenantBookingRules([0, 1, 2, 3, 4, 5, 6], 1, 4, 60, 24);
        var springForwardDate = new DateOnly(2026, 3, 8);

        // Act
        var result = _engine.GenerateDaySlots(
            springForwardDate,
            "America/Chicago",
            dstRules,
            utcNow,
            new HashSet<DateTimeOffset>());

        // Assert: 1:00 AM, 3:00 AM, 4:00 AM exist; 2:00 AM is skipped
        result.Slots.Select(s => s.LocalStartLabel).Should().Equal("1:00 AM", "3:00 AM", "4:00 AM");
    }

    [Fact]
    public void IsValidSlotStart_ValidatesClosedDayNoticeAndGridAlignment()
    {
        // Arrange
        var utcNow = new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);
        var sundayUtc = new DateTimeOffset(2026, 12, 6, 17, 0, 0, TimeSpan.Zero);
        var tooSoonUtc = new DateTimeOffset(2026, 12, 2, 17, 0, 0, TimeSpan.Zero);
        var offGridUtc = new DateTimeOffset(2026, 12, 4, 17, 30, 0, TimeSpan.Zero);
        var validUtc = new DateTimeOffset(2026, 12, 4, 17, 0, 0, TimeSpan.Zero);

        // Act & Assert
        _engine.IsValidSlotStart(sundayUtc, "America/Chicago", OasisRules, utcNow, out _, out var sundayErr).Should().BeFalse();
        sundayErr.Should().Contain("day of the week");

        _engine.IsValidSlotStart(tooSoonUtc, "America/Chicago", OasisRules, utcNow, out _, out var leadErr).Should().BeFalse();
        leadErr.Should().Contain("48 hours");

        _engine.IsValidSlotStart(offGridUtc, "America/Chicago", OasisRules, utcNow, out _, out var gridErr).Should().BeFalse();
        gridErr.Should().Contain("valid tour slot");

        _engine.IsValidSlotStart(validUtc, "America/Chicago", OasisRules, utcNow, out var endUtc, out var validErr).Should().BeTrue();
        validErr.Should().BeNull();
        endUtc.Should().Be(validUtc.AddMinutes(60));
    }
}

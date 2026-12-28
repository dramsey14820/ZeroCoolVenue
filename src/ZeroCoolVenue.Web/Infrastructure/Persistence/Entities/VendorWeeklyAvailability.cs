namespace ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

public sealed class VendorWeeklyAvailability
{
    public Guid Id { get; set; }
    public Guid VendorAccountId { get; set; }
    public int DayOfWeek { get; set; }
    public bool IsAvailable { get; set; } = true;
    public string? StartTime { get; set; }
    public string? EndTime { get; set; }
    public int MaxEventsPerDay { get; set; } = 1;
    public DateTimeOffset UpdatedAtUtc { get; set; }

    public VendorAccount? VendorAccount { get; set; }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public static class OasisGrandHallSeeder
{
    public const string OasisSlug = "oasis-grand-hall";

    public static async Task SeedAsync(
        AppDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var exists = await dbContext.Tenants
            .AsNoTracking()
            .AnyAsync(t => t.Slug == OasisSlug, cancellationToken);

        if (exists)
        {
            return;
        }

        var tenantId = Guid.NewGuid();
        var theme = new TenantThemeConfig(
            Tagline: "Timeless Elegance for Unforgettable Celebrations",
            PrimaryColor: "#1B365D",
            SecondaryColor: "#F8F5F0",
            AccentColor: "#C5A059",
            TextColor: "#222222",
            HeadingFont: "'Cormorant Garamond', serif",
            BodyFont: "'Plus Jakarta Sans', sans-serif");

        var bookingRules = new TenantBookingRules(
            AllowedDaysOfWeek: [1, 2, 3, 4, 5, 6],
            StartHourLocal: 11,
            EndHourLocal: 19,
            SlotDurationMinutes: 60,
            MinLeadHours: 48);

        var paymentRules = new TenantPaymentRules(
            DepositAmountCents: 50000,
            DepositNonRefundable: true,
            BalanceDueDaysBeforeEvent: 30);

        var tenant = new Tenant
        {
            Id = tenantId,
            Name = "Oasis Grand Hall",
            Slug = OasisSlug,
            IsActive = true,
            MaxAdminSeats = 5,
            TimeZoneId = "America/Chicago",
            ContactPhone = "(405) 555-0100",
            ContactEmail = "events@oasisgrandhall.com",
            AddressLine = "6009 Northwest Expy",
            CityStateZip = "Oklahoma City, OK 73132",
            ThemeJson = JsonSerializer.Serialize(theme),
            BookingRulesJson = JsonSerializer.Serialize(bookingRules),
            PaymentRulesJson = JsonSerializer.Serialize(paymentRules),
            ProviderConfigJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    HostName = "oasisgrandhall.com",
                    IsPrimary = true,
                    SslVerified = true
                },
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    HostName = "oasis.zerocoolvenue.com",
                    IsPrimary = false,
                    SslVerified = true
                }
            ]
        };

        dbContext.Tenants.Add(tenant);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

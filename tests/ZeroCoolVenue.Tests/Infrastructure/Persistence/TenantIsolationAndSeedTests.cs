using System.Text.Json;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Infrastructure.Persistence;

public sealed class TenantIsolationAndSeedTests
{
    [Fact]
    public async Task GlobalQueryFilter_WhenTenantContextSet_IsolatesTenantEntitiesPerTenantId()
    {
        // Arrange
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var oasisTenantId = Guid.NewGuid();
        var grandviewTenantId = Guid.NewGuid();

        var seedContext = new TenantContext();
        await using (var setupDb = new TestScopedAppDbContext(options, seedContext))
        {
            await setupDb.Database.EnsureCreatedAsync();
            setupDb.TestItems.AddRange(
                new TestTenantRecord { Id = Guid.NewGuid(), TenantId = oasisTenantId, Label = "Oasis Lead" },
                new TestTenantRecord { Id = Guid.NewGuid(), TenantId = grandviewTenantId, Label = "Grandview Lead" });
            await setupDb.SaveChangesAsync();
        }

        var oasisContext = new TenantContext();
        oasisContext.SetTenant(CreateResolvedTenant(oasisTenantId, "oasis-grand-hall", "Oasis Grand Hall"));

        // Act
        await using var queryDb = new TestScopedAppDbContext(options, oasisContext);
        var visibleItems = await queryDb.TestItems.AsNoTracking().ToListAsync();

        // Assert
        visibleItems.Should().ContainSingle();
        visibleItems[0].TenantId.Should().Be(oasisTenantId);
        visibleItems[0].Label.Should().Be("Oasis Lead");
    }

    [Fact]
    public async Task OasisGrandHallSeeder_WhenExecutedTwice_IsIdempotentWithReferenceRules()
    {
        // Arrange
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        var tenantContext = new TenantContext();
        await using var db = new AppDbContext(options, tenantContext);
        await db.Database.EnsureCreatedAsync();

        var fixedUtc = new DateTimeOffset(2026, 11, 28, 18, 0, 0, TimeSpan.Zero);
        var timeProvider = new FixedTimeProvider(fixedUtc);

        // Act
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);

        // Assert
        var tenants = await db.Tenants
            .AsNoTracking()
            .Include(t => t.Domains)
            .Where(t => t.Slug == "oasis-grand-hall")
            .ToListAsync();

        tenants.Should().ContainSingle();
        var oasis = tenants[0];
        oasis.Name.Should().Be("Oasis Grand Hall");
        oasis.TimeZoneId.Should().Be("America/Chicago");
        oasis.IsActive.Should().BeTrue();
        oasis.MaxAdminSeats.Should().Be(5);
        oasis.CreatedAtUtc.Should().Be(fixedUtc);

        var bookingRules = JsonSerializer.Deserialize<TenantBookingRules>(oasis.BookingRulesJson);
        bookingRules.Should().NotBeNull();
        bookingRules!.MinLeadHours.Should().Be(48);
        bookingRules.AllowedDaysOfWeek.Should().Equal([1, 2, 3, 4, 5, 6]);
        bookingRules.StartHourLocal.Should().Be(11);
        bookingRules.EndHourLocal.Should().Be(19);

        var paymentRules = JsonSerializer.Deserialize<TenantPaymentRules>(oasis.PaymentRulesJson);
        paymentRules.Should().NotBeNull();
        paymentRules!.DepositAmountCents.Should().Be(50000);
        paymentRules.DepositNonRefundable.Should().BeTrue();
        paymentRules.BalanceDueDaysBeforeEvent.Should().Be(30);

        oasis.Domains.Should().Contain(d => d.HostName == "oasisgrandhall.com" && d.IsPrimary);
    }

    private static ResolvedTenant CreateResolvedTenant(Guid id, string slug, string name) =>
        new(
            id,
            slug,
            name,
            "America/Chicago",
            true,
            new TenantThemeSnapshot(name, "Tagline", "#1B365D", "#F8F5F0", "#C5A059", "#222222", "serif", "sans-serif"));

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class TestTenantRecord : ITenantEntity
    {
        public Guid Id { get; set; }
        public Guid TenantId { get; set; }
        public string Label { get; set; } = string.Empty;
    }

    private sealed class TestScopedAppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : AppDbContext(options, tenantContext)
    {
        public DbSet<TestTenantRecord> TestItems => Set<TestTenantRecord>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<TestTenantRecord>(entity =>
            {
                entity.ToTable("test_tenant_records");
                entity.HasKey(e => e.Id);
            });

            base.OnModelCreating(modelBuilder);
        }
    }
}

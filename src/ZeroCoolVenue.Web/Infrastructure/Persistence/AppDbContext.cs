using System.Reflection;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public class AppDbContext : DbContext
{
    private static readonly MethodInfo SetTenantFilterMethod = typeof(AppDbContext)
        .GetMethod(nameof(SetTenantFilter), BindingFlags.Instance | BindingFlags.NonPublic)!;

    private readonly ITenantContext _tenantContext;

    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(tenantContext);
        _tenantContext = tenantContext;
    }

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantDomain> TenantDomains => Set<TenantDomain>();

    private Guid? CurrentTenantId => _tenantContext.TenantId;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        base.OnModelCreating(modelBuilder);

        var isNpgsql = Database.IsNpgsql();

        modelBuilder.Entity<Tenant>(entity =>
        {
            entity.ToTable("tenants");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            entity.Property(e => e.Slug).HasColumnName("slug").HasMaxLength(100).IsRequired();
            entity.HasIndex(e => e.Slug).IsUnique();
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.MaxAdminSeats).HasColumnName("max_admin_seats").HasDefaultValue(5);
            entity.Property(e => e.TimeZoneId).HasColumnName("time_zone_id").HasMaxLength(100).HasDefaultValue("America/Chicago");
            entity.Property(e => e.ContactPhone).HasColumnName("contact_phone").HasMaxLength(40);
            entity.Property(e => e.ContactEmail).HasColumnName("contact_email").HasMaxLength(200);
            entity.Property(e => e.AddressLine).HasColumnName("address_line").HasMaxLength(250);
            entity.Property(e => e.CityStateZip).HasColumnName("city_state_zip").HasMaxLength(150);

            var themeProp = entity.Property(e => e.ThemeJson).HasColumnName("theme_json").IsRequired();
            var bookingProp = entity.Property(e => e.BookingRulesJson).HasColumnName("booking_rules_json").IsRequired();
            var paymentProp = entity.Property(e => e.PaymentRulesJson).HasColumnName("payment_rules_json").IsRequired();
            var providerProp = entity.Property(e => e.ProviderConfigJson).HasColumnName("provider_config_json").IsRequired();

            if (isNpgsql)
            {
                themeProp.HasColumnType("jsonb");
                bookingProp.HasColumnType("jsonb");
                paymentProp.HasColumnType("jsonb");
                providerProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        });

        modelBuilder.Entity<TenantDomain>(entity =>
        {
            entity.ToTable("tenant_domains");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.HostName).HasColumnName("host_name").HasMaxLength(255).IsRequired();
            entity.HasIndex(e => e.HostName).IsUnique();
            entity.Property(e => e.IsPrimary).HasColumnName("is_primary");
            entity.Property(e => e.SslVerified).HasColumnName("ssl_verified");

            entity.HasOne(e => e.Tenant)
                .WithMany(t => t.Domains)
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        ApplyTenantQueryFilters(modelBuilder);
    }

    protected virtual void ApplyTenantQueryFilters(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(ITenantEntity).IsAssignableFrom(entityType.ClrType))
            {
                SetTenantFilterMethod
                    .MakeGenericMethod(entityType.ClrType)
                    .Invoke(this, [modelBuilder]);
            }
        }
    }

    private void SetTenantFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, ITenantEntity
    {
        modelBuilder.Entity<TEntity>()
            .HasQueryFilter(e => CurrentTenantId.HasValue && e.TenantId == CurrentTenantId.Value);
    }
}

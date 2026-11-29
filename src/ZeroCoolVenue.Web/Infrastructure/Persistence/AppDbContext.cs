using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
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
    public DbSet<GalleryMedia> GalleryMedia => Set<GalleryMedia>();
    public DbSet<VenueSpace> VenueSpaces => Set<VenueSpace>();
    public DbSet<EventPackage> EventPackages => Set<EventPackage>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();

    private Guid? CurrentTenantId => _tenantContext.TenantId;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        base.OnModelCreating(builder);

        var isNpgsql = Database.IsNpgsql();

        builder.Entity<Tenant>(entity =>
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

        builder.Entity<TenantDomain>(entity =>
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

        builder.Entity<ApplicationUser>(entity =>
        {
            entity.ToTable("users");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.FullName).HasColumnName("full_name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.HasIndex(e => e.TenantId);
            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<IdentityRole<Guid>>(entity => entity.ToTable("roles"));
        builder.Entity<IdentityUserRole<Guid>>(entity => entity.ToTable("user_roles"));
        builder.Entity<IdentityUserClaim<Guid>>(entity => entity.ToTable("user_claims"));
        builder.Entity<IdentityUserLogin<Guid>>(entity => entity.ToTable("user_logins"));
        builder.Entity<IdentityUserToken<Guid>>(entity => entity.ToTable("user_tokens"));
        builder.Entity<IdentityRoleClaim<Guid>>(entity => entity.ToTable("role_claims"));

        builder.Entity<GalleryMedia>(entity =>
        {
            entity.ToTable("gallery_media");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.Title).HasColumnName("title").HasMaxLength(150).IsRequired();
            entity.Property(e => e.Category).HasColumnName("category").HasMaxLength(60).IsRequired();
            entity.Property(e => e.MediaType).HasColumnName("media_type").HasMaxLength(20).IsRequired();
            entity.Property(e => e.StorageProvider).HasColumnName("storage_provider").HasMaxLength(30).IsRequired();
            entity.Property(e => e.StorageKey).HasColumnName("storage_key").HasMaxLength(500).IsRequired();
            entity.Property(e => e.PublicUrl).HasColumnName("public_url").HasMaxLength(1000).IsRequired();
            entity.Property(e => e.ThumbnailUrl).HasColumnName("thumbnail_url").HasMaxLength(1000);
            entity.Property(e => e.AltText).HasColumnName("alt_text").HasMaxLength(250).IsRequired();
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.IsPublished).HasColumnName("is_published").HasDefaultValue(true);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.IsPublished, e.SortOrder });
            entity.HasIndex(e => new { e.TenantId, e.StorageKey }).IsUnique();

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VenueSpace>(entity =>
        {
            entity.ToTable("venue_spaces");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.Slug).HasColumnName("slug").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.CapacityMin).HasColumnName("capacity_min").IsRequired();
            entity.Property(e => e.CapacityMax).HasColumnName("capacity_max").IsRequired();
            entity.Property(e => e.Description).HasColumnName("description").HasMaxLength(2000).IsRequired();
            var amenitiesProp = entity.Property(e => e.AmenitiesJson).HasColumnName("amenities_json").IsRequired();
            if (isNpgsql)
            {
                amenitiesProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);

            entity.HasIndex(e => new { e.TenantId, e.IsActive, e.SortOrder });
            entity.HasIndex(e => new { e.TenantId, e.Slug }).IsUnique();

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EventPackage>(entity =>
        {
            entity.ToTable("event_packages");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.Slug).HasColumnName("slug").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.GuestTierLabel).HasColumnName("guest_tier_label").HasMaxLength(100).IsRequired();
            var includedSpacesProp = entity.Property(e => e.IncludedSpacesJson).HasColumnName("included_spaces_json").IsRequired();
            var featuresProp = entity.Property(e => e.FeaturesJson).HasColumnName("features_json").IsRequired();
            if (isNpgsql)
            {
                includedSpacesProp.HasColumnType("jsonb");
                featuresProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.PriceDisplay).HasColumnName("price_display").HasMaxLength(100).IsRequired();
            entity.Property(e => e.PriceCents).HasColumnName("price_cents");
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);

            entity.HasIndex(e => new { e.TenantId, e.IsActive, e.SortOrder });
            entity.HasIndex(e => new { e.TenantId, e.Slug }).IsUnique();

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<NotificationLog>(entity =>
        {
            entity.ToTable("notification_logs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.Channel).HasColumnName("channel").HasMaxLength(16).IsRequired();
            entity.Property(e => e.Provider).HasColumnName("provider").HasMaxLength(30).IsRequired();
            entity.Property(e => e.TemplateType).HasColumnName("template_type").HasMaxLength(60).IsRequired();
            entity.Property(e => e.Recipient).HasColumnName("recipient").HasMaxLength(256).IsRequired();
            entity.Property(e => e.Subject).HasColumnName("subject").HasMaxLength(250).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            entity.Property(e => e.ExternalMessageId).HasColumnName("external_message_id").HasMaxLength(200);
            entity.Property(e => e.ErrorMessage).HasColumnName("error_message").HasMaxLength(500);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.CreatedAtUtc });

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        ApplyTenantQueryFilters(builder);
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

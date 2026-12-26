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
    public DbSet<Lead> Leads => Set<Lead>();
    public DbSet<TourBooking> TourBookings => Set<TourBooking>();
    public DbSet<EventReservation> EventReservations => Set<EventReservation>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<CmsPage> CmsPages => Set<CmsPage>();
    public DbSet<SupportedLanguage> SupportedLanguages => Set<SupportedLanguage>();
    public DbSet<ContentTranslation> ContentTranslations => Set<ContentTranslation>();
    public DbSet<UiStringTranslation> UiStringTranslations => Set<UiStringTranslation>();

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
            var homePageProp = entity.Property(e => e.HomePageConfigJson).HasColumnName("home_page_config_json").IsRequired();
            var siteNavProp = entity.Property(e => e.SiteNavigationJson).HasColumnName("site_navigation_json").IsRequired();
            var localizationProp = entity.Property(e => e.LocalizationConfigJson).HasColumnName("localization_config_json").IsRequired();

            if (isNpgsql)
            {
                themeProp.HasColumnType("jsonb");
                bookingProp.HasColumnType("jsonb");
                paymentProp.HasColumnType("jsonb");
                providerProp.HasColumnType("jsonb");
                homePageProp.HasColumnType("jsonb");
                siteNavProp.HasColumnType("jsonb");
                localizationProp.HasColumnType("jsonb");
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
            entity.Property(e => e.VerificationToken).HasColumnName("verification_token").HasMaxLength(128).HasDefaultValue(string.Empty).IsRequired();
            entity.Property(e => e.VerificationStatus).HasColumnName("verification_status").HasMaxLength(32).HasDefaultValue("Pending").IsRequired();
            entity.Property(e => e.LastVerificationAttemptUtc).HasColumnName("last_verification_attempt_utc");
            entity.Property(e => e.VerifiedAtUtc).HasColumnName("verified_at_utc");
            entity.Property(e => e.LastVerificationError).HasColumnName("last_verification_error").HasMaxLength(500);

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
            entity.Property(e => e.UsageScope).HasColumnName("usage_scope").HasMaxLength(20).HasDefaultValue("Gallery").IsRequired();
            entity.Property(e => e.VideoProvider).HasColumnName("video_provider").HasMaxLength(20);
            entity.Property(e => e.EmbedUrl).HasColumnName("embed_url").HasMaxLength(1000);
            entity.Property(e => e.PosterStorageKey).HasColumnName("poster_storage_key").HasMaxLength(500);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.IsPublished, e.SortOrder });
            entity.HasIndex(e => new { e.TenantId, e.UsageScope, e.IsPublished, e.SortOrder }, "ix_gallery_media_tenant_scope_published");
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
            var spacePresentationProp = entity.Property(e => e.PresentationJson).HasColumnName("presentation_json").IsRequired();
            if (isNpgsql)
            {
                amenitiesProp.HasColumnType("jsonb");
                spacePresentationProp.HasColumnType("jsonb");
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
            var packagePresentationProp = entity.Property(e => e.PresentationJson).HasColumnName("presentation_json").IsRequired();
            if (isNpgsql)
            {
                includedSpacesProp.HasColumnType("jsonb");
                featuresProp.HasColumnType("jsonb");
                packagePresentationProp.HasColumnType("jsonb");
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

        builder.Entity<Lead>(entity =>
        {
            entity.ToTable("leads");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.CustomerUserId).HasColumnName("customer_user_id");
            entity.Property(e => e.FullName).HasColumnName("full_name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.Email).HasColumnName("email").HasMaxLength(254).IsRequired();
            entity.Property(e => e.Phone).HasColumnName("phone").HasMaxLength(40);
            entity.Property(e => e.EventType).HasColumnName("event_type").HasMaxLength(80);
            entity.Property(e => e.PreferredEventDate).HasColumnName("preferred_event_date");
            entity.Property(e => e.GuestCountRange).HasColumnName("guest_count_range").HasMaxLength(60);
            entity.Property(e => e.Notes).HasColumnName("notes").HasMaxLength(2000);
            entity.Property(e => e.Source).HasColumnName("source").HasMaxLength(40).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(40).IsRequired();
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.CreatedAtUtc });

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.CustomerUser)
                .WithMany()
                .HasForeignKey(e => e.CustomerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<TourBooking>(entity =>
        {
            entity.ToTable("tour_bookings");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.LeadId).HasColumnName("lead_id").IsRequired();
            entity.Property(e => e.CustomerUserId).HasColumnName("customer_user_id");
            entity.Property(e => e.TourStartUtc).HasColumnName("tour_start_utc").IsRequired();
            entity.Property(e => e.TourEndUtc).HasColumnName("tour_end_utc").IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            entity.Property(e => e.ExternalCalendarEventId).HasColumnName("external_calendar_event_id").HasMaxLength(200);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.TourStartUtc }, "ux_tour_bookings_tenant_start_confirmed")
                .IsUnique()
                .HasFilter("status = 'Confirmed'");

            entity.HasIndex(e => new { e.TenantId, e.TourStartUtc }, "ix_tour_bookings_tenant_start");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Lead)
                .WithMany()
                .HasForeignKey(e => e.LeadId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.CustomerUser)
                .WithMany()
                .HasForeignKey(e => e.CustomerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<EventReservation>(entity =>
        {
            entity.ToTable("event_reservations");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.LeadId).HasColumnName("lead_id").IsRequired();
            entity.Property(e => e.CustomerUserId).HasColumnName("customer_user_id");
            entity.Property(e => e.EventDate).HasColumnName("event_date").IsRequired();

            var spacesProp = entity.Property(e => e.SelectedSpaceIdsJson).HasColumnName("selected_space_ids_json").IsRequired();
            var optionsProp = entity.Property(e => e.SelectedOptionsJson).HasColumnName("selected_options_json").IsRequired();
            if (isNpgsql)
            {
                spacesProp.HasColumnType("jsonb");
                optionsProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.PackageId).HasColumnName("package_id");
            entity.Property(e => e.PackageName).HasColumnName("package_name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            entity.Property(e => e.TotalContractCents).HasColumnName("total_contract_cents").HasDefaultValue(0);
            entity.Property(e => e.DepositPaidCents).HasColumnName("deposit_paid_cents").HasDefaultValue(0);
            entity.Property(e => e.BalanceDueDate).HasColumnName("balance_due_date");
            entity.Property(e => e.ExternalCalendarEventId).HasColumnName("external_calendar_event_id").HasMaxLength(200);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.EventDate }, "ux_event_reservations_tenant_date_held")
                .IsUnique()
                .HasFilter("status IN ('DateHeld', 'Contracted')");

            entity.HasIndex(e => new { e.TenantId, e.EventDate }, "ix_event_reservations_tenant_date");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Lead)
                .WithMany()
                .HasForeignKey(e => e.LeadId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Package)
                .WithMany()
                .HasForeignKey(e => e.PackageId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.CustomerUser)
                .WithMany()
                .HasForeignKey(e => e.CustomerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Payment>(entity =>
        {
            entity.ToTable("payments");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.ReservationId).HasColumnName("reservation_id");
            entity.Property(e => e.CustomerUserId).HasColumnName("customer_user_id");
            entity.Property(e => e.LeadId).HasColumnName("lead_id");
            entity.Property(e => e.Provider).HasColumnName("provider").HasMaxLength(30).IsRequired();
            entity.Property(e => e.ExternalCheckoutId).HasColumnName("external_checkout_id").HasMaxLength(200).IsRequired();
            entity.Property(e => e.ExternalPaymentId).HasColumnName("external_payment_id").HasMaxLength(200);
            entity.Property(e => e.PaymentType).HasColumnName("payment_type").HasMaxLength(30).IsRequired();
            entity.Property(e => e.AmountCents).HasColumnName("amount_cents").IsRequired();
            entity.Property(e => e.Currency).HasColumnName("currency").HasMaxLength(10).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            entity.Property(e => e.TermsAcceptedAtUtc).HasColumnName("terms_accepted_at_utc").IsRequired();
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => e.ExternalCheckoutId, "ux_payments_external_checkout_id").IsUnique();
            entity.HasIndex(e => e.ExternalPaymentId, "ux_payments_external_payment_id")
                .IsUnique()
                .HasFilter("external_payment_id IS NOT NULL");
            entity.HasIndex(e => new { e.TenantId, e.CreatedAtUtc }, "ix_payments_tenant_created");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Reservation)
                .WithMany()
                .HasForeignKey(e => e.ReservationId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.Lead)
                .WithMany()
                .HasForeignKey(e => e.LeadId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.CustomerUser)
                .WithMany()
                .HasForeignKey(e => e.CustomerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<CmsPage>(entity =>
        {
            entity.ToTable("cms_pages");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.Slug).HasColumnName("slug").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
            entity.Property(e => e.MetaDescription).HasColumnName("meta_description").HasMaxLength(500);
            entity.Property(e => e.IsBuiltIn).HasColumnName("is_built_in").HasDefaultValue(false);
            entity.Property(e => e.IsEnabled).HasColumnName("is_enabled").HasDefaultValue(true);
            entity.Property(e => e.IncludeInSitemap).HasColumnName("include_in_sitemap").HasDefaultValue(true);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("Draft").IsRequired();

            var draftBlocksProp = entity.Property(e => e.DraftBlocksJson).HasColumnName("draft_blocks_json").IsRequired();
            var publishedBlocksProp = entity.Property(e => e.PublishedBlocksJson).HasColumnName("published_blocks_json");
            if (isNpgsql)
            {
                draftBlocksProp.HasColumnType("jsonb");
                publishedBlocksProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
            entity.Property(e => e.PublishedAtUtc).HasColumnName("published_at_utc");

            entity.HasIndex(e => new { e.TenantId, e.Slug }, "ux_cms_pages_tenant_slug").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.Status, e.IsEnabled, e.SortOrder }, "ix_cms_pages_tenant_status_enabled");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SupportedLanguage>(entity =>
        {
            entity.ToTable("supported_languages");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.CultureCode).HasColumnName("culture_code").HasMaxLength(32).IsRequired();
            entity.Property(e => e.ParentCultureCode).HasColumnName("parent_culture_code").HasMaxLength(32);
            entity.Property(e => e.EnglishName).HasColumnName("english_name").HasMaxLength(100).IsRequired();
            entity.Property(e => e.NativeName).HasColumnName("native_name").HasMaxLength(100).IsRequired();
            entity.Property(e => e.UrlPrefix).HasColumnName("url_prefix").HasMaxLength(20).IsRequired();
            entity.Property(e => e.IsDefault).HasColumnName("is_default").HasDefaultValue(false);
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => e.CultureCode, "ux_supported_languages_culture_code").IsUnique();
            entity.HasIndex(e => e.UrlPrefix, "ux_supported_languages_url_prefix").IsUnique();
        });

        builder.Entity<ContentTranslation>(entity =>
        {
            entity.ToTable("content_translations");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.EntityType).HasColumnName("entity_type").HasMaxLength(40).IsRequired();
            entity.Property(e => e.EntityId).HasColumnName("entity_id").IsRequired();
            entity.Property(e => e.CultureCode).HasColumnName("culture_code").HasMaxLength(32).IsRequired();

            var draftPayloadProp = entity.Property(e => e.DraftPayloadJson).HasColumnName("draft_payload_json").IsRequired();
            var publishedPayloadProp = entity.Property(e => e.PublishedPayloadJson).HasColumnName("published_payload_json");
            if (isNpgsql)
            {
                draftPayloadProp.HasColumnType("jsonb");
                publishedPayloadProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.IsStale).HasColumnName("is_stale").HasDefaultValue(false);
            entity.Property(e => e.SourceUpdatedAtUtc).HasColumnName("source_updated_at_utc");
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();
            entity.Property(e => e.PublishedAtUtc).HasColumnName("published_at_utc");

            entity.HasIndex(e => new { e.TenantId, e.EntityType, e.EntityId, e.CultureCode }, "ux_content_translations_tenant_entity_culture").IsUnique();
            entity.HasIndex(e => e.CultureCode, "ix_content_translations_culture");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UiStringTranslation>(entity =>
        {
            entity.ToTable("ui_string_translations");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.CultureCode).HasColumnName("culture_code").HasMaxLength(32).IsRequired();
            entity.Property(e => e.StringKey).HasColumnName("string_key").HasMaxLength(120).IsRequired();
            entity.Property(e => e.Value).HasColumnName("value").HasMaxLength(2000).IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.CultureCode, e.StringKey }, "ux_ui_string_translations_culture_key").IsUnique();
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

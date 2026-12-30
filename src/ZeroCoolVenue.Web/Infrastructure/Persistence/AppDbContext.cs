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
    public DbSet<UserVenueMembership> UserVenueMemberships => Set<UserVenueMembership>();
    public DbSet<VenueSubscription> VenueSubscriptions => Set<VenueSubscription>();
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
    public DbSet<VendorAccount> VendorAccounts => Set<VendorAccount>();
    public DbSet<VendorPortfolioMedia> VendorPortfolioMedia => Set<VendorPortfolioMedia>();
    public DbSet<VendorConnectionRequest> VendorConnectionRequests => Set<VendorConnectionRequest>();
    public DbSet<VendorWeeklyAvailability> VendorWeeklyAvailabilities => Set<VendorWeeklyAvailability>();
    public DbSet<VendorAvailabilityOverride> VendorAvailabilityOverrides => Set<VendorAvailabilityOverride>();
    public DbSet<VenueVendor> VenueVendors => Set<VenueVendor>();
    public DbSet<VendorInvite> VendorInvites => Set<VendorInvite>();
    public DbSet<VendorOffering> VendorOfferings => Set<VendorOffering>();
    public DbSet<ReservationVendorLeg> ReservationVendorLegs => Set<ReservationVendorLeg>();
    public DbSet<VenueRequirementRule> VenueRequirementRules => Set<VenueRequirementRule>();
    public DbSet<ReservationRequirementWaiver> ReservationRequirementWaivers => Set<ReservationRequirementWaiver>();
    public DbSet<VendorDocument> VendorDocuments => Set<VendorDocument>();
    public DbSet<VendorRosterPerson> VendorRosterPeople => Set<VendorRosterPerson>();
    public DbSet<SettlementLedgerEntry> SettlementLedgerEntries => Set<SettlementLedgerEntry>();
    public DbSet<SiteVersionSnapshot> SiteVersionSnapshots => Set<SiteVersionSnapshot>();
    public DbSet<SavedPackageModel> SavedPackageModels => Set<SavedPackageModel>();
    public DbSet<MfaChallenge> MfaChallenges => Set<MfaChallenge>();
    public DbSet<SetupStepDefinition> SetupStepDefinitions => Set<SetupStepDefinition>();
    public DbSet<VenueSetupProgress> VenueSetupProgress => Set<VenueSetupProgress>();
    public DbSet<VenueSetupStepState> VenueSetupStepStates => Set<VenueSetupStepState>();
    public DbSet<VenueAddOn> VenueAddOns => Set<VenueAddOn>();
    public DbSet<ContractTemplate> ContractTemplates => Set<ContractTemplate>();
    public DbSet<VenueStripeConnection> VenueStripeConnections => Set<VenueStripeConnection>();
    public DbSet<DoneForYouRequest> DoneForYouRequests => Set<DoneForYouRequest>();
    public DbSet<OnboardingTimeEntry> OnboardingTimeEntries => Set<OnboardingTimeEntry>();
    public DbSet<SupportTouch> SupportTouches => Set<SupportTouch>();
    public DbSet<GoLiveReview> GoLiveReviews => Set<GoLiveReview>();
    public DbSet<SetupAuditEntry> SetupAuditEntries => Set<SetupAuditEntry>();
    public DbSet<VenueReviewSettings> VenueReviewSettings => Set<VenueReviewSettings>();
    public DbSet<ReviewRequest> ReviewRequests => Set<ReviewRequest>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<ReviewPhoto> ReviewPhotos => Set<ReviewPhoto>();
    public DbSet<ReviewOptOut> ReviewOptOuts => Set<ReviewOptOut>();
    public DbSet<ReviewAuditEntry> ReviewAuditEntries => Set<ReviewAuditEntry>();
    public DbSet<EventSheet> EventSheets => Set<EventSheet>();
    public DbSet<EventSheetTimelineItem> EventSheetTimelineItems => Set<EventSheetTimelineItem>();
    public DbSet<EventSheetVendorEntry> EventSheetVendorEntries => Set<EventSheetVendorEntry>();
    public DbSet<EventSheetContact> EventSheetContacts => Set<EventSheetContact>();
    public DbSet<EventSheetChangeLog> EventSheetChangeLogs => Set<EventSheetChangeLog>();
    public DbSet<EventSheetShareLink> EventSheetShareLinks => Set<EventSheetShareLink>();
    public DbSet<EventSheetActorPreference> EventSheetActorPreferences => Set<EventSheetActorPreference>();
    public DbSet<EventSheetWarningAck> EventSheetWarningAcks => Set<EventSheetWarningAck>();
    public DbSet<EventSheetTemplate> EventSheetTemplates => Set<EventSheetTemplate>();
    public DbSet<EventSheetTemplateItem> EventSheetTemplateItems => Set<EventSheetTemplateItem>();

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
            var vendorPolicyProp = entity.Property(e => e.VendorPolicyJson).HasColumnName("vendor_policy_json").IsRequired();
            entity.Property(e => e.IsSitePublished).HasColumnName("is_site_published").HasDefaultValue(true);
            var siteDraftProp = entity.Property(e => e.SiteDraftJson).HasColumnName("site_draft_json");
            entity.Property(e => e.SiteDraftUpdatedAtUtc).HasColumnName("site_draft_updated_at_utc");
            entity.Property(e => e.SitePublishedAtUtc).HasColumnName("site_published_at_utc");
            entity.Property(e => e.GoLiveGateModeOverride).HasColumnName("go_live_gate_mode_override").HasMaxLength(40);
            entity.Property(e => e.MaxGuestCapacity).HasColumnName("max_guest_capacity");
            entity.Property(e => e.BusinessHoursSummary).HasColumnName("business_hours_summary").HasMaxLength(300);
            entity.Property(e => e.ShortDescription).HasColumnName("short_description").HasMaxLength(1000);

            if (isNpgsql)
            {
                themeProp.HasColumnType("jsonb");
                bookingProp.HasColumnType("jsonb");
                paymentProp.HasColumnType("jsonb");
                providerProp.HasColumnType("jsonb");
                homePageProp.HasColumnType("jsonb");
                siteNavProp.HasColumnType("jsonb");
                localizationProp.HasColumnType("jsonb");
                vendorPolicyProp.HasColumnType("jsonb");
                siteDraftProp.HasColumnType("jsonb");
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
            entity.Property(e => e.MfaEnabled).HasColumnName("mfa_enabled").HasDefaultValue(false);
            entity.Property(e => e.MfaAuthenticatorEnabled).HasColumnName("mfa_authenticator_enabled").HasDefaultValue(false);
            entity.Property(e => e.MfaAuthenticatorKeyProtected).HasColumnName("mfa_authenticator_key_protected").HasMaxLength(500);
            entity.Property(e => e.MfaLastTotpStep).HasColumnName("mfa_last_totp_step");
            entity.Property(e => e.MfaEmailEnabled).HasColumnName("mfa_email_enabled").HasDefaultValue(false);
            entity.Property(e => e.MfaSmsEnabled).HasColumnName("mfa_sms_enabled").HasDefaultValue(false);
            entity.Property(e => e.MfaPhoneNumber).HasColumnName("mfa_phone_number").HasMaxLength(32);
            var recoveryProp = entity.Property(e => e.MfaRecoveryCodesHashJson)
                .HasColumnName("mfa_recovery_codes_hash_json")
                .HasDefaultValue("[]")
                .IsRequired();
            if (isNpgsql)
            {
                recoveryProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.SmsOptOut).HasColumnName("sms_opt_out").HasDefaultValue(false);
            entity.Property(e => e.SmsOptOutUpdatedAtUtc).HasColumnName("sms_opt_out_updated_at_utc");
            entity.HasIndex(e => e.TenantId);
            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<MfaChallenge>(entity =>
        {
            entity.ToTable("mfa_challenges");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Purpose).HasColumnName("purpose").HasMaxLength(24).IsRequired();
            entity.Property(e => e.Method).HasColumnName("method").HasMaxLength(24).IsRequired();
            entity.Property(e => e.TargetDestination).HasColumnName("target_destination").HasMaxLength(254);
            entity.Property(e => e.ChallengeTokenHash).HasColumnName("challenge_token_hash").HasMaxLength(128).IsRequired();
            entity.Property(e => e.CodeHash).HasColumnName("code_hash").HasMaxLength(128);
            entity.Property(e => e.RememberMe).HasColumnName("remember_me").HasDefaultValue(false);
            entity.Property(e => e.FailedAttempts).HasColumnName("failed_attempts").HasDefaultValue(0);
            entity.Property(e => e.MaxAttempts).HasColumnName("max_attempts").HasDefaultValue(5);
            entity.Property(e => e.ResendCount).HasColumnName("resend_count").HasDefaultValue(0);
            entity.Property(e => e.ExpiresAtUtc).HasColumnName("expires_at_utc").IsRequired();
            entity.Property(e => e.ConsumedAtUtc).HasColumnName("consumed_at_utc");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => e.ChallengeTokenHash, "ux_mfa_challenges_token_hash").IsUnique();
            entity.HasIndex(e => new { e.UserId, e.Purpose }, "ix_mfa_challenges_user_purpose");

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UserVenueMembership>(entity =>
        {
            entity.ToTable("user_venue_memberships");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.UserId).HasColumnName("user_id").IsRequired();
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.Role).HasColumnName("role").HasMaxLength(32).HasDefaultValue("Owner").IsRequired();
            entity.Property(e => e.IsPrimaryOwner).HasColumnName("is_primary_owner").HasDefaultValue(false);
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.UserId, e.TenantId }, "ux_user_venue_memberships_user_tenant").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.IsActive, e.Role }, "ix_user_venue_memberships_tenant_active");
            entity.HasIndex(e => new { e.UserId, e.IsActive }, "ix_user_venue_memberships_user_active");
            entity.HasIndex(e => e.TenantId, "ux_user_venue_memberships_tenant_primary_owner")
                .IsUnique()
                .HasFilter(isNpgsql
                    ? "is_primary_owner = TRUE AND is_active = TRUE"
                    : "is_primary_owner = 1 AND is_active = 1");

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VenueSubscription>(entity =>
        {
            entity.ToTable("venue_subscriptions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.BillingOwnerUserId).HasColumnName("billing_owner_user_id");
            entity.Property(e => e.BillingMode).HasColumnName("billing_mode").HasMaxLength(32).IsRequired();
            entity.Property(e => e.PlanCode).HasColumnName("plan_code").HasMaxLength(64).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
            entity.Property(e => e.MonthlyPriceCents).HasColumnName("monthly_price_cents").IsRequired();
            entity.Property(e => e.Currency).HasColumnName("currency").HasMaxLength(10).IsRequired();
            entity.Property(e => e.Provider).HasColumnName("provider").HasMaxLength(32).IsRequired();
            entity.Property(e => e.ExternalSubscriptionId).HasColumnName("external_subscription_id").HasMaxLength(128);
            entity.Property(e => e.CurrentPeriodStartUtc).HasColumnName("current_period_start_utc").IsRequired();
            entity.Property(e => e.CurrentPeriodEndUtc).HasColumnName("current_period_end_utc").IsRequired();
            entity.Property(e => e.LapsedAtUtc).HasColumnName("lapsed_at_utc");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => e.TenantId, "ux_venue_subscriptions_tenant_id").IsUnique();

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.BillingOwnerUser)
                .WithMany()
                .HasForeignKey(e => e.BillingOwnerUserId)
                .OnDelete(DeleteBehavior.SetNull);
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
            entity.Property(e => e.IsSample).HasColumnName("is_sample").HasDefaultValue(false);
            entity.Property(e => e.StockConfirmedAtUtc).HasColumnName("stock_confirmed_at_utc");
            entity.Property(e => e.StockConfirmedByUserId).HasColumnName("stock_confirmed_by_user_id");
            entity.Property(e => e.MediaSlot).HasColumnName("media_slot").HasMaxLength(30);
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
            entity.Property(e => e.IsSample).HasColumnName("is_sample").HasDefaultValue(false);
            entity.Property(e => e.IsDraft).HasColumnName("is_draft").HasDefaultValue(false);
            entity.Property(e => e.DurationLabel).HasColumnName("duration_label").HasMaxLength(100);
            entity.Property(e => e.Description).HasColumnName("description").HasMaxLength(2000);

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
            entity.Property(e => e.GuestCount).HasColumnName("guest_count");
            entity.Property(e => e.EventDurationHours).HasColumnName("event_duration_hours").HasPrecision(5, 2);

            var spacesProp = entity.Property(e => e.SelectedSpaceIdsJson).HasColumnName("selected_space_ids_json").IsRequired();
            var optionsProp = entity.Property(e => e.SelectedOptionsJson).HasColumnName("selected_options_json").IsRequired();
            var acksProp = entity.Property(e => e.RuleAcknowledgmentsJson).HasColumnName("rule_acknowledgments_json").HasDefaultValue("[]").IsRequired();
            if (isNpgsql)
            {
                spacesProp.HasColumnType("jsonb");
                optionsProp.HasColumnType("jsonb");
                acksProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.PackageId).HasColumnName("package_id");
            entity.Property(e => e.PackageName).HasColumnName("package_name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            entity.Property(e => e.ComplianceStatus).HasColumnName("compliance_status").HasMaxLength(30).HasDefaultValue("NotApplicable").IsRequired();
            entity.Property(e => e.ComplianceSummary).HasColumnName("compliance_summary").HasMaxLength(500);
            entity.Property(e => e.AcceptedRuleSetVersion).HasColumnName("accepted_rule_set_version");
            entity.Property(e => e.TotalContractCents).HasColumnName("total_contract_cents").HasDefaultValue(0);
            entity.Property(e => e.DepositPaidCents).HasColumnName("deposit_paid_cents").HasDefaultValue(0);
            entity.Property(e => e.BalanceDueDate).HasColumnName("balance_due_date");
            entity.Property(e => e.BookingLocale).HasColumnName("booking_locale").HasMaxLength(20);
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

        builder.Entity<VendorAccount>(entity =>
        {
            entity.ToTable("vendor_accounts");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.BusinessName).HasColumnName("business_name").HasMaxLength(200).IsRequired();
            entity.Property(e => e.ContactName).HasColumnName("contact_name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.Email).HasColumnName("email").HasMaxLength(254).IsRequired();
            entity.Property(e => e.Phone).HasColumnName("phone").HasMaxLength(40);
            entity.Property(e => e.WebsiteUrl).HasColumnName("website_url").HasMaxLength(500);
            entity.Property(e => e.Description).HasColumnName("description").HasMaxLength(2000);
            entity.Property(e => e.Bio).HasColumnName("bio").HasMaxLength(4000);
            entity.Property(e => e.LogoUrl).HasColumnName("logo_url").HasMaxLength(1000);
            entity.Property(e => e.PrimaryCategory).HasColumnName("primary_category").HasMaxLength(40).HasDefaultValue("Other").IsRequired();
            entity.Property(e => e.ServiceAreaCity).HasColumnName("service_area_city").HasMaxLength(120);
            entity.Property(e => e.ServiceAreaState).HasColumnName("service_area_state").HasMaxLength(60);
            entity.Property(e => e.ServiceAreaZip).HasColumnName("service_area_zip").HasMaxLength(20);
            entity.Property(e => e.ServiceRadiusMiles).HasColumnName("service_radius_miles");
            entity.Property(e => e.YearsInBusiness).HasColumnName("years_in_business");
            entity.Property(e => e.PriceTier).HasColumnName("price_tier").HasMaxLength(32);
            entity.Property(e => e.IsListedInMarketplace).HasColumnName("is_listed_in_marketplace").HasDefaultValue(false);
            entity.Property(e => e.IsSelfRegistered).HasColumnName("is_self_registered").HasDefaultValue(false);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => e.UserId, "ux_vendor_accounts_user_id")
                .IsUnique()
                .HasFilter("user_id IS NOT NULL");
            entity.HasIndex(e => e.Email, "ix_vendor_accounts_email");
            entity.HasIndex(e => new { e.IsListedInMarketplace, e.PrimaryCategory }, "ix_vendor_accounts_marketplace_category");

            entity.HasOne(e => e.User)
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<VendorPortfolioMedia>(entity =>
        {
            entity.ToTable("vendor_portfolio_media");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.VendorAccountId).HasColumnName("vendor_account_id").IsRequired();
            entity.Property(e => e.Title).HasColumnName("title").HasMaxLength(150).IsRequired();
            entity.Property(e => e.Caption).HasColumnName("caption").HasMaxLength(500);
            entity.Property(e => e.MediaKind).HasColumnName("media_kind").HasMaxLength(16).HasDefaultValue("Image").IsRequired();
            entity.Property(e => e.StorageProvider).HasColumnName("storage_provider").HasMaxLength(32).HasDefaultValue("LocalDisk").IsRequired();
            entity.Property(e => e.StorageKey).HasColumnName("storage_key").HasMaxLength(500).IsRequired();
            entity.Property(e => e.PublicUrl).HasColumnName("public_url").HasMaxLength(1000).IsRequired();
            entity.Property(e => e.ContentType).HasColumnName("content_type").HasMaxLength(100).IsRequired();
            entity.Property(e => e.FileSizeBytes).HasColumnName("file_size_bytes").IsRequired();
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.IsCover).HasColumnName("is_cover").HasDefaultValue(false);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.VendorAccountId, e.SortOrder }, "ix_vendor_portfolio_media_account_sort");

            entity.HasOne(e => e.VendorAccount)
                .WithMany(a => a.PortfolioMedia)
                .HasForeignKey(e => e.VendorAccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VendorConnectionRequest>(entity =>
        {
            entity.ToTable("vendor_connection_requests");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.VendorAccountId).HasColumnName("vendor_account_id").IsRequired();
            entity.Property(e => e.Direction).HasColumnName("direction").HasMaxLength(24).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
            entity.Property(e => e.ProposedCategory).HasColumnName("proposed_category").HasMaxLength(40).IsRequired();
            entity.Property(e => e.Message).HasColumnName("message").HasMaxLength(1000);
            entity.Property(e => e.ResponseNote).HasColumnName("response_note").HasMaxLength(1000);
            entity.Property(e => e.TokenHash).HasColumnName("token_hash").HasMaxLength(128).IsRequired();
            entity.Property(e => e.ExpiresAtUtc).HasColumnName("expires_at_utc").IsRequired();
            entity.Property(e => e.RespondedAtUtc).HasColumnName("responded_at_utc");
            entity.Property(e => e.RespondedByUserId).HasColumnName("responded_by_user_id");
            entity.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => e.TokenHash, "ux_vendor_connection_requests_token_hash").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.Status }, "ix_vendor_connection_requests_tenant_status");
            entity.HasIndex(e => new { e.VendorAccountId, e.Status }, "ix_vendor_connection_requests_vendor_status");
            entity.HasIndex(e => new { e.TenantId, e.VendorAccountId, e.Status }, "ix_vendor_connection_requests_tenant_vendor_status");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.VendorAccount)
                .WithMany()
                .HasForeignKey(e => e.VendorAccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VendorWeeklyAvailability>(entity =>
        {
            entity.ToTable("vendor_weekly_availability");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.VendorAccountId).HasColumnName("vendor_account_id").IsRequired();
            entity.Property(e => e.DayOfWeek).HasColumnName("day_of_week").IsRequired();
            entity.Property(e => e.IsAvailable).HasColumnName("is_available").HasDefaultValue(true);
            entity.Property(e => e.StartTime).HasColumnName("start_time").HasMaxLength(5);
            entity.Property(e => e.EndTime).HasColumnName("end_time").HasMaxLength(5);
            entity.Property(e => e.MaxEventsPerDay).HasColumnName("max_events_per_day").HasDefaultValue(1);
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.VendorAccountId, e.DayOfWeek }, "ux_vendor_weekly_availability_account_dow").IsUnique();

            entity.HasOne(e => e.VendorAccount)
                .WithMany()
                .HasForeignKey(e => e.VendorAccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VendorAvailabilityOverride>(entity =>
        {
            entity.ToTable("vendor_availability_overrides");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.VendorAccountId).HasColumnName("vendor_account_id").IsRequired();
            entity.Property(e => e.Date).HasColumnName("date").IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            entity.Property(e => e.MaxEventsOverride).HasColumnName("max_events_override");
            entity.Property(e => e.Note).HasColumnName("note").HasMaxLength(300);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.VendorAccountId, e.Date }, "ux_vendor_availability_overrides_account_date").IsUnique();

            entity.HasOne(e => e.VendorAccount)
                .WithMany()
                .HasForeignKey(e => e.VendorAccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VenueVendor>(entity =>
        {
            entity.ToTable("venue_vendors");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.VendorAccountId).HasColumnName("vendor_account_id").IsRequired();
            entity.Property(e => e.PrimaryCategory).HasColumnName("primary_category").HasMaxLength(40).IsRequired();
            entity.Property(e => e.ApprovalStatus).HasColumnName("approval_status").HasMaxLength(30).IsRequired();
            entity.Property(e => e.DisplayNameOverride).HasColumnName("display_name_override").HasMaxLength(200);
            entity.Property(e => e.DescriptionOverride).HasColumnName("description_override").HasMaxLength(2000);
            var photoUrlsProp = entity.Property(e => e.PhotoUrlsJson).HasColumnName("photo_urls_json").IsRequired();
            if (isNpgsql)
            {
                photoUrlsProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.LoadInNotes).HasColumnName("load_in_notes").HasMaxLength(1000);
            entity.Property(e => e.ManagedByVenue).HasColumnName("managed_by_venue").HasDefaultValue(false);
            entity.Property(e => e.IsVisibleOnStorefront).HasColumnName("is_visible_on_storefront").HasDefaultValue(false);
            entity.Property(e => e.ApprovedAtUtc).HasColumnName("approved_at_utc");
            entity.Property(e => e.ApprovedByUserId).HasColumnName("approved_by_user_id");
            entity.Property(e => e.SuspendedOrRemovedAtUtc).HasColumnName("suspended_or_removed_at_utc");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.VendorAccountId }, "ux_venue_vendors_tenant_account").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.ApprovalStatus, e.IsVisibleOnStorefront }, "ix_venue_vendors_tenant_status_visible");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.VendorAccount)
                .WithMany(a => a.VenueVendors)
                .HasForeignKey(e => e.VendorAccountId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VendorInvite>(entity =>
        {
            entity.ToTable("vendor_invites");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.VenueVendorId).HasColumnName("venue_vendor_id").IsRequired();
            entity.Property(e => e.InviteeName).HasColumnName("invitee_name").HasMaxLength(200).IsRequired();
            entity.Property(e => e.Category).HasColumnName("category").HasMaxLength(40).IsRequired();
            entity.Property(e => e.InviteeEmail).HasColumnName("invitee_email").HasMaxLength(254).IsRequired();
            entity.Property(e => e.TokenHash).HasColumnName("token_hash").HasMaxLength(128).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).IsRequired();
            entity.Property(e => e.ExpiresAtUtc).HasColumnName("expires_at_utc").IsRequired();
            entity.Property(e => e.AcceptedAtUtc).HasColumnName("accepted_at_utc");
            entity.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => e.TokenHash, "ux_vendor_invites_token_hash").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.VenueVendorId, e.Status }, "ix_vendor_invites_tenant_vendor_status");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.VenueVendor)
                .WithMany()
                .HasForeignKey(e => e.VenueVendorId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VendorOffering>(entity =>
        {
            entity.ToTable("vendor_offerings");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.VenueVendorId).HasColumnName("venue_vendor_id").IsRequired();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            entity.Property(e => e.Description).HasColumnName("description").HasMaxLength(2000).IsRequired();
            entity.Property(e => e.Category).HasColumnName("category").HasMaxLength(40).IsRequired();
            entity.Property(e => e.PricingModel).HasColumnName("pricing_model").HasMaxLength(20).IsRequired();
            entity.Property(e => e.UnitPriceCents).HasColumnName("unit_price_cents").IsRequired();
            entity.Property(e => e.MinimumGuestCount).HasColumnName("minimum_guest_count");
            entity.Property(e => e.MinimumChargeCents).HasColumnName("minimum_charge_cents");
            entity.Property(e => e.MaxQuantity).HasColumnName("max_quantity");
            entity.Property(e => e.LeadTimeDays).HasColumnName("lead_time_days").HasDefaultValue(0);
            entity.Property(e => e.FinalCountDeadlineDaysBeforeEvent).HasColumnName("final_count_deadline_days_before_event");
            entity.Property(e => e.CapacityNote).HasColumnName("capacity_note").HasMaxLength(300);
            entity.Property(e => e.IsVisibleOnStorefront).HasColumnName("is_visible_on_storefront").HasDefaultValue(false);
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.VenueVendorId, e.IsActive, e.IsVisibleOnStorefront }, "ix_vendor_offerings_tenant_vendor_visible");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.VenueVendor)
                .WithMany(v => v.Offerings)
                .HasForeignKey(e => e.VenueVendorId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReservationVendorLeg>(entity =>
        {
            entity.ToTable("reservation_vendor_legs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.ReservationId).HasColumnName("reservation_id").IsRequired();
            entity.Property(e => e.VenueVendorId).HasColumnName("venue_vendor_id").IsRequired();
            entity.Property(e => e.VendorOfferingId).HasColumnName("vendor_offering_id");
            entity.Property(e => e.OfferingNameSnapshot).HasColumnName("offering_name_snapshot").HasMaxLength(200).IsRequired();
            entity.Property(e => e.VendorNameSnapshot).HasColumnName("vendor_name_snapshot").HasMaxLength(200).IsRequired();
            entity.Property(e => e.CategorySnapshot).HasColumnName("category_snapshot").HasMaxLength(40).IsRequired();
            entity.Property(e => e.PricingModelSnapshot).HasColumnName("pricing_model_snapshot").HasMaxLength(20).IsRequired();
            entity.Property(e => e.UnitPriceCentsSnapshot).HasColumnName("unit_price_cents_snapshot").IsRequired();
            entity.Property(e => e.Quantity).HasColumnName("quantity").HasDefaultValue(1);
            entity.Property(e => e.GuestCountSnapshot).HasColumnName("guest_count_snapshot");
            entity.Property(e => e.DurationHoursSnapshot).HasColumnName("duration_hours_snapshot").HasPrecision(5, 2);
            entity.Property(e => e.MinimumGuestCountSnapshot).HasColumnName("minimum_guest_count_snapshot");
            entity.Property(e => e.MinimumChargeCentsSnapshot).HasColumnName("minimum_charge_cents_snapshot");
            entity.Property(e => e.SubtotalCents).HasColumnName("subtotal_cents").IsRequired();
            entity.Property(e => e.RefundedCents).HasColumnName("refunded_cents").HasDefaultValue(0);
            entity.Property(e => e.LegStatus).HasColumnName("leg_status").HasMaxLength(40).IsRequired();
            entity.Property(e => e.DecisionReason).HasColumnName("decision_reason").HasMaxLength(500);
            entity.Property(e => e.ResponseTokenHash).HasColumnName("response_token_hash").HasMaxLength(128);
            entity.Property(e => e.HoldExpiresAtUtc).HasColumnName("hold_expires_at_utc").IsRequired();
            entity.Property(e => e.RespondedAtUtc).HasColumnName("responded_at_utc");
            entity.Property(e => e.RespondedByUserId).HasColumnName("responded_by_user_id");
            entity.Property(e => e.AssignedRosterPersonId).HasColumnName("assigned_roster_person_id");
            entity.Property(e => e.FinalCountDeadlineDate).HasColumnName("final_count_deadline_date");
            entity.Property(e => e.ReplacedByLegId).HasColumnName("replaced_by_leg_id");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.ReservationId }, "ix_reservation_vendor_legs_tenant_reservation");
            entity.HasIndex(e => new { e.TenantId, e.VenueVendorId, e.LegStatus }, "ix_reservation_vendor_legs_tenant_vendor_status");
            entity.HasIndex(e => new { e.TenantId, e.LegStatus, e.HoldExpiresAtUtc }, "ix_reservation_vendor_legs_tenant_status_expiry");
            entity.HasIndex(e => e.ResponseTokenHash, "ux_reservation_vendor_legs_response_token")
                .IsUnique()
                .HasFilter("response_token_hash IS NOT NULL");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Reservation)
                .WithMany(r => r.VendorLegs)
                .HasForeignKey(e => e.ReservationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.VenueVendor)
                .WithMany()
                .HasForeignKey(e => e.VenueVendorId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.VendorOffering)
                .WithMany()
                .HasForeignKey(e => e.VendorOfferingId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.AssignedRosterPerson)
                .WithMany()
                .HasForeignKey(e => e.AssignedRosterPersonId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<VenueRequirementRule>(entity =>
        {
            entity.ToTable("venue_requirement_rules");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.Description).HasColumnName("description").HasMaxLength(1000);
            entity.Property(e => e.TriggerType).HasColumnName("trigger_type").HasMaxLength(40).IsRequired();
            entity.Property(e => e.TriggerCategory).HasColumnName("trigger_category").HasMaxLength(40);
            entity.Property(e => e.TriggerGuestCountThreshold).HasColumnName("trigger_guest_count_threshold");
            entity.Property(e => e.RequirementType).HasColumnName("requirement_type").HasMaxLength(40).IsRequired();
            entity.Property(e => e.RequiredCategory).HasColumnName("required_category").HasMaxLength(40);
            entity.Property(e => e.RequiredDocumentType).HasColumnName("required_document_type").HasMaxLength(60);
            entity.Property(e => e.AttestationText).HasColumnName("attestation_text").HasMaxLength(500);
            entity.Property(e => e.Severity).HasColumnName("severity").HasMaxLength(20).IsRequired();
            entity.Property(e => e.DeadlineDaysBeforeEvent).HasColumnName("deadline_days_before_event");
            entity.Property(e => e.QuantityPerGuests).HasColumnName("quantity_per_guests");
            entity.Property(e => e.MinimumQuantity).HasColumnName("minimum_quantity").HasDefaultValue(1);
            entity.Property(e => e.RuleVersion).HasColumnName("rule_version").HasDefaultValue(1);
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.IsSeedTemplate).HasColumnName("is_seed_template").HasDefaultValue(false);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.IsActive }, "ix_venue_requirement_rules_tenant_active");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReservationRequirementWaiver>(entity =>
        {
            entity.ToTable("reservation_requirement_waivers");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.ReservationId).HasColumnName("reservation_id").IsRequired();
            entity.Property(e => e.RuleId).HasColumnName("rule_id").IsRequired();
            entity.Property(e => e.WaivedByUserId).HasColumnName("waived_by_user_id").IsRequired();
            entity.Property(e => e.WaivedByName).HasColumnName("waived_by_name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.Reason).HasColumnName("reason").HasMaxLength(1000).IsRequired();
            entity.Property(e => e.WaivedAtUtc).HasColumnName("waived_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.ReservationId, e.RuleId }, "ix_reservation_requirement_waivers_tenant_res_rule");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Reservation)
                .WithMany(r => r.RequirementWaivers)
                .HasForeignKey(e => e.ReservationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Rule)
                .WithMany()
                .HasForeignKey(e => e.RuleId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VendorRosterPerson>(entity =>
        {
            entity.ToTable("vendor_roster_people");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.VenueVendorId).HasColumnName("venue_vendor_id").IsRequired();
            entity.Property(e => e.FullName).HasColumnName("full_name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.RoleOrLicenseType).HasColumnName("role_or_license_type").HasMaxLength(60).IsRequired();
            entity.Property(e => e.LicenseNumber).HasColumnName("license_number").HasMaxLength(100);
            entity.Property(e => e.LicenseExpiresOn).HasColumnName("license_expires_on");
            entity.Property(e => e.VerificationStatus).HasColumnName("verification_status").HasMaxLength(20).IsRequired();
            entity.Property(e => e.VerifiedByUserId).HasColumnName("verified_by_user_id");
            entity.Property(e => e.VerifiedAtUtc).HasColumnName("verified_at_utc");
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.VenueVendorId, e.IsActive }, "ix_vendor_roster_people_tenant_vendor_active");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.VenueVendor)
                .WithMany(v => v.RosterPeople)
                .HasForeignKey(e => e.VenueVendorId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VendorDocument>(entity =>
        {
            entity.ToTable("vendor_documents");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.VenueVendorId).HasColumnName("venue_vendor_id").IsRequired();
            entity.Property(e => e.VendorRosterPersonId).HasColumnName("vendor_roster_person_id");
            entity.Property(e => e.DocumentType).HasColumnName("document_type").HasMaxLength(60).IsRequired();
            entity.Property(e => e.CustomTypeLabel).HasColumnName("custom_type_label").HasMaxLength(120);
            entity.Property(e => e.CredentialScope).HasColumnName("credential_scope").HasMaxLength(30).IsRequired();
            entity.Property(e => e.OriginalFileName).HasColumnName("original_file_name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.ContentType).HasColumnName("content_type").HasMaxLength(100).IsRequired();
            entity.Property(e => e.StorageKey).HasColumnName("storage_key").HasMaxLength(500).IsRequired();
            entity.Property(e => e.ExpiresOn).HasColumnName("expires_on");
            entity.Property(e => e.VerificationStatus).HasColumnName("verification_status").HasMaxLength(20).IsRequired();
            var checklistProp = entity.Property(e => e.VerificationChecklistJson).HasColumnName("verification_checklist_json").IsRequired();
            if (isNpgsql)
            {
                checklistProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.RejectionReason).HasColumnName("rejection_reason").HasMaxLength(500);
            entity.Property(e => e.UploadedByUserId).HasColumnName("uploaded_by_user_id");
            entity.Property(e => e.UploadedAtUtc).HasColumnName("uploaded_at_utc").IsRequired();
            entity.Property(e => e.VerifiedByUserId).HasColumnName("verified_by_user_id");
            entity.Property(e => e.VerifiedAtUtc).HasColumnName("verified_at_utc");
            entity.Property(e => e.LastReminderSentAtUtc).HasColumnName("last_reminder_sent_at_utc");
            entity.Property(e => e.LastReminderDaysThreshold).HasColumnName("last_reminder_days_threshold");

            entity.HasIndex(e => new { e.TenantId, e.VenueVendorId, e.DocumentType, e.VerificationStatus }, "ix_vendor_documents_tenant_vendor_type_status");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.VenueVendor)
                .WithMany(v => v.Documents)
                .HasForeignKey(e => e.VenueVendorId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.VendorRosterPerson)
                .WithMany(p => p.Documents)
                .HasForeignKey(e => e.VendorRosterPersonId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<SettlementLedgerEntry>(entity =>
        {
            entity.ToTable("settlement_ledger_entries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.ReservationId).HasColumnName("reservation_id").IsRequired();
            entity.Property(e => e.VenueVendorId).HasColumnName("venue_vendor_id").IsRequired();
            entity.Property(e => e.ReservationVendorLegId).HasColumnName("reservation_vendor_leg_id");
            entity.Property(e => e.EntryType).HasColumnName("entry_type").HasMaxLength(40).IsRequired();
            entity.Property(e => e.AmountCents).HasColumnName("amount_cents").IsRequired();
            entity.Property(e => e.Description).HasColumnName("description").HasMaxLength(500).IsRequired();
            entity.Property(e => e.IsPaid).HasColumnName("is_paid").HasDefaultValue(false);
            entity.Property(e => e.PaidAtUtc).HasColumnName("paid_at_utc");
            entity.Property(e => e.MarkedPaidByUserId).HasColumnName("marked_paid_by_user_id");
            entity.Property(e => e.PaymentReference).HasColumnName("payment_reference").HasMaxLength(200);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.ReservationId, e.VenueVendorId }, "ix_settlement_ledger_tenant_res_vendor");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Reservation)
                .WithMany()
                .HasForeignKey(e => e.ReservationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.VenueVendor)
                .WithMany()
                .HasForeignKey(e => e.VenueVendorId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(e => e.ReservationVendorLeg)
                .WithMany()
                .HasForeignKey(e => e.ReservationVendorLegId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<SiteVersionSnapshot>(entity =>
        {
            entity.ToTable("site_version_snapshots");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.VersionNumber).HasColumnName("version_number").IsRequired();
            entity.Property(e => e.Label).HasColumnName("label").HasMaxLength(200).IsRequired();
            var snapshotProp = entity.Property(e => e.SnapshotJson).HasColumnName("snapshot_json").IsRequired();
            if (isNpgsql)
            {
                snapshotProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id");
            entity.Property(e => e.CreatedByName).HasColumnName("created_by_name").HasMaxLength(150);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.VersionNumber }, "ux_site_version_snapshots_tenant_version").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.CreatedAtUtc }, "ix_site_version_snapshots_tenant_created");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SavedPackageModel>(entity =>
        {
            entity.ToTable("saved_package_models");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.CustomerUserId).HasColumnName("customer_user_id").IsRequired();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.EventDate).HasColumnName("event_date");
            entity.Property(e => e.EventType).HasColumnName("event_type").HasMaxLength(80);
            entity.Property(e => e.GuestCount).HasColumnName("guest_count").HasDefaultValue(100);
            entity.Property(e => e.EventDurationHours).HasColumnName("event_duration_hours").HasPrecision(5, 2).HasDefaultValue(5m);
            entity.Property(e => e.IncludesAlcoholService).HasColumnName("includes_alcohol_service").HasDefaultValue(false);
            entity.Property(e => e.SpaceId).HasColumnName("space_id");
            entity.Property(e => e.SpaceName).HasColumnName("space_name").HasMaxLength(150);
            entity.Property(e => e.PackageId).HasColumnName("package_id");
            entity.Property(e => e.PackageName).HasColumnName("package_name").HasMaxLength(150);
            entity.Property(e => e.PackagePriceCents).HasColumnName("package_price_cents").HasDefaultValue(0);
            var addOnsProp = entity.Property(e => e.SelectedAddOnsJson).HasColumnName("selected_add_ons_json").IsRequired();
            if (isNpgsql)
            {
                addOnsProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.AddOnsTotalCents).HasColumnName("add_ons_total_cents").HasDefaultValue(0);
            entity.Property(e => e.EstimatedTotalCents).HasColumnName("estimated_total_cents").HasDefaultValue(0);
            entity.Property(e => e.Notes).HasColumnName("notes").HasMaxLength(1000);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.CustomerUserId, e.UpdatedAtUtc }, "ix_saved_package_models_tenant_customer_updated");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.CustomerUser)
                .WithMany()
                .HasForeignKey(e => e.CustomerUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SetupStepDefinition>(entity =>
        {
            entity.ToTable("setup_step_definitions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.StepKey).HasColumnName("step_key").HasMaxLength(64).IsRequired();
            entity.Property(e => e.TitleKey).HasColumnName("title_key").HasMaxLength(120).IsRequired();
            entity.Property(e => e.DescriptionKey).HasColumnName("description_key").HasMaxLength(120).IsRequired();
            entity.Property(e => e.EstimatedMinutes).HasColumnName("estimated_minutes").HasDefaultValue(5);
            entity.Property(e => e.Classification).HasColumnName("classification").HasMaxLength(24).IsRequired();
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.DependencyFeature).HasColumnName("dependency_feature").HasMaxLength(32).IsRequired();
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => e.StepKey, "ux_setup_step_definitions_step_key").IsUnique();
            entity.HasIndex(e => new { e.IsActive, e.SortOrder }, "ix_setup_step_definitions_active_sort");
        });

        builder.Entity<VenueSetupProgress>(entity =>
        {
            entity.ToTable("venue_setup_progress");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.State).HasColumnName("state").HasMaxLength(32).IsRequired();
            entity.Property(e => e.ProgressPercent).HasColumnName("progress_percent").HasDefaultValue(0);
            entity.Property(e => e.HasActiveDoneForYou).HasColumnName("has_active_done_for_you").HasDefaultValue(false);
            entity.Property(e => e.GateModeApplied).HasColumnName("gate_mode_applied").HasMaxLength(40);
            entity.Property(e => e.StartedAtUtc).HasColumnName("started_at_utc");
            entity.Property(e => e.LastActivityAtUtc).HasColumnName("last_activity_at_utc");
            entity.Property(e => e.GoLiveAtUtc).HasColumnName("go_live_at_utc");
            entity.Property(e => e.RemindersSentCount).HasColumnName("reminders_sent_count").HasDefaultValue(0);
            entity.Property(e => e.LastReminderSentAtUtc).HasColumnName("last_reminder_sent_at_utc");
            entity.Property(e => e.RemindersOptedOut).HasColumnName("reminders_opted_out").HasDefaultValue(false);
            entity.Property(e => e.ContractDeferred).HasColumnName("contract_deferred").HasDefaultValue(false);
            entity.Property(e => e.ContractDeferredAtUtc).HasColumnName("contract_deferred_at_utc");
            entity.Property(e => e.ContractDeferredByUserId).HasColumnName("contract_deferred_by_user_id");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => e.TenantId, "ux_venue_setup_progress_tenant").IsUnique();
            entity.HasIndex(e => new { e.State, e.LastActivityAtUtc }, "ix_venue_setup_progress_state_activity");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VenueSetupStepState>(entity =>
        {
            entity.ToTable("venue_setup_step_states");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.StepKey).HasColumnName("step_key").HasMaxLength(64).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
            entity.Property(e => e.CompletionSource).HasColumnName("completion_source").HasMaxLength(32);
            entity.Property(e => e.CompletedAtUtc).HasColumnName("completed_at_utc");
            entity.Property(e => e.CompletedByUserId).HasColumnName("completed_by_user_id");
            entity.Property(e => e.CompletedByRole).HasColumnName("completed_by_role").HasMaxLength(32);
            entity.Property(e => e.AttestationNote).HasColumnName("attestation_note").HasMaxLength(500);
            entity.Property(e => e.BlockedReason).HasColumnName("blocked_reason").HasMaxLength(500);
            entity.Property(e => e.FirstOpenedAtUtc).HasColumnName("first_opened_at_utc");
            entity.Property(e => e.VisitCount).HasColumnName("visit_count").HasDefaultValue(0);
            entity.Property(e => e.ActiveMinutes).HasColumnName("active_minutes").HasDefaultValue(0);
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.StepKey }, "ux_venue_setup_step_states_tenant_step").IsUnique();

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VenueAddOn>(entity =>
        {
            entity.ToTable("venue_add_ons");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
            entity.Property(e => e.Description).HasColumnName("description").HasMaxLength(1000).IsRequired();
            entity.Property(e => e.PricingModel).HasColumnName("pricing_model").HasMaxLength(20).IsRequired();
            entity.Property(e => e.UnitPriceCents).HasColumnName("unit_price_cents").HasDefaultValue(0);
            entity.Property(e => e.IsSample).HasColumnName("is_sample").HasDefaultValue(false);
            entity.Property(e => e.IsDraft).HasColumnName("is_draft").HasDefaultValue(false);
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.IsActive, e.SortOrder }, "ix_venue_add_ons_tenant_active_sort");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ContractTemplate>(entity =>
        {
            entity.ToTable("contract_templates");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.VersionNumber).HasColumnName("version_number").IsRequired();
            entity.Property(e => e.FileName).HasColumnName("file_name").HasMaxLength(255).IsRequired();
            entity.Property(e => e.ContentType).HasColumnName("content_type").HasMaxLength(100).IsRequired();
            entity.Property(e => e.StorageProvider).HasColumnName("storage_provider").HasMaxLength(30).IsRequired();
            entity.Property(e => e.StorageKey).HasColumnName("storage_key").HasMaxLength(500).IsRequired();
            entity.Property(e => e.FileSizeBytes).HasColumnName("file_size_bytes").IsRequired();
            entity.Property(e => e.UploadedByUserId).HasColumnName("uploaded_by_user_id");
            entity.Property(e => e.UploadedAtUtc).HasColumnName("uploaded_at_utc").IsRequired();
            entity.Property(e => e.SupersededByTemplateId).HasColumnName("superseded_by_template_id");
            entity.Property(e => e.IsCurrent).HasColumnName("is_current").HasDefaultValue(true);

            entity.HasIndex(e => new { e.TenantId, e.VersionNumber }, "ux_contract_templates_tenant_version").IsUnique();

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VenueStripeConnection>(entity =>
        {
            entity.ToTable("venue_stripe_connections");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.StripeAccountId).HasColumnName("stripe_account_id").HasMaxLength(100);
            entity.Property(e => e.State).HasColumnName("state").HasMaxLength(32).IsRequired();
            entity.Property(e => e.ChargesEnabled).HasColumnName("charges_enabled").HasDefaultValue(false);
            entity.Property(e => e.PayoutsEnabled).HasColumnName("payouts_enabled").HasDefaultValue(false);
            entity.Property(e => e.DetailsSubmitted).HasColumnName("details_submitted").HasDefaultValue(false);
            var reqDueProp = entity.Property(e => e.RequirementsDueJson).HasColumnName("requirements_due_json").IsRequired();
            if (isNpgsql)
            {
                reqDueProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.IsLiveMode).HasColumnName("is_live_mode").HasDefaultValue(false);
            entity.Property(e => e.ConnectedByUserId).HasColumnName("connected_by_user_id");
            entity.Property(e => e.ConnectedAtUtc).HasColumnName("connected_at_utc");
            entity.Property(e => e.DisconnectedByUserId).HasColumnName("disconnected_by_user_id");
            entity.Property(e => e.DisconnectedAtUtc).HasColumnName("disconnected_at_utc");
            entity.Property(e => e.LastRefreshedAtUtc).HasColumnName("last_refreshed_at_utc");
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => e.TenantId, "ux_venue_stripe_connections_tenant").IsUnique();
            entity.HasIndex(e => e.StripeAccountId, "ux_venue_stripe_connections_account")
                .IsUnique()
                .HasFilter("stripe_account_id IS NOT NULL");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<DoneForYouRequest>(entity =>
        {
            entity.ToTable("done_for_you_requests");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.RequestedByUserId).HasColumnName("requested_by_user_id");
            entity.Property(e => e.RequestedAtUtc).HasColumnName("requested_at_utc").IsRequired();
            entity.Property(e => e.Scope).HasColumnName("scope").HasMaxLength(32).IsRequired();
            var stepKeysProp = entity.Property(e => e.StepKeysJson).HasColumnName("step_keys_json").IsRequired();
            if (isNpgsql)
            {
                stepKeysProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.ContactPreference).HasColumnName("contact_preference").HasMaxLength(24).IsRequired();
            entity.Property(e => e.ContactValue).HasColumnName("contact_value").HasMaxLength(254).IsRequired();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
            entity.Property(e => e.QuoteAmountCents).HasColumnName("quote_amount_cents");
            entity.Property(e => e.QuoteNote).HasColumnName("quote_note").HasMaxLength(1000);
            entity.Property(e => e.PlatformNotes).HasColumnName("platform_notes").HasMaxLength(2000);
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.Status, e.RequestedAtUtc }, "ix_done_for_you_requests_tenant_status");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<OnboardingTimeEntry>(entity =>
        {
            entity.ToTable("onboarding_time_entries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.ActorType).HasColumnName("actor_type").HasMaxLength(24).IsRequired();
            entity.Property(e => e.ActorUserId).HasColumnName("actor_user_id");
            entity.Property(e => e.StepKey).HasColumnName("step_key").HasMaxLength(64);
            entity.Property(e => e.StartedAtUtc).HasColumnName("started_at_utc").IsRequired();
            entity.Property(e => e.EndedAtUtc).HasColumnName("ended_at_utc");
            entity.Property(e => e.ActiveMinutes).HasColumnName("active_minutes").HasDefaultValue(0);
            entity.Property(e => e.Source).HasColumnName("source").HasMaxLength(24).IsRequired();
            entity.Property(e => e.IsDoneForYou).HasColumnName("is_done_for_you").HasDefaultValue(false);
            entity.Property(e => e.Note).HasColumnName("note").HasMaxLength(500);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.ActorType, e.StartedAtUtc }, "ix_onboarding_time_entries_tenant_actor");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SupportTouch>(entity =>
        {
            entity.ToTable("support_touches");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.OccurredAtUtc).HasColumnName("occurred_at_utc").IsRequired();
            entity.Property(e => e.Channel).HasColumnName("channel").HasMaxLength(24).IsRequired();
            entity.Property(e => e.StepKey).HasColumnName("step_key").HasMaxLength(64);
            entity.Property(e => e.Topic).HasColumnName("topic").HasMaxLength(200).IsRequired();
            entity.Property(e => e.Minutes).HasColumnName("minutes").HasDefaultValue(0);
            entity.Property(e => e.InitiatedBy).HasColumnName("initiated_by").HasMaxLength(24).IsRequired();
            entity.Property(e => e.IsResolved).HasColumnName("is_resolved").HasDefaultValue(false);
            entity.Property(e => e.Note).HasColumnName("note").HasMaxLength(1000);
            entity.Property(e => e.LoggedByUserId).HasColumnName("logged_by_user_id");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.OccurredAtUtc }, "ix_support_touches_tenant_occurred");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<GoLiveReview>(entity =>
        {
            entity.ToTable("go_live_reviews");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.RequestedByUserId).HasColumnName("requested_by_user_id");
            entity.Property(e => e.RequestedAtUtc).HasColumnName("requested_at_utc").IsRequired();
            entity.Property(e => e.Decision).HasColumnName("decision").HasMaxLength(32).IsRequired();
            entity.Property(e => e.DecidedByUserId).HasColumnName("decided_by_user_id");
            entity.Property(e => e.DecidedAtUtc).HasColumnName("decided_at_utc");
            entity.Property(e => e.Note).HasColumnName("note").HasMaxLength(2000);
            entity.Property(e => e.GateModeApplied).HasColumnName("gate_mode_applied").HasMaxLength(40).IsRequired();
            var snapshotJsonProp = entity.Property(e => e.ChecklistSnapshotJson).HasColumnName("checklist_snapshot_json").IsRequired();
            if (isNpgsql)
            {
                snapshotJsonProp.HasColumnType("jsonb");
            }

            entity.HasIndex(e => new { e.TenantId, e.RequestedAtUtc }, "ix_go_live_reviews_tenant_requested");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<SetupAuditEntry>(entity =>
        {
            entity.ToTable("setup_audit_entries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.ActorUserId).HasColumnName("actor_user_id");
            entity.Property(e => e.ActorRole).HasColumnName("actor_role").HasMaxLength(32).IsRequired();
            entity.Property(e => e.IsAdminAssist).HasColumnName("is_admin_assist").HasDefaultValue(false);
            entity.Property(e => e.Action).HasColumnName("action").HasMaxLength(80).IsRequired();
            entity.Property(e => e.TargetType).HasColumnName("target_type").HasMaxLength(60).IsRequired();
            entity.Property(e => e.TargetKey).HasColumnName("target_key").HasMaxLength(120);
            entity.Property(e => e.Summary).HasColumnName("summary").HasMaxLength(500).IsRequired();
            var metadataProp = entity.Property(e => e.MetadataJson).HasColumnName("metadata_json").IsRequired();
            if (isNpgsql)
            {
                metadataProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.CreatedAtUtc }, "ix_setup_audit_entries_tenant_created");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VenueReviewSettings>(entity =>
        {
            entity.ToTable("venue_review_settings");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.Enabled).HasColumnName("enabled").HasDefaultValue(false);
            entity.Property(e => e.RequestDelayDays).HasColumnName("request_delay_days").HasDefaultValue(2);
            entity.Property(e => e.ReminderEnabled).HasColumnName("reminder_enabled").HasDefaultValue(true);
            entity.Property(e => e.ReminderDelayDays).HasColumnName("reminder_delay_days").HasDefaultValue(7);
            entity.Property(e => e.TokenExpiryDays).HasColumnName("token_expiry_days").HasDefaultValue(30);
            entity.Property(e => e.AutoPublish).HasColumnName("auto_publish").HasDefaultValue(false);
            entity.Property(e => e.PhotosAllowed).HasColumnName("photos_allowed").HasDefaultValue(false);
            entity.Property(e => e.HideWhenEmpty).HasColumnName("hide_when_empty").HasDefaultValue(true);
            entity.Property(e => e.ShowAggregateRating).HasColumnName("show_aggregate_rating").HasDefaultValue(true);
            entity.Property(e => e.ShowRatingDistribution).HasColumnName("show_rating_distribution").HasDefaultValue(true);
            entity.Property(e => e.UpdatedByUserId).HasColumnName("updated_by_user_id");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => e.TenantId, "ux_venue_review_settings_tenant").IsUnique();

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReviewRequest>(entity =>
        {
            entity.ToTable("review_requests");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.SubjectType).HasColumnName("subject_type").HasMaxLength(32).HasDefaultValue("Venue").IsRequired();
            entity.Property(e => e.SubjectId).HasColumnName("subject_id").IsRequired();
            entity.Property(e => e.ReservationId).HasColumnName("reservation_id").IsRequired();
            entity.Property(e => e.CustomerEmailSnapshot).HasColumnName("customer_email_snapshot").HasMaxLength(256).IsRequired();
            entity.Property(e => e.CustomerEmailHash).HasColumnName("customer_email_hash").HasMaxLength(64).IsRequired();
            entity.Property(e => e.Locale).HasColumnName("locale").HasMaxLength(20).HasDefaultValue("en-US").IsRequired();
            entity.Property(e => e.TokenHash).HasColumnName("token_hash").HasMaxLength(64);
            entity.Property(e => e.ReminderTokenHash).HasColumnName("reminder_token_hash").HasMaxLength(64);
            entity.Property(e => e.OptOutTokenHash).HasColumnName("opt_out_token_hash").HasMaxLength(64);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
            entity.Property(e => e.SkipReason).HasColumnName("skip_reason").HasMaxLength(64);
            entity.Property(e => e.FailureReason).HasColumnName("failure_reason").HasMaxLength(500);
            entity.Property(e => e.IsManualSend).HasColumnName("is_manual_send").HasDefaultValue(false);
            entity.Property(e => e.SentAtUtc).HasColumnName("sent_at_utc");
            entity.Property(e => e.ReminderSentAtUtc).HasColumnName("reminder_sent_at_utc");
            entity.Property(e => e.ExpiresAtUtc).HasColumnName("expires_at_utc");
            entity.Property(e => e.SubmittedAtUtc).HasColumnName("submitted_at_utc");
            entity.Property(e => e.RevokedAtUtc).HasColumnName("revoked_at_utc");
            entity.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.ReservationId }, "ux_review_requests_tenant_live_reservation")
                .IsUnique()
                .HasFilter("status IN ('Created', 'Sent', 'Reminded')");
            entity.HasIndex(e => e.TokenHash, "ux_review_requests_token_hash")
                .IsUnique()
                .HasFilter("token_hash IS NOT NULL");
            entity.HasIndex(e => e.ReminderTokenHash, "ux_review_requests_reminder_token_hash")
                .IsUnique()
                .HasFilter("reminder_token_hash IS NOT NULL");
            entity.HasIndex(e => e.OptOutTokenHash, "ux_review_requests_opt_out_token_hash")
                .IsUnique()
                .HasFilter("opt_out_token_hash IS NOT NULL");
            entity.HasIndex(e => new { e.TenantId, e.Status, e.ExpiresAtUtc }, "ix_review_requests_tenant_status");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Reservation)
                .WithMany()
                .HasForeignKey(e => e.ReservationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Review>(entity =>
        {
            entity.ToTable("reviews");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.SubjectType).HasColumnName("subject_type").HasMaxLength(32).HasDefaultValue("Venue").IsRequired();
            entity.Property(e => e.SubjectId).HasColumnName("subject_id").IsRequired();
            entity.Property(e => e.ReservationId).HasColumnName("reservation_id");
            entity.Property(e => e.ReviewRequestId).HasColumnName("review_request_id");
            entity.Property(e => e.Source).HasColumnName("source").HasMaxLength(32).IsRequired();
            entity.Property(e => e.ManualSourceLabel).HasColumnName("manual_source_label").HasMaxLength(40);
            entity.Property(e => e.ManualPermissionAttested).HasColumnName("manual_permission_attested").HasDefaultValue(false);
            entity.Property(e => e.Rating).HasColumnName("rating");
            entity.Property(e => e.ReviewText).HasColumnName("review_text").HasMaxLength(4000).IsRequired();
            entity.Property(e => e.AuthorDisplayName).HasColumnName("author_display_name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.AuthorDisplayMode).HasColumnName("author_display_mode").HasMaxLength(32).IsRequired();
            entity.Property(e => e.AuthorLocale).HasColumnName("author_locale").HasMaxLength(20);
            entity.Property(e => e.EventDate).HasColumnName("event_date");
            entity.Property(e => e.PackageNameSnapshot).HasColumnName("package_name_snapshot").HasMaxLength(200);
            entity.Property(e => e.SpaceLabelSnapshot).HasColumnName("space_label_snapshot").HasMaxLength(200);
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
            entity.Property(e => e.IsFeatured).HasColumnName("is_featured").HasDefaultValue(false);
            entity.Property(e => e.IsSpamFlagged).HasColumnName("is_spam_flagged").HasDefaultValue(false);
            entity.Property(e => e.SpamSignalSummary).HasColumnName("spam_signal_summary").HasMaxLength(500);
            entity.Property(e => e.InternalRejectionReason).HasColumnName("internal_rejection_reason").HasMaxLength(64);
            entity.Property(e => e.InternalRejectionNote).HasColumnName("internal_rejection_note").HasMaxLength(1000);
            entity.Property(e => e.ConsentedAtUtc).HasColumnName("consented_at_utc");
            entity.Property(e => e.SubmittedAtUtc).HasColumnName("submitted_at_utc").IsRequired();
            entity.Property(e => e.ModeratedByUserId).HasColumnName("moderated_by_user_id");
            entity.Property(e => e.ModeratedAtUtc).HasColumnName("moderated_at_utc");
            entity.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.ReservationId }, "ux_reviews_tenant_reservation")
                .IsUnique()
                .HasFilter("reservation_id IS NOT NULL AND status <> 'Withdrawn'");
            entity.HasIndex(e => new { e.TenantId, e.Status, e.IsFeatured, e.SubmittedAtUtc }, "ix_reviews_tenant_status_featured");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Reservation)
                .WithMany()
                .HasForeignKey(e => e.ReservationId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<ReviewPhoto>(entity =>
        {
            entity.ToTable("review_photos");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.ReviewId).HasColumnName("review_id").IsRequired();
            entity.Property(e => e.StorageProvider).HasColumnName("storage_provider").HasMaxLength(32).IsRequired();
            entity.Property(e => e.StorageKey).HasColumnName("storage_key").HasMaxLength(500).IsRequired();
            entity.Property(e => e.ThumbnailStorageKey).HasColumnName("thumbnail_storage_key").HasMaxLength(500);
            entity.Property(e => e.PublicUrl).HasColumnName("public_url").HasMaxLength(1000).IsRequired();
            entity.Property(e => e.ThumbnailUrl).HasColumnName("thumbnail_url").HasMaxLength(1000);
            entity.Property(e => e.ContentType).HasColumnName("content_type").HasMaxLength(64).IsRequired();
            entity.Property(e => e.FileSizeBytes).HasColumnName("file_size_bytes").IsRequired();
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.ExifStripped).HasColumnName("exif_stripped").HasDefaultValue(false);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.ReviewId, e.SortOrder }, "ix_review_photos_review_sort");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Review)
                .WithMany(r => r.Photos)
                .HasForeignKey(e => e.ReviewId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReviewOptOut>(entity =>
        {
            entity.ToTable("review_opt_outs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.EmailHash).HasColumnName("email_hash").HasMaxLength(64).IsRequired();
            entity.Property(e => e.Source).HasColumnName("source").HasMaxLength(32).IsRequired();
            entity.Property(e => e.OptedOutAtUtc).HasColumnName("opted_out_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.EmailHash }, "ux_review_opt_outs_tenant_email_hash").IsUnique();

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReviewAuditEntry>(entity =>
        {
            entity.ToTable("review_audit_entries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.ReviewId).HasColumnName("review_id");
            entity.Property(e => e.ReviewRequestId).HasColumnName("review_request_id");
            entity.Property(e => e.ActorUserId).HasColumnName("actor_user_id");
            entity.Property(e => e.ActorRole).HasColumnName("actor_role").HasMaxLength(32).IsRequired();
            entity.Property(e => e.Action).HasColumnName("action").HasMaxLength(64).IsRequired();
            entity.Property(e => e.FromStatus).HasColumnName("from_status").HasMaxLength(32);
            entity.Property(e => e.ToStatus).HasColumnName("to_status").HasMaxLength(32);
            entity.Property(e => e.ReasonCode).HasColumnName("reason_code").HasMaxLength(64);
            entity.Property(e => e.Summary).HasColumnName("summary").HasMaxLength(500).IsRequired();
            var metadataProp = entity.Property(e => e.MetadataJson).HasColumnName("metadata_json").IsRequired();
            if (isNpgsql)
            {
                metadataProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.CreatedAtUtc }, "ix_review_audit_entries_tenant_created");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EventSheet>(entity =>
        {
            entity.ToTable("event_sheets");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.ReservationId).HasColumnName("reservation_id").IsRequired();
            entity.Property(e => e.State).HasColumnName("state").HasMaxLength(24).HasDefaultValue("Draft").IsRequired();
            entity.Property(e => e.EventDate).HasColumnName("event_date").IsRequired();
            entity.Property(e => e.RentalStartLocal).HasColumnName("rental_start_local").IsRequired();
            entity.Property(e => e.RentalEndLocal).HasColumnName("rental_end_local").IsRequired();
            entity.Property(e => e.VenueTimeZoneId).HasColumnName("venue_time_zone_id").HasMaxLength(100).HasDefaultValue("America/Chicago").IsRequired();
            entity.Property(e => e.PackageNameSnapshot).HasColumnName("package_name_snapshot").HasMaxLength(200).IsRequired();
            entity.Property(e => e.BookedGuestCount).HasColumnName("booked_guest_count");
            entity.Property(e => e.FinalGuestCount).HasColumnName("final_guest_count");
            entity.Property(e => e.FinalGuestCountUpdatedByUserId).HasColumnName("final_guest_count_updated_by_user_id");
            entity.Property(e => e.FinalGuestCountUpdatedByLabel).HasColumnName("final_guest_count_updated_by_label").HasMaxLength(150);
            entity.Property(e => e.FinalGuestCountUpdatedAtUtc).HasColumnName("final_guest_count_updated_at_utc");
            entity.Property(e => e.AllDayNotes).HasColumnName("all_day_notes").HasMaxLength(4000);
            entity.Property(e => e.LayoutNotes).HasColumnName("layout_notes").HasMaxLength(4000);
            entity.Property(e => e.TablesCount).HasColumnName("tables_count");
            entity.Property(e => e.TablesType).HasColumnName("tables_type").HasMaxLength(120);
            entity.Property(e => e.ChairsCount).HasColumnName("chairs_count");
            entity.Property(e => e.HeadTableStageNotes).HasColumnName("head_table_stage_notes").HasMaxLength(2000);
            entity.Property(e => e.DiagramMediaId).HasColumnName("diagram_media_id");
            entity.Property(e => e.DiagramCaption).HasColumnName("diagram_caption").HasMaxLength(300);
            var addDiagramsProp = entity.Property(e => e.AdditionalDiagramsJson)
                .HasColumnName("additional_diagrams_json")
                .HasDefaultValue("[]")
                .IsRequired();
            if (isNpgsql)
            {
                addDiagramsProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.AppliedTemplateId).HasColumnName("applied_template_id");
            entity.Property(e => e.AppliedTemplateNameSnapshot).HasColumnName("applied_template_name_snapshot").HasMaxLength(200);
            entity.Property(e => e.FinalizedAtUtc).HasColumnName("finalized_at_utc");
            entity.Property(e => e.FinalizedByUserId).HasColumnName("finalized_by_user_id");
            entity.Property(e => e.ArchivedAtUtc).HasColumnName("archived_at_utc");
            entity.Property(e => e.ArchivedReason).HasColumnName("archived_reason").HasMaxLength(300);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.ReservationId }, "ux_event_sheets_tenant_reservation").IsUnique();
            entity.HasIndex(e => e.ReservationId, "ux_event_sheets_reservation").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.EventDate, e.State }, "ix_event_sheets_tenant_date_state");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Reservation)
                .WithMany()
                .HasForeignKey(e => e.ReservationId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EventSheetTimelineItem>(entity =>
        {
            entity.ToTable("event_sheet_timeline_items");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.EventSheetId).HasColumnName("event_sheet_id").IsRequired();
            entity.Property(e => e.DayOffset).HasColumnName("day_offset").HasDefaultValue(0);
            entity.Property(e => e.StartTimeLocal).HasColumnName("start_time_local").IsRequired();
            entity.Property(e => e.DurationMinutes).HasColumnName("duration_minutes").HasDefaultValue(30);
            entity.Property(e => e.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
            entity.Property(e => e.TitleLocalizationKey).HasColumnName("title_localization_key").HasMaxLength(120);
            entity.Property(e => e.Category).HasColumnName("category").HasMaxLength(32).HasDefaultValue("Other").IsRequired();
            entity.Property(e => e.OwnerType).HasColumnName("owner_type").HasMaxLength(24).HasDefaultValue("Venue").IsRequired();
            entity.Property(e => e.OwnerVendorEntryId).HasColumnName("owner_vendor_entry_id");
            entity.Property(e => e.OwnerLabel).HasColumnName("owner_label").HasMaxLength(150);
            entity.Property(e => e.Location).HasColumnName("location").HasMaxLength(150);
            entity.Property(e => e.Notes).HasColumnName("notes").HasMaxLength(2000);
            entity.Property(e => e.Visibility).HasColumnName("visibility").HasMaxLength(24).HasDefaultValue("Shared").IsRequired();
            entity.Property(e => e.IsExclusive).HasColumnName("is_exclusive").HasDefaultValue(false);
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.Source).HasColumnName("source").HasMaxLength(32).HasDefaultValue("Manual").IsRequired();
            entity.Property(e => e.LinkedVendorEntryId).HasColumnName("linked_vendor_entry_id");
            entity.Property(e => e.LinkedVendorTimeRole).HasColumnName("linked_vendor_time_role").HasMaxLength(24);
            entity.Property(e => e.IsDeleted).HasColumnName("is_deleted").HasDefaultValue(false);
            entity.Property(e => e.DeletedAtUtc).HasColumnName("deleted_at_utc");
            entity.Property(e => e.DeletedByUserId).HasColumnName("deleted_by_user_id");
            entity.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id");
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(
                e => new { e.TenantId, e.EventSheetId, e.IsDeleted, e.DayOffset, e.StartTimeLocal, e.SortOrder },
                "ix_event_sheet_timeline_items_sheet_order");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.EventSheet)
                .WithMany(s => s.TimelineItems)
                .HasForeignKey(e => e.EventSheetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EventSheetVendorEntry>(entity =>
        {
            entity.ToTable("event_sheet_vendor_entries");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.EventSheetId).HasColumnName("event_sheet_id").IsRequired();
            entity.Property(e => e.ReservationVendorLegId).HasColumnName("reservation_vendor_leg_id");
            entity.Property(e => e.VendorNameSnapshot).HasColumnName("vendor_name_snapshot").HasMaxLength(200).IsRequired();
            entity.Property(e => e.CategorySnapshot).HasColumnName("category_snapshot").HasMaxLength(40).IsRequired();
            entity.Property(e => e.OfferingNameSnapshot).HasColumnName("offering_name_snapshot").HasMaxLength(200);
            entity.Property(e => e.LegStatusSnapshot).HasColumnName("leg_status_snapshot").HasMaxLength(32);
            entity.Property(e => e.IsDeparted).HasColumnName("is_departed").HasDefaultValue(false);
            entity.Property(e => e.DayOfContactName).HasColumnName("day_of_contact_name").HasMaxLength(150);
            entity.Property(e => e.DayOfContactPhone).HasColumnName("day_of_contact_phone").HasMaxLength(40);
            entity.Property(e => e.DayOfContactEmail).HasColumnName("day_of_contact_email").HasMaxLength(254);
            entity.Property(e => e.ContactVisibility).HasColumnName("contact_visibility").HasMaxLength(24).HasDefaultValue("AllParticipants").IsRequired();
            entity.Property(e => e.ArrivalDayOffset).HasColumnName("arrival_day_offset").HasDefaultValue(0);
            entity.Property(e => e.ArrivalLocal).HasColumnName("arrival_local");
            entity.Property(e => e.SetupReadyDayOffset).HasColumnName("setup_ready_day_offset").HasDefaultValue(0);
            entity.Property(e => e.SetupReadyLocal).HasColumnName("setup_ready_local");
            entity.Property(e => e.TeardownStartDayOffset).HasColumnName("teardown_start_day_offset").HasDefaultValue(0);
            entity.Property(e => e.TeardownStartLocal).HasColumnName("teardown_start_local");
            entity.Property(e => e.DepartureDayOffset).HasColumnName("departure_day_offset").HasDefaultValue(0);
            entity.Property(e => e.DepartureLocal).HasColumnName("departure_local");
            entity.Property(e => e.LoadInNotes).HasColumnName("load_in_notes").HasMaxLength(2000);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.ReservationVendorLegId }, "ux_event_sheet_vendor_entries_tenant_leg")
                .IsUnique()
                .HasFilter("reservation_vendor_leg_id IS NOT NULL");
            entity.HasIndex(e => new { e.TenantId, e.EventSheetId }, "ix_event_sheet_vendor_entries_sheet");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.EventSheet)
                .WithMany(s => s.VendorEntries)
                .HasForeignKey(e => e.EventSheetId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.ReservationVendorLeg)
                .WithMany()
                .HasForeignKey(e => e.ReservationVendorLegId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<EventSheetContact>(entity =>
        {
            entity.ToTable("event_sheet_contacts");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.EventSheetId).HasColumnName("event_sheet_id").IsRequired();
            entity.Property(e => e.OwnerType).HasColumnName("owner_type").HasMaxLength(24).HasDefaultValue("Venue").IsRequired();
            entity.Property(e => e.RoleLabel).HasColumnName("role_label").HasMaxLength(100).IsRequired();
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.Phone).HasColumnName("phone").HasMaxLength(40);
            entity.Property(e => e.Email).HasColumnName("email").HasMaxLength(254);
            entity.Property(e => e.Visibility).HasColumnName("visibility").HasMaxLength(24).HasDefaultValue("VenueAndCouple").IsRequired();
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.EventSheetId, e.SortOrder }, "ix_event_sheet_contacts_sheet_sort");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.EventSheet)
                .WithMany(s => s.Contacts)
                .HasForeignKey(e => e.EventSheetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EventSheetChangeLog>(entity =>
        {
            entity.ToTable("event_sheet_change_logs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.EventSheetId).HasColumnName("event_sheet_id").IsRequired();
            entity.Property(e => e.ActorUserId).HasColumnName("actor_user_id");
            entity.Property(e => e.ActorRole).HasColumnName("actor_role").HasMaxLength(32).IsRequired();
            entity.Property(e => e.ActorDisplayName).HasColumnName("actor_display_name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.ChangeType).HasColumnName("change_type").HasMaxLength(48).IsRequired();
            entity.Property(e => e.EntityType).HasColumnName("entity_type").HasMaxLength(48);
            entity.Property(e => e.EntityId).HasColumnName("entity_id");
            entity.Property(e => e.Summary).HasColumnName("summary").HasMaxLength(500).IsRequired();
            entity.Property(e => e.OldValue).HasColumnName("old_value").HasMaxLength(500);
            entity.Property(e => e.NewValue).HasColumnName("new_value").HasMaxLength(500);
            entity.Property(e => e.TargetVisibility).HasColumnName("target_visibility").HasMaxLength(24).HasDefaultValue("Shared").IsRequired();
            entity.Property(e => e.AffectedVendorEntryId).HasColumnName("affected_vendor_entry_id");
            entity.Property(e => e.ForceImmediateNotification).HasColumnName("force_immediate_notification").HasDefaultValue(false);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.EventSheetId, e.CreatedAtUtc }, "ix_event_sheet_change_logs_sheet_created");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.EventSheet)
                .WithMany(s => s.ChangeLogs)
                .HasForeignKey(e => e.EventSheetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EventSheetShareLink>(entity =>
        {
            entity.ToTable("event_sheet_share_links");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.EventSheetId).HasColumnName("event_sheet_id").IsRequired();
            entity.Property(e => e.TokenHash).HasColumnName("token_hash").HasMaxLength(64).IsRequired();
            entity.Property(e => e.Scope).HasColumnName("scope").HasMaxLength(24).HasDefaultValue("ReadOnly").IsRequired();
            entity.Property(e => e.Label).HasColumnName("label").HasMaxLength(120);
            entity.Property(e => e.ExpiresAtUtc).HasColumnName("expires_at_utc").IsRequired();
            entity.Property(e => e.RevokedAtUtc).HasColumnName("revoked_at_utc");
            entity.Property(e => e.CreatedByUserId).HasColumnName("created_by_user_id");
            entity.Property(e => e.CreatedByRole).HasColumnName("created_by_role").HasMaxLength(32).IsRequired();
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

            entity.HasIndex(e => e.TokenHash, "ux_event_sheet_share_links_token_hash").IsUnique();
            entity.HasIndex(e => new { e.TenantId, e.EventSheetId, e.Scope }, "ix_event_sheet_share_links_sheet_scope");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.EventSheet)
                .WithMany(s => s.ShareLinks)
                .HasForeignKey(e => e.EventSheetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EventSheetActorPreference>(entity =>
        {
            entity.ToTable("event_sheet_actor_preferences");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.EventSheetId).HasColumnName("event_sheet_id").IsRequired();
            entity.Property(e => e.ActorKey).HasColumnName("actor_key").HasMaxLength(120).IsRequired();
            entity.Property(e => e.ActorRole).HasColumnName("actor_role").HasMaxLength(32).IsRequired();
            entity.Property(e => e.RecipientEmail).HasColumnName("recipient_email").HasMaxLength(254);
            entity.Property(e => e.Locale).HasColumnName("locale").HasMaxLength(20);
            entity.Property(e => e.NotificationMode).HasColumnName("notification_mode").HasMaxLength(24).HasDefaultValue("Default").IsRequired();
            entity.Property(e => e.QuietHoursOverrideStartLocal).HasColumnName("quiet_hours_override_start_local");
            entity.Property(e => e.QuietHoursOverrideEndLocal).HasColumnName("quiet_hours_override_end_local");
            entity.Property(e => e.LastSeenAtUtc).HasColumnName("last_seen_at_utc");
            entity.Property(e => e.LastDigestSentAtUtc).HasColumnName("last_digest_sent_at_utc");
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.EventSheetId, e.ActorKey }, "ux_event_sheet_actor_prefs_sheet_actor").IsUnique();

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.EventSheet)
                .WithMany(s => s.ActorPreferences)
                .HasForeignKey(e => e.EventSheetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EventSheetWarningAck>(entity =>
        {
            entity.ToTable("event_sheet_warning_acks");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
            entity.Property(e => e.EventSheetId).HasColumnName("event_sheet_id").IsRequired();
            entity.Property(e => e.WarningCode).HasColumnName("warning_code").HasMaxLength(64).IsRequired();
            entity.Property(e => e.WarningFingerprint).HasColumnName("warning_fingerprint").HasMaxLength(128).IsRequired();
            entity.Property(e => e.Reason).HasColumnName("reason").HasMaxLength(500).IsRequired();
            entity.Property(e => e.AcknowledgedByUserId).HasColumnName("acknowledged_by_user_id");
            entity.Property(e => e.AcknowledgedByLabel).HasColumnName("acknowledged_by_label").HasMaxLength(150).IsRequired();
            entity.Property(e => e.AcknowledgedAtUtc).HasColumnName("acknowledged_at_utc").IsRequired();
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);

            entity.HasIndex(e => new { e.TenantId, e.EventSheetId, e.WarningCode, e.IsActive }, "ix_event_sheet_warning_acks_sheet_code");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.EventSheet)
                .WithMany(s => s.WarningAcks)
                .HasForeignKey(e => e.EventSheetId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<EventSheetTemplate>(entity =>
        {
            entity.ToTable("event_sheet_templates");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.IsPlatformSeed).HasColumnName("is_platform_seed").HasDefaultValue(false);
            entity.Property(e => e.Name).HasColumnName("name").HasMaxLength(150).IsRequired();
            entity.Property(e => e.NameLocalizationKey).HasColumnName("name_localization_key").HasMaxLength(120);
            entity.Property(e => e.EventType).HasColumnName("event_type").HasMaxLength(32).HasDefaultValue("Custom").IsRequired();
            entity.Property(e => e.DefaultPackageId).HasColumnName("default_package_id");
            entity.Property(e => e.DefaultLayoutNotes).HasColumnName("default_layout_notes").HasMaxLength(2000);
            var promptsProp = entity.Property(e => e.DefaultContactPromptsJson)
                .HasColumnName("default_contact_prompts_json")
                .HasDefaultValue("[]")
                .IsRequired();
            if (isNpgsql)
            {
                promptsProp.HasColumnType("jsonb");
            }

            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            entity.Property(e => e.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

            entity.HasIndex(e => new { e.TenantId, e.EventType, e.IsActive }, "ix_event_sheet_templates_tenant_type");

            entity.HasOne(e => e.Tenant)
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.DefaultPackage)
                .WithMany()
                .HasForeignKey(e => e.DefaultPackageId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasQueryFilter(e => e.TenantId == null || (CurrentTenantId.HasValue && e.TenantId == CurrentTenantId.Value));
        });

        builder.Entity<EventSheetTemplateItem>(entity =>
        {
            entity.ToTable("event_sheet_template_items");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.TemplateId).HasColumnName("template_id").IsRequired();
            entity.Property(e => e.AnchorType).HasColumnName("anchor_type").HasMaxLength(24).HasDefaultValue("EventStart").IsRequired();
            entity.Property(e => e.OffsetMinutes).HasColumnName("offset_minutes").HasDefaultValue(0);
            entity.Property(e => e.DurationMinutes).HasColumnName("duration_minutes").HasDefaultValue(30);
            entity.Property(e => e.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
            entity.Property(e => e.TitleLocalizationKey).HasColumnName("title_localization_key").HasMaxLength(120);
            entity.Property(e => e.Category).HasColumnName("category").HasMaxLength(32).HasDefaultValue("Other").IsRequired();
            entity.Property(e => e.DefaultOwnerType).HasColumnName("default_owner_type").HasMaxLength(24).HasDefaultValue("Venue").IsRequired();
            entity.Property(e => e.IsExclusive).HasColumnName("is_exclusive").HasDefaultValue(false);
            entity.Property(e => e.Visibility).HasColumnName("visibility").HasMaxLength(24).HasDefaultValue("Shared").IsRequired();
            entity.Property(e => e.SortOrder).HasColumnName("sort_order").HasDefaultValue(0);

            entity.HasIndex(e => new { e.TemplateId, e.SortOrder }, "ix_event_sheet_template_items_template_sort");

            entity.HasOne(e => e.Template)
                .WithMany(t => t.Items)
                .HasForeignKey(e => e.TemplateId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasQueryFilter(e => e.TenantId == null || (CurrentTenantId.HasValue && e.TenantId == CurrentTenantId.Value));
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

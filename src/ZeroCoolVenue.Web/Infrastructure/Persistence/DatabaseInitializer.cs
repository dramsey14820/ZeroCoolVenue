using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.EventSheets;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;

namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public sealed class DatabaseBootstrapOptions
{
    public const string SectionName = "Bootstrap";

    public bool AutoMigrateOnStartup { get; set; }
    public bool SeedOasisReferenceTenant { get; set; }
    public bool SeedDemoUsers { get; set; }
    public string? AdminEmail { get; set; }
    public string? AdminPassword { get; set; }
    public string? VenueAdminEmail { get; set; }
    public string? VenueAdminPassword { get; set; }
    public string? CustomerEmail { get; set; }
    public string? CustomerPassword { get; set; }
}

public static partial class DatabaseInitializer
{
    public static readonly IReadOnlyList<string> NpgsqlPresentationColumnStatements =
    [
        "ALTER TABLE venue_spaces ADD COLUMN IF NOT EXISTS presentation_json jsonb NOT NULL DEFAULT '{{}}'::jsonb;",
        "ALTER TABLE event_packages ADD COLUMN IF NOT EXISTS presentation_json jsonb NOT NULL DEFAULT '{{}}'::jsonb;"
    ];

    public static readonly IReadOnlyList<string> NpgsqlDomainVerificationColumnStatements =
    [
        "ALTER TABLE tenant_domains ADD COLUMN IF NOT EXISTS verification_token character varying(128) NOT NULL DEFAULT '';",
        "ALTER TABLE tenant_domains ADD COLUMN IF NOT EXISTS verification_status character varying(32) NOT NULL DEFAULT 'Pending';",
        "ALTER TABLE tenant_domains ADD COLUMN IF NOT EXISTS last_verification_attempt_utc timestamp with time zone NULL;",
        "ALTER TABLE tenant_domains ADD COLUMN IF NOT EXISTS verified_at_utc timestamp with time zone NULL;",
        "ALTER TABLE tenant_domains ADD COLUMN IF NOT EXISTS last_verification_error character varying(500) NULL;"
    ];

    public static readonly IReadOnlyList<string> NpgsqlCmsSchemaStatements =
    [
        "ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_navigation_json jsonb NOT NULL DEFAULT '{{}}'::jsonb;",
        """
        CREATE TABLE IF NOT EXISTS cms_pages (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            slug character varying(100) NOT NULL,
            title character varying(200) NOT NULL,
            meta_description character varying(500) NULL,
            is_built_in boolean NOT NULL DEFAULT FALSE,
            is_enabled boolean NOT NULL DEFAULT TRUE,
            include_in_sitemap boolean NOT NULL DEFAULT TRUE,
            status character varying(20) NOT NULL DEFAULT 'Draft',
            draft_blocks_json jsonb NOT NULL DEFAULT '[]'::jsonb,
            published_blocks_json jsonb NULL,
            sort_order integer NOT NULL DEFAULT 0,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL,
            published_at_utc timestamp with time zone NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_cms_pages_tenant_slug ON cms_pages (tenant_id, slug);",
        "CREATE INDEX IF NOT EXISTS ix_cms_pages_tenant_status_enabled ON cms_pages (tenant_id, status, is_enabled, sort_order);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlMediaLibraryColumnStatements =
    [
        "ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS usage_scope character varying(20) NOT NULL DEFAULT 'Gallery';",
        "ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS video_provider character varying(20) NULL;",
        "ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS embed_url character varying(1000) NULL;",
        "ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS poster_storage_key character varying(500) NULL;",
        "CREATE INDEX IF NOT EXISTS ix_gallery_media_tenant_scope_published ON gallery_media (tenant_id, usage_scope, is_published, sort_order);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlLocalizationSchemaStatements =
    [
        "ALTER TABLE tenants ADD COLUMN IF NOT EXISTS localization_config_json jsonb NOT NULL DEFAULT '{{}}'::jsonb;",
        """
        CREATE TABLE IF NOT EXISTS supported_languages (
            id uuid NOT NULL PRIMARY KEY,
            culture_code character varying(32) NOT NULL,
            parent_culture_code character varying(32) NULL,
            english_name character varying(100) NOT NULL,
            native_name character varying(100) NOT NULL,
            url_prefix character varying(20) NOT NULL DEFAULT '',
            is_default boolean NOT NULL DEFAULT FALSE,
            is_active boolean NOT NULL DEFAULT TRUE,
            sort_order integer NOT NULL DEFAULT 0,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_supported_languages_culture_code ON supported_languages (culture_code);",
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_supported_languages_url_prefix ON supported_languages (url_prefix);",
        """
        CREATE TABLE IF NOT EXISTS content_translations (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            entity_type character varying(40) NOT NULL,
            entity_id uuid NOT NULL,
            culture_code character varying(32) NOT NULL,
            draft_payload_json jsonb NOT NULL DEFAULT '{{}}'::jsonb,
            published_payload_json jsonb NULL,
            is_stale boolean NOT NULL DEFAULT FALSE,
            source_updated_at_utc timestamp with time zone NULL,
            updated_at_utc timestamp with time zone NOT NULL,
            published_at_utc timestamp with time zone NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_content_translations_tenant_entity_culture ON content_translations (tenant_id, entity_type, entity_id, culture_code);",
        "CREATE INDEX IF NOT EXISTS ix_content_translations_culture ON content_translations (culture_code);",
        """
        CREATE TABLE IF NOT EXISTS ui_string_translations (
            id uuid NOT NULL PRIMARY KEY,
            culture_code character varying(32) NOT NULL,
            string_key character varying(120) NOT NULL,
            value character varying(2000) NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_ui_string_translations_culture_key ON ui_string_translations (culture_code, string_key);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlVendorMarketplaceSchemaStatements =
    [
        "ALTER TABLE tenants ADD COLUMN IF NOT EXISTS vendor_policy_json jsonb NOT NULL DEFAULT '{{}}'::jsonb;",
        "ALTER TABLE event_reservations ADD COLUMN IF NOT EXISTS guest_count integer NULL;",
        "ALTER TABLE event_reservations ADD COLUMN IF NOT EXISTS event_duration_hours numeric(5,2) NULL;",
        "ALTER TABLE event_reservations ADD COLUMN IF NOT EXISTS compliance_status character varying(30) NOT NULL DEFAULT 'NotApplicable';",
        "ALTER TABLE event_reservations ADD COLUMN IF NOT EXISTS compliance_summary character varying(500) NULL;",
        "ALTER TABLE event_reservations ADD COLUMN IF NOT EXISTS accepted_rule_set_version integer NULL;",
        "ALTER TABLE event_reservations ADD COLUMN IF NOT EXISTS rule_acknowledgments_json jsonb NOT NULL DEFAULT '[]'::jsonb;",
        """
        CREATE TABLE IF NOT EXISTS vendor_accounts (
            id uuid NOT NULL PRIMARY KEY,
            user_id uuid NULL REFERENCES users("Id") ON DELETE SET NULL,
            business_name character varying(200) NOT NULL,
            contact_name character varying(150) NOT NULL,
            email character varying(254) NOT NULL,
            phone character varying(40) NULL,
            website_url character varying(500) NULL,
            description character varying(2000) NULL,
            logo_url character varying(1000) NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_vendor_accounts_user_id ON vendor_accounts (user_id) WHERE user_id IS NOT NULL;",
        "CREATE INDEX IF NOT EXISTS ix_vendor_accounts_email ON vendor_accounts (email);",
        """
        CREATE TABLE IF NOT EXISTS venue_vendors (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            vendor_account_id uuid NOT NULL REFERENCES vendor_accounts(id) ON DELETE CASCADE,
            primary_category character varying(40) NOT NULL,
            approval_status character varying(30) NOT NULL,
            display_name_override character varying(200) NULL,
            description_override character varying(2000) NULL,
            photo_urls_json jsonb NOT NULL DEFAULT '[]'::jsonb,
            load_in_notes character varying(1000) NULL,
            managed_by_venue boolean NOT NULL DEFAULT FALSE,
            is_visible_on_storefront boolean NOT NULL DEFAULT FALSE,
            approved_at_utc timestamp with time zone NULL,
            approved_by_user_id uuid NULL,
            suspended_or_removed_at_utc timestamp with time zone NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_venue_vendors_tenant_account ON venue_vendors (tenant_id, vendor_account_id);",
        "CREATE INDEX IF NOT EXISTS ix_venue_vendors_tenant_status_visible ON venue_vendors (tenant_id, approval_status, is_visible_on_storefront);",
        """
        CREATE TABLE IF NOT EXISTS vendor_invites (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            venue_vendor_id uuid NOT NULL REFERENCES venue_vendors(id) ON DELETE CASCADE,
            invitee_name character varying(200) NOT NULL,
            category character varying(40) NOT NULL,
            invitee_email character varying(254) NOT NULL,
            token_hash character varying(128) NOT NULL,
            status character varying(20) NOT NULL,
            expires_at_utc timestamp with time zone NOT NULL,
            accepted_at_utc timestamp with time zone NULL,
            created_by_user_id uuid NULL,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_vendor_invites_token_hash ON vendor_invites (token_hash);",
        "CREATE INDEX IF NOT EXISTS ix_vendor_invites_tenant_vendor_status ON vendor_invites (tenant_id, venue_vendor_id, status);",
        """
        CREATE TABLE IF NOT EXISTS vendor_offerings (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            venue_vendor_id uuid NOT NULL REFERENCES venue_vendors(id) ON DELETE CASCADE,
            name character varying(200) NOT NULL,
            description character varying(2000) NOT NULL,
            category character varying(40) NOT NULL,
            pricing_model character varying(20) NOT NULL,
            unit_price_cents integer NOT NULL,
            minimum_guest_count integer NULL,
            minimum_charge_cents integer NULL,
            max_quantity integer NULL,
            lead_time_days integer NOT NULL DEFAULT 0,
            final_count_deadline_days_before_event integer NULL,
            capacity_note character varying(300) NULL,
            is_visible_on_storefront boolean NOT NULL DEFAULT FALSE,
            is_active boolean NOT NULL DEFAULT TRUE,
            sort_order integer NOT NULL DEFAULT 0,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_vendor_offerings_tenant_vendor_visible ON vendor_offerings (tenant_id, venue_vendor_id, is_active, is_visible_on_storefront);",
        """
        CREATE TABLE IF NOT EXISTS vendor_roster_people (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            venue_vendor_id uuid NOT NULL REFERENCES venue_vendors(id) ON DELETE CASCADE,
            full_name character varying(150) NOT NULL,
            role_or_license_type character varying(60) NOT NULL,
            license_number character varying(100) NULL,
            license_expires_on date NULL,
            verification_status character varying(20) NOT NULL,
            verified_by_user_id uuid NULL,
            verified_at_utc timestamp with time zone NULL,
            is_active boolean NOT NULL DEFAULT TRUE,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_vendor_roster_people_tenant_vendor_active ON vendor_roster_people (tenant_id, venue_vendor_id, is_active);",
        """
        CREATE TABLE IF NOT EXISTS reservation_vendor_legs (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            reservation_id uuid NOT NULL REFERENCES event_reservations(id) ON DELETE CASCADE,
            venue_vendor_id uuid NOT NULL REFERENCES venue_vendors(id) ON DELETE RESTRICT,
            vendor_offering_id uuid NULL REFERENCES vendor_offerings(id) ON DELETE SET NULL,
            offering_name_snapshot character varying(200) NOT NULL,
            vendor_name_snapshot character varying(200) NOT NULL,
            category_snapshot character varying(40) NOT NULL,
            pricing_model_snapshot character varying(20) NOT NULL,
            unit_price_cents_snapshot integer NOT NULL,
            quantity integer NOT NULL DEFAULT 1,
            guest_count_snapshot integer NULL,
            duration_hours_snapshot numeric(5,2) NULL,
            minimum_guest_count_snapshot integer NULL,
            minimum_charge_cents_snapshot integer NULL,
            subtotal_cents integer NOT NULL,
            refunded_cents integer NOT NULL DEFAULT 0,
            leg_status character varying(40) NOT NULL,
            decision_reason character varying(500) NULL,
            response_token_hash character varying(128) NULL,
            hold_expires_at_utc timestamp with time zone NOT NULL,
            responded_at_utc timestamp with time zone NULL,
            responded_by_user_id uuid NULL,
            assigned_roster_person_id uuid NULL REFERENCES vendor_roster_people(id) ON DELETE SET NULL,
            final_count_deadline_date date NULL,
            replaced_by_leg_id uuid NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_reservation_vendor_legs_tenant_reservation ON reservation_vendor_legs (tenant_id, reservation_id);",
        "CREATE INDEX IF NOT EXISTS ix_reservation_vendor_legs_tenant_vendor_status ON reservation_vendor_legs (tenant_id, venue_vendor_id, leg_status);",
        "CREATE INDEX IF NOT EXISTS ix_reservation_vendor_legs_tenant_status_expiry ON reservation_vendor_legs (tenant_id, leg_status, hold_expires_at_utc);",
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_reservation_vendor_legs_response_token ON reservation_vendor_legs (response_token_hash) WHERE response_token_hash IS NOT NULL;",
        """
        CREATE TABLE IF NOT EXISTS venue_requirement_rules (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            name character varying(150) NOT NULL,
            description character varying(1000) NULL,
            trigger_type character varying(40) NOT NULL,
            trigger_category character varying(40) NULL,
            trigger_guest_count_threshold integer NULL,
            requirement_type character varying(40) NOT NULL,
            required_category character varying(40) NULL,
            required_document_type character varying(60) NULL,
            attestation_text character varying(500) NULL,
            severity character varying(20) NOT NULL,
            deadline_days_before_event integer NULL,
            quantity_per_guests integer NULL,
            minimum_quantity integer NOT NULL DEFAULT 1,
            rule_version integer NOT NULL DEFAULT 1,
            is_active boolean NOT NULL DEFAULT TRUE,
            is_seed_template boolean NOT NULL DEFAULT FALSE,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_venue_requirement_rules_tenant_active ON venue_requirement_rules (tenant_id, is_active);",
        """
        CREATE TABLE IF NOT EXISTS reservation_requirement_waivers (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            reservation_id uuid NOT NULL REFERENCES event_reservations(id) ON DELETE CASCADE,
            rule_id uuid NOT NULL REFERENCES venue_requirement_rules(id) ON DELETE CASCADE,
            waived_by_user_id uuid NOT NULL,
            waived_by_name character varying(150) NOT NULL,
            reason character varying(1000) NOT NULL,
            waived_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_reservation_requirement_waivers_tenant_res_rule ON reservation_requirement_waivers (tenant_id, reservation_id, rule_id);",
        """
        CREATE TABLE IF NOT EXISTS vendor_documents (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            venue_vendor_id uuid NOT NULL REFERENCES venue_vendors(id) ON DELETE CASCADE,
            vendor_roster_person_id uuid NULL REFERENCES vendor_roster_people(id) ON DELETE SET NULL,
            document_type character varying(60) NOT NULL,
            custom_type_label character varying(120) NULL,
            credential_scope character varying(30) NOT NULL,
            original_file_name character varying(255) NOT NULL,
            content_type character varying(100) NOT NULL,
            storage_key character varying(500) NOT NULL,
            expires_on date NULL,
            verification_status character varying(20) NOT NULL,
            verification_checklist_json jsonb NOT NULL DEFAULT '{{}}'::jsonb,
            rejection_reason character varying(500) NULL,
            uploaded_by_user_id uuid NULL,
            uploaded_at_utc timestamp with time zone NOT NULL,
            verified_by_user_id uuid NULL,
            verified_at_utc timestamp with time zone NULL,
            last_reminder_sent_at_utc timestamp with time zone NULL,
            last_reminder_days_threshold integer NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_vendor_documents_tenant_vendor_type_status ON vendor_documents (tenant_id, venue_vendor_id, document_type, verification_status);",
        """
        CREATE TABLE IF NOT EXISTS settlement_ledger_entries (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            reservation_id uuid NOT NULL REFERENCES event_reservations(id) ON DELETE CASCADE,
            venue_vendor_id uuid NOT NULL REFERENCES venue_vendors(id) ON DELETE RESTRICT,
            reservation_vendor_leg_id uuid NULL REFERENCES reservation_vendor_legs(id) ON DELETE SET NULL,
            entry_type character varying(40) NOT NULL,
            amount_cents integer NOT NULL,
            description character varying(500) NOT NULL,
            is_paid boolean NOT NULL DEFAULT FALSE,
            paid_at_utc timestamp with time zone NULL,
            marked_paid_by_user_id uuid NULL,
            payment_reference character varying(200) NULL,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_settlement_ledger_tenant_res_vendor ON settlement_ledger_entries (tenant_id, reservation_id, venue_vendor_id);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlMultiVenueMembershipSchemaStatements =
    [
        """
        CREATE TABLE IF NOT EXISTS user_venue_memberships (
            id uuid NOT NULL PRIMARY KEY,
            user_id uuid NOT NULL REFERENCES users("Id") ON DELETE CASCADE,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            role character varying(32) NOT NULL DEFAULT 'Owner',
            is_primary_owner boolean NOT NULL DEFAULT FALSE,
            is_active boolean NOT NULL DEFAULT TRUE,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_user_venue_memberships_user_tenant ON user_venue_memberships (user_id, tenant_id);",
        "CREATE INDEX IF NOT EXISTS ix_user_venue_memberships_tenant_active ON user_venue_memberships (tenant_id, is_active, role);",
        "CREATE INDEX IF NOT EXISTS ix_user_venue_memberships_user_active ON user_venue_memberships (user_id, is_active);",
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_user_venue_memberships_tenant_primary_owner ON user_venue_memberships (tenant_id) WHERE is_primary_owner = TRUE AND is_active = TRUE;"
    ];

    public static readonly IReadOnlyList<string> NpgsqlVenueSubscriptionsSchemaStatements =
    [
        """
        CREATE TABLE IF NOT EXISTS venue_subscriptions (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            billing_owner_user_id uuid NULL REFERENCES users("Id") ON DELETE SET NULL,
            billing_mode character varying(32) NOT NULL DEFAULT 'PerVenue',
            plan_code character varying(64) NOT NULL DEFAULT 'standard-venue',
            status character varying(24) NOT NULL DEFAULT 'Active',
            monthly_price_cents integer NOT NULL DEFAULT 0,
            currency character varying(10) NOT NULL DEFAULT 'usd',
            provider character varying(32) NOT NULL DEFAULT 'Stub',
            external_subscription_id character varying(128) NULL,
            current_period_start_utc timestamp with time zone NOT NULL,
            current_period_end_utc timestamp with time zone NOT NULL,
            lapsed_at_utc timestamp with time zone NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_venue_subscriptions_tenant_id ON venue_subscriptions (tenant_id);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlSitePublishingSchemaStatements =
    [
        "ALTER TABLE tenants ADD COLUMN IF NOT EXISTS is_site_published boolean NOT NULL DEFAULT TRUE;",
        "ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_draft_json jsonb NULL;",
        "ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_draft_updated_at_utc timestamp with time zone NULL;",
        "ALTER TABLE tenants ADD COLUMN IF NOT EXISTS site_published_at_utc timestamp with time zone NULL;",
        """
        CREATE TABLE IF NOT EXISTS site_version_snapshots (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            version_number integer NOT NULL,
            label character varying(200) NOT NULL,
            snapshot_json jsonb NOT NULL DEFAULT '{{}}'::jsonb,
            created_by_user_id uuid NULL,
            created_by_name character varying(150) NULL,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_site_version_snapshots_tenant_version ON site_version_snapshots (tenant_id, version_number);",
        "CREATE INDEX IF NOT EXISTS ix_site_version_snapshots_tenant_created ON site_version_snapshots (tenant_id, created_at_utc DESC);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlSavedPackageModelsSchemaStatements =
    [
        """
        CREATE TABLE IF NOT EXISTS saved_package_models (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            customer_user_id uuid NOT NULL REFERENCES users("Id") ON DELETE CASCADE,
            name character varying(150) NOT NULL,
            event_date date NULL,
            event_type character varying(80) NULL,
            guest_count integer NOT NULL DEFAULT 100,
            event_duration_hours numeric(5,2) NOT NULL DEFAULT 5.00,
            includes_alcohol_service boolean NOT NULL DEFAULT FALSE,
            space_id uuid NULL,
            space_name character varying(150) NULL,
            package_id uuid NULL,
            package_name character varying(150) NULL,
            package_price_cents integer NOT NULL DEFAULT 0,
            selected_add_ons_json jsonb NOT NULL DEFAULT '[]'::jsonb,
            add_ons_total_cents integer NOT NULL DEFAULT 0,
            estimated_total_cents integer NOT NULL DEFAULT 0,
            notes character varying(1000) NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_saved_package_models_tenant_customer_updated ON saved_package_models (tenant_id, customer_user_id, updated_at_utc DESC);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlOpenVendorMarketplaceSchemaStatements =
    [
        "ALTER TABLE vendor_accounts ADD COLUMN IF NOT EXISTS bio character varying(4000) NULL;",
        "ALTER TABLE vendor_accounts ADD COLUMN IF NOT EXISTS primary_category character varying(40) NOT NULL DEFAULT 'Other';",
        "ALTER TABLE vendor_accounts ADD COLUMN IF NOT EXISTS service_area_city character varying(120) NULL;",
        "ALTER TABLE vendor_accounts ADD COLUMN IF NOT EXISTS service_area_state character varying(60) NULL;",
        "ALTER TABLE vendor_accounts ADD COLUMN IF NOT EXISTS service_area_zip character varying(20) NULL;",
        "ALTER TABLE vendor_accounts ADD COLUMN IF NOT EXISTS service_radius_miles integer NULL;",
        "ALTER TABLE vendor_accounts ADD COLUMN IF NOT EXISTS years_in_business integer NULL;",
        "ALTER TABLE vendor_accounts ADD COLUMN IF NOT EXISTS price_tier character varying(32) NULL;",
        "ALTER TABLE vendor_accounts ADD COLUMN IF NOT EXISTS is_listed_in_marketplace boolean NOT NULL DEFAULT FALSE;",
        "ALTER TABLE vendor_accounts ADD COLUMN IF NOT EXISTS is_self_registered boolean NOT NULL DEFAULT FALSE;",
        "CREATE INDEX IF NOT EXISTS ix_vendor_accounts_marketplace_category ON vendor_accounts (is_listed_in_marketplace, primary_category);",
        """
        CREATE TABLE IF NOT EXISTS vendor_portfolio_media (
            id uuid NOT NULL PRIMARY KEY,
            vendor_account_id uuid NOT NULL REFERENCES vendor_accounts(id) ON DELETE CASCADE,
            title character varying(150) NOT NULL,
            caption character varying(500) NULL,
            media_kind character varying(16) NOT NULL DEFAULT 'Image',
            storage_provider character varying(32) NOT NULL DEFAULT 'LocalDisk',
            storage_key character varying(500) NOT NULL,
            public_url character varying(1000) NOT NULL,
            content_type character varying(100) NOT NULL,
            file_size_bytes bigint NOT NULL,
            sort_order integer NOT NULL DEFAULT 0,
            is_cover boolean NOT NULL DEFAULT FALSE,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_vendor_portfolio_media_account_sort ON vendor_portfolio_media (vendor_account_id, sort_order);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlVendorConnectionRequestsSchemaStatements =
    [
        """
        CREATE TABLE IF NOT EXISTS vendor_connection_requests (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            vendor_account_id uuid NOT NULL REFERENCES vendor_accounts(id) ON DELETE CASCADE,
            direction character varying(24) NOT NULL,
            status character varying(24) NOT NULL,
            proposed_category character varying(40) NOT NULL,
            message character varying(1000) NULL,
            response_note character varying(1000) NULL,
            token_hash character varying(128) NOT NULL,
            expires_at_utc timestamp with time zone NOT NULL,
            responded_at_utc timestamp with time zone NULL,
            responded_by_user_id uuid NULL,
            created_by_user_id uuid NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_vendor_connection_requests_token_hash ON vendor_connection_requests (token_hash);",
        "CREATE INDEX IF NOT EXISTS ix_vendor_connection_requests_tenant_status ON vendor_connection_requests (tenant_id, status);",
        "CREATE INDEX IF NOT EXISTS ix_vendor_connection_requests_vendor_status ON vendor_connection_requests (vendor_account_id, status);",
        "CREATE INDEX IF NOT EXISTS ix_vendor_connection_requests_tenant_vendor_status ON vendor_connection_requests (tenant_id, vendor_account_id, status);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlVendorAvailabilitySchemaStatements =
    [
        """
        CREATE TABLE IF NOT EXISTS vendor_weekly_availability (
            id uuid NOT NULL PRIMARY KEY,
            vendor_account_id uuid NOT NULL REFERENCES vendor_accounts(id) ON DELETE CASCADE,
            day_of_week integer NOT NULL,
            is_available boolean NOT NULL DEFAULT TRUE,
            start_time character varying(5) NULL,
            end_time character varying(5) NULL,
            max_events_per_day integer NOT NULL DEFAULT 1,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_vendor_weekly_availability_account_dow ON vendor_weekly_availability (vendor_account_id, day_of_week);",
        """
        CREATE TABLE IF NOT EXISTS vendor_availability_overrides (
            id uuid NOT NULL PRIMARY KEY,
            vendor_account_id uuid NOT NULL REFERENCES vendor_accounts(id) ON DELETE CASCADE,
            date date NOT NULL,
            status character varying(20) NOT NULL,
            max_events_override integer NULL,
            note character varying(300) NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_vendor_availability_overrides_account_date ON vendor_availability_overrides (vendor_account_id, date);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlMfaSchemaStatements =
    [
        "ALTER TABLE users ADD COLUMN IF NOT EXISTS mfa_enabled boolean NOT NULL DEFAULT FALSE;",
        "ALTER TABLE users ADD COLUMN IF NOT EXISTS mfa_authenticator_enabled boolean NOT NULL DEFAULT FALSE;",
        "ALTER TABLE users ADD COLUMN IF NOT EXISTS mfa_authenticator_key_protected character varying(500) NULL;",
        "ALTER TABLE users ADD COLUMN IF NOT EXISTS mfa_last_totp_step bigint NULL;",
        "ALTER TABLE users ADD COLUMN IF NOT EXISTS mfa_email_enabled boolean NOT NULL DEFAULT FALSE;",
        "ALTER TABLE users ADD COLUMN IF NOT EXISTS mfa_sms_enabled boolean NOT NULL DEFAULT FALSE;",
        "ALTER TABLE users ADD COLUMN IF NOT EXISTS mfa_phone_number character varying(32) NULL;",
        "ALTER TABLE users ADD COLUMN IF NOT EXISTS mfa_recovery_codes_hash_json jsonb NOT NULL DEFAULT '[]'::jsonb;",
        "ALTER TABLE users ADD COLUMN IF NOT EXISTS sms_opt_out boolean NOT NULL DEFAULT FALSE;",
        "ALTER TABLE users ADD COLUMN IF NOT EXISTS sms_opt_out_updated_at_utc timestamp with time zone NULL;",
        """
        CREATE TABLE IF NOT EXISTS mfa_challenges (
            id uuid NOT NULL PRIMARY KEY,
            user_id uuid NOT NULL REFERENCES users("Id") ON DELETE CASCADE,
            tenant_id uuid NULL,
            purpose character varying(24) NOT NULL,
            method character varying(24) NOT NULL,
            target_destination character varying(254) NULL,
            challenge_token_hash character varying(128) NOT NULL,
            code_hash character varying(128) NULL,
            remember_me boolean NOT NULL DEFAULT FALSE,
            failed_attempts integer NOT NULL DEFAULT 0,
            max_attempts integer NOT NULL DEFAULT 5,
            resend_count integer NOT NULL DEFAULT 0,
            expires_at_utc timestamp with time zone NOT NULL,
            consumed_at_utc timestamp with time zone NULL,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_mfa_challenges_token_hash ON mfa_challenges (challenge_token_hash);",
        "CREATE INDEX IF NOT EXISTS ix_mfa_challenges_user_purpose ON mfa_challenges (user_id, purpose);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlSelfServeSetupSchemaStatements =
    [
        "ALTER TABLE tenants ADD COLUMN IF NOT EXISTS go_live_gate_mode_override character varying(40) NULL;",
        "ALTER TABLE tenants ADD COLUMN IF NOT EXISTS max_guest_capacity integer NULL;",
        "ALTER TABLE tenants ADD COLUMN IF NOT EXISTS business_hours_summary character varying(300) NULL;",
        "ALTER TABLE tenants ADD COLUMN IF NOT EXISTS short_description character varying(1000) NULL;",
        "ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS is_sample boolean NOT NULL DEFAULT FALSE;",
        "ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS stock_confirmed_at_utc timestamp with time zone NULL;",
        "ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS stock_confirmed_by_user_id uuid NULL;",
        "ALTER TABLE gallery_media ADD COLUMN IF NOT EXISTS media_slot character varying(30) NULL;",
        "ALTER TABLE event_packages ADD COLUMN IF NOT EXISTS is_sample boolean NOT NULL DEFAULT FALSE;",
        "ALTER TABLE event_packages ADD COLUMN IF NOT EXISTS is_draft boolean NOT NULL DEFAULT FALSE;",
        "ALTER TABLE event_packages ADD COLUMN IF NOT EXISTS duration_label character varying(100) NULL;",
        "ALTER TABLE event_packages ADD COLUMN IF NOT EXISTS description character varying(2000) NULL;",
        """
        CREATE TABLE IF NOT EXISTS setup_step_definitions (
            id uuid NOT NULL PRIMARY KEY,
            step_key character varying(64) NOT NULL,
            title_key character varying(120) NOT NULL,
            description_key character varying(120) NOT NULL,
            estimated_minutes integer NOT NULL DEFAULT 5,
            classification character varying(24) NOT NULL,
            sort_order integer NOT NULL DEFAULT 0,
            dependency_feature character varying(32) NOT NULL DEFAULT 'None',
            is_active boolean NOT NULL DEFAULT TRUE,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_setup_step_definitions_step_key ON setup_step_definitions (step_key);",
        "CREATE INDEX IF NOT EXISTS ix_setup_step_definitions_active_sort ON setup_step_definitions (is_active, sort_order);",
        """
        CREATE TABLE IF NOT EXISTS venue_setup_progress (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            state character varying(32) NOT NULL DEFAULT 'NotStarted',
            progress_percent integer NOT NULL DEFAULT 0,
            has_active_done_for_you boolean NOT NULL DEFAULT FALSE,
            gate_mode_applied character varying(40) NULL,
            started_at_utc timestamp with time zone NULL,
            last_activity_at_utc timestamp with time zone NULL,
            go_live_at_utc timestamp with time zone NULL,
            reminders_sent_count integer NOT NULL DEFAULT 0,
            last_reminder_sent_at_utc timestamp with time zone NULL,
            reminders_opted_out boolean NOT NULL DEFAULT FALSE,
            contract_deferred boolean NOT NULL DEFAULT FALSE,
            contract_deferred_at_utc timestamp with time zone NULL,
            contract_deferred_by_user_id uuid NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_venue_setup_progress_tenant ON venue_setup_progress (tenant_id);",
        "CREATE INDEX IF NOT EXISTS ix_venue_setup_progress_state_activity ON venue_setup_progress (state, last_activity_at_utc);",
        """
        CREATE TABLE IF NOT EXISTS venue_setup_step_states (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            step_key character varying(64) NOT NULL,
            status character varying(32) NOT NULL DEFAULT 'NotStarted',
            completion_source character varying(32) NULL,
            completed_at_utc timestamp with time zone NULL,
            completed_by_user_id uuid NULL,
            completed_by_role character varying(32) NULL,
            attestation_note character varying(500) NULL,
            blocked_reason character varying(500) NULL,
            first_opened_at_utc timestamp with time zone NULL,
            visit_count integer NOT NULL DEFAULT 0,
            active_minutes integer NOT NULL DEFAULT 0,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_venue_setup_step_states_tenant_step ON venue_setup_step_states (tenant_id, step_key);",
        """
        CREATE TABLE IF NOT EXISTS venue_add_ons (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            name character varying(200) NOT NULL,
            description character varying(1000) NOT NULL,
            pricing_model character varying(20) NOT NULL DEFAULT 'Flat',
            unit_price_cents integer NOT NULL DEFAULT 0,
            is_sample boolean NOT NULL DEFAULT FALSE,
            is_draft boolean NOT NULL DEFAULT FALSE,
            is_active boolean NOT NULL DEFAULT TRUE,
            sort_order integer NOT NULL DEFAULT 0,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_venue_add_ons_tenant_active_sort ON venue_add_ons (tenant_id, is_active, sort_order);",
        """
        CREATE TABLE IF NOT EXISTS contract_templates (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            version_number integer NOT NULL,
            file_name character varying(255) NOT NULL,
            content_type character varying(100) NOT NULL,
            storage_provider character varying(30) NOT NULL,
            storage_key character varying(500) NOT NULL,
            file_size_bytes bigint NOT NULL,
            uploaded_by_user_id uuid NULL,
            uploaded_at_utc timestamp with time zone NOT NULL,
            superseded_by_template_id uuid NULL,
            is_current boolean NOT NULL DEFAULT TRUE
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_contract_templates_tenant_version ON contract_templates (tenant_id, version_number);",
        """
        CREATE TABLE IF NOT EXISTS venue_stripe_connections (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            stripe_account_id character varying(100) NULL,
            state character varying(32) NOT NULL DEFAULT 'NotConnected',
            charges_enabled boolean NOT NULL DEFAULT FALSE,
            payouts_enabled boolean NOT NULL DEFAULT FALSE,
            details_submitted boolean NOT NULL DEFAULT FALSE,
            requirements_due_json jsonb NOT NULL DEFAULT '[]'::jsonb,
            is_live_mode boolean NOT NULL DEFAULT FALSE,
            connected_by_user_id uuid NULL,
            connected_at_utc timestamp with time zone NULL,
            disconnected_by_user_id uuid NULL,
            disconnected_at_utc timestamp with time zone NULL,
            last_refreshed_at_utc timestamp with time zone NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_venue_stripe_connections_tenant ON venue_stripe_connections (tenant_id);",
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_venue_stripe_connections_account ON venue_stripe_connections (stripe_account_id) WHERE stripe_account_id IS NOT NULL;",
        """
        CREATE TABLE IF NOT EXISTS done_for_you_requests (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            requested_by_user_id uuid NULL,
            requested_at_utc timestamp with time zone NOT NULL,
            scope character varying(32) NOT NULL DEFAULT 'WholeSetup',
            step_keys_json jsonb NOT NULL DEFAULT '[]'::jsonb,
            contact_preference character varying(24) NOT NULL,
            contact_value character varying(254) NOT NULL,
            status character varying(32) NOT NULL DEFAULT 'Requested',
            quote_amount_cents integer NULL,
            quote_note character varying(1000) NULL,
            platform_notes character varying(2000) NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_done_for_you_requests_tenant_status ON done_for_you_requests (tenant_id, status, requested_at_utc);",
        """
        CREATE TABLE IF NOT EXISTS onboarding_time_entries (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            actor_type character varying(24) NOT NULL,
            actor_user_id uuid NULL,
            step_key character varying(64) NULL,
            started_at_utc timestamp with time zone NOT NULL,
            ended_at_utc timestamp with time zone NULL,
            active_minutes integer NOT NULL DEFAULT 0,
            source character varying(24) NOT NULL DEFAULT 'Automatic',
            is_done_for_you boolean NOT NULL DEFAULT FALSE,
            note character varying(500) NULL,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_onboarding_time_entries_tenant_actor ON onboarding_time_entries (tenant_id, actor_type, started_at_utc);",
        """
        CREATE TABLE IF NOT EXISTS support_touches (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            occurred_at_utc timestamp with time zone NOT NULL,
            channel character varying(24) NOT NULL,
            step_key character varying(64) NULL,
            topic character varying(200) NOT NULL,
            minutes integer NOT NULL DEFAULT 0,
            initiated_by character varying(24) NOT NULL,
            is_resolved boolean NOT NULL DEFAULT FALSE,
            note character varying(1000) NULL,
            logged_by_user_id uuid NULL,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_support_touches_tenant_occurred ON support_touches (tenant_id, occurred_at_utc);",
        """
        CREATE TABLE IF NOT EXISTS go_live_reviews (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            requested_by_user_id uuid NULL,
            requested_at_utc timestamp with time zone NOT NULL,
            decision character varying(32) NOT NULL DEFAULT 'Pending',
            decided_by_user_id uuid NULL,
            decided_at_utc timestamp with time zone NULL,
            note character varying(2000) NULL,
            gate_mode_applied character varying(40) NOT NULL,
            checklist_snapshot_json jsonb NOT NULL DEFAULT '{{}}'::jsonb
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_go_live_reviews_tenant_requested ON go_live_reviews (tenant_id, requested_at_utc);",
        """
        CREATE TABLE IF NOT EXISTS setup_audit_entries (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            actor_user_id uuid NULL,
            actor_role character varying(32) NOT NULL,
            is_admin_assist boolean NOT NULL DEFAULT FALSE,
            action character varying(80) NOT NULL,
            target_type character varying(60) NOT NULL,
            target_key character varying(120) NULL,
            summary character varying(500) NOT NULL,
            metadata_json jsonb NOT NULL DEFAULT '{{}}'::jsonb,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_setup_audit_entries_tenant_created ON setup_audit_entries (tenant_id, created_at_utc);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlPostEventReviewsSchemaStatements =
    [
        "ALTER TABLE event_reservations ADD COLUMN IF NOT EXISTS booking_locale character varying(20) NULL;",
        """
        CREATE TABLE IF NOT EXISTS venue_review_settings (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            enabled boolean NOT NULL DEFAULT FALSE,
            request_delay_days integer NOT NULL DEFAULT 2,
            reminder_enabled boolean NOT NULL DEFAULT TRUE,
            reminder_delay_days integer NOT NULL DEFAULT 7,
            token_expiry_days integer NOT NULL DEFAULT 30,
            auto_publish boolean NOT NULL DEFAULT FALSE,
            photos_allowed boolean NOT NULL DEFAULT FALSE,
            hide_when_empty boolean NOT NULL DEFAULT TRUE,
            show_aggregate_rating boolean NOT NULL DEFAULT TRUE,
            show_rating_distribution boolean NOT NULL DEFAULT TRUE,
            updated_by_user_id uuid NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_venue_review_settings_tenant ON venue_review_settings (tenant_id);",
        """
        CREATE TABLE IF NOT EXISTS review_requests (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            subject_type character varying(32) NOT NULL DEFAULT 'Venue',
            subject_id uuid NOT NULL,
            reservation_id uuid NOT NULL REFERENCES event_reservations(id) ON DELETE CASCADE,
            customer_email_snapshot character varying(256) NOT NULL,
            customer_email_hash character varying(64) NOT NULL,
            locale character varying(20) NOT NULL DEFAULT 'en-US',
            token_hash character varying(64) NULL,
            reminder_token_hash character varying(64) NULL,
            opt_out_token_hash character varying(64) NULL,
            status character varying(32) NOT NULL DEFAULT 'Created',
            skip_reason character varying(64) NULL,
            failure_reason character varying(500) NULL,
            is_manual_send boolean NOT NULL DEFAULT FALSE,
            sent_at_utc timestamp with time zone NULL,
            reminder_sent_at_utc timestamp with time zone NULL,
            expires_at_utc timestamp with time zone NULL,
            submitted_at_utc timestamp with time zone NULL,
            revoked_at_utc timestamp with time zone NULL,
            created_by_user_id uuid NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_review_requests_tenant_live_reservation ON review_requests (tenant_id, reservation_id) WHERE status IN ('Created', 'Sent', 'Reminded');",
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_review_requests_token_hash ON review_requests (token_hash) WHERE token_hash IS NOT NULL;",
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_review_requests_reminder_token_hash ON review_requests (reminder_token_hash) WHERE reminder_token_hash IS NOT NULL;",
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_review_requests_opt_out_token_hash ON review_requests (opt_out_token_hash) WHERE opt_out_token_hash IS NOT NULL;",
        "CREATE INDEX IF NOT EXISTS ix_review_requests_tenant_status ON review_requests (tenant_id, status, expires_at_utc);",
        """
        CREATE TABLE IF NOT EXISTS reviews (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            subject_type character varying(32) NOT NULL DEFAULT 'Venue',
            subject_id uuid NOT NULL,
            reservation_id uuid NULL REFERENCES event_reservations(id) ON DELETE SET NULL,
            review_request_id uuid NULL,
            source character varying(32) NOT NULL DEFAULT 'VerifiedBooking',
            manual_source_label character varying(40) NULL,
            manual_permission_attested boolean NOT NULL DEFAULT FALSE,
            rating integer NULL,
            review_text character varying(4000) NOT NULL,
            author_display_name character varying(150) NOT NULL,
            author_display_mode character varying(32) NOT NULL DEFAULT 'FirstAndLastInitial',
            author_locale character varying(20) NULL,
            event_date date NULL,
            package_name_snapshot character varying(200) NULL,
            space_label_snapshot character varying(200) NULL,
            status character varying(32) NOT NULL DEFAULT 'Pending',
            is_featured boolean NOT NULL DEFAULT FALSE,
            is_spam_flagged boolean NOT NULL DEFAULT FALSE,
            spam_signal_summary character varying(500) NULL,
            internal_rejection_reason character varying(64) NULL,
            internal_rejection_note character varying(1000) NULL,
            consented_at_utc timestamp with time zone NULL,
            submitted_at_utc timestamp with time zone NOT NULL,
            moderated_by_user_id uuid NULL,
            moderated_at_utc timestamp with time zone NULL,
            created_by_user_id uuid NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_reviews_tenant_reservation ON reviews (tenant_id, reservation_id) WHERE reservation_id IS NOT NULL AND status <> 'Withdrawn';",
        "CREATE INDEX IF NOT EXISTS ix_reviews_tenant_status_featured ON reviews (tenant_id, status, is_featured, submitted_at_utc);",
        """
        CREATE TABLE IF NOT EXISTS review_photos (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            review_id uuid NOT NULL REFERENCES reviews(id) ON DELETE CASCADE,
            storage_provider character varying(32) NOT NULL DEFAULT 'LocalDisk',
            storage_key character varying(500) NOT NULL,
            thumbnail_storage_key character varying(500) NULL,
            public_url character varying(1000) NOT NULL,
            thumbnail_url character varying(1000) NULL,
            content_type character varying(64) NOT NULL,
            file_size_bytes bigint NOT NULL,
            sort_order integer NOT NULL DEFAULT 0,
            exif_stripped boolean NOT NULL DEFAULT FALSE,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_review_photos_review_sort ON review_photos (tenant_id, review_id, sort_order);",
        """
        CREATE TABLE IF NOT EXISTS review_opt_outs (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            email_hash character varying(64) NOT NULL,
            source character varying(32) NOT NULL DEFAULT 'EmailLink',
            opted_out_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_review_opt_outs_tenant_email_hash ON review_opt_outs (tenant_id, email_hash);",
        """
        CREATE TABLE IF NOT EXISTS review_audit_entries (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            review_id uuid NULL,
            review_request_id uuid NULL,
            actor_user_id uuid NULL,
            actor_role character varying(32) NOT NULL,
            action character varying(64) NOT NULL,
            from_status character varying(32) NULL,
            to_status character varying(32) NULL,
            reason_code character varying(64) NULL,
            summary character varying(500) NOT NULL,
            metadata_json jsonb NOT NULL DEFAULT '{{}}'::jsonb,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_review_audit_entries_tenant_created ON review_audit_entries (tenant_id, created_at_utc);"
    ];

    public static readonly IReadOnlyList<string> NpgsqlEventSheetsSchemaStatements =
    [
        """
        CREATE TABLE IF NOT EXISTS event_sheets (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            reservation_id uuid NOT NULL REFERENCES event_reservations(id) ON DELETE CASCADE,
            state character varying(24) NOT NULL DEFAULT 'Draft',
            event_date date NOT NULL,
            rental_start_local time without time zone NOT NULL DEFAULT TIME '10:00:00',
            rental_end_local time without time zone NOT NULL DEFAULT TIME '22:00:00',
            venue_time_zone_id character varying(100) NOT NULL DEFAULT 'America/Chicago',
            package_name_snapshot character varying(200) NOT NULL DEFAULT '',
            booked_guest_count integer NULL,
            final_guest_count integer NULL,
            final_guest_count_updated_by_user_id uuid NULL,
            final_guest_count_updated_by_label character varying(150) NULL,
            final_guest_count_updated_at_utc timestamp with time zone NULL,
            all_day_notes character varying(4000) NULL,
            layout_notes character varying(4000) NULL,
            tables_count integer NULL,
            tables_type character varying(120) NULL,
            chairs_count integer NULL,
            head_table_stage_notes character varying(2000) NULL,
            diagram_media_id uuid NULL,
            diagram_caption character varying(300) NULL,
            additional_diagrams_json jsonb NOT NULL DEFAULT '[]'::jsonb,
            applied_template_id uuid NULL,
            applied_template_name_snapshot character varying(200) NULL,
            finalized_at_utc timestamp with time zone NULL,
            finalized_by_user_id uuid NULL,
            archived_at_utc timestamp with time zone NULL,
            archived_reason character varying(300) NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_event_sheets_tenant_reservation ON event_sheets (tenant_id, reservation_id);",
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_event_sheets_reservation ON event_sheets (reservation_id);",
        "CREATE INDEX IF NOT EXISTS ix_event_sheets_tenant_date_state ON event_sheets (tenant_id, event_date, state);",
        """
        CREATE TABLE IF NOT EXISTS event_sheet_timeline_items (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            event_sheet_id uuid NOT NULL REFERENCES event_sheets(id) ON DELETE CASCADE,
            day_offset integer NOT NULL DEFAULT 0,
            start_time_local time without time zone NOT NULL,
            duration_minutes integer NOT NULL DEFAULT 30,
            title character varying(200) NOT NULL,
            title_localization_key character varying(120) NULL,
            category character varying(32) NOT NULL DEFAULT 'Other',
            owner_type character varying(24) NOT NULL DEFAULT 'Venue',
            owner_vendor_entry_id uuid NULL,
            owner_label character varying(150) NULL,
            location character varying(150) NULL,
            notes character varying(2000) NULL,
            visibility character varying(24) NOT NULL DEFAULT 'Shared',
            is_exclusive boolean NOT NULL DEFAULT FALSE,
            sort_order integer NOT NULL DEFAULT 0,
            source character varying(32) NOT NULL DEFAULT 'Manual',
            linked_vendor_entry_id uuid NULL,
            linked_vendor_time_role character varying(24) NULL,
            is_deleted boolean NOT NULL DEFAULT FALSE,
            deleted_at_utc timestamp with time zone NULL,
            deleted_by_user_id uuid NULL,
            created_by_user_id uuid NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_event_sheet_timeline_items_sheet_order ON event_sheet_timeline_items (tenant_id, event_sheet_id, is_deleted, day_offset, start_time_local, sort_order);",
        """
        CREATE TABLE IF NOT EXISTS event_sheet_vendor_entries (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            event_sheet_id uuid NOT NULL REFERENCES event_sheets(id) ON DELETE CASCADE,
            reservation_vendor_leg_id uuid NULL REFERENCES reservation_vendor_legs(id) ON DELETE SET NULL,
            vendor_name_snapshot character varying(200) NOT NULL,
            category_snapshot character varying(40) NOT NULL,
            offering_name_snapshot character varying(200) NULL,
            leg_status_snapshot character varying(32) NULL,
            is_departed boolean NOT NULL DEFAULT FALSE,
            day_of_contact_name character varying(150) NULL,
            day_of_contact_phone character varying(40) NULL,
            day_of_contact_email character varying(254) NULL,
            contact_visibility character varying(24) NOT NULL DEFAULT 'AllParticipants',
            arrival_day_offset integer NOT NULL DEFAULT 0,
            arrival_local time without time zone NULL,
            setup_ready_day_offset integer NOT NULL DEFAULT 0,
            setup_ready_local time without time zone NULL,
            teardown_start_day_offset integer NOT NULL DEFAULT 0,
            teardown_start_local time without time zone NULL,
            departure_day_offset integer NOT NULL DEFAULT 0,
            departure_local time without time zone NULL,
            load_in_notes character varying(2000) NULL,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_event_sheet_vendor_entries_tenant_leg ON event_sheet_vendor_entries (tenant_id, reservation_vendor_leg_id) WHERE reservation_vendor_leg_id IS NOT NULL;",
        "CREATE INDEX IF NOT EXISTS ix_event_sheet_vendor_entries_sheet ON event_sheet_vendor_entries (tenant_id, event_sheet_id);",
        """
        CREATE TABLE IF NOT EXISTS event_sheet_contacts (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            event_sheet_id uuid NOT NULL REFERENCES event_sheets(id) ON DELETE CASCADE,
            owner_type character varying(24) NOT NULL DEFAULT 'Venue',
            role_label character varying(100) NOT NULL,
            name character varying(150) NOT NULL,
            phone character varying(40) NULL,
            email character varying(254) NULL,
            visibility character varying(24) NOT NULL DEFAULT 'VenueAndCouple',
            sort_order integer NOT NULL DEFAULT 0,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_event_sheet_contacts_sheet_sort ON event_sheet_contacts (tenant_id, event_sheet_id, sort_order);",
        """
        CREATE TABLE IF NOT EXISTS event_sheet_change_logs (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            event_sheet_id uuid NOT NULL REFERENCES event_sheets(id) ON DELETE CASCADE,
            actor_user_id uuid NULL,
            actor_role character varying(32) NOT NULL,
            actor_display_name character varying(150) NOT NULL,
            change_type character varying(48) NOT NULL,
            entity_type character varying(48) NULL,
            entity_id uuid NULL,
            summary character varying(500) NOT NULL,
            old_value character varying(500) NULL,
            new_value character varying(500) NULL,
            target_visibility character varying(24) NOT NULL DEFAULT 'Shared',
            affected_vendor_entry_id uuid NULL,
            force_immediate_notification boolean NOT NULL DEFAULT FALSE,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_event_sheet_change_logs_sheet_created ON event_sheet_change_logs (tenant_id, event_sheet_id, created_at_utc);",
        """
        CREATE TABLE IF NOT EXISTS event_sheet_share_links (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            event_sheet_id uuid NOT NULL REFERENCES event_sheets(id) ON DELETE CASCADE,
            token_hash character varying(64) NOT NULL,
            scope character varying(24) NOT NULL DEFAULT 'ReadOnly',
            label character varying(120) NULL,
            expires_at_utc timestamp with time zone NOT NULL,
            revoked_at_utc timestamp with time zone NULL,
            created_by_user_id uuid NULL,
            created_by_role character varying(32) NOT NULL,
            created_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_event_sheet_share_links_token_hash ON event_sheet_share_links (token_hash);",
        "CREATE INDEX IF NOT EXISTS ix_event_sheet_share_links_sheet_scope ON event_sheet_share_links (tenant_id, event_sheet_id, scope);",
        """
        CREATE TABLE IF NOT EXISTS event_sheet_actor_preferences (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            event_sheet_id uuid NOT NULL REFERENCES event_sheets(id) ON DELETE CASCADE,
            actor_key character varying(120) NOT NULL,
            actor_role character varying(32) NOT NULL,
            recipient_email character varying(254) NULL,
            locale character varying(20) NULL,
            notification_mode character varying(24) NOT NULL DEFAULT 'Default',
            quiet_hours_override_start_local time without time zone NULL,
            quiet_hours_override_end_local time without time zone NULL,
            last_seen_at_utc timestamp with time zone NULL,
            last_digest_sent_at_utc timestamp with time zone NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_event_sheet_actor_prefs_sheet_actor ON event_sheet_actor_preferences (tenant_id, event_sheet_id, actor_key);",
        """
        CREATE TABLE IF NOT EXISTS event_sheet_warning_acks (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NOT NULL REFERENCES tenants(id) ON DELETE CASCADE,
            event_sheet_id uuid NOT NULL REFERENCES event_sheets(id) ON DELETE CASCADE,
            warning_code character varying(64) NOT NULL,
            warning_fingerprint character varying(128) NOT NULL,
            reason character varying(500) NOT NULL,
            acknowledged_by_user_id uuid NULL,
            acknowledged_by_label character varying(150) NOT NULL,
            acknowledged_at_utc timestamp with time zone NOT NULL,
            is_active boolean NOT NULL DEFAULT TRUE
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_event_sheet_warning_acks_sheet_code ON event_sheet_warning_acks (tenant_id, event_sheet_id, warning_code, is_active);",
        """
        CREATE TABLE IF NOT EXISTS event_sheet_templates (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NULL REFERENCES tenants(id) ON DELETE CASCADE,
            is_platform_seed boolean NOT NULL DEFAULT FALSE,
            name character varying(150) NOT NULL,
            name_localization_key character varying(120) NULL,
            event_type character varying(32) NOT NULL DEFAULT 'Custom',
            default_package_id uuid NULL REFERENCES event_packages(id) ON DELETE SET NULL,
            default_layout_notes character varying(2000) NULL,
            default_contact_prompts_json jsonb NOT NULL DEFAULT '[]'::jsonb,
            is_active boolean NOT NULL DEFAULT TRUE,
            created_at_utc timestamp with time zone NOT NULL,
            updated_at_utc timestamp with time zone NOT NULL
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_event_sheet_templates_tenant_type ON event_sheet_templates (tenant_id, event_type, is_active);",
        """
        CREATE TABLE IF NOT EXISTS event_sheet_template_items (
            id uuid NOT NULL PRIMARY KEY,
            tenant_id uuid NULL,
            template_id uuid NOT NULL REFERENCES event_sheet_templates(id) ON DELETE CASCADE,
            anchor_type character varying(24) NOT NULL DEFAULT 'EventStart',
            offset_minutes integer NOT NULL DEFAULT 0,
            duration_minutes integer NOT NULL DEFAULT 30,
            title character varying(200) NOT NULL,
            title_localization_key character varying(120) NULL,
            category character varying(32) NOT NULL DEFAULT 'Other',
            default_owner_type character varying(24) NOT NULL DEFAULT 'Venue',
            is_exclusive boolean NOT NULL DEFAULT FALSE,
            visibility character varying(24) NOT NULL DEFAULT 'Shared',
            sort_order integer NOT NULL DEFAULT 0
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_event_sheet_template_items_template_sort ON event_sheet_template_items (template_id, sort_order);"
    ];

    public static async Task InitializeAsync(
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        using var scope = services.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<DatabaseBootstrapOptions>>().Value;
        if (!options.AutoMigrateOnStartup)
        {
            return;
        }

        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (IsInMemorySqlite(dbContext))
        {
            return;
        }

        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DatabaseInitializer));
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        if (dbContext.Database.GetMigrations().Any())
        {
            var pendingMigrations = await dbContext.Database.GetPendingMigrationsAsync(cancellationToken);
            if (pendingMigrations.Any())
            {
                LogApplyingMigrations(logger);
                await dbContext.Database.MigrateAsync(cancellationToken);
            }
        }
        else
        {
            await dbContext.Database.EnsureCreatedAsync(cancellationToken);
        }

        if (dbContext.Database.IsNpgsql())
        {
            foreach (var statement in NpgsqlPresentationColumnStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlDomainVerificationColumnStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlCmsSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlMediaLibraryColumnStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlLocalizationSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlVendorMarketplaceSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlMultiVenueMembershipSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlVenueSubscriptionsSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlSitePublishingSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlSavedPackageModelsSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlOpenVendorMarketplaceSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlVendorConnectionRequestsSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlVendorAvailabilitySchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlMfaSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlSelfServeSetupSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlPostEventReviewsSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }

            foreach (var statement in NpgsqlEventSheetsSchemaStatements)
            {
                await dbContext.Database.ExecuteSqlRawAsync(statement, cancellationToken);
            }
        }

        await LocalizationSeeder.SeedDefaultLanguagesAsync(dbContext, timeProvider, cancellationToken);
        await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(dbContext, timeProvider, cancellationToken);

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        await IdentitySeeder.SeedRolesAsync(roleManager, cancellationToken);

        if (options.SeedOasisReferenceTenant)
        {
            await OasisGrandHallSeeder.SeedAsync(dbContext, timeProvider, cancellationToken);
            await OasisGrandHallSeeder.SeedExampleVendorsAsync(dbContext, timeProvider, cancellationToken);

            var mediaOptions = scope.ServiceProvider.GetRequiredService<IOptions<MediaStorageOptions>>().Value;
            var hostEnvironment = scope.ServiceProvider.GetService<IWebHostEnvironment>();
            var contentRoot = hostEnvironment?.ContentRootPath ?? Directory.GetCurrentDirectory();
            var localRoot = Path.IsPathRooted(mediaOptions.LocalRootPath)
                ? mediaOptions.LocalRootPath
                : Path.Combine(contentRoot, mediaOptions.LocalRootPath);

            var candidateAssetsDir = Path.GetFullPath(Path.Combine(contentRoot, "..", "..", "assets", OasisGrandHallSeeder.OasisSlug));
            if (!Directory.Exists(candidateAssetsDir))
            {
                candidateAssetsDir = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "assets", OasisGrandHallSeeder.OasisSlug));
            }

            await OasisSeedAssetBootstrapper.EnsureSeedAssetsAsync(
                candidateAssetsDir,
                localRoot,
                OasisGrandHallSeeder.OasisSlug,
                cancellationToken);
        }

        if (options.SeedDemoUsers)
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var oasisTenantId = await dbContext.Tenants
                .AsNoTracking()
                .Where(t => t.Slug == OasisGrandHallSeeder.OasisSlug)
                .Select(t => (Guid?)t.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (!string.IsNullOrWhiteSpace(options.AdminEmail) && !string.IsNullOrWhiteSpace(options.AdminPassword))
            {
                await IdentitySeeder.EnsureUserAsync(
                    userManager,
                    roleManager,
                    timeProvider,
                    options.AdminEmail,
                    options.AdminPassword,
                    "Platform Administrator",
                    AppRoles.Administrator,
                    tenantId: null,
                    cancellationToken: cancellationToken);
            }

            if (oasisTenantId.HasValue
                && !string.IsNullOrWhiteSpace(options.VenueAdminEmail)
                && !string.IsNullOrWhiteSpace(options.VenueAdminPassword))
            {
                await IdentitySeeder.EnsureUserAsync(
                    userManager,
                    roleManager,
                    timeProvider,
                    options.VenueAdminEmail,
                    options.VenueAdminPassword,
                    "Oasis Venue Admin",
                    AppRoles.VenueAdmin,
                    tenantId: oasisTenantId.Value,
                    cancellationToken: cancellationToken);
            }

            if (oasisTenantId.HasValue
                && !string.IsNullOrWhiteSpace(options.CustomerEmail)
                && !string.IsNullOrWhiteSpace(options.CustomerPassword))
            {
                await IdentitySeeder.EnsureUserAsync(
                    userManager,
                    roleManager,
                    timeProvider,
                    options.CustomerEmail,
                    options.CustomerPassword,
                    "Oasis Demo Customer",
                    AppRoles.VenueCustomer,
                    tenantId: oasisTenantId.Value,
                    cancellationToken: cancellationToken);
            }
        }

        await VenueMembershipBackfiller.BackfillFromLegacyUsersAsync(dbContext, timeProvider, cancellationToken);
        await SelfServeSetupSeeder.BackfillExistingLiveVenuesAsync(dbContext, timeProvider, cancellationToken);

        var eventSheetPolicy = scope.ServiceProvider.GetService<IOptions<EventSheetPolicyOptions>>()?.Value;
        await EventSheetBackfiller.BackfillConfirmedReservationsAsync(dbContext, timeProvider, eventSheetPolicy, cancellationToken);

        var templateSeedProvider = scope.ServiceProvider.GetService<IEventSheetTemplateSeedProvider>();
        await EventSheetTemplateSeeder.SeedPlatformTemplatesAsync(dbContext, timeProvider, templateSeedProvider, cancellationToken);
    }

    private static bool IsInMemorySqlite(AppDbContext dbContext)
    {
        if (dbContext.Database.IsNpgsql())
        {
            return false;
        }

        var connString = dbContext.Database.GetConnectionString();
        return string.IsNullOrWhiteSpace(connString)
               || connString.Contains(":memory:", StringComparison.OrdinalIgnoreCase)
               || connString.Contains("Mode=Memory", StringComparison.OrdinalIgnoreCase);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying pending EF Core database migrations on startup.")]
    private static partial void LogApplyingMigrations(ILogger logger);
}

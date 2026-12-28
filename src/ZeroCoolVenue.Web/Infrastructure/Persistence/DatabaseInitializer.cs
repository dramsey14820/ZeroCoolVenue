using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ZeroCoolVenue.Shared.UI.Features.Auth;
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
        }

        await LocalizationSeeder.SeedDefaultLanguagesAsync(dbContext, timeProvider, cancellationToken);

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

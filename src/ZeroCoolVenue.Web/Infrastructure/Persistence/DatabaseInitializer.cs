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
        }

        await LocalizationSeeder.SeedDefaultLanguagesAsync(dbContext, timeProvider, cancellationToken);

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        await IdentitySeeder.SeedRolesAsync(roleManager, cancellationToken);

        if (options.SeedOasisReferenceTenant)
        {
            await OasisGrandHallSeeder.SeedAsync(dbContext, timeProvider, cancellationToken);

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

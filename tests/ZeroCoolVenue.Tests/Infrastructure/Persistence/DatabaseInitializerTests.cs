using System.Data.Common;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Infrastructure.Persistence;

public sealed class DatabaseInitializerTests : IDisposable
{
    private readonly List<string> _tempFiles = [];

    [Fact]
    public void NpgsqlPresentationColumnStatements_BuildCleanlyThroughRawSqlCommandBuilderWithoutFormatException()
    {
        // Arrange
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;
        using var dbContext = new AppDbContext(options, new TenantContext());
        var rawSqlBuilder = dbContext.GetService<IRawSqlCommandBuilder>();

        // Act & Assert
        DatabaseInitializer.NpgsqlPresentationColumnStatements.Should().HaveCount(2);

        var formattedCommands = new List<string>();
        foreach (var statement in DatabaseInitializer.NpgsqlPresentationColumnStatements)
        {
            var act = () => rawSqlBuilder.Build(statement, Array.Empty<object>(), dbContext.Model);
            var rawCommand = act.Should().NotThrow().Subject;
            formattedCommands.Add(rawCommand.RelationalCommand.CommandText);
        }

        formattedCommands.Should().Contain(sql =>
            sql.Contains("ALTER TABLE venue_spaces ADD COLUMN IF NOT EXISTS presentation_json jsonb NOT NULL DEFAULT '{}'::jsonb;", StringComparison.Ordinal));
        formattedCommands.Should().Contain(sql =>
            sql.Contains("ALTER TABLE event_packages ADD COLUMN IF NOT EXISTS presentation_json jsonb NOT NULL DEFAULT '{}'::jsonb;", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InitializeAsync_WithNoEfMigrations_CreatesSchemaAndRolesIdempotentlyWithoutQueryingMigrationsHistory()
    {
        // Arrange
        var dbPath = CreateTempDbPath();
        var interceptor = new SqlCommandCaptureInterceptor();
        await using var provider = BuildServiceProvider(dbPath, autoMigrate: true, interceptor);

        // Act
        await DatabaseInitializer.InitializeAsync(provider);
        await DatabaseInitializer.InitializeAsync(provider);

        // Assert
        interceptor.Commands.Should().NotContain(
            cmd => cmd.Contains("__EFMigrationsHistory", StringComparison.OrdinalIgnoreCase),
            "when the assembly has zero EF migrations, InitializeAsync should not query __EFMigrationsHistory");

        using var scope = provider.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        (await roleManager.RoleExistsAsync(AppRoles.Administrator)).Should().BeTrue();
        (await roleManager.RoleExistsAsync(AppRoles.VenueAdmin)).Should().BeTrue();
        (await roleManager.RoleExistsAsync(AppRoles.VenueCustomer)).Should().BeTrue();
    }

    [Fact]
    public async Task InitializeAsync_WhenAutoMigrateDisabled_ReturnsImmediatelyWithoutCreatingDatabase()
    {
        // Arrange
        var dbPath = CreateTempDbPath();
        var interceptor = new SqlCommandCaptureInterceptor();
        await using var provider = BuildServiceProvider(dbPath, autoMigrate: false, interceptor);

        // Act
        await DatabaseInitializer.InitializeAsync(provider);

        // Assert
        interceptor.Commands.Should().BeEmpty();
        File.Exists(dbPath).Should().BeFalse();
    }

    private static ServiceProvider BuildServiceProvider(
        string dbPath,
        bool autoMigrate,
        SqlCommandCaptureInterceptor interceptor)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<ITenantContext, TenantContext>();
        services.Configure<DatabaseBootstrapOptions>(opt =>
        {
            opt.AutoMigrateOnStartup = autoMigrate;
            opt.SeedOasisReferenceTenant = false;
            opt.SeedDemoUsers = false;
        });
        services.Configure<MediaStorageOptions>(opt =>
        {
            opt.LocalRootPath = Path.GetTempPath();
        });
        services.AddDbContext<AppDbContext>(opt =>
        {
            opt.UseSqlite($"Data Source={dbPath};Pooling=False");
            opt.AddInterceptors(interceptor);
        });
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>();

        return services.BuildServiceProvider();
    }

    private string CreateTempDbPath()
    {
        var path = Path.Combine(Path.GetTempPath(), $"zerocool-init-{Guid.NewGuid():N}.db");
        _tempFiles.Add(path);
        return path;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var path in _tempFiles)
        {
            if (File.Exists(path))
            {
                try
                {
                    File.Delete(path);
                }
                catch (IOException)
                {
                    // Best-effort temp cleanup.
                }
            }
        }
    }

    private sealed class SqlCommandCaptureInterceptor : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}

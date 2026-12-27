using Bunit;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Layout;
using ZeroCoolVenue.Web.Features.Localization;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Localization;

public sealed class UiStringLocalizerTests : IAsyncLifetime, IAsyncDisposable
{
    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;
    private MutableTimeProvider _timeProvider = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;
        _timeProvider = new MutableTimeProvider(new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero));

        await using var db = new AppDbContext(_dbOptions, new TenantContext());
        await db.Database.EnsureCreatedAsync();
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, _timeProvider, CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await DisposeAsync();
    }

    [Fact]
    public void UiStringDefaults_CoversAllKeysInAllFourLanguagesWithCorrectScripts()
    {
        // Arrange
        UiStringDefaults.AllKeys.Should().NotBeEmpty();

        // Act & Assert
        foreach (var key in UiStringDefaults.AllKeys)
        {
            UiStringDefaults.TryGetBuiltIn("en-US", key, out var enVal).Should().BeTrue($"missing en-US for {key}");
            UiStringDefaults.TryGetBuiltIn("es-US", key, out var esVal).Should().BeTrue($"missing es-US for {key}");
            UiStringDefaults.TryGetBuiltIn("bn", key, out var bnVal).Should().BeTrue($"missing bn for {key}");
            UiStringDefaults.TryGetBuiltIn("ne", key, out var neVal).Should().BeTrue($"missing ne for {key}");

            enVal.Should().NotBeNullOrWhiteSpace();
            esVal.Should().NotBeNullOrWhiteSpace();
            bnVal.Any(c => c is >= '\u0980' and <= '\u09FF').Should().BeTrue($"bn value for '{key}' must use Bengali script");
            neVal.Any(c => c is >= '\u0900' and <= '\u097F').Should().BeTrue($"ne value for '{key}' must use Devanagari script");
        }

        // Exact English storefront parity checks
        UiStringDefaults.GetEnglishDefault(UiStringKeys.FooterContactUs).Should().Be("Contact Us");
        UiStringDefaults.GetEnglishDefault(UiStringKeys.FooterAllRightsReserved).Should().Be("All rights reserved.");
        UiStringDefaults.GetEnglishDefault(UiStringKeys.AccountSignOut).Should().Be("Sign Out");
        UiStringDefaults.GetEnglishDefault(UiStringKeys.TourSubmitBtn).Should().Be("Confirm Private Tour");
        UiStringDefaults.GetEnglishDefault(UiStringKeys.PaymentPayNowBtn).Should().Be("Pay Now");
    }

    [Fact]
    public async Task UiStringLocalizer_RegionalFallbackChain_ResolvesEsHnOverridesThenEsUsThenEnglish()
    {
        // Arrange — add Honduran Spanish (es-HN -> es-US -> en-US) and French Canada (fr-CA -> en-US)
        await using (var db = new AppDbContext(_dbOptions, new TenantContext()))
        {
            db.SupportedLanguages.AddRange(
                new SupportedLanguage
                {
                    Id = Guid.NewGuid(),
                    CultureCode = "es-HN",
                    ParentCultureCode = "es-US",
                    EnglishName = "Spanish (Honduras)",
                    NativeName = "Español (Honduras)",
                    UrlPrefix = "es-hn",
                    IsDefault = false,
                    IsActive = true,
                    SortOrder = 4,
                    CreatedAtUtc = _timeProvider.GetUtcNow()
                },
                new SupportedLanguage
                {
                    Id = Guid.NewGuid(),
                    CultureCode = "fr-CA",
                    ParentCultureCode = null,
                    EnglishName = "French (Canada)",
                    NativeName = "Français (Canada)",
                    UrlPrefix = "fr-ca",
                    IsDefault = false,
                    IsActive = true,
                    SortOrder = 5,
                    CreatedAtUtc = _timeProvider.GetUtcNow()
                });

            db.UiStringTranslations.AddRange(
                new UiStringTranslation
                {
                    Id = Guid.NewGuid(),
                    CultureCode = "es-HN",
                    StringKey = UiStringKeys.FooterContactUs,
                    Value = "Escríbenos",
                    UpdatedAtUtc = _timeProvider.GetUtcNow()
                },
                new UiStringTranslation
                {
                    Id = Guid.NewGuid(),
                    CultureCode = "es-US",
                    StringKey = UiStringKeys.PaymentPayNowBtn,
                    Value = "Pagar Hoy",
                    UpdatedAtUtc = _timeProvider.GetUtcNow()
                });

            await db.SaveChangesAsync();
        }

        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var languageContext = new LanguageContext();
        var factory = new TestDbContextFactory(_dbOptions);
        var localizer = new UiStringLocalizer(factory, languageContext, memoryCache, _timeProvider);

        // Act
        await localizer.PreloadAsync();

        // Assert — es-HN override wins on footer.contact_us
        localizer.Get(UiStringKeys.FooterContactUs, "es-HN").Should().Be("Escríbenos");
        // es-HN inherits es-US DB override on payment.pay_now_btn
        localizer.Get(UiStringKeys.PaymentPayNowBtn, "es-HN").Should().Be("Pagar Hoy");
        // es-HN falls back to built-in es-US on tour.submit_btn
        localizer.Get(UiStringKeys.TourSubmitBtn, "es-HN").Should().Be("Confirmar visita privada");
        // fr-CA with no overrides or built-in table falls back cleanly to en-US
        localizer.Get(UiStringKeys.FooterContactUs, "fr-CA").Should().Be("Contact Us");
        // Unknown language falls back cleanly to en-US
        localizer.Get(UiStringKeys.FooterContactUs, "xx-ZZ").Should().Be("Contact Us");
    }

    [Fact]
    public async Task UpsertUiStringAsync_SavesOverrideAndClearingRevertsToBuiltInFallbackImmediately()
    {
        // Arrange
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var languageContext = new LanguageContext();
        var factory = new TestDbContextFactory(_dbOptions);
        var localizer = new UiStringLocalizer(factory, languageContext, memoryCache, _timeProvider);

        await localizer.PreloadAsync();
        localizer.Get(UiStringKeys.FooterContactUs, "es-US").Should().Be("Contáctanos");

        // Act — save custom DB override
        var saveResult = await localizer.UpsertUiStringAsync(
            new UpsertUiStringRequest("es-US", UiStringKeys.FooterContactUs, "Comunícate con Nosotros"));

        // Assert
        saveResult.Succeeded.Should().BeTrue();
        saveResult.Value!.EffectiveValue.Should().Be("Comunícate con Nosotros");
        saveResult.Value.ResolvedFromCulture.Should().Be("es-US");
        localizer.Get(UiStringKeys.FooterContactUs, "es-US").Should().Be("Comunícate con Nosotros");

        // Act — clear override with whitespace
        var clearResult = await localizer.UpsertUiStringAsync(
            new UpsertUiStringRequest("es-US", UiStringKeys.FooterContactUs, "   "));

        // Assert — row removed and built-in Spanish restored
        clearResult.Succeeded.Should().BeTrue();
        clearResult.Value!.OverrideValue.Should().BeNull();
        clearResult.Value.EffectiveValue.Should().Be("Contáctanos");
        localizer.Get(UiStringKeys.FooterContactUs, "es-US").Should().Be("Contáctanos");

        var entriesResult = await localizer.GetUiStringsForCultureAsync("es-US");
        entriesResult.Succeeded.Should().BeTrue();
        entriesResult.Value!.Should().Contain(e => e.Key == UiStringKeys.FooterContactUs && e.OverrideValue == null && e.EffectiveValue == "Contáctanos");
    }

    private sealed class TestDbContextFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, new TenantContext());
        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class MutableTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => startUtc;
    }
}

public sealed class UiStringPublicChromeUiTests : TestContext
{
    [Theory]
    [InlineData("en-US", "Contact Us", "All rights reserved.", "Sign Out", "Return to Home")]
    [InlineData("es-US", "Contáctanos", "Todos los derechos reservados.", "Cerrar sesión", "Volver al inicio")]
    [InlineData("bn", "যোগাযোগ করুন", "সর্বস্বত্ব সংরক্ষিত।", "সাইন আউট", "হোমে ফিরে যান")]
    [InlineData("ne", "सम्पर्क गर्नुहोस्", "सबै अधिकार सुरक्षित।", "साइन आउट", "गृह पृष्ठमा फर्कनुहोस्")]
    public void PublicChromeComponents_RenderLocalizedChromeStrings_WithoutAutoTranslatingVenueContent(
        string cultureCode,
        string expectedContactHeading,
        string expectedRights,
        string expectedSignOut,
        string expectedReturnHome)
    {
        // Arrange
        var localizer = Substitute.For<IUiStringLocalizer>();
        localizer[Arg.Any<string>()].Returns(call =>
        {
            var key = call.Arg<string>();
            return UiStringDefaults.TryGetBuiltIn(cultureCode, key, out var val)
                ? val
                : UiStringDefaults.GetEnglishDefault(key);
        });
        localizer.Format(Arg.Any<string>(), Arg.Any<object[]>()).Returns(call =>
        {
            var key = call.Arg<string>();
            var args = call.Arg<object[]>();
            var template = UiStringDefaults.TryGetBuiltIn(cultureCode, key, out var val)
                ? val
                : UiStringDefaults.GetEnglishDefault(key);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, args);
        });

        Services.AddSingleton(localizer);

        // Act & Assert — SiteFooter keeps venue-provided name & description untouched while translating chrome
        var footerCut = RenderComponent<SiteFooter>(p => p
            .Add(x => x.VenueName, "Oasis Grand Hall")
            .Add(x => x.FooterDescription, "Venue-provided English description")
            .Add(x => x.AddressLine, "6009 Northwest Expy")
            .Add(x => x.CityStateZip, "Oklahoma City, OK 73132"));

        footerCut.Markup.Should().Contain(expectedContactHeading);
        footerCut.Markup.Should().Contain(expectedRights);
        footerCut.Markup.Should().Contain("Oasis Grand Hall");
        footerCut.Markup.Should().Contain("Venue-provided English description");

        // Act & Assert — AccountPanel translates Sign Out
        var accountCut = RenderComponent<AccountPanel>(p => p
            .Add(x => x.User, new AccountMenuUser("Alex Rivera", "alex@example.com", "Customer", "/portal", "My Portal")));
        accountCut.Markup.Should().Contain(expectedSignOut);

        // Act & Assert — PageNotFound translates chrome
        var notFoundCut = RenderComponent<PageNotFound>();
        notFoundCut.Markup.Should().Contain(expectedReturnHome);
    }

    [Fact]
    public void AvailabilityPage_WhenSpanishActive_TranslatesChromeLabelsAndButtons()
    {
        // Arrange
        var pipelineService = Substitute.For<IPipelineService>();
        pipelineService.CheckDateAvailabilityAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(PipelineResult.Ok(new DateAvailabilityResponse(
                new DateOnly(2027, 6, 12),
                IsAvailable: true,
                UnavailableReason: null,
                NearbyAvailableDates: [],
                TimeZoneId: "America/Chicago")));

        var catalogService = Substitute.For<IStorefrontCatalogService>();
        catalogService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "none"));

        var localizer = Substitute.For<IUiStringLocalizer>();
        localizer[Arg.Any<string>()].Returns(call =>
        {
            var key = call.Arg<string>();
            return UiStringDefaults.TryGetBuiltIn("es-US", key, out var val)
                ? val
                : UiStringDefaults.GetEnglishDefault(key);
        });

        Services.AddSingleton(pipelineService);
        Services.AddSingleton(catalogService);
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton(localizer);

        // Act
        var cut = RenderComponent<Availability>();

        // Assert
        cut.Markup.Should().Contain("Verificar disponibilidad de fecha");
        cut.Markup.Should().Contain("Verificar disponibilidad");
        cut.Markup.Should().Contain("Enviar solicitud");
    }
}

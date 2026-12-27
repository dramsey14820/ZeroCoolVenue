using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class SuperAdminLanguagesUiTests : TestContext
{
    private static readonly DateTimeOffset SampleUtc = new(2026, 12, 26, 19, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SuperAdminLanguages_RendersFallbackChainsContentCounts_DisablesDeleteWithContent_AndAddsLanguage()
    {
        // Arrange
        var enId = Guid.NewGuid();
        var esId = Guid.NewGuid();
        var hnId = Guid.NewGuid();

        IReadOnlyList<PlatformLanguageSummaryDto> initial =
        [
            new(enId, "en-US", null, "English (US)", "English", string.Empty, true, true, 0, 0, 0, SampleUtc),
            new(esId, "es-US", null, "Spanish (US)", "Español", "es", false, true, 1, 4, 2, SampleUtc)
        ];

        var createdHn = new PlatformLanguageSummaryDto(
            hnId, "es-HN", "es-US", "Spanish (Honduras)", "Español (Honduras)", "es-hn", false, true, 2, 0, 0, SampleUtc);

        IReadOnlyList<PlatformLanguageSummaryDto> afterCreate = [initial[0], initial[1], createdHn];

        var languageService = Substitute.For<IPlatformLanguageService>();
        languageService.GetLanguagesAsync(Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(initial), PlatformResult.Ok(afterCreate));
        languageService.CreateLanguageAsync(Arg.Any<CreateSupportedLanguageRequest>(), Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(createdHn, 201));

        var uiLocalizer = Substitute.For<IUiStringLocalizer>();
        Services.AddSingleton(languageService);
        Services.AddSingleton(uiLocalizer);
        JSInterop.SetupVoid("zeroCoolScrollToElement", "salang-strings-section");

        // Act
        var cut = RenderComponent<SuperAdminLanguages>();

        // Assert — es-US has content so Delete is disabled
        cut.Find("[data-testid='salang-content-count-es-US']").TextContent.Should().Be("4");
        cut.Find("[data-testid='salang-delete-es-US']").HasAttribute("disabled").Should().BeTrue();
        cut.FindAll("[data-testid='salang-toggle-en-US']").Should().BeEmpty();

        // Act — fill Add Language form for es-HN and submit
        cut.Find("[data-testid='salang-input-culture']").Change("es-HN");
        cut.Find("[data-testid='salang-input-parent']").Change("es-US");
        cut.Find("[data-testid='salang-input-english']").Change("Spanish (Honduras)");
        cut.Find("[data-testid='salang-input-native']").Change("Español (Honduras)");
        cut.Find("[data-testid='salang-input-prefix']").Change("es-hn");
        cut.Find("[data-testid='salang-add-form']").Submit();

        // Assert
        languageService.Received(1).CreateLanguageAsync(
            Arg.Is<CreateSupportedLanguageRequest>(r =>
                r.CultureCode == "es-HN"
                && r.ParentCultureCode == "es-US"
                && r.UrlPrefix == "es-hn"),
            Arg.Any<CancellationToken>());

        cut.Find("[data-testid='salang-chain-es-HN']").TextContent.Should().Contain("es-HN").And.Contain("es-US").And.Contain("en-US");
        cut.Find("[data-testid='salang-delete-es-HN']").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void SuperAdminLanguages_DeactivatesLanguage_AndSavesUiChromeStringOverride()
    {
        // Arrange
        var hnId = Guid.NewGuid();
        var activeHn = new PlatformLanguageSummaryDto(
            hnId, "es-HN", "es-US", "Spanish (Honduras)", "Español (Honduras)", "es-hn", false, true, 2, 1, 0, SampleUtc);
        var inactiveHn = activeHn with { IsActive = false };

        var languageService = Substitute.For<IPlatformLanguageService>();
        languageService.GetLanguagesAsync(Arg.Any<CancellationToken>())
            .Returns(
                PlatformResult.Ok<IReadOnlyList<PlatformLanguageSummaryDto>>([activeHn]),
                PlatformResult.Ok<IReadOnlyList<PlatformLanguageSummaryDto>>([activeHn]),
                PlatformResult.Ok<IReadOnlyList<PlatformLanguageSummaryDto>>([inactiveHn]));
        languageService.SetLanguageStatusAsync(hnId, Arg.Any<SetLanguageStatusRequest>(), Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(inactiveHn));

        IReadOnlyList<UiStringEntryDto> entries =
        [
            new(UiStringKeys.FooterContactUs, "footer", "Contact Us", null, null, "Contáctanos", "es-US")
        ];
        IReadOnlyList<UiStringEntryDto> updatedEntries =
        [
            new(UiStringKeys.FooterContactUs, "footer", "Contact Us", null, "Escríbenos", "Escríbenos", "es-HN")
        ];

        var uiLocalizer = Substitute.For<IUiStringLocalizer>();
        uiLocalizer.GetUiStringsForCultureAsync("es-HN", Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok(entries), LocalizationResult.Ok(updatedEntries));
        uiLocalizer.UpsertUiStringAsync(Arg.Any<UpsertUiStringRequest>(), Arg.Any<CancellationToken>())
            .Returns(LocalizationResult.Ok(updatedEntries[0]));

        Services.AddSingleton(languageService);
        Services.AddSingleton(uiLocalizer);
        JSInterop.SetupVoid("zeroCoolScrollToElement", "salang-strings-section");

        // Act — open UI strings panel, save override, then deactivate language
        var cut = RenderComponent<SuperAdminLanguages>();
        cut.Find("[data-testid='salang-strings-btn-es-HN']").Click();
        cut.Find($"[data-testid='salang-str-resolved-{UiStringKeys.FooterContactUs}']").TextContent.Should().Be("es-US");

        cut.Find($"[data-testid='salang-str-input-{UiStringKeys.FooterContactUs}']").Input("Escríbenos");
        cut.Find($"[data-testid='salang-str-save-{UiStringKeys.FooterContactUs}']").Click();

        uiLocalizer.Received(1).UpsertUiStringAsync(
            Arg.Is<UpsertUiStringRequest>(r =>
                r.CultureCode == "es-HN"
                && r.StringKey == UiStringKeys.FooterContactUs
                && r.Value == "Escríbenos"),
            Arg.Any<CancellationToken>());

        cut.Find($"[data-testid='salang-str-resolved-{UiStringKeys.FooterContactUs}']").TextContent.Should().Be("es-HN");

        cut.Find("[data-testid='salang-toggle-es-HN']").Click();

        // Assert
        languageService.Received(1).SetLanguageStatusAsync(
            hnId,
            Arg.Is<SetLanguageStatusRequest>(r => !r.IsActive),
            Arg.Any<CancellationToken>());
        cut.Find("[data-testid='salang-status-es-HN']").TextContent.Should().Contain("Inactive");
    }
}

using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

namespace ZeroCoolVenue.Tests.Features.Setup;

public sealed class Slice107SetupChecklistUiTests : TestContext
{
    private static SetupChecklistSummaryDto CreateSampleChecklist(
        string addonsStatus = SetupStepStatuses.NotStarted,
        bool canRequestGoLive = false)
    {
        var steps = new List<SetupStepItemDto>
        {
            new(SetupStepKeys.VenueBasics, "Venue Basics", "Confirm name, address, phone, and timezone.", SetupStepClassifications.Required, SetupStepStatuses.Complete, 5, 10, SetupDependencyFeatures.None, SetupCompletionSources.Automatic, DateTimeOffset.UtcNow, null, "/admin", "Review Basics", false, false, true, "All basics filled in."),
            new(SetupStepKeys.Packages, "Packages & Pricing", "Add at least one real bookable package.", SetupStepClassifications.Required, SetupStepStatuses.NotStarted, 10, 40, SetupDependencyFeatures.None, null, null, null, "/admin/catalog", "Add Packages", false, false, true, "No real active packages yet."),
            new(SetupStepKeys.AddOns, "Optional Extras & Add-Ons", "Add venue-owned extras like linens or lighting.", SetupStepClassifications.Recommended, addonsStatus, 5, 50, SetupDependencyFeatures.None, null, null, null, "/admin/catalog", "Add Extras", true, false, true, null),
            new(SetupStepKeys.PhotosLogo, "Venue Logo", "Upload an optional venue logo.", SetupStepClassifications.Optional, SetupStepStatuses.NotStarted, 3, 38, SetupDependencyFeatures.None, null, null, null, "/admin/design", "Upload Logo", false, false, false, null),
            new(SetupStepKeys.ReviewGoLive, "Review & Go Live", "Preview your site and request go-live.", SetupStepClassifications.Required, canRequestGoLive ? SetupStepStatuses.NotStarted : SetupStepStatuses.Blocked, 5, 100, SetupDependencyFeatures.None, null, null, canRequestGoLive ? null : "Complete all required steps first.", "/admin/versions", "Review & Go Live", false, true, true, null)
        };

        return new SetupChecklistSummaryDto(
            TenantId: Guid.NewGuid(),
            VenueName: "Cedar Creek Hall",
            VenueSlug: "cedar-creek-hall",
            State: SetupProgressStates.InSetup,
            IsSitePublished: false,
            ProgressPercent: addonsStatus == SetupStepStatuses.Skipped ? 50 : 25,
            CompletedApplicableCount: addonsStatus == SetupStepStatuses.Skipped ? 2 : 1,
            TotalApplicableCount: 4,
            RequiredRemainingCount: 2,
            RecommendedRemainingCount: addonsStatus == SetupStepStatuses.Skipped ? 0 : 1,
            CanRequestGoLive: canRequestGoLive,
            IsOwner: true,
            CanEdit: true,
            HasActiveDoneForYou: false,
            EffectiveGoLiveGateMode: GoLiveGateModes.FirstGoLiveOnly,
            RecommendedNextStepKey: SetupStepKeys.Packages,
            RecommendedNextStepTitle: "Packages & Pricing",
            RecommendedNextStepRoute: "/admin/catalog",
            LastActivityAtUtc: DateTimeOffset.UtcNow,
            GoLiveAtUtc: null,
            Steps: steps);
    }

    [Fact]
    public void VenueAdminSetup_RendersProgressGroupedSteps_AndInvokesSkipOnRecommendedStep()
    {
        var checklistService = Substitute.For<ISetupChecklistService>();
        var initial = CreateSampleChecklist(addonsStatus: SetupStepStatuses.NotStarted);
        var skipped = CreateSampleChecklist(addonsStatus: SetupStepStatuses.Skipped);

        checklistService.GetChecklistAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(initial));
        checklistService.SkipRecommendedStepAsync(SetupStepKeys.AddOns, Arg.Any<SkipSetupStepRequest?>(), Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(skipped));

        Services.AddSingleton(checklistService);

        var cut = RenderComponent<VenueAdminSetup>();

        cut.Find("[data-testid='setup-venue-name']").TextContent.Should().Contain("Cedar Creek Hall");
        cut.Find("[data-testid='setup-progress-percent']").TextContent.Should().Contain("25%");
        cut.Find("[data-testid='setup-continue-cta']").GetAttribute("href").Should().Be("/admin/catalog");
        cut.Find("[data-testid='setup-preview-link']").GetAttribute("href").Should().Be("/?preview=true");

        cut.Find("[data-testid='setup-group-required']").TextContent.Should().Contain("Packages & Pricing");
        cut.Find("[data-testid='setup-group-recommended']").TextContent.Should().Contain("Optional Extras & Add-Ons");
        cut.Find("[data-testid='setup-group-optional']").TextContent.Should().Contain("Venue Logo");

        // Skip Recommended step
        cut.Find($"[data-testid='setup-skip-{SetupStepKeys.AddOns}']").Click();

        checklistService.Received(1).SkipRecommendedStepAsync(
            SetupStepKeys.AddOns,
            Arg.Any<SkipSetupStepRequest?>(),
            Arg.Any<CancellationToken>());
        cut.Find("[data-testid='setup-progress-percent']").TextContent.Should().Contain("50%");
    }

    [Fact]
    public void VenueAdminNav_IncludesSetupChecklistLink()
    {
        Services.AddSingleton(Substitute.For<ISetupChecklistService>());

        var cut = RenderComponent<VenueAdminNav>();

        cut.Find("[data-testid='venue-admin-nav']").InnerHtml.Should().Contain("/admin/setup");
    }

    [Fact]
    public void Login_RedirectsVenueAdminToSetupChecklist_WhenResumeInfoIndicatesUnpublishedSetup()
    {
        var authService = Substitute.For<IAuthService>();
        var themeService = Substitute.For<ITenantThemeService>();
        var checklistService = Substitute.For<ISetupChecklistService>();

        authService.LoginAsync(Arg.Any<LoginRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AuthResult(
                Succeeded: true,
                StatusCode: 200,
                ErrorMessage: null,
                User: new AuthUserResponse(
                    Guid.NewGuid(),
                    "owner@cedarcreekhall.com",
                    "Jordan Owner",
                    Guid.NewGuid(),
                    [AppRoles.VenueAdmin])));

        themeService.GetCurrentThemeAsync(Arg.Any<CancellationToken>())
            .Returns(new TenantThemeSnapshot(
                VenueName: "Cedar Creek Hall",
                Tagline: "Modern Event Venue",
                PrimaryColor: "#093d2f",
                SecondaryColor: "#faf7f2",
                AccentColor: "#a98754",
                TextColor: "#000000",
                HeadingFont: "Cormorant Garamond",
                BodyFont: "Inter",
                IsPlatformRoot: false));

        checklistService.GetResumeInfoAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(new SetupResumeInfoDto(
                ShouldLandOnSetup: true,
                State: SetupProgressStates.InSetup,
                ProgressPercent: 25,
                NextStepKey: SetupStepKeys.Packages,
                NextStepTitle: "Packages & Pricing",
                NextStepRoute: "/admin/setup")));

        Services.AddSingleton(authService);
        Services.AddSingleton(themeService);
        Services.AddSingleton(checklistService);

        var nav = Services.GetRequiredService<NavigationManager>();
        var cut = RenderComponent<Login>();

        cut.Find("#login-email").Change("owner@cedarcreekhall.com");
        cut.Find("#login-password").Change("VenueOwnerPass123!");
        cut.Find("form").Submit();

        nav.Uri.Should().EndWith("/admin/setup");
    }
}

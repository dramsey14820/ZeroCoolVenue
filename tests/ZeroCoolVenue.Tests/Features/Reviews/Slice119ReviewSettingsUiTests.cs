using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;

namespace ZeroCoolVenue.Tests.Features.Reviews;

public sealed class Slice119ReviewSettingsUiTests : TestContext
{
    private static readonly Guid SampleTenantId = Guid.Parse("11111111-1111-1111-1111-111111111119");

    private static VenueReviewSettingsResponse CreateDefaultSettings(
        bool enabled = false,
        int requestDelayDays = 2,
        bool reminderEnabled = true,
        int reminderDelayDays = 7,
        int tokenExpiryDays = 30,
        bool autoPublish = false,
        bool photosAllowed = false,
        bool hideWhenEmpty = true,
        bool showAggregateRating = true,
        bool showRatingDistribution = true,
        bool isPersisted = false) =>
        new(
            TenantId: SampleTenantId,
            IsPersisted: isPersisted,
            Enabled: enabled,
            RequestDelayDays: requestDelayDays,
            ReminderEnabled: reminderEnabled,
            ReminderDelayDays: reminderDelayDays,
            TokenExpiryDays: tokenExpiryDays,
            AutoPublish: autoPublish,
            PhotosAllowed: photosAllowed,
            HideWhenEmpty: hideWhenEmpty,
            ShowAggregateRating: showAggregateRating,
            ShowRatingDistribution: showRatingDistribution,
            MinRequestDelayDays: 0,
            MaxRequestDelayDays: 14,
            MinTokenExpiryDays: 7,
            MaxTokenExpiryDays: 90,
            RetentionMonths: 12,
            UpdatedAtUtc: isPersisted ? new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero) : null);

    [Fact]
    public void DisabledDefaultSettings_LoadsPolicyBoundsNavLinkHonestyNotice_AndExcludesGatingOrRatingThresholds()
    {
        // Arrange
        var service = Substitute.For<IReviewSettingsService>();
        service.GetSettingsAsync(Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(CreateDefaultSettings()));
        Services.AddSingleton(service);

        // Act
        var cut = RenderComponent<VenueAdminReviewSettings>();

        // Assert
        cut.Find("[data-testid='venue-admin-reviews-settings-hero']").Should().NotBeNull();
        cut.Find("[data-testid='reviews-status-badge']").TextContent.Should().Contain("Disabled");

        cut.Find("input#rev-enabled").HasAttribute("checked").Should().BeFalse();
        cut.Find("input#rev-request-delay").GetAttribute("value").Should().Be("2");
        cut.Find("input#rev-reminder-enabled").HasAttribute("checked").Should().BeTrue();
        cut.Find("input#rev-reminder-delay").GetAttribute("value").Should().Be("7");
        cut.Find("input#rev-token-expiry").GetAttribute("value").Should().Be("30");
        cut.Find("input#rev-auto-publish").HasAttribute("checked").Should().BeFalse();
        cut.Find("input#rev-photos-allowed").HasAttribute("checked").Should().BeFalse();
        cut.Find("input#rev-hide-empty").HasAttribute("checked").Should().BeTrue();
        cut.Find("input#rev-show-aggregate").HasAttribute("checked").Should().BeTrue();
        cut.Find("input#rev-show-distribution").HasAttribute("checked").Should().BeTrue();

        // Policy bounds & retention surfaced
        cut.Markup.Should().Contain("0");
        cut.Markup.Should().Contain("14");
        cut.Markup.Should().Contain("12");

        // Nav link present in VenueAdminNav
        var navLink = cut.Find("[data-testid='reviews-nav-link']");
        navLink.GetAttribute("href").Should().Be("/admin/reviews/settings");
        cut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(14);

        // Honesty & legal policy notice
        var notice = cut.Find("[data-testid='reviews-honesty-notice']");
        notice.GetAttribute("role").Should().Be("note");
        notice.TextContent.Should().Contain("review gating");
        notice.TextContent.Should().Contain("never edited");
        notice.TextContent.Should().ContainEquivalentOf("manual testimonials");
        notice.TextContent.Should().Contain("do not guarantee");
        notice.TextContent.Should().Contain("not legal advice");

        // Hard honesty rule: no minimum-rating threshold or review-gating input exists
        var formInputsAndLabels = string.Join(" ", cut.FindAll("[data-testid='reviews-settings-form'] label, [data-testid='reviews-settings-form'] input, [data-testid='reviews-settings-form'] select")
            .Select(el => $"{el.GetAttribute("id")} {el.GetAttribute("name")} {el.TextContent}"));
        formInputsAndLabels.Should().NotContainEquivalentOf("minrating");
        formInputsAndLabels.Should().NotContainEquivalentOf("minimum rating");
        formInputsAndLabels.Should().NotContainEquivalentOf("threshold");
        formInputsAndLabels.Should().NotContainEquivalentOf("pre-screen");
    }

    [Fact]
    public void SavingValidUpdatedSettings_CallsUpdateSettingsAsync_AndUpdatesStatusAndBanner()
    {
        // Arrange
        var service = Substitute.For<IReviewSettingsService>();
        service.GetSettingsAsync(Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(CreateDefaultSettings()));

        var updated = CreateDefaultSettings(
            enabled: true,
            requestDelayDays: 3,
            photosAllowed: true,
            isPersisted: true);

        service.UpdateSettingsAsync(Arg.Any<UpdateVenueReviewSettingsRequest>(), Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(updated));
        Services.AddSingleton(service);

        var cut = RenderComponent<VenueAdminReviewSettings>();

        // Act
        cut.Find("input#rev-enabled").Change(true);
        cut.Find("input#rev-request-delay").Change("3");
        cut.Find("input#rev-photos-allowed").Change(true);
        cut.Find("[data-testid='reviews-settings-form']").Submit();

        // Assert
        service.Received(1).UpdateSettingsAsync(
            Arg.Is<UpdateVenueReviewSettingsRequest>(r =>
                r.Enabled
                && r.RequestDelayDays == 3
                && r.ReminderEnabled
                && r.ReminderDelayDays == 7
                && r.TokenExpiryDays == 30
                && !r.AutoPublish
                && r.PhotosAllowed
                && r.HideWhenEmpty
                && r.ShowAggregateRating
                && r.ShowRatingDistribution),
            Arg.Any<CancellationToken>());

        cut.Find("[data-testid='reviews-status-badge']").TextContent.Should().Contain("Enabled");
        var statusBanner = cut.Find("[data-testid='reviews-status-banner']");
        statusBanner.GetAttribute("role").Should().Be("status");
        statusBanner.TextContent.Should().Contain("saved");
    }

    [Fact]
    public void ServiceErrorOnSave_ShowsErrorAlert_AndPreservesEnteredValues()
    {
        // Arrange
        var service = Substitute.For<IReviewSettingsService>();
        service.GetSettingsAsync(Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Ok(CreateDefaultSettings()));
        service.UpdateSettingsAsync(Arg.Any<UpdateVenueReviewSettingsRequest>(), Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Fail<VenueReviewSettingsResponse>(
                400,
                "ReminderDelayDays must be greater than RequestDelayDays."));
        Services.AddSingleton(service);

        var cut = RenderComponent<VenueAdminReviewSettings>();

        // Act
        cut.Find("input#rev-request-delay").Change("10");
        cut.Find("input#rev-reminder-delay").Change("5");
        cut.Find("[data-testid='reviews-settings-form']").Submit();

        // Assert
        var errorBanner = cut.Find("[data-testid='reviews-error-banner']");
        errorBanner.GetAttribute("role").Should().Be("alert");
        errorBanner.TextContent.Should().Contain("ReminderDelayDays must be greater than RequestDelayDays.");

        cut.Find("input#rev-request-delay").GetAttribute("value").Should().Be("10");
        cut.Find("input#rev-reminder-delay").GetAttribute("value").Should().Be("5");
        cut.Find("[data-testid='reviews-status-badge']").TextContent.Should().Contain("Disabled");
    }

    [Fact]
    public void ServiceFailureOnInitialLoad_DisplaysErrorAlert_AndOmitsForm()
    {
        // Arrange
        var service = Substitute.For<IReviewSettingsService>();
        service.GetSettingsAsync(Arg.Any<CancellationToken>())
            .Returns(ReviewResult.Fail<VenueReviewSettingsResponse>(
                403,
                "You do not have permission to manage review settings."));
        Services.AddSingleton(service);

        // Act
        var cut = RenderComponent<VenueAdminReviewSettings>();

        // Assert
        var errorBanner = cut.Find("[data-testid='reviews-error-banner']");
        errorBanner.GetAttribute("role").Should().Be("alert");
        errorBanner.TextContent.Should().Contain("You do not have permission to manage review settings.");
        cut.FindAll("[data-testid='reviews-settings-form']").Should().BeEmpty();
    }

    [Fact]
    public void VenueAdminNav_WithoutReviewService_Preserves13Links_AndWithReviewService_AddsReviewsLinkWithVenueSlug()
    {
        // Arrange & Act: without IReviewSettingsService registered
        var baselineCut = RenderComponent<VenueAdminNav>();

        // Assert: existing 13-link contract preserved
        baselineCut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(13);
        baselineCut.FindAll("[data-testid='reviews-nav-link']").Should().BeEmpty();

        // Arrange & Act: with IReviewSettingsService registered + active venue slug in URL
        using var ctxWithReviews = new TestContext();
        ctxWithReviews.Services.AddSingleton(Substitute.For<IReviewSettingsService>());
        var navManager = ctxWithReviews.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        navManager.NavigateTo("http://localhost/admin/reviews/settings?venue=grand-oak");

        var withReviewsCut = ctxWithReviews.RenderComponent<VenueAdminNav>();

        // Assert
        withReviewsCut.Find("[data-testid='venue-admin-nav']").QuerySelectorAll("a").Should().HaveCount(14);
        var link = withReviewsCut.Find("[data-testid='reviews-nav-link']");
        link.GetAttribute("href").Should().Be("/admin/reviews/settings?venue=grand-oak");
    }
}

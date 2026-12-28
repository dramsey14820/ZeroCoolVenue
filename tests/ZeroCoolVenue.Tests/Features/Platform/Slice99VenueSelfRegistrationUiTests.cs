using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Platform;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;
using ZeroCoolVenue.Shared.UI.Layout;

namespace ZeroCoolVenue.Tests.Features.Platform;

public sealed class Slice99VenueSelfRegistrationUiTests : TestContext
{
    [Fact]
    public void PlatformLanding_AndPlatformHeader_ExposeRegisterYourVenueLinks()
    {
        // Act
        var landingCut = RenderComponent<PlatformLanding>();
        var headerCut = RenderComponent<PlatformHeader>(p => p.Add(h => h.CurrentPath, "/"));

        // Assert
        landingCut.Find("[data-testid='platform-register-venue-cta']").GetAttribute("href")
            .Should().Be("/register-venue");
        headerCut.Find("[data-testid='platform-header-register-venue']").GetAttribute("href")
            .Should().Be("/register-venue");
    }

    [Fact]
    public void RegisterVenue_ChecksSlugAvailabilityAndShowsOnboardingConfirmationOnSuccess()
    {
        // Arrange
        var registrationService = Substitute.For<IVenueSelfRegistrationService>();
        var now = new DateTimeOffset(2026, 12, 1, 18, 0, 0, TimeSpan.Zero);

        registrationService.CheckSlugAvailabilityAsync("emerald-gardens", Arg.Any<CancellationToken>())
            .Returns(VenueSelfRegistrationResult.Ok(new SlugAvailabilityResponse(
                NormalizedSlug: "emerald-gardens",
                SubdomainHost: "emerald-gardens.zerocoolvenue.com",
                IsAvailable: true,
                Reason: null)));

        registrationService.RegisterVenueAsync(Arg.Any<RegisterVenueRequest>(), Arg.Any<CancellationToken>())
            .Returns(VenueSelfRegistrationResult.Ok(new VenueSelfRegistrationResponse(
                TenantId: Guid.NewGuid(),
                VenueName: "Emerald Gardens Estate",
                Slug: "emerald-gardens",
                SubdomainHost: "emerald-gardens.zerocoolvenue.com",
                AdminUrl: "https://emerald-gardens.zerocoolvenue.com/admin",
                OwnerUserId: Guid.NewGuid(),
                OwnerEmail: "taylor@emeraldgardens.com",
                IsSitePublished: false,
                Subscription: new VenueSubscriptionDto(
                    Id: Guid.NewGuid(),
                    TenantId: Guid.NewGuid(),
                    BillingOwnerUserId: Guid.NewGuid(),
                    BillingMode: SaasBillingModes.PerVenue,
                    PlanCode: "standard-venue",
                    Status: VenueSubscriptionStatuses.Trialing,
                    MonthlyPriceCents: 19900,
                    Currency: "usd",
                    Provider: "Stub",
                    ExternalSubscriptionId: "sub_zcv_emerald",
                    CurrentPeriodStartUtc: now,
                    CurrentPeriodEndUtc: now.AddMonths(1),
                    LapsedAtUtc: null,
                    CreatedAtUtc: now,
                    UpdatedAtUtc: now)), 201));

        Services.AddSingleton(registrationService);

        var cut = RenderComponent<RegisterVenue>();

        // Act 1: Enter venue name -> auto-suggests slug, edit to emerald-gardens and check availability
        cut.Find("input#venue-name").Input("Emerald Gardens Estate");
        cut.Find("input#venue-slug").Change("emerald-gardens");
        cut.Find("[data-testid='check-slug-btn']").Click();

        cut.Find("[data-testid='slug-availability-status']").TextContent
            .Should().Contain("emerald-gardens.zerocoolvenue.com is available");

        // Act 2: Complete owner credentials, accept terms, and submit
        cut.Find("input#owner-full-name").Change("Taylor Brooks");
        cut.Find("input#owner-email").Change("taylor@emeraldgardens.com");
        cut.Find("input#owner-password").Change("VenueOwnerPass123!");
        cut.Find("input#owner-confirm-password").Change("VenueOwnerPass123!");
        cut.Find("input#venue-accept-terms").Change(true);
        cut.Find("form.register-venue__form").Submit();

        // Assert: Onboarding confirmation renders subdomain, Draft status, Trial subscription, and Admin link
        cut.Find("[data-testid='venue-registration-success']").Should().NotBeNull();
        cut.Find("[data-testid='registered-subdomain']").TextContent.Should().Contain("emerald-gardens.zerocoolvenue.com");
        cut.Find("[data-testid='registered-site-status']").TextContent.Should().Contain("Draft");
        cut.Find("[data-testid='registered-subscription-status']").TextContent.Should().Contain(VenueSubscriptionStatuses.Trialing);
        cut.Find("[data-testid='registered-admin-link']").GetAttribute("href")
            .Should().Be("https://emerald-gardens.zerocoolvenue.com/admin");
    }
}

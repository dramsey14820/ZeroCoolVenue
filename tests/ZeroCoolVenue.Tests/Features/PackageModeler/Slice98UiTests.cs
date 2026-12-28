using System.Security.Claims;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.PackageModeler;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Portal;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Tours;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Tests.Features.PackageModeler;

public sealed class Slice98UiTests : TestContext
{
    private static readonly Guid SpaceId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid PackageId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid OfferingId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public void BookTour_WhenAnonymousVisitorSubmits_ShowsGuidedSelfRegistrationPreservingSlotAndDetails()
    {
        // Arrange
        this.AddTestAuthorization(); // Anonymous
        var tourService = Substitute.For<ITourBookingService>();
        var storefrontService = Substitute.For<IStorefrontCatalogService>();

        tourService.GetAvailableSlotsAsync(Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(TourResult.Ok(CreateMondaySlots()));
        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Not needed"));

        Services.AddSingleton(tourService);
        Services.AddSingleton(storefrontService);
        Services.AddSingleton(TimeProvider.System);

        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/book-a-tour?date=2026-12-07");

        var cut = RenderComponent<BookTour>();
        cut.Find("[data-testid='tour-auth-callout']").Should().NotBeNull();

        cut.Find("input#guest-name").Change("Jordan Avery");
        cut.Find("input#guest-email").Change("jordan@example.com");
        cut.Find("input#event-type").Change("Wedding");

        // Act
        cut.Find("form.booking-form").Submit();

        // Assert: Did NOT book anonymously; shows guided registration links carrying slot + details
        tourService.DidNotReceiveWithAnyArgs().BookTourAsync(default!, default);
        cut.Find("[data-testid='tour-guided-registration']").Should().NotBeNull();
        var registerHref = cut.Find("[data-testid='tour-guided-register-link']").GetAttribute("href");
        var loginHref = cut.Find("[data-testid='tour-guided-login-link']").GetAttribute("href");

        registerHref.Should().StartWith("/register?ReturnUrl=");
        registerHref.Should().Contain("fullName=Jordan%20Avery");
        registerHref.Should().Contain("email=jordan%40example.com");
        registerHref.Should().Contain("resume%3D1");
        loginHref.Should().StartWith("/login?ReturnUrl=");
        loginHref.Should().Contain("email=jordan%40example.com");
    }

    [Fact]
    public void RegisterPage_PrefillsFullNameAndEmailFromQueryParameters()
    {
        // Arrange
        var authService = Substitute.For<IAuthService>();
        Services.AddSingleton(authService);
        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("http://localhost/register?ReturnUrl=%2Fbook-a-tour%3Fresume%3D1&fullName=Jordan%20Avery&email=jordan%40example.com");

        // Act
        var cut = RenderComponent<Register>();

        // Assert
        cut.Find("input#register-fullname").GetAttribute("value").Should().Be("Jordan Avery");
        cut.Find("input#register-email").GetAttribute("value").Should().Be("jordan@example.com");
        cut.Find(".auth-footer a").GetAttribute("href").Should().Contain("ReturnUrl=%2Fbook-a-tour");
    }

    [Fact]
    public void PaymentPage_WhenAnonymous_OffersBothSignInAndCreateAccountWithReturnUrl()
    {
        // Arrange
        this.AddTestAuthorization();
        var paymentService = Substitute.For<IPaymentService>();
        var storefrontService = Substitute.For<IStorefrontCatalogService>();
        paymentService.GetPublicPolicyAsync(Arg.Any<CancellationToken>())
            .Returns(PaymentResult.Fail<PublicPaymentPolicyResponse>(404, "Not needed"));
        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Fail<StorefrontSnapshotResponse>(404, "Not needed"));

        Services.AddSingleton(paymentService);
        Services.AddSingleton(storefrontService);

        var nav = Services.GetRequiredService<FakeNavigationManager>();
        nav.NavigateTo("http://localhost/payment");

        // Act
        var cut = RenderComponent<PaymentPage>();

        // Assert
        cut.Find("a.btn-luxury").GetAttribute("href").Should().Be("/login?ReturnUrl=%2Fpayment");
        cut.Find("[data-testid='signin-required-register']").GetAttribute("href")
            .Should().Be("/register?ReturnUrl=%2Fpayment");
    }

    [Fact]
    public void PackageBuilder_WhenAnonymous_ModelsLiveEstimateAndGuidesSelfRegistrationOnSave()
    {
        // Arrange
        this.AddTestAuthorization(); // Anonymous
        var storefrontService = Substitute.For<IStorefrontCatalogService>();
        var vendorCatalogService = Substitute.For<IVendorCatalogService>();

        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(CreateStorefrontSnapshot()));
        vendorCatalogService.GetPublicCatalogAsync(Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(CreateVendorCatalog()));

        Services.AddSingleton(storefrontService);
        Services.AddSingleton(vendorCatalogService);

        // Act
        var cut = RenderComponent<PackageBuilder>();
        cut.Find($"[data-testid='modeler-space-{SpaceId}']").Click();
        cut.Find($"[data-testid='modeler-package-{PackageId}']").Click();
        cut.Find($"[data-testid='modeler-addon-toggle-{OfferingId}']").Change(true);

        // Assert live estimate: $4,500 base + $1,200 flat elotes bar = $5,700.00
        cut.Find("[data-testid='package-estimate-total']").TextContent.Should().Contain("$5,700.00");

        // Act: Click Save while anonymous
        cut.Find("[data-testid='package-save-btn']").Click();

        // Assert guided registration panel encodes space, package, and add-on into ReturnUrl
        cut.Find("[data-testid='package-guided-registration']").Should().NotBeNull();
        var registerHref = cut.Find("[data-testid='package-guided-register-link']").GetAttribute("href");
        var loginHref = cut.Find("[data-testid='package-guided-login-link']").GetAttribute("href");

        registerHref.Should().StartWith("/register?ReturnUrl=");
        registerHref.Should().Contain(SpaceId.ToString("D"));
        registerHref.Should().Contain(PackageId.ToString("D"));
        registerHref.Should().Contain(OfferingId.ToString("N"));
        loginHref.Should().StartWith("/login?ReturnUrl=");
    }

    [Fact]
    public void PackageBuilder_WhenAuthenticatedAndResumed_RestoresSelectionsAndSavesModel()
    {
        // Arrange
        var auth = this.AddTestAuthorization();
        auth.SetAuthorized("jordan@example.com");
        auth.SetClaims(new Claim(ClaimTypes.Email, "jordan@example.com"));

        var storefrontService = Substitute.For<IStorefrontCatalogService>();
        var vendorCatalogService = Substitute.For<IVendorCatalogService>();
        var modelerService = Substitute.For<IPackageModelerService>();

        storefrontService.GetStorefrontSnapshotAsync(Arg.Any<CancellationToken>())
            .Returns(StorefrontResult.Ok(CreateStorefrontSnapshot()));
        vendorCatalogService.GetPublicCatalogAsync(Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(CreateVendorCatalog()));

        var savedId = Guid.NewGuid();
        modelerService.SaveModelAsync(Arg.Any<SavePackageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(PackageModelerResult.Ok(new SavedPackageModelResponse(
                Id: savedId,
                Name: "Fall Gala",
                EventDate: new DateOnly(2027, 10, 16),
                EventType: "Wedding",
                GuestCount: 120,
                EventDurationHours: 5m,
                IncludesAlcoholService: false,
                SpaceId: SpaceId,
                SpaceName: "Grand Ballroom",
                PackageId: PackageId,
                PackageName: "Signature Grand Package",
                PackagePriceCents: 450000,
                VendorAddOns:
                [
                    new SavedPackageAddOnDto(OfferingId, "Artisan Elotes Bar", "Sol & Maiz", VendorCategories.Catering, 1, 120000)
                ],
                AddOnsTotalCents: 120000,
                EstimatedTotalCents: 570000,
                Notes: null,
                CreatedAtUtc: DateTimeOffset.UtcNow,
                UpdatedAtUtc: DateTimeOffset.UtcNow), 201));

        Services.AddSingleton(storefrontService);
        Services.AddSingleton(vendorCatalogService);
        Services.AddSingleton(modelerService);

        var nav = Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"http://localhost/package-builder?name=Fall%20Gala&space={SpaceId:D}&pkg={PackageId:D}&addons={OfferingId:N}:1&resume=1");

        // Act
        var cut = RenderComponent<PackageBuilder>();
        cut.Find("[data-testid='package-resume-save-banner']").Should().NotBeNull();
        cut.Find("[data-testid='package-estimate-total']").TextContent.Should().Contain("$5,700.00");
        cut.Find("[data-testid='package-save-btn']").Click();

        // Assert
        cut.Find("[data-testid='package-save-confirmation']").TextContent.Should().Contain("Fall Gala");
        cut.Find("[data-testid='package-saved-payment-link']").GetAttribute("href").Should().Be($"/payment?modelId={savedId}");
        cut.Find("[data-testid='package-saved-portal-link']").GetAttribute("href").Should().Be("/portal");
    }

    [Fact]
    public void CustomerPortal_WhenPackageModelerServiceRegistered_RendersSavedPackageEstimatesPanel()
    {
        // Arrange
        var portalService = Substitute.For<ICustomerPortalService>();
        var modelerService = Substitute.For<IPackageModelerService>();
        var savedId = Guid.NewGuid();

        portalService.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(PortalResult.Ok(new CustomerPortalOverviewResponse(
                VenueName: "Oasis Grand Hall",
                CustomerFullName: "Jordan Avery",
                CustomerEmail: "jordan@example.com",
                MinTourNoticeHours: 48,
                Requests: [],
                Tours: [],
                Reservations: [],
                Payments: [],
                AvailableSpaces: [],
                AvailablePackages: [])));

        IReadOnlyList<SavedPackageModelResponse> savedModels =
        [
            new SavedPackageModelResponse(
                Id: savedId,
                Name: "Spring Reception",
                EventDate: new DateOnly(2027, 5, 15),
                EventType: "Wedding",
                GuestCount: 150,
                EventDurationHours: 6m,
                IncludesAlcoholService: true,
                SpaceId: SpaceId,
                SpaceName: "Grand Ballroom",
                PackageId: PackageId,
                PackageName: "Signature Grand Package",
                PackagePriceCents: 450000,
                VendorAddOns: [],
                AddOnsTotalCents: 0,
                EstimatedTotalCents: 450000,
                Notes: null,
                CreatedAtUtc: DateTimeOffset.UtcNow,
                UpdatedAtUtc: DateTimeOffset.UtcNow)
        ];

        modelerService.GetMySavedModelsAsync(Arg.Any<CancellationToken>())
            .Returns(PackageModelerResult.Ok(savedModels));

        Services.AddSingleton(portalService);
        Services.AddSingleton(modelerService);

        // Act
        var cut = RenderComponent<CustomerPortal>();

        // Assert
        var panel = cut.Find("[data-testid='portal-saved-packages-panel']");
        panel.TextContent.Should().Contain("Spring Reception");
        panel.TextContent.Should().Contain("$4,500.00");
        panel.QuerySelector($"a[href='/payment?modelId={savedId}']").Should().NotBeNull();
        panel.QuerySelector($"a[href='/package-builder?modelId={savedId}']").Should().NotBeNull();
    }

    private static TourDaySlotsResponse CreateMondaySlots() => new(
        Date: new DateOnly(2026, 12, 7),
        TimeZoneId: "America/Chicago",
        SlotDurationMinutes: 60,
        MinLeadHours: 48,
        IsClosedDay: false,
        Slots:
        [
            new TourSlotResponse(
                new DateTimeOffset(2026, 12, 7, 17, 0, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 12, 7, 18, 0, 0, TimeSpan.Zero),
                "11:00 AM",
                "12:00 PM",
                true)
        ]);

    private static StorefrontSnapshotResponse CreateStorefrontSnapshot() => new(
        Profile: new StorefrontVenueProfileResponse(
            VenueName: "Oasis Grand Hall",
            Slug: "oasis-grand-hall",
            Tagline: "Timeless Luxury",
            PrimaryHost: "oasisgrandhall.com",
            TimeZoneId: "America/Chicago",
            ContactPhone: "(405) 555-0100",
            ContactEmail: "events@oasisgrandhall.com",
            AddressLine: "123 Grand Ave",
            CityStateZip: "Oklahoma City, OK 73102",
            DepositAmountCents: 50000,
            DepositNonRefundable: true,
            BalanceDueDaysBeforeEvent: 30,
            TourHoursSummary: "Mon-Sat 11 AM - 7 PM"),
        Spaces:
        [
            new VenueSpaceResponse(
                Id: SpaceId,
                Slug: "grand-ballroom",
                Name: "Grand Ballroom",
                CapacityMin: 50,
                CapacityMax: 500,
                Description: "Elegant main hall",
                Amenities: [],
                SortOrder: 1,
                IsActive: true,
                Category: SpaceCategories.EventSpace)
        ],
        Packages:
        [
            new EventPackageResponse(
                Id: PackageId,
                Slug: "signature-grand",
                Name: "Signature Grand Package",
                GuestTierLabel: "100-250 Guests",
                IncludedSpaces: ["Grand Ballroom"],
                Features: ["Tables & Chairs", "Bridal Suite"],
                PriceDisplay: "$4,500",
                PriceCents: 450000,
                SortOrder: 1,
                IsActive: true,
                Summary: "Full-day grand celebration")
        ],
        FeaturedGallery: []);

    private static PublicVendorCatalogResponse CreateVendorCatalog() => new(
        VenueName: "Oasis Grand Hall",
        VendorConfirmationHoldHours: 48,
        PartialFailurePolicy: PartialFailurePolicies.VenueConfirmedVendorLegsPending,
        CancellationPolicy: new VendorCancellationPolicyTemplate(
            FullRefundMinDaysBeforeEvent: 30,
            PartialRefundMinDaysBeforeEvent: 14,
            PartialRefundPercent: 50,
            InsideWindowRefundPercent: 0,
            VendorInitiatedAlwaysFullRefund: true),
        Offerings:
        [
            new PublicVendorCatalogOfferingDto(
                OfferingId: OfferingId,
                VenueVendorId: Guid.NewGuid(),
                VendorDisplayName: "Sol & Maiz",
                VendorDescription: "Artisan street corn catering.",
                Name: "Artisan Elotes Bar",
                Description: "Live Mexican street corn bar with gourmet toppings.",
                Category: VendorCategories.Catering,
                PricingModel: VendorPricingModels.Flat,
                UnitPriceCents: 120000,
                MinimumGuestCount: null,
                MinimumChargeCents: null,
                MaxQuantity: 1,
                LeadTimeDays: 14,
                FinalCountDeadlineDaysBeforeEvent: 7,
                CapacityNote: null)
        ]);
}

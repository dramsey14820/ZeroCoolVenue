using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class SuperAdminTenantDetailTests : TestContext
{
    [Fact]
    public void SuperAdminTenantDetail_WhenTenantLoaded_RendersEditorialHeroAndLuxuryActions()
    {
        // Arrange
        var tenantId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        var platformAdminService = Substitute.For<IPlatformAdminService>();
        var domainVerificationService = Substitute.For<IDomainVerificationService>();
        var homePageService = Substitute.For<IHomePageService>();
        var galleryService = Substitute.For<IGalleryMediaService>();
        var cmsService = Substitute.For<ICmsService>();

        var platformDomainId = Guid.NewGuid();
        var customDomainId = Guid.NewGuid();

        var detail = new TenantDetailResponse(
            Id: tenantId,
            Name: "Grandview Manor",
            Slug: "grandview-manor",
            IsActive: true,
            TimeZoneId: "America/Chicago",
            MaxAdminSeats: 5,
            UsedAdminSeats: 2,
            ContactPhone: "(405) 555-0199",
            ContactEmail: "events@grandviewmanor.com",
            AddressLine: "100 Grandview Blvd",
            CityStateZip: "Edmond, OK 73034",
            CreatedAtUtc: new DateTimeOffset(2026, 2, 1, 12, 0, 0, TimeSpan.Zero),
            Domains:
            [
                new TenantDomainResponse(platformDomainId, "grandview.zerocoolvenue.com", IsPrimary: true, SslVerified: true),
                new TenantDomainResponse(customDomainId, "events.grandviewmanor.com", IsPrimary: false, SslVerified: false)
            ]);

        platformAdminService.GetTenantByIdAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(detail));
        domainVerificationService.GetTenantDomainsVerificationStateAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>(
            [
                new DomainVerificationStateResponse(
                    platformDomainId,
                    tenantId,
                    "grandview.zerocoolvenue.com",
                    IsPrimary: true,
                    SslVerified: true,
                    IsPlatformManaged: true,
                    VerificationStatus: DomainVerificationStatuses.Verified,
                    TxtRecord: null,
                    CnameRecord: null,
                    LastVerificationAttemptUtc: null,
                    VerifiedAtUtc: null,
                    LastVerificationError: null),
                new DomainVerificationStateResponse(
                    customDomainId,
                    tenantId,
                    "events.grandviewmanor.com",
                    IsPrimary: false,
                    SslVerified: false,
                    IsPlatformManaged: false,
                    VerificationStatus: DomainVerificationStatuses.Pending,
                    TxtRecord: new DomainDnsRecordInstruction("TXT", "_zerocoolvenue-verify.events.grandviewmanor.com", "zcv-verify=abc", false),
                    CnameRecord: new DomainDnsRecordInstruction("CNAME", "events.grandviewmanor.com", "zerocoolvenue.com", false),
                    LastVerificationAttemptUtc: null,
                    VerifiedAtUtc: null,
                    LastVerificationError: null)
            ]));
        homePageService.GetTenantHomePageAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(HomePageResult.Fail<HomePageResponse>(404, "Homepage not configured yet."));
        galleryService.GetTenantGalleryAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(GalleryResult.Ok<IReadOnlyList<GalleryMediaItemResponse>>([]));
        cmsService.GetTenantPagesAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(CmsResult.Ok<IReadOnlyList<CmsPageSummaryResponse>>([]));

        Services.AddSingleton(platformAdminService);
        Services.AddSingleton(domainVerificationService);
        Services.AddSingleton(homePageService);
        Services.AddSingleton(galleryService);
        Services.AddSingleton(cmsService);

        // Act
        var cut = RenderComponent<SuperAdminTenantDetail>(parameters =>
            parameters.Add(p => p.TenantId, tenantId));

        // Assert
        cut.Find("[data-testid='superadmin-tenant-detail-hero']").Should().NotBeNull();
        cut.Find(".eyebrow").TextContent.Should().Contain("Platform Administration");
        cut.Find("h1#tenant-detail-heading").TextContent.Should().Contain("Grandview Manor");
        cut.Find("a.btn-luxury.btn-luxury--outline[href='/superadmin']").TextContent.Should().Contain("Back to Platform Administration");
        cut.FindAll("button.btn-luxury[type='submit']").Select(b => b.TextContent.Trim()).Should().Contain(["Update Status", "Save Settings", "Add Domain"]);
        cut.FindAll("button.btn-luxury.btn-luxury--outline.btn-luxury--danger[type='submit']").Should().HaveCount(2);
        cut.Find("[data-testid='superadmin-domain-verification-panel']").Should().NotBeNull();
        cut.Find("[data-testid='superadmin-tenant-homepage-panel']").Should().NotBeNull();
        cut.Find("[data-testid='superadmin-tenant-cms-panel']").Should().NotBeNull();
    }

    [Fact]
    public void SuperAdminTenantDetail_WhenTenantMissing_RendersNotFoundWithLuxuryBackLink()
    {
        // Arrange
        var tenantId = Guid.NewGuid();
        var platformAdminService = Substitute.For<IPlatformAdminService>();
        platformAdminService.GetTenantByIdAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Fail<TenantDetailResponse>(404, "Not found"));

        Services.AddSingleton(platformAdminService);

        // Act
        var cut = RenderComponent<SuperAdminTenantDetail>(parameters =>
            parameters.Add(p => p.TenantId, tenantId));

        // Assert
        cut.Find("h1#tenant-detail-heading").TextContent.Should().Contain("Tenant Not Found");
        cut.Find("a.btn-luxury.btn-luxury--outline[href='/superadmin']").Should().NotBeNull();
    }
}

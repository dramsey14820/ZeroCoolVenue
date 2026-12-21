using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.PlatformAdmin;

namespace ZeroCoolVenue.Tests.Features.PlatformAdmin;

public sealed class SuperAdminDomainVerificationPanelTests : TestContext
{
    private static DomainVerificationStateResponse CreatePlatformDomain(
        Guid tenantId,
        Guid? domainId = null,
        string hostName = "grandview.zerocoolvenue.com",
        bool isPrimary = true) =>
        new(
            DomainId: domainId ?? Guid.Parse("11111111-1111-1111-1111-111111111111"),
            TenantId: tenantId,
            HostName: hostName,
            IsPrimary: isPrimary,
            SslVerified: true,
            IsPlatformManaged: true,
            VerificationStatus: DomainVerificationStatuses.Verified,
            TxtRecord: null,
            CnameRecord: null,
            LastVerificationAttemptUtc: new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero),
            VerifiedAtUtc: new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero),
            LastVerificationError: null);

    private static DomainVerificationStateResponse CreateCustomDomain(
        Guid tenantId,
        Guid? domainId = null,
        string hostName = "events.grandviewmanor.com",
        bool isPrimary = false,
        bool sslVerified = false,
        string status = DomainVerificationStatuses.Pending,
        bool txtVerified = false,
        bool cnameVerified = false,
        string? lastError = null) =>
        new(
            DomainId: domainId ?? Guid.Parse("22222222-2222-2222-2222-222222222222"),
            TenantId: tenantId,
            HostName: hostName,
            IsPrimary: isPrimary,
            SslVerified: sslVerified,
            IsPlatformManaged: false,
            VerificationStatus: status,
            TxtRecord: new DomainDnsRecordInstruction(
                RecordType: "TXT",
                HostName: $"_zerocoolvenue-verify.{hostName}",
                ExpectedValue: "zcv-verify=abc123token",
                IsVerified: txtVerified),
            CnameRecord: new DomainDnsRecordInstruction(
                RecordType: "CNAME",
                HostName: hostName,
                ExpectedValue: "zerocoolvenue.com",
                IsVerified: cnameVerified),
            LastVerificationAttemptUtc: null,
            VerifiedAtUtc: sslVerified ? new DateTimeOffset(2026, 3, 2, 14, 30, 0, TimeSpan.Zero) : null,
            LastVerificationError: lastError);

    [Fact]
    public void Panel_WhenLoadedWithPlatformAndUnverifiedCustomDomain_RendersSummaryDnsInstructionsAndDisabledPrimary()
    {
        // Arrange
        var tenantId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var platformDomain = CreatePlatformDomain(tenantId);
        var customDomain = CreateCustomDomain(tenantId);

        var verificationService = Substitute.For<IDomainVerificationService>();
        var platformAdminService = Substitute.For<IPlatformAdminService>();

        verificationService.GetTenantDomainsVerificationStateAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>([platformDomain, customDomain]));

        Services.AddSingleton(verificationService);
        Services.AddSingleton(platformAdminService);

        // Act
        var cut = RenderComponent<SuperAdminDomainVerificationPanel>(parameters => parameters
            .Add(p => p.TenantId, tenantId)
            .Add(p => p.TenantSlug, "grandview"));

        // Assert
        var summary = cut.Find("[data-testid='domain-routing-summary']");
        summary.TextContent.Should().Contain("grandview.zerocoolvenue.com");
        summary.TextContent.Should().Contain("inactive");

        var items = cut.FindAll("[data-testid='domain-item']").ToList();
        items.Should().HaveCount(2);

        items[0].QuerySelector("[data-testid='platform-managed-note']").Should().NotBeNull();
        items[0].QuerySelector("[data-testid='dns-instructions']").Should().BeNull();

        var customItem = items[1];
        customItem.QuerySelector("[data-testid='domain-status-badge']")!.TextContent.Trim().Should().Be("Pending");
        var instructions = customItem.QuerySelector("[data-testid='dns-instructions']");
        instructions.Should().NotBeNull();
        instructions!.TextContent.Should().Contain("_zerocoolvenue-verify.events.grandviewmanor.com");
        instructions.TextContent.Should().Contain("zcv-verify=abc123token");
        instructions.TextContent.Should().Contain("zerocoolvenue.com");

        var setPrimaryBtn = customItem.QuerySelector("[data-testid='set-primary-btn']");
        setPrimaryBtn.Should().NotBeNull();
        setPrimaryBtn!.HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void VerifyDns_WhenSucceeded_UpdatesStatusToVerifiedAndEnablesSetAsPrimary()
    {
        // Arrange
        var tenantId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var platformDomain = CreatePlatformDomain(tenantId);
        var customDomainId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var customPending = CreateCustomDomain(tenantId, customDomainId);
        var customVerified = CreateCustomDomain(
            tenantId,
            customDomainId,
            sslVerified: true,
            status: DomainVerificationStatuses.Verified,
            txtVerified: true,
            cnameVerified: true);

        var verificationService = Substitute.For<IDomainVerificationService>();
        var platformAdminService = Substitute.For<IPlatformAdminService>();

        verificationService.GetTenantDomainsVerificationStateAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>([platformDomain, customPending]));
        verificationService.VerifyDomainAsync(tenantId, customDomainId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(new DomainVerificationCheckResponse(
                Domain: customVerified,
                Verified: true,
                TxtVerified: true,
                CnameVerified: true,
                ObservedTxtRecords: ["zcv-verify=abc123token"],
                ObservedCnameTargets: ["zerocoolvenue.com"],
                FailureReason: null)));

        Services.AddSingleton(verificationService);
        Services.AddSingleton(platformAdminService);

        var cut = RenderComponent<SuperAdminDomainVerificationPanel>(parameters => parameters
            .Add(p => p.TenantId, tenantId)
            .Add(p => p.TenantSlug, "grandview"));

        // Act
        var customItemBefore = cut.Find($"[data-testid='domain-item'][data-domain-id='{customDomainId}']");
        customItemBefore.QuerySelector("[data-testid='verify-domain-btn']")!.Click();

        // Assert
        verificationService.Received(1).VerifyDomainAsync(tenantId, customDomainId, Arg.Any<CancellationToken>());
        cut.Find("[role='status']").TextContent.Should().Contain("events.grandviewmanor.com");

        var customItemAfter = cut.Find($"[data-testid='domain-item'][data-domain-id='{customDomainId}']");
        customItemAfter.QuerySelector("[data-testid='domain-status-badge']")!.TextContent.Trim().Should().Be("Verified");
        customItemAfter.QuerySelector("[data-testid='set-primary-btn']")!.HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void VerifyDns_WhenDnsMismatch_DisplaysFailureReasonObservedRecordsAndKeepsPrimaryDisabled()
    {
        // Arrange
        var tenantId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        var customDomainId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var customPending = CreateCustomDomain(tenantId, customDomainId);
        var customFailed = CreateCustomDomain(
            tenantId,
            customDomainId,
            sslVerified: false,
            status: DomainVerificationStatuses.Failed,
            txtVerified: true,
            cnameVerified: false,
            lastError: "CNAME record does not point to zerocoolvenue.com.");

        var verificationService = Substitute.For<IDomainVerificationService>();
        var platformAdminService = Substitute.For<IPlatformAdminService>();

        verificationService.GetTenantDomainsVerificationStateAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>([customPending]));
        verificationService.VerifyDomainAsync(tenantId, customDomainId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(new DomainVerificationCheckResponse(
                Domain: customFailed,
                Verified: false,
                TxtVerified: true,
                CnameVerified: false,
                ObservedTxtRecords: ["zcv-verify=abc"],
                ObservedCnameTargets: ["wrong.example.com"],
                FailureReason: "CNAME record does not point to zerocoolvenue.com.")));

        Services.AddSingleton(verificationService);
        Services.AddSingleton(platformAdminService);

        var cut = RenderComponent<SuperAdminDomainVerificationPanel>(parameters => parameters
            .Add(p => p.TenantId, tenantId)
            .Add(p => p.TenantSlug, "grandview"));

        // Act
        cut.Find("[data-testid='verify-domain-btn']").Click();

        // Assert
        cut.Find("[data-testid='domain-status-badge']").TextContent.Trim().Should().Be("Failed");
        cut.Find("[data-testid='domain-verification-error']").TextContent.Should().Contain("CNAME record does not point to zerocoolvenue.com.");
        var observed = cut.Find("[data-testid='observed-dns-records']").TextContent;
        observed.Should().Contain("zcv-verify=abc");
        observed.Should().Contain("wrong.example.com");
        cut.Find("[data-testid='set-primary-btn']").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void SetAsPrimary_WhenVerifiedCustomDomainPromoted_ActivatesCanonicalRedirectSummary()
    {
        // Arrange
        var tenantId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var platformDomainId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var customDomainId = Guid.Parse("22222222-2222-2222-2222-222222222222");

        var initialList = new List<DomainVerificationStateResponse>
        {
            CreatePlatformDomain(tenantId, platformDomainId, isPrimary: true),
            CreateCustomDomain(
                tenantId,
                customDomainId,
                isPrimary: false,
                sslVerified: true,
                status: DomainVerificationStatuses.Verified,
                txtVerified: true,
                cnameVerified: true)
        };

        var promotedCustom = CreateCustomDomain(
            tenantId,
            customDomainId,
            isPrimary: true,
            sslVerified: true,
            status: DomainVerificationStatuses.Verified,
            txtVerified: true,
            cnameVerified: true);

        var reloadedList = new List<DomainVerificationStateResponse>
        {
            promotedCustom,
            CreatePlatformDomain(tenantId, platformDomainId, isPrimary: false)
        };

        var verificationService = Substitute.For<IDomainVerificationService>();
        var platformAdminService = Substitute.For<IPlatformAdminService>();

        verificationService.GetTenantDomainsVerificationStateAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(
                PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>(initialList),
                PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>(reloadedList));
        verificationService.SetPrimaryDomainAsync(tenantId, customDomainId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(promotedCustom));

        Services.AddSingleton(verificationService);
        Services.AddSingleton(platformAdminService);

        var cut = RenderComponent<SuperAdminDomainVerificationPanel>(parameters => parameters
            .Add(p => p.TenantId, tenantId)
            .Add(p => p.TenantSlug, "grandview"));

        // Act
        cut.Find("[data-testid='set-primary-btn']").Click();

        // Assert
        verificationService.Received(1).SetPrimaryDomainAsync(tenantId, customDomainId, Arg.Any<CancellationToken>());
        var summary = cut.Find("[data-testid='domain-routing-summary']").TextContent;
        summary.Should().Contain("Canonical 301 redirect active");
        summary.Should().Contain("https://events.grandviewmanor.com/");
    }

    [Fact]
    public void Errors_WhenInitialLoadFailsOrResolverReturns503_DisplaysAlertBanner()
    {
        // Arrange — initial load failure
        var missingTenantId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        var failingVerificationService = Substitute.For<IDomainVerificationService>();
        var platformAdminService = Substitute.For<IPlatformAdminService>();

        failingVerificationService.GetTenantDomainsVerificationStateAsync(missingTenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Fail<IReadOnlyList<DomainVerificationStateResponse>>(500, "Unable to load domains."));

        Services.AddSingleton(failingVerificationService);
        Services.AddSingleton(platformAdminService);

        // Act & Assert — initial load alert
        var cutFail = RenderComponent<SuperAdminDomainVerificationPanel>(parameters => parameters
            .Add(p => p.TenantId, missingTenantId)
            .Add(p => p.TenantSlug, "grandview"));
        cutFail.Find("[role='alert']").TextContent.Should().Contain("Unable to load domains.");

        // Arrange — 503 resolver error during verify
        var tenantId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        var customDomainId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var customDomain = CreateCustomDomain(tenantId, customDomainId);

        failingVerificationService.GetTenantDomainsVerificationStateAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>([customDomain]));
        failingVerificationService.VerifyDomainAsync(tenantId, customDomainId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Fail<DomainVerificationCheckResponse>(503, "DNS lookup timed out"));

        var cut503 = RenderComponent<SuperAdminDomainVerificationPanel>(parameters => parameters
            .Add(p => p.TenantId, tenantId)
            .Add(p => p.TenantSlug, "grandview"));

        // Act
        cut503.Find("[data-testid='verify-domain-btn']").Click();

        // Assert
        cut503.Find("[role='alert']").TextContent.Should().Contain("DNS lookup timed out");
    }

    [Fact]
    public void AddAndRemoveDomain_WhenSubmitted_CallsPlatformAdminServiceAndReloadsVerificationState()
    {
        // Arrange
        var tenantId = Guid.Parse("99999999-9999-9999-9999-999999999999");
        var platformDomain = CreatePlatformDomain(tenantId);
        var customDomainId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var customDomain = CreateCustomDomain(tenantId, customDomainId);
        var addedDomain = CreateCustomDomain(
            tenantId,
            Guid.Parse("33333333-3333-3333-3333-333333333333"),
            hostName: "www.grandviewmanor.com");

        var verificationService = Substitute.For<IDomainVerificationService>();
        var platformAdminService = Substitute.For<IPlatformAdminService>();

        verificationService.GetTenantDomainsVerificationStateAsync(tenantId, Arg.Any<CancellationToken>())
            .Returns(
                PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>([platformDomain, customDomain]),
                PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>([platformDomain, customDomain, addedDomain]),
                PlatformResult.Ok<IReadOnlyList<DomainVerificationStateResponse>>([platformDomain, addedDomain]));

        platformAdminService.AddTenantDomainAsync(tenantId, Arg.Any<AddTenantDomainRequest>(), Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok(new TenantDomainResponse(addedDomain.DomainId, addedDomain.HostName, false, false)));
        platformAdminService.RemoveTenantDomainAsync(tenantId, customDomainId, Arg.Any<CancellationToken>())
            .Returns(PlatformResult.Ok());

        Services.AddSingleton(verificationService);
        Services.AddSingleton(platformAdminService);

        var cut = RenderComponent<SuperAdminDomainVerificationPanel>(parameters => parameters
            .Add(p => p.TenantId, tenantId)
            .Add(p => p.TenantSlug, "grandview"));

        // Act — Add Domain
        cut.Find("#new-host").Change("www.grandviewmanor.com");
        cut.Find("form.add-domain-form").Submit();

        // Assert — Add Domain
        platformAdminService.Received(1).AddTenantDomainAsync(
            tenantId,
            Arg.Is<AddTenantDomainRequest>(r => r.HostName == "www.grandviewmanor.com"),
            Arg.Any<CancellationToken>());
        verificationService.Received(2).GetTenantDomainsVerificationStateAsync(tenantId, Arg.Any<CancellationToken>());

        // Act — Remove the second domain (customDomainId)
        var customItem = cut.Find($"[data-testid='domain-item'][data-domain-id='{customDomainId}']");
        customItem.QuerySelector("form")!.Submit();

        // Assert — Remove Domain
        platformAdminService.Received(1).RemoveTenantDomainAsync(tenantId, customDomainId, Arg.Any<CancellationToken>());
        verificationService.Received(3).GetTenantDomainsVerificationStateAsync(tenantId, Arg.Any<CancellationToken>());
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Payments;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Payments;

namespace ZeroCoolVenue.Tests.Features.Vendors;

public sealed class Slice87SiblingVenueVendorsPanelUiTests : TestContext
{
    [Fact]
    public void SiblingVenueVendorsPanel_RendersHeadingSourceBadgeAndPreFillActions()
    {
        // Arrange
        var sourceVendorId = Guid.NewGuid();
        var sharedService = Substitute.For<ISharedVendorRelationshipService>();
        sharedService.GetSiblingApprovedVendorsAsync(Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<SiblingVenueVendorCandidateDto>>(
            [
                new SiblingVenueVendorCandidateDto(
                    SourceVenueVendorId: sourceVendorId,
                    SourceTenantId: Guid.NewGuid(),
                    SourceVenueName: "Oasis Grand Hall",
                    VendorAccountId: Guid.NewGuid(),
                    BusinessName: "Gilded Fork Catering",
                    ContactName: "Chef Maria",
                    Email: "maria@gildedfork.example",
                    PrimaryCategory: VendorCategories.Catering,
                    HasLoginAccount: true,
                    ActiveOfferingsCount: 3,
                    DocumentCount: 1,
                    ApprovedAtUtc: DateTimeOffset.UtcNow)
            ]));

        Services.AddSingleton(sharedService);

        // Act
        var cut = RenderComponent<SiblingVenueVendorsPanel>();

        // Assert
        cut.Find("[data-testid='sibling-vendors-panel']").Should().NotBeNull();
        cut.Find("#sibling-vendors-heading").TextContent.Should().Contain("Already Approved at Your Other Locations");
        cut.Markup.Should().Contain("Gilded Fork Catering");
        cut.Markup.Should().Contain("Oasis Grand Hall");
        cut.Markup.Should().Contain("3 offering(s)");
        cut.Find($"[data-testid='approve-sibling-btn-{sourceVendorId}']").TextContent.Should().Contain("Pre-Fill & Approve Here");
        cut.Find($"[data-testid='pending-sibling-btn-{sourceVendorId}']").TextContent.Should().Contain("Pre-Fill as Pending Setup");
    }
}

public sealed class Slice87SharedVendorRelationshipsIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string GrandviewHost = "grandviewmanor.com";
    private const string SunsetHost = "sunsetpavilion.com";
    private const string GrandviewSlug = "grandview-manor";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private string _privateDocsDir = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _grandviewTenantId;
    private Guid _sunsetTenantId;
    private Guid _sharedVendorAccountId;
    private Guid _oasisVenueVendorId;
    private Guid _sunsetVenueVendorId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _privateDocsDir = Path.Combine(Path.GetTempPath(), $"zcv-slice87-docs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_privateDocsDir);

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Notifications:DefaultEmailProvider"] = EmailProviders.Stub,
                        ["Notifications:DefaultSmsProvider"] = SmsProviders.Stub,
                        ["Payments:DefaultProvider"] = PaymentProviders.Stub,
                        ["VendorMarketplace:PrivateDocumentRootPath"] = _privateDocsDir
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.EnsureCreatedAsync();
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, timeProvider, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);
        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        var now = timeProvider.GetUtcNow();
        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;

        var grandview = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Grandview Manor",
            Slug = GrandviewSlug,
            TimeZoneId = "America/Chicago",
            IsActive = true,
            CreatedAtUtc = now
        };
        _grandviewTenantId = grandview.Id;

        var sunset = new Tenant
        {
            Id = Guid.NewGuid(),
            Name = "Sunset Pavilion",
            Slug = "sunset-pavilion",
            TimeZoneId = "America/Chicago",
            IsActive = true,
            CreatedAtUtc = now
        };
        _sunsetTenantId = sunset.Id;

        db.Tenants.AddRange(grandview, sunset);
        db.TenantDomains.AddRange(
            new TenantDomain
            {
                Id = Guid.NewGuid(),
                TenantId = _grandviewTenantId,
                HostName = GrandviewHost,
                IsPrimary = true
            },
            new TenantDomain
            {
                Id = Guid.NewGuid(),
                TenantId = _sunsetTenantId,
                HostName = SunsetHost,
                IsPrimary = true
            });
        await db.SaveChangesAsync();

        // Owner A/B owns BOTH Oasis Grand Hall and Grandview Manor.
        var ownerAb = await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner-ab@oasisgrandhall.com", TestPassword, "Dana MultiOwner",
            _oasisTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            ownerAb.Email!, TestPassword, ownerAb.FullName,
            _grandviewTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);

        // Separate Owner C owns ONLY Sunset Pavilion.
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner-c@sunsetpavilion.com", TestPassword, "Carlos SunsetOwner",
            _sunsetTenantId, VenueMembershipRoles.Owner, isPrimaryOwner: true);

        // Vendor 1 approved at Oasis Grand Hall (Location A) with active offerings & vendor login.
        var vendor1User = await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, timeProvider,
            "caterer@gildedfork.example", TestPassword, "Chef Maria",
            AppRoles.Vendor, tenantId: null, isActive: true);

        var vendor1Account = new VendorAccount
        {
            Id = Guid.NewGuid(),
            UserId = vendor1User.Id,
            BusinessName = "Gilded Fork Catering",
            ContactName = "Chef Maria",
            Email = "caterer@gildedfork.example",
            Phone = "405-555-0144",
            Description = "Bespoke plated banquet dining.",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        _sharedVendorAccountId = vendor1Account.Id;

        var oasisVendor = new VenueVendor
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            VendorAccountId = vendor1Account.Id,
            PrimaryCategory = VendorCategories.Catering,
            ApprovalStatus = VenueVendorApprovalStatuses.Approved,
            IsVisibleOnStorefront = true,
            LoadInNotes = "Use south service dock.",
            ApprovedAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        _oasisVenueVendorId = oasisVendor.Id;

        var oasisOffering = new VendorOffering
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            VenueVendorId = oasisVendor.Id,
            Name = "Plated 3-Course Dinner",
            Description = "Full-service seated dinner",
            Category = VendorCategories.Catering,
            PricingModel = VendorPricingModels.PerGuest,
            UnitPriceCents = 8500,
            LeadTimeDays = 10,
            IsVisibleOnStorefront = true,
            IsActive = true,
            SortOrder = 1,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        // Unrelated Owner C's vendor approved at Sunset Pavilion (Location C).
        var vendor2User = await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, timeProvider,
            "florist@sunsetpetals.example", TestPassword, "Flora Sun",
            AppRoles.Vendor, tenantId: null, isActive: true);

        var vendor2Account = new VendorAccount
        {
            Id = Guid.NewGuid(),
            UserId = vendor2User.Id,
            BusinessName = "Sunset Petals Floristry",
            ContactName = "Flora Sun",
            Email = "florist@sunsetpetals.example",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var sunsetVendor = new VenueVendor
        {
            Id = Guid.NewGuid(),
            TenantId = _sunsetTenantId,
            VendorAccountId = vendor2Account.Id,
            PrimaryCategory = VendorCategories.Decorating,
            ApprovalStatus = VenueVendorApprovalStatuses.Approved,
            IsVisibleOnStorefront = true,
            ApprovedAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        _sunsetVenueVendorId = sunsetVendor.Id;

        // Also seed a separate pending-approval sibling candidate at Oasis for the ApproveImmediately=false test.
        var vendor3Account = new VendorAccount
        {
            Id = Guid.NewGuid(),
            UserId = null,
            BusinessName = "Crystal String Quartet",
            ContactName = "Elena Strings",
            Email = "bookings@crystalquartet.example",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        var oasisVendor3 = new VenueVendor
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            VendorAccountId = vendor3Account.Id,
            PrimaryCategory = VendorCategories.Other,
            ApprovalStatus = VenueVendorApprovalStatuses.Approved,
            IsVisibleOnStorefront = true,
            ApprovedAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.VendorAccounts.AddRange(vendor1Account, vendor2Account, vendor3Account);
        db.VenueVendors.AddRange(oasisVendor, sunsetVendor, oasisVendor3);
        db.VendorOfferings.Add(oasisOffering);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
        if (Directory.Exists(_privateDocsDir))
        {
            Directory.Delete(_privateDocsDir, recursive: true);
        }
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task SharedVendorShortcut_EnforcesExplicitPerVenueApproval_ReusesVendorAccount_AndVerifiesDocumentsPerVenue()
    {
        using var client = CreateNoRedirectClient();
        var ownerCookie = await LoginAndGetCookieAsync(client, OasisHost, "owner-ab@oasisgrandhall.com", TestPassword);
        var vendorOasisCookie = await LoginAndGetCookieAsync(client, OasisHost, "caterer@gildedfork.example", TestPassword);

        // Upload & verify COI at Location A (Oasis Grand Hall)
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n%%EOF");
        using var uploadForm = BuildMultipartUpload("gilded-coi.pdf", pdfBytes, VendorDocumentTypes.CertificateOfInsurance, "2028-06-01");
        var uploadResp = await SendRawAsync(client, HttpMethod.Post, "/api/vendor/documents", OasisHost, vendorOasisCookie, uploadForm);
        uploadResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var oasisDoc = (await uploadResp.Content.ReadFromJsonAsync<VendorDocumentDto>())!;

        var verifyOasisResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            $"/api/admin/vendor-documents/{oasisDoc.Id}/verify",
            OasisHost,
            ownerCookie,
            new VerifyVendorDocumentRequest(true, true, true, true, true));
        verifyOasisResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Scenario 1: Vendor approved at Location A is NOT visible in Location B's public catalog before B approves them
        var catalogBeforeResp = await SendJsonAsync(client, HttpMethod.Get, "/api/vendors/catalog", GrandviewHost);
        catalogBeforeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var catalogBefore = (await catalogBeforeResp.Content.ReadFromJsonAsync<PublicVendorCatalogResponse>())!;
        catalogBefore.Offerings.Should().NotContain(o => o.VendorDisplayName == "Gilded Fork Catering");

        // Vendor cannot log into Location B before Location B has a relationship with them
        var vendorLoginBeforeResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            "/api/auth/login",
            GrandviewHost,
            body: new LoginRequest("caterer@gildedfork.example", TestPassword, false));
        vendorLoginBeforeResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Scenario 2a: Owner queries sibling candidates for Location B -> sees Gilded Fork (from Oasis), NEVER Owner C's Sunset Petals
        var candidatesResp = await SendJsonAsync(
            client,
            HttpMethod.Get,
            $"/api/admin/vendors/sibling-candidates?venue={GrandviewSlug}",
            OasisHost,
            ownerCookie);
        candidatesResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var candidates = (await candidatesResp.Content.ReadFromJsonAsync<List<SiblingVenueVendorCandidateDto>>())!;
        candidates.Should().Contain(c =>
            c.SourceVenueVendorId == _oasisVenueVendorId
            && c.SourceVenueName == "Oasis Grand Hall"
            && c.BusinessName == "Gilded Fork Catering"
            && c.ActiveOfferingsCount == 1
            && c.DocumentCount == 1);
        candidates.Should().NotContain(c => c.BusinessName == "Sunset Petals Floristry");

        // Scenario 3: Cross-owner isolation — posting Owner C's Sunset Pavilion VenueVendorId returns 403 Forbidden
        var crossOwnerResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            $"/api/admin/vendors/approve-from-sibling?venue={GrandviewSlug}",
            OasisHost,
            ownerCookie,
            new ApproveSiblingVendorRequest(_sunsetVenueVendorId, ApproveImmediately: true, MakeVisibleOnStorefront: true));
        crossOwnerResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Verify pending setup mode: ApproveImmediately = false keeps Crystal String Quartet hidden from Location B storefront
        var quartetCandidate = candidates.Single(c => c.BusinessName == "Crystal String Quartet");
        var pendingResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            $"/api/admin/vendors/approve-from-sibling?venue={GrandviewSlug}",
            OasisHost,
            ownerCookie,
            new ApproveSiblingVendorRequest(
                quartetCandidate.SourceVenueVendorId,
                CopyOfferings: true,
                CopyDocumentsForVerification: true,
                ApproveImmediately: false,
                MakeVisibleOnStorefront: true));
        pendingResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var pendingLinked = (await pendingResp.Content.ReadFromJsonAsync<ApproveSiblingVendorResponse>())!;
        pendingLinked.VenueVendor.ApprovalStatus.Should().Be(VenueVendorApprovalStatuses.PendingSetup);
        pendingLinked.VenueVendor.IsVisibleOnStorefront.Should().BeFalse();

        // Scenario 2b: Approve Gilded Fork at Location B via shortcut
        var approveResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            $"/api/admin/vendors/approve-from-sibling?venue={GrandviewSlug}",
            OasisHost,
            ownerCookie,
            new ApproveSiblingVendorRequest(
                _oasisVenueVendorId,
                CopyOfferings: true,
                CopyDocumentsForVerification: true,
                ApproveImmediately: true,
                MakeVisibleOnStorefront: true));
        approveResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var approved = (await approveResp.Content.ReadFromJsonAsync<ApproveSiblingVendorResponse>())!;
        approved.VenueVendor.VendorAccountId.Should().Be(_sharedVendorAccountId);
        approved.VenueVendor.Id.Should().NotBe(_oasisVenueVendorId);
        approved.VenueVendor.ApprovalStatus.Should().Be(VenueVendorApprovalStatuses.Approved);
        approved.VenueVendor.IsVisibleOnStorefront.Should().BeTrue();
        approved.OfferingsCopiedCount.Should().Be(1);
        approved.DocumentsCarriedOverCount.Should().Be(1);

        // Zero duplicate VendorAccount or ApplicationUser rows created
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var matchingAccounts = await db.VendorAccounts.CountAsync(a => a.Email == "caterer@gildedfork.example");
            matchingAccounts.Should().Be(1);
            var matchingUsers = await db.Users.CountAsync(u => u.Email == "caterer@gildedfork.example");
            matchingUsers.Should().Be(1);
        }

        // Vendor immediately logs into Location B with existing credentials
        var vendorGrandviewCookie = await LoginAndGetCookieAsync(client, GrandviewHost, "caterer@gildedfork.example", TestPassword);
        vendorGrandviewCookie.Should().NotBeNullOrWhiteSpace();

        // Location B public catalog now shows Gilded Fork (Approved), NOT Crystal String Quartet (PendingSetup)
        var catalogAfterResp = await SendJsonAsync(client, HttpMethod.Get, "/api/vendors/catalog", GrandviewHost);
        catalogAfterResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var catalogAfter = (await catalogAfterResp.Content.ReadFromJsonAsync<PublicVendorCatalogResponse>())!;
        catalogAfter.Offerings.Should().ContainSingle(o => o.VendorDisplayName == "Gilded Fork Catering" && o.Name == "Plated 3-Course Dinner");
        catalogAfter.Offerings.Should().NotContain(o => o.VendorDisplayName == "Crystal String Quartet");

        // Shared documents view shows BOTH Location B's carried-over COI (Uploaded) and Location A's COI (Verified)
        var sharedDocsResp = await SendJsonAsync(
            client,
            HttpMethod.Get,
            $"/api/admin/vendors/{approved.VenueVendor.Id}/shared-documents?venue={GrandviewSlug}",
            OasisHost,
            ownerCookie);
        sharedDocsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sharedDocs = (await sharedDocsResp.Content.ReadFromJsonAsync<List<SharedVendorDocumentViewDto>>())!;
        sharedDocs.Should().HaveCount(2);

        var grandviewDoc = sharedDocs.Single(d => d.IsCurrentVenueDocument);
        var oasisDocView = sharedDocs.Single(d => !d.IsCurrentVenueDocument);
        grandviewDoc.VerificationStatus.Should().Be(VendorDocumentStatuses.Uploaded);
        oasisDocView.VerificationStatus.Should().Be(VendorDocumentStatuses.Verified);
        oasisDocView.SourceVenueName.Should().Be("Oasis Grand Hall");

        // Location B can download the carried-over COI and independently reject/verify it without altering Location A
        var grandviewDownloadResp = await SendJsonAsync(
            client,
            HttpMethod.Get,
            $"/api/vendor-documents/{grandviewDoc.DocumentId}/download?venue={GrandviewSlug}",
            OasisHost,
            ownerCookie);
        grandviewDownloadResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await grandviewDownloadResp.Content.ReadAsByteArrayAsync()).Should().Equal(pdfBytes);

        var rejectAtGrandviewResp = await SendJsonAsync(
            client,
            HttpMethod.Post,
            $"/api/admin/vendor-documents/{grandviewDoc.DocumentId}/verify?venue={GrandviewSlug}",
            OasisHost,
            ownerCookie,
            new VerifyVendorDocumentRequest(
                Approve: false,
                DocumentReadable: true,
                BusinessOrPersonMatches: true,
                CoverageOrLicenseTypeMatches: false,
                ExpiryDateConfirmed: true,
                RejectionReason: "Needs Grandview Manor listed as additional insured."));
        rejectAtGrandviewResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Verify Location B's COI is Rejected while Location A's COI remains untouched as Verified
        var sharedDocsAfterResp = await SendJsonAsync(
            client,
            HttpMethod.Get,
            $"/api/admin/vendors/{approved.VenueVendor.Id}/shared-documents?venue={GrandviewSlug}",
            OasisHost,
            ownerCookie);
        var sharedDocsAfter = (await sharedDocsAfterResp.Content.ReadFromJsonAsync<List<SharedVendorDocumentViewDto>>())!;
        sharedDocsAfter.Single(d => d.IsCurrentVenueDocument).VerificationStatus.Should().Be(VendorDocumentStatuses.Rejected);
        sharedDocsAfter.Single(d => !d.IsCurrentVenueDocument).VerificationStatus.Should().Be(VendorDocumentStatuses.Verified);
    }

    private HttpClient CreateNoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private static async Task<string> LoginAndGetCookieAsync(HttpClient client, string host, string email, string password)
    {
        var resp = await SendJsonAsync(client, HttpMethod.Post, "/api/auth/login", host, body: new LoginRequest(email, password, false));
        resp.StatusCode.Should().Be(HttpStatusCode.OK, $"login failed for {email} on {host}");
        var setCookies = resp.Headers.GetValues("Set-Cookie");
        return string.Join("; ", setCookies.Select(c => c.Split(';')[0]));
    }

    private static async Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string host,
        string? cookie = null,
        object? body = null)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Host = host;
        if (!string.IsNullOrWhiteSpace(cookie))
        {
            req.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(req);
    }

    private static async Task<HttpResponseMessage> SendRawAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string host,
        string cookie,
        HttpContent content)
    {
        using var req = new HttpRequestMessage(method, path) { Content = content };
        req.Headers.Host = host;
        req.Headers.TryAddWithoutValidation("Cookie", cookie);
        return await client.SendAsync(req);
    }

    private static MultipartFormDataContent BuildMultipartUpload(
        string fileName,
        byte[] bytes,
        string documentType,
        string expiresOn)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "file", fileName);
        form.Add(new StringContent(documentType), "documentType");
        form.Add(new StringContent(expiresOn), "expiresOn");
        return form;
    }
}

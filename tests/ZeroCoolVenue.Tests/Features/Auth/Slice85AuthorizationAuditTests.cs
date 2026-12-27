using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Vendors;
using ZeroCoolVenue.Shared.UI.Features.VenueAdmin;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Infrastructure.Identity;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Auth;

public sealed class Slice85AuthorizationAuditTests : IAsyncLifetime, IAsyncDisposable
{
    private const string HostA = "oasisgrandhall.com";
    private const string HostB = "grandview.zerocoolvenue.com";
    private const string HostC = "sunset.zerocoolvenue.com";
    private const string TestPassword = "VenuePass123";

    private SqliteConnection _connection = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private string _tempDocRoot = null!;

    private Guid _tenantAId;
    private Guid _tenantBId;
    private Guid _tenantCId;

    private Guid _ownerUserId;
    private Guid _staffUserId;
    private Guid _venueBSpaceId;
    private Guid _venueADocId;
    private Guid _venueBDocId;

    public async Task InitializeAsync()
    {
        _tempDocRoot = Path.Combine(Path.GetTempPath(), $"zcv-slice85-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDocRoot);

        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();

        _factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                    services.PostConfigure<VendorMarketplacePolicyOptions>(opts =>
                    {
                        opts.PrivateDocumentRootPath = _tempDocRoot;
                    });
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var timeProvider = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await db.Database.EnsureCreatedAsync();
        await OasisGrandHallSeeder.SeedAsync(db, timeProvider, CancellationToken.None);
        await IdentitySeeder.SeedRolesAsync(roleManager, CancellationToken.None);

        var oasis = await db.Tenants.AsNoTracking().SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _tenantAId = oasis.Id;
        _tenantBId = CreateAdditionalTenant(db, timeProvider, "Grandview Manor", "grandview-manor", HostB, "Tulsa, OK 74103");
        _tenantCId = CreateAdditionalTenant(db, timeProvider, "Sunset Pavilion", "sunset-pavilion", HostC, "Norman, OK 73069");

        // Venue B space to verify cross-venue ID tampering fails when scoped to Venue A
        _venueBSpaceId = Guid.NewGuid();
        db.VenueSpaces.Add(new VenueSpace
        {
            Id = _venueBSpaceId,
            TenantId = _tenantBId,
            Slug = "grandview-ballroom",
            Name = "Grandview Ballroom",
            CapacityMin = 50,
            CapacityMax = 300,
            Description = "Main ballroom at Grandview Manor",
            AmenitiesJson = "[]",
            PresentationJson = "{}",
            SortOrder = 1,
            IsActive = true
        });
        await db.SaveChangesAsync();

        // Owner belongs to Venue A and Venue B (NOT Venue C)
        var owner = await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner@audit.example", TestPassword, "Dana Owner",
            _tenantAId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "owner@audit.example", TestPassword, "Dana Owner",
            _tenantBId, VenueMembershipRoles.Owner, isPrimaryOwner: true);
        _ownerUserId = owner.Id;

        // Staff: Manager at Venue A, ReadOnly at Venue B, NO membership at Venue C
        var staff = await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "staff@audit.example", TestPassword, "Sam Staff",
            _tenantAId, VenueMembershipRoles.Manager, isPrimaryOwner: false);
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "staff@audit.example", TestPassword, "Sam Staff",
            _tenantBId, VenueMembershipRoles.ReadOnly, isPrimaryOwner: false);
        _staffUserId = staff.Id;

        // Deactivated member at Venue A (still has legacy ApplicationUser.TenantId == _tenantAId!)
        await IdentitySeeder.EnsureVenueMemberAsync(
            db, userManager, roleManager, timeProvider,
            "deactivated@audit.example", TestPassword, "Former Staff",
            _tenantAId, VenueMembershipRoles.Manager, isPrimaryOwner: false, isActive: false);

        // Platform Administrator (global cross-venue access)
        await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, timeProvider,
            "platform-admin@audit.example", TestPassword, "Platform Admin",
            AppRoles.Administrator, tenantId: null, isActive: true);

        // Vendor approved at Venue A only (not Venue B)
        var vendorUser = await IdentitySeeder.EnsureUserAsync(
            userManager, roleManager, timeProvider,
            "vendor-a@audit.example", TestPassword, "Chef Alex",
            AppRoles.Vendor, tenantId: null, isActive: true);

        var now = timeProvider.GetUtcNow();
        var vendorAccountA = new VendorAccount
        {
            Id = Guid.NewGuid(),
            UserId = vendorUser.Id,
            BusinessName = "Alpha Catering",
            ContactName = "Chef Alex",
            Email = "vendor-a@audit.example",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        var venueVendorA = new VenueVendor
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantAId,
            VendorAccountId = vendorAccountA.Id,
            PrimaryCategory = VendorCategories.Catering,
            ApprovalStatus = VenueVendorApprovalStatuses.Approved,
            PhotoUrlsJson = "[]",
            IsVisibleOnStorefront = true,
            ApprovedAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        // Separate vendor at Venue B
        var vendorAccountB = new VendorAccount
        {
            Id = Guid.NewGuid(),
            UserId = null,
            BusinessName = "Beta Catering",
            ContactName = "Chef Blair",
            Email = "vendor-b@audit.example",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        var venueVendorB = new VenueVendor
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantBId,
            VendorAccountId = vendorAccountB.Id,
            PrimaryCategory = VendorCategories.Catering,
            ApprovalStatus = VenueVendorApprovalStatuses.Approved,
            PhotoUrlsJson = "[]",
            IsVisibleOnStorefront = true,
            ApprovedAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        // Private compliance documents at Venue A and Venue B
        _venueADocId = Guid.NewGuid();
        _venueBDocId = Guid.NewGuid();

        var docARelPath = Path.Combine(_tenantAId.ToString("N"), venueVendorA.Id.ToString("N"), $"{_venueADocId:N}.pdf");
        var docBRelPath = Path.Combine(_tenantBId.ToString("N"), venueVendorB.Id.ToString("N"), $"{_venueBDocId:N}.pdf");
        WriteDummyPdf(Path.Combine(_tempDocRoot, docARelPath), "Venue A COI");
        WriteDummyPdf(Path.Combine(_tempDocRoot, docBRelPath), "Venue B COI");

        db.VendorAccounts.AddRange(vendorAccountA, vendorAccountB);
        db.VenueVendors.AddRange(venueVendorA, venueVendorB);
        db.VendorDocuments.AddRange(
            new VendorDocument
            {
                Id = _venueADocId,
                TenantId = _tenantAId,
                VenueVendorId = venueVendorA.Id,
                DocumentType = VendorDocumentTypes.CertificateOfInsurance,
                CredentialScope = VendorCredentialScopes.Company,
                OriginalFileName = "venue-a-coi.pdf",
                ContentType = "application/pdf",
                StorageKey = docARelPath,
                VerificationStatus = VendorDocumentStatuses.Verified,
                VerificationChecklistJson = "{}",
                UploadedAtUtc = now
            },
            new VendorDocument
            {
                Id = _venueBDocId,
                TenantId = _tenantBId,
                VenueVendorId = venueVendorB.Id,
                DocumentType = VendorDocumentTypes.CertificateOfInsurance,
                CredentialScope = VendorCredentialScopes.Company,
                OriginalFileName = "venue-b-coi.pdf",
                ContentType = "application/pdf",
                StorageKey = docBRelPath,
                VerificationStatus = VendorDocumentStatuses.Verified,
                VerificationChecklistJson = "{}",
                UploadedAtUtc = now
            });

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
        if (Directory.Exists(_tempDocRoot))
        {
            Directory.Delete(_tempDocRoot, recursive: true);
        }
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    [Fact]
    public async Task Owner_CrossVenueReadWriteOnNonMemberVenueC_DeniedAndCrossVenueEntityIdTamperingBlocked()
    {
        using var client = CreateNoRedirectClient();
        var ownerCookie = await LoginAndGetCookieAsync(client, HostA, "owner@audit.example", TestPassword);

        // Read & Write attempts against non-member Venue C via Host, ?venue=C, and X-Venue-Slug: C -> all 403
        var deniedReadHost = await SendAsync(client, HttpMethod.Get, "/api/admin/settings", HostC, ownerCookie);
        var deniedReadQuery = await SendAsync(client, HttpMethod.Get, "/api/admin/pipeline/reservations?venue=sunset-pavilion", HostA, ownerCookie);
        var deniedReadHeader = await SendAsync(client, HttpMethod.Get, "/api/admin/payments/history", HostA, ownerCookie, venueHeader: "sunset-pavilion");
        var deniedWriteQuery = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/admin/catalog/spaces?venue=sunset-pavilion",
            HostA,
            ownerCookie,
            body: new UpsertVenueSpaceRequest("hacked", "Hacked", 10, 50, "Desc", [], 1, true));

        deniedReadHost.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        deniedReadQuery.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        deniedReadHeader.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        deniedWriteQuery.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Cross-venue entity ID tampering: delete Venue B's space while scoped to Venue A -> 404 & untouched
        var tamperResp = await SendAsync(client, HttpMethod.Delete, $"/api/admin/catalog/spaces/{_venueBSpaceId}", HostA, ownerCookie);
        tamperResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Confirm Venue B space still exists when queried properly under Venue B
        var verifyBResp = await SendAsync(client, HttpMethod.Get, "/api/admin/catalog/spaces?venue=grandview-manor", HostA, ownerCookie);
        verifyBResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var spacesB = await verifyBResp.Content.ReadFromJsonAsync<List<VenueSpaceResponse>>();
        spacesB.Should().Contain(s => s.Id == _venueBSpaceId);
    }

    [Fact]
    public async Task PerVenueStaffRoles_EnforceManagerAtA_ReadOnlyAtB_AndNoAccessAtC()
    {
        using var client = CreateNoRedirectClient();
        var staffCookie = await LoginAndGetCookieAsync(client, HostA, "staff@audit.example", TestPassword);

        // At Venue A (Manager): operational reads & writes succeed, team management writes -> 403 (RequireVenueOwner)
        var readA = await SendAsync(client, HttpMethod.Get, "/api/admin/settings", HostA, staffCookie);
        var writeSpaceA = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/admin/catalog/spaces",
            HostA,
            staffCookie,
            body: new UpsertVenueSpaceRequest("manager-lounge", "Manager Lounge", 20, 80, "Added by Manager", [], 99, true));
        var forbiddenTeamAddA = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/admin/team",
            HostA,
            staffCookie,
            body: new AddVenueAdminRequest("Rogue Admin", "rogue@audit.example", TestPassword));

        readA.StatusCode.Should().Be(HttpStatusCode.OK);
        writeSpaceA.StatusCode.Should().Be(HttpStatusCode.Created);
        forbiddenTeamAddA.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // At Venue B (ReadOnly): admin GET endpoints succeed, ALL mutating endpoints -> 403
        var readSettingsB = await SendAsync(client, HttpMethod.Get, "/api/admin/settings?venue=grandview-manor", HostA, staffCookie);
        var readPipelineB = await SendAsync(client, HttpMethod.Get, "/api/admin/pipeline/reservations?venue=grandview-manor", HostA, staffCookie);
        var readPaymentsB = await SendAsync(client, HttpMethod.Get, "/api/admin/payments/history?venue=grandview-manor", HostA, staffCookie);
        var readVendorsB = await SendAsync(client, HttpMethod.Get, "/api/admin/vendors/?venue=grandview-manor", HostA, staffCookie);
        var readDocB = await SendAsync(client, HttpMethod.Get, $"/api/vendor-documents/{_venueBDocId}/download?venue=grandview-manor", HostA, staffCookie);

        var writeSpaceB = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/admin/catalog/spaces?venue=grandview-manor",
            HostA,
            staffCookie,
            body: new UpsertVenueSpaceRequest("readonly-attempt", "No Write", 10, 40, "Blocked", [], 1, true));
        var writeSettingsB = await SendAsync(
            client,
            HttpMethod.Put,
            "/api/admin/settings?venue=grandview-manor",
            HostA,
            staffCookie,
            body: new UpdateVenueSettingsRequest(
                "Hacked", "America/Chicago", null, null, null, null,
                new VenueBrandingDto("T", "#111111", "#222222", "#333333", "#444444", "serif", "sans-serif"),
                new VenueBookingRulesDto([1], 10, 18, 60, 24),
                new VenuePaymentRulesDto(50000, true, 30)));
        var writeInviteVendorB = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/admin/vendors/invite?venue=grandview-manor",
            HostA,
            staffCookie,
            body: new InviteVendorRequest("Blocked Vendor", VendorCategories.Catering, "blocked@vendor.example"));

        readSettingsB.StatusCode.Should().Be(HttpStatusCode.OK);
        readPipelineB.StatusCode.Should().Be(HttpStatusCode.OK);
        readPaymentsB.StatusCode.Should().Be(HttpStatusCode.OK);
        readVendorsB.StatusCode.Should().Be(HttpStatusCode.OK);
        readDocB.StatusCode.Should().Be(HttpStatusCode.OK);

        writeSpaceB.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        writeSettingsB.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        writeInviteVendorB.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // At Venue C (No membership): both reads and writes -> 403
        var readC = await SendAsync(client, HttpMethod.Get, "/api/admin/settings?venue=sunset-pavilion", HostA, staffCookie);
        var writeC = await SendAsync(
            client,
            HttpMethod.Post,
            "/api/admin/catalog/spaces?venue=sunset-pavilion",
            HostA,
            staffCookie,
            body: new UpsertVenueSpaceRequest("c-attempt", "Blocked", 10, 40, "Blocked", [], 1, true));

        readC.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        writeC.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ComplianceDocumentDownload_AllowsMultiVenueOwnerOnB_DeniesDeactivatedMemberOnA_AndAllowsPlatformAdmin()
    {
        using var client = CreateNoRedirectClient();

        // 1. Multi-venue owner logged into HostA downloads Venue B's private document with ?venue=grandview-manor
        var ownerCookie = await LoginAndGetCookieAsync(client, HostA, "owner@audit.example", TestPassword);
        var ownerDocB = await SendAsync(client, HttpMethod.Get, $"/api/vendor-documents/{_venueBDocId}/download?venue=grandview-manor", HostA, ownerCookie);
        ownerDocB.StatusCode.Should().Be(HttpStatusCode.OK);

        // Owner trying to download Venue B's document WITHOUT switching away from Venue A -> 404 (tenant filter blocks)
        var ownerDocBWrongContext = await SendAsync(client, HttpMethod.Get, $"/api/vendor-documents/{_venueBDocId}/download", HostA, ownerCookie);
        ownerDocBWrongContext.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 2. Staff member is active, logs in, then gets deactivated -> stale cookie with tenant_id claim MUST be denied on doc download!
        var tempStaffCookie = await LoginAndGetCookieAsync(client, HostA, "staff@audit.example", TestPassword);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var m = await db.UserVenueMemberships.SingleAsync(x => x.UserId == _staffUserId && x.TenantId == _tenantAId);
            m.IsActive = false;
            await db.SaveChangesAsync();
        }

        try
        {
            var revokedDocA = await SendAsync(client, HttpMethod.Get, $"/api/vendor-documents/{_venueADocId}/download", HostA, tempStaffCookie);
            revokedDocA.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var m = await db.UserVenueMemberships.SingleAsync(x => x.UserId == _staffUserId && x.TenantId == _tenantAId);
            m.IsActive = true;
            await db.SaveChangesAsync();
        }

        // 3. Platform Administrator retains cross-venue access across A, B, and C
        var platformCookie = await LoginAndGetCookieAsync(client, HostA, "platform-admin@audit.example", TestPassword);
        var adminDocA = await SendAsync(client, HttpMethod.Get, $"/api/vendor-documents/{_venueADocId}/download", HostA, platformCookie);
        var adminDocB = await SendAsync(client, HttpMethod.Get, $"/api/vendor-documents/{_venueBDocId}/download?venue=grandview-manor", HostA, platformCookie);
        var adminSettingsC = await SendAsync(client, HttpMethod.Get, "/api/admin/settings?venue=sunset-pavilion", HostA, platformCookie);

        adminDocA.StatusCode.Should().Be(HttpStatusCode.OK);
        adminDocB.StatusCode.Should().Be(HttpStatusCode.OK);
        adminSettingsC.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task VendorAccount_StaysIsolatedPerVenueAndCannotSpoofAdminOrSiblingVenue()
    {
        using var client = CreateNoRedirectClient();
        var vendorCookie = await LoginAndGetCookieAsync(client, HostA, "vendor-a@audit.example", TestPassword);

        // Vendor works normally on Venue A
        var profileA = await SendAsync(client, HttpMethod.Get, "/api/vendor/profile", HostA, vendorCookie);
        var docA = await SendAsync(client, HttpMethod.Get, $"/api/vendor-documents/{_venueADocId}/download", HostA, vendorCookie);
        profileA.StatusCode.Should().Be(HttpStatusCode.OK);
        docA.StatusCode.Should().Be(HttpStatusCode.OK);

        // Vendor cannot access Venue B vendor endpoints, cannot spoof ?venue=grandview-manor, and cannot touch /api/admin/*
        var profileB = await SendAsync(client, HttpMethod.Get, "/api/vendor/profile", HostB, vendorCookie);
        var docBSpoof = await SendAsync(client, HttpMethod.Get, $"/api/vendor-documents/{_venueBDocId}/download?venue=grandview-manor", HostA, vendorCookie);
        var adminSettings = await SendAsync(client, HttpMethod.Get, "/api/admin/settings", HostA, vendorCookie);

        profileB.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        docBSpoof.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        adminSettings.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Owner_CanUpdatePerVenueStaffRole_AndSoleOwnerDemotionIsBlocked()
    {
        using var client = CreateNoRedirectClient();
        var ownerCookie = await LoginAndGetCookieAsync(client, HostA, "owner@audit.example", TestPassword);
        var staffCookie = await LoginAndGetCookieAsync(client, HostA, "staff@audit.example", TestPassword);

        // Demoting sole active Owner at Venue A -> 400 Bad Request
        var demoteSoleOwner = await SendAsync(
            client,
            HttpMethod.Put,
            $"/api/admin/team/{_ownerUserId}/role",
            HostA,
            ownerCookie,
            body: new UpdateVenueMemberRoleRequest(VenueMembershipRoles.Manager));
        demoteSoleOwner.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Demote staff from Manager to ReadOnly at Venue A -> 200 OK
        var demoteStaff = await SendAsync(
            client,
            HttpMethod.Put,
            $"/api/admin/team/{_staffUserId}/role",
            HostA,
            ownerCookie,
            body: new UpdateVenueMemberRoleRequest(VenueMembershipRoles.ReadOnly));
        demoteStaff.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedMember = await demoteStaff.Content.ReadFromJsonAsync<VenueTeamMemberResponse>();
        updatedMember!.Role.Should().Be(VenueMembershipRoles.ReadOnly);

        try
        {
            // Staff's subsequent write at Venue A is immediately denied (403) while reads still work (200)
            var staffReadA = await SendAsync(client, HttpMethod.Get, "/api/admin/settings", HostA, staffCookie);
            var staffWriteA = await SendAsync(
                client,
                HttpMethod.Post,
                "/api/admin/catalog/spaces",
                HostA,
                staffCookie,
                body: new UpsertVenueSpaceRequest("after-demote", "Blocked", 10, 40, "Blocked", [], 1, true));

            staffReadA.StatusCode.Should().Be(HttpStatusCode.OK);
            staffWriteA.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            // Restore staff role to Manager so test order never affects other tests
            await SendAsync(
                client,
                HttpMethod.Put,
                $"/api/admin/team/{_staffUserId}/role",
                HostA,
                ownerCookie,
                body: new UpdateVenueMemberRoleRequest(VenueMembershipRoles.Manager));
        }
    }

    private HttpClient CreateNoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string host,
        string? cookie = null,
        string? venueHeader = null,
        object? body = null)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Host = host;
        if (!string.IsNullOrWhiteSpace(cookie))
        {
            req.Headers.Add("Cookie", cookie);
        }

        if (!string.IsNullOrWhiteSpace(venueHeader))
        {
            req.Headers.Add(AdminVenueUrlHelper.VenueHeaderName, venueHeader);
        }

        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        return await client.SendAsync(req);
    }

    private static async Task<string> LoginAndGetCookieAsync(HttpClient client, string host, string email, string password)
    {
        var resp = await SendAsync(client, HttpMethod.Post, "/api/auth/login", host, body: new LoginRequest(email, password));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        resp.Headers.TryGetValues("Set-Cookie", out var setCookies).Should().BeTrue();
        return string.Join("; ", setCookies!.Select(c => c.Split(';', 2)[0].Trim()));
    }

    private static void WriteDummyPdf(string fullPath, string label)
    {
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(fullPath, Encoding.ASCII.GetBytes($"%PDF-1.4\n% {label}\n%%EOF\n"));
    }

    private static Guid CreateAdditionalTenant(
        AppDbContext db,
        TimeProvider timeProvider,
        string name,
        string slug,
        string host,
        string cityStateZip)
    {
        var tenantId = Guid.NewGuid();
        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Name = name,
            Slug = slug,
            IsActive = true,
            MaxAdminSeats = 5,
            TimeZoneId = "America/Chicago",
            ContactEmail = $"events@{slug}.example",
            CityStateZip = cityStateZip,
            ThemeJson = JsonSerializer.Serialize(new TenantThemeConfig(
                Tagline: $"Welcome to {name}",
                PrimaryColor: "#1B365D",
                SecondaryColor: "#F8F5F0",
                AccentColor: "#C5A059",
                TextColor: "#222222",
                HeadingFont: "'Cormorant Garamond', serif",
                BodyFont: "'Plus Jakarta Sans', sans-serif")),
            BookingRulesJson = JsonSerializer.Serialize(new TenantBookingRules([1, 2, 3, 4, 5, 6], 10, 18, 60, 24)),
            PaymentRulesJson = JsonSerializer.Serialize(new TenantPaymentRules(50000, true, 30)),
            ProviderConfigJson = "{}",
            CreatedAtUtc = timeProvider.GetUtcNow(),
            Domains =
            [
                new TenantDomain
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    HostName = host,
                    IsPrimary = true,
                    SslVerified = true
                }
            ]
        });
        return tenantId;
    }
}

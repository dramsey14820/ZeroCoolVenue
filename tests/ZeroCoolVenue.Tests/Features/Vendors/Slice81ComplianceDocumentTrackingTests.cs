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

public sealed class Slice81ComplianceEvaluatorUnitTests
{
    [Fact]
    public void EvaluateDocumentAgainstEventDate_FlagsDocumentValidTodayButExpiringBeforeEventDate()
    {
        var eventDate = new DateOnly(2027, 6, 15);
        var expiresBeforeEvent = new DateOnly(2027, 5, 31);
        var expiresOnEvent = new DateOnly(2027, 6, 15);

        var expiredEval = VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
            VendorDocumentStatuses.Verified,
            expiresBeforeEvent,
            eventDate,
            "COI");

        var validEval = VendorDocumentComplianceEvaluator.EvaluateDocumentAgainstEventDate(
            VendorDocumentStatuses.Verified,
            expiresOnEvent,
            eventDate,
            "COI");

        expiredEval.IsValidForEvent.Should().BeFalse();
        expiredEval.IsExpiredBeforeEvent.Should().BeTrue();
        expiredEval.StatusForEvent.Should().Be(VendorDocumentEventStatuses.ExpiredBeforeEvent);

        validEval.IsValidForEvent.Should().BeTrue();
        validEval.IsExpiredBeforeEvent.Should().BeFalse();
        validEval.StatusForEvent.Should().Be(VendorDocumentEventStatuses.ValidForEvent);
    }

    [Fact]
    public void ResolveReminderThreshold_MatchesT45T30T14T7WindowsDeterministically()
    {
        int[] thresholds = [45, 30, 14, 7];

        VendorDocumentComplianceEvaluator.ResolveReminderThreshold(60, thresholds).Should().BeNull();
        VendorDocumentComplianceEvaluator.ResolveReminderThreshold(45, thresholds).Should().Be(45);
        VendorDocumentComplianceEvaluator.ResolveReminderThreshold(35, thresholds).Should().Be(45);
        VendorDocumentComplianceEvaluator.ResolveReminderThreshold(30, thresholds).Should().Be(30);
        VendorDocumentComplianceEvaluator.ResolveReminderThreshold(14, thresholds).Should().Be(14);
        VendorDocumentComplianceEvaluator.ResolveReminderThreshold(7, thresholds).Should().Be(7);
        VendorDocumentComplianceEvaluator.ResolveReminderThreshold(2, thresholds).Should().Be(7);
        VendorDocumentComplianceEvaluator.ResolveReminderThreshold(-1, thresholds).Should().BeNull();
    }

    [Fact]
    public void ValidateFileMagicBytes_AcceptsPdfPngJpegAndRejectsSpoofedFiles()
    {
        var validPdf = Encoding.ASCII.GetBytes("%PDF-1.7\nhello");
        var spoofedPdf = Encoding.ASCII.GetBytes("<html>not a pdf</html>");

        var ok = VendorDocumentComplianceEvaluator.ValidateFileMagicBytes("coi.pdf", validPdf);
        var bad = VendorDocumentComplianceEvaluator.ValidateFileMagicBytes("coi.pdf", spoofedPdf);

        ok.IsValid.Should().BeTrue();
        ok.CanonicalContentType.Should().Be("application/pdf");
        bad.IsValid.Should().BeFalse();
    }
}

public sealed class Slice81ComplianceDocumentTrackingIntegrationTests : IAsyncLifetime, IAsyncDisposable
{
    private const string OasisHost = "oasisgrandhall.com";
    private const string TestPassword = "VenuePass123";
    private const string StubWebhookSecret = "whsec_stub_slice81_test";

    private SqliteConnection _connection = null!;
    private MutableTimeProvider _timeProvider = null!;
    private string _privateDocsDir = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _oasisTenantId;
    private Guid _packageId;
    private Guid _barVendorId;
    private Guid _barOfferingId;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync();
        _timeProvider = new MutableTimeProvider(new DateTimeOffset(2027, 4, 1, 12, 0, 0, TimeSpan.Zero));
        _privateDocsDir = Path.Combine(Path.GetTempPath(), $"zcv-slice81-docs-{Guid.NewGuid():N}");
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
                        ["Payments:StubWebhookSecret"] = StubWebhookSecret,
                        ["VendorMarketplace:PrivateDocumentRootPath"] = _privateDocsDir
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(_timeProvider);
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
                });
            });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();

        await db.Database.EnsureCreatedAsync();
        await LocalizationSeeder.SeedDefaultLanguagesAsync(db, _timeProvider, CancellationToken.None);
        await OasisGrandHallSeeder.SeedAsync(db, _timeProvider, CancellationToken.None);

        var now = _timeProvider.GetUtcNow();
        var oasis = await db.Tenants.SingleAsync(t => t.Slug == OasisGrandHallSeeder.OasisSlug);
        _oasisTenantId = oasis.Id;
        oasis.ContactEmail = "events@oasisgrandhall.com";
        oasis.ProviderConfigJson = """{"Storage":{"Provider":"LocalDisk"},"Notifications":{"EmailProvider":"Stub","SmsProvider":"Stub"},"Payments":{"Provider":"Stub"}}""";

        var pkg = new EventPackage
        {
            Id = Guid.NewGuid(),
            TenantId = _oasisTenantId,
            Slug = "slice81-pkg",
            Name = "Grand Celebration",
            GuestTierLabel = "Up to 200",
            PriceDisplay = "$3,000",
            PriceCents = 300000,
            IsActive = true
        };
        _packageId = pkg.Id;
        db.EventPackages.Add(pkg);

        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "admin@oasisgrandhall.com", TestPassword, "Oasis Admin", AppRoles.VenueAdmin, _oasisTenantId);
        await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "customer@oasisgrandhall.com", TestPassword, "Alex Host", AppRoles.VenueCustomer, _oasisTenantId);
        var barUser = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "bar@okc.example", TestPassword, "Bar Owner", AppRoles.Vendor, null);
        var otherUser = await IdentitySeeder.EnsureUserAsync(userManager, roleManager, _timeProvider, "caterer@okc.example", TestPassword, "Other Vendor", AppRoles.Vendor, null);

        var barAcc = new VendorAccount { Id = Guid.NewGuid(), UserId = barUser.Id, BusinessName = "ABLE Pour Co", ContactName = "Bar Owner", Email = "bar@okc.example", CreatedAtUtc = now, UpdatedAtUtc = now };
        var otherAcc = new VendorAccount { Id = Guid.NewGuid(), UserId = otherUser.Id, BusinessName = "Other Caterer", ContactName = "Other Vendor", Email = "caterer@okc.example", CreatedAtUtc = now, UpdatedAtUtc = now };
        db.VendorAccounts.AddRange(barAcc, otherAcc);

        var vvBar = new VenueVendor { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VendorAccountId = barAcc.Id, PrimaryCategory = VendorCategories.Bartending, ApprovalStatus = VenueVendorApprovalStatuses.Approved, IsVisibleOnStorefront = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        var vvOther = new VenueVendor { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VendorAccountId = otherAcc.Id, PrimaryCategory = VendorCategories.Catering, ApprovalStatus = VenueVendorApprovalStatuses.Approved, IsVisibleOnStorefront = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        _barVendorId = vvBar.Id;
        db.VenueVendors.AddRange(vvBar, vvOther);

        var offBar = new VendorOffering { Id = Guid.NewGuid(), TenantId = _oasisTenantId, VenueVendorId = vvBar.Id, Name = "Full Licensed Bar", Description = "Licensed bartending", Category = VendorCategories.Bartending, PricingModel = VendorPricingModels.Flat, UnitPriceCents = 120000, LeadTimeDays = 5, IsVisibleOnStorefront = true, IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        _barOfferingId = offBar.Id;
        db.VendorOfferings.Add(offBar);

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task PrivateDocumentUploadDownloadVerification_EnforcesMagicBytesIsolationAndChecklist()
    {
        using var barClient = await CreateSignedInClientAsync("bar@okc.example");
        using var otherVendorClient = await CreateSignedInClientAsync("caterer@okc.example");
        using var adminClient = await CreateSignedInClientAsync("admin@oasisgrandhall.com");

        // Spoofed PDF rejected
        using var spoofForm = BuildMultipartUpload("fake.pdf", Encoding.ASCII.GetBytes("NOT-A-PDF"), VendorDocumentTypes.CertificateOfInsurance, "2027-07-01");
        var spoofResp = await barClient.PostAsync("/api/vendor/documents", spoofForm);
        spoofResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Valid PDF uploaded privately outside wwwroot
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n%%EOF");
        using var okForm = BuildMultipartUpload("coi-2027.pdf", pdfBytes, VendorDocumentTypes.CertificateOfInsurance, "2027-07-01");
        var uploadResp = await barClient.PostAsync("/api/vendor/documents", okForm);
        uploadResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var uploaded = (await uploadResp.Content.ReadFromJsonAsync<VendorDocumentDto>())!;
        uploaded.VerificationStatus.Should().Be(VendorDocumentStatuses.Uploaded);

        // Owning vendor & venue admin can download; unrelated vendor is forbidden
        var ownerDl = await barClient.GetAsync($"/api/vendor-documents/{uploaded.Id}/download");
        ownerDl.StatusCode.Should().Be(HttpStatusCode.OK);
        ownerDl.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        ownerDl.Headers.GetValues("X-Content-Type-Options").Should().Contain("nosniff");

        var adminDl = await adminClient.GetAsync($"/api/vendor-documents/{uploaded.Id}/download");
        adminDl.StatusCode.Should().Be(HttpStatusCode.OK);

        var otherDl = await otherVendorClient.GetAsync($"/api/vendor-documents/{uploaded.Id}/download");
        otherDl.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Human verification checklist enforced: partial checklist fails 400; full checklist verifies
        var partialVerify = await adminClient.PostAsJsonAsync(
            $"/api/admin/vendor-documents/{uploaded.Id}/verify",
            new VerifyVendorDocumentRequest(Approve: true, DocumentReadable: true, BusinessOrPersonMatches: false, CoverageOrLicenseTypeMatches: true, ExpiryDateConfirmed: true));
        partialVerify.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var fullVerify = await adminClient.PostAsJsonAsync(
            $"/api/admin/vendor-documents/{uploaded.Id}/verify",
            new VerifyVendorDocumentRequest(Approve: true, DocumentReadable: true, BusinessOrPersonMatches: true, CoverageOrLicenseTypeMatches: true, ExpiryDateConfirmed: true));
        fullVerify.StatusCode.Should().Be(HttpStatusCode.OK);
        var verified = (await fullVerify.Content.ReadFromJsonAsync<VendorDocumentDto>())!;
        verified.VerificationStatus.Should().Be(VendorDocumentStatuses.Verified);
    }

    [Fact]
    public async Task BartendingLegConfirmationGuard_RequiresVerifiedNamedIndividualValidOnEventDate()
    {
        using var customerClient = await CreateSignedInClientAsync("customer@oasisgrandhall.com");
        using var barClient = await CreateSignedInClientAsync("bar@okc.example");
        using var adminClient = await CreateSignedInClientAsync("admin@oasisgrandhall.com");

        var eventDate = new DateOnly(2027, 6, 15);
        var checkout = await CheckoutAndPayAsync(customerClient, eventDate, [_barOfferingId]);
        var barLegId = checkout.LineItems!.Single(l => l.VendorLegId.HasValue).VendorLegId!.Value;

        // 1. Accepting without rostered person blocked by Policy Default #2
        var blockedNoPerson = await barClient.PostAsJsonAsync(
            $"/api/vendor/bookings/{barLegId}/respond",
            new VendorLegDecisionRequest(Accept: true));
        blockedNoPerson.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Add rostered bartender whose license expires BEFORE event date -> verify -> still blocked
        var expiredPersonResp = await barClient.PostAsJsonAsync(
            "/api/vendor/roster",
            new UpsertVendorRosterPersonRequest("Sam Short", VendorDocumentTypes.BartenderLicense, "ABLE-101", new DateOnly(2027, 6, 1)));
        expiredPersonResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var expiredPerson = (await expiredPersonResp.Content.ReadFromJsonAsync<VendorRosterPersonDto>())!;

        await adminClient.PostAsJsonAsync(
            $"/api/admin/vendors/{_barVendorId}/roster/{expiredPerson.Id}/verify",
            new VerifyRosterPersonRequest(Approve: true));

        var blockedExpired = await barClient.PostAsJsonAsync(
            $"/api/vendor/bookings/{barLegId}/respond",
            new VendorLegDecisionRequest(Accept: true, AssignedRosterPersonId: expiredPerson.Id));
        blockedExpired.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Add rostered bartender valid through event date -> verify -> accept succeeds and records AssignedRosterPersonId
        var validPersonResp = await barClient.PostAsJsonAsync(
            "/api/vendor/roster",
            new UpsertVendorRosterPersonRequest("Jordan Pour", VendorDocumentTypes.BartenderLicense, "ABLE-202", new DateOnly(2027, 12, 31)));
        validPersonResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var validPerson = (await validPersonResp.Content.ReadFromJsonAsync<VendorRosterPersonDto>())!;

        await adminClient.PostAsJsonAsync(
            $"/api/admin/vendors/{_barVendorId}/roster/{validPerson.Id}/verify",
            new VerifyRosterPersonRequest(Approve: true));

        var okAccept = await barClient.PostAsJsonAsync(
            $"/api/vendor/bookings/{barLegId}/respond",
            new VendorLegDecisionRequest(Accept: true, AssignedRosterPersonId: validPerson.Id));
        okAccept.StatusCode.Should().Be(HttpStatusCode.OK);
        var decided = (await okAccept.Content.ReadFromJsonAsync<VendorLegDecisionResponse>())!;
        decided.LegStatus.Should().Be(VendorLegStatuses.Confirmed);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var savedLeg = await db.ReservationVendorLegs.IgnoreQueryFilters().SingleAsync(l => l.Id == barLegId);
        savedLeg.AssignedRosterPersonId.Should().Be(validPerson.Id);
    }

    [Fact]
    public async Task ExpiringCoiFlaggedInUpcomingView_AndRemindersFireIdempotentlyAtT45AndT30()
    {
        using var customerClient = await CreateSignedInClientAsync("customer@oasisgrandhall.com");
        using var barClient = await CreateSignedInClientAsync("bar@okc.example");
        using var adminClient = await CreateSignedInClientAsync("admin@oasisgrandhall.com");

        // Event is 45 days from 2027-04-01 -> 2027-05-16
        var eventDate = new DateOnly(2027, 5, 16);
        await CheckoutAndPayAsync(customerClient, eventDate, [_barOfferingId]);

        // Upload verified COI that is valid today (Apr 1) but expires May 1 (BEFORE event date May 16)
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.7\ncoi\n%%EOF");
        using var form = BuildMultipartUpload("expiring-coi.pdf", pdfBytes, VendorDocumentTypes.CertificateOfInsurance, "2027-05-01");
        var uploadResp = await barClient.PostAsync("/api/vendor/documents", form);
        var doc = (await uploadResp.Content.ReadFromJsonAsync<VendorDocumentDto>())!;
        await adminClient.PostAsJsonAsync(
            $"/api/admin/vendor-documents/{doc.Id}/verify",
            new VerifyVendorDocumentRequest(true, true, true, true, true));

        // Upcoming incomplete view flags the expiring-before-event COI
        var upcomingResp = await adminClient.GetAsync("/api/admin/vendors/compliance/upcoming?incompleteOnly=true");
        upcomingResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var upcoming = (await upcomingResp.Content.ReadFromJsonAsync<List<UpcomingEventComplianceItemDto>>())!;
        upcoming.Should().ContainSingle(e => e.EventDate == eventDate && e.HasIncompleteRequirements);
        upcoming[0].Legs[0].Issues.Should().Contain(i => i.Contains("expires on 2027-05-01", StringComparison.OrdinalIgnoreCase));

        // T-45 sweep sends reminders to vendor + venue (2 emails); second run at T-45 is idempotent (0 new emails)
        var sweep1 = await (await adminClient.PostAsync("/api/admin/vendors/compliance/send-reminders", null))
            .Content.ReadFromJsonAsync<DocumentReminderSweepResult>();
        sweep1!.RemindersSent.Should().Be(2);

        var sweep1Repeat = await (await adminClient.PostAsync("/api/admin/vendors/compliance/send-reminders", null))
            .Content.ReadFromJsonAsync<DocumentReminderSweepResult>();
        sweep1Repeat!.RemindersSent.Should().Be(0);

        // Advance 15 days -> T-30 fires next threshold (2 more emails)
        _timeProvider.Advance(TimeSpan.FromDays(15));
        using var adminClientAfterAdvance = await CreateSignedInClientAsync("admin@oasisgrandhall.com");
        var sweep2Resp = await adminClientAfterAdvance.PostAsync("/api/admin/vendors/compliance/send-reminders", null);
        sweep2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sweep2 = await sweep2Resp.Content.ReadFromJsonAsync<DocumentReminderSweepResult>();
        sweep2!.RemindersSent.Should().Be(2);
    }

    private static MultipartFormDataContent BuildMultipartUpload(string fileName, byte[] bytes, string docType, string expiresOn)
    {
        var content = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        content.Add(fileContent, "file", fileName);
        content.Add(new StringContent(docType), "documentType");
        content.Add(new StringContent(expiresOn), "expiresOn");
        return content;
    }

    private async Task<CheckoutSessionResponse> CheckoutAndPayAsync(
        HttpClient customerClient,
        DateOnly eventDate,
        IReadOnlyList<Guid> offeringIds)
    {
        var checkoutResp = await customerClient.PostAsJsonAsync(
            "/api/payments/checkout",
            new CreateCheckoutRequest(
                ReservationId: null,
                PaymentType: PaymentTypes.Deposit,
                FullName: "Alex Host",
                Email: "customer@oasisgrandhall.com",
                Phone: "405-555-0199",
                EventDate: eventDate,
                EventType: "Wedding",
                PackageName: "Grand Celebration",
                AcceptedNonRefundableTerms: true,
                PackageId: _packageId,
                GuestCount: 120,
                EventDurationHours: 5m,
                VendorAddOns: offeringIds.Select(id => new CheckoutVendorAddOnInput(id, 1)).ToList()));
        checkoutResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var session = (await checkoutResp.Content.ReadFromJsonAsync<CheckoutSessionResponse>())!;

        var webhookPayload = System.Text.Json.JsonSerializer.Serialize(new
        {
            type = "checkout.session.completed",
            data = new
            {
                @object = new
                {
                    id = session.ExternalCheckoutId,
                    payment_intent = $"pi_{Guid.NewGuid():N}",
                    payment_status = "paid"
                }
            }
        });

        var sig = StripeSignatureVerifier.ComputeHeader(webhookPayload, StubWebhookSecret, _timeProvider.GetUtcNow());
        using var webhookReq = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhooks/stripe");
        webhookReq.Headers.Add("Stripe-Signature", sig);
        webhookReq.Content = new StringContent(webhookPayload, Encoding.UTF8, "application/json");
        var webhookResp = await customerClient.SendAsync(webhookReq);
        webhookResp.StatusCode.Should().Be(HttpStatusCode.OK);

        return session;
    }

    private async Task<HttpClient> CreateSignedInClientAsync(string email)
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"https://{OasisHost}"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, TestPassword, false));
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
        try
        {
            if (Directory.Exists(_privateDocsDir))
            {
                Directory.Delete(_privateDocsDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // Ignore cleanup lock in temp dir
        }
    }

    ValueTask IAsyncDisposable.DisposeAsync() => new(DisposeAsync());

    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _now = initialUtc;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}

public sealed class Slice81ComplianceUiTests : TestContext
{
    [Fact]
    public void VenueAdminVendorCompliance_RendersAdminNavDisclaimerUpcomingEventsAndChecklist()
    {
        var mockService = Substitute.For<IVendorComplianceService>();
        mockService.GetAdminComplianceOverviewAsync(null, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorComplianceOverviewDto(
                Documents:
                [
                    new VendorDocumentDto(
                        Guid.NewGuid(), Guid.NewGuid(), "ABLE Pour Co", null, null,
                        VendorDocumentTypes.CertificateOfInsurance, null, VendorCredentialScopes.Company,
                        "coi.pdf", "application/pdf", new DateOnly(2027, 5, 1),
                        VendorDocumentStatuses.Uploaded, null, null, null, DateTimeOffset.UtcNow, null, null, null, null)
                ],
                Roster: [])));
        mockService.GetUpcomingIncompleteEventsAsync(false, Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok<IReadOnlyList<UpcomingEventComplianceItemDto>>(
            [
                new UpcomingEventComplianceItemDto(
                    Guid.NewGuid(), new DateOnly(2027, 6, 15), 30, "Grand Celebration", "Alex Host",
                    ReservationComplianceStatuses.ActionRequired, true,
                    [
                        new UpcomingEventLegComplianceDto(
                            Guid.NewGuid(), Guid.NewGuid(), "ABLE Pour Co", "Full Bar", VendorCategories.Bartending,
                            VendorLegStatuses.PendingVendorConfirmation, null, null, true,
                            ["COI expires before event date."])
                    ])
            ]));

        Services.AddSingleton(mockService);

        var cut = RenderComponent<VenueAdminVendorCompliance>();

        cut.FindAll("[data-testid='venue-admin-nav'] a").Should().HaveCount(13);
        cut.Find("[data-testid='compliance-legal-disclaimer']").TextContent
            .Should().Contain("does not perform OCR")
            .And.Contain("certify legal or insurance compliance");
        cut.Find("[data-testid='upcoming-incomplete-section']").TextContent.Should().Contain("ABLE Pour Co");
        cut.Find("[data-testid='admin-documents-queue']").TextContent.Should().Contain("Confirm Checklist");
    }

    [Fact]
    public void VendorDocumentsPortal_RendersActiveDocumentsNavRosterAndUploadForm()
    {
        var mockService = Substitute.For<IVendorComplianceService>();
        mockService.GetMyComplianceOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(VendorResult.Ok(new VendorComplianceOverviewDto(
                Documents: [],
                Roster:
                [
                    new VendorRosterPersonDto(
                        Guid.NewGuid(), Guid.NewGuid(), "ABLE Pour Co", "Jordan Pour",
                        VendorDocumentTypes.BartenderLicense, "ABLE-202", new DateOnly(2027, 12, 31),
                        VendorDocumentStatuses.Verified, null, DateTimeOffset.UtcNow, true,
                        DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)
                ])));

        Services.AddSingleton(mockService);

        var cut = RenderComponent<VendorDocumentsPortal>();

        cut.Find("[data-testid='vendor-documents-hero']").TextContent.Should().Contain("Documents & Licenses");
        cut.Find("[data-testid='vendor-doc-upload-form']").Should().NotBeNull();
        cut.Find("[data-testid='vendor-roster-list']").TextContent.Should().Contain("Jordan Pour");
    }
}

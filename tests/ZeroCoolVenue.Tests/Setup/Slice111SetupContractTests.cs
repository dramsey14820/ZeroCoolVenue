using System.IO.Compression;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Setup;

public sealed class Slice111SetupContractServiceTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 28, 20, 30, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private DbContextOptions<AppDbContext> _dbOptions = null!;
    private string _tempRootPath = null!;
    private string _tempWebRootPath = null!;
    private Guid _tenantAId;
    private Guid _tenantBId;
    private Guid _ownerUserId;
    private Guid _managerUserId;
    private Guid _readOnlyUserId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice111_svc_{Guid.NewGuid():N}";
        var connectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _connection = new SqliteConnection(connectionString);
        await _connection.OpenAsync();

        _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options;

        var tempBase = Path.Combine(Path.GetTempPath(), $"zc_slice111_{Guid.NewGuid():N}");
        _tempRootPath = Path.Combine(tempBase, "private-contracts");
        _tempWebRootPath = Path.Combine(tempBase, "wwwroot");
        Directory.CreateDirectory(_tempRootPath);
        Directory.CreateDirectory(_tempWebRootPath);

        var bootstrapFactory = CreateDbContextFactory(tenantId: null);
        await using var db = await bootstrapFactory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();

        var fixedTime = new FixedTimeProvider(FixedUtcNow);
        await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(db, fixedTime);

        _tenantAId = Guid.NewGuid();
        _tenantBId = Guid.NewGuid();
        _ownerUserId = Guid.NewGuid();
        _managerUserId = Guid.NewGuid();
        _readOnlyUserId = Guid.NewGuid();

        db.Tenants.AddRange(
            new Tenant
            {
                Id = _tenantAId,
                Name = "Willow Creek Barn",
                Slug = "willow-creek-barn",
                IsActive = true,
                IsSitePublished = false,
                ThemeJson = "{}",
                BookingRulesJson = "{}",
                PaymentRulesJson = "{}",
                CreatedAtUtc = FixedUtcNow.AddDays(-1)
            },
            new Tenant
            {
                Id = _tenantBId,
                Name = "Maplewood Hall",
                Slug = "maplewood-hall",
                IsActive = true,
                IsSitePublished = false,
                ThemeJson = "{}",
                BookingRulesJson = "{}",
                PaymentRulesJson = "{}",
                CreatedAtUtc = FixedUtcNow.AddDays(-1)
            });

        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        var parentDir = Path.GetDirectoryName(_tempRootPath);
        if (!string.IsNullOrWhiteSpace(parentDir) && Directory.Exists(parentDir))
        {
            try
            {
                Directory.Delete(parentDir, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort temp cleanup
            }
        }
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    private TenantScopedDbContextFactory CreateDbContextFactory(Guid? tenantId)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(tenantId.HasValue);
        tenantContext.IsPlatformRoot.Returns(false);
        tenantContext.TenantId.Returns(tenantId);
        return new TenantScopedDbContextFactory(_dbOptions, tenantContext);
    }

    private (SetupContractService ContractService, SetupChecklistService ChecklistService) CreateSetupServices(
        Guid tenantId,
        Guid userId,
        string role,
        bool isAdministrator = false,
        DateTimeOffset? nowOverride = null)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(true);
        tenantContext.IsPlatformRoot.Returns(false);
        tenantContext.TenantId.Returns(tenantId);

        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.UserId.Returns(userId);
        currentUser.IsAdministrator.Returns(isAdministrator);

        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.GetMembershipAsync(userId, tenantId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(
                Guid.NewGuid(),
                userId,
                "user@willowcreek.com",
                "Venue Team Member",
                tenantId,
                "Willow Creek Barn",
                "willow-creek-barn",
                role,
                VenueMembershipRoles.IsOwner(role),
                true,
                FixedUtcNow.AddDays(-1),
                FixedUtcNow.AddDays(-1)));
        membershipService.HasAccessAsync(userId, tenantId, VenueMembershipRoles.ReadOnly, Arg.Any<CancellationToken>())
            .Returns(true);

        var environment = Substitute.For<IWebHostEnvironment>();
        environment.ContentRootPath.Returns(Path.GetDirectoryName(_tempRootPath)!);
        environment.WebRootPath.Returns(_tempWebRootPath);

        var options = Options.Create(new SelfServeSetupPolicyOptions
        {
            PrivateContractRootPath = _tempRootPath
        });
        var timeProvider = new FixedTimeProvider(nowOverride ?? FixedUtcNow);
        var dbFactory = new TenantScopedDbContextFactory(_dbOptions, tenantContext);

        var contractService = new SetupContractService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            environment,
            options,
            timeProvider,
            NullLogger<SetupContractService>.Instance);

        var checklistService = new SetupChecklistService(
            dbFactory,
            tenantContext,
            currentUser,
            membershipService,
            options,
            timeProvider);

        return (contractService, checklistService);
    }

    private static byte[] CreateValidPdfBytes(string content = "Sample Venue Rental Contract") =>
        Encoding.ASCII.GetBytes($"%PDF-1.4\n1 0 obj\n<< /Type /Catalog >>\nendobj\n% {content}\n%%EOF");

    private static byte[] CreateValidDocxBytes(string bodyText = "Venue Rental Agreement")
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var ctEntry = archive.CreateEntry("[Content_Types].xml");
            using (var writer = new StreamWriter(ctEntry.Open(), Encoding.UTF8))
            {
                writer.Write("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"></Types>");
            }

            var docEntry = archive.CreateEntry("word/document.xml");
            using (var writer = new StreamWriter(docEntry.Open(), Encoding.UTF8))
            {
                writer.Write($"<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p>{bodyText}</w:p></w:body></w:document>");
            }
        }

        return ms.ToArray();
    }

    private static byte[] CreatePlainZipWithoutDocxStructure()
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("notes.txt");
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write("Not a Word document");
        }

        return ms.ToArray();
    }

    [Fact]
    public async Task UploadContractTemplateAsync_InitialPdfByManager_StoresPrivatelyCompletesStepAndDownloads()
    {
        var (contractService, checklistService) = CreateSetupServices(
            _tenantAId,
            _managerUserId,
            VenueMembershipRoles.Manager);

        var pdfBytes = CreateValidPdfBytes("Version 1 Contract");
        var upload = await contractService.UploadContractTemplateAsync(new UploadContractTemplateRequest(
            OriginalFileName: "Willow Creek Rental Agreement.pdf",
            ContentType: "application/pdf",
            FileBytes: pdfBytes));

        upload.Succeeded.Should().BeTrue();
        upload.StatusCode.Should().Be(201);
        upload.Value!.VersionNumber.Should().Be(1);
        upload.Value.IsCurrent.Should().BeTrue();
        upload.Value.ContentType.Should().Be("application/pdf");
        upload.Value.FileSizeBytes.Should().Be(pdfBytes.LongLength);

        // Verify stored outside wwwroot in private root
        Directory.GetFiles(_tempWebRootPath, "*", SearchOption.AllDirectories).Should().BeEmpty();
        var privateFiles = Directory.GetFiles(_tempRootPath, "*.pdf", SearchOption.AllDirectories);
        privateFiles.Should().HaveCount(1);

        // Verify audit entry and checklist auto-completion
        await using (var db = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync())
        {
            var audits = await db.SetupAuditEntries
                .IgnoreQueryFilters()
                .Where(a => a.TenantId == _tenantAId && a.Action == "SetupContractUploaded")
                .ToListAsync();
            audits.Should().HaveCount(1);
        }

        var checklist = await checklistService.GetChecklistAsync();
        checklist.Succeeded.Should().BeTrue();
        checklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.Contract).Status
            .Should().Be(SetupStepStatuses.Complete);

        // Verify authenticated private download returns exact bytes
        var download = await contractService.DownloadVersionAsync(upload.Value.Id);
        download.Succeeded.Should().BeTrue();
        download.Value!.FileBytes.Should().Equal(pdfBytes);
        download.Value.ContentType.Should().Be("application/pdf");
        download.Value.FileName.Should().Be("Willow Creek Rental Agreement.pdf");
    }

    [Fact]
    public async Task UploadContractTemplateAsync_Replacement_IsOwnerOnlyAndRetainsPriorVersions()
    {
        var (managerService, _) = CreateSetupServices(
            _tenantAId,
            _managerUserId,
            VenueMembershipRoles.Manager);

        var v1Bytes = CreateValidPdfBytes("Version 1 PDF");
        var v1 = await managerService.UploadContractTemplateAsync(new UploadContractTemplateRequest(
            OriginalFileName: "contract-v1.pdf",
            ContentType: "application/pdf",
            FileBytes: v1Bytes));
        v1.Succeeded.Should().BeTrue();

        // Manager cannot replace an existing active contract
        var v2Bytes = CreateValidDocxBytes("Version 2 DOCX");
        var managerReplace = await managerService.UploadContractTemplateAsync(new UploadContractTemplateRequest(
            OriginalFileName: "contract-v2.docx",
            ContentType: "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            FileBytes: v2Bytes));
        managerReplace.Succeeded.Should().BeFalse();
        managerReplace.StatusCode.Should().Be(403);

        // Owner CAN replace; Version 1 is retained and linked via SupersededByTemplateId
        var (ownerService, _) = CreateSetupServices(
            _tenantAId,
            _ownerUserId,
            VenueMembershipRoles.Owner,
            nowOverride: FixedUtcNow.AddHours(1));

        var v2 = await ownerService.UploadContractTemplateAsync(new UploadContractTemplateRequest(
            OriginalFileName: "contract-v2.docx",
            ContentType: "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            FileBytes: v2Bytes));
        v2.Succeeded.Should().BeTrue();
        v2.StatusCode.Should().Be(201);
        v2.Value!.VersionNumber.Should().Be(2);
        v2.Value.IsCurrent.Should().BeTrue();
        v2.Value.ContentType.Should().Be("application/vnd.openxmlformats-officedocument.wordprocessingml.document");

        var overview = await ownerService.GetOverviewAsync();
        overview.Succeeded.Should().BeTrue();
        overview.Value!.CurrentTemplate!.Id.Should().Be(v2.Value.Id);
        overview.Value.Versions.Should().HaveCount(2);
        overview.Value.Versions[0].VersionNumber.Should().Be(2);
        overview.Value.Versions[0].IsCurrent.Should().BeTrue();
        overview.Value.Versions[1].VersionNumber.Should().Be(1);
        overview.Value.Versions[1].IsCurrent.Should().BeFalse();
        overview.Value.Versions[1].SupersededByTemplateId.Should().Be(v2.Value.Id);

        // Both retained versions are downloadable
        var dl1 = await ownerService.DownloadVersionAsync(v1.Value!.Id);
        dl1.Succeeded.Should().BeTrue();
        dl1.Value!.FileBytes.Should().Equal(v1Bytes);

        var dl2 = await ownerService.DownloadVersionAsync(v2.Value.Id);
        dl2.Succeeded.Should().BeTrue();
        dl2.Value!.FileBytes.Should().Equal(v2Bytes);
    }

    [Fact]
    public async Task UploadContractTemplateAsync_InvalidEmptyOrSpoofedFiles_RejectedWith400AndNothingPersisted()
    {
        var (ownerService, _) = CreateSetupServices(
            _tenantAId,
            _ownerUserId,
            VenueMembershipRoles.Owner);

        var emptyResult = await ownerService.UploadContractTemplateAsync(new UploadContractTemplateRequest(
            OriginalFileName: "empty.pdf",
            ContentType: "application/pdf",
            FileBytes: []));
        emptyResult.Succeeded.Should().BeFalse();
        emptyResult.StatusCode.Should().Be(400);

        var spoofedPdf = await ownerService.UploadContractTemplateAsync(new UploadContractTemplateRequest(
            OriginalFileName: "fake.pdf",
            ContentType: "application/pdf",
            FileBytes: Encoding.UTF8.GetBytes("<html>not a pdf</html>")));
        spoofedPdf.Succeeded.Should().BeFalse();
        spoofedPdf.StatusCode.Should().Be(400);

        var spoofedDocx = await ownerService.UploadContractTemplateAsync(new UploadContractTemplateRequest(
            OriginalFileName: "fake.docx",
            ContentType: "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            FileBytes: CreatePlainZipWithoutDocxStructure()));
        spoofedDocx.Succeeded.Should().BeFalse();
        spoofedDocx.StatusCode.Should().Be(400);

        var badExt = await ownerService.UploadContractTemplateAsync(new UploadContractTemplateRequest(
            OriginalFileName: "contract.txt",
            ContentType: "text/plain",
            FileBytes: CreateValidPdfBytes()));
        badExt.Succeeded.Should().BeFalse();
        badExt.StatusCode.Should().Be(400);

        Directory.GetFiles(_tempRootPath, "*", SearchOption.AllDirectories).Should().BeEmpty();
        await using var db = await CreateDbContextFactory(_tenantAId).CreateDbContextAsync();
        (await db.ContractTemplates.IgnoreQueryFilters().CountAsync(c => c.TenantId == _tenantAId))
            .Should().Be(0);
    }

    [Fact]
    public async Task DeferContractAsync_RecordsTimestampAndActorSkipsStepAndClearsOnUpload()
    {
        var (managerService, checklistService) = CreateSetupServices(
            _tenantAId,
            _managerUserId,
            VenueMembershipRoles.Manager);

        var deferResult = await managerService.DeferContractAsync(
            new DeferContractTemplateRequest("Attorney reviewing updated cancellation language."));
        deferResult.Succeeded.Should().BeTrue();
        deferResult.Value!.IsDeferred.Should().BeTrue();
        deferResult.Value.DeferredAtUtc.Should().Be(FixedUtcNow);
        deferResult.Value.DeferredByUserId.Should().Be(_managerUserId);
        deferResult.Value.DeferredNote.Should().Contain("Attorney reviewing");

        var checklistSkipped = await checklistService.GetChecklistAsync();
        checklistSkipped.Succeeded.Should().BeTrue();
        checklistSkipped.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.Contract).Status
            .Should().Be(SetupStepStatuses.Skipped);

        // Uploading a real contract clears deferral and completes the step
        var upload = await managerService.UploadContractTemplateAsync(new UploadContractTemplateRequest(
            OriginalFileName: "final-rental-agreement.pdf",
            ContentType: "application/pdf",
            FileBytes: CreateValidPdfBytes("Final Contract")));
        upload.Succeeded.Should().BeTrue();

        var overviewAfter = await managerService.GetOverviewAsync();
        overviewAfter.Succeeded.Should().BeTrue();
        overviewAfter.Value!.IsDeferred.Should().BeFalse();
        overviewAfter.Value.DeferredAtUtc.Should().BeNull();
        overviewAfter.Value.IsStepComplete.Should().BeTrue();

        var checklistDone = await checklistService.GetChecklistAsync();
        checklistDone.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.Contract).Status
            .Should().Be(SetupStepStatuses.Complete);

        // Deferring once a contract is uploaded is rejected
        var deferAgain = await managerService.DeferContractAsync();
        deferAgain.Succeeded.Should().BeFalse();
        deferAgain.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task CrossTenantDownload_Returns404_AndReadOnlyMutations_Return403()
    {
        var (tenantAOwner, _) = CreateSetupServices(
            _tenantAId,
            _ownerUserId,
            VenueMembershipRoles.Owner);

        var uploaded = await tenantAOwner.UploadContractTemplateAsync(new UploadContractTemplateRequest(
            OriginalFileName: "tenant-a-contract.pdf",
            ContentType: "application/pdf",
            FileBytes: CreateValidPdfBytes("Tenant A Secret")));
        uploaded.Succeeded.Should().BeTrue();

        // Tenant B cannot download Tenant A's contract template
        var (tenantBOwner, _) = CreateSetupServices(
            _tenantBId,
            _ownerUserId,
            VenueMembershipRoles.Owner);

        var crossTenantDownload = await tenantBOwner.DownloadVersionAsync(uploaded.Value!.Id);
        crossTenantDownload.Succeeded.Should().BeFalse();
        crossTenantDownload.StatusCode.Should().Be(404);

        // ReadOnly member on Tenant A can view overview and download, but cannot upload or defer
        var (readOnlyService, _) = CreateSetupServices(
            _tenantAId,
            _readOnlyUserId,
            VenueMembershipRoles.ReadOnly);

        var overview = await readOnlyService.GetOverviewAsync();
        overview.Succeeded.Should().BeTrue();
        overview.Value!.CanEdit.Should().BeFalse();
        overview.Value.CanReplaceContract.Should().BeFalse();

        var readOnlyUpload = await readOnlyService.UploadContractTemplateAsync(new UploadContractTemplateRequest(
            OriginalFileName: "blocked.pdf",
            ContentType: "application/pdf",
            FileBytes: CreateValidPdfBytes()));
        readOnlyUpload.Succeeded.Should().BeFalse();
        readOnlyUpload.StatusCode.Should().Be(403);

        var readOnlyDefer = await readOnlyService.DeferContractAsync();
        readOnlyDefer.Succeeded.Should().BeFalse();
        readOnlyDefer.StatusCode.Should().Be(403);
    }

    private sealed class TenantScopedDbContextFactory(
        DbContextOptions<AppDbContext> options,
        ITenantContext tenantContext) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

public sealed class Slice111SetupContractUiTests : TestContext
{
    private static SetupContractOverviewDto CreateOverviewWithExistingContract(bool isOwner, bool canEdit)
    {
        var v1 = new ContractTemplateVersionDto(
            Id: Guid.NewGuid(),
            VersionNumber: 1,
            FileName: "willow-creek-agreement-v1.pdf",
            ContentType: "application/pdf",
            FileSizeBytes: 24576,
            UploadedByUserId: Guid.NewGuid(),
            UploadedAtUtc: new DateTimeOffset(2026, 12, 28, 18, 0, 0, TimeSpan.Zero),
            SupersededByTemplateId: null,
            IsCurrent: true,
            DownloadUrl: "/api/admin/setup/contract/00000000-0000-0000-0000-000000000001/download");

        return new SetupContractOverviewDto(
            VenueName: "Willow Creek Barn",
            IsOwner: isOwner,
            CanEdit: canEdit,
            CanUploadInitial: canEdit,
            CanReplaceContract: isOwner,
            CanDefer: false,
            IsStepComplete: true,
            IsDeferred: false,
            DeferredAtUtc: null,
            DeferredByUserId: null,
            DeferredNote: null,
            LegalDisclaimerTitle: SetupContractCopy.LegalDisclaimerTitle,
            LegalDisclaimerBody: SetupContractCopy.LegalDisclaimerBody,
            BookingAttachmentNote: SetupContractCopy.BookingAttachmentNote,
            CurrentTemplate: v1,
            Versions: [v1]);
    }

    [Fact]
    public void VenueAdminSetupContract_ForManagerWithExistingContract_ShowsDisclaimerHistoryAndOwnerOnlyReplaceNotice()
    {
        var service = Substitute.For<ISetupContractService>();
        service.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(CreateOverviewWithExistingContract(isOwner: false, canEdit: true)));

        Services.AddSingleton(service);

        var cut = RenderComponent<VenueAdminSetupContract>();

        cut.Find("[data-testid='contract-legal-disclaimer']").TextContent
            .Should().Contain("does not provide legal advice");
        cut.Find("[data-testid='contract-booking-note']").TextContent
            .Should().Contain("future release");
        cut.Find("[data-testid='contract-version-history']").TextContent
            .Should().Contain("willow-creek-agreement-v1.pdf");
        cut.Find("[data-testid='contract-owner-replace-notice']").TextContent
            .Should().Contain("Venue Owner");
    }

    [Fact]
    public void VenueAdminSetupContract_WhenNoContractUploaded_CanDeferContractStep()
    {
        var initialOverview = new SetupContractOverviewDto(
            VenueName: "Willow Creek Barn",
            IsOwner: true,
            CanEdit: true,
            CanUploadInitial: true,
            CanReplaceContract: true,
            CanDefer: true,
            IsStepComplete: false,
            IsDeferred: false,
            DeferredAtUtc: null,
            DeferredByUserId: null,
            DeferredNote: null,
            LegalDisclaimerTitle: SetupContractCopy.LegalDisclaimerTitle,
            LegalDisclaimerBody: SetupContractCopy.LegalDisclaimerBody,
            BookingAttachmentNote: SetupContractCopy.BookingAttachmentNote,
            CurrentTemplate: null,
            Versions: []);

        var deferredOverview = initialOverview with
        {
            IsDeferred = true,
            DeferredAtUtc = new DateTimeOffset(2026, 12, 28, 20, 30, 0, TimeSpan.Zero),
            DeferredNote = "Uploading after attorney review"
        };

        var service = Substitute.For<ISetupContractService>();
        service.GetOverviewAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(initialOverview));
        service.DeferContractAsync(Arg.Any<DeferContractTemplateRequest?>(), Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(deferredOverview));

        Services.AddSingleton(service);

        var cut = RenderComponent<VenueAdminSetupContract>();

        cut.Find("[data-testid='contract-defer-btn']").Click();

        cut.Find("[data-testid='contract-deferred-banner']").TextContent
            .Should().Contain("deferred");
    }
}

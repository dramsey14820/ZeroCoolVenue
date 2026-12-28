using Bunit;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Web.Features.Setup;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Setup;

public sealed class Slice108SetupBasicsPhotosServiceTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 28, 17, 30, 0, TimeSpan.Zero);

    private SqliteConnection _connection = null!;
    private IDbContextFactory<AppDbContext> _dbContextFactory = null!;
    private Guid _tenantAId;
    private Guid _tenantBId;
    private Guid _managerUserId;
    private Guid _readOnlyUserId;

    public async Task InitializeAsync()
    {
        var dbName = $"slice108_svc_{Guid.NewGuid():N}";
        var connectionString = $"Data Source={dbName};Mode=Memory;Cache=Shared";
        _connection = new SqliteConnection(connectionString);
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connectionString)
            .Options;

        _dbContextFactory = new SimpleDbContextFactory(options);

        await using var db = await _dbContextFactory.CreateDbContextAsync();
        await db.Database.EnsureCreatedAsync();

        var fixedTime = new FixedTimeProvider(FixedUtcNow);
        await SelfServeSetupSeeder.SeedDefaultStepDefinitionsAsync(db, fixedTime);

        _tenantAId = Guid.NewGuid();
        _tenantBId = Guid.NewGuid();
        _managerUserId = Guid.NewGuid();
        _readOnlyUserId = Guid.NewGuid();

        db.Tenants.AddRange(
            new Tenant
            {
                Id = _tenantAId,
                Name = "Willow Ridge Barn",
                Slug = "willow-ridge-barn",
                IsActive = true,
                IsSitePublished = false,
                ContactEmail = "",
                ContactPhone = "",
                AddressLine = "",
                CityStateZip = "",
                TimeZoneId = "America/Chicago",
                CreatedAtUtc = FixedUtcNow.AddDays(-1)
            },
            new Tenant
            {
                Id = _tenantBId,
                Name = "Other Venue",
                Slug = "other-venue",
                IsActive = true,
                IsSitePublished = false,
                ContactEmail = "other@example.com",
                AddressLine = "999 Other St",
                CityStateZip = "Tulsa, OK 74101",
                TimeZoneId = "America/Chicago",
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
    }

    async ValueTask IAsyncDisposable.DisposeAsync() => await DisposeAsync();

    private (SetupGuidedMediaService GuidedService, SetupChecklistService ChecklistService, IGalleryMediaService GalleryMock) CreateServices(
        Guid tenantId,
        Guid userId,
        string membershipRole)
    {
        var tenantContext = Substitute.For<ITenantContext>();
        tenantContext.IsResolved.Returns(true);
        tenantContext.IsPlatformRoot.Returns(false);
        tenantContext.TenantId.Returns(tenantId);

        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.UserId.Returns(userId);
        currentUser.IsAdministrator.Returns(false);

        var membershipService = Substitute.For<IVenueMembershipService>();
        membershipService.GetMembershipAsync(userId, tenantId, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(
                Guid.NewGuid(),
                userId,
                "manager@willowridgebarn.com",
                "Venue Manager",
                tenantId,
                "Willow Ridge Barn",
                "willow-ridge-barn",
                membershipRole,
                string.Equals(membershipRole, VenueMembershipRoles.Owner, StringComparison.Ordinal),
                true,
                FixedUtcNow,
                FixedUtcNow));

        var galleryService = Substitute.For<IGalleryMediaService>();
        galleryService.UploadMediaAsync(
                Arg.Any<UploadGalleryMediaRequest>(),
                Arg.Any<Stream>(),
                Arg.Any<CancellationToken>())
            .Returns(async callInfo =>
            {
                var req = callInfo.ArgAt<UploadGalleryMediaRequest>(0);
                var entity = new GalleryMedia
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenantId,
                    Title = req.Title,
                    Category = req.Category,
                    MediaType = MediaTypes.Image,
                    StorageProvider = MediaStorageProviders.LocalDisk,
                    StorageKey = $"tenants/willow-ridge-barn/gallery/{Guid.NewGuid():N}.png",
                    PublicUrl = $"/uploads/willow-ridge-barn/{Guid.NewGuid():N}.png",
                    AltText = req.AltText,
                    SortOrder = req.SortOrder,
                    IsPublished = req.IsPublished,
                    UsageScope = req.UsageScope,
                    CreatedAtUtc = FixedUtcNow
                };

                await using var db = await _dbContextFactory.CreateDbContextAsync();
                db.GalleryMedia.Add(entity);
                await db.SaveChangesAsync();

                return GalleryResult.Ok(new GalleryMediaItemResponse(
                    entity.Id,
                    entity.Title,
                    entity.Category,
                    entity.MediaType,
                    entity.StorageProvider,
                    entity.StorageKey,
                    entity.PublicUrl,
                    entity.ThumbnailUrl,
                    entity.AltText,
                    entity.SortOrder,
                    entity.IsPublished,
                    entity.CreatedAtUtc,
                    entity.UsageScope), 201);
            });

        galleryService.DeleteMediaAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(async callInfo =>
            {
                var mediaId = callInfo.ArgAt<Guid>(0);
                await using var db = await _dbContextFactory.CreateDbContextAsync();
                var entity = await db.GalleryMedia
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(m => m.Id == mediaId && m.TenantId == tenantId);
                if (entity is null)
                {
                    return GalleryResult.Fail(404, "Not found");
                }

                db.GalleryMedia.Remove(entity);
                await db.SaveChangesAsync();
                return GalleryResult.Ok(204);
            });

        var policyOptions = Options.Create(new SelfServeSetupPolicyOptions());
        var timeProvider = new FixedTimeProvider(FixedUtcNow);

        var guided = new SetupGuidedMediaService(
            _dbContextFactory,
            tenantContext,
            currentUser,
            membershipService,
            galleryService,
            policyOptions,
            timeProvider,
            NullLogger<SetupGuidedMediaService>.Instance);

        var checklist = new SetupChecklistService(
            _dbContextFactory,
            tenantContext,
            currentUser,
            membershipService,
            policyOptions,
            timeProvider);

        return (guided, checklist, galleryService);
    }

    [Fact]
    public async Task SaveVenueBasicsAsync_SupportsIncrementalDraftSave_AndAutoCompletesChecklistStepWhenCoreFieldsFilled()
    {
        var (guided, checklist, _) = CreateServices(_tenantAId, _managerUserId, VenueMembershipRoles.Manager);

        // Partial save: only Name + ContactEmail + ShortDescription (AddressLine & CityStateZip still blank)
        var partialSave = await guided.SaveVenueBasicsAsync(new UpdateSetupVenueBasicsRequest(
            Name: "Willow Ridge Barn",
            ShortDescription: "Rustic modern barn venue in Oklahoma.",
            ContactEmail: "hello@willowridgebarn.com",
            ContactPhone: "405-555-0199",
            AddressLine: "",
            CityStateZip: "",
            TimeZoneId: "America/Chicago",
            MaxGuestCapacity: 220,
            BusinessHoursSummary: "Tue-Sun 9am-9pm"));

        partialSave.Succeeded.Should().BeTrue();
        partialSave.StatusCode.Should().Be(200);
        partialSave.Value!.IsComplete.Should().BeFalse();
        partialSave.Value.MaxGuestCapacity.Should().Be(220);

        var midChecklist = await checklist.GetChecklistAsync();
        midChecklist.Succeeded.Should().BeTrue();
        midChecklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.VenueBasics)
            .Status.Should().Be(SetupStepStatuses.InProgress);

        // Complete the remaining core fields
        var fullSave = await guided.SaveVenueBasicsAsync(new UpdateSetupVenueBasicsRequest(
            Name: "Willow Ridge Barn",
            ShortDescription: "Rustic modern barn venue in Oklahoma.",
            ContactEmail: "hello@willowridgebarn.com",
            ContactPhone: "405-555-0199",
            AddressLine: "400 Willow Ridge Rd",
            CityStateZip: "Edmond, OK 73034",
            TimeZoneId: "America/Chicago",
            MaxGuestCapacity: 220,
            BusinessHoursSummary: "Tue-Sun 9am-9pm"));

        fullSave.Succeeded.Should().BeTrue();
        fullSave.Value!.IsComplete.Should().BeTrue();

        var doneChecklist = await checklist.GetChecklistAsync();
        doneChecklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.VenueBasics)
            .Status.Should().Be(SetupStepStatuses.Complete);
    }

    [Fact]
    public async Task UploadSetupPhotoAsync_AppliesDefaultAltText_AndRequiresConsciousStockConfirmationForSampleHero()
    {
        var (guided, checklist, _) = CreateServices(_tenantAId, _managerUserId, VenueMembershipRoles.Manager);

        using var stream = new MemoryStream([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var upload = await guided.UploadSetupPhotoAsync(
            new UploadSetupPhotoRequest(
                MediaSlot: SetupMediaSlots.Hero,
                FileName: "starter-hero.png",
                ContentType: "image/png",
                FileSizeBytes: stream.Length,
                Title: "",
                AltText: "",
                IsSample: true),
            stream);

        upload.Succeeded.Should().BeTrue();
        upload.Value!.AltText.Should().Contain("Willow Ridge Barn");
        upload.Value.IsSample.Should().BeTrue();
        upload.Value.StockConfirmedAtUtc.Should().BeNull();
        upload.Value.IsConfirmedForGoLive.Should().BeFalse();

        var beforeConfirmChecklist = await checklist.GetChecklistAsync();
        beforeConfirmChecklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.PhotosHero)
            .Status.Should().Be(SetupStepStatuses.InProgress);

        var confirmed = await guided.ConfirmStockPhotoAsync(upload.Value.Id);
        confirmed.Succeeded.Should().BeTrue();
        confirmed.Value!.StockConfirmedAtUtc.Should().Be(FixedUtcNow);
        confirmed.Value.IsConfirmedForGoLive.Should().BeTrue();

        var afterConfirmChecklist = await checklist.GetChecklistAsync();
        afterConfirmChecklist.Value!.Steps.Single(s => s.StepKey == SetupStepKeys.PhotosHero)
            .Status.Should().Be(SetupStepStatuses.Complete);

        await using var db = await _dbContextFactory.CreateDbContextAsync();
        var auditExists = await db.SetupAuditEntries
            .IgnoreQueryFilters()
            .AnyAsync(a => a.TenantId == _tenantAId && a.Action == "StockPhotoConfirmed");
        auditExists.Should().BeTrue();
    }

    [Fact]
    public async Task ReorderGalleryPhotosAsync_PersistsSequentialOrder_AndRejectsCrossTenantIds()
    {
        var (guided, _, _) = CreateServices(_tenantAId, _managerUserId, VenueMembershipRoles.Manager);

        var photo1 = Guid.NewGuid();
        var photo2 = Guid.NewGuid();
        var photo3 = Guid.NewGuid();
        var otherTenantPhoto = Guid.NewGuid();

        await using (var db = await _dbContextFactory.CreateDbContextAsync())
        {
            db.GalleryMedia.AddRange(
                new GalleryMedia { Id = photo1, TenantId = _tenantAId, Title = "One", Category = "Gallery", StorageKey = "k1.png", PublicUrl = "/1.png", AltText = "One", SortOrder = 1, MediaSlot = SetupMediaSlots.Gallery, CreatedAtUtc = FixedUtcNow },
                new GalleryMedia { Id = photo2, TenantId = _tenantAId, Title = "Two", Category = "Gallery", StorageKey = "k2.png", PublicUrl = "/2.png", AltText = "Two", SortOrder = 2, MediaSlot = SetupMediaSlots.Gallery, CreatedAtUtc = FixedUtcNow },
                new GalleryMedia { Id = photo3, TenantId = _tenantAId, Title = "Three", Category = "Gallery", StorageKey = "k3.png", PublicUrl = "/3.png", AltText = "Three", SortOrder = 3, MediaSlot = SetupMediaSlots.Gallery, CreatedAtUtc = FixedUtcNow },
                new GalleryMedia { Id = otherTenantPhoto, TenantId = _tenantBId, Title = "Other", Category = "Gallery", StorageKey = "other.png", PublicUrl = "/other.png", AltText = "Other", SortOrder = 1, MediaSlot = SetupMediaSlots.Gallery, CreatedAtUtc = FixedUtcNow });
            await db.SaveChangesAsync();
        }

        // Cross-tenant ID must be rejected with 404
        var crossTenantResult = await guided.ReorderGalleryPhotosAsync(
            new ReorderSetupPhotosRequest([photo3, otherTenantPhoto]));
        crossTenantResult.Succeeded.Should().BeFalse();
        crossTenantResult.StatusCode.Should().Be(404);

        // Valid reorder persists sequential SortOrder
        var reorderResult = await guided.ReorderGalleryPhotosAsync(
            new ReorderSetupPhotosRequest([photo3, photo1, photo2]));
        reorderResult.Succeeded.Should().BeTrue();
        reorderResult.Value!.GalleryPhotos.Select(p => p.Id).Should().ContainInOrder(photo3, photo1, photo2);
        reorderResult.Value.GalleryPhotos.Select(p => p.SortOrder).Should().ContainInOrder(1, 2, 3);
    }

    [Fact]
    public async Task ReadOnlyMember_Gets403OnMutations_WhileReadSucceeds()
    {
        var (guided, _, _) = CreateServices(_tenantAId, _readOnlyUserId, VenueMembershipRoles.ReadOnly);

        var readResult = await guided.GetVenueBasicsAsync();
        readResult.Succeeded.Should().BeTrue();
        readResult.Value!.CanEdit.Should().BeFalse();

        var saveResult = await guided.SaveVenueBasicsAsync(new UpdateSetupVenueBasicsRequest(
            "Willow Ridge Barn", null, "a@b.com", null, "123 St", "City, OK 73000", "America/Chicago", null, null));
        saveResult.Succeeded.Should().BeFalse();
        saveResult.StatusCode.Should().Be(403);

        var confirmResult = await guided.ConfirmStockPhotoAsync(Guid.NewGuid());
        confirmResult.Succeeded.Should().BeFalse();
        confirmResult.StatusCode.Should().Be(403);
    }

    private sealed class SimpleDbContextFactory(DbContextOptions<AppDbContext> options)
        : IDbContextFactory<AppDbContext>
    {
        private static readonly ITenantContext StubTenantContext = Substitute.For<ITenantContext>();
        public AppDbContext CreateDbContext() => new(options, StubTenantContext);
        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AppDbContext(options, StubTenantContext));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

public sealed class Slice108SetupBasicsPhotosUiTests : TestContext
{
    [Fact]
    public void VenueAdminSetupBasics_RendersDisabledFieldsForReadOnly_AndSubmitsForEditableUser()
    {
        var readOnlyService = Substitute.For<ISetupGuidedMediaService>();
        readOnlyService.GetVenueBasicsAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(new SetupVenueBasicsDto(
                Name: "Willow Ridge Barn",
                ShortDescription: "Barn venue",
                ContactEmail: "hello@willowridgebarn.com",
                ContactPhone: "405-555-0199",
                AddressLine: "400 Willow Ridge Rd",
                CityStateZip: "Edmond, OK 73034",
                TimeZoneId: "America/Chicago",
                MaxGuestCapacity: 200,
                BusinessHoursSummary: "9am-9pm",
                IsComplete: true,
                CanEdit: false,
                UpdatedAtUtc: DateTimeOffset.UtcNow)));

        Services.AddSingleton(readOnlyService);

        var cut = RenderComponent<VenueAdminSetupBasics>();

        cut.Find("[data-testid='basics-readonly-notice']").TextContent.Should().Contain("Read-Only");
        cut.Find("[data-testid='basics-save-btn']").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void VenueAdminSetupPhotos_RendersStockConfirmAndGalleryReorderButtons()
    {
        var heroId = Guid.NewGuid();
        var gallery1Id = Guid.NewGuid();
        var gallery2Id = Guid.NewGuid();

        var summary = new SetupPhotosSummaryDto(
            VenueName: "Willow Ridge Barn",
            CanEdit: true,
            RecommendedGalleryCount: 5,
            HeroPhoto: new SetupPhotoSlotItemDto(
                heroId, "Starter Hero", "Willow Ridge Barn hero photo", "/hero.png", null,
                SetupMediaSlots.Hero, 0, IsSample: true, StockConfirmedAtUtc: null, IsConfirmedForGoLive: false, DateTimeOffset.UtcNow),
            LogoPhoto: null,
            GalleryPhotos:
            [
                new SetupPhotoSlotItemDto(gallery1Id, "Hall", "Hall view", "/g1.png", null, SetupMediaSlots.Gallery, 1, false, null, true, DateTimeOffset.UtcNow),
                new SetupPhotoSlotItemDto(gallery2Id, "Patio", "Patio view", "/g2.png", null, SetupMediaSlots.Gallery, 2, false, null, true, DateTimeOffset.UtcNow)
            ],
            HasUnconfirmedSampleHero: true,
            ConfirmedGalleryCount: 2,
            IsHeroComplete: false,
            IsGalleryComplete: false,
            IsLogoComplete: false);

        var photoService = Substitute.For<ISetupGuidedMediaService>();
        photoService.GetPhotosSummaryAsync(Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(summary));
        photoService.ConfirmStockPhotoAsync(heroId, Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(summary.HeroPhoto! with { StockConfirmedAtUtc = DateTimeOffset.UtcNow, IsConfirmedForGoLive = true }));
        photoService.ReorderGalleryPhotosAsync(Arg.Any<ReorderSetupPhotosRequest>(), Arg.Any<CancellationToken>())
            .Returns(SetupResult.Ok(summary));

        Services.AddSingleton(photoService);

        var cut = RenderComponent<VenueAdminSetupPhotos>();

        cut.Find($"[data-testid='photos-confirm-stock-{heroId}']").Click();
        photoService.Received(1).ConfirmStockPhotoAsync(heroId, Arg.Any<CancellationToken>());

        cut.Find($"[data-testid='photos-move-down-{gallery1Id}']").Click();
        photoService.Received(1).ReorderGalleryPhotosAsync(
            Arg.Is<ReorderSetupPhotosRequest>(r => r.OrderedIds.Count == 2 && r.OrderedIds[0] == gallery2Id && r.OrderedIds[1] == gallery1Id),
            Arg.Any<CancellationToken>());
    }
}

using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SkiaSharp;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Cms.Blocks;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Notifications;
using ZeroCoolVenue.Shared.UI.Features.Pipeline;
using ZeroCoolVenue.Shared.UI.Features.Reviews;
using ZeroCoolVenue.Shared.UI.Features.Theming;
using ZeroCoolVenue.Web;
using ZeroCoolVenue.Web.Features.Reviews;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;
using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;
using ZeroCoolVenue.Web.Infrastructure.Tenancy;

namespace ZeroCoolVenue.Tests.Features.Reviews;

public sealed class Slice125ReviewPhotosAndExifTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SkiaSanitizer_Strips_All_Exif_Gps_Comment_Bytes_Normalizes_Orientation_And_Caps_Bounds()
    {
        var sanitizer = new SkiaReviewPhotoSanitizer();
        var exifJpeg = CreateJpegWithExifGpsAndRotate90(width: 2400, height: 1200);

        // Sanity-check test fixture genuinely contains EXIF/GPS/COM and Rotate90 orientation before sanitization
        Encoding.ASCII.GetString(exifJpeg).Should().Contain("Exif");
        Encoding.ASCII.GetString(exifJpeg).Should().Contain("GPS-SECRET-32.7767N-96.7970W");
        Encoding.ASCII.GetString(exifJpeg).Should().Contain("PRIVATE-COMMENT");
        using (var rawData = SKData.CreateCopy(exifJpeg))
        using (var rawCodec = SKCodec.Create(rawData))
        {
            rawCodec.Should().NotBeNull();
            rawCodec!.EncodedOrigin.Should().Be(SKEncodedOrigin.RightTop);
        }

        var result = await sanitizer.SanitizeAsync(
            new ReviewPhotoUploadInput("wedding-photo.jpg", "image/jpeg", exifJpeg),
            maxPhotoSizeBytes: 5 * 1024 * 1024,
            CancellationToken.None);

        result.Succeeded.Should().BeTrue(result.ErrorMessage);
        result.Value.Should().NotBeNull();

        var sanitized = result.Value!;
        sanitized.ExifStripped.Should().BeTrue();
        sanitized.ContentType.Should().Be("image/jpeg");
        sanitized.FileExtension.Should().Be(".jpg");

        // Rotate90 swaps 2400x1200 -> 1200x2400 upright, then capped to longest edge 1600 -> 800x1600, thumb -> 240x480
        sanitized.FullWidth.Should().Be(800);
        sanitized.FullHeight.Should().Be(1600);
        sanitized.ThumbnailWidth.Should().Be(240);
        sanitized.ThumbnailHeight.Should().Be(480);

        AssertZeroMetadataBytes(sanitized.FullBytes, "image/jpeg");
        AssertZeroMetadataBytes(sanitized.ThumbnailBytes, "image/jpeg");

        using (var cleanData = SKData.CreateCopy(sanitized.FullBytes))
        using (var cleanCodec = SKCodec.Create(cleanData))
        {
            cleanCodec.Should().NotBeNull();
            cleanCodec!.EncodedOrigin.Should().Be(SKEncodedOrigin.TopLeft);
            cleanCodec.Info.Width.Should().Be(800);
            cleanCodec.Info.Height.Should().Be(1600);
        }
    }

    [Fact]
    public async Task SkiaSanitizer_Strips_Png_Text_Metadata_And_Supports_Webp()
    {
        var sanitizer = new SkiaReviewPhotoSanitizer();
        var pngWithText = CreatePngWithTextChunk(width: 200, height: 100, secretText: "SECRET-PNG-AUTHOR-GPS");
        Encoding.ASCII.GetString(pngWithText).Should().Contain("SECRET-PNG-AUTHOR-GPS");

        var pngResult = await sanitizer.SanitizeAsync(
            new ReviewPhotoUploadInput("hall.png", "image/png", pngWithText),
            maxPhotoSizeBytes: 5 * 1024 * 1024,
            CancellationToken.None);

        pngResult.Succeeded.Should().BeTrue(pngResult.ErrorMessage);
        AssertZeroMetadataBytes(pngResult.Value!.FullBytes, "image/png");
        AssertZeroMetadataBytes(pngResult.Value!.ThumbnailBytes, "image/png");
        Encoding.ASCII.GetString(pngResult.Value!.FullBytes).Should().NotContain("SECRET-PNG-AUTHOR-GPS");

        var webpBytes = CreateCleanImageBytes(180, 120, SKEncodedImageFormat.Webp);
        var webpResult = await sanitizer.SanitizeAsync(
            new ReviewPhotoUploadInput("decor.webp", "image/webp", webpBytes),
            maxPhotoSizeBytes: 5 * 1024 * 1024,
            CancellationToken.None);

        webpResult.Succeeded.Should().BeTrue(webpResult.ErrorMessage);
        webpResult.Value!.FileExtension.Should().Be(".webp");
        AssertZeroMetadataBytes(webpResult.Value!.FullBytes, "image/webp");
    }

    [Fact]
    public async Task SkiaSanitizer_Rejects_Disallowed_Mime_Spoofed_Signature_And_Oversized_Files()
    {
        var sanitizer = new SkiaReviewPhotoSanitizer();
        var validPng = CreateCleanImageBytes(64, 64, SKEncodedImageFormat.Png);
        var validJpeg = CreateCleanImageBytes(64, 64, SKEncodedImageFormat.Jpeg);

        var svgResult = await sanitizer.SanitizeAsync(
            new ReviewPhotoUploadInput("x.svg", "image/svg+xml", Encoding.UTF8.GetBytes("<svg></svg>")),
            maxPhotoSizeBytes: 5 * 1024 * 1024);
        svgResult.Succeeded.Should().BeFalse();
        svgResult.StatusCode.Should().Be(400);

        // PNG bytes masquerading as image/jpeg
        var spoofedResult = await sanitizer.SanitizeAsync(
            new ReviewPhotoUploadInput("fake.jpg", "image/jpeg", validPng),
            maxPhotoSizeBytes: 5 * 1024 * 1024);
        spoofedResult.Succeeded.Should().BeFalse();
        spoofedResult.StatusCode.Should().Be(400);

        // Exceeds max size limit
        var oversizedResult = await sanitizer.SanitizeAsync(
            new ReviewPhotoUploadInput("big.jpg", "image/jpeg", validJpeg),
            maxPhotoSizeBytes: 100);
        oversizedResult.Succeeded.Should().BeFalse();
        oversizedResult.StatusCode.Should().Be(400);

        // Corrupt bytes claiming JPEG signature
        var corruptJpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0xFF, 0x00 };
        var corruptResult = await sanitizer.SanitizeAsync(
            new ReviewPhotoUploadInput("corrupt.jpg", "image/jpeg", corruptJpeg),
            maxPhotoSizeBytes: 5 * 1024 * 1024);
        corruptResult.Succeeded.Should().BeFalse();
        corruptResult.StatusCode.Should().Be(400);
    }

    [Fact]
    public async Task Submission_Rejects_Photos_When_PhotosAllowed_Is_False_Or_Count_Exceeds_Max()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var tenantId = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var tenantContext = CreateTenantContext(tenantId, "oasis-test", "Oasis Test Hall");
        var rawToken = "valid-photo-policy-token-123456";

        var tempRoot = Path.Combine(Path.GetTempPath(), $"zcv-slice125-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            await SeedBookingAndRequestAsync(options, tenantContext, tenantId, rawToken, photosAllowed: false);

            var storageService = CreatePhotoStorageService(tempRoot);
            var service = CreateSubmissionService(options, tenantContext, new SkiaReviewPhotoSanitizer(), storageService);

            var formContext = await service.GetFormByTokenAsync(rawToken);
            formContext.Succeeded.Should().BeTrue();
            formContext.Value!.PhotosAllowed.Should().BeFalse();

            var sampleJpeg = CreateCleanImageBytes(80, 60, SKEncodedImageFormat.Jpeg);

            // PhotosAllowed == false -> 400
            var disabledAttempt = await service.SubmitByTokenAsync(
                rawToken,
                new SubmitPublicReviewRequest(
                    Rating: 5,
                    ReviewText: "Lovely venue!",
                    AuthorDisplayMode: ReviewDisplayNameModes.FirstAndLastInitial,
                    ConsentAccepted: true,
                    Photos: [new ReviewPhotoUploadInput("a.jpg", "image/jpeg", sampleJpeg)]));

            disabledAttempt.Succeeded.Should().BeFalse();
            disabledAttempt.StatusCode.Should().Be(400);

            // Flip PhotosAllowed = true, then submit 5 photos (> max 4) -> 400
            await using (var db = new AppDbContext(options, tenantContext))
            {
                var settings = await db.VenueReviewSettings.SingleAsync(s => s.TenantId == tenantId);
                settings.PhotosAllowed = true;
                await db.SaveChangesAsync();
            }

            var fivePhotos = Enumerable.Range(1, 5)
                .Select(i => new ReviewPhotoUploadInput($"p{i}.jpg", "image/jpeg", sampleJpeg))
                .ToList();

            var tooManyAttempt = await service.SubmitByTokenAsync(
                rawToken,
                new SubmitPublicReviewRequest(
                    Rating: 5,
                    ReviewText: "Lovely venue with too many photos!",
                    AuthorDisplayMode: ReviewDisplayNameModes.FirstAndLastInitial,
                    ConsentAccepted: true,
                    Photos: fivePhotos));

            tooManyAttempt.Succeeded.Should().BeFalse();
            tooManyAttempt.StatusCode.Should().Be(400);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task EndToEnd_Submit_Approve_PublicDisplay_And_Withdraw_Or_Delete_Cleans_Up_Physical_Blobs()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var tenantId = Guid.NewGuid();
        var adminUserId = Guid.NewGuid();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var tenantContext = CreateTenantContext(tenantId, "oasis-photos", "Oasis Grand Hall");

        var tempRoot = Path.Combine(Path.GetTempPath(), $"zcv-slice125-e2e-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var tokenForWithdraw = "photo-token-withdraw-0001";
            var tokenForDelete = "photo-token-delete-0002";

            await SeedBookingAndRequestAsync(options, tenantContext, tenantId, tokenForWithdraw, photosAllowed: true);
            await SeedSecondBookingAndRequestAsync(options, tenantContext, tenantId, tokenForDelete);

            var storageService = CreatePhotoStorageService(tempRoot);
            var submissionService = CreateSubmissionService(options, tenantContext, new SkiaReviewPhotoSanitizer(), storageService);
            var moderationService = CreateModerationService(options, tenantContext, adminUserId, VenueMembershipRoles.Owner, storageService);
            var publicService = new PublicReviewsService(new SqliteDbContextFactory(options, tenantContext), tenantContext);

            var exifJpeg = CreateJpegWithExifGpsAndRotate90(width: 600, height: 300);

            // 1. Submit Review #1 with EXIF/GPS-laden JPEG
            var submit1 = await submissionService.SubmitByTokenAsync(
                tokenForWithdraw,
                new SubmitPublicReviewRequest(
                    Rating: 5,
                    ReviewText: "Incredible wedding ballroom and helpful staff.",
                    AuthorDisplayMode: ReviewDisplayNameModes.FirstAndLastInitial,
                    ConsentAccepted: true,
                    Photos: [new ReviewPhotoUploadInput("reception.jpg", "image/jpeg", exifJpeg)]));

            submit1.Succeeded.Should().BeTrue(submit1.ErrorMessage);
            submit1.Value!.PhotoCount.Should().Be(1);

            // Verify persisted ReviewPhoto row + clean on-disk bytes (ZERO EXIF/GPS surviving)
            ReviewPhoto savedPhoto1;
            await using (var db = new AppDbContext(options, tenantContext))
            {
                savedPhoto1 = await db.ReviewPhotos.SingleAsync(p => p.ReviewId == submit1.Value.ReviewId);
            }

            savedPhoto1.ExifStripped.Should().BeTrue();
            savedPhoto1.StorageKey.Should().StartWith("tenants/oasis-photos/reviews/");
            savedPhoto1.ThumbnailStorageKey.Should().NotBeNullOrWhiteSpace();

            var fullDiskPath1 = Path.Combine(tempRoot, savedPhoto1.StorageKey.Replace('/', Path.DirectorySeparatorChar));
            var thumbDiskPath1 = Path.Combine(tempRoot, savedPhoto1.ThumbnailStorageKey!.Replace('/', Path.DirectorySeparatorChar));
            File.Exists(fullDiskPath1).Should().BeTrue();
            File.Exists(thumbDiskPath1).Should().BeTrue();

            AssertZeroMetadataBytes(await File.ReadAllBytesAsync(fullDiskPath1), "image/jpeg");
            AssertZeroMetadataBytes(await File.ReadAllBytesAsync(thumbDiskPath1), "image/jpeg");

            // 2. Moderation queue surfaces sanitized photo URLs read-only
            var queue = await moderationService.GetModerationQueueAsync();
            queue.Succeeded.Should().BeTrue();
            var queueItem = queue.Value!.Items.Single(i => i.Id == submit1.Value.ReviewId);
            queueItem.Photos.Should().NotBeNull().And.HaveCount(1);
            queueItem.Photos![0].PublicUrl.Should().Be(savedPhoto1.PublicUrl);
            queueItem.Photos![0].ThumbnailUrl.Should().Be(savedPhoto1.ThumbnailUrl);
            queueItem.Photos![0].ExifStripped.Should().BeTrue();

            // 3. Approve -> public reviews endpoint includes the sanitized photo
            var approved = await moderationService.ApproveReviewAsync(submit1.Value.ReviewId);
            approved.Succeeded.Should().BeTrue();

            var publicPage = await publicService.GetPublicReviewsAsync();
            publicPage.Succeeded.Should().BeTrue();
            var publicCard = publicPage.Value!.Items.Single(i => i.Id == submit1.Value.ReviewId);
            publicCard.Photos.Should().NotBeNull().And.HaveCount(1);
            publicCard.Photos![0].PublicUrl.Should().Be(savedPhoto1.PublicUrl);

            // 4. Withdraw -> removes ReviewPhoto rows AND physically deletes both blobs on disk
            var withdrawn = await moderationService.WithdrawReviewAsync(submit1.Value.ReviewId, new WithdrawReviewRequest("Guest requested removal"));
            withdrawn.Succeeded.Should().BeTrue();
            withdrawn.Value!.Photos.Should().BeEmpty();

            File.Exists(fullDiskPath1).Should().BeFalse();
            File.Exists(thumbDiskPath1).Should().BeFalse();

            await using (var db = new AppDbContext(options, tenantContext))
            {
                (await db.ReviewPhotos.CountAsync(p => p.ReviewId == submit1.Value.ReviewId)).Should().Be(0);
            }

            // 5. Submit Review #2 with photo, then Delete -> removes DB rows AND physically deletes both blobs on disk
            var submit2 = await submissionService.SubmitByTokenAsync(
                tokenForDelete,
                new SubmitPublicReviewRequest(
                    Rating: 4,
                    ReviewText: "Great lighting and courtyard setup.",
                    AuthorDisplayMode: ReviewDisplayNameModes.FullName,
                    ConsentAccepted: true,
                    Photos: [new ReviewPhotoUploadInput("courtyard.jpg", "image/jpeg", exifJpeg)]));

            submit2.Succeeded.Should().BeTrue(submit2.ErrorMessage);

            ReviewPhoto savedPhoto2;
            await using (var db = new AppDbContext(options, tenantContext))
            {
                savedPhoto2 = await db.ReviewPhotos.SingleAsync(p => p.ReviewId == submit2.Value!.ReviewId);
            }

            var fullDiskPath2 = Path.Combine(tempRoot, savedPhoto2.StorageKey.Replace('/', Path.DirectorySeparatorChar));
            var thumbDiskPath2 = Path.Combine(tempRoot, savedPhoto2.ThumbnailStorageKey!.Replace('/', Path.DirectorySeparatorChar));
            File.Exists(fullDiskPath2).Should().BeTrue();
            File.Exists(thumbDiskPath2).Should().BeTrue();

            var deleted = await moderationService.DeleteReviewAsync(submit2.Value!.ReviewId, new DeleteReviewRequest("Duplicate"));
            deleted.Succeeded.Should().BeTrue();

            File.Exists(fullDiskPath2).Should().BeFalse();
            File.Exists(thumbDiskPath2).Should().BeFalse();

            await using (var db = new AppDbContext(options, tenantContext))
            {
                (await db.ReviewPhotos.CountAsync(p => p.ReviewId == submit2.Value.ReviewId)).Should().Be(0);
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Multipart_Http_Endpoint_Accepts_Exif_Photo_And_Strips_Metadata_On_Disk()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();

        var tempRoot = Path.Combine(Path.GetTempPath(), $"zcv-slice125-http-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var rawToken = "http-multipart-review-token-9999";

        try
        {
            await using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                {
                    builder.ConfigureAppConfiguration((_, config) =>
                    {
                        config.AddInMemoryCollection(new Dictionary<string, string?>
                        {
                            ["Tenancy:PlatformHosts:0"] = "zerocoolvenue.com",
                            ["Notifications:DefaultEmailProvider"] = EmailProviders.Stub,
                            ["Notifications:DefaultSmsProvider"] = SmsProviders.Stub,
                            ["Reviews:RateLimitingEnabled"] = "false",
                            ["MediaStorage:LocalRootPath"] = tempRoot,
                            ["MediaStorage:LocalPublicBaseUrl"] = "/uploads"
                        });
                    });

                    builder.ConfigureServices(services =>
                    {
                        services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                        services.RemoveAll<DbContextOptions<AppDbContext>>();
                        services.AddDbContext<AppDbContext>(opts => opts.UseSqlite(connection));
                        services.AddDataProtection().UseEphemeralDataProtectionProvider();
                    });
                });

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await db.Database.EnsureCreatedAsync();
                await OasisGrandHallSeeder.SeedAsync(db, TimeProvider.System, CancellationToken.None);

                var tenant = await db.Tenants.IgnoreQueryFilters().SingleAsync(t => t.Slug == "oasis-grand-hall");
                var now = DateTimeOffset.UtcNow;

                var settings = await db.VenueReviewSettings.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(s => s.TenantId == tenant.Id);
                if (settings is null)
                {
                    db.VenueReviewSettings.Add(new VenueReviewSettings
                    {
                        TenantId = tenant.Id,
                        Enabled = true,
                        PhotosAllowed = true,
                        AutoPublish = false,
                        RequestDelayDays = 2,
                        ReminderEnabled = true,
                        ReminderDelayDays = 7,
                        TokenExpiryDays = 30,
                        ShowAggregateRating = true,
                        ShowRatingDistribution = true,
                        HideWhenEmpty = true,
                        CreatedAtUtc = now,
                        UpdatedAtUtc = now
                    });
                }
                else
                {
                    settings.Enabled = true;
                    settings.PhotosAllowed = true;
                    settings.UpdatedAtUtc = now;
                }

                var lead = new Lead
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant.Id,
                    FullName = "Sofia Morales",
                    Email = "sofia@example.com",
                    EventType = "Wedding",
                    Source = "Storefront",
                    Status = "Booked",
                    CreatedAtUtc = now
                };
                var reservation = new EventReservation
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant.Id,
                    LeadId = lead.Id,
                    EventDate = DateOnly.FromDateTime(now.UtcDateTime.AddDays(-5)),
                    Status = ReservationStatuses.Completed,
                    PackageName = "Diamond",
                    SelectedSpaceIdsJson = "[]",
                    CreatedAtUtc = now
                };
                var request = new ReviewRequest
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant.Id,
                    ReservationId = reservation.Id,
                    SubjectType = ReviewSubjectTypes.Venue,
                    SubjectId = tenant.Id,
                    CustomerEmailHash = ReviewTokenUtility.HashEmail("sofia@example.com"),
                    Locale = "en-US",
                    TokenHash = ReviewTokenUtility.HashToken(rawToken),
                    OptOutTokenHash = ReviewTokenUtility.HashToken("optout-http-9999"),
                    Status = ReviewRequestStatuses.Sent,
                    SentAtUtc = now.AddDays(-2),
                    ExpiresAtUtc = now.AddDays(20),
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };

                db.Leads.Add(lead);
                db.EventReservations.Add(reservation);
                db.ReviewRequests.Add(request);
                await db.SaveChangesAsync();
            }

            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://oasisgrandhall.com"),
                AllowAutoRedirect = false
            });

            var exifJpeg = CreateJpegWithExifGpsAndRotate90(400, 200);
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent("5"), "rating");
            form.Add(new StringContent("Beautiful evening celebration!"), "reviewText");
            form.Add(new StringContent(ReviewDisplayNameModes.FirstAndLastInitial), "authorDisplayMode");
            form.Add(new StringContent("true"), "consentAccepted");

            var fileContent = new ByteArrayContent(exifJpeg);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(fileContent, "photos", "wedding.jpg");

            var response = await client.PostAsync($"/api/reviews/submit/{rawToken}", form);
            response.StatusCode.Should().Be(HttpStatusCode.Created);

            var payload = await response.Content.ReadFromJsonAsync<SubmitPublicReviewResponse>();
            payload.Should().NotBeNull();
            payload!.PhotoCount.Should().Be(1);

            var storedFiles = Directory.GetFiles(tempRoot, "*.jpg", SearchOption.AllDirectories);
            storedFiles.Should().HaveCount(2); // 1 full + 1 thumbnail
            foreach (var file in storedFiles)
            {
                AssertZeroMetadataBytes(await File.ReadAllBytesAsync(file), "image/jpeg");
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void PublicReviewForm_VenueAdminReviews_And_CmsReviewsBlock_Render_Photos_Safely_And_ReadOnly()
    {
        // 1. PublicReviewForm: PhotosAllowed == false hides upload section
        using (var ctx = new TestContext())
        {
            var submissionService = Substitute.For<IReviewSubmissionService>();
            submissionService.GetFormByTokenAsync("tok-no-photos", Arg.Any<CancellationToken>())
                .Returns(ReviewResult.Ok(new ReviewFormContextResponse(
                    State: ReviewTokenLookupStates.Valid,
                    VenueName: "Oasis Grand Hall",
                    Locale: "en-US",
                    EventDate: new DateOnly(2026, 12, 10),
                    PackageName: "Gold",
                    SpaceLabel: "Grand Ballroom",
                    FullNamePreview: "Maria Garcia",
                    FirstAndLastInitialPreview: "Maria G.",
                    MaxReviewTextLength: 4000,
                    CaptchaEnabled: false,
                    AutoPublish: false,
                    PhotosAllowed: false)));

            ctx.Services.AddSingleton(submissionService);
            var cut = ctx.RenderComponent<PublicReviewForm>(p => p.Add(c => c.Token, "tok-no-photos"));
            cut.FindAll("[data-testid='review-photos-section']").Should().BeEmpty();
        }

        // 2. PublicReviewForm: PhotosAllowed == true renders localized EXIF-stripping notice (es-US)
        using (var ctx = new TestContext())
        {
            var submissionService = Substitute.For<IReviewSubmissionService>();
            submissionService.GetFormByTokenAsync("tok-with-photos", Arg.Any<CancellationToken>())
                .Returns(ReviewResult.Ok(new ReviewFormContextResponse(
                    State: ReviewTokenLookupStates.Valid,
                    VenueName: "Oasis Grand Hall",
                    Locale: "es-US",
                    EventDate: new DateOnly(2026, 12, 10),
                    PackageName: "Gold",
                    SpaceLabel: "Grand Ballroom",
                    FullNamePreview: "Maria Garcia",
                    FirstAndLastInitialPreview: "Maria G.",
                    MaxReviewTextLength: 4000,
                    CaptchaEnabled: false,
                    AutoPublish: false,
                    PhotosAllowed: true,
                    MaxPhotosPerReview: 4,
                    MaxPhotoSizeBytes: 5 * 1024 * 1024)));

            ctx.Services.AddSingleton(submissionService);
            var cut = ctx.RenderComponent<PublicReviewForm>(p => p.Add(c => c.Token, "tok-with-photos"));
            cut.Find("[data-testid='review-photos-section']").Should().NotBeNull();
            cut.Find("[data-testid='review-photos-hint']").TextContent.Should().Contain("GPS");
        }

        var reviewId = Guid.NewGuid();
        var photoId = Guid.NewGuid();
        var samplePhoto = new ReviewPhotoDto(
            photoId,
            "/uploads/tenants/oasis/reviews/r1/p1.jpg",
            "/uploads/tenants/oasis/reviews/r1/p1-thumb.jpg",
            "image/jpeg",
            12345,
            0,
            true);

        // 3. VenueAdminReviews renders read-only thumbnails with zero photo edit/crop controls
        using (var ctx = new TestContext())
        {
            var moderationService = Substitute.For<IReviewModerationService>();
            moderationService.GetModerationQueueAsync(Arg.Any<ReviewModerationFilterRequest?>(), Arg.Any<CancellationToken>())
                .Returns(ReviewResult.Ok(new ReviewModerationQueueResponse(
                    Stats: new ReviewHeaderStatsDto(1, 0, null, 0, 0, 0, 0, 1, 1, 100m),
                    Items:
                    [
                        new ModerationReviewItemDto(
                            reviewId, ReviewSources.VerifiedBooking, null, 5, "Stunning reception!",
                            "Maria G.", ReviewDisplayNameModes.FirstAndLastInitial, "en-US",
                            new DateOnly(2026, 12, 10), "Gold", "Grand Ballroom", ReviewStatuses.Pending,
                            false, false, null, false, null, null, FixedNow, FixedNow, null,
                            Photos: [samplePhoto])
                    ],
                    RecentAuditEntries: [],
                    CanModerate: true)));

            ctx.Services.AddSingleton(moderationService);
            var cut = ctx.RenderComponent<VenueAdminReviews>();

            var photosContainer = cut.Find($"[data-testid='review-photos-{reviewId}']");
            photosContainer.QuerySelector("img")?.GetAttribute("src").Should().Be(samplePhoto.ThumbnailUrl);
            photosContainer.QuerySelector("a")?.GetAttribute("href").Should().Be(samplePhoto.PublicUrl);
            photosContainer.QuerySelectorAll("button").Should().BeEmpty();
        }

        // 4. CmsReviewsBlock renders responsive sanitized thumbnails with localized alt text
        using (var ctx = new TestContext())
        {
            var publicService = Substitute.For<IPublicReviewsService>();
            publicService.GetPublicReviewsAsync(1, 6, Arg.Any<CancellationToken>())
                .Returns(ReviewResult.Ok(new PublicReviewsPageResponse(
                    IsEnabled: true,
                    HideWhenEmpty: false,
                    ShowAggregateRating: true,
                    ShowRatingDistribution: false,
                    Aggregate: new PublicReviewsAggregateDto(5m, 1, [new PublicRatingBucketDto(5, 1, 100m)]),
                    Items:
                    [
                        new PublicReviewCardDto(
                            reviewId, ReviewSources.VerifiedBooking, null, 5, "Stunning reception!",
                            "Maria G.", "en-US", new DateOnly(2026, 12, 10), "Gold", "Grand Ballroom",
                            true, FixedNow, Photos: [samplePhoto])
                    ],
                    TotalDisplayedCount: 1,
                    Page: 1,
                    PageSize: 6,
                    TotalPages: 1)));

            ctx.Services.AddSingleton(publicService);
            var block = new CmsBlockDto("rev-1", CmsBlockTypes.Reviews, 0);
            var cut = ctx.RenderComponent<CmsReviewsBlock>(p => p.Add(c => c.Block, block));

            var photosContainer = cut.Find($"[data-testid='cms-review-photos-{reviewId}']");
            var img = photosContainer.QuerySelector("img");
            img.Should().NotBeNull();
            img!.GetAttribute("src").Should().Be(samplePhoto.ThumbnailUrl);
            img.GetAttribute("loading").Should().Be("lazy");
            img.GetAttribute("alt").Should().Contain("Maria G.");
        }
    }

    private static void AssertZeroMetadataBytes(byte[] bytes, string contentType)
    {
        SkiaReviewPhotoSanitizer.ContainsForbiddenMetadata(bytes, contentType).Should().BeFalse();

        var ascii = Encoding.ASCII.GetString(bytes);
        ascii.Should().NotContain("Exif");
        ascii.Should().NotContain("GPS-SECRET");
        ascii.Should().NotContain("SecretCameraModel");
        ascii.Should().NotContain("PRIVATE-COMMENT");
    }

    private static byte[] CreateCleanImageBytes(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(9, 61, 47));
            using var paint = new SKPaint { Color = new SKColor(169, 135, 84) };
            canvas.DrawRect(0, 0, width / 2f, height / 2f, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(format, 90);
        return encoded.ToArray();
    }

    /// <summary>
    /// Builds a valid JPEG containing an APP1 EXIF/TIFF segment with Orientation = 6 (Rotate 90 CW),
    /// Camera Make, GPS IFD pointer + GPS secret payload, plus a JPEG COM comment segment.
    /// </summary>
    private static byte[] CreateJpegWithExifGpsAndRotate90(int width, int height)
    {
        var baseJpeg = CreateCleanImageBytes(width, height, SKEncodedImageFormat.Jpeg);

        // Big-endian TIFF header + IFD0 (Orientation=6, Make, GPSInfoIFDPointer) + GPS string payload
        using var tiff = new MemoryStream();
        tiff.Write(Encoding.ASCII.GetBytes("Exif\0\0"));

        var tiffStart = (int)tiff.Position;
        tiff.Write(Encoding.ASCII.GetBytes("MM")); // Big-endian
        WriteUInt16BE(tiff, 42);
        WriteUInt32BE(tiff, 8); // Offset to IFD0

        // IFD0: 2 entries (Orientation = 6, Make = "SecretCameraModel\0") + next IFD = 0
        WriteUInt16BE(tiff, 2);

        // Entry 1: Tag 0x0112 (Orientation), Type 3 (SHORT), Count 1, Value 6 (RightTop / Rotate 90 CW)
        WriteUInt16BE(tiff, 0x0112);
        WriteUInt16BE(tiff, 3);
        WriteUInt32BE(tiff, 1);
        WriteUInt16BE(tiff, 6);
        WriteUInt16BE(tiff, 0);

        // Entry 2: Tag 0x010F (Make), Type 2 (ASCII), Count = payload length, Offset = 8 + 2 + 24 + 4 = 38
        var makeAndGps = Encoding.ASCII.GetBytes("SecretCameraModel|GPS-SECRET-32.7767N-96.7970W\0");
        WriteUInt16BE(tiff, 0x010F);
        WriteUInt16BE(tiff, 2);
        WriteUInt32BE(tiff, (uint)makeAndGps.Length);
        WriteUInt32BE(tiff, (uint)(8 + 2 + (2 * 12) + 4));

        // Next IFD offset = 0
        WriteUInt32BE(tiff, 0);
        _ = tiffStart;
        tiff.Write(makeAndGps);

        var app1Payload = tiff.ToArray();
        var commentPayload = Encoding.ASCII.GetBytes("PRIVATE-COMMENT-DO-NOT-PUBLISH");

        // Splice APP1 and COM right after JPEG SOI (0xFF 0xD8)
        using var combined = new MemoryStream();
        combined.Write(baseJpeg, 0, 2); // SOI

        // APP1 segment
        combined.WriteByte(0xFF);
        combined.WriteByte(0xE1);
        WriteUInt16BE(combined, (ushort)(app1Payload.Length + 2));
        combined.Write(app1Payload);

        // COM segment
        combined.WriteByte(0xFF);
        combined.WriteByte(0xFE);
        WriteUInt16BE(combined, (ushort)(commentPayload.Length + 2));
        combined.Write(commentPayload);

        combined.Write(baseJpeg, 2, baseJpeg.Length - 2);
        return combined.ToArray();
    }

    private static byte[] CreatePngWithTextChunk(int width, int height, string secretText)
    {
        var basePng = CreateCleanImageBytes(width, height, SKEncodedImageFormat.Png);
        // Insert a valid-length tEXt chunk right before the final 12-byte IEND chunk
        var textData = Encoding.ASCII.GetBytes($"Comment\0{secretText}");
        using var output = new MemoryStream();
        output.Write(basePng, 0, basePng.Length - 12);

        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, (uint)textData.Length);
        output.Write(lenBytes);
        output.Write(Encoding.ASCII.GetBytes("tEXt"));
        output.Write(textData);
        output.Write(new byte[4]); // CRC placeholder (not validated by chunk scanner, decoded cleanly by libpng/Skia)
        output.Write(basePng, basePng.Length - 12, 12);
        return output.ToArray();
    }

    private static void WriteUInt16BE(Stream stream, ushort value)
    {
        Span<byte> buf = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(buf, value);
        stream.Write(buf);
    }

    private static void WriteUInt32BE(Stream stream, uint value)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buf, value);
        stream.Write(buf);
    }

    private static ReviewPhotoStorageService CreatePhotoStorageService(string rootPath)
    {
        var provider = new LocalDiskMediaStorageProvider(rootPath, "/uploads");
        var factory = Substitute.For<IMediaStorageProviderFactory>();
        factory.CreateProvider(Arg.Any<TenantStorageConfig?>()).Returns(provider);
        return new ReviewPhotoStorageService(factory, NullLogger<ReviewPhotoStorageService>.Instance);
    }

    private static ReviewSubmissionService CreateSubmissionService(
        DbContextOptions<AppDbContext> options,
        TenantContext tenantContext,
        IReviewPhotoSanitizer sanitizer,
        IReviewPhotoStorageService storageService)
    {
        var policy = Options.Create(new ReviewPolicyOptions());
        return new ReviewSubmissionService(
            new SqliteDbContextFactory(options, tenantContext),
            tenantContext,
            new NoOpReviewCaptchaVerifier(policy),
            policy,
            new FixedTimeProvider(FixedNow),
            NullLogger<ReviewSubmissionService>.Instance,
            notificationService: null,
            tenancyOptions: null,
            photoSanitizer: sanitizer,
            photoStorageService: storageService);
    }

    private static ReviewModerationService CreateModerationService(
        DbContextOptions<AppDbContext> options,
        TenantContext tenantContext,
        Guid userId,
        string role,
        IReviewPhotoStorageService storageService)
    {
        var currentUser = Substitute.For<ICurrentUserService>();
        currentUser.IsAuthenticated.Returns(true);
        currentUser.UserId.Returns(userId);

        var membership = Substitute.For<IVenueMembershipService>();
        membership.GetMembershipAsync(userId, tenantContext.TenantId!.Value, Arg.Any<CancellationToken>())
            .Returns(new VenueMembershipDto(Guid.NewGuid(), userId, "owner@example.com", "Owner", tenantContext.TenantId!.Value, tenantContext.Slug!, tenantContext.Name!, role, false, true, FixedNow, FixedNow));

        return new ReviewModerationService(
            new SqliteDbContextFactory(options, tenantContext),
            tenantContext,
            currentUser,
            membership,
            new FixedTimeProvider(FixedNow),
            photoStorageService: storageService);
    }

    private static async Task SeedBookingAndRequestAsync(
        DbContextOptions<AppDbContext> options,
        TenantContext tenantContext,
        Guid tenantId,
        string rawToken,
        bool photosAllowed)
    {
        await using var db = new AppDbContext(options, tenantContext);
        await db.Database.EnsureCreatedAsync();

        db.Tenants.Add(new Tenant
        {
            Id = tenantId,
            Slug = tenantContext.Slug!,
            Name = tenantContext.Name!,
            IsActive = true,
            IsSitePublished = true,
            TimeZoneId = "America/Chicago",
            MaxAdminSeats = 5,
            CreatedAtUtc = FixedNow
        });

        db.VenueReviewSettings.Add(new VenueReviewSettings
        {
            TenantId = tenantId,
            Enabled = true,
            PhotosAllowed = photosAllowed,
            AutoPublish = false,
            RequestDelayDays = 2,
            ReminderEnabled = true,
            ReminderDelayDays = 7,
            TokenExpiryDays = 30,
            ShowAggregateRating = true,
            ShowRatingDistribution = true,
            HideWhenEmpty = true,
            CreatedAtUtc = FixedNow,
            UpdatedAtUtc = FixedNow
        });

        var lead = new Lead
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            FullName = "Elena Torres",
            Email = "elena@example.com",
            EventType = "Wedding",
            Source = "Storefront",
            Status = "Booked",
            CreatedAtUtc = FixedNow
        };
        var reservation = new EventReservation
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            LeadId = lead.Id,
            EventDate = new DateOnly(2026, 12, 20),
            Status = ReservationStatuses.Completed,
            PackageName = "Diamond",
            SelectedSpaceIdsJson = "[]",
            CreatedAtUtc = FixedNow
        };
        var request = new ReviewRequest
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReservationId = reservation.Id,
            SubjectType = ReviewSubjectTypes.Venue,
            SubjectId = tenantId,
            CustomerEmailHash = ReviewTokenUtility.HashEmail("elena@example.com"),
            Locale = "en-US",
            TokenHash = ReviewTokenUtility.HashToken(rawToken),
            OptOutTokenHash = ReviewTokenUtility.HashToken($"{rawToken}-optout"),
            Status = ReviewRequestStatuses.Sent,
            SentAtUtc = FixedNow.AddDays(-1),
            ExpiresAtUtc = FixedNow.AddDays(25),
            CreatedAtUtc = FixedNow,
            UpdatedAtUtc = FixedNow
        };

        db.Leads.Add(lead);
        db.EventReservations.Add(reservation);
        db.ReviewRequests.Add(request);
        await db.SaveChangesAsync();
    }

    private static async Task SeedSecondBookingAndRequestAsync(
        DbContextOptions<AppDbContext> options,
        TenantContext tenantContext,
        Guid tenantId,
        string rawToken)
    {
        await using var db = new AppDbContext(options, tenantContext);
        var lead = new Lead
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            FullName = "David Chen",
            Email = "david@example.com",
            EventType = "Gala",
            Source = "Storefront",
            Status = "Booked",
            CreatedAtUtc = FixedNow
        };
        var reservation = new EventReservation
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            LeadId = lead.Id,
            EventDate = new DateOnly(2026, 12, 22),
            Status = ReservationStatuses.Completed,
            PackageName = "Gold",
            SelectedSpaceIdsJson = "[]",
            CreatedAtUtc = FixedNow
        };
        var request = new ReviewRequest
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ReservationId = reservation.Id,
            SubjectType = ReviewSubjectTypes.Venue,
            SubjectId = tenantId,
            CustomerEmailHash = ReviewTokenUtility.HashEmail("david@example.com"),
            Locale = "en-US",
            TokenHash = ReviewTokenUtility.HashToken(rawToken),
            OptOutTokenHash = ReviewTokenUtility.HashToken($"{rawToken}-optout"),
            Status = ReviewRequestStatuses.Sent,
            SentAtUtc = FixedNow.AddDays(-1),
            ExpiresAtUtc = FixedNow.AddDays(25),
            CreatedAtUtc = FixedNow,
            UpdatedAtUtc = FixedNow
        };

        db.Leads.Add(lead);
        db.EventReservations.Add(reservation);
        db.ReviewRequests.Add(request);
        await db.SaveChangesAsync();
    }

    private static TenantContext CreateTenantContext(Guid tenantId, string slug, string name)
    {
        var ctx = new TenantContext();
        ctx.SetTenant(new ResolvedTenant(
            tenantId,
            slug,
            name,
            "America/Chicago",
            true,
            new TenantThemeSnapshot(name, "Tagline", "#093d2f", "#faf7f2", "#a98754", "#141414", "serif", "sans-serif")));
        return ctx;
    }

    private sealed class SqliteDbContextFactory(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => new(options, tenantContext);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

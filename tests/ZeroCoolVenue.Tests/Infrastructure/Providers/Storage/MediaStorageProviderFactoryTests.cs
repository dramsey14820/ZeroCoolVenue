using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;
using ZeroCoolVenue.Shared.UI.Features.Gallery;
using ZeroCoolVenue.Web.Infrastructure.Providers.Storage;

namespace ZeroCoolVenue.Tests.Infrastructure.Providers.Storage;

public sealed class MediaStorageProviderFactoryTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "ZeroCoolVenueTests",
        $"storage-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private MediaStorageProviderFactory CreateFactory(string defaultProvider = MediaStorageProviders.LocalDisk)
    {
        var options = Options.Create(new MediaStorageOptions
        {
            DefaultProvider = defaultProvider,
            LocalRootPath = _tempRoot,
            LocalPublicBaseUrl = "/uploads"
        });

        var env = Substitute.For<IWebHostEnvironment>();
        env.ContentRootPath.Returns(_tempRoot);

        var dataProtection = new EphemeralDataProtectionProvider();
        return new MediaStorageProviderFactory(options, env, dataProtection);
    }

    [Fact]
    public void CreateProvider_WhenTenantConfigIsNull_ReturnsLocalDiskProvider()
    {
        // Arrange
        var factory = CreateFactory();

        // Act
        var provider = factory.CreateProvider(null);

        // Assert
        provider.Should().BeOfType<LocalDiskMediaStorageProvider>();
        provider.ProviderName.Should().Be(MediaStorageProviders.LocalDisk);
    }

    [Fact]
    public void CreateProvider_WithAzureBlobConfig_ReturnsAzureBlobProvider()
    {
        // Arrange
        var dataProtection = new EphemeralDataProtectionProvider();
        var protector = dataProtection.CreateProtector(MediaStorageProviderFactory.SecretProtectorPurpose);
        var options = Options.Create(new MediaStorageOptions { LocalRootPath = _tempRoot });
        var env = Substitute.For<IWebHostEnvironment>();
        env.ContentRootPath.Returns(_tempRoot);
        var factory = new MediaStorageProviderFactory(options, env, dataProtection);

        var config = new TenantStorageConfig(
            Provider: MediaStorageProviders.AzureBlob,
            BucketOrContainerName: "venue-media",
            PublicBaseUrl: "https://cdn.example.com",
            ProtectedAccessKey: protector.Protect("DefaultEndpointsProtocol=https;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;EndpointSuffix=core.windows.net"));

        // Act
        var provider = factory.CreateProvider(config);

        // Assert
        provider.Should().BeOfType<AzureBlobMediaStorageProvider>();
        provider.ProviderName.Should().Be(MediaStorageProviders.AzureBlob);
    }

    [Fact]
    public void CreateProvider_WithAwsS3Config_ReturnsS3CompatibleProviderForAwsS3()
    {
        // Arrange
        var dataProtection = new EphemeralDataProtectionProvider();
        var protector = dataProtection.CreateProtector(MediaStorageProviderFactory.SecretProtectorPurpose);
        var options = Options.Create(new MediaStorageOptions { LocalRootPath = _tempRoot });
        var env = Substitute.For<IWebHostEnvironment>();
        env.ContentRootPath.Returns(_tempRoot);
        var factory = new MediaStorageProviderFactory(options, env, dataProtection);

        var config = new TenantStorageConfig(
            Provider: MediaStorageProviders.AwsS3,
            BucketOrContainerName: "venue-media-s3",
            Region: "us-east-1",
            PublicBaseUrl: "https://venue-media-s3.s3.us-east-1.amazonaws.com",
            ProtectedAccessKey: protector.Protect("AKIAIOSFODNN7EXAMPLE"),
            ProtectedSecretKey: protector.Protect("wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY"));

        // Act
        var provider = factory.CreateProvider(config);

        // Assert
        provider.Should().BeOfType<S3CompatibleMediaStorageProvider>();
        provider.ProviderName.Should().Be(MediaStorageProviders.AwsS3);
    }

    [Fact]
    public void CreateProvider_WithCloudflareR2Config_ReturnsS3CompatibleProviderForCloudflareR2()
    {
        // Arrange
        var dataProtection = new EphemeralDataProtectionProvider();
        var protector = dataProtection.CreateProtector(MediaStorageProviderFactory.SecretProtectorPurpose);
        var options = Options.Create(new MediaStorageOptions { LocalRootPath = _tempRoot });
        var env = Substitute.For<IWebHostEnvironment>();
        env.ContentRootPath.Returns(_tempRoot);
        var factory = new MediaStorageProviderFactory(options, env, dataProtection);

        var config = new TenantStorageConfig(
            Provider: MediaStorageProviders.CloudflareR2,
            BucketOrContainerName: "venue-media-r2",
            EndpointOrAccountId: "cf-account-123",
            PublicBaseUrl: "https://media.oasisgrandhall.com",
            ProtectedAccessKey: protector.Protect("r2-access-key"),
            ProtectedSecretKey: protector.Protect("r2-secret-key"));

        // Act
        var provider = factory.CreateProvider(config);

        // Assert
        provider.Should().BeOfType<S3CompatibleMediaStorageProvider>();
        provider.ProviderName.Should().Be(MediaStorageProviders.CloudflareR2);
    }

    [Fact]
    public void CreateProvider_WithUnknownProvider_ThrowsArgumentException()
    {
        // Arrange
        var factory = CreateFactory();
        var config = new TenantStorageConfig(Provider: "UnsupportedProvider");

        // Act
        var act = () => factory.CreateProvider(config);

        // Assert
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task LocalDiskProvider_UploadAndDelete_EnforcesTenantPrefixAndRemovesFile()
    {
        // Arrange
        var factory = CreateFactory();
        var provider = factory.CreateProvider(null);
        await using var stream = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0]);

        // Act
        var uploadResult = await provider.UploadAsync(new MediaStorageUploadRequest(
            TenantSlug: "oasis-grand-hall",
            Folder: "gallery",
            FileName: "grand-ballroom.jpg",
            ContentType: "image/jpeg",
            Content: stream));

        // Assert
        uploadResult.ProviderName.Should().Be(MediaStorageProviders.LocalDisk);
        uploadResult.StorageKey.Should().StartWith("tenants/oasis-grand-hall/gallery/");
        uploadResult.StorageKey.Should().EndWith(".jpg");
        uploadResult.PublicUrl.Should().Be($"/uploads/{uploadResult.StorageKey}");

        var physicalPath = Path.Combine(_tempRoot, uploadResult.StorageKey.Replace('/', Path.DirectorySeparatorChar));
        File.Exists(physicalPath).Should().BeTrue();

        // Act - Delete
        await provider.DeleteAsync(uploadResult.StorageKey);

        // Assert
        File.Exists(physicalPath).Should().BeFalse();
    }
}

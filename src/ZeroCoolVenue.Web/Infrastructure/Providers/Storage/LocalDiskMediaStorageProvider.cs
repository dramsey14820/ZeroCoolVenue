using ZeroCoolVenue.Shared.UI.Features.Gallery;

namespace ZeroCoolVenue.Web.Infrastructure.Providers.Storage;

public sealed class LocalDiskMediaStorageProvider : IMediaStorageProvider
{
    private readonly string _rootFullPath;
    private readonly string _publicBaseUrl;

    public LocalDiskMediaStorageProvider(string rootPath, string publicBaseUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(publicBaseUrl);

        _rootFullPath = Path.GetFullPath(rootPath);
        _publicBaseUrl = publicBaseUrl.TrimEnd('/');
    }

    public string ProviderName => MediaStorageProviders.LocalDisk;

    public async Task<MediaStorageUploadResult> UploadAsync(
        MediaStorageUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Content);

        var storageKey = !string.IsNullOrWhiteSpace(request.ExplicitStorageKey)
            ? request.ExplicitStorageKey
            : MediaStorageKeyBuilder.BuildTenantKey(request.TenantSlug, request.Folder, request.FileName);
        var targetFullPath = ResolveSafePath(storageKey);

        var directory = Path.GetDirectoryName(targetFullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var fileStream = new FileStream(
            targetFullPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 81920,
            useAsync: true);

        await request.Content.CopyToAsync(fileStream, cancellationToken);

        var publicUrl = $"{_publicBaseUrl}/{storageKey}";
        return new MediaStorageUploadResult(ProviderName, storageKey, publicUrl);
    }

    public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var targetFullPath = ResolveSafePath(storageKey);
        if (File.Exists(targetFullPath))
        {
            File.Delete(targetFullPath);
        }

        return Task.CompletedTask;
    }

    private string ResolveSafePath(string storageKey)
    {
        MediaStorageKeyBuilder.ValidateStorageKey(storageKey);

        var relativePath = storageKey.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(_rootFullPath, relativePath));
        var rootWithSeparator = _rootFullPath.EndsWith(Path.DirectorySeparatorChar)
            ? _rootFullPath
            : _rootFullPath + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Resolved storage path escapes configured root directory.");
        }

        return fullPath;
    }
}

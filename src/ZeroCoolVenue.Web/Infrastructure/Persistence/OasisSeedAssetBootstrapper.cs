namespace ZeroCoolVenue.Web.Infrastructure.Persistence;

public static class OasisSeedAssetBootstrapper
{
    public static async Task EnsureSeedAssetsAsync(
        string sourceAssetsDirectory,
        string localStorageRootPath,
        string tenantSlug,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceAssetsDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(localStorageRootPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantSlug);

        if (!Directory.Exists(sourceAssetsDirectory))
        {
            return;
        }

        var normalizedSlug = tenantSlug.Trim().ToLowerInvariant();
        if (normalizedSlug.Contains("..", StringComparison.Ordinal)
            || normalizedSlug.Contains('/', StringComparison.Ordinal)
            || normalizedSlug.Contains('\\', StringComparison.Ordinal))
        {
            throw new ArgumentException("Tenant slug contains invalid path characters.", nameof(tenantSlug));
        }

        var rootFullPath = Path.GetFullPath(localStorageRootPath);
        var destinationDirectory = Path.GetFullPath(Path.Combine(
            rootFullPath,
            "tenants",
            normalizedSlug,
            "homepage"));

        var rootWithSeparator = rootFullPath.EndsWith(Path.DirectorySeparatorChar)
            ? rootFullPath
            : rootFullPath + Path.DirectorySeparatorChar;
        if (!destinationDirectory.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Resolved seed asset directory escapes configured storage root.");
        }

        Directory.CreateDirectory(destinationDirectory);

        foreach (var sourceFile in Directory.EnumerateFiles(sourceAssetsDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var fileName = Path.GetFileName(sourceFile);
            var destinationFile = Path.Combine(destinationDirectory, fileName);
            if (File.Exists(destinationFile))
            {
                continue;
            }

            await using var input = new FileStream(
                sourceFile,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                useAsync: true);
            await using var output = new FileStream(
                destinationFile,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true);

            await input.CopyToAsync(output, cancellationToken);
        }
    }
}

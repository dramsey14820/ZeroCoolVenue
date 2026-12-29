using ZeroCoolVenue.Shared.UI.Features.Setup;

namespace ZeroCoolVenue.Web.Features.Setup;

/// <summary>
/// Default <see cref="ISetupPresetProvider"/> used until the Starter Presets library feature is implemented.
/// Reports presets as unavailable so the Starting Design step degrades cleanly without blocking go-live.
/// </summary>
public sealed class UnavailableSetupPresetProvider : ISetupPresetProvider
{
    public const string DefaultUnavailableMessage =
        "Starter preset gallery is not available yet. Start cleanly with the default theme and customize your brand colors and fonts below—presets will not block going live.";

    private static readonly SetupPresetCatalogDto UnavailableCatalog = new(
        IsAvailable: false,
        UnavailableReason: DefaultUnavailableMessage,
        Presets: []);

    public Task<SetupPresetCatalogDto> GetAvailablePresetsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(UnavailableCatalog);
    }

    public Task<SetupPresetSummaryDto?> GetPresetByKeyAsync(
        string presetKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<SetupPresetSummaryDto?>(null);
    }
}

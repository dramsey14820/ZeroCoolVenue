namespace ZeroCoolVenue.Shared.UI.Features.PackageModeler;

public sealed record PackageAddOnSelectionInput(
    Guid OfferingId,
    int Quantity);

public sealed record SavePackageModelRequest(
    string Name,
    DateOnly? EventDate,
    string? EventType,
    int GuestCount,
    decimal EventDurationHours,
    bool IncludesAlcoholService,
    Guid? SpaceId,
    Guid? PackageId,
    IReadOnlyList<PackageAddOnSelectionInput>? VendorAddOns,
    string? Notes);

public sealed record SavedPackageAddOnDto(
    Guid OfferingId,
    string OfferingName,
    string VendorDisplayName,
    string Category,
    int Quantity,
    int SubtotalCents);

public sealed record SavedPackageModelResponse(
    Guid Id,
    string Name,
    DateOnly? EventDate,
    string? EventType,
    int GuestCount,
    decimal EventDurationHours,
    bool IncludesAlcoholService,
    Guid? SpaceId,
    string? SpaceName,
    Guid? PackageId,
    string? PackageName,
    int PackagePriceCents,
    IReadOnlyList<SavedPackageAddOnDto> VendorAddOns,
    int AddOnsTotalCents,
    int EstimatedTotalCents,
    string? Notes,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record PackageModelerResult(bool Succeeded, int StatusCode, string? ErrorMessage)
{
    public static PackageModelerResult Ok(int statusCode = 200) => new(true, statusCode, null);
    public static PackageModelerResult Fail(int statusCode, string errorMessage) => new(false, statusCode, errorMessage);
    public static PackageModelerResult<T> Ok<T>(T value, int statusCode = 200) => new(true, statusCode, null, value);
    public static PackageModelerResult<T> Fail<T>(int statusCode, string errorMessage) => new(false, statusCode, errorMessage, default);
}

public sealed record PackageModelerResult<T>(bool Succeeded, int StatusCode, string? ErrorMessage, T? Value);

public interface IPackageModelerService
{
    Task<PackageModelerResult<IReadOnlyList<SavedPackageModelResponse>>> GetMySavedModelsAsync(
        CancellationToken cancellationToken = default);

    Task<PackageModelerResult<SavedPackageModelResponse>> GetMySavedModelByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<PackageModelerResult<SavedPackageModelResponse>> SaveModelAsync(
        SavePackageModelRequest request,
        CancellationToken cancellationToken = default);

    Task<PackageModelerResult> DeleteModelAsync(
        Guid id,
        CancellationToken cancellationToken = default);
}

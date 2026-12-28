using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using ZeroCoolVenue.Shared.UI.Features.Auth;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Shared.UI.Features.PackageModeler;

public partial class PackageBuilder
{
    [Parameter]
    public string? LangPrefix { get; set; }

    [CascadingParameter]
    private Task<AuthenticationState>? AuthenticationStateTask { get; set; }

    [SupplyParameterFromQuery(Name = "modelId")]
    private Guid? ModelIdQuery { get; set; }

    [SupplyParameterFromQuery(Name = "name")]
    private string? NameQuery { get; set; }

    [SupplyParameterFromQuery(Name = "date")]
    private string? DateQuery { get; set; }

    [SupplyParameterFromQuery(Name = "type")]
    private string? EventTypeQuery { get; set; }

    [SupplyParameterFromQuery(Name = "guests")]
    private int? GuestsQuery { get; set; }

    [SupplyParameterFromQuery(Name = "hours")]
    private decimal? HoursQuery { get; set; }

    [SupplyParameterFromQuery(Name = "alcohol")]
    private string? AlcoholQuery { get; set; }

    [SupplyParameterFromQuery(Name = "space")]
    private Guid? SpaceQuery { get; set; }

    [SupplyParameterFromQuery(Name = "pkg")]
    private Guid? PackageQuery { get; set; }

    [SupplyParameterFromQuery(Name = "addons")]
    private string? AddOnsQuery { get; set; }

    [SupplyParameterFromQuery(Name = "notes")]
    private string? NotesQuery { get; set; }

    [SupplyParameterFromQuery(Name = "resume")]
    private string? ResumeQuery { get; set; }

    private StorefrontSnapshotResponse? _snapshot;
    private IReadOnlyList<VenueSpaceResponse> _eventSpaces = [];
    private PublicVendorCatalogResponse? _vendorCatalog;
    private readonly Dictionary<Guid, int> _selectedAddOnQuantities = [];

    private string _modelName = "My Event Package Estimate";
    private DateOnly? _eventDate;
    private string _eventType = "Wedding";
    private int _guestCount = 120;
    private decimal _eventDurationHours = 5m;
    private bool _includesAlcoholService;
    private Guid? _selectedSpaceId;
    private Guid? _selectedPackageId;
    private string? _notes;

    private bool _isAuthenticated;
    private bool _isSaving;
    private bool _showGuidedSaveRegistration;
    private bool _showResumeBanner;
    private SavedPackageModelResponse? _savedModel;
    private string? _statusMessage;
    private string? _errorMessage;

    private int SafeGuestCount => Math.Clamp(_guestCount, 1, 10000);
    private decimal SafeDurationHours => Math.Clamp(_eventDurationHours, 0.5m, 24m);

    private VenueSpaceResponse? SelectedSpace =>
        _selectedSpaceId.HasValue
            ? _eventSpaces.FirstOrDefault(s => s.Id == _selectedSpaceId.Value)
            : null;

    private EventPackageResponse? SelectedPackage =>
        _selectedPackageId.HasValue
            ? _snapshot?.Packages.FirstOrDefault(p => p.Id == _selectedPackageId.Value)
            : null;

    private int BasePackagePriceCents => SelectedPackage?.PriceCents ?? 0;

    private int AddOnsTotalCents =>
        GetSelectedAddOnBreakdown().Sum(x => x.SubtotalCents);

    private int EstimatedTotalCents => BasePackagePriceCents + AddOnsTotalCents;

    protected override async Task OnInitializedAsync()
    {
        if (AuthenticationStateTask is not null)
        {
            var authState = await AuthenticationStateTask;
            _isAuthenticated = authState.User.Identity?.IsAuthenticated == true;
        }

        var snapshotResult = await StorefrontCatalogService.GetStorefrontSnapshotAsync(CancellationToken.None);
        if (!snapshotResult.Succeeded || snapshotResult.Value is null)
        {
            _errorMessage = snapshotResult.ErrorMessage ?? "Unable to load venue packages and spaces.";
            return;
        }

        _snapshot = snapshotResult.Value;
        _eventSpaces = _snapshot.Spaces
            .Where(s => !string.Equals(s.Category, SpaceCategories.Suite, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var vendorCatalogService = ServiceProvider.GetService<IVendorCatalogService>();
        if (vendorCatalogService is not null)
        {
            var catalogResult = await vendorCatalogService.GetPublicCatalogAsync(CancellationToken.None);
            if (catalogResult.Succeeded && catalogResult.Value is { Offerings.Count: > 0 })
            {
                _vendorCatalog = catalogResult.Value;
            }
        }

        if (ModelIdQuery.HasValue && _isAuthenticated)
        {
            await LoadSavedModelAsync(ModelIdQuery.Value);
        }
        else
        {
            ApplyQueryDraftState();
        }
    }

    private async Task LoadSavedModelAsync(Guid modelId)
    {
        var modelerService = ServiceProvider.GetService<IPackageModelerService>();
        if (modelerService is null)
        {
            return;
        }

        var result = await modelerService.GetMySavedModelByIdAsync(modelId, CancellationToken.None);
        if (!result.Succeeded || result.Value is null)
        {
            return;
        }

        var model = result.Value;
        _modelName = model.Name;
        _eventDate = model.EventDate;
        _eventType = model.EventType ?? string.Empty;
        _guestCount = model.GuestCount;
        _eventDurationHours = model.EventDurationHours;
        _includesAlcoholService = model.IncludesAlcoholService;
        _selectedSpaceId = model.SpaceId;
        _selectedPackageId = model.PackageId;
        _notes = model.Notes;
        _selectedAddOnQuantities.Clear();
        foreach (var addOn in model.VendorAddOns)
        {
            _selectedAddOnQuantities[addOn.OfferingId] = addOn.Quantity;
        }
    }

    private void ApplyQueryDraftState()
    {
        if (!string.IsNullOrWhiteSpace(NameQuery))
        {
            _modelName = NameQuery.Trim();
        }

        if (!string.IsNullOrWhiteSpace(DateQuery)
            && DateOnly.TryParseExact(DateQuery.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            _eventDate = parsedDate;
        }

        if (!string.IsNullOrWhiteSpace(EventTypeQuery))
        {
            _eventType = EventTypeQuery.Trim();
        }

        if (GuestsQuery is >= 1 and <= 10000)
        {
            _guestCount = GuestsQuery.Value;
        }

        if (HoursQuery is >= 0.5m and <= 24m)
        {
            _eventDurationHours = HoursQuery.Value;
        }

        if (string.Equals(AlcoholQuery, "1", StringComparison.Ordinal))
        {
            _includesAlcoholService = true;
        }

        if (SpaceQuery.HasValue && _eventSpaces.Any(s => s.Id == SpaceQuery.Value))
        {
            _selectedSpaceId = SpaceQuery.Value;
        }

        if (PackageQuery.HasValue && _snapshot is not null && _snapshot.Packages.Any(p => p.Id == PackageQuery.Value))
        {
            _selectedPackageId = PackageQuery.Value;
        }

        var parsedAddOns = PackageModelQueryCodec.ParseAddOns(AddOnsQuery);
        foreach (var (offeringId, qty) in parsedAddOns)
        {
            _selectedAddOnQuantities[offeringId] = qty;
        }

        if (!string.IsNullOrWhiteSpace(NotesQuery))
        {
            _notes = NotesQuery.Trim();
        }

        _showResumeBanner = string.Equals(ResumeQuery, "1", StringComparison.Ordinal);
    }

    private void HandleEventDateChanged(ChangeEventArgs args)
    {
        var raw = args.Value?.ToString();
        _eventDate = DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : null;
    }

    private void ToggleSpace(Guid spaceId)
    {
        _selectedSpaceId = _selectedSpaceId == spaceId ? null : spaceId;
        _showGuidedSaveRegistration = false;
    }

    private void TogglePackage(Guid packageId)
    {
        _selectedPackageId = _selectedPackageId == packageId ? null : packageId;
        _showGuidedSaveRegistration = false;
    }

    private void ToggleAddOn(Guid offeringId, bool selected)
    {
        if (selected)
        {
            var currentQty = _selectedAddOnQuantities.TryGetValue(offeringId, out var existing) ? existing : 1;
            _selectedAddOnQuantities[offeringId] = Math.Max(1, currentQty);
        }
        else
        {
            _selectedAddOnQuantities.Remove(offeringId);
        }

        _showGuidedSaveRegistration = false;
    }

    private void UpdateAddOnQuantity(Guid offeringId, string? raw)
    {
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var qty) && qty >= 1)
        {
            _selectedAddOnQuantities[offeringId] = Math.Clamp(qty, 1, 100);
        }
    }

    private int CalculateOfferingSubtotalCents(PublicVendorCatalogOfferingDto offering, int quantity)
    {
        var calc = VendorOfferingPricingCalculator.Calculate(new OfferingPriceCalculationInput(
            PricingModel: offering.PricingModel,
            UnitPriceCents: offering.UnitPriceCents,
            Quantity: quantity,
            GuestCount: SafeGuestCount,
            DurationHours: SafeDurationHours,
            MinimumGuestCount: offering.MinimumGuestCount,
            MinimumChargeCents: offering.MinimumChargeCents));
        return calc.SubtotalCents;
    }

    private List<SavedPackageAddOnDto> GetSelectedAddOnBreakdown()
    {
        if (_vendorCatalog is null || _selectedAddOnQuantities.Count == 0)
        {
            return [];
        }

        var lines = new List<SavedPackageAddOnDto>();
        foreach (var offering in _vendorCatalog.Offerings)
        {
            if (!_selectedAddOnQuantities.TryGetValue(offering.OfferingId, out var qty) || qty <= 0)
            {
                continue;
            }

            lines.Add(new SavedPackageAddOnDto(
                OfferingId: offering.OfferingId,
                OfferingName: offering.Name,
                VendorDisplayName: offering.VendorDisplayName,
                Category: offering.Category,
                Quantity: qty,
                SubtotalCents: CalculateOfferingSubtotalCents(offering, qty)));
        }

        return lines;
    }

    private async Task HandleSavePackageAsync()
    {
        _errorMessage = null;
        _statusMessage = null;

        if (!_isAuthenticated)
        {
            _showGuidedSaveRegistration = true;
            return;
        }

        var modelerService = ServiceProvider.GetService<IPackageModelerService>();
        if (modelerService is null)
        {
            _errorMessage = "Package saving service is currently unavailable.";
            return;
        }

        _isSaving = true;
        try
        {
            var addOns = _selectedAddOnQuantities
                .Where(kv => kv.Value > 0)
                .Select(kv => new PackageAddOnSelectionInput(kv.Key, kv.Value))
                .ToList();

            var result = await modelerService.SaveModelAsync(
                new SavePackageModelRequest(
                    Name: _modelName,
                    EventDate: _eventDate,
                    EventType: _eventType,
                    GuestCount: SafeGuestCount,
                    EventDurationHours: SafeDurationHours,
                    IncludesAlcoholService: _includesAlcoholService,
                    SpaceId: _selectedSpaceId,
                    PackageId: _selectedPackageId,
                    VendorAddOns: addOns,
                    Notes: _notes),
                CancellationToken.None);

            if (!result.Succeeded || result.Value is null)
            {
                _errorMessage = result.ErrorMessage ?? "Unable to save your package estimate.";
                return;
            }

            _savedModel = result.Value;
            _showResumeBanner = false;
            _statusMessage = $"Saved \"{result.Value.Name}\" ({FormatCents(result.Value.EstimatedTotalCents)}) to your Customer Portal.";
        }
        finally
        {
            _isSaving = false;
        }
    }

    private string BuildReturnPath() =>
        PackageModelQueryCodec.BuildReturnPath(
            "/package-builder",
            new PackageModelDraftState(
                Name: _modelName,
                EventDate: _eventDate,
                EventType: _eventType,
                GuestCount: SafeGuestCount,
                EventDurationHours: SafeDurationHours,
                IncludesAlcoholService: _includesAlcoholService,
                SpaceId: _selectedSpaceId,
                PackageId: _selectedPackageId,
                AddOnQuantities: _selectedAddOnQuantities,
                Notes: _notes),
            resumeSave: true);

    private string BuildGuidedRegisterHref() =>
        AuthNavigationHelper.BuildRegisterUrl(BuildReturnPath());

    private string BuildGuidedLoginHref() =>
        AuthNavigationHelper.BuildLoginUrl(BuildReturnPath());

    private static string FormatCents(int cents) =>
        (cents / 100m).ToString("C2", CultureInfo.GetCultureInfo("en-US"));
}

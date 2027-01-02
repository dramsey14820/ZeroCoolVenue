using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public partial class VenueAdminEventSheet
{
    private const long MaxDiagramBytes = 10L * 1024 * 1024;

    [Parameter]
    public Guid ReservationId { get; set; }

    private EventSheetDetailDto? _sheet;
    private bool _busy;
    private string? _statusMessage;
    private string? _errorMessage;

    private TimeOnly _rentalStart = new(10, 0);
    private TimeOnly _rentalEnd = new(22, 0);
    private string? _allDayNotes;
    private int _finalGuestCount = 100;

    private string? _layoutNotes;
    private int? _tablesCount;
    private string? _tablesType;
    private int? _chairsCount;
    private string? _headTableStageNotes;

    private int _newItemDayOffset;
    private TimeOnly _newItemStart = new(16, 0);
    private int _newItemDurationMinutes = 60;
    private string _newItemTitle = string.Empty;
    private string _newItemCategory = TimelineCategories.Ceremony;
    private string _newItemOwnerType = TimelineOwnerTypes.Venue;
    private string? _newItemLocation;
    private string _newItemVisibility = TimelineVisibilities.Shared;
    private bool _newItemExclusive = true;

    private string _newContactName = string.Empty;
    private string _newContactRole = string.Empty;
    private string? _newContactPhone;
    private string _newContactVisibility = SheetContactVisibilities.VenueAndCouple;

    private readonly List<EventSheetTemplateSummaryDto> _templates = [];
    private Guid _selectedTemplateId;
    private TimeOnly _templateEventStart = new(16, 0);
    private string _templateApplyMode = EventSheetTemplateApplyModes.Append;
    private bool _confirmReplaceExistingItems;

    private string _newVendorName = string.Empty;
    private string _newVendorCategory = VendorCategories.Other;
    private string? _newVendorOffering;
    private string? _newVendorContactName;
    private string? _newVendorContactPhone;
    private string? _newVendorContactEmail;
    private TimeOnly? _newVendorArrival;
    private TimeOnly? _newVendorSetupReady;
    private TimeOnly? _newVendorTeardownStart;
    private TimeOnly? _newVendorDeparture;
    private string? _newVendorLoadInNotes;

    private Guid? _editingVendorId;
    private string? _editVendorName;
    private string? _editVendorCategory;
    private string? _editVendorOffering;
    private string? _editVendorContactName;
    private string? _editVendorContactPhone;
    private string? _editVendorContactEmail;
    private string _editVendorContactVisibility = SheetContactVisibilities.AllParticipants;
    private TimeOnly? _editVendorArrival;
    private TimeOnly? _editVendorSetupReady;
    private TimeOnly? _editVendorTeardownStart;
    private TimeOnly? _editVendorDeparture;
    private string? _editVendorLoadInNotes;

    private readonly Dictionary<string, string> _ackReasonDrafts = new(StringComparer.Ordinal);
    private readonly List<CoupleEditLinkSummaryDto> _coupleLinks = [];
    private string? _newCoupleLinkLabel;
    private CreatedCoupleEditLinkDto? _lastCreatedCoupleLink;

    private readonly List<ReadOnlyShareLinkSummaryDto> _readOnlyLinks = [];
    private string? _newReadOnlyLinkLabel;
    private CreatedReadOnlyShareLinkDto? _lastCreatedReadOnlyLink;

    private bool HasVendorService =>
        ServiceProvider.GetService(typeof(IEventSheetVendorService)) is IEventSheetVendorService;

    private bool HasConflictService =>
        ServiceProvider.GetService(typeof(IEventSheetConflictService)) is IEventSheetConflictService;

    private bool HasCoupleService =>
        ServiceProvider.GetService(typeof(IEventSheetCoupleService)) is IEventSheetCoupleService;

    private bool HasShareService =>
        ServiceProvider.GetService(typeof(IEventSheetShareService)) is IEventSheetShareService;

    private IReadOnlyList<EventSheetConflictWarningDto> ActiveWarnings =>
        _sheet?.Warnings ?? [];

    private IReadOnlyList<EventSheetConflictWarningDto> UnacknowledgedWarnings =>
        ActiveWarnings.Where(w => !w.IsAcknowledged).ToList();

    private IReadOnlyList<EventSheetConflictWarningDto> AcknowledgedWarnings =>
        ActiveWarnings.Where(w => w.IsAcknowledged).ToList();

    private bool RequiresReplaceConfirmation =>
        _sheet is not null
        && _sheet.TimelineItems.Count > 0
        && string.Equals(_templateApplyMode, EventSheetTemplateApplyModes.Replace, StringComparison.Ordinal);

    protected override async Task OnParametersSetAsync()
    {
        await LoadSheetAsync();
        await LoadTemplatesAsync();
        await LoadCoupleLinksAsync();
        await LoadReadOnlyLinksAsync();
    }

    private async Task LoadSheetAsync()
    {
        _errorMessage = null;
        var result = await EventSheetService.GetVenueSheetByReservationAsync(ReservationId, CancellationToken.None);
        if (result.Succeeded && result.Value is not null)
        {
            ApplySheet(result.Value);
        }
        else
        {
            _sheet = null;
            _errorMessage = result.ErrorMessage ?? "Unable to load event sheet.";
        }
    }

    private void ApplySheet(EventSheetDetailDto sheet)
    {
        _sheet = sheet;
        _rentalStart = sheet.RentalStartLocal;
        _rentalEnd = sheet.RentalEndLocal;
        _allDayNotes = sheet.AllDayNotes;
        _finalGuestCount = sheet.FinalGuestCount ?? sheet.BookedGuestCount ?? 100;
        _layoutNotes = sheet.LayoutNotes;
        _tablesCount = sheet.TablesCount;
        _tablesType = sheet.TablesType;
        _chairsCount = sheet.ChairsCount;
        _headTableStageNotes = sheet.HeadTableStageNotes;
    }

    private async Task HandleToggleFinalizeAsync()
    {
        if (_sheet is null)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var nextFinalized = !string.Equals(_sheet.State, EventSheetStates.Finalized, StringComparison.Ordinal);
            var result = await EventSheetService.SetFinalizedStateAsync(ReservationId, nextFinalized, CancellationToken.None);
            if (result.Succeeded && result.Value is not null)
            {
                ApplySheet(result.Value);
                _statusMessage = LocalizeState(result.Value.State);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to update sheet status.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleSaveHeaderAsync()
    {
        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = await EventSheetService.UpdateHeaderAsync(
                ReservationId,
                new UpdateEventSheetHeaderRequest(_rentalStart, _rentalEnd, _allDayNotes),
                CancellationToken.None);
            if (result.Succeeded && result.Value is not null)
            {
                ApplySheet(result.Value);
                _statusMessage = T(UiStringKeys.EventSheetSaveBtn);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to save rental window.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleSaveFinalGuestCountAsync()
    {
        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = await EventSheetService.UpdateFinalGuestCountAsync(
                ReservationId,
                new UpdateEventSheetFinalGuestCountRequest(_finalGuestCount),
                CancellationToken.None);
            if (result.Succeeded && result.Value is not null)
            {
                ApplySheet(result.Value);
                _statusMessage = T(UiStringKeys.EventSheetSaveBtn);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to update final guest count.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleSaveLayoutAsync()
    {
        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = await EventSheetService.UpdateLayoutAsync(
                ReservationId,
                new UpdateEventSheetLayoutRequest(
                    _layoutNotes,
                    _tablesCount,
                    _tablesType,
                    _chairsCount,
                    _headTableStageNotes,
                    _sheet?.PrimaryDiagram?.Caption),
                CancellationToken.None);
            if (result.Succeeded && result.Value is not null)
            {
                ApplySheet(result.Value);
                _statusMessage = T(UiStringKeys.EventSheetSaveBtn);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to save layout notes.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleAddTimelineItemAsync()
    {
        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = await EventSheetService.CreateTimelineItemAsync(
                ReservationId,
                new UpsertTimelineItemRequest(
                    DayOffset: _newItemDayOffset,
                    StartTimeLocal: _newItemStart,
                    DurationMinutes: _newItemDurationMinutes,
                    Title: _newItemTitle,
                    Category: _newItemCategory,
                    OwnerType: _newItemOwnerType,
                    OwnerVendorEntryId: null,
                    OwnerLabel: null,
                    Location: _newItemLocation,
                    Notes: null,
                    Visibility: _newItemVisibility,
                    IsExclusive: _newItemExclusive),
                CancellationToken.None);

            if (result.Succeeded)
            {
                _newItemTitle = string.Empty;
                _newItemLocation = null;
                await LoadSheetAsync();
                _statusMessage = T(UiStringKeys.EventSheetAddTimelineItemBtn);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to add timeline item.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleReorderItemAsync(Guid itemId, string direction)
    {
        _busy = true;
        _errorMessage = null;
        try
        {
            var result = await EventSheetService.ReorderTimelineItemAsync(
                ReservationId,
                itemId,
                new ReorderTimelineItemRequest(direction),
                CancellationToken.None);
            if (result.Succeeded && result.Value is not null)
            {
                ApplySheet(result.Value);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to reorder timeline item.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleDuplicateItemAsync(Guid itemId)
    {
        _busy = true;
        _errorMessage = null;
        try
        {
            var result = await EventSheetService.DuplicateTimelineItemAsync(ReservationId, itemId, CancellationToken.None);
            if (result.Succeeded)
            {
                await LoadSheetAsync();
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to duplicate timeline item.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleDeleteItemAsync(Guid itemId)
    {
        _busy = true;
        _errorMessage = null;
        try
        {
            var result = await EventSheetService.DeleteTimelineItemAsync(ReservationId, itemId, CancellationToken.None);
            if (result.Succeeded)
            {
                await LoadSheetAsync();
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to delete timeline item.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleUploadDiagramAsync(InputFileChangeEventArgs args)
    {
        var file = args.File;
        if (file is null)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var isPrimary = _sheet?.PrimaryDiagram is null;
            await using var stream = file.OpenReadStream(MaxDiagramBytes);
            var result = await EventSheetService.UploadDiagramAsync(
                ReservationId,
                new UploadSheetDiagramRequest(file.Name, file.ContentType, file.Size, Caption: null, IsPrimary: isPrimary),
                stream,
                CancellationToken.None);
            if (result.Succeeded && result.Value is not null)
            {
                ApplySheet(result.Value);
                _statusMessage = T(UiStringKeys.EventSheetUploadDiagramBtn);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to upload diagram.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleRemoveDiagramAsync(Guid mediaId)
    {
        _busy = true;
        _errorMessage = null;
        try
        {
            var result = await EventSheetService.RemoveDiagramAsync(ReservationId, mediaId, CancellationToken.None);
            if (result.Succeeded && result.Value is not null)
            {
                ApplySheet(result.Value);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to remove diagram.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleAddContactAsync()
    {
        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var sortOrder = _sheet?.Contacts.Count ?? 0;
            var result = await EventSheetService.UpsertContactAsync(
                ReservationId,
                null,
                new UpsertSheetContactRequest(
                    OwnerType: TimelineOwnerTypes.Venue,
                    RoleLabel: _newContactRole,
                    Name: _newContactName,
                    Phone: _newContactPhone,
                    Email: null,
                    Visibility: _newContactVisibility,
                    SortOrder: sortOrder),
                CancellationToken.None);
            if (result.Succeeded)
            {
                _newContactName = string.Empty;
                _newContactRole = string.Empty;
                _newContactPhone = null;
                await LoadSheetAsync();
                _statusMessage = T(UiStringKeys.EventSheetAddContactBtn);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to add contact.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleDeleteContactAsync(Guid contactId)
    {
        _busy = true;
        _errorMessage = null;
        try
        {
            var result = await EventSheetService.DeleteContactAsync(ReservationId, contactId, CancellationToken.None);
            if (result.Succeeded)
            {
                await LoadSheetAsync();
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to delete contact.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private string T(string key) => ServiceProvider.LocalizeUi(key);

    private async Task LoadTemplatesAsync()
    {
        if (ServiceProvider.GetService(typeof(IEventSheetTemplateService)) is not IEventSheetTemplateService templateService)
        {
            return;
        }

        var result = await templateService.GetTemplatesAsync(CancellationToken.None);
        if (result.Succeeded && result.Value is not null)
        {
            _templates.Clear();
            _templates.AddRange(result.Value);
            if (_selectedTemplateId == Guid.Empty && _templates.Count > 0)
            {
                _selectedTemplateId = _templates[0].Id;
            }
        }
    }

    private async Task HandleApplyTemplateAsync()
    {
        if (_selectedTemplateId == Guid.Empty
            || ServiceProvider.GetService(typeof(IEventSheetTemplateService)) is not IEventSheetTemplateService templateService)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = await templateService.ApplyTemplateToSheetAsync(
                ReservationId,
                new ApplyEventSheetTemplateRequest(
                    TemplateId: _selectedTemplateId,
                    EventStartLocal: _templateEventStart,
                    Mode: _templateApplyMode,
                    ConfirmReplaceExistingItems: _confirmReplaceExistingItems),
                CancellationToken.None);

            if (result.Succeeded && result.Value is not null)
            {
                ApplySheet(result.Value);
                _confirmReplaceExistingItems = false;
                _statusMessage = T(UiStringKeys.EventSheetTemplatesApplyBtn);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to apply event template.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private string ResolveTemplateName(string fallbackName, string? localizationKey) =>
        !string.IsNullOrWhiteSpace(localizationKey) ? T(localizationKey) : fallbackName;

    private string ResolveTimelineTitle(EventSheetTimelineItemDto item) =>
        !string.IsNullOrWhiteSpace(item.TitleLocalizationKey) ? T(item.TitleLocalizationKey) : item.Title;

    private static string FormatOptionalTime(TimeOnly? value) =>
        value.HasValue ? value.Value.ToString("HH:mm", CultureInfo.InvariantCulture) : "—";

    private void BeginEditVendor(EventSheetVendorEntrySummaryDto vendor)
    {
        _editingVendorId = vendor.Id;
        _editVendorName = vendor.VendorNameSnapshot;
        _editVendorCategory = vendor.CategorySnapshot;
        _editVendorOffering = vendor.OfferingNameSnapshot;
        _editVendorContactName = vendor.DayOfContactName;
        _editVendorContactPhone = vendor.DayOfContactPhone;
        _editVendorContactEmail = vendor.DayOfContactEmail;
        _editVendorContactVisibility = vendor.ContactVisibility;
        _editVendorArrival = vendor.ArrivalLocal;
        _editVendorSetupReady = vendor.SetupReadyLocal;
        _editVendorTeardownStart = vendor.TeardownStartLocal;
        _editVendorDeparture = vendor.DepartureLocal;
        _editVendorLoadInNotes = vendor.LoadInNotes;
    }

    private void CancelEditVendor() => _editingVendorId = null;

    private async Task HandleAddManualVendorAsync()
    {
        if (ServiceProvider.GetService(typeof(IEventSheetVendorService)) is not IEventSheetVendorService vendorService)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = await vendorService.CreateManualVendorEntryAsync(
                ReservationId,
                new CreateManualVendorEntryRequest(
                    VendorName: _newVendorName,
                    Category: _newVendorCategory,
                    OfferingName: _newVendorOffering,
                    DayOfContactName: _newVendorContactName,
                    DayOfContactPhone: _newVendorContactPhone,
                    DayOfContactEmail: _newVendorContactEmail,
                    ContactVisibility: SheetContactVisibilities.AllParticipants,
                    ArrivalLocal: _newVendorArrival,
                    SetupReadyLocal: _newVendorSetupReady,
                    TeardownStartLocal: _newVendorTeardownStart,
                    DepartureLocal: _newVendorDeparture,
                    LoadInNotes: _newVendorLoadInNotes),
                CancellationToken.None);

            if (result.Succeeded)
            {
                _newVendorName = string.Empty;
                _newVendorOffering = null;
                _newVendorContactName = null;
                _newVendorContactPhone = null;
                _newVendorContactEmail = null;
                _newVendorArrival = null;
                _newVendorSetupReady = null;
                _newVendorTeardownStart = null;
                _newVendorDeparture = null;
                _newVendorLoadInNotes = null;
                await LoadSheetAsync();
                _statusMessage = T(UiStringKeys.EventSheetVendorsAddBtn);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to add manual vendor.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleSaveVendorEditAsync()
    {
        if (!_editingVendorId.HasValue
            || ServiceProvider.GetService(typeof(IEventSheetVendorService)) is not IEventSheetVendorService vendorService)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = await vendorService.UpdateVendorEntryAsync(
                ReservationId,
                _editingVendorId.Value,
                new UpdateVendorEntryRequest(
                    VendorName: _editVendorName,
                    Category: _editVendorCategory,
                    OfferingName: _editVendorOffering,
                    DayOfContactName: _editVendorContactName,
                    DayOfContactPhone: _editVendorContactPhone,
                    DayOfContactEmail: _editVendorContactEmail,
                    ContactVisibility: _editVendorContactVisibility,
                    ArrivalLocal: _editVendorArrival,
                    SetupReadyLocal: _editVendorSetupReady,
                    TeardownStartLocal: _editVendorTeardownStart,
                    DepartureLocal: _editVendorDeparture,
                    LoadInNotes: _editVendorLoadInNotes),
                CancellationToken.None);

            if (result.Succeeded)
            {
                _editingVendorId = null;
                await LoadSheetAsync();
                _statusMessage = T(UiStringKeys.EventSheetSaveBtn);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to update vendor entry.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleDeleteManualVendorAsync(Guid vendorEntryId)
    {
        if (ServiceProvider.GetService(typeof(IEventSheetVendorService)) is not IEventSheetVendorService vendorService)
        {
            return;
        }

        _busy = true;
        _errorMessage = null;
        try
        {
            var result = await vendorService.DeleteManualVendorEntryAsync(
                ReservationId,
                vendorEntryId,
                CancellationToken.None);

            if (result.Succeeded)
            {
                if (_editingVendorId == vendorEntryId)
                {
                    _editingVendorId = null;
                }

                await LoadSheetAsync();
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to delete vendor entry.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private static string GetWarningKey(EventSheetConflictWarningDto warning) =>
        $"{warning.Code}:{warning.Fingerprint}";

    private string GetAckReasonDraft(string key) =>
        _ackReasonDrafts.TryGetValue(key, out var value) ? value : string.Empty;

    private void SetAckReasonDraft(string key, string? value)
    {
        _ackReasonDrafts[key] = value ?? string.Empty;
    }

    private async Task HandleAcknowledgeWarningAsync(EventSheetConflictWarningDto warning)
    {
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        if (ServiceProvider.GetService(typeof(IEventSheetConflictService)) is not IEventSheetConflictService conflictService)
        {
            return;
        }

        var key = GetWarningKey(warning);
        var reason = GetAckReasonDraft(key).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            _errorMessage = "A reason is required to acknowledge a conflict warning.";
            return;
        }

        _busy = true;
        _errorMessage = null;
        _statusMessage = null;
        try
        {
            var result = await conflictService.AcknowledgeWarningAsync(
                ReservationId,
                new AcknowledgeWarningRequest(warning.Code, warning.Fingerprint, reason),
                CancellationToken.None);

            if (result.Succeeded)
            {
                _ackReasonDrafts.Remove(key);
                await LoadSheetAsync();
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to acknowledge warning.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task LoadCoupleLinksAsync()
    {
        if (ServiceProvider.GetService(typeof(IEventSheetCoupleService)) is not IEventSheetCoupleService coupleService)
        {
            return;
        }

        var result = await coupleService.GetCoupleEditLinksAsync(ReservationId, CancellationToken.None);
        _coupleLinks.Clear();
        if (result.Succeeded && result.Value is not null)
        {
            _coupleLinks.AddRange(result.Value);
        }
    }

    private async Task HandleCreateCoupleEditLinkAsync()
    {
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        if (ServiceProvider.GetService(typeof(IEventSheetCoupleService)) is not IEventSheetCoupleService coupleService)
        {
            return;
        }

        _busy = true;
        _errorMessage = null;
        _statusMessage = null;
        try
        {
            var result = await coupleService.CreateCoupleEditLinkAsync(
                ReservationId,
                new CreateCoupleEditLinkRequest(_newCoupleLinkLabel),
                CancellationToken.None);

            if (result.Succeeded && result.Value is not null)
            {
                _lastCreatedCoupleLink = result.Value;
                _newCoupleLinkLabel = null;
                await LoadCoupleLinksAsync();
                _statusMessage = "Couple Edit Link created.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to create Couple Edit Link.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleRevokeCoupleEditLinkAsync(Guid linkId)
    {
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        if (ServiceProvider.GetService(typeof(IEventSheetCoupleService)) is not IEventSheetCoupleService coupleService)
        {
            return;
        }

        _busy = true;
        _errorMessage = null;
        _statusMessage = null;
        try
        {
            var result = await coupleService.RevokeCoupleEditLinkAsync(ReservationId, linkId, CancellationToken.None);
            if (result.Succeeded)
            {
                await LoadCoupleLinksAsync();
                _statusMessage = "Couple Edit Link revoked.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to revoke Couple Edit Link.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task LoadReadOnlyLinksAsync()
    {
        if (ServiceProvider.GetService(typeof(IEventSheetShareService)) is not IEventSheetShareService shareService)
        {
            return;
        }

        var result = await shareService.GetVenueReadOnlyLinksAsync(ReservationId, CancellationToken.None);
        _readOnlyLinks.Clear();
        if (result.Succeeded && result.Value is not null)
        {
            _readOnlyLinks.AddRange(result.Value);
        }
    }

    private async Task HandleCreateReadOnlyLinkAsync()
    {
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        if (ServiceProvider.GetService(typeof(IEventSheetShareService)) is not IEventSheetShareService shareService)
        {
            return;
        }

        _busy = true;
        _errorMessage = null;
        _statusMessage = null;
        try
        {
            var result = await shareService.CreateVenueReadOnlyLinkAsync(
                ReservationId,
                new CreateReadOnlyShareLinkRequest(_newReadOnlyLinkLabel),
                CancellationToken.None);

            if (result.Succeeded && result.Value is not null)
            {
                _lastCreatedReadOnlyLink = result.Value;
                _newReadOnlyLinkLabel = null;
                await LoadReadOnlyLinksAsync();
                _statusMessage = "Read-Only Share Link created.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to create Read-Only Share Link.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleRegenerateReadOnlyLinkAsync(Guid linkId)
    {
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        if (ServiceProvider.GetService(typeof(IEventSheetShareService)) is not IEventSheetShareService shareService)
        {
            return;
        }

        _busy = true;
        _errorMessage = null;
        _statusMessage = null;
        try
        {
            var result = await shareService.RegenerateVenueReadOnlyLinkAsync(ReservationId, linkId, CancellationToken.None);
            if (result.Succeeded && result.Value is not null)
            {
                _lastCreatedReadOnlyLink = result.Value;
                await LoadReadOnlyLinksAsync();
                _statusMessage = "Read-Only Share Link regenerated.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to regenerate Read-Only Share Link.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleRevokeReadOnlyLinkAsync(Guid linkId)
    {
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        if (ServiceProvider.GetService(typeof(IEventSheetShareService)) is not IEventSheetShareService shareService)
        {
            return;
        }

        _busy = true;
        _errorMessage = null;
        _statusMessage = null;
        try
        {
            var result = await shareService.RevokeVenueReadOnlyLinkAsync(ReservationId, linkId, CancellationToken.None);
            if (result.Succeeded)
            {
                await LoadReadOnlyLinksAsync();
                _statusMessage = "Read-Only Share Link revoked.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to revoke Read-Only Share Link.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private string TFormat(string key, params object[] args) => ServiceProvider.LocalizeUiFormat(key, args);

    private string LocalizeState(string state) => state switch
    {
        EventSheetStates.Finalized => T(UiStringKeys.EventSheetStateFinalized),
        EventSheetStates.Archived => T(UiStringKeys.EventSheetStateArchived),
        _ => T(UiStringKeys.EventSheetStateDraft)
    };

    private string LocalizeCategory(string category) => category switch
    {
        TimelineCategories.LoadIn => T(UiStringKeys.EventSheetCategoryLoadIn),
        TimelineCategories.Setup => T(UiStringKeys.EventSheetCategorySetup),
        TimelineCategories.Ceremony => T(UiStringKeys.EventSheetCategoryCeremony),
        TimelineCategories.Reception => T(UiStringKeys.EventSheetCategoryReception),
        TimelineCategories.MealService => T(UiStringKeys.EventSheetCategoryMealService),
        TimelineCategories.Entertainment => T(UiStringKeys.EventSheetCategoryEntertainment),
        TimelineCategories.Teardown => T(UiStringKeys.EventSheetCategoryTeardown),
        _ => T(UiStringKeys.EventSheetCategoryOther)
    };

    private string LocalizeOwner(string ownerType) => ownerType switch
    {
        TimelineOwnerTypes.Venue => T(UiStringKeys.EventSheetOwnerVenue),
        TimelineOwnerTypes.Couple => T(UiStringKeys.EventSheetOwnerCouple),
        TimelineOwnerTypes.Vendor => T(UiStringKeys.EventSheetOwnerVendor),
        _ => T(UiStringKeys.EventSheetOwnerOther)
    };

    private string LocalizeContactVisibility(string visibility) => visibility switch
    {
        SheetContactVisibilities.VenueOnly => T(UiStringKeys.EventSheetContactVisVenueOnly),
        SheetContactVisibilities.VenueAndCouple => T(UiStringKeys.EventSheetContactVisVenueCouple),
        SheetContactVisibilities.AllParticipants => T(UiStringKeys.EventSheetContactVisAllParticipants),
        SheetContactVisibilities.Shareable => T(UiStringKeys.EventSheetContactVisShareable),
        _ => visibility
    };
}

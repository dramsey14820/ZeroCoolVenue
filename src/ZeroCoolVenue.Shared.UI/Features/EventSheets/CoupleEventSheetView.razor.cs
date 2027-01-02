using Microsoft.AspNetCore.Components;
using ZeroCoolVenue.Shared.UI.Features.Localization;

namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public partial class CoupleEventSheetView
{
    [Parameter]
    public Guid? ReservationId { get; set; }

    [Parameter]
    public string? CoupleToken { get; set; }

    private CoupleEventSheetViewDto? _sheet;
    private bool _busy;
    private string? _statusMessage;
    private string? _errorMessage;

    private int _finalGuestCount = 100;
    private string? _layoutNotes;
    private string? _headTableStageNotes;

    private Guid? _editingItemId;
    private int _itemDayOffset;
    private TimeOnly _itemStart = new(16, 0);
    private int _itemDurationMinutes = 30;
    private string _itemTitle = string.Empty;
    private string _itemCategory = TimelineCategories.Ceremony;
    private string? _itemLocation;
    private string? _itemNotes;

    private string _newContactName = string.Empty;
    private string _newContactRole = string.Empty;
    private string? _newContactPhone;
    private string _newContactVisibility = SheetContactVisibilities.VenueAndCouple;

    private readonly List<ReadOnlyShareLinkSummaryDto> _readOnlyLinks = [];
    private string? _newReadOnlyLinkLabel;
    private CreatedReadOnlyShareLinkDto? _lastCreatedReadOnlyLink;

    private bool IsTokenAccess => !string.IsNullOrWhiteSpace(CoupleToken);

    private bool HasShareService =>
        ServiceProvider.GetService(typeof(IEventSheetShareService)) is IEventSheetShareService;

    private bool IsSheetArchived =>
        _sheet is not null && string.Equals(_sheet.State, EventSheetStates.Archived, StringComparison.Ordinal);

    protected override async Task OnParametersSetAsync()
    {
        await LoadAsync();
        if (_sheet is not null)
        {
            await LoadReadOnlyLinksAsync();
        }
    }

    private async Task LoadAsync()
    {
        _errorMessage = null;
        EventSheetResult<CoupleEventSheetViewDto> result;

        if (IsTokenAccess)
        {
            result = await CoupleService.GetByTokenAsync(CoupleToken!, CancellationToken.None);
        }
        else if (ReservationId.HasValue && ReservationId.Value != Guid.Empty)
        {
            result = await CoupleService.GetAsCustomerAsync(ReservationId.Value, CancellationToken.None);
        }
        else
        {
            _sheet = null;
            _errorMessage = "Event sheet reference is missing.";
            return;
        }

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

    private void ApplySheet(CoupleEventSheetViewDto dto)
    {
        _sheet = dto;
        _finalGuestCount = dto.FinalGuestCount ?? dto.BookedGuestCount ?? 100;
        _layoutNotes = dto.LayoutNotes;
        _headTableStageNotes = dto.HeadTableStageNotes;
    }

    private async Task HandleSaveFinalGuestCountAsync()
    {
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var req = new UpdateEventSheetFinalGuestCountRequest(_finalGuestCount);
            var result = IsTokenAccess
                ? await CoupleService.UpdateFinalGuestCountByTokenAsync(CoupleToken!, req, CancellationToken.None)
                : await CoupleService.UpdateFinalGuestCountAsCustomerAsync(_sheet.ReservationId, req, CancellationToken.None);

            if (result.Succeeded && result.Value is not null)
            {
                ApplySheet(result.Value);
                _statusMessage = "Final guest count updated.";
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

    private async Task HandleSaveLayoutNotesAsync()
    {
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var req = new CoupleUpdateLayoutNotesRequest(_layoutNotes, _headTableStageNotes);
            var result = IsTokenAccess
                ? await CoupleService.UpdateLayoutNotesByTokenAsync(CoupleToken!, req, CancellationToken.None)
                : await CoupleService.UpdateLayoutNotesAsCustomerAsync(_sheet.ReservationId, req, CancellationToken.None);

            if (result.Succeeded && result.Value is not null)
            {
                ApplySheet(result.Value);
                _statusMessage = "Layout wishes saved.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to save layout wishes.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private void BeginEditTimelineItem(CoupleTimelineItemDto item)
    {
        _editingItemId = item.Id;
        _itemDayOffset = item.DayOffset;
        _itemStart = item.StartTimeLocal;
        _itemDurationMinutes = item.DurationMinutes;
        _itemTitle = item.Title;
        _itemCategory = item.Category;
        _itemLocation = item.Location;
        _itemNotes = item.Notes;
    }

    private void CancelEditTimelineItem()
    {
        _editingItemId = null;
        _itemDayOffset = 0;
        _itemStart = new TimeOnly(16, 0);
        _itemDurationMinutes = 30;
        _itemTitle = string.Empty;
        _itemCategory = TimelineCategories.Ceremony;
        _itemLocation = null;
        _itemNotes = null;
    }

    private async Task HandleSaveTimelineItemAsync()
    {
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var req = new CoupleUpsertTimelineItemRequest(
                DayOffset: _itemDayOffset,
                StartTimeLocal: _itemStart,
                DurationMinutes: _itemDurationMinutes,
                Title: _itemTitle,
                Category: _itemCategory,
                OwnerLabel: _sheet.CustomerName,
                Location: _itemLocation,
                Notes: _itemNotes,
                IsExclusive: false);

            EventSheetResult<CoupleTimelineItemDto> result;
            if (_editingItemId.HasValue)
            {
                result = IsTokenAccess
                    ? await CoupleService.UpdateTimelineItemByTokenAsync(CoupleToken!, _editingItemId.Value, req, CancellationToken.None)
                    : await CoupleService.UpdateTimelineItemAsCustomerAsync(_sheet.ReservationId, _editingItemId.Value, req, CancellationToken.None);
            }
            else
            {
                result = IsTokenAccess
                    ? await CoupleService.CreateTimelineItemByTokenAsync(CoupleToken!, req, CancellationToken.None)
                    : await CoupleService.CreateTimelineItemAsCustomerAsync(_sheet.ReservationId, req, CancellationToken.None);
            }

            if (result.Succeeded)
            {
                var wasEdit = _editingItemId.HasValue;
                CancelEditTimelineItem();
                await LoadAsync();
                _statusMessage = wasEdit ? "Timeline item updated." : "Timeline item added.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to save timeline item.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleDeleteTimelineItemAsync(Guid itemId)
    {
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = IsTokenAccess
                ? await CoupleService.DeleteTimelineItemByTokenAsync(CoupleToken!, itemId, CancellationToken.None)
                : await CoupleService.DeleteTimelineItemAsCustomerAsync(_sheet.ReservationId, itemId, CancellationToken.None);

            if (result.Succeeded)
            {
                if (_editingItemId == itemId)
                {
                    CancelEditTimelineItem();
                }

                await LoadAsync();
                _statusMessage = "Timeline item removed.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to remove timeline item.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleAddContactAsync()
    {
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var req = new CoupleUpsertContactRequest(
                RoleLabel: _newContactRole,
                Name: _newContactName,
                Phone: _newContactPhone,
                Email: null,
                Visibility: _newContactVisibility,
                SortOrder: _sheet.Contacts.Count);

            var result = IsTokenAccess
                ? await CoupleService.UpsertContactByTokenAsync(CoupleToken!, null, req, CancellationToken.None)
                : await CoupleService.UpsertContactAsCustomerAsync(_sheet.ReservationId, null, req, CancellationToken.None);

            if (result.Succeeded)
            {
                _newContactName = string.Empty;
                _newContactRole = string.Empty;
                _newContactPhone = null;
                await LoadAsync();
                _statusMessage = "Contact added.";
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
        if (_sheet is null || !_sheet.CanEdit)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = IsTokenAccess
                ? await CoupleService.DeleteContactByTokenAsync(CoupleToken!, contactId, CancellationToken.None)
                : await CoupleService.DeleteContactAsCustomerAsync(_sheet.ReservationId, contactId, CancellationToken.None);

            if (result.Succeeded)
            {
                await LoadAsync();
                _statusMessage = "Contact removed.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to remove contact.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task LoadReadOnlyLinksAsync()
    {
        if (_sheet is null
            || ServiceProvider.GetService(typeof(IEventSheetShareService)) is not IEventSheetShareService shareService)
        {
            return;
        }

        var result = IsTokenAccess
            ? await shareService.GetCoupleReadOnlyLinksByTokenAsync(CoupleToken!, CancellationToken.None)
            : await shareService.GetCoupleReadOnlyLinksAsCustomerAsync(_sheet.ReservationId, CancellationToken.None);

        _readOnlyLinks.Clear();
        if (result.Succeeded && result.Value is not null)
        {
            _readOnlyLinks.AddRange(result.Value);
        }
    }

    private async Task HandleCreateReadOnlyLinkAsync()
    {
        if (_sheet is null || IsSheetArchived
            || ServiceProvider.GetService(typeof(IEventSheetShareService)) is not IEventSheetShareService shareService)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var req = new CreateReadOnlyShareLinkRequest(_newReadOnlyLinkLabel);
            var result = IsTokenAccess
                ? await shareService.CreateCoupleReadOnlyLinkByTokenAsync(CoupleToken!, req, CancellationToken.None)
                : await shareService.CreateCoupleReadOnlyLinkAsCustomerAsync(_sheet.ReservationId, req, CancellationToken.None);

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
        if (_sheet is null || IsSheetArchived
            || ServiceProvider.GetService(typeof(IEventSheetShareService)) is not IEventSheetShareService shareService)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = IsTokenAccess
                ? await shareService.RegenerateCoupleReadOnlyLinkByTokenAsync(CoupleToken!, linkId, CancellationToken.None)
                : await shareService.RegenerateCoupleReadOnlyLinkAsCustomerAsync(_sheet.ReservationId, linkId, CancellationToken.None);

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
        if (_sheet is null
            || ServiceProvider.GetService(typeof(IEventSheetShareService)) is not IEventSheetShareService shareService)
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = IsTokenAccess
                ? await shareService.RevokeCoupleReadOnlyLinkByTokenAsync(CoupleToken!, linkId, CancellationToken.None)
                : await shareService.RevokeCoupleReadOnlyLinkAsCustomerAsync(_sheet.ReservationId, linkId, CancellationToken.None);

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

    private string ResolveItemTitle(CoupleTimelineItemDto item) =>
        !string.IsNullOrWhiteSpace(item.TitleLocalizationKey)
            ? T(item.TitleLocalizationKey)
            : item.Title;

    private string T(string key) => ServiceProvider.LocalizeUi(key);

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
        SheetContactVisibilities.VenueAndCouple => T(UiStringKeys.EventSheetContactVisVenueCouple),
        SheetContactVisibilities.AllParticipants => T(UiStringKeys.EventSheetContactVisAllParticipants),
        SheetContactVisibilities.Shareable => T(UiStringKeys.EventSheetContactVisShareable),
        _ => visibility
    };
}

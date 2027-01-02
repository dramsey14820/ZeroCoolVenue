using Microsoft.AspNetCore.Components;
using ZeroCoolVenue.Shared.UI.Features.Localization;

namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public partial class VendorEventSheet
{
    [Parameter]
    public Guid ReservationId { get; set; }

    private VendorEventSheetViewDto? _sheet;
    private bool _busy;
    private string? _statusMessage;
    private string? _errorMessage;
    private readonly Dictionary<Guid, VendorEntryDraft> _drafts = [];

    protected override async Task OnParametersSetAsync()
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        _errorMessage = null;
        var result = await VendorViewService.GetVendorSheetAsync(ReservationId, CancellationToken.None);
        if (result.Succeeded && result.Value is not null)
        {
            _sheet = result.Value;
            _drafts.Clear();
            foreach (var entry in _sheet.OwnVendorEntries)
            {
                _drafts[entry.Id] = VendorEntryDraft.FromDto(entry);
            }
        }
        else
        {
            _sheet = null;
            _errorMessage = result.ErrorMessage ?? "Unable to load vendor event sheet.";
        }
    }

    private VendorEntryDraft GetOrCreateDraft(VendorOwnEntryDto entry)
    {
        if (!_drafts.TryGetValue(entry.Id, out var draft))
        {
            draft = VendorEntryDraft.FromDto(entry);
            _drafts[entry.Id] = draft;
        }

        return draft;
    }

    private async Task HandleSaveOwnEntryAsync(Guid vendorEntryId)
    {
        if (_sheet is null || !_sheet.CanEditOwnEntries || !_drafts.TryGetValue(vendorEntryId, out var draft))
        {
            return;
        }

        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = await VendorViewService.UpdateOwnVendorEntryAsync(
                ReservationId,
                vendorEntryId,
                new VendorUpdateOwnEntryRequest(
                    ArrivalDayOffset: draft.ArrivalDayOffset,
                    ArrivalLocal: draft.ArrivalLocal,
                    SetupReadyDayOffset: draft.SetupReadyDayOffset,
                    SetupReadyLocal: draft.SetupReadyLocal,
                    TeardownStartDayOffset: draft.TeardownStartDayOffset,
                    TeardownStartLocal: draft.TeardownStartLocal,
                    DepartureDayOffset: draft.DepartureDayOffset,
                    DepartureLocal: draft.DepartureLocal,
                    LoadInNotes: draft.LoadInNotes,
                    DayOfContactName: draft.DayOfContactName,
                    DayOfContactPhone: draft.DayOfContactPhone,
                    DayOfContactEmail: draft.DayOfContactEmail,
                    ContactVisibility: draft.ContactVisibility),
                CancellationToken.None);

            if (result.Succeeded)
            {
                await LoadAsync();
                _statusMessage = "Your vendor timing and day-of details have been saved.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to save vendor details.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private string ResolveItemTitle(VendorTimelineItemDto item) =>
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
        SheetContactVisibilities.AllParticipants => T(UiStringKeys.EventSheetContactVisAllParticipants),
        SheetContactVisibilities.Shareable => T(UiStringKeys.EventSheetContactVisShareable),
        _ => visibility
    };

    private sealed class VendorEntryDraft
    {
        public int ArrivalDayOffset { get; set; }
        public TimeOnly? ArrivalLocal { get; set; }
        public int SetupReadyDayOffset { get; set; }
        public TimeOnly? SetupReadyLocal { get; set; }
        public int TeardownStartDayOffset { get; set; }
        public TimeOnly? TeardownStartLocal { get; set; }
        public int DepartureDayOffset { get; set; }
        public TimeOnly? DepartureLocal { get; set; }
        public string? LoadInNotes { get; set; }
        public string? DayOfContactName { get; set; }
        public string? DayOfContactPhone { get; set; }
        public string? DayOfContactEmail { get; set; }
        public string ContactVisibility { get; set; } = SheetContactVisibilities.AllParticipants;

        public static VendorEntryDraft FromDto(VendorOwnEntryDto dto) => new()
        {
            ArrivalDayOffset = dto.ArrivalDayOffset,
            ArrivalLocal = dto.ArrivalLocal,
            SetupReadyDayOffset = dto.SetupReadyDayOffset,
            SetupReadyLocal = dto.SetupReadyLocal,
            TeardownStartDayOffset = dto.TeardownStartDayOffset,
            TeardownStartLocal = dto.TeardownStartLocal,
            DepartureDayOffset = dto.DepartureDayOffset,
            DepartureLocal = dto.DepartureLocal,
            LoadInNotes = dto.LoadInNotes,
            DayOfContactName = dto.DayOfContactName,
            DayOfContactPhone = dto.DayOfContactPhone,
            DayOfContactEmail = dto.DayOfContactEmail,
            ContactVisibility = SheetContactVisibilities.IsVisibleToVendor(dto.ContactVisibility)
                ? dto.ContactVisibility
                : SheetContactVisibilities.AllParticipants
        };
    }
}

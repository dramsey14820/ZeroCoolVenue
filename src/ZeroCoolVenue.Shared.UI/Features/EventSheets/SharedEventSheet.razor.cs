using Microsoft.AspNetCore.Components;
using ZeroCoolVenue.Shared.UI.Features.Localization;

namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public partial class SharedEventSheet
{
    [Parameter]
    public string Token { get; set; } = string.Empty;

    private ReadOnlyEventSheetViewDto? _sheet;
    private string? _errorMessage;

    protected override async Task OnParametersSetAsync()
    {
        _errorMessage = null;
        if (string.IsNullOrWhiteSpace(Token))
        {
            _sheet = null;
            _errorMessage = "This read-only event sheet link is invalid, expired, or has been revoked.";
            return;
        }

        var result = await ShareService.GetReadOnlySheetByTokenAsync(Token, CancellationToken.None);
        if (result.Succeeded && result.Value is not null)
        {
            _sheet = result.Value;
        }
        else
        {
            _sheet = null;
            _errorMessage = result.ErrorMessage ?? "This read-only event sheet link is invalid, expired, or has been revoked.";
        }
    }

    private string ResolveItemTitle(ReadOnlyTimelineItemDto item) =>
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
}

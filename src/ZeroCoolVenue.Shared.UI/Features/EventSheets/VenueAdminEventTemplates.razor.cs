using ZeroCoolVenue.Shared.UI.Features.Localization;

namespace ZeroCoolVenue.Shared.UI.Features.EventSheets;

public partial class VenueAdminEventTemplates
{
    private readonly List<EventSheetTemplateSummaryDto> _platformSeeds = [];
    private readonly List<EventSheetTemplateSummaryDto> _venueTemplates = [];
    private readonly List<TemplateItemEditModel> _editorItems = [];

    private bool _busy;
    private bool _canEditVenueTemplates = true;
    private string? _statusMessage;
    private string? _errorMessage;

    private Guid? _editingTemplateId;
    private string _editorName = string.Empty;
    private string _editorEventType = EventTemplateTypes.Custom;
    private string? _editorLayoutNotes;

    protected override async Task OnInitializedAsync()
    {
        await LoadTemplatesAsync();
    }

    private async Task LoadTemplatesAsync()
    {
        _errorMessage = null;
        var result = await TemplateService.GetTemplatesAsync(CancellationToken.None);
        if (!result.Succeeded || result.Value is null)
        {
            _errorMessage = result.ErrorMessage ?? "Unable to load event templates.";
            return;
        }

        _platformSeeds.Clear();
        _venueTemplates.Clear();
        foreach (var tpl in result.Value)
        {
            if (tpl.IsPlatformSeed)
            {
                _platformSeeds.Add(tpl);
            }
            else
            {
                _venueTemplates.Add(tpl);
            }
        }

        if (_venueTemplates.Count > 0)
        {
            _canEditVenueTemplates = _venueTemplates.Any(t => t.CanEdit);
        }
    }

    private void BeginCreateNew()
    {
        _editingTemplateId = null;
        _editorName = string.Empty;
        _editorEventType = EventTemplateTypes.Custom;
        _editorLayoutNotes = null;
        _editorItems.Clear();
        _statusMessage = null;
        _errorMessage = null;
    }

    private void AddEditorItem()
    {
        _editorItems.Add(new TemplateItemEditModel
        {
            AnchorType = TemplateAnchorTypes.EventStart,
            OffsetMinutes = 0,
            DurationMinutes = 60,
            Title = string.Empty,
            Category = TimelineCategories.Other,
            DefaultOwnerType = TimelineOwnerTypes.Venue,
            Visibility = TimelineVisibilities.Shared,
            IsExclusive = false
        });
    }

    private void RemoveEditorItem(int index)
    {
        if (index >= 0 && index < _editorItems.Count)
        {
            _editorItems.RemoveAt(index);
        }
    }

    private async Task HandleCopyAsync(EventSheetTemplateSummaryDto source)
    {
        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = await TemplateService.CopyTemplateToVenueAsync(
                source.Id,
                new CopyEventSheetTemplateRequest($"{ResolveTemplateName(source.Name, source.NameLocalizationKey)} (Copy)"),
                CancellationToken.None);

            if (result.Succeeded && result.Value is not null)
            {
                await LoadTemplatesAsync();
                LoadIntoEditor(result.Value);
                _statusMessage = $"Copied '{result.Value.Name}' to venue templates.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to copy template.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleEditAsync(Guid templateId)
    {
        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = await TemplateService.GetTemplateAsync(templateId, CancellationToken.None);
            if (result.Succeeded && result.Value is not null)
            {
                LoadIntoEditor(result.Value);
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to load template details.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleDeleteAsync(Guid templateId)
    {
        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var result = await TemplateService.DeleteVenueTemplateAsync(templateId, CancellationToken.None);
            if (result.Succeeded)
            {
                if (_editingTemplateId == templateId)
                {
                    BeginCreateNew();
                }

                await LoadTemplatesAsync();
                _statusMessage = "Template removed.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to delete template.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task HandleSaveTemplateAsync()
    {
        _busy = true;
        _statusMessage = null;
        _errorMessage = null;
        try
        {
            var itemRequests = _editorItems
                .Select((item, idx) => new UpsertEventSheetTemplateItemRequest(
                    AnchorType: item.AnchorType,
                    OffsetMinutes: item.OffsetMinutes,
                    DurationMinutes: item.DurationMinutes,
                    Title: item.Title,
                    Category: item.Category,
                    DefaultOwnerType: item.DefaultOwnerType,
                    IsExclusive: item.IsExclusive,
                    Visibility: item.Visibility,
                    SortOrder: idx))
                .ToList();

            var request = new UpsertEventSheetTemplateRequest(
                Name: _editorName,
                EventType: _editorEventType,
                DefaultPackageId: null,
                DefaultLayoutNotes: _editorLayoutNotes,
                Items: itemRequests);

            var result = _editingTemplateId.HasValue
                ? await TemplateService.UpdateVenueTemplateAsync(_editingTemplateId.Value, request, CancellationToken.None)
                : await TemplateService.CreateVenueTemplateAsync(request, CancellationToken.None);

            if (result.Succeeded && result.Value is not null)
            {
                await LoadTemplatesAsync();
                LoadIntoEditor(result.Value);
                _statusMessage = $"Saved template '{result.Value.Name}'.";
            }
            else
            {
                _errorMessage = result.ErrorMessage ?? "Unable to save template.";
            }
        }
        finally
        {
            _busy = false;
        }
    }

    private void LoadIntoEditor(EventSheetTemplateDetailDto detail)
    {
        _editingTemplateId = detail.Id;
        _editorName = detail.Name;
        _editorEventType = detail.EventType;
        _editorLayoutNotes = detail.DefaultLayoutNotes;
        _editorItems.Clear();
        foreach (var item in detail.Items)
        {
            _editorItems.Add(new TemplateItemEditModel
            {
                AnchorType = item.AnchorType,
                OffsetMinutes = item.OffsetMinutes,
                DurationMinutes = item.DurationMinutes,
                Title = item.Title,
                Category = item.Category,
                DefaultOwnerType = item.DefaultOwnerType,
                IsExclusive = item.IsExclusive,
                Visibility = item.Visibility
            });
        }
    }

    private string T(string key) => ServiceProvider.LocalizeUi(key);

    private string ResolveTemplateName(string fallbackName, string? localizationKey) =>
        !string.IsNullOrWhiteSpace(localizationKey) ? T(localizationKey) : fallbackName;

    private sealed class TemplateItemEditModel
    {
        public string AnchorType { get; set; } = TemplateAnchorTypes.EventStart;
        public int OffsetMinutes { get; set; }
        public int DurationMinutes { get; set; } = 60;
        public string Title { get; set; } = string.Empty;
        public string Category { get; set; } = TimelineCategories.Other;
        public string DefaultOwnerType { get; set; } = TimelineOwnerTypes.Venue;
        public bool IsExclusive { get; set; }
        public string Visibility { get; set; } = TimelineVisibilities.Shared;
    }
}

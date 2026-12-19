namespace ZeroCoolVenue.Shared.UI.Features.Cms;

public static class SiteNavigationDefaults
{
    public const int MaxHeaderLinks = 7;
    public const int MaxUtilityLinks = 6;
    public const int MaxFooterColumns = 4;
    public const int MaxLinksPerFooterColumn = 10;
    public const int MaxLabelLength = 80;
    public const int MaxUrlLength = 1000;

    public static IReadOnlyList<string> StandardRoutes { get; } =
    [
        "/",
        "/weddings-events",
        "/gallery",
        "/book-a-tour",
        "/availability",
        "/payment",
        "/about",
        "/faq",
        "/weddings",
        "/private-events",
        "/portal",
        "/login"
    ];

    public static SiteNavigationConfigDto CreateDefault() =>
        new(
            HeaderLinks:
            [
                new SiteNavLinkDto("Home", "/", true, 0),
                new SiteNavLinkDto("Weddings & Events", "/weddings-events", true, 1),
                new SiteNavLinkDto("Gallery", "/gallery", true, 2),
                new SiteNavLinkDto("Payment", "/payment", true, 3),
                new SiteNavLinkDto("About", "/about", true, 4)
            ],
            PrimaryCta: new SiteNavLinkDto("Book a Tour", "/book-a-tour", true, 0),
            UtilityLinks:
            [
                new SiteNavLinkDto("Availability", "/availability", true, 0),
                new SiteNavLinkDto("Portal", "/portal", true, 1),
                new SiteNavLinkDto("Sign In", "/login", true, 2)
            ],
            FooterColumns:
            [
                new SiteFooterColumnDto(
                    Heading: "Company",
                    Links:
                    [
                        new SiteNavLinkDto("Home", "/", true, 0),
                        new SiteNavLinkDto("Gallery", "/gallery", true, 1),
                        new SiteNavLinkDto("Pricing", "/weddings-events", true, 2),
                        new SiteNavLinkDto("Book a Tour", "/book-a-tour", true, 3),
                        new SiteNavLinkDto("About", "/about", true, 4)
                    ],
                    SortOrder: 0)
            ]);

    public static bool IsSafeHref(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return false;
        }

        var trimmed = href.Trim();
        if (trimmed.Length > MaxUrlLength)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch))
            {
                return false;
            }
        }

        if (trimmed.StartsWith('/'))
        {
            return !trimmed.StartsWith("//", StringComparison.Ordinal)
                && !trimmed.Contains('\\', StringComparison.Ordinal);
        }

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(uri.Host)
            && string.IsNullOrEmpty(uri.UserInfo);
    }

    public static IReadOnlyList<SiteNavLinkDto> GetVisibleSafeLinks(IReadOnlyList<SiteNavLinkDto>? links)
    {
        if (links is null || links.Count == 0)
        {
            return [];
        }

        return links
            .Where(link => link is not null
                && link.IsVisible
                && !string.IsNullOrWhiteSpace(link.Label)
                && IsSafeHref(link.Href))
            .OrderBy(link => link.SortOrder)
            .Select(link => link with
            {
                Label = link.Label.Trim(),
                Href = link.Href.Trim()
            })
            .ToList();
    }

    public static SiteNavLinkDto? GetVisibleSafePrimaryCta(SiteNavLinkDto? cta)
    {
        if (cta is null
            || !cta.IsVisible
            || string.IsNullOrWhiteSpace(cta.Label)
            || !IsSafeHref(cta.Href))
        {
            return null;
        }

        return cta with
        {
            Label = cta.Label.Trim(),
            Href = cta.Href.Trim()
        };
    }

    public static IReadOnlyList<SiteFooterColumnDto> GetVisibleSafeFooterColumns(IReadOnlyList<SiteFooterColumnDto>? columns)
    {
        if (columns is null || columns.Count == 0)
        {
            return [];
        }

        var result = new List<SiteFooterColumnDto>(columns.Count);
        foreach (var column in columns.Where(c => c is not null).OrderBy(c => c.SortOrder))
        {
            if (string.IsNullOrWhiteSpace(column.Heading))
            {
                continue;
            }

            var visibleLinks = GetVisibleSafeLinks(column.Links);
            if (visibleLinks.Count == 0)
            {
                continue;
            }

            result.Add(new SiteFooterColumnDto(
                Heading: column.Heading.Trim(),
                Links: visibleLinks,
                SortOrder: column.SortOrder));
        }

        return result;
    }
}

public sealed class SiteNavLinkEditorModel
{
    public string Label { get; set; } = string.Empty;
    public string Href { get; set; } = "/";
    public bool IsVisible { get; set; } = true;
    public bool OpenInNewTab { get; set; }

    public static SiteNavLinkEditorModel FromDto(SiteNavLinkDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        return new SiteNavLinkEditorModel
        {
            Label = dto.Label,
            Href = dto.Href,
            IsVisible = dto.IsVisible,
            OpenInNewTab = dto.OpenInNewTab
        };
    }

    public SiteNavLinkDto ToDto(int sortOrder) =>
        new(
            Label: Label.Trim(),
            Href: Href.Trim(),
            IsVisible: IsVisible,
            SortOrder: sortOrder,
            OpenInNewTab: OpenInNewTab);
}

public sealed class SiteFooterColumnEditorModel
{
    public string Heading { get; set; } = string.Empty;
    public List<SiteNavLinkEditorModel> Links { get; set; } = [];

    public static SiteFooterColumnEditorModel FromDto(SiteFooterColumnDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        return new SiteFooterColumnEditorModel
        {
            Heading = dto.Heading,
            Links = (dto.Links ?? [])
                .OrderBy(l => l.SortOrder)
                .Select(SiteNavLinkEditorModel.FromDto)
                .ToList()
        };
    }

    public SiteFooterColumnDto ToDto(int sortOrder) =>
        new(
            Heading: Heading.Trim(),
            Links: Links.Select((link, index) => link.ToDto(index)).ToList(),
            SortOrder: sortOrder);
}

public sealed class SiteNavigationEditorModel
{
    public List<SiteNavLinkEditorModel> HeaderLinks { get; set; } = [];
    public SiteNavLinkEditorModel PrimaryCta { get; set; } = new();
    public List<SiteNavLinkEditorModel> UtilityLinks { get; set; } = [];
    public List<SiteFooterColumnEditorModel> FooterColumns { get; set; } = [];

    public static SiteNavigationEditorModel FromConfig(SiteNavigationConfigDto config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new SiteNavigationEditorModel
        {
            HeaderLinks = (config.HeaderLinks ?? [])
                .OrderBy(l => l.SortOrder)
                .Select(SiteNavLinkEditorModel.FromDto)
                .ToList(),
            PrimaryCta = config.PrimaryCta is not null
                ? SiteNavLinkEditorModel.FromDto(config.PrimaryCta)
                : SiteNavLinkEditorModel.FromDto(SiteNavigationDefaults.CreateDefault().PrimaryCta),
            UtilityLinks = (config.UtilityLinks ?? [])
                .OrderBy(l => l.SortOrder)
                .Select(SiteNavLinkEditorModel.FromDto)
                .ToList(),
            FooterColumns = (config.FooterColumns ?? [])
                .OrderBy(c => c.SortOrder)
                .Select(SiteFooterColumnEditorModel.FromDto)
                .ToList()
        };
    }

    public UpdateSiteNavigationRequest ToRequest() =>
        new(
            HeaderLinks: HeaderLinks.Select((link, index) => link.ToDto(index)).ToList(),
            PrimaryCta: PrimaryCta.ToDto(0),
            UtilityLinks: UtilityLinks.Select((link, index) => link.ToDto(index)).ToList(),
            FooterColumns: FooterColumns.Select((col, index) => col.ToDto(index)).ToList());

    public bool MatchesConfig(SiteNavigationConfigDto? config)
    {
        if (config is null)
        {
            return false;
        }

        var current = ToRequest();
        var baseline = FromConfig(config).ToRequest();

        return LinksEqual(current.HeaderLinks, baseline.HeaderLinks)
            && current.PrimaryCta == baseline.PrimaryCta
            && LinksEqual(current.UtilityLinks, baseline.UtilityLinks)
            && ColumnsEqual(current.FooterColumns, baseline.FooterColumns);
    }

    private static bool LinksEqual(IReadOnlyList<SiteNavLinkDto> left, IReadOnlyList<SiteNavLinkDto> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (left[i] != right[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool ColumnsEqual(IReadOnlyList<SiteFooterColumnDto> left, IReadOnlyList<SiteFooterColumnDto> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (!string.Equals(left[i].Heading, right[i].Heading, StringComparison.Ordinal)
                || left[i].SortOrder != right[i].SortOrder
                || !LinksEqual(left[i].Links, right[i].Links))
            {
                return false;
            }
        }

        return true;
    }
}

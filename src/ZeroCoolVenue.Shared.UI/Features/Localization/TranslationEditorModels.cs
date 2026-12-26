using System.Text.Json;
using System.Text.Json.Serialization;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Storefront;

namespace ZeroCoolVenue.Shared.UI.Features.Localization;

public static class TranslationEditorHelper
{
    public static readonly JsonSerializerOptions SparseJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static TPayload? TryDeserialize<TPayload>(string? json)
        where TPayload : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<TPayload>(json, SparseJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string NormalizeSavedJson<TPayload>(string? json)
        where TPayload : class
    {
        var parsed = TryDeserialize<TPayload>(json);
        return parsed is null
            ? "{}"
            : JsonSerializer.Serialize(parsed, SparseJsonOptions);
    }

    public static IReadOnlyList<string?>? NormalizeSparseList(IReadOnlyList<string> values)
    {
        if (values.Count == 0)
        {
            return null;
        }

        var normalized = values.Select(NormalizeOptional).ToList();
        return normalized.Any(v => v is not null) ? normalized : null;
    }
}

public sealed class CmsBlockItemTranslationEditorModel
{
    public int Index { get; set; }
    public string SourceHeading { get; set; } = string.Empty;
    public string? SourceBody { get; set; }
    public string? SourceMediaAlt { get; set; }
    public string? SourceLinkLabel { get; set; }
    public string? SourceBadge { get; set; }

    public string Heading { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string MediaAlt { get; set; } = string.Empty;
    public string LinkLabel { get; set; } = string.Empty;
    public string Badge { get; set; } = string.Empty;

    public CmsBlockItemTranslationDto? ToDtoOrNull()
    {
        var heading = TranslationEditorHelper.NormalizeOptional(Heading);
        var body = TranslationEditorHelper.NormalizeOptional(Body);
        var mediaAlt = TranslationEditorHelper.NormalizeOptional(MediaAlt);
        var linkLabel = TranslationEditorHelper.NormalizeOptional(LinkLabel);
        var badge = TranslationEditorHelper.NormalizeOptional(Badge);

        if (heading is null && body is null && mediaAlt is null && linkLabel is null && badge is null)
        {
            return null;
        }

        return new CmsBlockItemTranslationDto(Index, heading, body, mediaAlt, linkLabel, badge);
    }
}

public sealed class CmsBlockTranslationEditorModel
{
    public string BlockId { get; set; } = string.Empty;
    public string BlockType { get; set; } = string.Empty;
    public string? SourceEyebrow { get; set; }
    public string? SourceHeading { get; set; }
    public string? SourceSubheading { get; set; }
    public string? SourceBody { get; set; }
    public string? SourceMediaAlt { get; set; }
    public string? SourceCtaLabel { get; set; }
    public string? SourceSecondaryCtaLabel { get; set; }

    public string Eyebrow { get; set; } = string.Empty;
    public string Heading { get; set; } = string.Empty;
    public string Subheading { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string MediaAlt { get; set; } = string.Empty;
    public string CtaLabel { get; set; } = string.Empty;
    public string SecondaryCtaLabel { get; set; } = string.Empty;
    public List<CmsBlockItemTranslationEditorModel> Items { get; set; } = [];

    public CmsBlockTranslationDto? ToDtoOrNull()
    {
        var eyebrow = TranslationEditorHelper.NormalizeOptional(Eyebrow);
        var heading = TranslationEditorHelper.NormalizeOptional(Heading);
        var subheading = TranslationEditorHelper.NormalizeOptional(Subheading);
        var body = TranslationEditorHelper.NormalizeOptional(Body);
        var mediaAlt = TranslationEditorHelper.NormalizeOptional(MediaAlt);
        var ctaLabel = TranslationEditorHelper.NormalizeOptional(CtaLabel);
        var secondaryCtaLabel = TranslationEditorHelper.NormalizeOptional(SecondaryCtaLabel);
        var items = Items
            .Select(i => i.ToDtoOrNull())
            .Where(d => d is not null)
            .Select(d => d!)
            .ToList();

        if (eyebrow is null
            && heading is null
            && subheading is null
            && body is null
            && mediaAlt is null
            && ctaLabel is null
            && secondaryCtaLabel is null
            && items.Count == 0)
        {
            return null;
        }

        return new CmsBlockTranslationDto(
            BlockId: BlockId,
            Eyebrow: eyebrow,
            Heading: heading,
            Subheading: subheading,
            Body: body,
            MediaAlt: mediaAlt,
            CtaLabel: ctaLabel,
            SecondaryCtaLabel: secondaryCtaLabel,
            Items: items.Count > 0 ? items : null);
    }
}

public sealed class CmsPageTranslationEditorModel
{
    public string Title { get; set; } = string.Empty;
    public string MetaDescription { get; set; } = string.Empty;
    public List<CmsBlockTranslationEditorModel> Blocks { get; set; } = [];

    public static CmsPageTranslationEditorModel FromJson(string? json, CmsPageDetailResponse englishPage) =>
        FromPayload(TranslationEditorHelper.TryDeserialize<CmsPageTranslationPayload>(json), englishPage);

    public static CmsPageTranslationEditorModel FromPayload(
        CmsPageTranslationPayload? payload,
        CmsPageDetailResponse englishPage)
    {
        ArgumentNullException.ThrowIfNull(englishPage);

        var overlayByBlockId = (payload?.Blocks ?? [])
            .Where(b => !string.IsNullOrWhiteSpace(b.BlockId))
            .GroupBy(b => b.BlockId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);

        var blocks = new List<CmsBlockTranslationEditorModel>();
        foreach (var sourceBlock in englishPage.DraftBlocks)
        {
            overlayByBlockId.TryGetValue(sourceBlock.Id, out var blockOverlay);
            var itemOverlayByIndex = (blockOverlay?.Items ?? [])
                .GroupBy(i => i.Index)
                .ToDictionary(g => g.Key, g => g.Last());

            var items = new List<CmsBlockItemTranslationEditorModel>();
            if (sourceBlock.Items is not null)
            {
                for (var idx = 0; idx < sourceBlock.Items.Count; idx++)
                {
                    var srcItem = sourceBlock.Items[idx];
                    itemOverlayByIndex.TryGetValue(idx, out var itemOverlay);
                    items.Add(new CmsBlockItemTranslationEditorModel
                    {
                        Index = idx,
                        SourceHeading = srcItem.Heading,
                        SourceBody = srcItem.Body,
                        SourceMediaAlt = srcItem.MediaAlt,
                        SourceLinkLabel = srcItem.LinkLabel,
                        SourceBadge = srcItem.Badge,
                        Heading = itemOverlay?.Heading ?? string.Empty,
                        Body = itemOverlay?.Body ?? string.Empty,
                        MediaAlt = itemOverlay?.MediaAlt ?? string.Empty,
                        LinkLabel = itemOverlay?.LinkLabel ?? string.Empty,
                        Badge = itemOverlay?.Badge ?? string.Empty
                    });
                }
            }

            blocks.Add(new CmsBlockTranslationEditorModel
            {
                BlockId = sourceBlock.Id,
                BlockType = sourceBlock.Type,
                SourceEyebrow = sourceBlock.Eyebrow,
                SourceHeading = sourceBlock.Heading,
                SourceSubheading = sourceBlock.Subheading,
                SourceBody = sourceBlock.Body,
                SourceMediaAlt = sourceBlock.MediaAlt,
                SourceCtaLabel = sourceBlock.CtaLabel,
                SourceSecondaryCtaLabel = sourceBlock.SecondaryCtaLabel,
                Eyebrow = blockOverlay?.Eyebrow ?? string.Empty,
                Heading = blockOverlay?.Heading ?? string.Empty,
                Subheading = blockOverlay?.Subheading ?? string.Empty,
                Body = blockOverlay?.Body ?? string.Empty,
                MediaAlt = blockOverlay?.MediaAlt ?? string.Empty,
                CtaLabel = blockOverlay?.CtaLabel ?? string.Empty,
                SecondaryCtaLabel = blockOverlay?.SecondaryCtaLabel ?? string.Empty,
                Items = items
            });
        }

        return new CmsPageTranslationEditorModel
        {
            Title = payload?.Title ?? string.Empty,
            MetaDescription = payload?.MetaDescription ?? string.Empty,
            Blocks = blocks
        };
    }

    public CmsPageTranslationPayload ToPayload()
    {
        var blocks = Blocks
            .Select(b => b.ToDtoOrNull())
            .Where(d => d is not null)
            .Select(d => d!)
            .ToList();

        return new CmsPageTranslationPayload(
            Title: TranslationEditorHelper.NormalizeOptional(Title),
            MetaDescription: TranslationEditorHelper.NormalizeOptional(MetaDescription),
            Blocks: blocks.Count > 0 ? blocks : null);
    }

    public string ToJson() =>
        JsonSerializer.Serialize(ToPayload(), TranslationEditorHelper.SparseJsonOptions);

    public bool MatchesSavedJson(string? savedJson) =>
        string.Equals(
            ToJson(),
            TranslationEditorHelper.NormalizeSavedJson<CmsPageTranslationPayload>(savedJson),
            StringComparison.Ordinal);
}

public sealed class SiteFooterColumnTranslationEditorModel
{
    public int Index { get; set; }
    public string SourceHeading { get; set; } = string.Empty;
    public string Heading { get; set; } = string.Empty;
    public List<string> SourceLinkLabels { get; set; } = [];
    public List<string> LinkLabels { get; set; } = [];
}

public sealed class SiteNavigationTranslationEditorModel
{
    public List<string> SourceHeaderLabels { get; set; } = [];
    public List<string> HeaderLabels { get; set; } = [];
    public string SourcePrimaryCtaLabel { get; set; } = string.Empty;
    public string PrimaryCtaLabel { get; set; } = string.Empty;
    public List<string> SourceUtilityLabels { get; set; } = [];
    public List<string> UtilityLabels { get; set; } = [];
    public List<SiteFooterColumnTranslationEditorModel> FooterColumns { get; set; } = [];

    public static SiteNavigationTranslationEditorModel FromJson(string? json, SiteNavigationConfigDto englishNav) =>
        FromPayload(TranslationEditorHelper.TryDeserialize<SiteNavigationTranslationPayload>(json), englishNav);

    public static SiteNavigationTranslationEditorModel FromPayload(
        SiteNavigationTranslationPayload? payload,
        SiteNavigationConfigDto englishNav)
    {
        ArgumentNullException.ThrowIfNull(englishNav);

        var headerMap = (payload?.HeaderLinks ?? [])
            .GroupBy(l => l.Index)
            .ToDictionary(g => g.Key, g => g.Last().Label ?? string.Empty);

        var utilityMap = (payload?.UtilityLinks ?? [])
            .GroupBy(l => l.Index)
            .ToDictionary(g => g.Key, g => g.Last().Label ?? string.Empty);

        var footerMap = (payload?.FooterColumns ?? [])
            .GroupBy(c => c.Index)
            .ToDictionary(g => g.Key, g => g.Last());

        var model = new SiteNavigationTranslationEditorModel
        {
            SourcePrimaryCtaLabel = englishNav.PrimaryCta.Label,
            PrimaryCtaLabel = payload?.PrimaryCtaLabel ?? string.Empty
        };

        for (var i = 0; i < englishNav.HeaderLinks.Count; i++)
        {
            model.SourceHeaderLabels.Add(englishNav.HeaderLinks[i].Label);
            model.HeaderLabels.Add(headerMap.TryGetValue(i, out var label) ? label : string.Empty);
        }

        for (var i = 0; i < englishNav.UtilityLinks.Count; i++)
        {
            model.SourceUtilityLabels.Add(englishNav.UtilityLinks[i].Label);
            model.UtilityLabels.Add(utilityMap.TryGetValue(i, out var label) ? label : string.Empty);
        }

        for (var c = 0; c < englishNav.FooterColumns.Count; c++)
        {
            var srcCol = englishNav.FooterColumns[c];
            footerMap.TryGetValue(c, out var colOverlay);
            var linkMap = (colOverlay?.Links ?? [])
                .GroupBy(l => l.Index)
                .ToDictionary(g => g.Key, g => g.Last().Label ?? string.Empty);

            var colModel = new SiteFooterColumnTranslationEditorModel
            {
                Index = c,
                SourceHeading = srcCol.Heading,
                Heading = colOverlay?.Heading ?? string.Empty
            };

            for (var l = 0; l < srcCol.Links.Count; l++)
            {
                colModel.SourceLinkLabels.Add(srcCol.Links[l].Label);
                colModel.LinkLabels.Add(linkMap.TryGetValue(l, out var label) ? label : string.Empty);
            }

            model.FooterColumns.Add(colModel);
        }

        return model;
    }

    public SiteNavigationTranslationPayload ToPayload()
    {
        var headerLinks = BuildNavLinkList(HeaderLabels);
        var utilityLinks = BuildNavLinkList(UtilityLabels);

        var footerColumns = new List<SiteFooterColumnTranslationDto>();
        for (var c = 0; c < FooterColumns.Count; c++)
        {
            var col = FooterColumns[c];
            var heading = TranslationEditorHelper.NormalizeOptional(col.Heading);
            var links = BuildNavLinkList(col.LinkLabels);
            if (heading is not null || links is not null)
            {
                footerColumns.Add(new SiteFooterColumnTranslationDto(c, heading, links));
            }
        }

        return new SiteNavigationTranslationPayload(
            HeaderLinks: headerLinks,
            PrimaryCtaLabel: TranslationEditorHelper.NormalizeOptional(PrimaryCtaLabel),
            UtilityLinks: utilityLinks,
            FooterColumns: footerColumns.Count > 0 ? footerColumns : null);
    }

    public string ToJson() =>
        JsonSerializer.Serialize(ToPayload(), TranslationEditorHelper.SparseJsonOptions);

    public bool MatchesSavedJson(string? savedJson) =>
        string.Equals(
            ToJson(),
            TranslationEditorHelper.NormalizeSavedJson<SiteNavigationTranslationPayload>(savedJson),
            StringComparison.Ordinal);

    private static List<SiteNavLinkTranslationDto>? BuildNavLinkList(List<string> labels)
    {
        var list = new List<SiteNavLinkTranslationDto>();
        for (var i = 0; i < labels.Count; i++)
        {
            var normalized = TranslationEditorHelper.NormalizeOptional(labels[i]);
            if (normalized is not null)
            {
                list.Add(new SiteNavLinkTranslationDto(i, normalized));
            }
        }

        return list.Count > 0 ? list : null;
    }
}

public sealed class HomeExperienceCardTranslationEditorModel
{
    public int Index { get; set; }
    public string SourceLabel { get; set; } = string.Empty;
    public string SourceAltText { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string AltText { get; set; } = string.Empty;
}

public sealed class HomeGallerySlotTranslationEditorModel
{
    public int Index { get; set; }
    public string SourceCategoryLabel { get; set; } = string.Empty;
    public string SourceCaptionHeadline { get; set; } = string.Empty;
    public string SourceAltText { get; set; } = string.Empty;
    public string CategoryLabel { get; set; } = string.Empty;
    public string CaptionHeadline { get; set; } = string.Empty;
    public string AltText { get; set; } = string.Empty;
}

public sealed class HomePageTranslationEditorModel
{
    // Hero
    public string HeroKicker { get; set; } = string.Empty;
    public string HeroHeadline { get; set; } = string.Empty;
    public string HeroFormerlyLine { get; set; } = string.Empty;
    public string HeroSubheadline { get; set; } = string.Empty;
    public string HeroEventTypesLine { get; set; } = string.Empty;
    public string HeroAddressDisplay { get; set; } = string.Empty;
    public string HeroPrimaryCtaLabel { get; set; } = string.Empty;
    public string HeroBackgroundImageAlt { get; set; } = string.Empty;

    // Venue Film
    public string FilmVideoUrl { get; set; } = string.Empty;
    public string FilmEyebrow { get; set; } = string.Empty;
    public string FilmHeadline { get; set; } = string.Empty;
    public string FilmBody { get; set; } = string.Empty;
    public string FilmCtaLabel { get; set; } = string.Empty;

    // About
    public string AboutEyebrow { get; set; } = string.Empty;
    public string AboutHeadlinePrefix { get; set; } = string.Empty;
    public string AboutFormerlyCallout { get; set; } = string.Empty;
    public string AboutHeadlineSuffix { get; set; } = string.Empty;
    public string AboutBody { get; set; } = string.Empty;
    public string AboutCtaLabel { get; set; } = string.Empty;
    public string AboutImageAlt { get; set; } = string.Empty;

    // Experiences
    public string ExperiencesEyebrow { get; set; } = string.Empty;
    public string ExperiencesHeadline { get; set; } = string.Empty;
    public string ExperiencesFooterText { get; set; } = string.Empty;
    public List<HomeExperienceCardTranslationEditorModel> ExperienceCards { get; set; } = [];

    // Gallery Preview
    public string GalleryEyebrow { get; set; } = string.Empty;
    public string GalleryHeadline { get; set; } = string.Empty;
    public string GalleryIntro { get; set; } = string.Empty;
    public string GalleryCtaLabel { get; set; } = string.Empty;
    public List<HomeGallerySlotTranslationEditorModel> GallerySlots { get; set; } = [];

    // Tour Banner
    public string TourEyebrow { get; set; } = string.Empty;
    public string TourHeadline { get; set; } = string.Empty;
    public string TourBody { get; set; } = string.Empty;
    public string TourCtaLabel { get; set; } = string.Empty;
    public string TourBackgroundImageAlt { get; set; } = string.Empty;

    // Footer
    public string FooterTagline { get; set; } = string.Empty;
    public string FooterDescription { get; set; } = string.Empty;
    public string FooterLegacyName { get; set; } = string.Empty;
    public string FooterAttributionText { get; set; } = string.Empty;

    public static HomePageTranslationEditorModel FromJson(string? json, HomePageContentDto englishContent) =>
        FromPayload(TranslationEditorHelper.TryDeserialize<HomePageTranslationPayload>(json), englishContent);

    public static HomePageTranslationEditorModel FromPayload(
        HomePageTranslationPayload? payload,
        HomePageContentDto englishContent)
    {
        ArgumentNullException.ThrowIfNull(englishContent);

        var cardMap = (payload?.Experiences?.Cards ?? [])
            .GroupBy(c => c.Index)
            .ToDictionary(g => g.Key, g => g.Last());

        var slotMap = (payload?.GalleryPreview?.Slots ?? [])
            .GroupBy(s => s.Index)
            .ToDictionary(g => g.Key, g => g.Last());

        var model = new HomePageTranslationEditorModel
        {
            HeroKicker = payload?.Hero?.Kicker ?? string.Empty,
            HeroHeadline = payload?.Hero?.Headline ?? string.Empty,
            HeroFormerlyLine = payload?.Hero?.FormerlyLine ?? string.Empty,
            HeroSubheadline = payload?.Hero?.Subheadline ?? string.Empty,
            HeroEventTypesLine = payload?.Hero?.EventTypesLine ?? string.Empty,
            HeroAddressDisplay = payload?.Hero?.AddressDisplay ?? string.Empty,
            HeroPrimaryCtaLabel = payload?.Hero?.PrimaryCtaLabel ?? string.Empty,
            HeroBackgroundImageAlt = payload?.Hero?.BackgroundImageAlt ?? string.Empty,
            FilmVideoUrl = payload?.VenueFilm?.VideoUrl ?? string.Empty,
            FilmEyebrow = payload?.VenueFilm?.Eyebrow ?? string.Empty,
            FilmHeadline = payload?.VenueFilm?.Headline ?? string.Empty,
            FilmBody = payload?.VenueFilm?.Body ?? string.Empty,
            FilmCtaLabel = payload?.VenueFilm?.CtaLabel ?? string.Empty,
            AboutEyebrow = payload?.About?.Eyebrow ?? string.Empty,
            AboutHeadlinePrefix = payload?.About?.HeadlinePrefix ?? string.Empty,
            AboutFormerlyCallout = payload?.About?.FormerlyCallout ?? string.Empty,
            AboutHeadlineSuffix = payload?.About?.HeadlineSuffix ?? string.Empty,
            AboutBody = payload?.About?.Body ?? string.Empty,
            AboutCtaLabel = payload?.About?.CtaLabel ?? string.Empty,
            AboutImageAlt = payload?.About?.ImageAlt ?? string.Empty,
            ExperiencesEyebrow = payload?.Experiences?.Eyebrow ?? string.Empty,
            ExperiencesHeadline = payload?.Experiences?.Headline ?? string.Empty,
            ExperiencesFooterText = payload?.Experiences?.FooterText ?? string.Empty,
            GalleryEyebrow = payload?.GalleryPreview?.Eyebrow ?? string.Empty,
            GalleryHeadline = payload?.GalleryPreview?.Headline ?? string.Empty,
            GalleryIntro = payload?.GalleryPreview?.Intro ?? string.Empty,
            GalleryCtaLabel = payload?.GalleryPreview?.CtaLabel ?? string.Empty,
            TourEyebrow = payload?.TourBanner?.Eyebrow ?? string.Empty,
            TourHeadline = payload?.TourBanner?.Headline ?? string.Empty,
            TourBody = payload?.TourBanner?.Body ?? string.Empty,
            TourCtaLabel = payload?.TourBanner?.CtaLabel ?? string.Empty,
            TourBackgroundImageAlt = payload?.TourBanner?.BackgroundImageAlt ?? string.Empty,
            FooterTagline = payload?.Footer?.Tagline ?? string.Empty,
            FooterDescription = payload?.Footer?.Description ?? string.Empty,
            FooterLegacyName = payload?.Footer?.LegacyName ?? string.Empty,
            FooterAttributionText = payload?.Footer?.AttributionText ?? string.Empty
        };

        for (var i = 0; i < englishContent.Experiences.Cards.Count; i++)
        {
            var src = englishContent.Experiences.Cards[i];
            cardMap.TryGetValue(i, out var ov);
            model.ExperienceCards.Add(new HomeExperienceCardTranslationEditorModel
            {
                Index = i,
                SourceLabel = src.Label,
                SourceAltText = src.AltText,
                Label = ov?.Label ?? string.Empty,
                AltText = ov?.AltText ?? string.Empty
            });
        }

        for (var i = 0; i < englishContent.GalleryPreview.Slots.Count; i++)
        {
            var src = englishContent.GalleryPreview.Slots[i];
            slotMap.TryGetValue(i, out var ov);
            model.GallerySlots.Add(new HomeGallerySlotTranslationEditorModel
            {
                Index = i,
                SourceCategoryLabel = src.CategoryLabel,
                SourceCaptionHeadline = src.CaptionHeadline,
                SourceAltText = src.AltText,
                CategoryLabel = ov?.CategoryLabel ?? string.Empty,
                CaptionHeadline = ov?.CaptionHeadline ?? string.Empty,
                AltText = ov?.AltText ?? string.Empty
            });
        }

        return model;
    }

    public HomePageTranslationPayload ToPayload()
    {
        var hero = BuildHeroOrNull();
        var film = BuildFilmOrNull();
        var about = BuildAboutOrNull();
        var experiences = BuildExperiencesOrNull();
        var gallery = BuildGalleryOrNull();
        var tour = BuildTourOrNull();
        var footer = BuildFooterOrNull();

        return new HomePageTranslationPayload(hero, film, about, experiences, gallery, tour, footer);
    }

    public string ToJson() =>
        JsonSerializer.Serialize(ToPayload(), TranslationEditorHelper.SparseJsonOptions);

    public bool MatchesSavedJson(string? savedJson) =>
        string.Equals(
            ToJson(),
            TranslationEditorHelper.NormalizeSavedJson<HomePageTranslationPayload>(savedJson),
            StringComparison.Ordinal);

    private HomeHeroTranslationDto? BuildHeroOrNull()
    {
        var dto = new HomeHeroTranslationDto(
            TranslationEditorHelper.NormalizeOptional(HeroKicker),
            TranslationEditorHelper.NormalizeOptional(HeroHeadline),
            TranslationEditorHelper.NormalizeOptional(HeroFormerlyLine),
            TranslationEditorHelper.NormalizeOptional(HeroSubheadline),
            TranslationEditorHelper.NormalizeOptional(HeroEventTypesLine),
            TranslationEditorHelper.NormalizeOptional(HeroAddressDisplay),
            TranslationEditorHelper.NormalizeOptional(HeroPrimaryCtaLabel),
            TranslationEditorHelper.NormalizeOptional(HeroBackgroundImageAlt));

        return dto == new HomeHeroTranslationDto() ? null : dto;
    }

    private HomeVenueFilmTranslationDto? BuildFilmOrNull()
    {
        var dto = new HomeVenueFilmTranslationDto(
            TranslationEditorHelper.NormalizeOptional(FilmVideoUrl),
            TranslationEditorHelper.NormalizeOptional(FilmEyebrow),
            TranslationEditorHelper.NormalizeOptional(FilmHeadline),
            TranslationEditorHelper.NormalizeOptional(FilmBody),
            TranslationEditorHelper.NormalizeOptional(FilmCtaLabel));

        return dto == new HomeVenueFilmTranslationDto() ? null : dto;
    }

    private HomeAboutTranslationDto? BuildAboutOrNull()
    {
        var dto = new HomeAboutTranslationDto(
            TranslationEditorHelper.NormalizeOptional(AboutEyebrow),
            TranslationEditorHelper.NormalizeOptional(AboutHeadlinePrefix),
            TranslationEditorHelper.NormalizeOptional(AboutFormerlyCallout),
            TranslationEditorHelper.NormalizeOptional(AboutHeadlineSuffix),
            TranslationEditorHelper.NormalizeOptional(AboutBody),
            TranslationEditorHelper.NormalizeOptional(AboutCtaLabel),
            TranslationEditorHelper.NormalizeOptional(AboutImageAlt));

        return dto == new HomeAboutTranslationDto() ? null : dto;
    }

    private HomeExperiencesTranslationDto? BuildExperiencesOrNull()
    {
        var cards = new List<HomeExperienceCardTranslationDto>();
        foreach (var card in ExperienceCards)
        {
            var label = TranslationEditorHelper.NormalizeOptional(card.Label);
            var alt = TranslationEditorHelper.NormalizeOptional(card.AltText);
            if (label is not null || alt is not null)
            {
                cards.Add(new HomeExperienceCardTranslationDto(card.Index, label, alt));
            }
        }

        var eyebrow = TranslationEditorHelper.NormalizeOptional(ExperiencesEyebrow);
        var headline = TranslationEditorHelper.NormalizeOptional(ExperiencesHeadline);
        var footer = TranslationEditorHelper.NormalizeOptional(ExperiencesFooterText);

        if (eyebrow is null && headline is null && footer is null && cards.Count == 0)
        {
            return null;
        }

        return new HomeExperiencesTranslationDto(eyebrow, headline, footer, cards.Count > 0 ? cards : null);
    }

    private HomeGalleryPreviewTranslationDto? BuildGalleryOrNull()
    {
        var slots = new List<HomeGallerySlotTranslationDto>();
        foreach (var slot in GallerySlots)
        {
            var category = TranslationEditorHelper.NormalizeOptional(slot.CategoryLabel);
            var caption = TranslationEditorHelper.NormalizeOptional(slot.CaptionHeadline);
            var alt = TranslationEditorHelper.NormalizeOptional(slot.AltText);
            if (category is not null || caption is not null || alt is not null)
            {
                slots.Add(new HomeGallerySlotTranslationDto(slot.Index, category, caption, alt));
            }
        }

        var eyebrow = TranslationEditorHelper.NormalizeOptional(GalleryEyebrow);
        var headline = TranslationEditorHelper.NormalizeOptional(GalleryHeadline);
        var intro = TranslationEditorHelper.NormalizeOptional(GalleryIntro);
        var cta = TranslationEditorHelper.NormalizeOptional(GalleryCtaLabel);

        if (eyebrow is null && headline is null && intro is null && cta is null && slots.Count == 0)
        {
            return null;
        }

        return new HomeGalleryPreviewTranslationDto(eyebrow, headline, intro, cta, slots.Count > 0 ? slots : null);
    }

    private HomeTourBannerTranslationDto? BuildTourOrNull()
    {
        var dto = new HomeTourBannerTranslationDto(
            TranslationEditorHelper.NormalizeOptional(TourEyebrow),
            TranslationEditorHelper.NormalizeOptional(TourHeadline),
            TranslationEditorHelper.NormalizeOptional(TourBody),
            TranslationEditorHelper.NormalizeOptional(TourCtaLabel),
            TranslationEditorHelper.NormalizeOptional(TourBackgroundImageAlt));

        return dto == new HomeTourBannerTranslationDto() ? null : dto;
    }

    private HomeFooterTranslationDto? BuildFooterOrNull()
    {
        var dto = new HomeFooterTranslationDto(
            TranslationEditorHelper.NormalizeOptional(FooterTagline),
            TranslationEditorHelper.NormalizeOptional(FooterDescription),
            TranslationEditorHelper.NormalizeOptional(FooterLegacyName),
            TranslationEditorHelper.NormalizeOptional(FooterAttributionText));

        return dto == new HomeFooterTranslationDto() ? null : dto;
    }
}

public sealed class VenueSpaceTranslationEditorModel
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public List<string> SourceAmenities { get; set; } = [];
    public List<string> Amenities { get; set; } = [];
    public string AvailabilityLabel { get; set; } = string.Empty;
    public string BadgeLabel { get; set; } = string.Empty;
    public string BestFor { get; set; } = string.Empty;

    public static VenueSpaceTranslationEditorModel FromJson(string? json, VenueSpaceResponse englishSpace) =>
        FromPayload(TranslationEditorHelper.TryDeserialize<VenueSpaceTranslationPayload>(json), englishSpace);

    public static VenueSpaceTranslationEditorModel FromPayload(
        VenueSpaceTranslationPayload? payload,
        VenueSpaceResponse englishSpace)
    {
        ArgumentNullException.ThrowIfNull(englishSpace);

        var model = new VenueSpaceTranslationEditorModel
        {
            Name = payload?.Name ?? string.Empty,
            Description = payload?.Description ?? string.Empty,
            AvailabilityLabel = payload?.AvailabilityLabel ?? string.Empty,
            BadgeLabel = payload?.BadgeLabel ?? string.Empty,
            BestFor = payload?.BestFor ?? string.Empty
        };

        for (var i = 0; i < englishSpace.Amenities.Count; i++)
        {
            model.SourceAmenities.Add(englishSpace.Amenities[i]);
            var overlayVal = payload?.Amenities is not null && i < payload.Amenities.Count
                ? payload.Amenities[i] ?? string.Empty
                : string.Empty;
            model.Amenities.Add(overlayVal);
        }

        return model;
    }

    public VenueSpaceTranslationPayload ToPayload() =>
        new(
            Name: TranslationEditorHelper.NormalizeOptional(Name),
            Description: TranslationEditorHelper.NormalizeOptional(Description),
            Amenities: TranslationEditorHelper.NormalizeSparseList(Amenities),
            AvailabilityLabel: TranslationEditorHelper.NormalizeOptional(AvailabilityLabel),
            BadgeLabel: TranslationEditorHelper.NormalizeOptional(BadgeLabel),
            BestFor: TranslationEditorHelper.NormalizeOptional(BestFor));

    public string ToJson() =>
        JsonSerializer.Serialize(ToPayload(), TranslationEditorHelper.SparseJsonOptions);

    public bool MatchesSavedJson(string? savedJson) =>
        string.Equals(
            ToJson(),
            TranslationEditorHelper.NormalizeSavedJson<VenueSpaceTranslationPayload>(savedJson),
            StringComparison.Ordinal);
}

public sealed class EventPackageTranslationEditorModel
{
    public string Name { get; set; } = string.Empty;
    public string GuestTierLabel { get; set; } = string.Empty;
    public List<string> SourceIncludedSpaces { get; set; } = [];
    public List<string> IncludedSpaces { get; set; } = [];
    public List<string> SourceFeatures { get; set; } = [];
    public List<string> Features { get; set; } = [];
    public string PriceDisplay { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;

    public static EventPackageTranslationEditorModel FromJson(string? json, EventPackageResponse englishPackage) =>
        FromPayload(TranslationEditorHelper.TryDeserialize<EventPackageTranslationPayload>(json), englishPackage);

    public static EventPackageTranslationEditorModel FromPayload(
        EventPackageTranslationPayload? payload,
        EventPackageResponse englishPackage)
    {
        ArgumentNullException.ThrowIfNull(englishPackage);

        var model = new EventPackageTranslationEditorModel
        {
            Name = payload?.Name ?? string.Empty,
            GuestTierLabel = payload?.GuestTierLabel ?? string.Empty,
            PriceDisplay = payload?.PriceDisplay ?? string.Empty,
            Summary = payload?.Summary ?? string.Empty
        };

        for (var i = 0; i < englishPackage.IncludedSpaces.Count; i++)
        {
            model.SourceIncludedSpaces.Add(englishPackage.IncludedSpaces[i]);
            var overlayVal = payload?.IncludedSpaces is not null && i < payload.IncludedSpaces.Count
                ? payload.IncludedSpaces[i] ?? string.Empty
                : string.Empty;
            model.IncludedSpaces.Add(overlayVal);
        }

        for (var i = 0; i < englishPackage.Features.Count; i++)
        {
            model.SourceFeatures.Add(englishPackage.Features[i]);
            var overlayVal = payload?.Features is not null && i < payload.Features.Count
                ? payload.Features[i] ?? string.Empty
                : string.Empty;
            model.Features.Add(overlayVal);
        }

        return model;
    }

    public EventPackageTranslationPayload ToPayload() =>
        new(
            Name: TranslationEditorHelper.NormalizeOptional(Name),
            GuestTierLabel: TranslationEditorHelper.NormalizeOptional(GuestTierLabel),
            IncludedSpaces: TranslationEditorHelper.NormalizeSparseList(IncludedSpaces),
            Features: TranslationEditorHelper.NormalizeSparseList(Features),
            PriceDisplay: TranslationEditorHelper.NormalizeOptional(PriceDisplay),
            Summary: TranslationEditorHelper.NormalizeOptional(Summary));

    public string ToJson() =>
        JsonSerializer.Serialize(ToPayload(), TranslationEditorHelper.SparseJsonOptions);

    public bool MatchesSavedJson(string? savedJson) =>
        string.Equals(
            ToJson(),
            TranslationEditorHelper.NormalizeSavedJson<EventPackageTranslationPayload>(savedJson),
            StringComparison.Ordinal);
}

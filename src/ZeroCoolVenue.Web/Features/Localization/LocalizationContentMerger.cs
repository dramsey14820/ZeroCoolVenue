using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Shared.UI.Features.Vendors;

namespace ZeroCoolVenue.Web.Features.Localization;

public static class LocalizationContentMerger
{
    public static PublicCmsPageResponse MergeCmsPage(
        PublicCmsPageResponse englishPage,
        IReadOnlyList<CmsPageTranslationPayload> overlaysLeastToMostSpecific)
    {
        ArgumentNullException.ThrowIfNull(englishPage);
        ArgumentNullException.ThrowIfNull(overlaysLeastToMostSpecific);

        if (overlaysLeastToMostSpecific.Count == 0)
        {
            return englishPage;
        }

        var current = englishPage;
        foreach (var overlay in overlaysLeastToMostSpecific)
        {
            if (overlay is null)
            {
                continue;
            }

            var blockMap = BuildBlockMap(overlay.Blocks);
            var mergedBlocks = current.Blocks
                .Select(block => blockMap.TryGetValue(block.Id, out var blockOverlay)
                    ? MergeBlock(block, blockOverlay)
                    : block)
                .ToList();

            current = current with
            {
                Title = Pick(overlay.Title, current.Title),
                MetaDescription = PickNullable(overlay.MetaDescription, current.MetaDescription),
                Blocks = mergedBlocks
            };
        }

        return current;
    }

    public static HomePageContentDto MergeHomePage(
        HomePageContentDto englishContent,
        IReadOnlyList<HomePageTranslationPayload> overlaysLeastToMostSpecific)
    {
        ArgumentNullException.ThrowIfNull(englishContent);
        ArgumentNullException.ThrowIfNull(overlaysLeastToMostSpecific);

        if (overlaysLeastToMostSpecific.Count == 0)
        {
            return englishContent;
        }

        var current = englishContent;
        foreach (var overlay in overlaysLeastToMostSpecific)
        {
            if (overlay is null)
            {
                continue;
            }

            current = current with
            {
                Hero = overlay.Hero is null ? current.Hero : MergeHero(current.Hero, overlay.Hero),
                VenueFilm = overlay.VenueFilm is null ? current.VenueFilm : MergeVenueFilm(current.VenueFilm, overlay.VenueFilm),
                About = overlay.About is null ? current.About : MergeAbout(current.About, overlay.About),
                Experiences = overlay.Experiences is null ? current.Experiences : MergeExperiences(current.Experiences, overlay.Experiences),
                GalleryPreview = overlay.GalleryPreview is null ? current.GalleryPreview : MergeGalleryPreview(current.GalleryPreview, overlay.GalleryPreview),
                TourBanner = overlay.TourBanner is null ? current.TourBanner : MergeTourBanner(current.TourBanner, overlay.TourBanner),
                Footer = overlay.Footer is null ? current.Footer : MergeFooter(current.Footer, overlay.Footer)
            };
        }

        return current;
    }

    public static SiteNavigationConfigDto MergeSiteNavigation(
        SiteNavigationConfigDto englishNavigation,
        IReadOnlyList<SiteNavigationTranslationPayload> overlaysLeastToMostSpecific)
    {
        ArgumentNullException.ThrowIfNull(englishNavigation);
        ArgumentNullException.ThrowIfNull(overlaysLeastToMostSpecific);

        if (overlaysLeastToMostSpecific.Count == 0)
        {
            return englishNavigation;
        }

        var current = englishNavigation;
        foreach (var overlay in overlaysLeastToMostSpecific)
        {
            if (overlay is null)
            {
                continue;
            }

            current = current with
            {
                HeaderLinks = MergeNavLinks(current.HeaderLinks, overlay.HeaderLinks),
                PrimaryCta = current.PrimaryCta with
                {
                    Label = Pick(overlay.PrimaryCtaLabel, current.PrimaryCta.Label)
                },
                UtilityLinks = MergeNavLinks(current.UtilityLinks, overlay.UtilityLinks),
                FooterColumns = MergeFooterColumns(current.FooterColumns, overlay.FooterColumns)
            };
        }

        return current;
    }

    public static VenueSpaceResponse MergeVenueSpace(
        VenueSpaceResponse englishSpace,
        IReadOnlyList<VenueSpaceTranslationPayload> overlaysLeastToMostSpecific)
    {
        ArgumentNullException.ThrowIfNull(englishSpace);
        ArgumentNullException.ThrowIfNull(overlaysLeastToMostSpecific);

        if (overlaysLeastToMostSpecific.Count == 0)
        {
            return englishSpace;
        }

        var current = englishSpace;
        foreach (var overlay in overlaysLeastToMostSpecific)
        {
            if (overlay is null)
            {
                continue;
            }

            current = current with
            {
                Name = Pick(overlay.Name, current.Name),
                Description = Pick(overlay.Description, current.Description),
                Amenities = MergeStringList(current.Amenities, overlay.Amenities),
                AvailabilityLabel = PickNullable(overlay.AvailabilityLabel, current.AvailabilityLabel),
                BadgeLabel = PickNullable(overlay.BadgeLabel, current.BadgeLabel),
                BestFor = PickNullable(overlay.BestFor, current.BestFor)
            };
        }

        return current;
    }

    public static EventPackageResponse MergeEventPackage(
        EventPackageResponse englishPackage,
        IReadOnlyList<EventPackageTranslationPayload> overlaysLeastToMostSpecific)
    {
        ArgumentNullException.ThrowIfNull(englishPackage);
        ArgumentNullException.ThrowIfNull(overlaysLeastToMostSpecific);

        if (overlaysLeastToMostSpecific.Count == 0)
        {
            return englishPackage;
        }

        var current = englishPackage;
        foreach (var overlay in overlaysLeastToMostSpecific)
        {
            if (overlay is null)
            {
                continue;
            }

            current = current with
            {
                Name = Pick(overlay.Name, current.Name),
                GuestTierLabel = Pick(overlay.GuestTierLabel, current.GuestTierLabel),
                IncludedSpaces = MergeStringList(current.IncludedSpaces, overlay.IncludedSpaces),
                Features = MergeStringList(current.Features, overlay.Features),
                PriceDisplay = Pick(overlay.PriceDisplay, current.PriceDisplay),
                Summary = PickNullable(overlay.Summary, current.Summary)
            };
        }

        return current;
    }

    public static VenueVendorSummaryDto MergeVenueVendor(
        VenueVendorSummaryDto englishVendor,
        IReadOnlyList<VenueVendorTranslationPayload> overlaysLeastToMostSpecific)
    {
        ArgumentNullException.ThrowIfNull(englishVendor);
        ArgumentNullException.ThrowIfNull(overlaysLeastToMostSpecific);

        if (overlaysLeastToMostSpecific.Count == 0)
        {
            return englishVendor;
        }

        var current = englishVendor;
        foreach (var overlay in overlaysLeastToMostSpecific)
        {
            if (overlay is null)
            {
                continue;
            }

            current = current with
            {
                DisplayName = Pick(overlay.DisplayName, current.DisplayName),
                EffectiveDescription = PickNullable(overlay.Description, current.EffectiveDescription)
            };
        }

        return current;
    }

    public static VendorOfferingDto MergeVendorOffering(
        VendorOfferingDto englishOffering,
        IReadOnlyList<VendorOfferingTranslationPayload> overlaysLeastToMostSpecific)
    {
        ArgumentNullException.ThrowIfNull(englishOffering);
        ArgumentNullException.ThrowIfNull(overlaysLeastToMostSpecific);

        if (overlaysLeastToMostSpecific.Count == 0)
        {
            return englishOffering;
        }

        var current = englishOffering;
        foreach (var overlay in overlaysLeastToMostSpecific)
        {
            if (overlay is null)
            {
                continue;
            }

            current = current with
            {
                Name = Pick(overlay.Name, current.Name),
                Description = Pick(overlay.Description, current.Description)
            };
        }

        return current;
    }

    private static Dictionary<string, CmsBlockTranslationDto> BuildBlockMap(
        IReadOnlyList<CmsBlockTranslationDto>? blocks)
    {
        var map = new Dictionary<string, CmsBlockTranslationDto>(StringComparer.Ordinal);
        if (blocks is null)
        {
            return map;
        }

        foreach (var block in blocks)
        {
            if (!string.IsNullOrWhiteSpace(block.BlockId))
            {
                map[block.BlockId] = block;
            }
        }

        return map;
    }

    private static CmsBlockDto MergeBlock(CmsBlockDto source, CmsBlockTranslationDto overlay)
    {
        var mergedItems = source.Items;
        if (source.Items is not null && overlay.Items is { Count: > 0 })
        {
            var itemMap = new Dictionary<int, CmsBlockItemTranslationDto>();
            foreach (var itemOverlay in overlay.Items)
            {
                itemMap[itemOverlay.Index] = itemOverlay;
            }

            mergedItems = source.Items
                .Select((item, index) => itemMap.TryGetValue(index, out var itemOverlay)
                    ? item with
                    {
                        Heading = Pick(itemOverlay.Heading, item.Heading),
                        Body = Pick(itemOverlay.Body, item.Body),
                        MediaAlt = PickNullable(itemOverlay.MediaAlt, item.MediaAlt),
                        LinkLabel = PickNullable(itemOverlay.LinkLabel, item.LinkLabel),
                        Badge = PickNullable(itemOverlay.Badge, item.Badge)
                    }
                    : item)
                .ToList();
        }

        return source with
        {
            Eyebrow = PickNullable(overlay.Eyebrow, source.Eyebrow),
            Heading = PickNullable(overlay.Heading, source.Heading),
            Subheading = PickNullable(overlay.Subheading, source.Subheading),
            Body = PickNullable(overlay.Body, source.Body),
            MediaAlt = PickNullable(overlay.MediaAlt, source.MediaAlt),
            CtaLabel = PickNullable(overlay.CtaLabel, source.CtaLabel),
            SecondaryCtaLabel = PickNullable(overlay.SecondaryCtaLabel, source.SecondaryCtaLabel),
            Items = mergedItems
        };
    }

    private static HomeHeroConfigDto MergeHero(HomeHeroConfigDto source, HomeHeroTranslationDto overlay) =>
        source with
        {
            Kicker = Pick(overlay.Kicker, source.Kicker),
            Headline = Pick(overlay.Headline, source.Headline),
            FormerlyLine = PickNullable(overlay.FormerlyLine, source.FormerlyLine),
            Subheadline = Pick(overlay.Subheadline, source.Subheadline),
            EventTypesLine = Pick(overlay.EventTypesLine, source.EventTypesLine),
            AddressDisplay = Pick(overlay.AddressDisplay, source.AddressDisplay),
            PrimaryCtaLabel = Pick(overlay.PrimaryCtaLabel, source.PrimaryCtaLabel),
            BackgroundImageAlt = Pick(overlay.BackgroundImageAlt, source.BackgroundImageAlt)
        };

    private static HomeVenueFilmConfigDto MergeVenueFilm(HomeVenueFilmConfigDto source, HomeVenueFilmTranslationDto overlay) =>
        source with
        {
            VideoUrlEn = PickNullable(overlay.VideoUrl, source.VideoUrlEn),
            Eyebrow = Pick(overlay.Eyebrow, source.Eyebrow),
            Headline = Pick(overlay.Headline, source.Headline),
            Body = Pick(overlay.Body, source.Body),
            CtaLabel = Pick(overlay.CtaLabel, source.CtaLabel)
        };

    private static HomeAboutConfigDto MergeAbout(HomeAboutConfigDto source, HomeAboutTranslationDto overlay) =>
        source with
        {
            Eyebrow = Pick(overlay.Eyebrow, source.Eyebrow),
            HeadlinePrefix = Pick(overlay.HeadlinePrefix, source.HeadlinePrefix),
            FormerlyCallout = PickNullable(overlay.FormerlyCallout, source.FormerlyCallout),
            HeadlineSuffix = Pick(overlay.HeadlineSuffix, source.HeadlineSuffix),
            Body = Pick(overlay.Body, source.Body),
            CtaLabel = Pick(overlay.CtaLabel, source.CtaLabel),
            ImageAlt = Pick(overlay.ImageAlt, source.ImageAlt)
        };

    private static HomeExperiencesConfigDto MergeExperiences(
        HomeExperiencesConfigDto source,
        HomeExperiencesTranslationDto overlay)
    {
        var cards = source.Cards;
        if (overlay.Cards is { Count: > 0 })
        {
            var cardMap = new Dictionary<int, HomeExperienceCardTranslationDto>();
            foreach (var cardOverlay in overlay.Cards)
            {
                cardMap[cardOverlay.Index] = cardOverlay;
            }

            cards = source.Cards
                .Select((card, index) => cardMap.TryGetValue(index, out var cardOverlay)
                    ? card with
                    {
                        Label = Pick(cardOverlay.Label, card.Label),
                        AltText = Pick(cardOverlay.AltText, card.AltText)
                    }
                    : card)
                .ToList();
        }

        return source with
        {
            Eyebrow = Pick(overlay.Eyebrow, source.Eyebrow),
            Headline = Pick(overlay.Headline, source.Headline),
            FooterText = Pick(overlay.FooterText, source.FooterText),
            Cards = cards
        };
    }

    private static HomeGalleryPreviewConfigDto MergeGalleryPreview(
        HomeGalleryPreviewConfigDto source,
        HomeGalleryPreviewTranslationDto overlay)
    {
        var slots = source.Slots;
        if (overlay.Slots is { Count: > 0 })
        {
            var slotMap = new Dictionary<int, HomeGallerySlotTranslationDto>();
            foreach (var slotOverlay in overlay.Slots)
            {
                slotMap[slotOverlay.Index] = slotOverlay;
            }

            slots = source.Slots
                .Select((slot, index) => slotMap.TryGetValue(index, out var slotOverlay)
                    ? slot with
                    {
                        CategoryLabel = Pick(slotOverlay.CategoryLabel, slot.CategoryLabel),
                        CaptionHeadline = Pick(slotOverlay.CaptionHeadline, slot.CaptionHeadline),
                        AltText = Pick(slotOverlay.AltText, slot.AltText)
                    }
                    : slot)
                .ToList();
        }

        return source with
        {
            Eyebrow = Pick(overlay.Eyebrow, source.Eyebrow),
            Headline = Pick(overlay.Headline, source.Headline),
            Intro = Pick(overlay.Intro, source.Intro),
            CtaLabel = Pick(overlay.CtaLabel, source.CtaLabel),
            Slots = slots
        };
    }

    private static HomeTourBannerConfigDto MergeTourBanner(
        HomeTourBannerConfigDto source,
        HomeTourBannerTranslationDto overlay) =>
        source with
        {
            Eyebrow = Pick(overlay.Eyebrow, source.Eyebrow),
            Headline = Pick(overlay.Headline, source.Headline),
            Body = Pick(overlay.Body, source.Body),
            CtaLabel = Pick(overlay.CtaLabel, source.CtaLabel),
            BackgroundImageAlt = Pick(overlay.BackgroundImageAlt, source.BackgroundImageAlt)
        };

    private static HomeFooterConfigDto MergeFooter(HomeFooterConfigDto source, HomeFooterTranslationDto overlay) =>
        source with
        {
            Tagline = Pick(overlay.Tagline, source.Tagline),
            Description = Pick(overlay.Description, source.Description),
            LegacyName = PickNullable(overlay.LegacyName, source.LegacyName),
            AttributionText = PickNullable(overlay.AttributionText, source.AttributionText)
        };

    private static IReadOnlyList<SiteNavLinkDto> MergeNavLinks(
        IReadOnlyList<SiteNavLinkDto> sourceLinks,
        IReadOnlyList<SiteNavLinkTranslationDto>? overlays)
    {
        if (overlays is not { Count: > 0 })
        {
            return sourceLinks;
        }

        var map = new Dictionary<int, SiteNavLinkTranslationDto>();
        foreach (var item in overlays)
        {
            map[item.Index] = item;
        }

        return sourceLinks
            .Select((link, index) => map.TryGetValue(index, out var itemOverlay)
                ? link with { Label = Pick(itemOverlay.Label, link.Label) }
                : link)
            .ToList();
    }

    private static IReadOnlyList<SiteFooterColumnDto> MergeFooterColumns(
        IReadOnlyList<SiteFooterColumnDto> sourceColumns,
        IReadOnlyList<SiteFooterColumnTranslationDto>? overlays)
    {
        if (overlays is not { Count: > 0 })
        {
            return sourceColumns;
        }

        var map = new Dictionary<int, SiteFooterColumnTranslationDto>();
        foreach (var col in overlays)
        {
            map[col.Index] = col;
        }

        return sourceColumns
            .Select((col, index) => map.TryGetValue(index, out var colOverlay)
                ? col with
                {
                    Heading = Pick(colOverlay.Heading, col.Heading),
                    Links = MergeNavLinks(col.Links, colOverlay.Links)
                }
                : col)
            .ToList();
    }

    private static IReadOnlyList<string> MergeStringList(
        IReadOnlyList<string> source,
        IReadOnlyList<string?>? overlay)
    {
        if (overlay is not { Count: > 0 })
        {
            return source;
        }

        return source
            .Select((item, index) => index < overlay.Count ? Pick(overlay[index], item) : item)
            .ToList();
    }

    private static string Pick(string? overlay, string fallback) =>
        string.IsNullOrWhiteSpace(overlay) ? fallback : overlay;

    private static string? PickNullable(string? overlay, string? fallback) =>
        string.IsNullOrWhiteSpace(overlay) ? fallback : overlay;
}

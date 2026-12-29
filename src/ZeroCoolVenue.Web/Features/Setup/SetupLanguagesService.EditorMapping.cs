using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Shared.UI.Features.Homepage;
using ZeroCoolVenue.Shared.UI.Features.Localization;
using ZeroCoolVenue.Shared.UI.Features.Setup;
using ZeroCoolVenue.Shared.UI.Features.Storefront;
using ZeroCoolVenue.Web.Features.Homepage;
using ZeroCoolVenue.Web.Infrastructure.Persistence;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.Setup;

public sealed partial class SetupLanguagesService
{
    private static async Task<(string AreaLabel, IReadOnlyList<SetupTranslationFieldDto> Fields)?> BuildEditorFieldsAsync(
        AppDbContext dbContext,
        Tenant tenant,
        string entityType,
        Guid effectiveEntityId,
        string? draftJson,
        CancellationToken cancellationToken)
    {
        switch (entityType)
        {
            case LocalizableEntityTypes.HomePage:
            {
                var english = DeserializeHomeContent(tenant.HomePageConfigJson);
                var model = HomePageTranslationEditorModel.FromJson(draftJson, english);
                var fields = new List<SetupTranslationFieldDto>
                {
                    CreateField("Hero.Kicker", "Hero", "Kicker", english.Hero.Kicker, model.HeroKicker, false),
                    CreateField("Hero.Headline", "Hero", "Headline", english.Hero.Headline, model.HeroHeadline, false),
                    CreateField("Hero.Subheadline", "Hero", "Subheadline", english.Hero.Subheadline, model.HeroSubheadline, true),
                    CreateField("Hero.PrimaryCtaLabel", "Hero", "Primary Button", english.Hero.PrimaryCtaLabel, model.HeroPrimaryCtaLabel, false),
                    CreateField("About.Eyebrow", "About Section", "Eyebrow", english.About.Eyebrow, model.AboutEyebrow, false),
                    CreateField("About.Body", "About Section", "About Body", english.About.Body, model.AboutBody, true),
                    CreateField("About.CtaLabel", "About Section", "About Button", english.About.CtaLabel, model.AboutCtaLabel, false),
                    CreateField("TourBanner.Headline", "Tour Banner", "Headline", english.TourBanner.Headline, model.TourHeadline, false),
                    CreateField("TourBanner.Body", "Tour Banner", "Body", english.TourBanner.Body, model.TourBody, true),
                    CreateField("TourBanner.CtaLabel", "Tour Banner", "Button Label", english.TourBanner.CtaLabel, model.TourCtaLabel, false),
                    CreateField("Footer.Tagline", "Footer", "Tagline", english.Footer.Tagline, model.FooterTagline, false),
                    CreateField("Footer.Description", "Footer", "Description", english.Footer.Description, model.FooterDescription, true)
                };
                return ("Homepage", fields);
            }

            case LocalizableEntityTypes.SiteNavigation:
            {
                var english = DeserializeNavigationDraft(tenant.SiteNavigationJson);
                var model = SiteNavigationTranslationEditorModel.FromJson(draftJson, english);
                var fields = new List<SetupTranslationFieldDto>
                {
                    CreateField("PrimaryCtaLabel", "Primary CTA", "Primary Button Label", model.SourcePrimaryCtaLabel, model.PrimaryCtaLabel, false)
                };

                for (var i = 0; i < model.SourceHeaderLabels.Count; i++)
                {
                    fields.Add(CreateField(
                        string.Create(CultureInfo.InvariantCulture, $"Header.{i}"),
                        "Header Links",
                        string.Create(CultureInfo.InvariantCulture, $"Header Link {i + 1}"),
                        model.SourceHeaderLabels[i],
                        model.HeaderLabels[i],
                        false));
                }

                for (var c = 0; c < model.FooterColumns.Count; c++)
                {
                    var col = model.FooterColumns[c];
                    fields.Add(CreateField(
                        string.Create(CultureInfo.InvariantCulture, $"FooterCol.{c}.Heading"),
                        "Footer Headings",
                        string.Create(CultureInfo.InvariantCulture, $"Column {c + 1} Heading"),
                        col.SourceHeading,
                        col.Heading,
                        false));
                }

                return ("Site Navigation", fields);
            }

            case LocalizableEntityTypes.EventPackage:
            {
                var pkg = await dbContext.EventPackages
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.TenantId == tenant.Id && p.Id == effectiveEntityId, cancellationToken);
                if (pkg is null)
                {
                    return null;
                }

                var english = MapEventPackage(pkg);
                var model = EventPackageTranslationEditorModel.FromJson(draftJson, english);
                var fields = new List<SetupTranslationFieldDto>
                {
                    CreateField("Name", "Package Details", "Package Name", english.Name, model.Name, false),
                    CreateField("GuestTierLabel", "Package Details", "Guest Capacity Label", english.GuestTierLabel, model.GuestTierLabel, false),
                    CreateField("PriceDisplay", "Package Details", "Display Price", english.PriceDisplay, model.PriceDisplay, false),
                    CreateField("Summary", "Package Details", "Package Summary", english.Summary ?? string.Empty, model.Summary, true)
                };

                for (var i = 0; i < model.SourceFeatures.Count; i++)
                {
                    fields.Add(CreateField(
                        string.Create(CultureInfo.InvariantCulture, $"Feature.{i}"),
                        "Included Features",
                        string.Create(CultureInfo.InvariantCulture, $"Feature {i + 1}"),
                        model.SourceFeatures[i],
                        model.Features[i],
                        false));
                }

                return (pkg.Name, fields);
            }

            case LocalizableEntityTypes.VenueSpace:
            {
                var space = await dbContext.VenueSpaces
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(s => s.TenantId == tenant.Id && s.Id == effectiveEntityId, cancellationToken);
                if (space is null)
                {
                    return null;
                }

                var english = MapVenueSpace(space);
                var model = VenueSpaceTranslationEditorModel.FromJson(draftJson, english);
                var fields = new List<SetupTranslationFieldDto>
                {
                    CreateField("Name", "Space Details", "Space Name", english.Name, model.Name, false),
                    CreateField("Description", "Space Details", "Space Description", english.Description, model.Description, true),
                    CreateField("AvailabilityLabel", "Space Details", "Availability Label", english.AvailabilityLabel ?? string.Empty, model.AvailabilityLabel, false),
                    CreateField("BadgeLabel", "Space Details", "Badge Label", english.BadgeLabel ?? string.Empty, model.BadgeLabel, false),
                    CreateField("BestFor", "Space Details", "Best For", english.BestFor ?? string.Empty, model.BestFor, false)
                };

                for (var i = 0; i < model.SourceAmenities.Count; i++)
                {
                    fields.Add(CreateField(
                        string.Create(CultureInfo.InvariantCulture, $"Amenity.{i}"),
                        "Amenities",
                        string.Create(CultureInfo.InvariantCulture, $"Amenity {i + 1}"),
                        model.SourceAmenities[i],
                        model.Amenities[i],
                        false));
                }

                return (space.Name, fields);
            }

            case LocalizableEntityTypes.CmsPage:
            {
                var page = await dbContext.CmsPages
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.TenantId == tenant.Id && p.Id == effectiveEntityId, cancellationToken);
                if (page is null)
                {
                    return null;
                }

                var english = MapCmsPage(page);
                var model = CmsPageTranslationEditorModel.FromJson(draftJson, english);
                var fields = new List<SetupTranslationFieldDto>
                {
                    CreateField("Title", "Page Metadata", "Page Title", english.Title, model.Title, false),
                    CreateField("MetaDescription", "Page Metadata", "SEO Meta Description", english.MetaDescription ?? string.Empty, model.MetaDescription, true)
                };

                for (var i = 0; i < model.Blocks.Count; i++)
                {
                    var block = model.Blocks[i];
                    var section = string.Create(CultureInfo.InvariantCulture, $"Block {i + 1}: {block.BlockType}");
                    if (!string.IsNullOrWhiteSpace(block.SourceHeading) || !string.IsNullOrWhiteSpace(block.Heading))
                    {
                        fields.Add(CreateField(
                            string.Create(CultureInfo.InvariantCulture, $"Block.{i}.Heading"),
                            section,
                            "Heading",
                            block.SourceHeading ?? string.Empty,
                            block.Heading,
                            false));
                    }

                    if (!string.IsNullOrWhiteSpace(block.SourceBody) || !string.IsNullOrWhiteSpace(block.Body))
                    {
                        fields.Add(CreateField(
                            string.Create(CultureInfo.InvariantCulture, $"Block.{i}.Body"),
                            section,
                            "Body Copy",
                            block.SourceBody ?? string.Empty,
                            block.Body,
                            true));
                    }

                    if (!string.IsNullOrWhiteSpace(block.SourceCtaLabel) || !string.IsNullOrWhiteSpace(block.CtaLabel))
                    {
                        fields.Add(CreateField(
                            string.Create(CultureInfo.InvariantCulture, $"Block.{i}.CtaLabel"),
                            section,
                            "Button Label",
                            block.SourceCtaLabel ?? string.Empty,
                            block.CtaLabel,
                            false));
                    }
                }

                return (page.Title, fields);
            }

            default:
                return null;
        }
    }

    private static async Task<string?> BuildSerializedPayloadAsync(
        AppDbContext dbContext,
        Tenant tenant,
        string entityType,
        Guid effectiveEntityId,
        string? existingDraftJson,
        IReadOnlyDictionary<string, string?> values,
        CancellationToken cancellationToken)
    {
        string GetVal(string key, string fallback) =>
            values.TryGetValue(key, out var v) ? SanitizeFieldValue(v) : fallback;

        switch (entityType)
        {
            case LocalizableEntityTypes.HomePage:
            {
                var english = DeserializeHomeContent(tenant.HomePageConfigJson);
                var model = HomePageTranslationEditorModel.FromJson(existingDraftJson, english);
                model.HeroKicker = GetVal("Hero.Kicker", model.HeroKicker);
                model.HeroHeadline = GetVal("Hero.Headline", model.HeroHeadline);
                model.HeroSubheadline = GetVal("Hero.Subheadline", model.HeroSubheadline);
                model.HeroPrimaryCtaLabel = GetVal("Hero.PrimaryCtaLabel", model.HeroPrimaryCtaLabel);
                model.AboutEyebrow = GetVal("About.Eyebrow", model.AboutEyebrow);
                model.AboutBody = GetVal("About.Body", model.AboutBody);
                model.AboutCtaLabel = GetVal("About.CtaLabel", model.AboutCtaLabel);
                model.TourHeadline = GetVal("TourBanner.Headline", model.TourHeadline);
                model.TourBody = GetVal("TourBanner.Body", model.TourBody);
                model.TourCtaLabel = GetVal("TourBanner.CtaLabel", model.TourCtaLabel);
                model.FooterTagline = GetVal("Footer.Tagline", model.FooterTagline);
                model.FooterDescription = GetVal("Footer.Description", model.FooterDescription);
                return model.ToJson();
            }

            case LocalizableEntityTypes.SiteNavigation:
            {
                var english = DeserializeNavigationDraft(tenant.SiteNavigationJson);
                var model = SiteNavigationTranslationEditorModel.FromJson(existingDraftJson, english);
                model.PrimaryCtaLabel = GetVal("PrimaryCtaLabel", model.PrimaryCtaLabel);
                for (var i = 0; i < model.HeaderLabels.Count; i++)
                {
                    model.HeaderLabels[i] = GetVal(string.Create(CultureInfo.InvariantCulture, $"Header.{i}"), model.HeaderLabels[i]);
                }

                for (var c = 0; c < model.FooterColumns.Count; c++)
                {
                    model.FooterColumns[c].Heading = GetVal(
                        string.Create(CultureInfo.InvariantCulture, $"FooterCol.{c}.Heading"),
                        model.FooterColumns[c].Heading);
                }

                return model.ToJson();
            }

            case LocalizableEntityTypes.EventPackage:
            {
                var pkg = await dbContext.EventPackages
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.TenantId == tenant.Id && p.Id == effectiveEntityId, cancellationToken);
                if (pkg is null)
                {
                    return null;
                }

                var english = MapEventPackage(pkg);
                var model = EventPackageTranslationEditorModel.FromJson(existingDraftJson, english);
                model.Name = GetVal("Name", model.Name);
                model.GuestTierLabel = GetVal("GuestTierLabel", model.GuestTierLabel);
                model.PriceDisplay = GetVal("PriceDisplay", model.PriceDisplay);
                model.Summary = GetVal("Summary", model.Summary);
                for (var i = 0; i < model.Features.Count; i++)
                {
                    model.Features[i] = GetVal(string.Create(CultureInfo.InvariantCulture, $"Feature.{i}"), model.Features[i]);
                }

                return model.ToJson();
            }

            case LocalizableEntityTypes.VenueSpace:
            {
                var space = await dbContext.VenueSpaces
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(s => s.TenantId == tenant.Id && s.Id == effectiveEntityId, cancellationToken);
                if (space is null)
                {
                    return null;
                }

                var english = MapVenueSpace(space);
                var model = VenueSpaceTranslationEditorModel.FromJson(existingDraftJson, english);
                model.Name = GetVal("Name", model.Name);
                model.Description = GetVal("Description", model.Description);
                model.AvailabilityLabel = GetVal("AvailabilityLabel", model.AvailabilityLabel);
                model.BadgeLabel = GetVal("BadgeLabel", model.BadgeLabel);
                model.BestFor = GetVal("BestFor", model.BestFor);
                for (var i = 0; i < model.Amenities.Count; i++)
                {
                    model.Amenities[i] = GetVal(string.Create(CultureInfo.InvariantCulture, $"Amenity.{i}"), model.Amenities[i]);
                }

                return model.ToJson();
            }

            case LocalizableEntityTypes.CmsPage:
            {
                var page = await dbContext.CmsPages
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .FirstOrDefaultAsync(p => p.TenantId == tenant.Id && p.Id == effectiveEntityId, cancellationToken);
                if (page is null)
                {
                    return null;
                }

                var english = MapCmsPage(page);
                var model = CmsPageTranslationEditorModel.FromJson(existingDraftJson, english);
                model.Title = GetVal("Title", model.Title);
                model.MetaDescription = GetVal("MetaDescription", model.MetaDescription);
                for (var i = 0; i < model.Blocks.Count; i++)
                {
                    var block = model.Blocks[i];
                    block.Heading = GetVal(string.Create(CultureInfo.InvariantCulture, $"Block.{i}.Heading"), block.Heading);
                    block.Body = GetVal(string.Create(CultureInfo.InvariantCulture, $"Block.{i}.Body"), block.Body);
                    block.CtaLabel = GetVal(string.Create(CultureInfo.InvariantCulture, $"Block.{i}.CtaLabel"), block.CtaLabel);
                }

                return model.ToJson();
            }

            default:
                return null;
        }
    }

    private static SetupTranslationFieldDto CreateField(
        string key,
        string sectionLabel,
        string fieldLabel,
        string englishValue,
        string translatedValue,
        bool isMultiline) =>
        new(
            FieldKey: key,
            SectionLabel: sectionLabel,
            FieldLabel: fieldLabel,
            EnglishValue: englishValue,
            TranslatedValue: translatedValue,
            IsMultiline: isMultiline,
            HasEnglishPlaceholder: TranslationPlaceholderDetector.ContainsPlaceholder(englishValue),
            HasTranslatedPlaceholder: TranslationPlaceholderDetector.ContainsPlaceholder(translatedValue));

    private static bool HasHomePlaceholder(HomePageContentDto home) =>
        TranslationPlaceholderDetector.ContainsPlaceholder(home.Hero.Kicker)
        || TranslationPlaceholderDetector.ContainsPlaceholder(home.Hero.Headline)
        || TranslationPlaceholderDetector.ContainsPlaceholder(home.Hero.Subheadline)
        || TranslationPlaceholderDetector.ContainsPlaceholder(home.About.Body)
        || TranslationPlaceholderDetector.ContainsPlaceholder(home.TourBanner.Headline)
        || TranslationPlaceholderDetector.ContainsPlaceholder(home.TourBanner.Body)
        || TranslationPlaceholderDetector.ContainsPlaceholder(home.Footer.Tagline)
        || TranslationPlaceholderDetector.ContainsPlaceholder(home.Footer.Description);

    private static bool HasNavigationPlaceholder(SiteNavigationConfigDto nav) =>
        TranslationPlaceholderDetector.ContainsPlaceholder(nav.PrimaryCta.Label)
        || nav.HeaderLinks.Any(l => TranslationPlaceholderDetector.ContainsPlaceholder(l.Label))
        || nav.FooterColumns.Any(c => TranslationPlaceholderDetector.ContainsPlaceholder(c.Heading));

    private static bool HasPackagePlaceholder(EventPackage pkg) =>
        TranslationPlaceholderDetector.ContainsPlaceholder(pkg.Name)
        || TranslationPlaceholderDetector.ContainsPlaceholder(pkg.GuestTierLabel)
        || TranslationPlaceholderDetector.ContainsPlaceholder(pkg.PriceDisplay)
        || TranslationPlaceholderDetector.ContainsPlaceholder(pkg.Description)
        || TranslationPlaceholderDetector.ContainsPlaceholderInJson(pkg.FeaturesJson);

    private static bool HasSpacePlaceholder(VenueSpace space) =>
        TranslationPlaceholderDetector.ContainsPlaceholder(space.Name)
        || TranslationPlaceholderDetector.ContainsPlaceholder(space.Description)
        || TranslationPlaceholderDetector.ContainsPlaceholderInJson(space.AmenitiesJson);

    private static bool HasCmsPagePlaceholder(CmsPage page) =>
        TranslationPlaceholderDetector.ContainsPlaceholder(page.Title)
        || TranslationPlaceholderDetector.ContainsPlaceholder(page.MetaDescription)
        || TranslationPlaceholderDetector.ContainsPlaceholderInJson(page.DraftBlocksJson);

    private static EventPackageResponse MapEventPackage(EventPackage pkg) =>
        new(
            Id: pkg.Id,
            Slug: pkg.Slug,
            Name: pkg.Name,
            GuestTierLabel: pkg.GuestTierLabel,
            IncludedSpaces: DeserializeStringList(pkg.IncludedSpacesJson),
            Features: DeserializeStringList(pkg.FeaturesJson),
            PriceDisplay: pkg.PriceDisplay,
            PriceCents: pkg.PriceCents,
            SortOrder: pkg.SortOrder,
            IsActive: pkg.IsActive,
            Summary: pkg.Description);

    private static VenueSpaceResponse MapVenueSpace(VenueSpace space) =>
        new(
            Id: space.Id,
            Slug: space.Slug,
            Name: space.Name,
            CapacityMin: space.CapacityMin,
            CapacityMax: space.CapacityMax,
            Description: space.Description,
            Amenities: DeserializeStringList(space.AmenitiesJson),
            SortOrder: space.SortOrder,
            IsActive: space.IsActive);

    private static CmsPageDetailResponse MapCmsPage(CmsPage page)
    {
        var draftBlocks = TryDeserialize<List<CmsBlockDto>>(page.DraftBlocksJson) ?? [];
        var publishedBlocks = string.IsNullOrWhiteSpace(page.PublishedBlocksJson)
            ? null
            : TryDeserialize<List<CmsBlockDto>>(page.PublishedBlocksJson);

        return new CmsPageDetailResponse(
            Id: page.Id,
            Slug: page.Slug,
            Title: page.Title,
            MetaDescription: page.MetaDescription,
            IsBuiltIn: page.IsBuiltIn,
            IsEnabled: page.IsEnabled,
            IncludeInSitemap: page.IncludeInSitemap,
            Status: page.Status,
            HasUnpublishedChanges: !string.Equals(page.DraftBlocksJson, page.PublishedBlocksJson, StringComparison.Ordinal),
            SortOrder: page.SortOrder,
            DraftBlocks: draftBlocks,
            PublishedBlocks: publishedBlocks,
            CreatedAtUtc: page.CreatedAtUtc,
            UpdatedAtUtc: page.UpdatedAtUtc,
            PublishedAtUtc: page.PublishedAtUtc);
    }

    private static HomePageContentDto DeserializeHomeContent(string? json)
    {
        if (HasNonEmptyJsonObject(json))
        {
            var parsed = TryDeserialize<HomePageContentDto>(json!);
            if (parsed is not null && parsed.Hero is not null && parsed.About is not null && parsed.TourBanner is not null && parsed.Footer is not null)
            {
                return parsed;
            }
        }

        return HomePageDefaults.CreateOasisContent();
    }

    private static SiteNavigationConfigDto DeserializeNavigationDraft(string? json)
    {
        if (HasNonEmptyJsonObject(json))
        {
            var envelope = TryDeserialize<SiteNavigationEnvelope>(json!);
            if (envelope?.Draft is not null && envelope.Draft.HeaderLinks is not null && envelope.Draft.PrimaryCta is not null)
            {
                return envelope.Draft;
            }

            var direct = TryDeserialize<SiteNavigationConfigDto>(json!);
            if (direct is not null && direct.HeaderLinks is not null && direct.PrimaryCta is not null)
            {
                return direct;
            }
        }

        return SiteNavigationDefaults.CreateDefault();
    }

    private static List<string> DeserializeStringList(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? []
            : (TryDeserialize<List<string>>(json) ?? []);

    private static string SanitizeFieldValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= MaxFieldValueLength ? trimmed : trimmed[..MaxFieldValueLength];
    }

    private sealed record SiteNavigationEnvelope(
        SiteNavigationConfigDto? Draft,
        SiteNavigationConfigDto? Published);
}

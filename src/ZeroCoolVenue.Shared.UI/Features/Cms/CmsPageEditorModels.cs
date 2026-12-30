using System.Text;

namespace ZeroCoolVenue.Shared.UI.Features.Cms;

public sealed record CmsBlockTypeOption(string Type, string Label, string Description);

public sealed record CmsVariantOption(string Value, string Label);

public sealed record CmsMediaPickRequest(
    int BlockIndex,
    int? ItemIndex,
    string TargetField,
    string? InitialMediaType,
    bool LockMediaType);

public static class CmsPageEditorLimits
{
    public const int MaxSlugLength = 100;
    public const int MaxTitleLength = 200;
    public const int MaxMetaDescriptionLength = 500;
    public const int MaxBlocksPerPage = 30;
    public const int MaxItemsPerBlock = 30;
    public const int MaxBlockHeadingLength = 250;
    public const int MaxBlockSubheadingLength = 1000;
    public const int MaxBlockBodyLength = 8000;
    public const int MaxItemBodyLength = 4000;
    public const int MaxLabelLength = 80;
    public const int MaxShortFieldLength = 250;
    public const int MaxUrlLength = 1000;
    public const long MaxImageUploadBytes = 10 * 1024 * 1024;
    public const long MaxVideoUploadBytes = 50 * 1024 * 1024;

    private static readonly Dictionary<string, string[]> AllowedImageMimeExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["image/jpeg"] = [".jpg", ".jpeg"],
            ["image/png"] = [".png"],
            ["image/webp"] = [".webp"],
            ["image/avif"] = [".avif"]
        };

    private static readonly Dictionary<string, string[]> AllowedVideoMimeExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["video/mp4"] = [".mp4"],
            ["video/webm"] = [".webm"]
        };

    public static IReadOnlyList<CmsBlockTypeOption> BlockTypeOptions { get; } =
    [
        new(CmsBlockTypes.PageHero, "Page Hero", "Top header banner with eyebrow, headline, intro, and CTA buttons."),
        new(CmsBlockTypes.SplitTextMedia, "Split Text & Media", "Two-column editorial story paired with a venue image."),
        new(CmsBlockTypes.FeatureCards, "Feature Cards", "Three-column highlight cards, editorial pillars, or guest reviews."),
        new(CmsBlockTypes.FaqAccordion, "FAQ Accordion", "Question-and-answer cards or collapsible accordion items."),
        new(CmsBlockTypes.VideoShowcase, "Video Showcase", "YouTube/Vimeo embed or uploaded MP4/WebM video with optional poster."),
        new(CmsBlockTypes.GalleryStrip, "Gallery Strip", "Curated photo strip with captions and optional links."),
        new(CmsBlockTypes.CtaBanner, "CTA Banner", "Centered luxury call-to-action banner with primary and secondary buttons."),
        new(CmsBlockTypes.RichText, "Rich Text", "Structured plain-text paragraphs and bullet lists (XSS-safe)."),
        new(CmsBlockTypes.Reviews, "Verified Reviews", "Live approved guest reviews with verified aggregate rating, distribution, and pagination.")
    ];

    public static string GetBlockLabel(string? blockType) =>
        BlockTypeOptions.FirstOrDefault(o => string.Equals(o.Type, blockType, StringComparison.Ordinal))?.Label
        ?? blockType
        ?? "Block";

    public static IReadOnlyList<CmsVariantOption> GetVariantOptions(string? blockType) =>
        blockType switch
        {
            CmsBlockTypes.PageHero =>
            [
                new(string.Empty, "Standard Subpage Hero"),
                new("about", "About Editorial Hero")
            ],
            CmsBlockTypes.SplitTextMedia =>
            [
                new(string.Empty, "Text Left / Image Right"),
                new("reverse", "Image Left / Text Right")
            ],
            CmsBlockTypes.FeatureCards =>
            [
                new(string.Empty, "Standard White Cards"),
                new("about", "Warm Editorial Pillars"),
                new("reviews", "Guest Reviews Showcase")
            ],
            CmsBlockTypes.FaqAccordion =>
            [
                new(string.Empty, "Editorial FAQ Cards"),
                new("accordion", "Collapsible Accordion")
            ],
            _ => [new(string.Empty, "Default")]
        };

    public static string NormalizeSlugDraft(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(raw.Length);
        var lastWasHyphen = false;

        foreach (var ch in raw.Trim().ToLowerInvariant())
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                builder.Append(ch);
                lastWasHyphen = false;
            }
            else if ((ch == '-' || ch == '_' || ch == ' ' || ch == '/') && builder.Length > 0 && !lastWasHyphen)
            {
                builder.Append('-');
                lastWasHyphen = true;
            }

            if (builder.Length >= MaxSlugLength)
            {
                break;
            }
        }

        return builder.ToString().Trim('-');
    }

    public static string? ValidateMediaUpload(
        string? fileName,
        string? contentType,
        long sizeBytes,
        bool allowImage,
        bool allowVideo,
        out bool isVideo)
    {
        isVideo = false;
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "Media file name is required.";
        }

        if (sizeBytes <= 0)
        {
            return "Selected media file is empty.";
        }

        var mime = contentType?.Trim() ?? string.Empty;
        var extension = Path.GetExtension(fileName).ToLowerInvariant();

        if (allowImage && AllowedImageMimeExtensions.TryGetValue(mime, out var imageExts))
        {
            if (string.IsNullOrEmpty(extension) || !imageExts.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                return "Image file extension does not match its content type.";
            }

            if (sizeBytes > MaxImageUploadBytes)
            {
                return "Image file exceeds the 10 MB upload limit.";
            }

            return null;
        }

        if (allowVideo && AllowedVideoMimeExtensions.TryGetValue(mime, out var videoExts))
        {
            isVideo = true;
            if (string.IsNullOrEmpty(extension) || !videoExts.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                return "Video file extension does not match its content type.";
            }

            if (sizeBytes > MaxVideoUploadBytes)
            {
                return "Video file exceeds the 50 MB upload limit.";
            }

            return null;
        }

        return (allowImage, allowVideo) switch
        {
            (true, true) => "Only JPEG, PNG, WebP, AVIF images and MP4 or WebM videos are allowed.",
            (true, false) => "Only JPEG, PNG, WebP, and AVIF images are allowed.",
            (false, true) => "Only MP4 and WebM videos are allowed.",
            _ => "Unsupported media file type."
        };
    }

    public static string? ValidatePosterUpload(string? fileName, string? contentType, long sizeBytes) =>
        ValidateMediaUpload(fileName, contentType, sizeBytes, allowImage: true, allowVideo: false, out _);
}

public sealed class CmsBlockItemEditorModel
{
    public string Heading { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string MediaUrl { get; set; } = string.Empty;
    public string MediaAlt { get; set; } = string.Empty;
    public string LinkLabel { get; set; } = string.Empty;
    public string LinkHref { get; set; } = string.Empty;
    public string Badge { get; set; } = string.Empty;

    public static CmsBlockItemEditorModel FromDto(CmsBlockItemDto dto) =>
        new()
        {
            Heading = dto.Heading ?? string.Empty,
            Body = dto.Body ?? string.Empty,
            MediaUrl = dto.MediaUrl ?? string.Empty,
            MediaAlt = dto.MediaAlt ?? string.Empty,
            LinkLabel = dto.LinkLabel ?? string.Empty,
            LinkHref = dto.LinkHref ?? string.Empty,
            Badge = dto.Badge ?? string.Empty
        };

    public CmsBlockItemDto ToDto() =>
        new(
            Heading: Heading.Trim(),
            Body: Body.Trim(),
            MediaUrl: TrimOrNull(MediaUrl),
            MediaAlt: TrimOrNull(MediaAlt),
            LinkLabel: TrimOrNull(LinkLabel),
            LinkHref: TrimOrNull(LinkHref),
            Badge: TrimOrNull(Badge));

    public bool MatchesDto(CmsBlockItemDto dto) =>
        string.Equals(Heading.Trim(), (dto.Heading ?? string.Empty).Trim(), StringComparison.Ordinal)
        && string.Equals(Body.Trim(), (dto.Body ?? string.Empty).Trim(), StringComparison.Ordinal)
        && string.Equals(TrimOrNull(MediaUrl), TrimOrNull(dto.MediaUrl), StringComparison.Ordinal)
        && string.Equals(TrimOrNull(MediaAlt), TrimOrNull(dto.MediaAlt), StringComparison.Ordinal)
        && string.Equals(TrimOrNull(LinkLabel), TrimOrNull(dto.LinkLabel), StringComparison.Ordinal)
        && string.Equals(TrimOrNull(LinkHref), TrimOrNull(dto.LinkHref), StringComparison.Ordinal)
        && string.Equals(TrimOrNull(Badge), TrimOrNull(dto.Badge), StringComparison.Ordinal);

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class CmsBlockEditorModel
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = CmsBlockTypes.RichText;
    public string Eyebrow { get; set; } = string.Empty;
    public string Heading { get; set; } = string.Empty;
    public string Subheading { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string MediaUrl { get; set; } = string.Empty;
    public string MediaAlt { get; set; } = string.Empty;
    public string VideoEmbedUrl { get; set; } = string.Empty;
    public string PosterUrl { get; set; } = string.Empty;
    public string CtaLabel { get; set; } = string.Empty;
    public string CtaHref { get; set; } = string.Empty;
    public string SecondaryCtaLabel { get; set; } = string.Empty;
    public string SecondaryCtaHref { get; set; } = string.Empty;
    public string Variant { get; set; } = string.Empty;
    public List<CmsBlockItemEditorModel> Items { get; set; } = [];

    public bool SupportsVariant =>
        Type is CmsBlockTypes.PageHero or CmsBlockTypes.SplitTextMedia or CmsBlockTypes.FeatureCards or CmsBlockTypes.FaqAccordion;

    public bool SupportsItems =>
        Type is CmsBlockTypes.FeatureCards or CmsBlockTypes.FaqAccordion or CmsBlockTypes.GalleryStrip;

    public bool SupportsImageMedia => Type == CmsBlockTypes.SplitTextMedia;

    public bool SupportsVideoMedia => Type == CmsBlockTypes.VideoShowcase;

    public bool SupportsBody =>
        Type is CmsBlockTypes.SplitTextMedia or CmsBlockTypes.VideoShowcase or CmsBlockTypes.CtaBanner or CmsBlockTypes.RichText
        || (Type == CmsBlockTypes.FeatureCards && string.Equals(Variant, "reviews", StringComparison.OrdinalIgnoreCase));

    public bool SupportsPrimaryCta =>
        Type is CmsBlockTypes.PageHero or CmsBlockTypes.SplitTextMedia or CmsBlockTypes.VideoShowcase or CmsBlockTypes.GalleryStrip or CmsBlockTypes.CtaBanner or CmsBlockTypes.RichText
        || (Type == CmsBlockTypes.FeatureCards && string.Equals(Variant, "reviews", StringComparison.OrdinalIgnoreCase));

    public bool SupportsSecondaryCta =>
        Type is CmsBlockTypes.PageHero or CmsBlockTypes.CtaBanner;

    public static CmsBlockEditorModel FromDto(CmsBlockDto dto) =>
        new()
        {
            Id = dto.Id ?? string.Empty,
            Type = dto.Type,
            Eyebrow = dto.Eyebrow ?? string.Empty,
            Heading = dto.Heading ?? string.Empty,
            Subheading = dto.Subheading ?? string.Empty,
            Body = dto.Body ?? string.Empty,
            MediaUrl = dto.MediaUrl ?? string.Empty,
            MediaAlt = dto.MediaAlt ?? string.Empty,
            VideoEmbedUrl = dto.VideoEmbedUrl ?? string.Empty,
            PosterUrl = dto.PosterUrl ?? string.Empty,
            CtaLabel = dto.CtaLabel ?? string.Empty,
            CtaHref = dto.CtaHref ?? string.Empty,
            SecondaryCtaLabel = dto.SecondaryCtaLabel ?? string.Empty,
            SecondaryCtaHref = dto.SecondaryCtaHref ?? string.Empty,
            Variant = dto.Variant ?? string.Empty,
            Items = dto.Items?.Select(CmsBlockItemEditorModel.FromDto).ToList() ?? []
        };

    public static CmsBlockEditorModel CreateDefault(string blockType, int index)
    {
        var idSuffix = index + 1;
        return blockType switch
        {
            CmsBlockTypes.PageHero => new CmsBlockEditorModel
            {
                Id = $"hero-{idSuffix}",
                Type = CmsBlockTypes.PageHero,
                Eyebrow = "Featured Page",
                Heading = "Page Headline",
                Subheading = "Introduce this page with a concise summary for prospective guests.",
                CtaLabel = "Book a Tour",
                CtaHref = "/book-a-tour"
            },
            CmsBlockTypes.SplitTextMedia => new CmsBlockEditorModel
            {
                Id = $"split-{idSuffix}",
                Type = CmsBlockTypes.SplitTextMedia,
                Eyebrow = "Editorial Story",
                Heading = "Designed for Effortless Celebrations",
                Body = "Share your venue story, layout details, or guest hospitality highlights here."
            },
            CmsBlockTypes.FeatureCards => new CmsBlockEditorModel
            {
                Id = $"cards-{idSuffix}",
                Type = CmsBlockTypes.FeatureCards,
                Eyebrow = "Highlights",
                Heading = "What Sets Us Apart",
                Items =
                [
                    new CmsBlockItemEditorModel
                    {
                        Heading = "Flexible Floor Plans",
                        Body = "Adaptable layouts tailored to ceremonies, receptions, and corporate events."
                    }
                ]
            },
            CmsBlockTypes.FaqAccordion => new CmsBlockEditorModel
            {
                Id = $"faq-{idSuffix}",
                Type = CmsBlockTypes.FaqAccordion,
                Eyebrow = "Questions",
                Heading = "Frequently Asked Questions",
                Variant = "accordion",
                Items =
                [
                    new CmsBlockItemEditorModel
                    {
                        Heading = "How far in advance should we book?",
                        Body = "We recommend reserving your date 6 to 12 months ahead for peak weekend availability."
                    }
                ]
            },
            CmsBlockTypes.VideoShowcase => new CmsBlockEditorModel
            {
                Id = $"video-{idSuffix}",
                Type = CmsBlockTypes.VideoShowcase,
                Eyebrow = "Venue Film",
                Heading = "Experience the Space in Motion",
                Subheading = "Attach a YouTube/Vimeo embed or uploaded MP4/WebM walkthrough video."
            },
            CmsBlockTypes.GalleryStrip => new CmsBlockEditorModel
            {
                Id = $"gallery-{idSuffix}",
                Type = CmsBlockTypes.GalleryStrip,
                Eyebrow = "Gallery",
                Heading = "Moments Inside the Venue",
                Items =
                [
                    new CmsBlockItemEditorModel
                    {
                        Heading = "Grand Ballroom",
                        Body = "Evening lighting and reception seating."
                    }
                ]
            },
            CmsBlockTypes.CtaBanner => new CmsBlockEditorModel
            {
                Id = $"cta-{idSuffix}",
                Type = CmsBlockTypes.CtaBanner,
                Eyebrow = "Plan Your Visit",
                Heading = "Schedule a Private Venue Walkthrough",
                Body = "Meet our team, tour the spaces, and reserve your preferred date.",
                CtaLabel = "Book a Tour",
                CtaHref = "/book-a-tour"
            },
            CmsBlockTypes.Reviews => new CmsBlockEditorModel
            {
                Id = $"reviews-{idSuffix}",
                Type = CmsBlockTypes.Reviews,
                Eyebrow = "Verified Guest Reviews",
                Heading = "What Our Guests Say",
                Subheading = "Honest feedback from verified past celebrations at our venue."
            },
            _ => new CmsBlockEditorModel
            {
                Id = $"richtext-{idSuffix}",
                Type = CmsBlockTypes.RichText,
                Heading = "Details & Information",
                Body = "Write plain-text paragraphs separated by blank lines.\n\n- Use hyphens for bulleted list items."
            }
        };
    }

    public CmsBlockDto ToDto(int sortOrder) =>
        new(
            Id: string.IsNullOrWhiteSpace(Id) ? $"block-{sortOrder + 1}" : Id.Trim(),
            Type: Type,
            SortOrder: sortOrder,
            Eyebrow: TrimOrNull(Eyebrow),
            Heading: TrimOrNull(Heading),
            Subheading: TrimOrNull(Subheading),
            Body: TrimOrNull(Body),
            MediaUrl: TrimOrNull(MediaUrl),
            MediaAlt: TrimOrNull(MediaAlt),
            VideoEmbedUrl: TrimOrNull(VideoEmbedUrl),
            PosterUrl: TrimOrNull(PosterUrl),
            CtaLabel: TrimOrNull(CtaLabel),
            CtaHref: TrimOrNull(CtaHref),
            SecondaryCtaLabel: TrimOrNull(SecondaryCtaLabel),
            SecondaryCtaHref: TrimOrNull(SecondaryCtaHref),
            Variant: TrimOrNull(Variant),
            Items: SupportsItems ? Items.Select(i => i.ToDto()).ToList() : null);

    public bool MatchesDto(CmsBlockDto dto, int expectedSortOrder)
    {
        if (dto.SortOrder != expectedSortOrder
            || !string.Equals(Type, dto.Type, StringComparison.Ordinal)
            || !string.Equals(string.IsNullOrWhiteSpace(Id) ? $"block-{expectedSortOrder + 1}" : Id.Trim(), (dto.Id ?? string.Empty).Trim(), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(Eyebrow), TrimOrNull(dto.Eyebrow), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(Heading), TrimOrNull(dto.Heading), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(Subheading), TrimOrNull(dto.Subheading), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(Body), TrimOrNull(dto.Body), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(MediaUrl), TrimOrNull(dto.MediaUrl), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(MediaAlt), TrimOrNull(dto.MediaAlt), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(VideoEmbedUrl), TrimOrNull(dto.VideoEmbedUrl), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(PosterUrl), TrimOrNull(dto.PosterUrl), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(CtaLabel), TrimOrNull(dto.CtaLabel), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(CtaHref), TrimOrNull(dto.CtaHref), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(SecondaryCtaLabel), TrimOrNull(dto.SecondaryCtaLabel), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(SecondaryCtaHref), TrimOrNull(dto.SecondaryCtaHref), StringComparison.Ordinal)
            || !string.Equals(TrimOrNull(Variant), TrimOrNull(dto.Variant), StringComparison.Ordinal))
        {
            return false;
        }

        if (!SupportsItems)
        {
            return dto.Items is null || dto.Items.Count == 0;
        }

        var dtoItems = dto.Items ?? [];
        if (Items.Count != dtoItems.Count)
        {
            return false;
        }

        for (var i = 0; i < Items.Count; i++)
        {
            if (!Items[i].MatchesDto(dtoItems[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class CmsPageEditorModel
{
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string MetaDescription { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public bool IncludeInSitemap { get; set; } = true;
    public int SortOrder { get; set; }
    public List<CmsBlockEditorModel> Blocks { get; set; } = [];

    public static CmsPageEditorModel FromDetail(CmsPageDetailResponse detail) =>
        new()
        {
            Slug = detail.Slug,
            Title = detail.Title,
            MetaDescription = detail.MetaDescription ?? string.Empty,
            IsEnabled = detail.IsEnabled,
            IncludeInSitemap = detail.IncludeInSitemap,
            SortOrder = detail.SortOrder,
            Blocks = detail.DraftBlocks
                .OrderBy(b => b.SortOrder)
                .Select(CmsBlockEditorModel.FromDto)
                .ToList()
        };

    public SaveCmsPageDraftRequest ToSaveDraftRequest() =>
        new(
            Slug: Slug.Trim(),
            Title: Title.Trim(),
            MetaDescription: string.IsNullOrWhiteSpace(MetaDescription) ? null : MetaDescription.Trim(),
            IsEnabled: IsEnabled,
            IncludeInSitemap: IncludeInSitemap,
            SortOrder: SortOrder,
            Blocks: Blocks.Select((block, index) => block.ToDto(index)).ToList());

    public bool MatchesDetail(CmsPageDetailResponse detail)
    {
        if (!string.Equals(Slug.Trim(), detail.Slug, StringComparison.Ordinal)
            || !string.Equals(Title.Trim(), detail.Title, StringComparison.Ordinal)
            || !string.Equals(
                string.IsNullOrWhiteSpace(MetaDescription) ? null : MetaDescription.Trim(),
                string.IsNullOrWhiteSpace(detail.MetaDescription) ? null : detail.MetaDescription.Trim(),
                StringComparison.Ordinal)
            || IsEnabled != detail.IsEnabled
            || IncludeInSitemap != detail.IncludeInSitemap
            || SortOrder != detail.SortOrder)
        {
            return false;
        }

        var orderedDraft = detail.DraftBlocks.OrderBy(b => b.SortOrder).ToList();
        if (Blocks.Count != orderedDraft.Count)
        {
            return false;
        }

        for (var i = 0; i < Blocks.Count; i++)
        {
            if (!Blocks[i].MatchesDto(orderedDraft[i], i))
            {
                return false;
            }
        }

        return true;
    }
}

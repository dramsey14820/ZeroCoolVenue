using System.Text.Json;
using ZeroCoolVenue.Shared.UI.Features.Cms;
using ZeroCoolVenue.Web.Features.Homepage;
using ZeroCoolVenue.Web.Infrastructure.Persistence.Entities;

namespace ZeroCoolVenue.Web.Features.Cms;

public sealed record SiteNavigationStorageEnvelope(
    SiteNavigationConfigDto Draft,
    SiteNavigationConfigDto Published,
    DateTimeOffset? UpdatedAtUtc,
    DateTimeOffset? PublishedAtUtc);

public static class CmsDefaults
{
    public const int MaxHeaderLinks = 7;
    public const int MaxUtilityLinks = 6;
    public const int MaxFooterColumns = 4;
    public const int MaxLinksPerFooterColumn = 10;
    public const int MaxBlocksPerPage = 30;
    public const int MaxItemsPerBlock = 30;

    public static IReadOnlySet<string> ReservedSlugs { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "admin",
        "portal",
        "superadmin",
        "login",
        "register",
        "logout",
        "access-denied",
        "api",
        "_framework",
        "_content",
        "uploads",
        "health",
        "sitemap",
        "sitemap.xml",
        "robots.txt",
        "weddings-events",
        "pricing",
        "gallery",
        "book-a-tour",
        "availability",
        "payment",
        "pay-retainer"
    };

    public static IReadOnlySet<string> BuiltInSlugs { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "about",
        "faq",
        "weddings",
        "private-events",
        "thank-you"
    };

    public static IReadOnlySet<string> AllowedVideoEmbedHosts { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "youtube.com",
        "www.youtube.com",
        "youtu.be",
        "youtube-nocookie.com",
        "www.youtube-nocookie.com",
        "vimeo.com",
        "player.vimeo.com"
    };

    public static SiteNavigationConfigDto CreateDefaultNavigation() =>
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

    public static SiteNavigationConfigDto CreateOasisNavigation() => CreateDefaultNavigation();

    public static string SerializePublishedNavigationEnvelope(SiteNavigationConfigDto config, DateTimeOffset now)
    {
        var envelope = new SiteNavigationStorageEnvelope(
            Draft: config,
            Published: config,
            UpdatedAtUtc: now,
            PublishedAtUtc: now);

        return JsonSerializer.Serialize(envelope);
    }

    public static IReadOnlyList<CmsPage> CreateOasisBuiltInPages(Guid tenantId, DateTimeOffset now)
    {
        return
        [
            BuildPublishedPage(
                tenantId,
                slug: "about",
                title: "About",
                metaDescription: "Learn about Oasis Grand Hall, our location at 6009 Northwest Expy, Oklahoma City, OK 73132, tour hours, and event booking policies.",
                includeInSitemap: true,
                sortOrder: 1,
                now: now,
                blocks:
                [
                    new CmsBlockDto(
                        Id: "about-hero",
                        Type: CmsBlockTypes.PageHero,
                        SortOrder: 0,
                        Eyebrow: "About",
                        Heading: "The same trusted venue, reintroduced with a refined point of view.",
                        Subheading: "Oasis Grand Hall brings together polished surroundings, warm hospitality, and flexible event spaces designed for meaningful celebrations.",
                        Variant: "about"),
                    new CmsBlockDto(
                        Id: "about-story",
                        Type: CmsBlockTypes.SplitTextMedia,
                        SortOrder: 1,
                        Eyebrow: "Our Story",
                        Heading: "Oasis Grand Hall, reimagined with intention.",
                        Body: "Oasis Grand Hall is the same venue families and couples already know, now presented with a refreshed brand and a more elevated guest experience.\n\nYou will find the same location and the same commitment to hospitality focused on making every celebration feel seamless, polished, and memorable.\n\nFrom wedding receptions and quinceaneras to private parties and corporate gatherings, the venue is designed for hosts who want beauty, warmth, and a setting that feels special from the first arrival to the final goodbye.",
                        MediaUrl: $"{HomePageDefaults.OasisMediaBaseUrl}/home-about-rings.jpg",
                        MediaAlt: "Bride and groom showing wedding rings over a floral bouquet"),
                    new CmsBlockDto(
                        Id: "about-pillars",
                        Type: CmsBlockTypes.FeatureCards,
                        SortOrder: 2,
                        Items:
                        [
                            new CmsBlockItemDto(
                                Heading: "Elevated but welcoming",
                                Body: "The venue is designed to feel polished and memorable while still staying comfortable for families, guests, and milestone celebrations."),
                            new CmsBlockItemDto(
                                Heading: "Built for different event styles",
                                Body: "From weddings and quinceaneras to private parties and corporate gatherings, Oasis Grand Hall adapts beautifully to a wide range of formats."),
                            new CmsBlockItemDto(
                                Heading: "Focused on guest experience",
                                Body: "Every decision, from room flow to booking support, is meant to make planning smoother and the event day feel effortless.")
                        ]),
                    CmsRenderHelpers.CreateDefaultOasisReviewsBlock() with { SortOrder = 3 },
                    new CmsBlockDto(
                        Id: "about-cta",
                        Type: CmsBlockTypes.CtaBanner,
                        SortOrder: 4,
                        Eyebrow: "Visit In Person",
                        Heading: "See how the space feels before your date is on the calendar.",
                        Body: "Touring the venue is the best way to picture room flow, guest experience, and the atmosphere you want for your celebration.",
                        CtaLabel: "Book a Tour",
                        CtaHref: "/book-a-tour")
                ]),
            BuildPublishedPage(
                tenantId,
                slug: "faq",
                title: "FAQ",
                metaDescription: "Frequently asked questions about tours, pricing, bookings, and hosting events at Oasis Grand Hall in Oklahoma City.",
                includeInSitemap: true,
                sortOrder: 2,
                now: now,
                blocks:
                [
                    new CmsBlockDto(
                        Id: "faq-hero",
                        Type: CmsBlockTypes.PageHero,
                        SortOrder: 0,
                        Eyebrow: "FAQ",
                        Heading: "Answers that reduce friction for prospective clients.",
                        Subheading: "Keep common sales questions visible so more visitors feel ready to inquire, tour, or place a retainer."),
                    new CmsBlockDto(
                        Id: "faq-items",
                        Type: CmsBlockTypes.FaqAccordion,
                        SortOrder: 1,
                        Items:
                        [
                            new CmsBlockItemDto(
                                Heading: "How do I schedule a tour?",
                                Body: "Use the Book a Tour page to choose an available slot, share your event details, and receive a confirmation."),
                            new CmsBlockItemDto(
                                Heading: "How do retainers work?",
                                Body: "Once you are ready to move forward, you can pay a retainer through Stripe Checkout. The site never stores card details."),
                            new CmsBlockItemDto(
                                Heading: "Can I host non-wedding events?",
                                Body: "Yes. Oasis Grand Hall is built for weddings, quinceañeras, private parties, nonprofit events, and cultural gatherings."),
                            new CmsBlockItemDto(
                                Heading: "How do inquiries get handled?",
                                Body: "The contact form sends your details securely to the backend, stores them in the venue database, and gives a clear response.")
                        ])
                ]),
            BuildPublishedPage(
                tenantId,
                slug: "weddings",
                title: "Weddings",
                metaDescription: "Celebrate your wedding at Oasis Grand Hall in Oklahoma City with refined surroundings, flexible layouts, and warm hospitality.",
                includeInSitemap: true,
                sortOrder: 3,
                now: now,
                blocks:
                [
                    new CmsBlockDto(
                        Id: "weddings-hero",
                        Type: CmsBlockTypes.PageHero,
                        SortOrder: 0,
                        Eyebrow: "Weddings",
                        Heading: "A wedding setting that feels elevated, warm, and unforgettable.",
                        Subheading: "From romantic ceremonies to joyful late-night dancing, Oasis Grand Hall is designed to carry your day with beauty and ease."),
                    new CmsBlockDto(
                        Id: "weddings-highlights",
                        Type: CmsBlockTypes.FeatureCards,
                        SortOrder: 1,
                        Items:
                        [
                            new CmsBlockItemDto(
                                Heading: "Flexible layouts",
                                Body: "Plan intimate celebrations or larger guest counts with room for dinner, dancing, and elegant transitions."),
                            new CmsBlockItemDto(
                                Heading: "Photo-ready interiors",
                                Body: "Soft palettes, warm finishes, and flattering light help every detail feel timeless in photos and in person."),
                            new CmsBlockItemDto(
                                Heading: "Smooth planning flow",
                                Body: "Invite couples to inquire, book tours, and pay retainers online without a complicated tech stack behind the scenes.")
                        ])
                ]),
            BuildPublishedPage(
                tenantId,
                slug: "private-events",
                title: "Private Events",
                metaDescription: "Host birthdays, galas, quinceañeras, and private celebrations at Oasis Grand Hall in Oklahoma City.",
                includeInSitemap: true,
                sortOrder: 4,
                now: now,
                blocks:
                [
                    new CmsBlockDto(
                        Id: "private-events-hero",
                        Type: CmsBlockTypes.PageHero,
                        SortOrder: 0,
                        Eyebrow: "Private Events",
                        Heading: "Host birthdays, galas, quinceañeras, and community celebrations with style.",
                        Subheading: "Oasis Grand Hall adapts beautifully to milestone birthdays, nonprofit events, family gatherings, and cultural celebrations."),
                    new CmsBlockDto(
                        Id: "private-events-highlights",
                        Type: CmsBlockTypes.FeatureCards,
                        SortOrder: 1,
                        Items:
                        [
                            new CmsBlockItemDto(
                                Heading: "Quinceañeras",
                                Body: "Bring traditions, bold entrances, and a packed dance floor together in a venue that feels special from the first photo to the final song."),
                            new CmsBlockItemDto(
                                Heading: "Corporate and nonprofit evenings",
                                Body: "Create polished guest experiences for fundraisers, appreciation dinners, and private receptions without a generic ballroom feel."),
                            new CmsBlockItemDto(
                                Heading: "Family milestones",
                                Body: "Celebrate anniversaries, baby showers, and elegant birthdays in a setting that is upscale, welcoming, and easy to personalize.")
                        ])
                ]),
            BuildPublishedPage(
                tenantId,
                slug: "thank-you",
                title: "Thank You",
                metaDescription: "Thank you for reaching out to Oasis Grand Hall. Here is what happens next.",
                includeInSitemap: false,
                sortOrder: 5,
                now: now,
                blocks:
                [
                    new CmsBlockDto(
                        Id: "thank-you-hero",
                        Type: CmsBlockTypes.PageHero,
                        SortOrder: 0,
                        Eyebrow: "Thank You",
                        Heading: "Your request has been received.",
                        Subheading: "This confirmation template supports inquiries, tour requests, and retainer payments."),
                    new CmsBlockDto(
                        Id: "thank-you-next",
                        Type: CmsBlockTypes.FeatureCards,
                        SortOrder: 1,
                        Items:
                        [
                            new CmsBlockItemDto(
                                Heading: "What happens next",
                                Body: "You will receive follow-up communication after the submission is logged."),
                            new CmsBlockItemDto(
                                Heading: "Reference",
                                Body: "Need help sooner? Reach out to our venue team directly for assistance."),
                            new CmsBlockItemDto(
                                Heading: "Keep exploring",
                                Body: "Browse the gallery or review pricing details while our team prepares your follow-up.",
                                LinkLabel: "Browse the gallery",
                                LinkHref: "/gallery")
                        ])
                ])
        ];
    }

    private static CmsPage BuildPublishedPage(
        Guid tenantId,
        string slug,
        string title,
        string metaDescription,
        bool includeInSitemap,
        int sortOrder,
        DateTimeOffset now,
        IReadOnlyList<CmsBlockDto> blocks)
    {
        var blocksJson = JsonSerializer.Serialize(blocks);
        return new CmsPage
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Slug = slug,
            Title = title,
            MetaDescription = metaDescription,
            IsBuiltIn = true,
            IsEnabled = true,
            IncludeInSitemap = includeInSitemap,
            Status = CmsPageStatuses.Published,
            DraftBlocksJson = blocksJson,
            PublishedBlocksJson = blocksJson,
            SortOrder = sortOrder,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            PublishedAtUtc = now
        };
    }
}

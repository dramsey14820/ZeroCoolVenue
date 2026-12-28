namespace ZeroCoolVenue.Shared.UI.Features.Cms;

public sealed record CmsPresetPageDefinition(
    string Key,
    string Slug,
    string Title,
    string Category,
    string Summary,
    string MetaDescription,
    IReadOnlyList<CmsBlockDto> Blocks);

/// <summary>
/// Curated starter CMS pages that venue administrators can add in one click from /admin/pages.
/// Every preset uses structured, token-driven CMS blocks and starts in Draft status.
/// </summary>
public static class CmsPresetPageCatalog
{
    public static IReadOnlyList<CmsPresetPageDefinition> All { get; } =
    [
        new(
            Key: "rehearsal-dinners",
            Slug: "rehearsal-dinners",
            Title: "Rehearsal Dinners",
            Category: "Events",
            Summary: "Showcase intimate dining layouts, AV toast setups, and welcome-cocktail timelines for rehearsal evenings.",
            MetaDescription: "Host an unforgettable wedding rehearsal dinner and welcome gathering with intimate dining spaces and dedicated hospitality.",
            Blocks:
            [
                new(
                    Id: "preset-rehearsal-hero",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Wedding Weekend",
                    Heading: "Rehearsal Dinners & Welcome Gatherings",
                    Subheading: "Bring both families together the evening before your celebration in a warm, effortless setting.",
                    CtaLabel: "Book a Tour",
                    CtaHref: "/book-a-tour"),
                new(
                    Id: "preset-rehearsal-cards",
                    Type: CmsBlockTypes.FeatureCards,
                    SortOrder: 1,
                    Eyebrow: "Evening Flow",
                    Heading: "Designed for Meaningful Toasts",
                    Items:
                    [
                        new("Intimate Dining Layouts", "Long banquet tables or cozy rounds tailored to 30–120 guests."),
                        new("Built-In AV & Microphones", "Crisp wireless audio and projection ready for slideshows and speeches."),
                        new("Seamless Catering Access", "Dedicated prep space for your preferred caterer or specialty food bar.")
                    ]),
                new(
                    Id: "preset-rehearsal-cta",
                    Type: CmsBlockTypes.CtaBanner,
                    SortOrder: 2,
                    Eyebrow: "Reserve Your Evening",
                    Heading: "Check availability for your wedding weekend.",
                    CtaLabel: "Check Date Availability",
                    CtaHref: "/availability")
            ]),
        new(
            Key: "corporate-events",
            Slug: "corporate-events",
            Title: "Corporate Events & Galas",
            Category: "Events",
            Summary: "Highlight conferences, charity galas, awards banquets, AV projection, and on-site parking.",
            MetaDescription: "Elevate conferences, holiday parties, executive retreats, and charity galas with flexible rooms and turnkey AV.",
            Blocks:
            [
                new(
                    Id: "preset-corp-hero",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Corporate & Nonprofit",
                    Heading: "Corporate Events, Summits & Galas",
                    Subheading: "Polished event spaces equipped for keynotes, networking receptions, and black-tie fundraisers.",
                    CtaLabel: "Inquire About Dates",
                    CtaHref: "/availability"),
                new(
                    Id: "preset-corp-cards",
                    Type: CmsBlockTypes.FeatureCards,
                    SortOrder: 1,
                    Eyebrow: "Business-Ready",
                    Heading: "Built for Productive Gatherings",
                    Items:
                    [
                        new("Presentation & Sound", "Projector screens, handheld microphones, and high-speed Wi-Fi included."),
                        new("Flexible Room Configurations", "Theater seating, classroom rounds, or open networking reception layouts."),
                        new("Complimentary On-Site Parking", "Convenient arrival for local attendees and visiting executives.")
                    ]),
                new(
                    Id: "preset-corp-cta",
                    Type: CmsBlockTypes.CtaBanner,
                    SortOrder: 2,
                    Eyebrow: "Plan Your Next Event",
                    Heading: "Walk the space with our events team.",
                    CtaLabel: "Schedule a Walkthrough",
                    CtaHref: "/book-a-tour")
            ]),
        new(
            Key: "preferred-vendors",
            Slug: "preferred-vendors",
            Title: "Preferred Vendors",
            Category: "Planning",
            Summary: "Introduce your trusted caterers, bartenders, florists, DJs, and outside-vendor guidelines.",
            MetaDescription: "Explore our curated list of trusted caterers, bartenders, florists, entertainment, and specialty bars.",
            Blocks:
            [
                new(
                    Id: "preset-vendors-hero",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Trusted Partners",
                    Heading: "Preferred Event Vendors",
                    Subheading: "Work with experienced local professionals who know our spaces, load-in flow, and hospitality standards.",
                    CtaLabel: "Explore Packages",
                    CtaHref: "/weddings-events"),
                new(
                    Id: "preset-vendors-cards",
                    Type: CmsBlockTypes.FeatureCards,
                    SortOrder: 1,
                    Eyebrow: "Categories",
                    Heading: "Everything Your Event Needs",
                    Items:
                    [
                        new("Catering & Specialty Bars", "Full-service plated dinners, buffets, elotes carts, and craft boba bars."),
                        new("Licensed Bar & Security", "Professional bartending teams and uniformed event security."),
                        new("Florals, Décor & Music", "Custom ceremony arches, reception centerpieces, and curated entertainment.")
                    ]),
                new(
                    Id: "preset-vendors-faq",
                    Type: CmsBlockTypes.FaqAccordion,
                    SortOrder: 2,
                    Eyebrow: "Vendor Guidelines",
                    Heading: "Common Vendor Questions",
                    Items:
                    [
                        new("Are outside caterers welcome?", "Yes — licensed outside caterers are welcome with proof of insurance prior to your event date."),
                        new("When can vendors arrive for load-in?", "Standard setup access is included with your rental window; coordinate exact arrival times during your final walkthrough.")
                    ])
            ]),
        new(
            Key: "catering-and-bar",
            Slug: "catering-and-bar",
            Title: "Catering & Bar Guide",
            Category: "Planning",
            Summary: "Explain prep-kitchen amenities, outside-catering rules, licensed bar policies, and specialty stations.",
            MetaDescription: "Review our catering prep kitchen amenities, outside catering policy, and licensed bartending requirements.",
            Blocks:
            [
                new(
                    Id: "preset-catering-hero",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Food & Beverage",
                    Heading: "Catering & Bar Guide",
                    Subheading: "Flexible dining options paired with clear, transparent beverage service standards.",
                    CtaLabel: "Book a Tour",
                    CtaHref: "/book-a-tour"),
                new(
                    Id: "preset-catering-rich",
                    Type: CmsBlockTypes.RichText,
                    SortOrder: 1,
                    Eyebrow: "Service Policies",
                    Heading: "What to Know Before Booking Catering",
                    Body: "Outside licensed caterers are welcome for weddings, galas, and private celebrations.\n- On-site prep kitchen access is included with eligible packages.\n- All alcohol service must be staffed by licensed, insured bartenders.\n- Specialty stations such as elotes bars, espresso carts, and boba bars are welcome with advance approval.")
            ]),
        new(
            Key: "floor-plans",
            Slug: "floor-plans",
            Title: "Floor Plans & Capacity",
            Category: "Venue Info",
            Summary: "Present guest capacities, room dimensions, ceremony-to-reception transitions, and suite access.",
            MetaDescription: "View room capacities, seating layouts, getting-ready suites, and event flow options for your celebration.",
            Blocks:
            [
                new(
                    Id: "preset-floorplans-hero",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Spaces & Layouts",
                    Heading: "Floor Plans & Guest Capacities",
                    Subheading: "Plan your seating chart, dance floor, and ceremony transition with confidence.",
                    CtaLabel: "View Spaces & Packages",
                    CtaHref: "/weddings-events"),
                new(
                    Id: "preset-floorplans-cards",
                    Type: CmsBlockTypes.FeatureCards,
                    SortOrder: 1,
                    Eyebrow: "Layout Highlights",
                    Heading: "Flexible Seating for Every Guest Count",
                    Items:
                    [
                        new("Grand Ballroom Receptions", "Accommodates banquet rounds, sweetheart tables, stage, and generous dance floor."),
                        new("Intimate Gatherings", "Warm fireplace ambiance ideal for showers, milestone dinners, and micro-weddings."),
                        new("Private Suites", "Dedicated bridal and groom suites kept steps away from the main celebration.")
                    ])
            ]),
        new(
            Key: "photo-video-policy",
            Slug: "photo-video-policy",
            Title: "Photo & Video Policy",
            Category: "Venue Info",
            Summary: "Share lighting tips, drone rules, bridal portrait scheduling, and vendor load-in expectations.",
            MetaDescription: "Guidelines for photographers, videographers, portrait sessions, and lighting setups at our venue.",
            Blocks:
            [
                new(
                    Id: "preset-photo-hero",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Media Guidelines",
                    Heading: "Photography & Videography Policy",
                    Subheading: "Helpful details for photographers, filmmakers, and couples planning engagement or bridal portraits.",
                    CtaLabel: "View Our Gallery",
                    CtaHref: "/gallery"),
                new(
                    Id: "preset-photo-faq",
                    Type: CmsBlockTypes.FaqAccordion,
                    SortOrder: 1,
                    Eyebrow: "Details",
                    Heading: "Frequently Asked Media Questions",
                    Items:
                    [
                        new("Can we schedule a bridal or engagement portrait session?", "Yes — booked clients can reserve private portrait time during weekday windows subject to venue availability."),
                        new("Are drones permitted outdoors?", "FAA-certified operators may fly outdoors with prior venue approval and proof of insurance.")
                    ])
            ]),
        new(
            Key: "accommodations-directions",
            Slug: "accommodations-directions",
            Title: "Accommodations & Directions",
            Category: "Guest Info",
            Summary: "Help out-of-town guests with nearby hotels, airport travel times, parking, and arrival directions.",
            MetaDescription: "Directions, complimentary on-site parking details, and recommended nearby hotels for out-of-town event guests.",
            Blocks:
            [
                new(
                    Id: "preset-travel-hero",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Guest Travel",
                    Heading: "Directions, Parking & Nearby Hotels",
                    Subheading: "Make arrival effortless for local and out-of-town friends and family.",
                    CtaLabel: "Schedule a Visit",
                    CtaHref: "/book-a-tour"),
                new(
                    Id: "preset-travel-cards",
                    Type: CmsBlockTypes.FeatureCards,
                    SortOrder: 1,
                    Eyebrow: "Arrival Guide",
                    Heading: "Easy Access for Every Guest",
                    Items:
                    [
                        new("Complimentary Parking", "Spacious on-site parking with accessible drop-off right at the main entrance."),
                        new("Nearby Hotel Blocks", "Multiple full-service and boutique hotels located within 10–15 minutes of the venue."),
                        new("Rideshare Friendly", "Clearly marked main entrance pickup zone for smooth end-of-evening departures.")
                    ])
            ]),
        new(
            Key: "testimonials",
            Slug: "testimonials",
            Title: "Testimonials & Reviews",
            Category: "Social Proof",
            Summary: "Highlight glowing couple and host reviews alongside a call to action to book a private tour.",
            MetaDescription: "Read reviews from couples, families, and corporate hosts who celebrated their milestones at our venue.",
            Blocks:
            [
                new(
                    Id: "preset-reviews-hero",
                    Type: CmsBlockTypes.PageHero,
                    SortOrder: 0,
                    Eyebrow: "Kind Words",
                    Heading: "Stories from Our Couples & Hosts",
                    Subheading: "See why families and event planners trust us with their most important celebrations.",
                    CtaLabel: "Book a Private Tour",
                    CtaHref: "/book-a-tour"),
                new(
                    Id: "preset-reviews-cards",
                    Type: CmsBlockTypes.FeatureCards,
                    SortOrder: 1,
                    Eyebrow: "Verified Celebrations",
                    Heading: "Memorable Experiences",
                    Items:
                    [
                        new("Effortless Wedding Day", "\"From our very first walkthrough to the last dance, the team made every detail feel calm and elevated.\"", Badge: "Wedding"),
                        new("Stunning Ballroom & Suites", "\"Our guests are still talking about the lighting, spacious suites, and how smoothly dinner service flowed.\"", Badge: "Reception"),
                        new("Seamless Corporate Gala", "\"Built-in AV, easy parking, and responsive staff made our annual fundraiser our best attended yet.\"", Badge: "Corporate Gala")
                    ]),
                new(
                    Id: "preset-reviews-cta",
                    Type: CmsBlockTypes.CtaBanner,
                    SortOrder: 2,
                    Eyebrow: "Experience It In Person",
                    Heading: "Walk the spaces and envision your celebration.",
                    CtaLabel: "Reserve Your Tour",
                    CtaHref: "/book-a-tour")
            ])
    ];
}

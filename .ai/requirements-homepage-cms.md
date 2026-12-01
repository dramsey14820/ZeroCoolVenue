# ZeroCoolVenue — Stage 1 Business Requirements Brief: Configurable Luxury Homepage & Theme Studio

- **Status**: `Approved` *(Confirmed by user; ready for Stage 2 slice specs)*
- **Parent Baseline**: `.ai/requirements.md` (v1 Approved, Slices 01–14 Done)
- **Reference Implementation**: `https://oasisgrandhall.com/` (Home tab) for seed tenant **`oasis-grand-hall`**
- **Target Slice Series**: `slice-15.md`+

---

## 1. Problem Statement & Business Goal

The current `ZeroCoolVenue` public storefront (`Home.razor` and `MainLayout.razor`) uses a minimal starter layout with basic colors and limited branding fields. To achieve visual parity with the live **Oasis Grand Hall** website (`https://oasisgrandhall.com/`) while preserving full multi-tenant SaaS white-labeling:

1. **Pixel-Faithful Luxury Homepage Experience**: Match the typography, color system, visual hierarchy, responsive CSS Grid/Flexbox layouts, glassmorphic sticky header, subtle motion effects (scroll reveals, hover lifts, gallery parallax), and editorial sections of `https://oasisgrandhall.com/`.
2. **Full Admin Configurability (Per Venue Organization)**: Allow administrators (`VenueAdmin` for their own tenant, and platform `Administrator` when managing a tenant) to configure **all** homepage text, section content, uploaded images, visibility toggles, and theme styles/colors without code changes.
3. **Tenant-Scoped Image & Media Association**: Associate all uploaded and seeded images strictly with a specific venue organization (`TenantId` / `tenants/{tenantSlug}/...`), using the existing pluggable `IMediaStorageProvider` (Local Disk, Azure Blob, AWS S3, Cloudflare R2) with initial reference images stored under `assets/oasis-grand-hall/` for seeding/reuse.

---

## 2. Reference Design System Extracted from `https://oasisgrandhall.com/`

### 2.1 Typography
- **Heading Font**: `"Cormorant Garamond", Georgia, serif` (weights `500`, `600`, `700`)
- **Body Font**: `"Inter", "Segoe UI", sans-serif` (weights `400`, `500`, `600`, `700`)
- Loaded via Google Fonts (or configurable curated font pairings per tenant) and bound to `--font-heading` and `--font-body`.

### 2.2 Color Palette & Style Tokens (Configurable per Tenant)
| Token / Role | Oasis Grand Hall Default | Configurable Scope |
| :--- | :--- | :--- |
| Primary Brand (Emerald Green) | `#093d2f` | Header scrolled text, footer background, primary buttons |
| Accent / Champagne Gold | `#a98754` | Eyebrow labels, active nav underline, Experiences band background, legacy callout |
| Accent Gradient (Hero/Hover CTA) | `#c8a46c` → `#a98754` → `#8e6d3f` | Hero primary button & button hover gradient (derived or explicit) |
| Alert / Wine Accent | `#600a0a` | Error/status accents |
| Surface Cream | `#faf7f2` | Film section gradient, gallery section background, subtle card tint |
| Surface Gold Tint | `#f4ede3` | Warm neutral accent surface |
| Base Background / White | `#ffffff` | Page canvas, light text on dark overlays |
| Primary Text / Ink | `#000000` (soft ink `rgba(0,0,0,0.72)`) | Body text and headings on light backgrounds |
| Card Radius / Style Controls | `28px`–`32px` cards; button shape (`Pill` / `Rounded` / `Square`); hero/banner overlay darkness; motion toggle; per-section background color overrides | Configurable per tenant |

### 2.3 Motion & Interactive Effects
- **Floating → Frosted-Glass Sticky Header**:
  - Over the hero on Home (`is-home`): fixed transparent bar with crisp white typography.
  - On scroll (`> 36px`): morphs into a centered rounded frosted-glass pill (`backdrop-filter: blur(14px) saturate(140%)`, warm cream `#f8f4eee0`, emerald green text).
  - Auto-hides when scrolling down past `160px`, smoothly reveals on upward scroll.
  - Desktop sliding active-link underline indicator (`site-nav__indicator`).
  - Mobile/tablet (`<= 1080px`): glassmorphic hamburger button opening a slide-in panel + blurred backdrop overlay.
- **Scroll-Reveal Entrances**: Staggered upward fade-in (`IntersectionObserver`, `translateY(52px)` → `0`, delays `0ms–450ms`), automatically disabled on mobile (`<= 767px`) and `prefers-reduced-motion: reduce`.
- **Gallery Preview Parallax & Hover Captions**: Subtle scroll-driven vertical parallax (`±18px`) on desktop, hover darken + zoom (`scale(1.08)`) with rising caption reveal (captions always visible on mobile `<= 720px`).
- **Experience Card Hover**: Subtle lift (`-10px`), border brighten, and image zoom (`scale(1.05)`).

---

## 3. Configurable Homepage Sections & Content Model (Per Tenant)

Every visible band on `https://oasisgrandhall.com/` is backed by tenant-scoped configuration (`HomePageConfigJson` `jsonb` on `Tenant` or dedicated tenant-scoped CMS entity) so administrators can edit text, swap/upload images, reorder cards, and toggle optional sections on/off:

### 3.1 Header & Brand Lockup (Site-Wide)
- **Venue Title**: e.g., `Oasis Grand Hall` (configurable, synced with tenant name or overridable display title)
- **Header Byline**: e.g., `Luxury Wedding and Event Venue` (rendered uppercase with wide tracking beneath title)
- **Optional Logo / Favicon**: Uploaded per tenant
- **Primary CTA Button**: Configurable label & route (default: `Book a Tour` → `/book-a-tour`)

### 3.2 Band 1 — Full-Bleed Hero
- **Background Image**: Uploaded/selected tenant image (default: `home-hero-reception.png`) + configurable dark overlay opacity
- **Kicker**: e.g., `Luxury Venue in Oklahoma City`
- **Headline (H1)**: e.g., `Oasis Grand Hall`
- **Legacy / Formerly Subtitle** *(optional)*: e.g., `Formerly Northwest Event Center`
- **Subheadline**: e.g., `Where Milestones Become Masterpieces.`
- **Event Types Support Line**: e.g., `Weddings | Grads | Quinceaneras | Private Events | Corporate Events`
- **Address Line + Maps Link**: e.g., `6009 Northwest Expy | Oklahoma City, OK 73132` (auto-linked to Google Maps)
- **Primary CTA Button**: Label (`Reserve Your Private Tour`) + target route (`/book-a-tour`)

### 3.3 Band 2 — Venue Film / Showcase Video *(Optional Toggle)*
- **Enabled Toggle**: Allows tenants without a commercial video to hide this band cleanly
- **Poster Image**: Uploaded/selected tenant image (default: `home-hero-reception.png`)
- **Video URL(s) or Uploaded MP4**: Primary video (EN) + optional secondary locale video (ES)
- **Controls**: Muted viewport autoplay (respecting `prefers-reduced-motion`), sound on/off pill, play fallback button
- **Editorial Copy**: Eyebrow (`Celebrate at Oasis`), Headline (`Your Moment. Your Oasis.`), Body (`A setting made for celebrations worth remembering.`), CTA link (`Explore the Venue` → `/about`)

### 3.4 Band 3 — About Us Editorial Split
- **Eyebrow**: `About Us`
- **Headline Prefix / Legacy Callout / Headline Suffix**: e.g., `Oasis Grand Hall` / `Formerly Northwest Event Center` / `reimagined with a refined point of view.`
- **Body Paragraph**: Configurable rich/plain text description
- **CTA Link**: Label (`Learn More`) + target route (`/about`)
- **Feature Image**: Uploaded/selected tenant image + alt text (default: `home-about-rings.jpg`)

### 3.5 Band 4 — "What You Can Do..." Experiences Mosaic
- **Band Background**: Defaults to tenant's Champagne Gold / Accent color (configurable)
- **Header**: Eyebrow (`Experiences`), Headline (`What you can do...`), Footer line (`and more!`)
- **Configurable Experience Cards** (default 7 cards in 4-col asymmetric bento layout, first card featured 2×2):
  - Each card has: `Label` (e.g., `Weddings`, `Quinceaneras`, `Nikkah`, `Graduations`, `Birthdays`, `Baby Showers`, `Corporate Events`), `ImageMediaId` / `ImageUrl`, `AltText`, `FocalPoint` (e.g., `center 32%`), `SortOrder`, optional `LinkUrl`
  - Admin can add, edit, reorder, upload/replace image, or remove cards

### 3.6 Band 5 — Curated Gallery Preview Bento Grid
- **Header**: Eyebrow (`Gallery`), Headline (`Curated Glimpses of the Atmosphere.`), Intro copy
- **Curated Bento Cards** (6 layout slots matching the 3-column asymmetric mosaic: Hero tall, Ceremony, Suite, Space, Wide Details, Banquet):
  - Each slot has: `CategoryLabel` (e.g., `Reception Atmosphere`), `CaptionHeadline`, `ImageMediaId` / `ImageUrl`, `AltText`, `LayoutVariant` (`hero`, `ceremony`, `suite`, `space`, `details`, `standard`), `SortOrder`
  - Admin can upload a new image directly or pick from the tenant's existing `GalleryMedia` library
- **CTA Button**: Label (`Explore the Full Gallery`) + target route (`/gallery`)

### 3.7 Band 6 — Full-Bleed Tour Banner CTA
- **Background Image**: Uploaded/selected tenant image (default: `tour-banner.jpg`) + overlay scrim
- **Eyebrow**: `Tour`
- **Headline**: `Walk the venue and picture your celebration here.`
- **Body Copy**: `See the room flow, the photo moments, and the setting that makes Oasis Grand Hall feel elevated in person.`
- **CTA Button**: Label (`Book a Tour`) + target route (`/book-a-tour`)

### 3.8 Footer (Site-Wide)
- **Brand Lockup**: Venue Title + Footer Tagline (`Where Milestones Become Masterpieces.`), short description, optional legacy name line (`Formerly Northwest Event Center`)
- **Company Links & Contact Details**: Auto-populated from tenant address/phone/email (clickable Maps, `tel:`, `mailto:`)
- **Bottom Bar**: Copyright notice + optional customizable credit text

---

## 4. Admin Management Workflows & Security

### 4.1 Role Access & Multi-Tenant Isolation
- **`VenueAdmin`**: Can edit branding, styles/colors, homepage text/sections, and upload/manage images strictly for their own `TenantId` at `/admin/branding` and `/admin/homepage` (linked from `/admin`).
- **`Administrator` (Platform Owner)**: Can manage homepage/branding configuration for any selected venue tenant (e.g., via tenant-scoped admin management or support context) while maintaining strict tenant scoping on all writes and image storage keys.
- **Image Ownership & Storage Isolation**:
  - Every uploaded image is stored via `IMediaStorageProvider` under the tenant prefix `tenants/{tenantSlug}/homepage/...` (or `tenants/{tenantSlug}/gallery/...`) and tracked in PostgreSQL with `TenantId` (`ITenantEntity` global query filter).
  - Cross-tenant image URLs/IDs cannot be referenced or deleted by another tenant.
  - Upload validation: allowlisted image MIME types (`image/jpeg`, `image/png`, `image/webp`), max file size limit (e.g., 10 MB), sanitized filenames.

### 4.2 Homepage & Style Editor UX
- Dedicated **Homepage & Theme Editor** in the Admin portal featuring:
  - **Brand & Style Controls**: Venue title, header byline, color pickers (with hex inputs) for Primary, Accent, Surface Cream, Surface Warm, Text, Error/Wine, font family selectors (curated Google Font pairings + safe fallbacks), and a "Reset to Preset" option.
  - **Section-by-Section Editor**: Collapsible/tabbed forms for Hero, Venue Film, About Us, Experiences Cards (add/remove/reorder), Curated Gallery Slots, Tour Banner, and Footer.
  - **Inline Image Upload & Picker**: Every image slot supports both (a) direct file upload (`InputFile` -> `IGalleryMediaService` / tenant media endpoint) and (b) picking an already-uploaded image from that venue organization's media library, with live thumbnail preview and alt-text editing.
  - **Immediate Cache Invalidation**: Saving theme or homepage changes immediately invalidates the tenant's cached `ResolvedTenant` / storefront snapshot so `/` reflects changes on next load.

### 4.3 Local Seed Assets (`assets/oasis-grand-hall/`)
- Extracted reference images for Oasis Grand Hall are stored in `assets/oasis-grand-hall/` (named by tenant slug to enforce organization association).
- Seeding / local dev bootstrap associates these files with the `oasis-grand-hall` tenant (`TenantId`) and exposes them cleanly without requiring external hotlinks.

---

## 5. Non-Functional Requirements

- **Pure CSS Grid & Flexbox**: No Bootstrap or Tailwind; co-located `.razor.css` isolation plus shared design tokens in `wwwroot/css/app.css` per `.agents/rules/blazor-maui-ui.md`.
- **Android Companion Compatibility**: All layouts are mobile-first and verified for narrow Android viewports (touch targets `>= 44px`, readable captions without hover, disabled scroll parallax/entrance delays on small screens).
- **Accessibility & Performance**: `prefers-reduced-motion` respected; `loading="lazy"` for below-the-fold images; semantic landmarks (`<header>`, `<main>`, `<section>`, `<footer>`) and editable `alt` text on every image.
- **ZeroCool Quality Gates**: `.NET 10`, `<Nullable>enable</Nullable>`, `-warnaserror`, explicit `Program.Main`, `I*Service` injection only in Razor components, `CancellationToken` propagation, `xUnit` + `FluentAssertions` + `NSubstitute` + `bUnit` coverage.

---

## 6. Explicit Out-of-Scope Items (for this Change Set)

- Drag-and-drop arbitrary page builder / freeform HTML/CSS code injection by admins (to protect layout integrity and prevent XSS).
- Full visual redesign of non-Home pages (`/weddings-events`, `/gallery`, `/about`, `/book-a-tour`, `/payment`) beyond inheriting the updated shared header, footer, typography, and color tokens.
- Video transcoding / streaming CDN pipelines (video section accepts uploaded MP4 or hosted MP4 URL if enabled).
- Automated multi-language CMS translation workflows (beyond optional EN/ES video URL fields if desired).

---

## 7. Confirmed Decisions (Stage 1 Sign-Off)

1. **Admin Roles**: Both `VenueAdmin` (editing their own venue under `/admin`) and platform `Administrator` (editing any selected venue from `/superadmin/tenants/{TenantId}`) can edit homepage content, images, and styles, always strictly scoped to the target `TenantId`.
2. **Venue Film (Video) Section**: Included right below the hero, toggleable per venue, supporting optional uploaded MP4 or hosted MP4 URL (EN + optional ES), poster image, muted viewport autoplay (respecting `prefers-reduced-motion`), sound on/off pill, and configurable editorial copy.
3. **Header Navigation Layout**: Keep the primary top navigation sleek and faithful to Oasis Grand Hall (`Home | Weddings & Events | Gallery | Payment | About` + `Book a Tour` CTA), and place `Availability`, `Portal`, and `Sign In` in a compact account/utility control in the header (plus mobile drawer and footer).
4. **Initial Seed Images for the 4 Unsplash Cards**: Seed `Graduations`, `Birthdays`, `Baby Showers`, and `Corporate Events` using the extracted Oasis hall images in `assets/oasis-grand-hall/` as clean initial placeholders until admins upload custom replacements.
5. **Style Configurability Depth**: Include color pickers (Primary, Accent/Gold, Surface Cream, Surface Warm, Text, Error/Wine), curated Google Font pairings, hero/banner overlay darkness, motion/effects toggle, **button shape** (`Pill` / `Rounded` / `Square`), and **per-section background color overrides** (Film, About, Experiences, Gallery, Footer).

---

## 8. Proposed Vertical-Slice Roadmap (Stage 2)

1. **Slice 15** (`Risk: High`) — Expanded Theme/Style & Homepage CMS Data Model (`HomePageConfigJson` + extended `ThemeJson`), Oasis Grand Hall Seeding, Tenant-Scoped Asset Bootstrap (`assets/oasis-grand-hall/`), and `IHomePageService` / API Endpoints
2. **Slice 16** (`Risk: Low`) — Luxury Site Chrome, Google Fonts, Dynamic Design Tokens, Floating Glassmorphic Header (Title + Byline + Utility Menu + Mobile Drawer), and Emerald 3-Column Footer
3. **Slice 17** (`Risk: Low`) — Configurable 6-Band Luxury Homepage (`Home.razor`) Matching `oasisgrandhall.com` (Hero, Venue Film, About Us, Experiences Mosaic, Parallax Gallery Bento, Tour Banner) + Motion/Reduced-Motion Controls
4. **Slice 18** (`Risk: High`) — `VenueAdmin` Homepage Content, Inline Tenant-Scoped Image Uploader/Picker & Style Studio (`/admin/homepage`) with Cache Invalidation & Input Validation
5. **Slice 19** (`Risk: High`) — Platform `Administrator` Cross-Tenant Homepage, Style & Tenant-Scoped Media Management (`/superadmin/tenants/{TenantId}`)

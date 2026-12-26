# Lessons Learned

> One generalized rule per line, newest last. Included in every local prompt (first ~1500 characters), so keep it short and prune stale lines.
> Add a line after every escalation to a frontier model: what was wrong, and the rule that prevents it next time.
> Format: `- [area] rule`

- [css] Blazor `.razor.css` styles only reach the component's own elements; style child-component markup with `::deep`.
- [css] Copy values from the UI diff report literally (`expected` column); never "improve" spacing or colors.
- [ui-loop] Keep UI slice target files small (< ~250 lines) so full-file output fits inside the local 8192-token window; split monolithic layout CSS before running `ui-loop.ps1`.
- [css] Keep `<header>` outer `color`/`padding` matched to the reference and apply inverse white text on inner wrappers so inherited `color`/`border-top-color` match.
- [blazor] Razor strips whitespace between `@if` blocks and adjacent tags; add `@(" ")` when container `textContent` pairing expects a space.
- [css] Match outer `<section>` `display`/`padding`/`color`/`background-color` to the reference and place inner padding and inverse white text on the inner wrapper; suppress Blazor `FocusOnNavigate` outline on hero `<h1>` with `:focus:not(:focus-visible) { outline: none; }`.
- [css] Flex column containers with `align-items: center` shrink block children and blockify `inline-flex` links to `flex`; use `display: block; text-align: center;` when centered copy blocks must span full container width.
- [css] Keep two-column editorial splits side-by-side on tablet (768px) and collapse to `1fr` at `<=720px`; include reference arrows (`&rarr;`) and `@(" ")` between adjacent Razor tags/conditionals so elements pair in `verify-ui`.
- [css] For mosaic card grids with mixed-aspect cards, use `display: block` on cards, `position: static` on `<img>`, and explicit `grid-template-rows`/`grid-auto-rows` per breakpoint; always pass `-Routes` and `-Scope` to `ui-loop.ps1`.
- [css] For bento gallery grids, match explicit desktop/tablet column/row tracks, parallax media inset (`inset: -18px 0 -54px 0` + `scale(1.03)`), and `<figcaption>` `max-width`/`line-height` per breakpoint; check both desktop (`-Scope 6`) and mobile/tablet (`-Scope 7`) blocks when a hidden mobile nav shifts block indices.
- [css] For full-bleed CTA banners, keep outer `<section>` plain (`display: block; position: static; padding: 0; background: transparent; color: #000`), place `min-height`/flex-centering/background on an inner wrapper, and use `display: block; text-align: center;` on the content container so centered copy spans full width and `inline-flex` CTAs are not blockified.
- [css] For `<footer>`, keep `margin-top: 40px` on all routes, use `width: var(--shell)` on desktop/mobile (`calc(100% - 61px)` at `<=1024px`) with `padding-inline: 0`, `margin-top: 18px` on footer headings/links/brand-link/copyright, and `display: block` on `.site-footer__bottom` at `<=820px` so mobile copyright spans full width.
- [razor] Never reference DTO properties not shown in the file/spec; on full-bleed storefront subpages, clear `.venue-main` padding (`display: block; padding: 0; margin-top: header-height`) and match reference image `aspect-ratio` + element-scoped selector specificity.
- [ui-loop] Extract large `@code` blocks into `.razor.cs` code-behind before running `ui-loop.ps1` so Razor + CSS fit inside the 8192-token local budget; use `role="group"` instead of `role="grid"` on flat CSS Grid button calendars to avoid `aria-required-children`.


- [css] Reset button font (`font: inherit;`) on image thumbnail buttons so child `<img>` elements inherit body typography instead of browser-default Arial 13.33px; constrain centered CTA card width on the card container (`max-width`) rather than centering children with auto margins.
- [css] Inherit `font-family`/`font-weight` on radio inputs inside styled labels, use HTML `form="id"` when a sidebar submit button sits outside `EditForm`, and place vertical offsets on subsection wrappers rather than `margin-top` on child headings/labels.
- [ui-loop] Avoid backticking non-target filenames in UI slice prose (parsed by `Get-SliceTargetFiles`), pass `-Routes` and `-Scope` explicitly, and set `font-family: var(--font-body)` with `::deep` on JS-injected calendar buttons.
- [css] On fixed-height split/stacked cards with static cover images, constrain the visual wrapper height with `overflow: hidden` (and match explicit `img` height on stacked viewports) instead of letting intrinsic image aspect ratios stretch grid rows.
- [css] On full-bleed background-image cards with glassmorphic overlays, keep `.venue-card__media` `position: absolute; inset: 0;` across mobile viewports, match explicit two-column track widths (`280px 169px`) so wrapped lists drive card height naturally, and add `@(" ")` after `@if` blocks before sibling headings so `<article>` textContent pairs.
- [css] Use `display: grid` (without `align-content: start`) on equal-height comparison/step cards so shorter cards stretch rows to match taller siblings, and add `@(" ")` around `@if` blocks inside cards so `<article>` textContent pairs.
- [css] When a reference card grid places `<article>` cards directly inside `<section>`, apply `display: grid` and `gap` directly on `<section>` (no inner wrapper `<div>`), set explicit `border-radius` (`28px` desktop/tablet, `20px` `<=720px`) when `--radius-card` differs, and cap subpage hero `<h1>` with `max-width: 12ch`.
- [ui-loop] Seed minimal compiling stub `.razor`/`.razor.css` files in U2 prep when creating a brand-new storefront subpage so `ui-loop.ps1` starts in `UiFix` with a live diff instead of reverting failed `UiImplement` builds.
- [ui-loop] When seeding U2 subpage stubs, include the reference section copy and card count so local `UiFix` can match computed styles instead of stalling on missing elements.
- [css] On subpage hero `<section>` blocks, use `<section>` with `position: relative` (not `<div>`), match exact `<h3>` card headings and 3-column grid breakpoints (`repeat(3, minmax(0, 1fr))` / `1fr` at `<=1024px`, `padding-bottom` 88px/64px/48px, `gap` 24px/18px/16px), and match paragraph line-wrap length across viewports.

- [efcore] Never use `.Include(child => child.Parent).ThenInclude(parent => parent.Children)` with `.AsNoTracking()` (EF Core throws cycle error); query from the parent DbSet (`Tenants.AsNoTracking().Include(t => t.Domains)`) instead.
- [csharp] Use exact option/result types (`TenancyOptions`, `PlatformResult.Ok(v)` / `PlatformResult.Fail<T>(statusCode, msg)`) rather than guessing class names from filenames (`TenantSettingsModels`) or inventing `PlatformResult<T>.NotFound()`.
- [blazor] Scoped ITenantContext and HttpCurrentUserService are empty inside InteractiveServer SignalR circuits; resolve both in a scoped CircuitHandler (OnCircuitOpenedAsync + CreateInboundActivityHandler) using NavigationManager.BaseUri and AuthenticationStateProvider.

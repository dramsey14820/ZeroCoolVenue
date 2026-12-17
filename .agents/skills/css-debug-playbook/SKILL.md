---
name: css-debug-playbook
description: Compact checklist of the Blazor/MAUI-vs-production-site CSS pitfalls that cause "close but not right" layouts. Read when a UI diff persists after a fix attempt.
---

# CSS / Blazor pitfall playbook

- **Copy `expected` values literally** from the UI diff report. Do not round, "improve", or substitute similar tokens unless `var(--x)` equals the expected value exactly.
- **CSS isolation**: `.razor.css` only styles the component's own elements. Markup rendered by a child component needs `::deep` (e.g. `.card ::deep h3 { }`).
- **Template leftovers**: remove Bootstrap/`app.css` defaults (`h1:focus`, `.content` padding, `#blazor-error-ui`), they change spacing and fonts.
- **Reset parity**: match the reference's `box-sizing`, `html` font-size, `body` line-height and heading margins before tuning components.
- **Fonts**: self-hosted files from `wwwroot/fonts` via the generated `fonts.css`; a fallback font shifts wrapping and everything below it.
- **Wrapper elements**: Blazor layouts add wrapper `div`s. Child-combinators (`>`) and flex/grid direct-children rules break; target classes instead.
- **Viewport**: use `100dvh` (not `100vh`) and `env(safe-area-inset-*)` for Android WebView; keep `<meta name="viewport" content="width=device-width, initial-scale=1">`.
- **Images/SVG**: set intrinsic `width`/`height`, `object-fit`, and aspect-ratio exactly as the reference.
- **Row vs column**: `gap` sets both `row-gap` and `column-gap`; `grid-template-columns` computed values are resolved px tracks, so fix the *rule* (`repeat(3, 1fr)`), not the px numbers.
- **States**: hover/focus/active styles are checked via configured interactions; use the same properties as the reference state.
- **Fix order**: top-down, one or two divergences per attempt; later `y`/`height` deltas usually disappear by themselves.
- **Never** touch files outside the allowed list, and never add inline `style=""`.


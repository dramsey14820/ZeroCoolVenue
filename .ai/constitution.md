# Project Constitution

> Keep under 300 tokens. Loaded into every local Ollama prompt.

## Stack & Targets
- **.NET**: .NET 10 (LTS), C# (`<Nullable>enable</Nullable>`, `-warnaserror`).
- **UI**: Shared RCL (`ZeroCoolVenue.Shared.UI`) hosted by **Blazor Web App** (`ZeroCoolVenue.Web`, SSR + InteractiveServer) plus minimal **Android** web-wrapper (`ZeroCoolVenue.Android`). No Windows/WiX desktop target.
- **Styling**: Pure **CSS Grid** & **CSS Flexbox** with `.razor.css` isolation, mobile-first, per-tenant CSS variables. No Bootstrap/Tailwind.
- **Data & Auth**: **PostgreSQL** (`Npgsql` + EF Core 10, `jsonb`, `AsNoTracking()` for reads, global `TenantId` query filter) + **ASP.NET Core Identity** (`Administrator`, `VenueAdmin`, `VenueCustomer`, `Public`).
- **Providers & Tests**: Pluggable providers (Stripe Connect/API keys, Google/MS Graph Calendar, Azure Blob/S3/R2 Storage, ACS Email/SMS). xUnit + FluentAssertions + NSubstitute + bUnit.

## Hard Constraints
- **Entry Point**: Explicit `public class Program` + `static void Main(string[] args)`. **No top-level statements.**
- **Boundaries**: Vertical slices (`Features/<Feature>/<Action>/`). Razor injects `I*Service` only—never `DbContext` or provider SDKs.
- **Safety**: Parameterized queries/LINQ; enforce `TenantId` + role/owner checks; propagate `CancellationToken`; UTC timestamps (`TimeProvider`); never swallow exceptions or block async calls.

## Token & Handoff Rules
- **Local Cap**: Ollama `num_ctx: 8192` (`qwen2.5-coder:7b` gen; `qwen3.5:9b` fixes & Pass-1 review).
- **Context**: Pass only this file, active `slice-XX.md`, target files, and failing output. Never dump the repo.
- **Gate**: Max 2 local fix retries -> escalate to Gemini. `dotnet build -warnaserror` + `dotnet test` -> Pass-1 local -> Pass-2 Gemini `git diff --staged`.

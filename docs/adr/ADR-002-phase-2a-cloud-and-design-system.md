# ADR-002: Phase 2A — new design in code (cloud hosting deferred)

**Status:** Accepted (08.12.2026, D48–D50)
**Date:** 04.12.2026
**Deciders:** Berke (founder); drafted by the developer role
**Plan:** private roadmap (Phase 1M follow-ups and Phase 2) · **Builds on:** ADR-001
**Scope change (04.12.2026, founder):** keep spending to a minimum. Cloud hosting moves to the end of Phase 2 (when the closed pilot needs it). Phase 2A is "new design in code" only, on the local API and local PostgreSQL, demo data only. Free tools only; no paid UI kits, chart libraries or services.

## Context

- The mobile app has a Shell with two tabs, a navy/grey palette (`Colors.xaml`), four bundled fonts (D19) and one `Styles.xaml`. Pages: `AddMeasurementPage`, `HistoryPage`. View models live in `Human360.Mobile.Core` (singletons; the history one listens for saved measurements).
- The founder's new design (D28): white + coral, Figtree, big touch targets, status chips with shape and words, four labelled tabs, 7/30-day chart with a shaded normal-range band.
- `api-contract.md` has only `GET /api/elders/{id}/measurements?type=`: no date range and no "latest per type". The new Bugün and Geçmiş screens need both.
- Constraints: one part-time developer; small verifiable steps; text scaling must stay on; every change has tests; trim-safe Release build is a CI gate (D22); no real data (D10).

## Decision (proposed)

Rebuild the mobile UI on a small, free, in-repo design system (no new NuGet packages), then rebuild four screens on it, reusing the existing view models. The API changes only additively.

### 2A.5 Design system structure (`src/Human360.Mobile`)

- **Tokens, `Resources/Styles/Colors.xaml`:** replace the navy palette with the D28 values: `Coral #E0694B` (fills, large/bold elements), `CoralText #B5472D` (coral text), `Peach #FFF4EE`, `PeachStrong #FFE3D6`, `Border #F1D9CD`, `Ink #2A211D`, `Secondary #6B5A52`, `InRange #1F6B50` on `InRangeBg #E6F4EE`, `OutOfRange #8A4B00` on `OutOfRangeBg #FFF1D6`, white `Surface`. Coral on white is only about 3.3:1, so coral is never used for body text; a unit test checks every text/background pair used (WCAG AA 4.5:1 for normal text, 3:1 for large text and UI shapes).
- **Merged dictionaries** (replacing the single `Styles.xaml`), all merged in `App.xaml`: `Typography.xaml` (Title, Body 17, Caption 15, Value), `Buttons.xaml` (`PrimaryButton` coral fill with white text, `SecondaryButton` outlined; both at least 56 dp tall), `Surfaces.xaml` (Card, Chip, Tile borders), `Shell.xaml` (tab bar colours). Old tokens (`Paper`, `Navy`, `Accent`...) are deleted in the package that migrates the last page, so two palettes never coexist.
- **Fonts:** Figtree (SIL OFL 1.1, free for commercial use) replaces Archivo, Instrument Sans and JetBrains Mono (supersedes D19's font choice). Same method as D19: MAUI on Android cannot select variable-font axes, so cut static instances (Regular 400, Medium 500, SemiBold 600, Bold 700) with fontTools (free) into `Resources/Fonts/Figtree-*.ttf`, register aliases in `ConfigureFonts` (`UiRegular`, `UiMedium`, `UiSemibold`, `UiBold`), ship `OFL-Figtree.txt`, delete the old fonts and their licence texts. The in-app "Lisanslar" page (M.11, D21) is still due before a store release. No monospace font: values are right-aligned instead.
- **Custom controls** (`Controls/`, XAML `ContentView`s with bindable properties; buttons stay styles):
  `Card`; `Chip` (selectable, 56 dp tall, name and "seçili" state on the tappable element for TalkBack, as in D20); `StatusChip` (in range / out of range, with ▲/▼ and words, never colour alone, D28); `SummaryTile` (type, last value, status chip, time); `TypeTabs` (per-type segmented tabs); `RangeChart` (below).
- **Bottom tab bar:** Shell `TabBar`, four tabs with labels always visible; icons as bundled SVG (`MauiImage`, free to draw or take from an open icon set with a licence that allows commercial use, for example Lucide, ISC). Kaydedildi is a pushed result page, not a tab. The fourth tab is not defined in the brief (see Decisions).
- **Text scaling stays on:** no fixed heights on text containers; each screen is checked at the largest Android font size on the emulator.

### Chart: `GraphicsView` + `IDrawable` (recommended), no library

`Microsoft.Maui.Graphics` ships with MAUI (MIT), has no extra dependency, is trim-safe (D22 gate) and costs nothing. The chart needs one line/points series and a shaded range band over 7 or 30 days, which is a few dozen lines of drawing.
- Geometry (axis scaling, band rectangle, point positions, gaps for days without readings) is a **pure function in `Human360.Mobile.Core`**, unit-tested; the drawable only paints. Out-of-range points get the amber colour **and** a different marker shape.
- Accessibility: `SemanticProperties.Description` with a text summary (count, lowest, highest, number out of range); the reading list under the chart is the accessible fallback.

| Library | Licence | Verdict |
|---|---|---|
| **GraphicsView (chosen)** | Part of MAUI, MIT | Enough for one series + band; no trimming or version-lag risk |
| LiveCharts2 | MIT, free commercial use | Capable, but pulls in SkiaSharp; MAUI support has lagged MAUI releases; risks the trim gate. Fallback if charts grow beyond one series |
| Microcharts | MIT | Little maintained; no range band |
| Syncfusion / Telerik / DevExpress | Community or paid; revenue/headcount terms | Rejected: not free without conditions |

(Licence statements from memory of the projects' public licences; check each LICENSE file if the fallback is ever used. SkiaSharp itself is MIT.)

### 2A.6 Screens and API

- **Screens:** Bugün (home: elder header, summary tiles per type, primary "Ölçüm ekle"), Ölçüm ekle (existing `AddMeasurementViewModel`, new layout), Kaydedildi, Geçmiş (type tabs, 7/30-day toggle, chart, list). The "tanı değildir" disclaimer stays on every screen. New view models in `Human360.Mobile.Core`: `TodayViewModel`, a chart/history extension for 7/30 days.
- **API (additive, `api-contract.md` updated in the same package):** `GET /api/elders/{id}/measurements` gets optional `from`, `to` (UTC) and `limit`. "Latest per type" is first derived client-side (one call per type with `limit=1`); a `summary` endpoint is added only if that proves too slow. The normal-range band comes from `GET /api/measurement-types` (verify it carries ranges; add them if not). Ranges stay placeholders and the screens must not interpret them (CLAUDE.md).
- **Web UI:** unchanged in 2A (D14 stands). Whether to retire it is decided when hosting is decided (see Deferred). No new web features.

## Work packages (order)

| # | Package | Size | Tests |
|---|---|---|---|
| A1 | API additions: `from`/`to`/`limit`, `api-contract.md` | S | Unit tests for filtering, limit and validation (reversed dates, bad values); Mobile.Core client tests for the new query parameters; existing 41 + 99 stay green |
| A2 | Tokens, merged dictionaries, buttons, Figtree fonts, 4-tab shell on the existing pages (old pages restyled minimally so the app still runs) | M | Contrast test of all token pairs (Mobile.Core.Tests); Release build with trim gate green; visual check at largest font on emulator |
| A3 | Controls: `Card`, `Chip`, `StatusChip`, `SummaryTile`, `TypeTabs` | M | View-model/label logic for status chip text and arrow (Mobile.Core tests); TalkBack pass on emulator |
| A4 | Chart geometry (Core) + `RangeChart` drawable | M | Unit tests: scaling, band, empty and one-point series, 7 vs 30 days, gaps, out-of-range marker flags |
| A5 | Ölçüm ekle + Kaydedildi screens | M | Existing add-measurement view-model tests; new tests for the saved-result state and navigation; manual demo flow (pulse 118 → warning → save) |
| A6 | Bugün (`TodayViewModel`) | M | Fake-API tests: latest per type, status mapping, empty and error states |
| A7 | Geçmiş (type tabs, 7/30 toggle, chart, list) | L | Fake-API tests: filter by type, range toggle, chart input; TalkBack pass; largest-font pass |
| A8 | Cleanup: delete old tokens/fonts, README, internal notes | S | `dotnet test` all projects; CI green; code-reviewer verdict |

A1 can run in parallel with A2. A2 before A3 to A7; A4 before A7.

**Exit check (proposal):** on the Android emulator or a phone against the local API (`run-demo.cmd` / `http-lan`), the redesigned Bugün / Ölçüm ekle / Kaydedildi / Geçmiş screens work, including the chart at 7 and 30 days; all tests green; code-reviewer verdict has no blocking findings. (The earlier "over HTTPS against the cloud API" part moves to the end of Phase 2 with hosting.)

## Deferred: cloud hosting (until the closed pilot needs it, end of Phase 2)

Not researched or built now. Before the pilot the founder must decide:
1. **Region** and the KVKK art. 9 cross-border basis (plan 2.11). AWS has no full Region in Türkiye (only an Istanbul Local Zone attached to Frankfurt, no managed database there; checked 04.12.2026), so a foreign region or a Turkish host must be chosen with the lawyer review.
2. **Smallest-cost hosting option** for one container and one PostgreSQL, HTTPS included, compared at that time with current prices. Note: AWS App Runner no longer accepts new customers (since 30 Apr 2026).
3. **Budget alarm** with a hard monthly ceiling set before anything is created.
4. Secrets store, a low-privilege DB user (D4, D8, plan 2.14), a deploy pipeline (D23 covers build and test only), and whether the web UI is retired then.
Until then: HTTPS stays out of scope, cleartext stays Debug-only (D16), and no real data is stored.

## Risks

- **Coral contrast:** coral on white is low for text; mitigated by `CoralText` and the contrast test; older-user check in the Phase 1 interviews.
- **Font cutting** repeats D19 work; weights must be checked on a physical phone.
- **Layout at large font sizes** is the likeliest source of rework (A7); test early on A2/A3.
- **Chart accessibility:** a drawn chart is invisible to TalkBack; the text summary and list are mandatory, not optional.
- **Two UIs** (web and mobile) stay until the retire decision; the API change is additive so the web UI keeps working.
- **Interpretation creep:** a status chip next to a value is a range flag, not advice; wording stays "not a diagnosis" (device-software check, plan 4.3).
- **Solo-developer time:** A7 is the largest package; split it if it exceeds a few days.

## Decisions the founder must make

1. Accept Figtree (replacing the three D19 fonts) and the hand-drawn `GraphicsView` chart with no library.
2. The **fourth bottom tab**: Bugün, Ölçüm ekle, Geçmiş plus what (for example Ayarlar with the server address and licences)?
3. Accept the API additions (`from`/`to`/`limit`) and "latest per type" derived client-side first.
4. Accept moving cloud hosting to the end of Phase 2 and the exit check above (new D-entry; supersedes the earlier Phase 2A proposal).
5. Login method for Phase 2 (passwordless e-mail code proposed vs plan 2.1 e-mail + password): not needed for 2A; decide before Phase 2 starts.
6. Retire the web UI: decide with hosting, not now.

## Action items

1. [ ] Founder answers decisions 1-4; developer records them and moves this ADR to Accepted.
2. [ ] Add Phase 2A to the private roadmap (goal, task table A1-A8, exit check above).
3. [ ] Start with A1 and A2.

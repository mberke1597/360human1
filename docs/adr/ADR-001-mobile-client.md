# ADR-001: Mobile client — .NET MAUI (Android first) on the existing API

**Status:** Accepted
**Date:** 01.12.2026
**Deciders:** Berke (founder)
**Plan:** private roadmap (Phase 1M)

## Context

- The PoC is an ASP.NET Core .NET 10 Minimal API that also serves a TypeScript web UI. Caregivers live on their phones; the product should be a mobile app.
- The roadmap had mobile in Phase 4 (after the pilot) and a PWA in Phase 3.5. The founder decided to build the mobile client now, so it can be the prop for the Phase 1 caregiver interviews.
- Constraints: one part-time developer who knows C#; no real health data before the Phase 2 KVKK work; the app must keep saying "not a diagnosis"; the same API serves every client (CLAUDE.md).
- Machine: Windows 11, .NET 10 SDK, JDK 21. No Mac, so iOS cannot be built here.

## Decision

Build an **Android app with .NET MAUI (`net10.0-android`)** that talks to the **unchanged HTTP API** in `api-contract.md`. Split it into:

- `src/Human360.Mobile.Core` (`net10.0` class library): client DTOs mirroring `api-contract.md`, a typed `ApiClient` over `HttpClient`, view models (CommunityToolkit.Mvvm), Turkish formatting and client-side range checks. **No MAUI dependency**, so it builds and is unit-tested without the Android SDK.
- `src/Human360.Mobile` (MAUI, Android): pages (XAML), DI, platform config only. Thin.
- `tests/Human360.Mobile.Core.Tests` (xUnit): API client tests with a fake `HttpMessageHandler`, view-model tests with a fake API.

The mobile app does **not** reference `Human360.Application` or `Human360.Domain`: the HTTP contract is the boundary, as it will be for any future client.

## Options considered

### A: .NET MAUI, Android first — chosen
| Dimension | Assessment |
|---|---|
| Complexity | Medium (new UI stack, Android tooling) |
| Cost | Free; ~5–8 GB of SDKs |
| Scalability | Same API for any client; iOS later from the same code with a Mac |
| Team familiarity | High — C#, .NET 10, same test framework |

**Pros:** one language end to end; foreseen in PoC plan §10; real native app for interviews; offline/BLE (Phase 4.2) possible later.
**Cons:** large SDK install; MAUI build times; iOS needs a Mac.

### B: Capacitor wrap of the existing TypeScript UI
| Dimension | Assessment |
|---|---|
| Complexity | Low |
| Cost | Free; Node + Android SDK |
| Scalability | Web UI inside a WebView; native features via plugins |
| Team familiarity | Medium |

**Pros:** fastest; reuses the current UI. **Cons:** a web page in a shell, weaker feel for older users; diverges from the plan's MAUI choice; BLE via third-party plugins.

### C: PWA only (old plan 3.5)
**Pros:** no install, no store. **Cons:** not a "real app" for interviews; limited background/BLE on Android, worse on iOS.

## Trade-off analysis

MAUI costs the most up front (tooling, learning XAML) but keeps one language and puts all logic in a plain `net10.0` library that is fast to test. Capacitor would be quicker this week but leads to a rewrite when Bluetooth meters (4.2) arrive. The deciding factors were the single developer's C# skills and the plan's stated direction.

## Consequences

- **Easier:** testing logic without an emulator; adding iOS later; reusing view models if a desktop/MAUI Windows target is ever wanted.
- **Harder:** two UIs (web + mobile) to keep in sync with the contract until the web UI is retired or reduced to a landing/demo page.
- **Networking:** emulator reaches the laptop at `http://10.0.2.2:5080`; a physical phone needs the API bound to the LAN (`http-lan` launch profile) and cleartext HTTP allowed **in Debug only**. HTTPS is mandatory once real data exists (Phase 2.8).
- **Revisit:** auth (Phase 2.1) adds a token to `ApiClient`; per-elder ranges (2.3) remove the hard-coded elder id 1; PWA task 3.5 is superseded.

## Action items

1. [ ] M.1 Install MAUI Android workload, Android SDK, emulator image
2. [ ] M.2 `Human360.Mobile.Core`: DTOs + `ApiClient` + tests
3. [ ] M.3 View models + formatting + client-side validation + tests
4. [ ] M.4 `Human360.Mobile` MAUI app: two screens, brand, disclaimer
5. [ ] M.5 API `http-lan` launch profile; README "Run the mobile app"
6. [ ] M.6 Exit check on the emulator (see plan Phase 1M)

# 360human web app (`/app/`)

An installable web client for iPhone/Safari. The existing API serves it from the same origin. It covers: register / sign in with e-mail and password, profile, add a person, notice and the person's own consent ("Telefonu verin"), add a measurement, Kaydedildi, Geçmiş with a type filter, withdraw consent, sign out.

**Invented data only** until the Phase 2 KVKK work is done and a lawyer has reviewed the notice.

- Source: `src/Human360.Api/ClientApp/pwa` (plain TypeScript). HTML, CSS, icons and compiled files: `src/Human360.Api/wwwroot/app`.
- No server code, CSP, rate limit or sign-in rule was changed.

## Run

```
dotnet run --project src/Human360.Api --launch-profile http     # then open http://localhost:5080/app/
```

After a change to the TypeScript:

```
cd src/Human360.Api
npm install          # once
npm run build:pwa
```

If a file is added to the static shell, also add it to `SHELL` in `pwa/sw/sw.ts` and raise the cache number there.

**On an iPhone** the page must come from an https address (service worker). Open `https://<server>/app/` in Safari → Paylaş → Ana Ekrana Ekle. The Home Screen app has its own storage, so sign in once more there.

## Tests run, 27.12.2026

Environment: a copy of this source in a Linux cloud machine (Ubuntu 24.04, .NET SDK 10.0.116, TypeScript 5.9.3), API in Development with the in-memory database, invented data. The production server was not used. NuGet was not reachable there, so the copy was built against the library files already in `tests/Human360.UnitTests/bin/Release`.

- **Chromium 159** (Playwright, headless, iPhone 13 profile, 390 px wide): 78 checks, 78 passed (repeated after the draft labels were removed, D84). One check failed in the first run because the check itself was wrong (it took `/app/js/api.js` for an API answer); it was corrected and everything was run again.
- **WebKitGTK 2.52.6** (Safari's engine family, but on Linux; iPhone user agent, window 447 px wide): main flow, 18 checks, 18 passed (before D84; not repeated).
- **Server unit tests** (`Human360.UnitTests`): 548 passed, 0 failed, before and after.
- `Human360.Mobile.Core.Tests`: not run (no mobile file changed).

"Simulated" = the browser was given that answer instead of the server's. Everything else came from the running API.

| Input | Expected | Actual | Engine |
|---|---|---|---|
| Pulse 118 | Live ▲ warning, saved with ▲ Yüksek | As expected | Both |
| Pulse 100 and 60 (limits) | No warning | No warning (60: Chromium only) | Both |
| Pulse 101 / 59 | ▲ üstünde / ▼ altında | As expected | Chromium |
| Pulse 5 | "Nabız 20 ile 250 bpm arasında olmalı.", nothing sent | As expected, 0 requests | Both |
| Pulse empty, `abc`, `88,5`, `251` | Error on the field, nothing sent | As expected, 0 requests | Chromium |
| Blood pressure 80/120 (and 90/90) | "Küçük tansiyon, büyük tansiyondan küçük olmalı." | As expected (90/90: Chromium only) | Both |
| Blood pressure 150/55 | Büyük ▲ Yüksek, Küçük ▼ Düşük | As expected | Chromium |
| Temperature 37,5 / 36.8 / 37.55 | No warning / saved as 36,8 / "En fazla 1 ondalık basamak" | As expected | Chromium |
| Reading stored but the answer lost, then Kaydet again | Same `clientId`, one row | 2 requests, same id, 1 row | Chromium |
| Failed save, value edited, Kaydet | New `clientId` | New id | Chromium |
| API process stopped, Kaydet | "Sunucuya ulaşılamıyor…", value kept | As expected | Both |
| API stopped, app reopened | App opens from cache, error with "Yeniden dene" | As expected | Both |
| Phone offline | "İnternet bağlantısı yok." | As expected | Chromium |
| Consent withdrawn elsewhere, Kaydet (409) | Not saved, "Rızayı al", reading kept | As expected | Chromium |
| Consent record | Notice and consent text version + hash equal the API's | Equal | Chromium |
| Wrong password (401) / used e-mail (409) | Server's Turkish message | As expected | Chromium |
| Session revoked on the server (401) | Sign-in screen, "Oturumunuzun süresi doldu…" | As expected | Chromium |
| Note with a hidden control character (400) | Error on the note | As expected | Chromium |
| 21st sign-in request in a minute (429) | "… N saniye sonra tekrar deneyin." | "60 saniye sonra" | Chromium |
| Save answered 403, 413, 422, 429, 500, 503 (simulated) | Own Turkish text, value kept | As expected | Chromium |
| HTML in a name and a note | Shown as text | Shown as text | Chromium |
| Sign out | Token refused by the server, nothing stored | 401, nothing stored | Chromium |
| Service worker cache | Static files only, no `/api` | 13 static files, 0 `/api` | Both |
| Install hint | Only iOS Safari, not from the Home Screen (user agents simulated) | As expected | Chromium |


## Known limitations

- **Not tested on a physical iPhone**: the Home Screen install, safe areas, keyboard, password saving and VoiceOver still need a check there.
- **Not tested against PostgreSQL** or the live server.
- **Token storage:** the API accepts only a bearer token, not an HttpOnly cookie, so page script has to hold it. The access token stays in memory. The refresh token is in `sessionStorage` (gone when the app closes) or, only if the person ticks "Bu telefonda oturumum açık kalsın", in `localStorage`. A malicious script on the same origin could read it. iOS may also clear a website's storage after a period without use.
- No Google sign-in: accounts opened with Google cannot sign in here. No password reset.
- No chart, no rename, no custom measurement time (the server's time is used), no reminders or notifications. Geçmiş shows the newest 100 readings.
- A typed, unsaved reading is lost when the app is closed. The "not saved twice" protection covers an unchanged reading retried within 10 minutes while the app stays open.
- Offline, the app opens but cannot read or save.
- The ranges are examples without a physician's review. **Tanı değildir.**

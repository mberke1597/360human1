# 360human — PoC

**Durum / Status:** demo, not a medical device, no real data. Ranges are placeholders and the app is not a diagnosis. / Demo, tıbbi cihaz değildir, gerçek veri yoktur; aralıklar yer tutucudur, teşhis değildir.

## Download (Android preview)

Preview APK v0.1.1 (Release build, signed with the shared Android debug key, demo data only): https://github.com/mberke1597/360human1/releases (the v0.1.1-preview release, once published).

1. On the phone, allow installing from unknown sources (Settings, for the browser or file manager you use).
2. Open the downloaded APK and install it.
3. The APK connects to the demo server automatically over https; there is nothing to configure and no server address to enter.
4. Sign in with your phone number and type the code you receive.

Yükleme (TR): bilinmeyen kaynaklardan yüklemeye izin verin, APK'yı açın. Uygulama demo sunucuya kendiliğinden bağlanır; ayarlanacak bir şey yok.

Developers: to run against a laptop API use a Debug build (`dotnet build -c Debug`, or `-p:Human360DebugServer=<url>` for a default address) and Ayarlar → Sunucu (Debug only). A Release build uses the fixed https address `-p:Human360ApiBaseUrl=<https url>`.

A caregiver records an elderly relative's health measurements (pulse, blood pressure, blood sugar, temperature) and sees the history; values outside the normal range are flagged. HTTP contract: `api-contract.md`.

## Run the demo

Double-click `run-demo.cmd`, or:

```
dotnet run --project src/Human360.Api --launch-profile http
```

This starts the API (http://localhost:5080). Stop with Ctrl+C. **The web page at that address is the old PoC and no longer works on its own:** the API now needs a signed-in user and the page has no sign-in, so it shows "Web demosu artık giriş gerektiriyor; Android uygulamasını kullanın." Use the Android app (sign-in codes appear in the API log in Development).

## Security settings

Configuration keys (appsettings, environment variables such as `RateLimiting__PostPermitLimit`, or user-secrets). Information disclosure is only partly addressed: the `Server` header, the provider name in `/api/health` and the console output of `DatabaseSelector` are still open.

| Key | Default | Meaning |
|---|---|---|
| `Limits:MaxApiBodyBytes` | 65536 | Largest request body for `/api/*`; larger gets 413 |
| `RateLimiting:Enabled` | true | Per-client-IP limit on POST |
| `RateLimiting:PostPermitLimit` / `WindowSeconds` | 60 / 60 | POSTs allowed per window; over the limit gets 429 |
| `RateLimiting:AuthPostPermitLimit` | 20 | POSTs to `/api/auth/*` allowed per window (per minute by default), in a bucket separate from the general one |
| `Auth:CodePepper` | random per process | Secret for hashing sign-in codes. Outside Development, startup fails when sign-in codes are enabled and it is missing or under 32 bytes |
| `Auth:LogCodes` / `Auth:AllowLogCodesInProduction` | true in Development, else false / false | Writes the code to the API log (phone masked). Outside Development `LogCodes=true` is refused unless `AllowLogCodesInProduction=true` |
| `Auth:FailedVerifiesPerPhonePerHour` | 10 | Failed code checks per phone across all its codes; reaching it blocks verify and new codes (429) |
| `Security:RequireHttps` | true outside Development, false in Development | HTTPS redirection and HSTS. Set `https_port` (or `ASPNETCORE_HTTPS_PORT`, or an https URL in `ASPNETCORE_URLS`) so the redirect knows the port; without one, startup logs an error and nothing is redirected |
| `Security:KnownProxies`, `Security:KnownNetworks` | empty | IP addresses / CIDR ranges of the reverse proxy whose `X-Forwarded-For` and `X-Forwarded-Proto` are trusted. Empty = forwarded headers are ignored |
| `AllowedHosts` | `*` | Fine for the demo. **Set the real host name at deployment**; outside Development the API logs a warning while it is `*` |
| `Demo:Seed` | false (always on in Development) | Seeds "Ayşe Demir" and sample readings. Off by default in Production, even with `Database:AllowInMemory=true` |

**Behind a TLS-terminating proxy** (load balancer): set `Security:KnownProxies` / `Security:KnownNetworks` to the proxy so `X-Forwarded-Proto` is honoured, otherwise the API sees plain http and the redirect loops. If the proxy itself enforces HTTPS, set `Security:RequireHttps=false` instead.

**Rate limit key:** the client IP; IPv4-mapped IPv6 addresses count as IPv4 and IPv6 clients share one bucket per /64 prefix. A request without a remote address (in-process test server) shares a single `unknown` bucket. Behind a proxy without `KnownProxies`, all clients share the proxy's address and therefore one bucket.

**413 on chunked bodies:** a `Content-Length` over the limit is answered by the API middleware; for a chunked body Kestrel enforces the same limit while the body is read and the API writes the same 413 ProblemDetails. The chunked path is not covered by an automated test (the in-process test server does not enforce it); it was verified manually with `curl -H "Transfer-Encoding: chunked"`.

A Production run on demo data therefore needs both `Database:AllowInMemory=true` and `Demo:Seed=true` if the sample data is wanted. `run-demo.cmd` and the launch profiles run in Development and are unaffected.

## Database

- Without a password it runs on **in-memory demo data** (badge "Demo verisi"); data resets on restart.
- To use the local PostgreSQL (`localhost:5432`, user `postgres`, database `human360` is created automatically):

```
dotnet user-secrets set "ConnectionStrings:Human360Password" "<your-postgres-password>" --project src/Human360.Api
```

If PostgreSQL is configured but can't be reached, the API retries until `elapsed + delay` would exceed the timeout (about 30 s; the last 5 s probe can overrun it) and then **stops with a clear error**; it never falls back to in-memory . In-memory demo mode runs only in Development with no password set, or in any environment with `Database:AllowInMemory=true` (also when a host is configured without a password). **Warning: with `AllowInMemory=true` a configured PostgreSQL host without a password runs on in-memory data that is lost on restart.** A whitespace-only password counts as no password; certificate/handshake errors fail at once, network errors during the handshake are retried; the retry delay is at least 1 s. Settings: `Database:StartupTimeoutSeconds` (30), `Database:StartupRetryDelaySeconds` (3). `GET /api/health` shows which database is active.

### Schema changes

The schema is managed with EF Core migrations (`src/Human360.Infrastructure/Persistence/Migrations`). To add one:

```
dotnet tool restore
dotnet ef migrations add <Name> --project src/Human360.Infrastructure --output-dir Persistence/Migrations
```

The PostgreSQL app applies pending migrations on start. A database created before migrations existed (by the old `EnsureCreated` code) is baselined automatically: the app records `InitialCreate` as applied and logs a warning. If its tables do not match `InitialCreate`, the app stops with a message to recreate the database instead of guessing.

On a server where `human360` does not exist yet, the first start logs one expected EF connection error (`Database.Connection[20004]`) while it checks for the database, then creates and seeds it.

## Structure

```
src/Human360.Domain          entities, enums, range rules (no dependencies)
src/Human360.Application     use cases, DTOs, Turkish validation messages
src/Human360.Infrastructure  EF Core (PostgreSQL / InMemory), repositories, demo seed
src/Human360.Api             Minimal API + static frontend (wwwroot)
  ClientApp/*.ts             TypeScript source  → compiled to wwwroot/js
src/Human360.Mobile.Core     mobile client logic: API client, view models (net10.0, no MAUI)
src/Human360.Mobile          .NET MAUI app, Android only
tests/Human360.UnitTests     411 xUnit tests
tests/Human360.Mobile.Core.Tests  330 xUnit tests
```

## Run the mobile app

The Android app (`src/Human360.Mobile`) uses the same API. Design: `docs/adr/ADR-001-mobile-client.md`. Demo data only, Debug builds only (cleartext HTTP is allowed in Debug and blocked in Release).

Prerequisites: .NET 10 SDK, `dotnet workload install maui-android`, Android SDK with an API 35 emulator image, and JDK 21 (Eclipse Adoptium). `run-mobile.cmd` expects the SDK in `%LOCALAPPDATA%\Android\Sdk` and the JDK in `C:\Program Files\Eclipse Adoptium`.

**Emulator**

1. Start the API: `run-demo.cmd`.
2. Start the emulator: `emulator -avd human360_api35` (from the Android SDK `emulator` folder).
3. Build, install and start the app: `run-mobile.cmd`.

The emulator reaches the laptop at `http://10.0.2.2:5080/`, which is the default.

**Physical phone**

1. Start the API on the local network: `dotnet run --project src/Human360.Api --launch-profile http-lan`. It listens on `0.0.0.0:5080`.
2. Allow the API through Windows Firewall when asked (private network).
3. Connect the phone to the same Wi-Fi as the laptop, and find the laptop's IPv4 address with `ipconfig`.
4. Connect the phone by USB with USB debugging on, and run `run-mobile.cmd`.
5. In the app, open Ayarlar → Sunucu and enter `http://<laptop-LAN-IP>:5080/`.

Stop the `http-lan` API when you are done. Sign-in codes appear only in the API log in Development; do not put real measurements through the demo.

**Warning:** the `http-lan` profile exposes the API (demo data, plain http, sign-in code in the log) to everyone on the same network. Use it for the phone demo only, on a network you trust, and never with real data.

**Release builds.** The local demo (emulator `10.0.2.2` or the LAN) always needs a **Debug** build: Release is https-only and cannot reach it. A Release app uses only the https address fixed at build time and never reads a stored one: set it with `-p:Human360ApiBaseUrl=https://...` (default `https://api.360human.invalid/`, which never resolves, until hosting is decided; the build fails if it is not https). The "Sunucu" address and plain http exist in Debug only. Cleartext is blocked by `network_security_config.xml` (`Platforms/Android/NetworkSecurity/Release`); Debug allows it for every host because Android cannot limit cleartext to private LAN ranges. Backup is off: `allowBackup="false"` plus `data_extraction_rules.xml` and `backup_rules.xml` exclude all app data from cloud backup and phone-to-phone transfer.

**Release signing.** A Release build is currently signed with the shared Android debug key; do not hand such an APK to anyone for a pilot. Before any pilot build: create a private release keystore **outside the repository** (never commit it, back it up), pass it with `-p:AndroidKeyStore=true -p:AndroidSigningKeyStore=<path> -p:AndroidSigningKeyAlias=<alias>` and give the passwords through environment variables (`-p:AndroidSigningStorePass=env:KEYSTORE_PASS -p:AndroidSigningKeyPass=env:KEY_PASS`), and publish through Play App Signing so Google holds the app-signing key and your keystore becomes the upload key. No keystore exists in this repository.

## Frontend changes

```
cd src/Human360.Api
npm install          # once
npm run build:client # tsc only, no bundler
```

## Tests

```
dotnet test
```

Ranges are PoC placeholders, not medical advice; a physician must review them before real use.

## Third-party licences

Fonts are bundled so the web demo and the app work offline, all under the SIL Open Font License 1.1:

| Font | Where | Licence |
|---|---|---|
| Archivo, Instrument Sans, JetBrains Mono (variable) | web, `src/Human360.Api/wwwroot/fonts` | `OFL-Archivo.txt`, `OFL-InstrumentSans.txt`, `OFL-JetBrainsMono.txt` |
| Figtree (Regular, Medium, SemiBold, Bold) | mobile, `src/Human360.Mobile/Resources/Fonts` | `OFL-Figtree.txt` |

Before a store release, also show the licences inside the app.

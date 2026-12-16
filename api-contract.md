# 360human PoC — API contract (source of truth for backend + frontend)

Base URL: same origin (the API serves the frontend from `wwwroot`).
Dev URL: `http://localhost:5080`. JSON is camelCase. Dates are ISO 8601 UTC (`2026-11-23T09:42:00Z`).
User-facing text (validation messages, display names) is **Turkish**; code, routes and enum values are English.

## Enums (sent as strings)
- `MeasurementType`: `Pulse` | `BloodPressure` | `BloodSugar` | `Temperature`
- `HealthStatus`: `Good` | `Fair` | `Poor`   (UI labels: İyi / Orta / Kötü)

## Common response rules
- Every response carries `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `X-Frame-Options: DENY` and a `Content-Security-Policy` (`default-src 'self'; ... frame-ancestors 'none'`).
- Every `/api/*` response carries `Cache-Control: no-store` (health data must not be cached).
- Outside Development the API redirects http to https and sends HSTS (`Security:RequireHttps`, default true outside Development; set false only behind a TLS-terminating proxy that does not forward the scheme, or for plain-http tests).
- 413 and 429 apply to every `/api/*` request / POST respectively, see POST measurements.

## GET /api/health
200: `{ "status": "ok", "database": "PostgreSQL" }` (`database` is `PostgreSQL`, or `InMemory` in demo mode). No data, no auth.

## Authentication and per-elder authorization (P2, closes pentest F1/F2)

Sign-in (D73): **Google** (`POST /api/auth/google`) and **e-mail plus a one-time code** (`/api/auth/email/*`); phone plus code is development only (see below). No password. Tokens are opaque (`h360_...`), the server stores only hashes.
- **Public** (no token): `GET /api/health`, `GET /api/measurement-types` (rule data), the `/api/auth/*` sign-in calls except sign-out.
- **Every `/api/elders/{id}/...` route** needs `Authorization: Bearer <accessToken>` **and** an access row for that elder (Owner for now). No or invalid/expired/revoked token: **401** (`WWW-Authenticate: Bearer`). Valid token but no access to that elder: **403**, the same body for an elder that exists and one that does not (no 404 leak).
- Phone numbers are Turkish mobile numbers, accepted as `+90 555 000 00 00`, `0555 000 00 00`, `555 000 00 00` and normalised to E.164 (`+905550000000`). Anything else: 400 on `errors.phone`.

### POST /api/auth/google
Body `{ "idToken": "<Google ID token>" }`. The app gets the token with Google Sign-In using the **WEB** OAuth client id as `serverClientId` (config `Auth:Google:ClientIds`, currently `26892628693-n99cajbggvkbfkb096kol0pv3pqgv2e7.apps.googleusercontent.com`; the Android client id is not an accepted audience). The server checks the RS256 signature against Google's keys (OpenID configuration, cached), issuer `accounts.google.com` or `https://accounts.google.com`, audience, expiry (1 minute skew) and `email_verified=true`. 200: same body as verify-code below. The user is found by Google `sub`; a first sign-in whose verified e-mail equals an existing e-mail-code user's e-mail signs into that user and links the `sub`; an e-mail already linked to a different Google account is refused (401). Errors: 400 `errors.idToken` (missing or over 4096 characters); **401** "Google ile giriş doğrulanamadı." for any invalid token (one answer for every reason); 429 (per client IP, `Auth:VerifyAttemptsPerIpPerHour`); **503** "Google ile giriş henüz yapılandırılmadı." while `Auth:Google:ClientIds` is empty.
### POST /api/auth/email/register
Body `{ "email", "password", "fullName" }`. 200 with the same body as Google sign-in (token pair + `user`); `user.fullName` is stored, so the profile screen only asks for the phone. E-mail trimmed and lower-cased. 400 `errors.email` "Geçerli bir e-posta adresi girin."; `errors.password` "Şifre en az 8 karakter olmalı." (8-128 characters, not only white space, not equal to the e-mail); `errors.fullName` (2-100 characters, no control, format, private-use or lone-surrogate characters). **409** `detail` "Bu e-posta ile zaten bir hesap var. Giriş yapın." when a user with that address exists. 429 with `Retry-After` (20 per IP per hour). The password is hashed with PBKDF2-SHA256 (600000 iterations, 16-byte salt) and never returned or logged. The e-mail of a password account is **not verified**: when a Google sign-in arrives with the same verified address, Google is linked, the password is removed and all sessions of the account are revoked (the Google owner wins).
### POST /api/auth/email/sign-in
Body `{ "email", "password" }`. 200 token pair + `user`. Every failure (unknown address, no password set, wrong password, malformed input) is **401** `detail` "E-posta veya şifre hatalı." after the same amount of hashing work. 10 failures per address per hour (in memory, per process) answer **429** with `Retry-After` even for the right password; plus the per-IP auth limit. **There is no "forgot password"** (no mail sender): "Şifremi unuttum yok; Google ile giriş yapın." The e-mail code endpoints (`/email/request-code`, `/email/verify-code`) are removed (404).
### POST /api/auth/request-code  (development only)
**Phone plus code is development only:** on in Development, or with `Auth:PhoneSignIn:Enabled=true`; otherwise both phone endpoints answer **404**.
Body `{ "phone": "0555 000 00 00" }`. 200 `{ "expiresInSeconds": 300, "resendAfterSeconds": 30 }`. The answer is the same whether or not the number has an account; **the code is never in the response**. No SMS provider yet: in Development (or `Auth:LogCodes=true`) the API writes `Sign-in code for +90...: 123456` to its log; elsewhere the call is 503 and no code is created.
Limits: one code per phone per 30 s (`Auth:ResendCooldownSeconds`), 5 per phone per hour (`Auth:CodesPerPhonePerHour`), 20 per client IP per hour (`Auth:CodeRequestsPerIpPerHour`); all 429 with `Retry-After`. Per phone, the code count and the failure cap below are read from the `sign_in_codes` table, so they survive a restart; the per-IP counters are in memory (per process). Every POST under `/api/auth` also has its own per-IP bucket of **20 requests per minute** (`RateLimiting:AuthPostPermitLimit` per `RateLimiting:WindowSeconds`, defaults 20 and 60), separate from the general 60 per minute POST limit; over it: 429 with `Retry-After`. Ten failed verifies per phone per hour across all its codes (`Auth:FailedVerifiesPerPhonePerHour`) also block new codes and verifying for that phone (429) until the oldest of those codes is an hour old, so asking for a new code does not reset the guesses.
### POST /api/auth/verify-code
Body `{ "phone": "...", "code": "123456" }`. The code is 6 digits, valid 5 minutes, consumed on success, locked after 5 wrong tries (a new request replaces it). 200:
```json
{ "accessToken": "h360_...", "accessExpiresAt": "2026-12-16T10:15:00Z",
  "refreshToken": "h360_...", "refreshExpiresAt": "2027-01-15T10:00:00Z",
  "user": { "id": 7, "fullName": null, "email": null, "phone": "+905550000000", "phoneVerified": true, "profileComplete": false } }
```
`user` (also in the Google and e-mail answers, and refresh) has `id`, `fullName` (null until the profile is saved), `email` (null for phone users), `phone` (the profile phone, else a verified sign-in phone, else null), `phoneVerified` (true only for a sign-in phone; the profile phone is unverified contact data and is never used to sign in), `profileComplete` (name and phone saved). The former `phoneNumber` field is gone.
A first sign-in creates the user. Wrong, expired, locked or missing code: 400 on `errors.code` with a Turkish message ("Kod hatalı.", "Kodun süresi doldu, yeni kod isteyin.", "Çok fazla hatalı deneme. Yeni kod isteyin.".) A phone with no code gets the same "Kod hatalı." as a wrong code. Verify tries are limited to 60 per client IP per hour (429).
### POST /api/auth/refresh
Body `{ "refreshToken": "h360_..." }`. 200 same shape as verify-code, with a **new access and a new refresh token**; the old refresh token stops working. Access token lifetime 15 minutes, refresh token 30 days (restarts on each refresh). Presenting an already-rotated refresh token more than 30 s after the rotation revokes the whole session (copied-token detection); within those 30 s it is only refused with 401 and the session stays (a retry after a lost response, or a parallel refresh: only one of two parallel refreshes succeeds, the other gets 401). A session also ends 120 days after sign-in, however often it is refreshed. Unknown, expired or revoked: 401. Ended sessions and expired codes are deleted after a retention period (30 and 7 days).
### POST /api/auth/sign-out
Needs the bearer token. Revokes that session (both tokens). 204; repeating it with a revoked token is 401.
### GET /api/me
Needs the bearer token. 200 `{ "id": 7, "fullName": "Ayşe Demir", "email": "ayse@example.com", "phone": "+905321234567", "phoneVerified": false, "profileComplete": true, "elders": [ { "id": 1, "fullName": "Ayşe Demir", "role": "Owner" } ] }` (flat; the former `user` wrapper is gone). A new user has an empty list until it creates an elder (`POST /api/elders`).
### PUT /api/me/profile
Needs the bearer token. Body `{ "fullName": "Ayşe Demir", "phone": "0532 123 45 67" }`, both required. Name: spaces collapsed, 2 to 100 characters, no control characters (400 `errors.fullName`). Phone: a Turkish mobile number as for sign-in, normalised to E.164 (400 `errors.phone`; "Telefon numarası gerekli." when empty). 200 the `user` object above with `profileComplete: true` and `phoneVerified: false`.
### Demo data
Production should run with `Demo:Seed=false` once real sign-in works (the founder decides when). Demo mode seeds the user `+905550000000` with Owner access to elder 1. The web PoC in `wwwroot` sends no token and therefore gets 401 from the elder endpoints; the Android app is the client.

## GET /api/elders/{id}
200:
```json
{ "id": 1, "fullName": "Ayşe Demir", "birthDate": "1948-03-12", "age": 78 }
```
`birthDate` and `age` are **omitted** when unknown (an elder created without a birth year); `birthYear` is present when known. With only a birth year, `age` is `currentYear - birthYear`.
401 without a valid token, 403 without access to this elder (see Authentication). 404 if the elder is gone while access exists (ProblemDetails).

## POST /api/elders (P3)
Needs a bearer token only. Body: `{ "displayName": "Hasan Kaya", "birthYear": 1945 }` (`birthYear` optional, 1900..current year). The caller becomes Owner.
- 201 + `Location: /api/elders/{id}` + `{ "id": 5, "displayName": "Hasan Kaya", "birthYear": 1945, "role": "Owner", "consentStatus": "None" }`.
- 400 on `errors.displayName` ("Ad yazılmalıdır.", max 200 chars) or `errors.birthYear`. 401 without a token.
- A new elder has **no consent**: writing measurements returns 409 until consent is recorded (see below).

## GET /api/elders (P3)
Bearer token. 200 - array of only the elders the caller has access to, ordered by id:
`[ { "id": 1, "displayName": "Ayşe Demir", "birthYear": 1948, "role": "Owner", "consentStatus": "Active" } ]`
`consentStatus`: `None` (no consent record), `Active` (active consents together cover both `health-data-processing` and `transfer-abroad`), `Withdrawn` (records exist but do not cover both any more). `birthYear` is `null` when unknown.

## PATCH /api/elders/{id} (P3)
Body `{ "displayName": "Hasan Amca" }`. 200 - same shape as `GET /api/elders/{id}`. 400 on `errors.displayName`; 401/403 as for every elder route.

## GET /api/notices/current (P3)
**Public** (no token, no personal data). 200:
```json
{ "version": "2026-12-taslak-1", "hash": "<sha256 hex of text>", "text": "TASLAK - ... aydınlatma metni ...", "isDraft": true }
```
The text is a **draft pending legal review**. Show it to the elder in full. A consent must send back this `version` and `hash`.

## POST /api/elders/{id}/consents (P3)
Body:
```json
{ "subject": "Elder", "noticeVersion": "2026-12-taslak-1", "noticeHash": "<hash>", "noticeAcknowledged": true,
  "purposes": ["health-data-processing", "transfer-abroad"],
  "representativeName": null, "representativeRelation": null, "attestationConfirmed": null }
```
- `subject`: `Elder` (the elder confirms on the same phone, handover flow) or `LegalRepresentative`. For `LegalRepresentative`, `representativeName` (max 100), `representativeRelation` (max 50) and `attestationConfirmed: true` (the user attests to being the legal representative) are required; they are ignored for `Elder`.
- `purposes`: any of `health-data-processing`, `transfer-abroad`. Writing measurements needs both to be covered by active consents.
- `noticeVersion`/`noticeHash` must equal the current notice and `noticeAcknowledged` must be true, else 400 (`errors.noticeVersion`: re-fetch and re-show the notice).
- 201 + `Location` + `{ "id": 3, "elderId": 5, "subject": "Elder", "representativeName": null*, "representativeRelation": null*, "attestationConfirmed": false, "noticeVersion": "...", "noticeHash": "...", "purposes": ["health-data-processing","transfer-abroad"], "status": "Active", "givenAt": "2026-12-16T09:00:00Z", "givenByUserId": 7 }` (*omitted when null; `withdrawnAt` appears after withdrawal). No IP address is stored.
- 400 validation (keys `subject`, `purposes`, `noticeVersion`, `noticeAcknowledged`, `representativeName`, `representativeRelation`, `attestationConfirmed`). 401/403 as for every elder route.

## GET /api/elders/{id}/consents (P3)
200 - array of all consent records of the elder (any status), newest first, same shape as above.

## POST /api/elders/{id}/consents/{consentId}/withdraw (P3)
No body. 200 - the record with `"status": "Withdrawn"` and `withdrawnAt`. Idempotent (a second call returns the record unchanged). The record is kept; consents are append-only (no edit or delete route). 404 if the consent does not belong to this elder.

## Consent gate on writes (P3)
`POST /api/elders/{id}/measurements` returns **409** ProblemDetails (`title` "Rıza gerekli", `detail` "Önce kişinin açık rızası alınmalı.") when the elder has no active consent covering both purposes, before body validation. Withdrawal applies at once. Reads (`GET .../measurements`) stay allowed to the Owner.

## GET /api/measurement-types
200 — array, in this order:
```json
[
  { "type": "Pulse", "displayName": "Nabız", "unit": "bpm", "decimals": 0,
    "normalMin": 60, "normalMax": 100, "inputMin": 20, "inputMax": 250,
    "hasSecondary": false, "secondary": null },
  { "type": "BloodPressure", "displayName": "Tansiyon", "unit": "mmHg", "decimals": 0,
    "normalMin": 90, "normalMax": 140, "inputMin": 50, "inputMax": 300,
    "hasSecondary": true,
    "secondary": { "label": "Küçük tansiyon", "normalMin": 60, "normalMax": 90, "inputMin": 30, "inputMax": 200 } },
  { "type": "BloodSugar", "displayName": "Kan şekeri", "unit": "mg/dL", "decimals": 0,
    "normalMin": 70, "normalMax": 140, "inputMin": 20, "inputMax": 600,
    "hasSecondary": false, "secondary": null },
  { "type": "Temperature", "displayName": "Ateş", "unit": "°C", "decimals": 1,
    "normalMin": 36.0, "normalMax": 37.5, "inputMin": 30, "inputMax": 45,
    "hasSecondary": false, "secondary": null }
]
```
For BloodPressure, `normalMin/normalMax/inputMin/inputMax` refer to the systolic (büyük) value.

## GET /api/elders/{id}/measurements?type=Pulse&from=...&to=...&limit=100
All query parameters are optional and combine with AND. Newest `measuredAt` first (ties: newest `id` first). 404 if elder missing.
- `type`: omitted = all types. 400 on `errors.type` if invalid.
- `from` (inclusive) and `to` (**exclusive**): ISO 8601 date-time **with an explicit offset**, the same strictness as `measuredAt` (`2026-11-23T09:42:00Z`, `2026-11-23T12:42:00%2B03:00`). Only readings with `from <= measuredAt < to` are returned; either may be given alone. In a URL the `+` of an offset must be percent-encoded as `%2B` (a bare `+` arrives as a space and is rejected). A value without offset, a date-only value or any other format gets 400 on `errors.from` / `errors.to`; `from >= to` gets 400 on `errors.from` ("Başlangıç zamanı bitiş zamanından önce olmalı.").
- `limit`: integer 1-500; returns at most that many of the newest matching readings. **When omitted the server applies 500**, so the list is never unbounded (pentest F6). Outside 1-500 or not an integer: 400 on `errors.limit` ("Sınır 1 ile 500 arasında bir tam sayı olmalı."). A client that needs more than 500 readings pages backwards by passing the oldest returned `measuredAt` as the next `to`.
- Filtering and the limit run in the database query (index on `ElderId, MeasuredAt`).
- The web PoC sends no query parameters, so it receives the newest 500 readings (the demo data has ~14); it keeps working unchanged.
- All invalid parameters are reported together in one 400.
200:
```json
[
  { "id": 12, "elderId": 1, "type": "Pulse", "value": 118, "secondaryValue": null,
    "unit": "bpm", "healthStatus": "Fair", "note": "Merdiven sonrası",
    "measuredAt": "2026-11-23T09:42:00Z", "isOutOfRange": true, "clientId": null }
]
```
`clientId` is the optional client-generated key the reading was saved with (GUID), or `null`.
`healthStatus` ("Good" | "Fair" | "Poor") is **`null`** when the reading was saved without it (optional since D51); readings saved earlier keep their value.
`isOutOfRange` = value outside normal range, or (BloodPressure) secondaryValue outside its normal range.

## POST /api/elders/{id}/measurements
Body:
```json
{ "type": "Pulse", "value": 118, "secondaryValue": null, "healthStatus": "Fair",
  "note": "Merdiven sonrası", "measuredAt": null, "clientId": null }
```
- `healthStatus` is **optional** (D51): omitted, `null` or blank = not given and stored as `null`; a value other than "Good" / "Fair" / "Poor" gets 400 on `errors.healthStatus` ("Geçersiz genel durum."). The responses return `null` when it was not given.
- `clientId` optional GUID (not `00000000-...`), generated by the client once per reading and **reused on every retry** of that reading. Omitted/null = no deduplication (the web PoC sends none).
- `measuredAt` optional → server uses now (UTC). Must be an ISO 8601 date-time **with an explicit offset** (`2026-11-23T09:42:00Z` or `2026-11-23T12:42:00+03:00`); a value without offset (`2026-11-23T09:42:00`), a date-only value or any other format gets 400 on `errors.measuredAt`. Must not be in the future (> now + 5 min) and not before 2000-01-01T00:00:00Z (400 on `errors.measuredAt`, "Ölçüm zamanı 1 Ocak 2000 tarihinden önce olamaz."). Responses always use UTC (`Z`).
- Numbers (`value`, `secondaryValue`) must be JSON numbers; a string such as `"80"` gets a generic 400 (`errors.body`). A number with more than 10 fractional digits, or in exponent notation (`1e2`, `8E+1`), is also rejected (400 `errors.body`) rather than rounded or reinterpreted; each type's own decimal limit (e.g. whole number for Pulse) still gives 400 on `errors.value`.
- `secondaryValue` required for BloodPressure, must be null/absent otherwise.
- Values must be within input range; note max 500 chars. A note must not contain control characters (NUL, other C0/C1 controls, bidi marks, overrides and isolates U+200E, U+200F, U+061C, U+202A-U+202E and U+2066-U+2069, line/paragraph separators U+2028 and U+2029, and the BOM U+FEFF); tab, LF, CR and the zero-width characters U+200B-U+200D are allowed. Otherwise 400 on `errors.note`, "Not geçersiz kontrol karakterleri içeriyor.".
- BloodPressure: `value` (systolic) must be greater than `secondaryValue` (diastolic); otherwise 400 on `secondaryValue`: "Küçük tansiyon, büyük tansiyondan küçük olmalı." This is an input sanity check, not a health interpretation.
- 201 + `Location` header + the created measurement (same shape as list item).
- 400 ValidationProblemDetails, keys are camelCase field names, messages Turkish, e.g.
```json
{ "title": "Doğrulama hatası", "status": 400,
  "errors": { "value": ["Nabız 20 ile 250 bpm arasında olmalı."] } }
```
- 404 if elder missing.
- **413** ProblemDetails (`title` "İstek çok büyük", `status` 413, `detail` "İstek gövdesi izin verilen boyutu aşıyor."; the same body for a chunked request) if the request body is larger than `Limits:MaxApiBodyBytes` (default 65536 bytes) on any `/api/*` request.
- **429** ProblemDetails (`title` "Çok fazla istek", `detail` "Kısa sürede çok fazla kayıt gönderildi. Lütfen biraz bekleyip tekrar deneyin.") plus a `Retry-After` header (seconds) when one client IP sends more than `RateLimiting:PostPermitLimit` (default 60) POSTs per `RateLimiting:WindowSeconds` (default 60). Only POST is limited. Clients should wait for `Retry-After` and retry with the same `clientId`.
- A body that is not valid JSON (or has the wrong JSON types) gets a generic 400 with `errors.body` ("İstek gövdesi okunamadı. Geçerli bir JSON gönderin."), identical in every environment.
- A `clientId` that is not a GUID gets a generic 400 (`errors.body`, request body unreadable); `Guid.Empty` gets 400 on `errors.clientId`.
- `measuredAt` is stored to the whole second (a client-sent value is truncated before validation, storage and replay comparison), so a retry with sub-second precision still counts as the same payload.
- **Idempotency (`clientId`)**: the pair (elder, `clientId`) is unique. If it already exists:
  - same payload (`type`, `value`, `secondaryValue`, `healthStatus` (absent equals absent; given vs absent is a different payload), note after trimming, and `measuredAt` only when the request sent it) -> **201** with the existing measurement and the same `Location`; no new row. A client that lost the response can therefore retry safely.
  - different payload -> **422** ProblemDetails, `title` "Kayıt kimliği çakışması", `detail` "Bu kayıt kimliği farklı bir ölçüm için kullanılmış." The client should treat it as a bug and not retry with the same key.
  - Two concurrent identical POSTs produce one row; the loser gets the same 201 as a replay.
  - If a duplicate is reported but no existing record can be read, the server retries the insert once, then answers **503** ProblemDetails, detail "Kayıt şu anda kaydedilemedi, tekrar deneyin."; the client may retry with the same key.
  - Only a unique violation on the (elder, `clientId`) index is treated as a duplicate; other database errors surface as errors.
  - The concurrent-duplicate path is covered by use-case tests with fakes only, not yet by a PostgreSQL integration test (plan 2.15).
  - Validation (400) runs before the lookup, so an invalid body is never answered from an earlier record.

## GET /api/elders/{id}/measurements/{measurementId}
200: one measurement (same shape as a list item). 404 ProblemDetails if the elder or the measurement is missing, or the measurement belongs to another elder.

## Seed data (development)
Only seeded in Development, or when `Demo:Seed=true` (also in Production with `Database:AllowInMemory=true`); otherwise the in-memory database starts empty and every `/api/elders/1` call is 404.
Elder id 1 "Ayşe Demir", born 1948-03-12, with one seeded (demo) Elder consent so writing works. Plus ~14 sample measurements spread over the last 7 days across all four types, a few out of range, so the history screen is not empty during the demo.

Ranges are PoC placeholders, not medical advice; must be reviewed by a physician before real use.

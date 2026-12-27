// HTTP client and session of the /app/ web client. Behaviour follows Human360.Mobile.Core
// (HumanApiClient, BearerTokenHandler, SessionService); contract: api-contract.md.

export type MeasurementType = "Pulse" | "BloodPressure" | "BloodSugar" | "Temperature";
export type HealthStatus = "Good" | "Fair" | "Poor";

export interface MeasurementTypeInfo {
  type: MeasurementType;
  displayName: string;
  unit: string;
  decimals: number;
  normalMin: number;
  normalMax: number;
  inputMin: number;
  inputMax: number;
  hasSecondary: boolean;
  secondary: { label: string; normalMin: number; normalMax: number; inputMin: number; inputMax: number } | null;
}

export interface Measurement {
  id: number;
  elderId: number;
  type: MeasurementType;
  value: number;
  secondaryValue: number | null;
  unit: string;
  healthStatus: HealthStatus | null;
  note: string | null;
  measuredAt: string;
  isOutOfRange: boolean;
}

export interface NewMeasurement {
  type: MeasurementType;
  value: number;
  secondaryValue: number | null;
  healthStatus: HealthStatus | null;
  note: string | null;
}

export interface User {
  id: number;
  fullName: string | null;
  email: string | null;
  phone: string | null;
  profileComplete: boolean;
}

export interface Elder {
  id: number;
  displayName: string;
  birthYear: number | null;
  role: string;
  consentStatus: "None" | "Active" | "Withdrawn";
}

export interface Notice {
  version: string;
  hash: string;
  text: string;
  isDraft: boolean;
  consentText?: {
    version: string;
    hash: string;
    statement: string;
    representativeStatement: string;
    purposes: { key: string; text: string }[];
  };
}

export interface ConsentRequest {
  subject: "Elder" | "LegalRepresentative";
  noticeVersion: string;
  noticeHash: string;
  noticeAcknowledged: true;
  purposes: string[];
  representativeName: string | null;
  representativeRelation: string | null;
  attestationConfirmed: boolean | null;
  consentTextVersion: string;
  consentTextHash: string;
}

interface AuthTokens { accessToken: string; refreshToken: string; user: User }

export type ErrorKind =
  | "validation" | "unauthorized" | "signIn" | "forbidden" | "notFound" | "consentRequired" | "conflict"
  | "tooLarge" | "rateLimited" | "server" | "unavailable" | "offline";

/** Every failure of a call. `message` is Turkish and can be shown as it is. */
export class ApiError extends Error {
  constructor(readonly kind: ErrorKind, message: string, readonly errors: Readonly<Record<string, string>> = {}) {
    super(message);
  }
}

const TIMEOUT_MS = 20_000;
const STORE_KEY = "h360.session";

// ---- session storage ------------------------------------------------------------------------
// The API takes "Authorization: Bearer" only (no HttpOnly cookie), so script must hold the tokens.
// - Access token (15 min): in memory only.
// - Refresh token: sessionStorage, gone when the app or tab is closed. Only when the person ticks "Bu telefonda oturumum
//   açık kalsın" does it go to localStorage. Either way a script running on this origin could read it; the page's CSP
//   (own scripts only) and text-only rendering are what keep such a script out.
// Nothing else is stored: no name, no reading.

interface Stored { refreshToken: string; elderId: number | null }

let accessToken: string | null = null;
let onSessionEnded: () => void = () => {};

export function setSessionEndedHandler(handler: () => void): void {
  onSessionEnded = handler;
}

function sessionStore(): Storage | null {
  try { return sessionStorage; } catch { return null; } // storage blocked by the browser
}

function localStore(): Storage | null {
  try { return localStorage; } catch { return null; }
}

const stores = (): Storage[] => [sessionStore(), localStore()].filter((s) => s !== null);

function findStored(): { store: Storage; value: Stored } | null {
  for (const store of stores()) {
    try {
      const value = JSON.parse(store.getItem(STORE_KEY) ?? "null") as Stored | null;
      if (value && typeof value.refreshToken === "string") return { store, value };
    } catch { /* unreadable entry: treated as signed out */ }
  }
  return null;
}

function clearStored(): void {
  accessToken = null;
  for (const store of stores()) {
    try { store.removeItem(STORE_KEY); } catch { /* nothing to remove */ }
  }
}

function saveStored(store: Storage | null, value: Stored): void {
  try { store?.setItem(STORE_KEY, JSON.stringify(value)); } catch { /* full or blocked: the session lasts until a reload */ }
}

export const hasStoredSession = (): boolean => findStored() !== null;
export const storedElderId = (): number | null => findStored()?.value.elderId ?? null;

export function rememberElder(elderId: number | null): void {
  const current = findStored();
  if (current) saveStored(current.store, { ...current.value, elderId });
}

// ---- transport ------------------------------------------------------------------------------

async function send(method: string, path: string, body: unknown, token: string | null, timeoutMs = TIMEOUT_MS): Promise<Response> {
  const headers: Record<string, string> = { Accept: "application/json" };
  if (body !== undefined) headers["Content-Type"] = "application/json";
  if (token) headers["Authorization"] = `Bearer ${token}`;
  const abort = new AbortController();
  const timer = setTimeout(() => abort.abort(), timeoutMs);
  try {
    // Relative path: tokens only ever go to the origin that served this page. Redirects are refused.
    const response = await fetch(path, {
      method, headers, signal: abort.signal, cache: "no-store", credentials: "omit", redirect: "error",
      ...(body === undefined ? {} : { body: JSON.stringify(body) }),
    });
    // Read the body inside the timeout too, then hand back a response that can no longer stall.
    const text = await response.text();
    return new Response(response.status === 204 ? null : text, { status: response.status, headers: response.headers });
  } catch {
    throw unreachable();
  } finally {
    clearTimeout(timer);
  }
}

function unreachable(): ApiError {
  return navigator.onLine === false
    ? new ApiError("offline", "İnternet bağlantısı yok. Bağlanınca tekrar deneyin.")
    : new ApiError("unavailable", "Sunucuya ulaşılamıyor. İnternet bağlantınızı kontrol edip tekrar deneyin.");
}

let refreshing: Promise<string | null> | null = null;

/** New access token, or null when the session is over. Parallel callers share one refresh. */
function refresh(usedToken: string | null): Promise<string | null> {
  if (accessToken !== null && accessToken !== usedToken) return Promise.resolve(accessToken);
  refreshing ??= withTabLock(refreshOnce).finally(() => { refreshing = null; });
  return refreshing;
}

/** Two tabs that share a stored session must not spend the same refresh token: the server would revoke the session. */
async function withTabLock<T>(work: () => Promise<T>): Promise<T> {
  if (!("locks" in navigator)) return work();
  return await navigator.locks.request("h360-refresh", work) as T;
}

async function refreshOnce(): Promise<string | null> {
  const current = findStored(); // read inside the lock: another tab may have rotated the token
  if (!current) { endSession(); return null; }
  const response = await send("POST", "/api/auth/refresh", { refreshToken: current.value.refreshToken }, null);
  if (response.status === 401 || response.status === 400) { endSession(); return null; }
  if (!response.ok) throw await toError(response, "other"); // the tokens stay: the person can try again
  const tokens = await readJson<AuthTokens>(response);
  // Signed out while the refresh was under way: do not bring the session back.
  if (!findStored()) return null;
  accessToken = tokens.accessToken;
  saveStored(current.store, { ...current.value, refreshToken: tokens.refreshToken });
  return accessToken;
}

let signingOut = false;

function endSession(): void {
  clearStored();
  if (!signingOut) onSessionEnded();
}

type CallKind = "signIn" | "saveMeasurement" | "other";

async function call<T>(method: string, path: string, body?: unknown, kind: CallKind = "other"): Promise<T> {
  let token = accessToken;
  if (token === null) token = await refresh(null);
  if (token === null) throw unauthorized();
  let response = await send(method, path, body, token);
  if (response.status === 401) {
    const fresh = await refresh(token);
    if (fresh === null) throw unauthorized();
    response = await send(method, path, body, fresh);
    if (response.status === 401) endSession();
  }
  if (!response.ok) throw await toError(response, kind);
  return response.status === 204 ? (undefined as T) : await readJson<T>(response);
}

async function callPublic<T>(method: string, path: string, body?: unknown, kind: CallKind = "other"): Promise<T> {
  const response = await send(method, path, body, null);
  if (!response.ok) throw await toError(response, kind);
  return await readJson<T>(response);
}

async function readJson<T>(response: Response): Promise<T> {
  try {
    return await response.json() as T;
  } catch {
    throw unreachable(); // for example an HTML page from a proxy
  }
}

const unauthorized = (): ApiError => new ApiError("unauthorized", "Oturumunuzun süresi doldu, lütfen tekrar giriş yapın.");

async function toError(response: Response, kind: CallKind): Promise<ApiError> {
  let problem: { title?: string; detail?: string; errors?: Record<string, string[]> } = {};
  try { problem = await response.json() ?? {}; } catch { /* no readable body: the fixed texts below are used */ }
  switch (response.status) {
    case 400: {
      const errors: Record<string, string> = {};
      for (const [key, messages] of Object.entries(problem.errors ?? {})) {
        const last = key.split(".").pop() ?? key;
        errors[last.charAt(0).toLowerCase() + last.slice(1)] = messages.join(" ");
      }
      const text = Object.values(errors).join(" ");
      return new ApiError("validation", text || problem.title || "Girilen bilgiler kabul edilmedi. Kontrol edip tekrar deneyin.", errors);
    }
    case 401:
      return kind === "signIn" ? new ApiError("signIn", problem.detail ?? "Giriş doğrulanamadı.") : unauthorized();
    case 403: return new ApiError("forbidden", "Bu işlem için yetkiniz yok.");
    case 404: return new ApiError("notFound", "Kayıt bulunamadı.");
    case 409:
      if (kind === "saveMeasurement") return new ApiError("consentRequired", "Kaydedilmedi. Önce kişinin açık rızası alınmalı.");
      return new ApiError(kind === "signIn" ? "signIn" : "conflict", problem.detail ?? "Bu işlem şu anki durumla çakışıyor. Sayfayı yenileyip tekrar deneyin.");
    case 413: return new ApiError("tooLarge", "Gönderilen veri çok büyük. Notu kısaltıp tekrar deneyin.");
    case 422: return new ApiError("conflict", "Kaydedilemedi, lütfen tekrar deneyin.");
    case 429: return new ApiError("rateLimited", `Çok fazla istek gönderildi. ${waitText(response.headers.get("Retry-After"))} tekrar deneyin.`);
    case 502: case 503: case 504:
      return new ApiError("unavailable", kind === "saveMeasurement" ? "Sunucu şu anda kaydedemedi, tekrar deneyin." : "Sunucu şu anda yanıt vermiyor. Biraz sonra tekrar deneyin.");
    default:
      return response.status >= 500
        ? new ApiError("server", "Sunucuda bir hata oluştu, tekrar deneyin.")
        : new ApiError("unavailable", "Beklenmeyen bir yanıt alındı. Tekrar deneyin.");
  }
}

function waitText(retryAfter: string | null): string {
  const seconds = Number(retryAfter);
  if (!retryAfter || !Number.isFinite(seconds) || seconds <= 0) return "Biraz sonra";
  return seconds < 90 ? `${Math.ceil(seconds)} saniye sonra` : `Yaklaşık ${Math.ceil(seconds / 60)} dakika sonra`;
}

// ---- calls ----------------------------------------------------------------------------------

function startSession(tokens: AuthTokens, keep: boolean): User {
  clearStored();
  accessToken = tokens.accessToken;
  saveStored(keep ? localStore() : sessionStore(), { refreshToken: tokens.refreshToken, elderId: null });
  return tokens.user;
}

export async function register(fullName: string, email: string, password: string, keep: boolean): Promise<User> {
  return startSession(await callPublic<AuthTokens>("POST", "/api/auth/email/register", { email, password, fullName }, "signIn"), keep);
}

export async function signIn(email: string, password: string, keep: boolean): Promise<User> {
  return startSession(await callPublic<AuthTokens>("POST", "/api/auth/email/sign-in", { email, password }, "signIn"), keep);
}

/** Revokes the session on the server (best effort, 5 s) and always forgets it on this phone. */
export async function signOut(): Promise<void> {
  signingOut = true;
  try {
    // Through call(), so an expired access token is refreshed first and the server session really ends.
    await Promise.race([call("POST", "/api/auth/sign-out"), new Promise((resolve) => setTimeout(resolve, 5_000))]);
  } catch { /* offline or already ended: the local sign-out below still happens */ } finally {
    clearStored();
    signingOut = false;
  }
}

export const getMe = (): Promise<User> => call("GET", "/api/me");
export const saveProfile = (fullName: string, phone: string): Promise<User> => call("PUT", "/api/me/profile", { fullName, phone });
export const getElders = (): Promise<Elder[]> => call("GET", "/api/elders");
export const createElder = (displayName: string, birthYear: number | null): Promise<Elder> => call("POST", "/api/elders", { displayName, birthYear });
export const getNotice = (): Promise<Notice> => callPublic("GET", "/api/notices/current");
export const recordConsent = (elderId: number, request: ConsentRequest): Promise<unknown> => call("POST", `/api/elders/${elderId}/consents`, request);
export const withdrawConsents = (elderId: number): Promise<unknown> => call("POST", `/api/elders/${elderId}/consents/withdraw`);
export const getTypes = (): Promise<MeasurementTypeInfo[]> => callPublic("GET", "/api/measurement-types");

export const HISTORY_LIMIT = 100;
export const getMeasurements = (elderId: number, type: MeasurementType | null): Promise<Measurement[]> =>
  call("GET", `/api/elders/${elderId}/measurements?limit=${HISTORY_LIMIT}${type ? `&type=${type}` : ""}`);

export const addMeasurement = (elderId: number, content: NewMeasurement, clientId: string): Promise<Measurement> =>
  call("POST", `/api/elders/${elderId}/measurements`, { ...content, measuredAt: null, clientId }, "saveMeasurement");

/** Random v4 GUID. crypto.randomUUID is missing on plain-http LAN addresses, getRandomValues is not. */
export function newId(): string {
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = ((b[6] ?? 0) & 0x0f) | 0x40;
  b[8] = ((b[8] ?? 0) & 0x3f) | 0x80;
  const hex = [...b].map((x) => x.toString(16).padStart(2, "0")).join("");
  return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

// HTTP client and session of the /app/ web client. Behaviour follows Human360.Mobile.Core
// (HumanApiClient, BearerTokenHandler, SessionService); contract: api-contract.md.
/** Every failure of a call. `message` is Turkish and can be shown as it is. */
export class ApiError extends Error {
    kind;
    errors;
    constructor(kind, message, errors = {}) {
        super(message);
        this.kind = kind;
        this.errors = errors;
    }
}
const TIMEOUT_MS = 20_000;
const STORE_KEY = "h360.session";
let accessToken = null;
let onSessionEnded = () => { };
export function setSessionEndedHandler(handler) {
    onSessionEnded = handler;
}
function sessionStore() {
    try {
        return sessionStorage;
    }
    catch {
        return null;
    } // storage blocked by the browser
}
function localStore() {
    try {
        return localStorage;
    }
    catch {
        return null;
    }
}
const stores = () => [sessionStore(), localStore()].filter((s) => s !== null);
function findStored() {
    for (const store of stores()) {
        try {
            const value = JSON.parse(store.getItem(STORE_KEY) ?? "null");
            if (value && typeof value.refreshToken === "string")
                return { store, value };
        }
        catch { /* unreadable entry: treated as signed out */ }
    }
    return null;
}
function clearStored() {
    accessToken = null;
    for (const store of stores()) {
        try {
            store.removeItem(STORE_KEY);
        }
        catch { /* nothing to remove */ }
    }
}
function saveStored(store, value) {
    try {
        store?.setItem(STORE_KEY, JSON.stringify(value));
    }
    catch { /* full or blocked: the session lasts until a reload */ }
}
export const hasStoredSession = () => findStored() !== null;
export const storedElderId = () => findStored()?.value.elderId ?? null;
export function rememberElder(elderId) {
    const current = findStored();
    if (current)
        saveStored(current.store, { ...current.value, elderId });
}
// ---- transport ------------------------------------------------------------------------------
async function send(method, path, body, token, timeoutMs = TIMEOUT_MS) {
    const headers = { Accept: "application/json" };
    if (body !== undefined)
        headers["Content-Type"] = "application/json";
    if (token)
        headers["Authorization"] = `Bearer ${token}`;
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
    }
    catch {
        throw unreachable();
    }
    finally {
        clearTimeout(timer);
    }
}
function unreachable() {
    return navigator.onLine === false
        ? new ApiError("offline", "İnternet bağlantısı yok. Bağlanınca tekrar deneyin.")
        : new ApiError("unavailable", "Sunucuya ulaşılamıyor. İnternet bağlantınızı kontrol edip tekrar deneyin.");
}
let refreshing = null;
/** New access token, or null when the session is over. Parallel callers share one refresh. */
function refresh(usedToken) {
    if (accessToken !== null && accessToken !== usedToken)
        return Promise.resolve(accessToken);
    refreshing ??= withTabLock(refreshOnce).finally(() => { refreshing = null; });
    return refreshing;
}
/** Two tabs that share a stored session must not spend the same refresh token: the server would revoke the session. */
async function withTabLock(work) {
    if (!("locks" in navigator))
        return work();
    return await navigator.locks.request("h360-refresh", work);
}
async function refreshOnce() {
    const current = findStored(); // read inside the lock: another tab may have rotated the token
    if (!current) {
        endSession();
        return null;
    }
    const response = await send("POST", "/api/auth/refresh", { refreshToken: current.value.refreshToken }, null);
    if (response.status === 401 || response.status === 400) {
        endSession();
        return null;
    }
    if (!response.ok)
        throw await toError(response, "other"); // the tokens stay: the person can try again
    const tokens = await readJson(response);
    // Signed out while the refresh was under way: do not bring the session back.
    if (!findStored())
        return null;
    accessToken = tokens.accessToken;
    saveStored(current.store, { ...current.value, refreshToken: tokens.refreshToken });
    return accessToken;
}
let signingOut = false;
function endSession() {
    clearStored();
    if (!signingOut)
        onSessionEnded();
}
async function call(method, path, body, kind = "other") {
    let token = accessToken;
    if (token === null)
        token = await refresh(null);
    if (token === null)
        throw unauthorized();
    let response = await send(method, path, body, token);
    if (response.status === 401) {
        const fresh = await refresh(token);
        if (fresh === null)
            throw unauthorized();
        response = await send(method, path, body, fresh);
        if (response.status === 401)
            endSession();
    }
    if (!response.ok)
        throw await toError(response, kind);
    return response.status === 204 ? undefined : await readJson(response);
}
async function callPublic(method, path, body, kind = "other") {
    const response = await send(method, path, body, null);
    if (!response.ok)
        throw await toError(response, kind);
    return await readJson(response);
}
async function readJson(response) {
    try {
        return await response.json();
    }
    catch {
        throw unreachable(); // for example an HTML page from a proxy
    }
}
const unauthorized = () => new ApiError("unauthorized", "Oturumunuzun süresi doldu, lütfen tekrar giriş yapın.");
async function toError(response, kind) {
    let problem = {};
    try {
        problem = await response.json() ?? {};
    }
    catch { /* no readable body: the fixed texts below are used */ }
    switch (response.status) {
        case 400: {
            const errors = {};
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
            if (kind === "saveMeasurement")
                return new ApiError("consentRequired", "Kaydedilmedi. Önce kişinin açık rızası alınmalı.");
            return new ApiError(kind === "signIn" ? "signIn" : "conflict", problem.detail ?? "Bu işlem şu anki durumla çakışıyor. Sayfayı yenileyip tekrar deneyin.");
        case 413: return new ApiError("tooLarge", "Gönderilen veri çok büyük. Notu kısaltıp tekrar deneyin.");
        case 422: return new ApiError("conflict", "Kaydedilemedi, lütfen tekrar deneyin.");
        case 429: return new ApiError("rateLimited", `Çok fazla istek gönderildi. ${waitText(response.headers.get("Retry-After"))} tekrar deneyin.`);
        case 502:
        case 503:
        case 504:
            return new ApiError("unavailable", kind === "saveMeasurement" ? "Sunucu şu anda kaydedemedi, tekrar deneyin." : "Sunucu şu anda yanıt vermiyor. Biraz sonra tekrar deneyin.");
        default:
            return response.status >= 500
                ? new ApiError("server", "Sunucuda bir hata oluştu, tekrar deneyin.")
                : new ApiError("unavailable", "Beklenmeyen bir yanıt alındı. Tekrar deneyin.");
    }
}
function waitText(retryAfter) {
    const seconds = Number(retryAfter);
    if (!retryAfter || !Number.isFinite(seconds) || seconds <= 0)
        return "Biraz sonra";
    return seconds < 90 ? `${Math.ceil(seconds)} saniye sonra` : `Yaklaşık ${Math.ceil(seconds / 60)} dakika sonra`;
}
// ---- calls ----------------------------------------------------------------------------------
function startSession(tokens, keep) {
    clearStored();
    accessToken = tokens.accessToken;
    saveStored(keep ? localStore() : sessionStore(), { refreshToken: tokens.refreshToken, elderId: null });
    return tokens.user;
}
export async function register(fullName, email, password, keep) {
    return startSession(await callPublic("POST", "/api/auth/email/register", { email, password, fullName }, "signIn"), keep);
}
export async function signIn(email, password, keep) {
    return startSession(await callPublic("POST", "/api/auth/email/sign-in", { email, password }, "signIn"), keep);
}
/** Revokes the session on the server (best effort, 5 s) and always forgets it on this phone. */
export async function signOut() {
    signingOut = true;
    try {
        // Through call(), so an expired access token is refreshed first and the server session really ends.
        await Promise.race([call("POST", "/api/auth/sign-out"), new Promise((resolve) => setTimeout(resolve, 5_000))]);
    }
    catch { /* offline or already ended: the local sign-out below still happens */ }
    finally {
        clearStored();
        signingOut = false;
    }
}
export const getMe = () => call("GET", "/api/me");
export const saveProfile = (fullName, phone) => call("PUT", "/api/me/profile", { fullName, phone });
export const getElders = () => call("GET", "/api/elders");
export const createElder = (displayName, birthYear) => call("POST", "/api/elders", { displayName, birthYear });
export const getNotice = () => callPublic("GET", "/api/notices/current");
export const recordConsent = (elderId, request) => call("POST", `/api/elders/${elderId}/consents`, request);
export const withdrawConsents = (elderId) => call("POST", `/api/elders/${elderId}/consents/withdraw`);
export const getTypes = () => callPublic("GET", "/api/measurement-types");
export const HISTORY_LIMIT = 100;
export const getMeasurements = (elderId, type) => call("GET", `/api/elders/${elderId}/measurements?limit=${HISTORY_LIMIT}${type ? `&type=${type}` : ""}`);
export const addMeasurement = (elderId, content, clientId) => call("POST", `/api/elders/${elderId}/measurements`, { ...content, measuredAt: null, clientId }, "saveMeasurement");
/** Random v4 GUID. crypto.randomUUID is missing on plain-http LAN addresses, getRandomValues is not. */
export function newId() {
    const b = crypto.getRandomValues(new Uint8Array(16));
    b[6] = ((b[6] ?? 0) & 0x0f) | 0x40;
    b[8] = ((b[8] ?? 0) & 0x3f) | 0x80;
    const hex = [...b].map((x) => x.toString(16).padStart(2, "0")).join("");
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
}

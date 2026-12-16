// HTTP client for the 360human API. Shapes follow api-contract.md exactly.
export class ApiError extends Error {
    status;
    fieldErrors;
    constructor(message, status, fieldErrors = {}) {
        super(message);
        this.status = status;
        this.fieldErrors = fieldErrors;
        this.name = "ApiError";
    }
}
const JSON_HEADERS = { Accept: "application/json" };
export const SIGN_IN_REQUIRED_MESSAGE = "Web demosu artık giriş gerektiriyor; Android uygulamasını kullanın.";
async function readProblem(res) {
    // The API now needs a signed-in user and this page has no sign-in: say so instead of a generic failure.
    if (res.status === 401)
        return new ApiError(SIGN_IN_REQUIRED_MESSAGE, 401);
    let title = `İstek başarısız (${res.status}).`;
    const fieldErrors = {};
    try {
        const body = await res.json();
        if (body && typeof body === "object") {
            const pd = body;
            if (typeof pd.detail === "string" && pd.detail)
                title = pd.detail;
            else if (typeof pd.title === "string" && pd.title)
                title = pd.title;
            if (pd.errors && typeof pd.errors === "object") {
                for (const [rawKey, msgs] of Object.entries(pd.errors)) {
                    const key = normaliseKey(rawKey);
                    const list = Array.isArray(msgs) ? msgs.filter((m) => typeof m === "string") : [];
                    if (list.length)
                        fieldErrors[key] = [...(fieldErrors[key] ?? []), ...list];
                }
            }
        }
    }
    catch {
        // Body was not JSON; keep the generic message.
    }
    return new ApiError(title, res.status, fieldErrors);
}
/** "$.Value", "Value", "request.value" -> "value" */
function normaliseKey(raw) {
    const last = raw.replace(/^\$\.?/, "").split(".").pop() ?? raw;
    return last ? last.charAt(0).toLowerCase() + last.slice(1) : raw;
}
async function getJson(url, signal) {
    const init = { headers: JSON_HEADERS };
    if (signal)
        init.signal = signal;
    const res = await fetch(url, init);
    if (!res.ok)
        throw await readProblem(res);
    return (await res.json());
}
export const api = {
    elder(id) {
        return getJson(`/api/elders/${id}`);
    },
    measurementTypes() {
        return getJson("/api/measurement-types");
    },
    measurements(elderId, type, signal) {
        const q = type ? `?type=${encodeURIComponent(type)}` : "";
        return getJson(`/api/elders/${elderId}/measurements${q}`, signal);
    },
    async addMeasurement(elderId, body) {
        const res = await fetch(`/api/elders/${elderId}/measurements`, {
            method: "POST",
            headers: { ...JSON_HEADERS, "Content-Type": "application/json" },
            body: JSON.stringify(body),
        });
        if (!res.ok)
            throw await readProblem(res);
        return (await res.json());
    },
    /** Returns null when the endpoint does not exist or is unreachable. */
    async health() {
        try {
            const res = await fetch("/api/health", { headers: JSON_HEADERS });
            if (!res.ok)
                return null;
            return (await res.json());
        }
        catch {
            return null;
        }
    },
};

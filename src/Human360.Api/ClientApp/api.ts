// HTTP client for the 360human API. Shapes follow api-contract.md exactly.

export type MeasurementTypeKey = "Pulse" | "BloodPressure" | "BloodSugar" | "Temperature";
export type HealthStatus = "Good" | "Fair" | "Poor";

export interface Elder {
  id: number;
  fullName: string;
  birthDate: string;
  age: number;
}

export interface SecondaryRange {
  label: string;
  normalMin: number;
  normalMax: number;
  inputMin: number;
  inputMax: number;
}

export interface MeasurementTypeInfo {
  type: MeasurementTypeKey;
  displayName: string;
  unit: string;
  decimals: number;
  normalMin: number;
  normalMax: number;
  inputMin: number;
  inputMax: number;
  hasSecondary: boolean;
  secondary: SecondaryRange | null;
}

export interface Measurement {
  id: number;
  elderId: number;
  type: MeasurementTypeKey;
  value: number;
  secondaryValue: number | null;
  unit: string;
  healthStatus: HealthStatus | null;
  note: string | null;
  measuredAt: string;
  isOutOfRange: boolean;
}

export interface NewMeasurement {
  type: MeasurementTypeKey;
  value: number;
  secondaryValue: number | null;
  healthStatus: HealthStatus | null;
  note: string | null;
  measuredAt: string | null;
}

export interface Health {
  status?: string;
  database?: string;
}

/** Field errors from ValidationProblemDetails, keys normalised to camelCase. */
export type FieldErrors = Record<string, string[]>;

export class ApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly fieldErrors: FieldErrors = {},
  ) {
    super(message);
    this.name = "ApiError";
  }
}

const JSON_HEADERS = { Accept: "application/json" };

export const SIGN_IN_REQUIRED_MESSAGE = "Web demosu artık giriş gerektiriyor; Android uygulamasını kullanın.";

async function readProblem(res: Response): Promise<ApiError> {
  // The API now needs a signed-in user and this page has no sign-in: say so instead of a generic failure.
  if (res.status === 401) return new ApiError(SIGN_IN_REQUIRED_MESSAGE, 401);
  let title = `İstek başarısız (${res.status}).`;
  const fieldErrors: FieldErrors = {};
  try {
    const body: unknown = await res.json();
    if (body && typeof body === "object") {
      const pd = body as { title?: unknown; detail?: unknown; errors?: unknown };
      if (typeof pd.detail === "string" && pd.detail) title = pd.detail;
      else if (typeof pd.title === "string" && pd.title) title = pd.title;
      if (pd.errors && typeof pd.errors === "object") {
        for (const [rawKey, msgs] of Object.entries(pd.errors as Record<string, unknown>)) {
          const key = normaliseKey(rawKey);
          const list = Array.isArray(msgs) ? msgs.filter((m): m is string => typeof m === "string") : [];
          if (list.length) fieldErrors[key] = [...(fieldErrors[key] ?? []), ...list];
        }
      }
    }
  } catch {
    // Body was not JSON; keep the generic message.
  }
  return new ApiError(title, res.status, fieldErrors);
}

/** "$.Value", "Value", "request.value" -> "value" */
function normaliseKey(raw: string): string {
  const last = raw.replace(/^\$\.?/, "").split(".").pop() ?? raw;
  return last ? last.charAt(0).toLowerCase() + last.slice(1) : raw;
}

async function getJson<T>(url: string, signal?: AbortSignal): Promise<T> {
  const init: RequestInit = { headers: JSON_HEADERS };
  if (signal) init.signal = signal;
  const res = await fetch(url, init);
  if (!res.ok) throw await readProblem(res);
  return (await res.json()) as T;
}

export const api = {
  elder(id: number): Promise<Elder> {
    return getJson<Elder>(`/api/elders/${id}`);
  },

  measurementTypes(): Promise<MeasurementTypeInfo[]> {
    return getJson<MeasurementTypeInfo[]>("/api/measurement-types");
  },

  measurements(elderId: number, type: MeasurementTypeKey | null, signal?: AbortSignal): Promise<Measurement[]> {
    const q = type ? `?type=${encodeURIComponent(type)}` : "";
    return getJson<Measurement[]>(`/api/elders/${elderId}/measurements${q}`, signal);
  },

  async addMeasurement(elderId: number, body: NewMeasurement): Promise<Measurement> {
    const res = await fetch(`/api/elders/${elderId}/measurements`, {
      method: "POST",
      headers: { ...JSON_HEADERS, "Content-Type": "application/json" },
      body: JSON.stringify(body),
    });
    if (!res.ok) throw await readProblem(res);
    return (await res.json()) as Measurement;
  },

  /** Returns null when the endpoint does not exist or is unreachable. */
  async health(): Promise<Health | null> {
    try {
      const res = await fetch("/api/health", { headers: JSON_HEADERS });
      if (!res.ok) return null;
      return (await res.json()) as Health;
    } catch {
      return null;
    }
  },
};

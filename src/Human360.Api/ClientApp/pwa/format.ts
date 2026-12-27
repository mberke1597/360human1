// Turkish text, number parsing and range checks. Same rules and wording as Human360.Mobile.Core
// (TurkishFormat, NumberParser, RangeCheck, TurkishPhone).
import type { HealthStatus, Measurement, MeasurementTypeInfo } from "./api.js";

export const NOT_A_DIAGNOSIS = "Bu uygulama tanı koymaz.";

const MONTHS = ["Oca", "Şub", "Mar", "Nis", "May", "Haz", "Tem", "Ağu", "Eyl", "Eki", "Kas", "Ara"];

export type NumberProblem = "empty" | "notNumber" | "notInteger" | "tooManyDecimals";
export type Parsed = { ok: true; value: number } | { ok: false; problem: NumberProblem };

/** Accepts "36,8" and "36.8" alike. Only the ends are trimmed: "1 18" stays invalid. */
export function parseNumber(text: string, decimals: number): Parsed {
  const cleaned = text.trim();
  if (cleaned === "") return { ok: false, problem: "empty" };
  if (!/^[0-9]+([.,][0-9]+)?$/.test(cleaned)) return { ok: false, problem: "notNumber" };
  const fraction = cleaned.split(/[.,]/)[1] ?? "";
  if (/[^0]/.test(fraction.slice(decimals))) return { ok: false, problem: decimals === 0 ? "notInteger" : "tooManyDecimals" };
  return { ok: true, value: Number(cleaned.replace(",", ".")) };
}

export function problemText(problem: NumberProblem, label: string, decimals: number): string {
  switch (problem) {
    case "empty": return `${label} değerini girin.`;
    case "notNumber": return "Yalnızca sayı girin (ör. 37,5).";
    case "notInteger": return `${label} tam sayı olmalı.`;
    case "tooManyDecimals": return `En fazla ${decimals} ondalık basamak girin.`;
  }
}

export function num(value: number, decimals: number): string {
  return value.toFixed(decimals).replace(".", ",");
}

const limit = (value: number, decimals: number): string => num(value, Number.isInteger(value) ? 0 : decimals);

/** "60–100 bpm". A word joiner and a no-break space keep it on one line. */
export function rangeText(min: number, max: number, decimals: number, unit: string): string {
  return `${num(min, decimals)}–\u2060${num(max, decimals)}\u00A0${unit}`;
}

export function inputRangeText(label: string, min: number, max: number, decimals: number, unit: string): string {
  return `${label} ${limit(min, decimals)} ile ${limit(max, decimals)} ${unit} arasında olmalı.`;
}

export type Direction = "low" | "high" | null;

/** Position against the range only; it says nothing about health. The limits themselves are inside the range. */
export function direction(value: number, min: number, max: number): Direction {
  return value < min ? "low" : value > max ? "high" : null;
}

export const primaryLabel = (info: MeasurementTypeInfo): string => (info.secondary ? "Büyük tansiyon" : info.displayName);

/** Live warning lines for the values typed so far; empty when nothing is outside its range. */
export function liveWarnings(info: MeasurementTypeInfo, value: Parsed, secondary: Parsed | null): string[] {
  const lines: string[] = [];
  const add = (label: string, parsed: Parsed, min: number, max: number): void => {
    const d = parsed.ok ? direction(parsed.value, min, max) : null;
    if (d) lines.push(`${d === "high" ? "▲" : "▼"} ${label} normal aralığın ${d === "high" ? "üstünde" : "altında"} (${rangeText(min, max, info.decimals, info.unit)}).`);
  };
  add(primaryLabel(info), value, info.normalMin, info.normalMax);
  if (info.secondary && secondary) add(info.secondary.label, secondary, info.secondary.normalMin, info.secondary.normalMax);
  return lines;
}

/** "▲ Yüksek", "Büyük ▲ Yüksek, Küçük ▼ Düşük"; null in range. The server's flag decides whether there is a flag at all. */
export function flagText(info: MeasurementTypeInfo | undefined, m: Measurement): string | null {
  if (!m.isOutOfRange) return null;
  if (!info) return "Aralık dışı";
  const word = (d: Direction): string => (d === "high" ? "▲ Yüksek" : "▼ Düşük");
  const first = direction(m.value, info.normalMin, info.normalMax);
  if (!info.secondary) return first ? word(first) : "Aralık dışı";
  const second = m.secondaryValue === null ? null : direction(m.secondaryValue, info.secondary.normalMin, info.secondary.normalMax);
  const parts = [first && `Büyük ${word(first)}`, second && `Küçük ${word(second)}`].filter(Boolean);
  return parts.length > 0 ? parts.join(", ") : "Aralık dışı";
}

export function valueText(m: Measurement, info: MeasurementTypeInfo | undefined): string {
  const decimals = info?.decimals ?? (Number.isInteger(m.value) ? 0 : 1);
  return m.secondaryValue === null ? num(m.value, decimals) : `${num(m.value, decimals)}/${num(m.secondaryValue, decimals)}`;
}

export function healthLabel(status: HealthStatus | null): string {
  switch (status) {
    case "Good": return "İyi";
    case "Fair": return "Orta";
    case "Poor": return "Kötü";
    default: return "belirtilmedi";
  }
}

/** "Bugün 09:42", "Dün 18:10", "21 Kas 08:05", "3 Ara 2025 08:05" in the phone's time zone. */
export function when(iso: string, now = new Date()): string {
  const d = new Date(iso);
  const time = `${String(d.getHours()).padStart(2, "0")}:${String(d.getMinutes()).padStart(2, "0")}`;
  const day = (x: Date): number => Date.UTC(x.getFullYear(), x.getMonth(), x.getDate()) / 86_400_000;
  const diff = day(now) - day(d);
  if (diff === 0) return `Bugün ${time}`;
  if (diff === 1) return `Dün ${time}`;
  const date = `${d.getDate()} ${MONTHS[d.getMonth()] ?? ""}`;
  return d.getFullYear() === now.getFullYear() ? `${date} ${time}` : `${date} ${d.getFullYear()} ${time}`;
}

/** Dative of the last word: "Hasan Kaya" -> "Kaya'ya", "Mehmet" -> "Mehmet'e". Used in "Telefonu … verin". */
export function dative(name: string): string {
  const word = name.trim().split(/\s+/).pop() ?? "";
  if (word === "") return "";
  const letters = [...word];
  const isBack = (c: string): boolean => "aıouAIOU".includes(c);
  const isFront = (c: string): boolean => "eiöüEİÖÜ".includes(c);
  const lastVowel = [...letters].reverse().find((c) => isBack(c) || isFront(c));
  const last = letters[letters.length - 1] ?? "";
  return `${word}'${isBack(last) || isFront(last) ? "y" : ""}${lastVowel !== undefined && isFront(lastVowel) ? "e" : "a"}`;
}

/** "+905321234567", or null when it is not a Turkish mobile number. */
export function normalizePhone(input: string): string | null {
  let digits = input.replace(/[^0-9]/g, "");
  if (digits.length === 12 && digits.startsWith("90")) digits = digits.slice(2);
  else if (digits.length === 11 && digits.startsWith("0")) digits = digits.slice(1);
  return /^5[0-9]{9}$/.test(digits) ? `+90${digits}` : null;
}

export function looksLikeEmail(value: string): boolean {
  return value.length <= 254 && /^[^\s@]+@[^\s@.][^\s@]*\.[^\s@]*[^\s@.]$/.test(value);
}

export const collapse = (text: string): string => text.trim().split(/\s+/).join(" ");

// Turkish formatting helpers for numbers, ranges and times.

import type { HealthStatus, Measurement, MeasurementTypeInfo } from "./api.js";

const MONTHS = ["Oca", "Şub", "Mar", "Nis", "May", "Haz", "Tem", "Ağu", "Eyl", "Eki", "Kas", "Ara"];

export const HEALTH_LABEL: Record<HealthStatus, string> = {
  Good: "İyi",
  Fair: "Orta",
  Poor: "Kötü",
};

/** 37.5 -> "37,5" (Turkish decimal comma). */
export function formatNumber(value: number, decimals: number): string {
  return value.toFixed(decimals).replace(".", ",");
}

/** "60–100 bpm", "36,0–37,5 °C" */
export function formatRange(min: number, max: number, decimals: number, unit: string): string {
  return `${formatNumber(min, decimals)}–${formatNumber(max, decimals)} ${unit}`;
}

/** Value text for a measurement: "138/92" for blood pressure, "37,8" for temperature. */
export function formatValue(m: Measurement, info: MeasurementTypeInfo | undefined): string {
  const decimals = info?.decimals ?? (Number.isInteger(m.value) ? 0 : 1);
  const main = formatNumber(m.value, decimals);
  if (m.secondaryValue !== null && m.secondaryValue !== undefined) {
    return `${main}/${formatNumber(m.secondaryValue, decimals)}`;
  }
  return main;
}

function pad(n: number): string {
  return n.toString().padStart(2, "0");
}

function startOfDay(d: Date): number {
  return new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
}

/** "Bugün 09:42", "Dün 18:10", "21 Kas 08:05", "3 Ara 2025 08:05" — in the viewer's local time. */
export function formatWhen(iso: string, now: Date = new Date()): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  const time = `${pad(d.getHours())}:${pad(d.getMinutes())}`;
  const dayDiff = Math.round((startOfDay(now) - startOfDay(d)) / 86_400_000);
  if (dayDiff === 0) return `Bugün ${time}`;
  if (dayDiff === 1) return `Dün ${time}`;
  const date = `${d.getDate()} ${MONTHS[d.getMonth()]}`;
  return d.getFullYear() === now.getFullYear() ? `${date} ${time}` : `${date} ${d.getFullYear()} ${time}`;
}

/** Full, unambiguous timestamp for the title / datetime tooltip. */
export function formatFull(iso: string): string {
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return `${d.getDate()} ${MONTHS[d.getMonth()]} ${d.getFullYear()} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

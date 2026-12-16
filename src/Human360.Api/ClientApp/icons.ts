// Monoline inline SVG icons (1.7px stroke, currentColor). Decorative: aria-hidden.

import type { MeasurementTypeKey } from "./api.js";

const svg = (body: string, size = 24): string =>
  `<svg class="icon" width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" ` +
  `stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">${body}</svg>`;

export const ICONS = {
  Pulse: svg('<path d="M3 12h4l2-5 4 10 2-5h6"/>'),
  BloodPressure: svg(
    '<path d="M4.5 17a8 8 0 1 1 15 0"/><path d="M12 13l3.5-4"/><circle cx="12" cy="13" r="1.2"/><path d="M4 20h16"/>',
  ),
  BloodSugar: svg('<path d="M12 3.5c3.2 4 5.5 7.2 5.5 10a5.5 5.5 0 0 1-11 0c0-2.8 2.3-6 5.5-10z"/><path d="M9.5 14.5a2.5 2.5 0 0 0 2.5 2.5"/>'),
  Temperature: svg(
    '<path d="M10 14.5V5a2 2 0 0 1 4 0v9.5a4 4 0 1 1-4 0z"/><path d="M12 9v7"/><path d="M17 6h2M17 10h2"/>',
  ),
  flag: svg('<path d="M5 21V4"/><path d="M5 4h11l-2 4 2 4H5"/>'),
  check: svg('<path d="M5 12.5l4.5 4.5L19 7.5"/>'),
  alert: svg('<circle cx="12" cy="12" r="9"/><path d="M12 7.5v5.5"/><path d="M12 16.5v.01"/>'),
  refresh: svg('<path d="M20 11a8 8 0 1 0-2.3 5.7"/><path d="M20 5v6h-6"/>'),
  database: svg('<ellipse cx="12" cy="6" rx="7" ry="2.8"/><path d="M5 6v12c0 1.5 3.1 2.8 7 2.8s7-1.3 7-2.8V6"/><path d="M5 12c0 1.5 3.1 2.8 7 2.8s7-1.3 7-2.8"/>'),
  person: svg('<circle cx="12" cy="8" r="3.6"/><path d="M5 20c.8-3.6 3.6-5.6 7-5.6s6.2 2 7 5.6"/>'),
  note: svg('<path d="M5 5h14v10l-4 4H5z"/><path d="M15 19v-4h4"/><path d="M8.5 9h7M8.5 12h4.5"/>'),
  info: svg('<circle cx="12" cy="12" r="9"/><path d="M12 11v5.5"/><path d="M12 7.5v.01"/>'),
  empty: svg('<rect x="4" y="4" width="16" height="16" rx="1.5"/><path d="M4 14h4.5l1.5 2h4l1.5-2H20"/>', 32),
} as const;

export function typeIcon(type: MeasurementTypeKey): string {
  return ICONS[type];
}

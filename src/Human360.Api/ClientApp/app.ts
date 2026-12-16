// 360human PoC frontend entry point. No framework: plain DOM + fetch.

import {
  api,
  ApiError,
  type Elder,
  type FieldErrors,
  type HealthStatus,
  type Measurement,
  type MeasurementTypeInfo,
  type MeasurementTypeKey,
} from "./api.js";
import { formatFull, formatNumber, formatRange, formatValue, formatWhen, HEALTH_LABEL } from "./format.js";
import { ICONS, typeIcon } from "./icons.js";

const ELDER_ID = 1;
const NOTE_MAX = 500;

// ---------------------------------------------------------------- DOM helpers

function $<T extends HTMLElement = HTMLElement>(id: string): T {
  const el = document.getElementById(id);
  if (!el) throw new Error(`#${id} bulunamadı`);
  return el as T;
}

function esc(text: string): string {
  return text
    .replace(/&/g, "&amp;")
    .replace(/</g, "&lt;")
    .replace(/>/g, "&gt;")
    .replace(/"/g, "&quot;")
    .replace(/'/g, "&#39;");
}

const reducedMotion = (): boolean => window.matchMedia("(prefers-reduced-motion: reduce)").matches;

// ---------------------------------------------------------------- state

interface State {
  types: MeasurementTypeInfo[];
  selected: MeasurementTypeKey | null;
  filter: MeasurementTypeKey | null;
  saving: boolean;
  highlightId: number | null;
  historyAbort: AbortController | null;
}

const state: State = {
  types: [],
  selected: null,
  filter: null,
  saving: false,
  highlightId: null,
  historyAbort: null,
};

const typeInfo = (key: MeasurementTypeKey | null): MeasurementTypeInfo | undefined =>
  state.types.find((t) => t.type === key);

// ---------------------------------------------------------------- elements

const el = {
  elderName: $("elder-name"),
  elderAge: $("elder-age"),
  elderAvatar: $("elder-avatar"),
  dbBadge: $("db-badge"),
  form: $<HTMLFormElement>("measure-form"),
  typeOptions: $("type-options"),
  typeError: $("type-error"),
  values: $("values"),
  valueLabel: $("value-label"),
  valueInput: $<HTMLInputElement>("value-input"),
  valueUnit: $("value-unit"),
  valueHint: $("value-hint"),
  valueError: $("value-error"),
  secondaryField: $("secondary-field"),
  secondaryLabel: $("secondary-label"),
  secondaryInput: $<HTMLInputElement>("secondary-input"),
  secondaryUnit: $("secondary-unit"),
  secondaryHint: $("secondary-hint"),
  secondaryError: $("secondary-error"),
  preview: $("preview"),
  previewValue: $("preview-value"),
  previewUnit: $("preview-unit"),
  previewStatus: $("preview-status"),
  healthError: $("healthStatus-error"),
  note: $<HTMLTextAreaElement>("note-input"),
  noteCounter: $("note-counter"),
  noteError: $("note-error"),
  formError: $("form-error"),
  submit: $<HTMLButtonElement>("submit-btn"),
  chips: $("filter-chips"),
  history: $("history"),
  historyCount: $("history-count"),
  toastRegion: $("toast-region"),
};

/** Server/client field key -> [error element, input to mark invalid]. */
const FIELD_TARGETS: Record<string, [HTMLElement, HTMLElement | null]> = {
  type: [el.typeError, null],
  value: [el.valueError, el.valueInput],
  secondaryValue: [el.secondaryError, el.secondaryInput],
  healthStatus: [el.healthError, null],
  note: [el.noteError, el.note],
};

// ---------------------------------------------------------------- header

async function loadHeader(): Promise<void> {
  api.health().then((h) => {
    if (!h || !h.database) return;
    const isMemory = h.database.toLowerCase() === "inmemory";
    el.dbBadge.innerHTML = `${ICONS.database}<span>${esc(isMemory ? "Demo verisi" : h.database)}</span>`;
    el.dbBadge.title = isMemory ? "Bellek içi demo verisi; uygulama kapanınca sıfırlanır" : `Veritabanı: ${h.database}`;
    el.dbBadge.dataset["mode"] = isMemory ? "memory" : "db";
    el.dbBadge.hidden = false;
  });

  try {
    const elder: Elder = await api.elder(ELDER_ID);
    el.elderName.textContent = elder.fullName;
    el.elderAvatar.textContent = elder.fullName
      .split(/\s+/)
      .filter(Boolean)
      .map((w) => w.charAt(0).toLocaleUpperCase("tr"))
      .slice(0, 2)
      .join("");
    el.elderAge.textContent = `${elder.age} yaş`;
    el.elderAge.hidden = false;
  } catch (err) {
    el.elderName.textContent = err instanceof ApiError && err.status === 401 ? "Giriş gerekli" : "Profil yüklenemedi";
    el.elderAvatar.hidden = true;
  }
}

// ---------------------------------------------------------------- form: type selection

function renderTypeOptions(): void {
  el.typeOptions.innerHTML = state.types
    .map(
      (t) => `
      <label class="seg seg--type">
        <input type="radio" name="type" value="${t.type}" ${t.type === state.selected ? "checked" : ""}>
        <span>${typeIcon(t.type)}<span class="seg__text">${esc(t.displayName)}</span></span>
      </label>`,
    )
    .join("");
}

function applySelectedType(): void {
  const info = typeInfo(state.selected);
  if (!info) return;
  const isBp = info.hasSecondary && info.secondary !== null;

  el.valueLabel.textContent = isBp ? "Büyük tansiyon" : info.displayName;
  el.valueUnit.textContent = info.unit;
  el.valueHint.textContent = `Normal: ${formatRange(info.normalMin, info.normalMax, info.decimals, info.unit)}`;
  el.valueInput.placeholder = info.decimals > 0 ? formatNumber(info.normalMin, info.decimals) : "";

  el.secondaryField.hidden = !isBp;
  if (isBp && info.secondary) {
    const s = info.secondary;
    el.secondaryLabel.textContent = s.label;
    el.secondaryUnit.textContent = info.unit;
    el.secondaryHint.textContent = `Normal: ${formatRange(s.normalMin, s.normalMax, info.decimals, info.unit)}`;
  } else {
    el.secondaryInput.value = "";
  }
  el.values.classList.toggle("values--pair", isBp);

  clearFieldError("value");
  clearFieldError("secondaryValue");
  updatePreview();
}

// ---------------------------------------------------------------- form: parsing + validation

type Parsed = { ok: true; value: number } | { ok: false; empty: boolean; message: string };

function parseValue(raw: string, label: string, min: number, max: number, decimals: number, unit: string): Parsed {
  const text = raw.trim().replace(/\s+/g, "");
  if (!text) return { ok: false, empty: true, message: `${label} değerini girin.` };
  if (!/^\d+([.,]\d+)?$/.test(text)) return { ok: false, empty: false, message: "Yalnızca sayı girin (ör. 37,5)." };
  const value = Number(text.replace(",", "."));
  const fraction = text.split(/[.,]/)[1];
  if (decimals === 0 && fraction !== undefined && /[1-9]/.test(fraction)) {
    return { ok: false, empty: false, message: `${label} tam sayı olmalı.` };
  }
  if (decimals > 0 && fraction !== undefined && fraction.length > decimals) {
    return { ok: false, empty: false, message: `En fazla ${decimals} ondalık basamak girin.` };
  }
  if (value < min || value > max) {
    return {
      ok: false,
      empty: false,
      message: `${label} ${formatNumber(min, decimals)} ile ${formatNumber(max, decimals)} ${unit} arasında olmalı.`,
    };
  }
  return { ok: true, value };
}

function parsePrimary(info: MeasurementTypeInfo): Parsed {
  const label = info.hasSecondary ? "Büyük tansiyon" : info.displayName;
  return parseValue(el.valueInput.value, label, info.inputMin, info.inputMax, info.decimals, info.unit);
}

function parseSecondary(info: MeasurementTypeInfo): Parsed | null {
  if (!info.hasSecondary || !info.secondary) return null;
  const s = info.secondary;
  return parseValue(el.secondaryInput.value, s.label, s.inputMin, s.inputMax, info.decimals, info.unit);
}

function selectedHealth(): HealthStatus | null {
  const checked = el.form.querySelector<HTMLInputElement>('input[name="healthStatus"]:checked');
  return checked ? (checked.value as HealthStatus) : null;
}

function setFieldError(key: string, message: string): void {
  const target = FIELD_TARGETS[key];
  if (!target) return;
  const [errorEl, input] = target;
  errorEl.innerHTML = `${ICONS.alert}<span>${esc(message)}</span>`;
  errorEl.classList.add("is-visible");
  input?.setAttribute("aria-invalid", "true");
}

function clearFieldError(key: string): void {
  const target = FIELD_TARGETS[key];
  if (!target) return;
  const [errorEl, input] = target;
  errorEl.textContent = "";
  errorEl.classList.remove("is-visible");
  input?.removeAttribute("aria-invalid");
}

function clearAllErrors(): void {
  Object.keys(FIELD_TARGETS).forEach(clearFieldError);
  el.formError.textContent = "";
  el.formError.classList.remove("is-visible");
}

function showFormError(message: string): void {
  el.formError.innerHTML = `${ICONS.alert}<span>${esc(message)}</span>`;
  el.formError.classList.add("is-visible");
}

// ---------------------------------------------------------------- form: live preview

function updatePreview(): void {
  const info = typeInfo(state.selected);
  if (!info) return;

  const p = parsePrimary(info);
  const s = parseSecondary(info);
  el.previewUnit.textContent = info.unit;

  const anyText = el.valueInput.value.trim() !== "" || el.secondaryInput.value.trim() !== "";
  if (!anyText) {
    el.preview.dataset["state"] = "empty";
    el.previewValue.textContent = info.hasSecondary ? "—/—" : "—";
    el.previewStatus.innerHTML = `<span>Değer bekleniyor</span>`;
    return;
  }

  const show = (r: Parsed | null): string => (r && r.ok ? formatNumber(r.value, info.decimals) : "—");
  el.previewValue.textContent = s ? `${show(p)}/${show(s)}` : show(p);

  const firstProblem = [p, s].find((r): r is Exclude<Parsed, { ok: true }> => r !== null && !r.ok && !r.empty)
    ?? [p, s].find((r): r is Exclude<Parsed, { ok: true }> => r !== null && !r.ok);
  if (firstProblem) {
    el.preview.dataset["state"] = "incomplete";
    el.previewStatus.innerHTML = `${ICONS.info}<span>${esc(firstProblem.message)}</span>`;
    return;
  }

  const primaryOut = p.ok && (p.value < info.normalMin || p.value > info.normalMax);
  const secondaryOut =
    s !== null && s.ok && info.secondary !== null && (s.value < info.secondary.normalMin || s.value > info.secondary.normalMax);

  if (primaryOut || secondaryOut) {
    el.preview.dataset["state"] = "out";
    const which = s ? (primaryOut && secondaryOut ? "İki değer de" : primaryOut ? "Büyük tansiyon" : "Küçük tansiyon") : null;
    el.previewStatus.innerHTML =
      `${ICONS.flag}<span><strong>Normal aralık dışında</strong>${which ? ` · ${esc(which)}` : ""}</span>`;
  } else {
    el.preview.dataset["state"] = "ok";
    el.previewStatus.innerHTML = `${ICONS.check}<span>Normal aralıkta</span>`;
  }
}

function updateCounter(): void {
  const n = el.note.value.length;
  el.noteCounter.textContent = `${n}/${NOTE_MAX}`;
  el.noteCounter.classList.toggle("counter--near", n >= NOTE_MAX - 50);
}

// ---------------------------------------------------------------- form: submit

function validate(): { ok: true; body: Parameters<typeof api.addMeasurement>[1] } | { ok: false } {
  clearAllErrors();
  const info = typeInfo(state.selected);
  let ok = true;
  let firstInvalid: HTMLElement | null = null;
  const fail = (key: string, message: string, focusEl: HTMLElement | null): void => {
    ok = false;
    setFieldError(key, message);
    firstInvalid ??= focusEl;
  };

  if (!info) {
    fail("type", "Ölçüm türünü seçin.", el.typeOptions.querySelector("input"));
    return { ok: false };
  }

  const p = parsePrimary(info);
  if (!p.ok) fail("value", p.message, el.valueInput);
  const s = parseSecondary(info);
  if (s && !s.ok) fail("secondaryValue", s.message, el.secondaryInput);

  const health = selectedHealth(); // optional (D51): null = not given

  const note = el.note.value.trim();
  if (note.length > NOTE_MAX) fail("note", `Not en fazla ${NOTE_MAX} karakter olabilir.`, el.note);

  if (!ok || !p.ok) {
    (firstInvalid as HTMLElement | null)?.focus();
    return { ok: false };
  }

  return {
    ok: true,
    body: {
      type: info.type,
      value: p.value,
      secondaryValue: s && s.ok ? s.value : null,
      healthStatus: health,
      note: note ? note : null,
      measuredAt: null,
    },
  };
}

function setSaving(saving: boolean): void {
  state.saving = saving;
  el.submit.disabled = saving;
  el.submit.setAttribute("aria-busy", String(saving));
  const label = el.submit.querySelector(".btn__label");
  if (label) label.textContent = saving ? "Kaydediliyor…" : "Kaydet";
}

async function onSubmit(ev: SubmitEvent): Promise<void> {
  ev.preventDefault();
  if (state.saving) return;
  const v = validate();
  if (!v.ok) return;

  setSaving(true);
  try {
    const saved = await api.addMeasurement(ELDER_ID, v.body);
    toast(saved.isOutOfRange ? "Kaydedildi · normal aralık dışında" : "Kaydedildi", saved.isOutOfRange);

    el.valueInput.value = "";
    el.secondaryInput.value = "";
    el.note.value = "";
    el.form.querySelectorAll<HTMLInputElement>('input[name="healthStatus"]').forEach((r) => (r.checked = false));
    updateCounter();
    updatePreview();

    if (state.filter !== null && state.filter !== saved.type) {
      state.filter = null;
      renderChips();
    }
    state.highlightId = saved.id;
    await loadHistory();
    el.valueInput.focus();
  } catch (err) {
    if (err instanceof ApiError && Object.keys(err.fieldErrors).length > 0) {
      applyServerErrors(err.fieldErrors);
    } else if (err instanceof ApiError) {
      showFormError(err.message);
    } else {
      showFormError("Sunucuya ulaşılamadı. Bağlantıyı kontrol edip tekrar deneyin.");
    }
  } finally {
    setSaving(false);
  }
}

function applyServerErrors(errors: FieldErrors): void {
  const unmatched: string[] = [];
  let focusTarget: HTMLElement | null = null;
  for (const [key, messages] of Object.entries(errors)) {
    const message = messages.join(" ");
    if (FIELD_TARGETS[key]) {
      setFieldError(key, message);
      focusTarget ??= FIELD_TARGETS[key][1];
    } else {
      unmatched.push(message);
    }
  }
  if (unmatched.length) showFormError(unmatched.join(" "));
  (focusTarget as HTMLElement | null)?.focus();
}

// ---------------------------------------------------------------- toast

let toastTimer: number | undefined;

function toast(message: string, flagged: boolean): void {
  window.clearTimeout(toastTimer);
  el.toastRegion.innerHTML = `
    <div class="toast${flagged ? " toast--flag" : ""}">
      ${flagged ? ICONS.flag : ICONS.check}
      <span>${esc(message)}</span>
    </div>`;
  toastTimer = window.setTimeout(() => {
    const t = el.toastRegion.querySelector(".toast");
    if (!t) return;
    if (reducedMotion()) {
      el.toastRegion.innerHTML = "";
      return;
    }
    t.classList.add("toast--leaving");
    window.setTimeout(() => (el.toastRegion.innerHTML = ""), 220);
  }, 4200);
}

// ---------------------------------------------------------------- history

function renderChips(): void {
  const chips: { key: MeasurementTypeKey | null; label: string }[] = [
    { key: null, label: "Tümü" },
    ...state.types.map((t) => ({ key: t.type, label: t.displayName })),
  ];
  el.chips.innerHTML = chips
    .map(
      (c) => `<button type="button" class="chip" data-type="${c.key ?? ""}" aria-pressed="${c.key === state.filter}">
        ${c.key ? typeIcon(c.key) : ""}<span>${esc(c.label)}</span></button>`,
    )
    .join("");
}

function renderHistoryLoading(): void {
  el.history.setAttribute("aria-busy", "true");
  el.history.innerHTML = `
    <p class="visually-hidden">Ölçümler yükleniyor…</p>
    <ul class="list list--skeleton" aria-hidden="true">
      ${"<li class=\"row row--skeleton\"><span class=\"skeleton\"></span><span class=\"skeleton skeleton--wide\"></span><span class=\"skeleton\"></span></li>".repeat(4)}
    </ul>`;
}

function renderHistoryError(message: string): void {
  el.history.setAttribute("aria-busy", "false");
  el.historyCount.textContent = "Bağlantı yok";
  el.history.innerHTML = `
    <div class="state state--error" role="alert">
      ${ICONS.alert}
      <h3 class="state__title">Ölçümler yüklenemedi</h3>
      <p class="state__text">${esc(message)}</p>
      <button type="button" class="btn btn--secondary" data-action="retry">${ICONS.refresh}<span>Tekrar dene</span></button>
    </div>`;
}

function renderHistoryEmpty(): void {
  const info = typeInfo(state.filter);
  el.history.innerHTML = `
    <div class="state">
      ${ICONS.empty}
      <h3 class="state__title">${info ? `Henüz ${esc(info.displayName.toLocaleLowerCase("tr"))} ölçümü yok` : "Henüz ölçüm yok"}</h3>
      <p class="state__text">Soldaki formdan ilk ölçümü kaydedin; burada en yenisi en üstte listelenir.</p>
      ${info ? `<button type="button" class="btn btn--secondary" data-action="show-all">Tüm ölçümleri göster</button>` : ""}
    </div>`;
}

function rowHtml(m: Measurement): string {
  const info = typeInfo(m.type);
  const name = info?.displayName ?? m.type;
  const flag = m.isOutOfRange
    ? `<span class="flag">${ICONS.flag}<span>Aralık dışı</span></span>`
    : "";
  const health = m.healthStatus ? (HEALTH_LABEL[m.healthStatus] ?? m.healthStatus) : "belirtilmedi";
  const healthClass = m.healthStatus ? m.healthStatus.toLowerCase() : "none";
  const range = info
    ? info.secondary
      ? `Normal ${formatNumber(info.normalMin, 0)}–${formatNumber(info.normalMax, 0)} / ${formatNumber(info.secondary.normalMin, 0)}–${formatNumber(info.secondary.normalMax, 0)}`
      : `Normal ${formatRange(info.normalMin, info.normalMax, info.decimals, info.unit)}`
    : "";
  return `
    <li class="row${m.isOutOfRange ? " row--out" : ""}${m.id === state.highlightId ? " row--new" : ""}" data-id="${m.id}">
      <div class="row__type">
        <span class="row__icon">${typeIcon(m.type)}</span>
        <div>
          <span class="row__name">${esc(name)}</span>
          <time class="row__time num" datetime="${esc(m.measuredAt)}" title="${esc(formatFull(m.measuredAt))}">${esc(formatWhen(m.measuredAt))}</time>
        </div>
      </div>
      <div class="row__reading">
        <span class="row__value num">${esc(formatValue(m, info))}</span>
        <span class="row__unit num">${esc(m.unit || info?.unit || "")}</span>
      </div>
      <div class="row__meta">
        ${flag}
        <span class="health health--${healthClass}"><span class="health__dot" aria-hidden="true"></span>Durum: ${esc(health)}</span>
        ${m.isOutOfRange && range ? `<span class="row__range num">${esc(range)}</span>` : ""}
      </div>
      ${m.note ? `<p class="row__note">${ICONS.note}<span>${esc(m.note)}</span></p>` : ""}
    </li>`;
}

async function loadHistory(): Promise<void> {
  state.historyAbort?.abort();
  const ctrl = new AbortController();
  state.historyAbort = ctrl;

  // Only show the skeleton if the request is slow, to avoid flicker on fast local calls.
  const skeletonTimer = window.setTimeout(renderHistoryLoading, 150);
  try {
    const items = await api.measurements(ELDER_ID, state.filter, ctrl.signal);
    if (ctrl.signal.aborted) return;
    window.clearTimeout(skeletonTimer);
    el.history.setAttribute("aria-busy", "false");

    const flagged = items.filter((m) => m.isOutOfRange).length;
    el.historyCount.innerHTML = items.length
      ? `<span class="num">${items.length}</span> kayıt${flagged ? ` · <span class="num">${flagged}</span> aralık dışı` : ""}`
      : "Kayıt yok";

    if (!items.length) {
      renderHistoryEmpty();
      return;
    }
    el.history.innerHTML = `<ul class="list">${items.map(rowHtml).join("")}</ul>`;
    if (state.highlightId !== null) {
      const id = state.highlightId;
      state.highlightId = null;
      window.setTimeout(() => el.history.querySelector(`[data-id="${id}"]`)?.classList.remove("row--new"), 2400);
    }
  } catch (err) {
    window.clearTimeout(skeletonTimer);
    if (err instanceof DOMException && err.name === "AbortError") return;
    renderHistoryError(
      err instanceof ApiError
        ? err.message
        : "Sunucuya ulaşılamadı. API'nin çalıştığından emin olup tekrar deneyin.",
    );
  }
}

// ---------------------------------------------------------------- bootstrap

function renderTypesError(err?: unknown): void {
  el.typeOptions.innerHTML = "";
  showFormError(
    err instanceof ApiError && err.status === 401 ? err.message : "Ölçüm türleri yüklenemedi. Sunucu çalışıyor mu?",
  );
  el.submit.disabled = true;
}

async function init(): Promise<void> {
  void loadHeader();
  renderHistoryLoading();

  try {
    state.types = await api.measurementTypes();
  } catch (err) {
    renderTypesError(err);
    renderHistoryError(
      err instanceof ApiError && err.status === 401
        ? err.message
        : "Sunucuya ulaşılamadı. API'nin çalıştığından emin olup tekrar deneyin.",
    );
    return;
  }

  state.selected = state.types[0]?.type ?? null;
  renderTypeOptions();
  applySelectedType();
  renderChips();
  updateCounter();
  el.submit.disabled = false;
  clearAllErrors();
  await loadHistory();
}

// ---------------------------------------------------------------- events

el.typeOptions.addEventListener("change", (ev) => {
  const target = ev.target as HTMLInputElement;
  if (target.name !== "type") return;
  state.selected = target.value as MeasurementTypeKey;
  clearFieldError("type");
  applySelectedType();
});

el.valueInput.addEventListener("input", () => {
  clearFieldError("value");
  updatePreview();
});
el.secondaryInput.addEventListener("input", () => {
  clearFieldError("secondaryValue");
  updatePreview();
});

// Validate a value field on blur so the user learns about range problems before pressing Kaydet.
for (const [input, key, parse] of [
  [el.valueInput, "value", () => { const i = typeInfo(state.selected); return i ? parsePrimary(i) : null; }],
  [el.secondaryInput, "secondaryValue", () => { const i = typeInfo(state.selected); return i ? parseSecondary(i) : null; }],
] as const) {
  input.addEventListener("blur", () => {
    const r = parse();
    if (r && !r.ok && !r.empty) setFieldError(key, r.message);
  });
}

el.form.addEventListener("change", (ev) => {
  if ((ev.target as HTMLInputElement).name === "healthStatus") clearFieldError("healthStatus");
});

el.note.addEventListener("input", () => {
  clearFieldError("note");
  updateCounter();
});

el.form.addEventListener("submit", (ev) => void onSubmit(ev as SubmitEvent));

el.chips.addEventListener("click", (ev) => {
  const btn = (ev.target as HTMLElement).closest<HTMLButtonElement>("button.chip");
  if (!btn) return;
  const key = (btn.dataset["type"] || null) as MeasurementTypeKey | null;
  if (key === state.filter) return;
  state.filter = key;
  el.chips.querySelectorAll<HTMLButtonElement>("button.chip").forEach((b) =>
    b.setAttribute("aria-pressed", String(b === btn)),
  );
  void loadHistory();
});

el.history.addEventListener("click", (ev) => {
  const btn = (ev.target as HTMLElement).closest<HTMLButtonElement>("button[data-action]");
  if (!btn) return;
  if (btn.dataset["action"] === "show-all") {
    state.filter = null;
    renderChips();
    void loadHistory();
  } else if (btn.dataset["action"] === "retry") {
    if (state.types.length === 0) {
      clearAllErrors();
      void init();
    } else {
      void loadHistory();
    }
  }
});

// Keep relative times ("Bugün", "Dün") honest if the page stays open across midnight.
window.setInterval(() => {
  el.history.querySelectorAll<HTMLTimeElement>("time.row__time").forEach((t) => {
    t.textContent = formatWhen(t.dateTime);
  });
}, 60_000);

void init();

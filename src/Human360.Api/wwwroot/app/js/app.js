// Screens of the /app/ web client (iPhone/Safari). One module, no framework: each show…() function builds a screen and
// hands it to render(). Wording and rules follow the Android app (Human360.Mobile.Core view models).
import * as api from "./api.js";
import { ApiError } from "./api.js";
import { button, field, h, setText } from "./dom.js";
import { collapse, dative, flagText, healthLabel, inputRangeText, liveWarnings, looksLikeEmail, normalizePhone, NOT_A_DIAGNOSIS, parseNumber, primaryLabel, problemText, rangeText, valueText, when, } from "./format.js";
import { installHint } from "./install.js";
const NOTE_MAX = 500;
const PENDING_LIFETIME_MS = 10 * 60_000;
const emptyDraft = (type = "Pulse") => ({ type, value: "", secondary: "", health: null, note: "" });
const state = {
    user: null,
    elders: [],
    elderId: null,
    types: [],
    draft: emptyDraft(),
    /** Id of the last save attempt. Reused only while the same, untouched reading is sent again. */
    pending: null,
    historyType: null,
};
const main = document.getElementById("main");
const nav = document.getElementById("tabs");
const tabButtons = new Map();
/** Grows with every screen; an answer that arrives for an earlier screen is dropped. */
let view = 0;
// ---- frame ------------------------------------------------------------------------------------
function render(title, tab, ...content) {
    view += 1;
    const heading = h("h1", { attrs: { tabindex: -1 } }, title);
    main.replaceChildren(heading, ...content.filter((n) => n !== null));
    nav.hidden = tab === null;
    for (const [name, el] of tabButtons) {
        if (name === tab)
            el.setAttribute("aria-current", "page");
        else
            el.removeAttribute("aria-current");
    }
    document.title = `${title} · 360human`;
    scrollTo(0, 0);
    heading.focus({ preventScroll: true });
    return view;
}
const messageOf = (error) => error instanceof ApiError ? error.message : "Beklenmeyen bir hata oluştu. Tekrar deneyin.";
const messageLine = () => {
    const el = h("p", { class: "message", attrs: { role: "alert" } });
    el.hidden = true;
    return el;
};
const caption = (text) => h("p", { class: "caption" }, text);
const card = (...children) => h("section", { class: "card" }, ...children);
const loading = () => h("p", { class: "caption", attrs: { role: "status" } }, "Yükleniyor…");
/** Runs one action at a time for a screen: the button shows progress and the tabs wait, so a result is never lost. */
async function busy(btn, progress, work) {
    if (btn.disabled)
        return;
    const text = btn.textContent;
    const locked = [...document.querySelectorAll("button")].filter((b) => !b.disabled);
    for (const b of locked)
        b.disabled = true;
    btn.textContent = progress;
    try {
        await work();
    }
    finally {
        btn.textContent = text;
        for (const b of locked)
            b.disabled = false;
    }
}
/** Enter on the keyboard submits, and iOS offers to save the password after a real submit event. */
function form(submit, ...children) {
    const el = h("form", { class: "stack", attrs: { novalidate: true, action: "/app/" } }, ...children);
    el.addEventListener("submit", (event) => { event.preventDefault(); submit(); });
    return el;
}
function submitButton(text) {
    return h("button", { class: "btn btn--primary", attrs: { type: "submit" } }, text);
}
function focusFirstError(fields) {
    fields.find((f) => f.input.getAttribute("aria-invalid") === "true")?.input.focus();
}
// ---- start, sign-in, profile --------------------------------------------------------------------
function resetState() {
    Object.assign(state, { user: null, elders: [], elderId: null, draft: emptyDraft(), pending: null, historyType: null });
}
async function start() {
    if (!api.hasStoredSession()) {
        showSignIn("signIn");
        return;
    }
    const mine = render("360human", null, loading());
    try {
        await enter(await api.getMe());
    }
    catch (error) {
        if (view !== mine)
            return; // the session ended: the sign-in screen is already up
        const retry = button("Yeniden dene", "primary", () => void start());
        render("Bağlanılamadı", null, h("p", { class: "message", attrs: { role: "alert" } }, messageOf(error)), retry, button("Çıkış yap", "secondary", () => void leave()));
    }
}
async function enter(user) {
    state.user = user;
    if (!user.profileComplete) {
        showProfile();
        return;
    }
    const [types, elders] = await Promise.all([api.getTypes(), api.getElders()]);
    state.types = types;
    applyElders(elders);
    if (state.elderId === null)
        showAddElder();
    else
        showAdd();
}
function applyElders(elders) {
    state.elders = elders;
    const wanted = state.elderId ?? api.storedElderId();
    selectElder(elders.find((e) => e.id === wanted)?.id ?? elders[0]?.id ?? null);
}
function selectElder(id) {
    if (state.elderId !== id) {
        // A typed reading belongs to the person it was typed for.
        state.draft = emptyDraft(state.draft.type);
        state.pending = null;
    }
    state.elderId = id;
    api.rememberElder(id);
}
const currentElder = () => state.elders.find((e) => e.id === state.elderId);
async function leave(message) {
    await api.signOut();
    resetState();
    showSignIn("signIn", message);
}
function showSignIn(mode, notice, emailValue = "") {
    const registering = mode === "register";
    const name = field("Adınız ve soyadınız", { autocomplete: "name", maxlength: 100 });
    const email = field("E-posta adresiniz", {
        type: "email", inputmode: "email", autocomplete: "username", autocapitalize: "none", autocorrect: "off", spellcheck: "false", maxlength: 254,
    }, { value: emailValue });
    const password = field("Şifre", {
        type: "password", autocomplete: registering ? "new-password" : "current-password", maxlength: 128,
    }, registering ? { hint: "En az 8 karakter. Şifre yenileme henüz yok; şifrenizi güvenli bir yere kaydedin." } : {});
    const show = h("input", { id: "show-password", attrs: { type: "checkbox" } });
    show.addEventListener("change", () => { password.input.type = show.checked ? "text" : "password"; });
    const keep = h("input", { id: "keep", attrs: { type: "checkbox" } });
    const error = messageLine();
    const submit = submitButton(registering ? "Hesap oluştur" : "Giriş yap");
    const fields = registering ? [name, email, password] : [email, password];
    const onSubmit = () => {
        const fullName = collapse(name.input.value);
        const address = email.input.value.trim();
        const secret = password.input.value;
        setText(error, null);
        name.setError(registering && fullName.length < 2 ? "Adınızı ve soyadınızı yazın." : null);
        email.setError(looksLikeEmail(address) ? null : "Geçerli bir e-posta adresi girin.");
        password.setError(secret === "" ? "Şifrenizi yazın." : registering && secret.length < 8 ? "Şifre en az 8 karakter olmalı." : null);
        if (fields.some((f) => f.input.hasAttribute("aria-invalid"))) {
            focusFirstError(fields);
            return;
        }
        void busy(submit, registering ? "Hesap oluşturuluyor…" : "Giriş yapılıyor…", async () => {
            try {
                const user = registering
                    ? await api.register(fullName, address, secret, keep.checked)
                    : await api.signIn(address, secret, keep.checked);
                password.input.value = "";
                await enterAfterSignIn(user);
            }
            catch (e) {
                if (e instanceof ApiError && e.kind === "validation") {
                    name.setError(e.errors["fullName"]);
                    email.setError(e.errors["email"]);
                    password.setError(e.errors["password"]);
                    if (fields.some((f) => f.input.hasAttribute("aria-invalid"))) {
                        focusFirstError(fields);
                        return;
                    }
                }
                setText(error, messageOf(e));
            }
        });
    };
    render(registering ? "Hesap oluşturun" : "Giriş yapın", null, h("p", null, registering
        ? "Adınızı, e-posta adresinizi ve bir şifre yazın."
        : "Yakınınızın ölçümlerini kaydedin, geçmişini görün."), notice ? h("p", { class: "message", attrs: { role: "status" } }, notice) : null, form(onSubmit, registering ? name.root : null, email.root, password.root, h("label", { class: "check" }, show, "Şifreyi göster"), h("label", { class: "check" }, keep, h("span", null, "Bu telefonda oturumum açık kalsın", h("span", { class: "caption" }, "Kendi telefonunuz değilse seçmeyin."))), error, submit), button(registering ? "Hesabınız var mı? Giriş yapın" : "Hesabınız yok mu? Hesap oluşturun", "link", () => showSignIn(registering ? "signIn" : "register", undefined, email.input.value)), registering ? null : caption("Google ile açılan hesaplar bu web uygulamasında henüz kullanılamıyor."), installHint());
}
/** The sign-in itself worked; when the first load fails, start() shows its own retry instead of the sign-in form. */
async function enterAfterSignIn(user) {
    const before = view;
    try {
        await enter(user);
    }
    catch {
        if (view === before)
            await start();
    }
}
function showProfile() {
    const name = field("Adınız ve soyadınız", { autocomplete: "name", maxlength: 80 }, { value: state.user?.fullName ?? "" });
    const phone = field("Cep telefonunuz", { type: "tel", inputmode: "tel", autocomplete: "tel", maxlength: 20, placeholder: "532 123 45 67" }, { value: state.user?.phone ?? "", hint: "Giriş için kullanılmaz. Ailenizin size ulaşabilmesi için istiyoruz." });
    const error = messageLine();
    const submit = submitButton("Devam et");
    render("Sizi tanıyalım", null, state.user?.email ? caption(`Giriş yapıldı: ${state.user.email}`) : null, form(() => {
        const fullName = collapse(name.input.value);
        const number = normalizePhone(phone.input.value);
        setText(error, null);
        name.setError(fullName.length >= 2 && fullName.length <= 80 ? null : "Adınızı ve soyadınızı yazın (2 ile 80 harf arası).");
        phone.setError(number ? null : "Geçerli bir cep telefonu yazın, örneğin 532 123 45 67.");
        if (number === null || name.input.hasAttribute("aria-invalid")) {
            focusFirstError([name, phone]);
            return;
        }
        void busy(submit, "Kaydediliyor…", async () => {
            try {
                await enterAfterSignIn(await api.saveProfile(fullName, number));
            }
            catch (e) {
                if (e instanceof ApiError && e.kind === "validation") {
                    name.setError(e.errors["fullName"]);
                    phone.setError(e.errors["phone"]);
                    if (e.errors["fullName"] || e.errors["phone"]) {
                        focusFirstError([name, phone]);
                        return;
                    }
                }
                setText(error, messageOf(e));
            }
        });
    }, name.root, phone.root, error, submit), button("Başka hesapla gir", "secondary", () => void leave()));
}
// ---- add a person, notice, consent ----------------------------------------------------------------
function showAddElder() {
    const name = field("Adı", { autocomplete: "off", maxlength: 200, placeholder: "Örn. Hasan Kaya" });
    const year = field("Doğum yılı (isteğe bağlı)", { inputmode: "numeric", autocomplete: "off", maxlength: 4, placeholder: "Örn. 1945" });
    const error = messageLine();
    const submit = submitButton("Devam");
    const first = state.elders.length === 0;
    render("Kişi ekle", null, h("p", null, "Ölçümlerini kaydedeceğiniz kişiyi ekleyin."), form(() => {
        const displayName = name.input.value.trim();
        const yearText = year.input.value.trim();
        const birthYear = yearText === "" ? null : Number(yearText);
        setText(error, null);
        name.setError(displayName === "" ? "Ad yazılmalıdır." : null);
        const yearOk = birthYear === null || (/^[0-9]{4}$/.test(yearText) && birthYear >= 1900 && birthYear <= new Date().getFullYear());
        year.setError(yearOk ? null : "Doğum yılı geçerli değil.");
        if (displayName === "" || !yearOk) {
            focusFirstError([name, year]);
            return;
        }
        void busy(submit, "Ekleniyor…", async () => {
            try {
                const elder = await api.createElder(displayName, birthYear);
                state.elders.push(elder);
                selectElder(elder.id);
                showHandover(elder);
            }
            catch (e) {
                if (e instanceof ApiError && e.kind === "validation") {
                    name.setError(e.errors["displayName"]);
                    year.setError(e.errors["birthYear"]);
                    if (e.errors["displayName"] || e.errors["birthYear"]) {
                        focusFirstError([name, year]);
                        return;
                    }
                }
                setText(error, messageOf(e));
            }
        });
    }, name.root, year.root, error, submit), first ? button("Çıkış yap", "secondary", () => void leave()) : button("Vazgeç", "secondary", showSettings));
}
/** "Telefonu verin": from here on the person (or the legal representative) reads and decides. */
function showHandover(elder) {
    render("Telefonu verin", null, h("p", { class: "lead" }, `Telefonu ${dative(elder.displayName)} verin. Bundan sonraki adımları kendisi okuyup onaylamalı.`), button(`Ben ${elder.displayName}`, "primary", () => void showNotice(elder, "Elder")), button("Yasal temsilci olarak devam et", "secondary", () => void showNotice(elder, "LegalRepresentative")), button("Vazgeç", "secondary", showAdd));
}
async function showNotice(elder, subject, changed = false) {
    const mine = render("Aydınlatma metni", null, loading());
    let notice;
    try {
        notice = await api.getNotice();
        if (!notice.consentText)
            throw new ApiError("server", "Rıza metni alınamadı. Tekrar deneyin.");
    }
    catch (e) {
        if (view !== mine)
            return;
        render("Aydınlatma metni", null, h("p", { class: "message", attrs: { role: "alert" } }, messageOf(e)), button("Yeniden dene", "primary", () => void showNotice(elder, subject)), button("Geri", "secondary", () => showHandover(elder)));
        return;
    }
    if (view !== mine)
        return;
    const read = h("input", { attrs: { type: "checkbox" } });
    const error = messageLine();
    render("Aydınlatma metni", null, changed ? h("p", { class: "message", attrs: { role: "alert" } }, "Aydınlatma metni güncellendi. Lütfen yeniden okuyun.") : null, draftBanner(notice), h("div", { class: "card notice" }, notice.text), h("label", { class: "check check--big" }, read, "Okudum, anladım"), error, button("Devam", "primary", () => {
        if (read.checked)
            showConsent(elder, subject, notice);
        else
            setText(error, "Devam etmek için metni okuyup onaylayın.");
    }), button("Geri", "secondary", () => showHandover(elder)));
}
const draftBanner = (notice) => notice.isDraft ? h("p", { class: "draft" }, "TASLAK - bu metin hukuki incelemeden geçmemiştir.") : null;
/** The statement and purposes shown are the server's own, so the version and hash sent back match what was read. */
function showConsent(elder, subject, notice) {
    const text = notice.consentText;
    if (!text)
        return;
    const representative = subject === "LegalRepresentative";
    const repName = field("Yasal temsilcinin adı", { autocomplete: "off", maxlength: 100 });
    const relation = field("Yakınlık (örn. oğlu, kızı, eşi)", { autocomplete: "off", maxlength: 50 });
    const attest = h("input", { attrs: { type: "checkbox" } });
    const error = messageLine();
    const approve = button("Onaylıyorum", "primary", () => {
        const representativeName = repName.input.value.trim();
        const representativeRelation = relation.input.value.trim();
        setText(error, null);
        if (representative) {
            repName.setError(representativeName ? null : "Yasal temsilcinin adı yazılmalıdır.");
            relation.setError(representativeRelation ? null : "Yakınlık yazılmalıdır.");
            if (!attest.checked)
                setText(error, "Yasal temsilci olduğunuzu onaylamanız gerekir.");
            if (!representativeName || !representativeRelation || !attest.checked) {
                focusFirstError([repName, relation]);
                return;
            }
        }
        void busy(approve, "Kaydediliyor…", async () => {
            try {
                await api.recordConsent(elder.id, {
                    subject,
                    noticeVersion: notice.version,
                    noticeHash: notice.hash,
                    noticeAcknowledged: true,
                    purposes: text.purposes.map((p) => p.key),
                    representativeName: representative ? representativeName : null,
                    representativeRelation: representative ? representativeRelation : null,
                    attestationConfirmed: representative ? true : null,
                    consentTextVersion: text.version,
                    consentTextHash: text.hash,
                });
                elder.consentStatus = "Active";
                showConsentDone();
            }
            catch (e) {
                if (e instanceof ApiError && (e.errors["noticeVersion"] || e.errors["consentTextVersion"])) {
                    void showNotice(elder, subject, true); // nothing was recorded: read the new text first
                    return;
                }
                if (e instanceof ApiError && e.kind === "validation") {
                    repName.setError(e.errors["representativeName"]);
                    relation.setError(e.errors["representativeRelation"]);
                }
                setText(error, messageOf(e));
            }
        });
    });
    render("Açık rıza", null, draftBanner(notice), h("p", { class: "lead" }, (representative ? text.representativeStatement : text.statement).split("{ad}").join(elder.displayName)), ...text.purposes.map((p, i) => card(`${i + 1}. ${p.text}`)), caption("Rızanızı daha sonra Ayarlar bölümünden geri alabilirsiniz."), ...(representative
        ? [repName.root, relation.root, h("label", { class: "check" }, attest, "Bu kişinin yasal temsilcisi olduğumu onaylıyorum.")]
        : []), error, approve, button("Vazgeç", "secondary", showAdd));
}
function showConsentDone() {
    render("Rıza kaydedildi", null, h("p", { class: "lead" }, "Telefonu bakım verene geri verebilirsiniz. İsterseniz ilk ölçümü şimdi ekleyebilirsiniz."), button("Ölçüm ekle", "primary", showAdd), button("Sonra", "secondary", showSettings));
}
// ---- add a measurement ------------------------------------------------------------------------------
/** Whose readings these are. A select appears when there is more than one person. */
function elderHeader(onChange) {
    const elder = currentElder();
    if (state.elders.length < 2)
        return h("p", { class: "elder" }, "Kimin için: ", h("strong", null, elder?.displayName ?? ""));
    const select = h("select", { id: "elder", class: "input" }, ...state.elders.map((e) => h("option", { attrs: { value: e.id, selected: e.id === state.elderId } }, e.displayName)));
    select.addEventListener("change", () => { selectElder(Number(select.value)); onChange(); });
    return h("div", { class: "field" }, h("label", { class: "label", attrs: { for: "elder" } }, "Kimin için"), select);
}
function tiles(legend, name, options, selected, onPick) {
    return h("fieldset", { class: `tiles tiles--${options.length}` }, h("legend", { class: "label" }, legend), ...options.map((o) => {
        const input = h("input", { attrs: { type: "radio", name, value: o.value, checked: o.value === selected } });
        input.addEventListener("change", () => onPick(o.value));
        return h("label", { class: "tile" }, input, h("span", null, o.label));
    }));
}
function showAdd() {
    const elder = currentElder();
    const info = state.types.find((t) => t.type === state.draft.type) ?? state.types[0];
    if (!elder || !info) {
        showAddElder();
        return;
    }
    if (elder.consentStatus !== "Active") {
        render("Ölçüm ekle", "add", elderHeader(showAdd), card(h("p", { class: "label" }, "Önce açık rıza gerekli"), h("p", null, `${elder.displayName} için ölçüm kaydetmeden önce kendisinin (ya da yasal temsilcisinin) açık rızası alınmalı.`)), button("Rızayı al", "primary", () => showHandover(elder)));
        return;
    }
    const draft = state.draft;
    const mode = info.decimals === 0 ? "numeric" : "decimal";
    const label = primaryLabel(info);
    const value = field(label, { inputmode: mode, autocomplete: "off", maxlength: 8, enterkeyhint: "done" }, { value: draft.value, unit: info.unit, big: true, hint: `Aralık: ${rangeText(info.normalMin, info.normalMax, info.decimals, info.unit)}` });
    const rule = info.secondary;
    const secondary = rule ? field(rule.label, { inputmode: mode, autocomplete: "off", maxlength: 8, enterkeyhint: "done" }, { value: draft.secondary, unit: info.unit, big: true, hint: `Aralık: ${rangeText(rule.normalMin, rule.normalMax, info.decimals, info.unit)}` }) : null;
    const note = field("Not (isteğe bağlı)", { maxlength: NOTE_MAX, rows: 3, placeholder: "Ör. merdiven sonrası" }, { value: draft.note, multiline: true });
    const warning = h("div", { attrs: { role: "status" } });
    const error = messageLine();
    const submit = submitButton("Kaydet");
    // Any edit makes this a new reading, so it never shares the id of an earlier attempt.
    const edited = () => { state.pending = null; setText(error, null); };
    const updateWarning = () => {
        const lines = liveWarnings(info, parseNumber(draft.value, info.decimals), secondary ? parseNumber(draft.secondary, info.decimals) : null);
        warning.replaceChildren(...(lines.length === 0 ? [] : [h("div", { class: "warning" }, ...lines.map((l) => h("p", null, l)), h("p", null, "Bu bir tanı değildir."))]));
    };
    value.input.addEventListener("input", () => { draft.value = value.input.value; value.setError(null); edited(); updateWarning(); });
    secondary?.input.addEventListener("input", () => { draft.secondary = secondary.input.value; secondary.setError(null); edited(); updateWarning(); });
    note.input.addEventListener("input", () => { draft.note = note.input.value; note.setError(null); edited(); });
    const validate = () => {
        const first = parseNumber(draft.value, info.decimals);
        let firstError = null;
        if (!first.ok)
            firstError = problemText(first.problem, label, info.decimals);
        else if (first.value < info.inputMin || first.value > info.inputMax)
            firstError = inputRangeText(label, info.inputMin, info.inputMax, info.decimals, info.unit);
        value.setError(firstError);
        let second = null;
        let secondError = null;
        if (rule && secondary) {
            const parsed = parseNumber(draft.secondary, info.decimals);
            if (!parsed.ok)
                secondError = problemText(parsed.problem, rule.label, info.decimals);
            else if (parsed.value < rule.inputMin || parsed.value > rule.inputMax)
                secondError = inputRangeText(rule.label, rule.inputMin, rule.inputMax, info.decimals, info.unit);
            else if (first.ok && firstError === null && first.value <= parsed.value)
                secondError = "Küçük tansiyon, büyük tansiyondan küçük olmalı.";
            else
                second = parsed.value;
            secondary.setError(secondError);
        }
        if (!first.ok || firstError !== null || secondError !== null)
            return null;
        return { type: info.type, value: first.value, secondaryValue: second, healthStatus: draft.health, note: draft.note.trim() || null };
    };
    const fields = secondary ? [value, secondary, note] : [value, note];
    const save = () => {
        setText(error, null);
        const content = validate();
        if (!content) {
            focusFirstError(fields);
            return;
        }
        const key = JSON.stringify([elder.id, content]);
        const p = state.pending;
        const id = p && p.content === key && Date.now() - p.at <= PENDING_LIFETIME_MS ? p.id : api.newId();
        state.pending = { id, content: key, at: Date.now() };
        const inputs = [...main.querySelectorAll("input, textarea, select")];
        for (const i of inputs)
            i.disabled = true; // what is on screen stays what was sent
        void busy(submit, "Kaydediliyor…", async () => {
            try {
                const saved = await api.addMeasurement(elder.id, content, id);
                state.pending = null;
                state.draft = emptyDraft(info.type);
                showSaved(saved);
            }
            catch (e) {
                for (const i of inputs)
                    i.disabled = false;
                if (!(e instanceof ApiError)) {
                    setText(error, messageOf(e));
                    return;
                }
                if (e.kind === "consentRequired") {
                    state.pending = null; // nothing was stored; the typed reading stays in the draft
                    elder.consentStatus = "Withdrawn";
                    showAdd();
                    main.append(h("p", { class: "message", attrs: { role: "alert" } }, `${e.message} Yazdığınız ölçüm duruyor.`));
                    return;
                }
                if (e.kind === "conflict")
                    state.pending = null; // the id belongs to another reading: never reuse it
                if (e.kind === "validation") {
                    value.setError(e.errors["value"]);
                    secondary?.setError(e.errors["secondaryValue"]);
                    note.setError(e.errors["note"]);
                    if (fields.some((f) => f.input.hasAttribute("aria-invalid"))) {
                        focusFirstError(fields);
                        return;
                    }
                }
                const unknown = e.kind === "unavailable" || e.kind === "offline" || e.kind === "server";
                setText(error, unknown ? `${e.message} Yazdıklarınız duruyor; “Kaydet”e yeniden basarsanız ölçüm iki kez kaydedilmez.` : e.message);
            }
        });
    };
    render("Ölçüm ekle", "add", elderHeader(showAdd), form(save, tiles("Ölçüm türü", "type", state.types.map((t) => ({ value: t.type, label: t.displayName })), info.type, (type) => {
        state.draft = { ...draft, type, value: "", secondary: "" };
        state.pending = null;
        showAdd();
        main.querySelector("input[name=type]:checked")?.focus({ preventScroll: true });
    }), value.root, secondary?.root ?? null, warning, tiles("Genel durum (isteğe bağlı)", "health", [{ value: "", label: "Yok" }, { value: "Good", label: "İyi" }, { value: "Fair", label: "Orta" }, { value: "Poor", label: "Kötü" }], draft.health ?? "", (health) => { draft.health = health === "" ? null : health; edited(); }), note.root, error, submit));
    updateWarning();
}
const flag = (m) => {
    const text = flagText(state.types.find((t) => t.type === m.type), m);
    return text ? h("span", { class: "chip chip--out" }, text) : h("span", { class: "chip chip--in" }, "✓ Belirlenen aralıkta");
};
function measurementBody(m) {
    const info = state.types.find((t) => t.type === m.type);
    const lines = [
        h("div", { class: "row" }, h("span", { class: "label" }, info?.displayName ?? m.type), h("span", { class: "caption" }, when(m.measuredAt))),
        h("div", { class: "row" }, h("span", { class: "reading" }, valueText(m, info), h("span", { class: "unit" }, ` ${m.unit}`)), flag(m)),
        caption(`Genel durum: ${healthLabel(m.healthStatus)}`),
    ];
    if (m.note)
        lines.push(h("p", { class: "note" }, `Not: ${m.note}`));
    return lines;
}
function showSaved(saved) {
    render("Kaydedildi", "add", h("p", null, `${currentElder()?.displayName ?? ""} için ölçüm kaydedildi. Elinize sağlık.`), card(...measurementBody(saved)), caption("Bir değer aralığın dışında kalırsa ▲ üstünde ya da ▼ altında diye yazarız. Bu bir tanı değildir."), caption("Aralıklar genel örnek değerlerdir; kişiye özel değildir ve bir hekim tarafından belirlenmemiştir."), button("Geçmişi gör", "primary", () => { state.historyType = null; showHistory(); }), button("Bir ölçüm daha ekle", "secondary", showAdd));
}
// ---- history ------------------------------------------------------------------------------------------
function showHistory() {
    if (!currentElder()) {
        showAddElder();
        return;
    }
    const list = h("div", { class: "stack" });
    const load = async () => {
        const type = state.historyType;
        const elderId = state.elderId;
        list.replaceChildren(loading());
        const stale = () => view !== mine || state.historyType !== type || state.elderId !== elderId;
        try {
            if (elderId === null)
                return;
            const items = await api.getMeasurements(elderId, type);
            if (stale())
                return;
            if (items.length === 0) {
                list.replaceChildren(h("p", { attrs: { role: "status" } }, type ? "Bu türde ölçüm yok." : "Henüz ölçüm yok."));
                return;
            }
            list.replaceChildren(h("p", { class: "caption", attrs: { role: "status" } }, items.length === api.HISTORY_LIMIT ? `Son ${items.length} ölçüm gösteriliyor.` : `${items.length} ölçüm`), h("ul", { class: "list" }, ...items.map((m) => h("li", { class: m.isOutOfRange ? "card card--out" : "card" }, ...measurementBody(m)))));
        }
        catch (e) {
            if (stale())
                return;
            list.replaceChildren(h("p", { class: "message", attrs: { role: "alert" } }, messageOf(e)), button("Yeniden dene", "secondary", () => void load()));
        }
    };
    const mine = render("Geçmiş", "history", elderHeader(showHistory), tiles("Tür", "filter", [{ value: "", label: "Tümü" }, ...state.types.map((t) => ({ value: t.type, label: t.displayName }))], state.historyType ?? "", (type) => { state.historyType = type === "" ? null : type; void load(); }), list);
    void load();
}
// ---- settings --------------------------------------------------------------------------------------------
const CONSENT_LABEL = { Active: "Rıza var", None: "Rıza yok", Withdrawn: "Rıza geri alındı" };
function showSettings() {
    if (state.elders.length === 0) {
        showAddElder();
        return;
    }
    render("Ayarlar", "settings", card(h("p", { class: "label" }, state.user?.fullName ?? ""), caption(state.user?.email ?? "")), h("h2", null, "Kişiler"), ...state.elders.map(elderCard), button("Kişi ekle", "secondary", showAddElder), installHint(), button("Çıkış yap", "secondary", () => void leave("Çıkış yapıldı.")));
}
function elderCard(elder) {
    const active = elder.consentStatus === "Active";
    const box = card(h("div", { class: "row" }, h("span", { class: "label" }, elder.displayName), h("span", { class: active ? "chip chip--in" : "chip chip--out" }, CONSENT_LABEL[elder.consentStatus])), elder.birthYear ? caption(`Doğum yılı: ${elder.birthYear}`) : null);
    if (!active) {
        box.append(button("Rızayı al", "secondary", () => showHandover(elder)));
        return box;
    }
    const error = messageLine();
    const ask = button("Rızayı geri al", "link", () => {
        const confirm = button("Evet, rızayı geri al", "secondary", () => void busy(confirm, "Geri alınıyor…", async () => {
            try {
                await api.withdrawConsents(elder.id);
                elder.consentStatus = "Withdrawn";
                showSettings();
            }
            catch (e) {
                setText(error, messageOf(e));
            }
        }));
        ask.replaceWith(h("p", null, "Yeni ölçüm kaydedilemez. Eski ölçümler silinmez."), confirm, button("Vazgeç", "link", showSettings));
    });
    box.append(ask, error);
    return box;
}
// ---- boot ----------------------------------------------------------------------------------------------------
for (const [tab, label, open] of [["add", "Ölçüm ekle", showAdd], ["history", "Geçmiş", showHistory], ["settings", "Ayarlar", showSettings]]) {
    const el = h("button", { attrs: { type: "button" }, onClick: open }, label);
    tabButtons.set(tab, el);
    nav.append(el);
}
setText(document.getElementById("disclaimer"), NOT_A_DIAGNOSIS);
api.setSessionEndedHandler(() => {
    resetState();
    showSignIn("signIn", "Oturumunuzun süresi doldu, lütfen tekrar giriş yapın.");
});
if ("serviceWorker" in navigator) {
    navigator.serviceWorker.register("/app/sw.js", { scope: "/app/" }).catch(() => { });
}
void start();

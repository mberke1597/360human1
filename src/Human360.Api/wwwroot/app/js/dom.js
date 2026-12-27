// Tiny DOM helper. All text goes in as text nodes: there is no innerHTML anywhere in this client, so names and notes
// can never become markup.
export function h(tag, props, ...children) {
    const el = document.createElement(tag);
    if (props?.class)
        el.className = props.class;
    if (props?.id)
        el.id = props.id;
    for (const [name, value] of Object.entries(props?.attrs ?? {})) {
        if (value === undefined || value === null || value === false)
            continue;
        el.setAttribute(name, value === true ? "" : String(value));
    }
    if (props?.onClick)
        el.addEventListener("click", props.onClick);
    for (const child of children)
        if (child)
            el.append(child);
    return el;
}
export function button(text, kind, onClick) {
    return h("button", { class: `btn btn--${kind}`, attrs: { type: "button" }, onClick }, text);
}
/** Shows text in a message line, or hides the line when there is none. */
export function setText(el, text) {
    el.textContent = text ?? "";
    el.hidden = !text;
    // The error of a long form must not stay below the fold (html has scroll-padding for the bottom bar).
    if (text && el.getAttribute("role") === "alert")
        el.scrollIntoView({ block: "nearest" });
}
let nextId = 0;
/** Label, input and error line, wired together for screen readers. */
export function field(label, attrs, options) {
    const id = `f${++nextId}`;
    const input = options?.multiline ? h("textarea", { id, class: "input", attrs }) : h("input", { id, class: "input", attrs });
    if (options?.big)
        input.classList.add("input--value");
    input.value = options?.value ?? "";
    const error = h("p", { class: "field__error", id: `${id}-e` });
    error.hidden = true;
    const hint = options?.hint ? h("p", { class: "caption", id: `${id}-h` }, options.hint) : null;
    input.setAttribute("aria-describedby", `${hint ? `${id}-h ` : ""}${id}-e`);
    const root = h("div", { class: "field" }, h("label", { class: "label", attrs: { for: id } }, label), options?.unit ? h("div", { class: "input-row" }, input, h("span", { class: "unit" }, options.unit)) : input, hint, error);
    return {
        root,
        input,
        setError(text) {
            setText(error, text);
            if (text)
                input.setAttribute("aria-invalid", "true");
            else
                input.removeAttribute("aria-invalid");
        },
    };
}

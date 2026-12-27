// "Ana Ekrana Ekle" hint. iOS has no install prompt a page can open, so the hint explains the taps.
// Shown only in Safari on an iPhone or iPad, when the app is not already running from the Home Screen.
import { button, h } from "./dom.js";

const DISMISSED_KEY = "h360.installHint";

export function isStandalone(): boolean {
  return (navigator as Navigator & { standalone?: boolean }).standalone === true
    || matchMedia("(display-mode: standalone)").matches;
}

export function isIosSafari(ua = navigator.userAgent, touchPoints = navigator.maxTouchPoints): boolean {
  const ios = /iPhone|iPad|iPod/.test(ua) || (/Macintosh/.test(ua) && touchPoints > 1); // iPadOS says "Macintosh"
  // Other iOS browsers and in-app browsers either name themselves or leave out "Version/".
  return ios && /Version\/[\d.]+.*Safari\//.test(ua) && !/CriOS|FxiOS|EdgiOS|OPiOS|OPT\/|DuckDuckGo|GSA\//.test(ua);
}

export function installHint(): HTMLElement | null {
  if (!isIosSafari() || isStandalone() || read() === "1") return null;
  const box = h("aside", { class: "install", attrs: { "aria-label": "Ana Ekrana Ekle" } },
    h("p", { class: "install__title" }, "360human'ı ana ekranınıza ekleyin"),
    h("p", null, "Safari'de Paylaş düğmesine dokunun (görünmüyorsa önce ••• menüsünü açın), sonra “Ana Ekrana Ekle”yi seçin."),
    h("p", { class: "caption" }, "Ana ekrandan ilk açılışta yeniden giriş yapmanız gerekir."));
  box.append(button("Anladım, gizle", "link", () => {
    try { localStorage.setItem(DISMISSED_KEY, "1"); } catch { /* storage blocked: the hint comes back next time */ }
    box.remove();
  }));
  return box;
}

function read(): string | null {
  try { return localStorage.getItem(DISMISSED_KEY); } catch { return null; }
}

"use strict";
// Service worker of the /app/ web client. It keeps a copy of the static shell so the app opens (and can explain the
// problem) without a connection. It answers ONLY for the exact files in SHELL: every other request, and so every /api
// call, goes to the network untouched and is never stored.
(() => {
    const sw = self;
    const CACHE_PREFIX = "human360-app-shell-";
    const CACHE = `${CACHE_PREFIX}2`; // raise the number when SHELL changes
    const SHELL = [
        "/app/",
        "/app/css/app.css",
        "/app/js/api.js",
        "/app/js/app.js",
        "/app/js/dom.js",
        "/app/js/format.js",
        "/app/js/install.js",
        "/app/fonts/Figtree-Regular.ttf",
        "/app/fonts/Figtree-SemiBold.ttf",
        "/app/fonts/Figtree-Bold.ttf",
        "/app/icons/logo.svg",
        "/app/icons/chevron.svg",
        "/app/manifest.webmanifest",
    ];
    sw.addEventListener("install", (event) => {
        event.waitUntil(caches.open(CACHE)
            .then((cache) => cache.addAll(SHELL.map((path) => new Request(path, { cache: "no-cache" }))))
            .then(() => sw.skipWaiting()));
    });
    sw.addEventListener("activate", (event) => {
        event.waitUntil(caches.keys()
            .then((keys) => Promise.all(keys.filter((k) => k.startsWith(CACHE_PREFIX) && k !== CACHE).map((k) => caches.delete(k))))
            .then(() => sw.clients.claim()));
    });
    sw.addEventListener("fetch", (event) => {
        const url = new URL(event.request.url);
        if (event.request.method !== "GET" || url.origin !== sw.location.origin || !SHELL.includes(url.pathname))
            return;
        event.respondWith(networkFirst(url.pathname));
    });
    /** Fresh file when the server answers, the stored copy when it does not (offline, or a 5xx from the proxy). */
    async function networkFirst(path) {
        const cache = await caches.open(CACHE);
        try {
            const response = await fetch(path, { cache: "no-cache" });
            if (response.ok) {
                await cache.put(path, response.clone());
                return response;
            }
            return (await cache.match(path)) ?? response;
        }
        catch (error) {
            const stored = await cache.match(path);
            if (stored)
                return stored;
            throw error;
        }
    }
})();

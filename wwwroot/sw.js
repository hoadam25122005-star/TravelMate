const version = "travel-v1";
const assets = [
  "/",
  "/style.css",
  "/app.mjs",
  "/domain.mjs",
  "/lucide.min.js",
  "/bay.jpg",
  "/lake.jpg",
  "/city.jpg",
  ...["latin", "latin-ext", "vietnamese"].map(
    (x) => "/manrope-" + x + "-wght-normal.woff2",
  ),
];
self.addEventListener("install", (e) =>
  e.waitUntil(
    caches
      .open(version)
      .then((c) => c.addAll(assets))
      .then(() => self.skipWaiting()),
  ),
);
self.addEventListener("activate", (e) => e.waitUntil(self.clients.claim()));
self.addEventListener("fetch", (e) => {
  const u = new URL(e.request.url);
  if (u.origin === location.origin && assets.includes(u.pathname))
    e.respondWith(fetch(e.request).catch(() => caches.match(u.pathname)));
});

const SHELL = 'travelmate-shell-v1';
const ASSETS = ['/', '/styles.css', '/app.js', '/ui.js'];

self.addEventListener('install', event => {
  event.waitUntil(caches.open(SHELL).then(cache => cache.addAll(ASSETS)).then(() => self.skipWaiting()));
});
self.addEventListener('activate', event => {
  event.waitUntil(caches.keys().then(keys => Promise.all(keys
    .filter(key => key.startsWith('travelmate-shell-') && key !== SHELL)
    .map(key => caches.delete(key)))).then(() => self.clients.claim()));
});
self.addEventListener('fetch', event => {
  const url = new URL(event.request.url);
  if (event.request.method !== 'GET' || url.origin !== location.origin ||
      (event.request.mode !== 'navigate' && !ASSETS.includes(url.pathname))) return;
  if (url.pathname.startsWith('/api/') || url.pathname === '/health') return;
  event.respondWith(fetch(event.request).then(async response => {
    const key = event.request.mode === 'navigate' ? '/' : url.pathname;
    if (response.ok) await (await caches.open(SHELL)).put(key, response.clone());
    return response;
  }).catch(() => caches.match(event.request.mode === 'navigate' ? '/' : url.pathname)));
});

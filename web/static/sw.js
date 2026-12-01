"use strict";
// Guarda la app para que se abra aunque falle la red un momento. Primero la red, así siempre llega la última versión.
// Las preguntas (/api) nunca se guardan.
const CACHE = "eii-chron-web-6";
const PIEZAS = ["/", "/estilo.css", "/app.js", "/cuaderno.js", "/consulta.js", "/manifest.webmanifest", "/icono-180.png", "/icono-192.png", "/icono-512.png"];

self.addEventListener("install", (evento) => {
  evento.waitUntil(caches.open(CACHE).then((cache) => cache.addAll(PIEZAS)).then(() => self.skipWaiting()));
});

self.addEventListener("activate", (evento) => {
  evento.waitUntil(caches.keys()
    .then((nombres) => Promise.all(nombres.filter((n) => n !== CACHE).map((n) => caches.delete(n))))
    .then(() => self.clients.claim()));
});

self.addEventListener("fetch", (evento) => {
  const url = new URL(evento.request.url);
  if (evento.request.method !== "GET" || url.origin !== self.location.origin || url.pathname.startsWith("/api/")) return;
  evento.respondWith(fetch(evento.request).then((respuesta) => {
    if (respuesta.ok) {
      const copia = respuesta.clone();
      caches.open(CACHE).then((cache) => cache.put(evento.request, copia));
    }
    return respuesta;
  }).catch(() => caches.match(evento.request)));
});

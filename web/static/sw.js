"use strict";
// Guarda la app para que se abra aunque falle la red un momento. Primero la red, así siempre llega la última versión.
// Las preguntas (/api) nunca se guardan.
const CACHE = "eii-chron-web-11";
const PIEZAS = ["/", "/estilo.css", "/app.js", "/sinconexion.js", "/cuaderno.js", "/consulta.js", "/diario.js", "/hoy.js", "/manifest.webmanifest", "/icono-180.png", "/icono-192.png", "/icono-512.png"];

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

// Recordatorios: el servidor manda el aviso cifrado y aquí se enseña. Al tocarlo se abre la app.
self.addEventListener("push", (evento) => {
  let datos = {};
  try { datos = evento.data ? evento.data.json() : {}; } catch { datos = { body: evento.data ? evento.data.text() : "" }; }
  evento.waitUntil(self.registration.showNotification(datos.title || "Consulta de salud", {
    body: datos.body || "", tag: datos.tag, icon: "/icono-192.png", badge: "/icono-192.png", data: { url: datos.url || "/" },
  }));
});

self.addEventListener("notificationclick", (evento) => {
  evento.notification.close();
  evento.waitUntil(self.clients.matchAll({ type: "window", includeUncontrolled: true }).then((ventanas) => {
    for (const ventana of ventanas) if ("focus" in ventana) return ventana.focus();
    return self.clients.openWindow(evento.notification.data?.url || "/");
  }));
});

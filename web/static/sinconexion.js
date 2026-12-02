"use strict";

// Sin conexión: cada cuaderno se guarda también en este teléfono. Si no hay conexión con el servidor, los cambios se
// quedan aquí y se suben solos al volver, mezclados con lo que otro equipo haya guardado mientras tanto (como hace la
// app de Windows). Las fotos y los PDF de los informes sí necesitan conexión.
//
// Copia de un cuaderno: { version, base, cuaderno, pendiente }. «base» es lo último que se supo del servidor y
// «cuaderno» lo que se ve en el teléfono; si hay cambios sin subir, pendiente es true.

const LISTAS_CUADERNO = ["Readings", "Reports", "Topics", "Timeline", "Daily", "Medications"];
const CLAVE_COPIA = "eii-chron-cuaderno-v1:";

function completo(cuaderno) {
  const c = { Readings: [], Reports: [], Topics: [], Timeline: [], Consultation: "", Daily: [], Medications: [], ...(cuaderno || {}) };
  for (const nombre of LISTAS_CUADERNO) if (!Array.isArray(c[nombre])) c[nombre] = [];
  return c;
}

function leerCopia(area) {
  try {
    const c = JSON.parse(localStorage.getItem(CLAVE_COPIA + area) || "null");
    if (c && Number.isInteger(c.version) && c.base && c.cuaderno)
      return { version: c.version, base: completo(c.base), cuaderno: completo(c.cuaderno), pendiente: c.pendiente === true };
  } catch { /* copia rota: como si no hubiera */ }
  return null;
}

/** Devuelve false si el teléfono no tiene espacio. */
function guardarCopia(area, copia) {
  try {
    localStorage.setItem(CLAVE_COPIA + area, JSON.stringify(copia));
    return true;
  } catch {
    return false;
  }
}

function borrarCopia(area) {
  try { localStorage.removeItem(CLAVE_COPIA + area); } catch { /* nada que borrar */ }
}

function alDia(version, cuaderno) {
  return { version, base: cuaderno, cuaderno, pendiente: false };
}

function igualQue(a, b) { return a !== undefined && JSON.stringify(a) === JSON.stringify(b); }

/**
 * Los cambios hechos en el teléfono (de «base» a «local») aplicados sobre lo que hay ahora en el servidor.
 * Lo añadido o cambiado aquí gana; lo borrado aquí se borra; lo demás queda como esté en el servidor.
 */
function fusionar(base, local, servidor) {
  base = completo(base); local = completo(local);
  const resultado = completo(structuredClone(servidor));
  const cambiados = {};
  for (const nombre of LISTAS_CUADERNO) {
    const antes = new Map(base[nombre].map((x) => [x.Id, x]));
    const ahora = new Set(local[nombre].map((x) => x.Id));
    let lista = resultado[nombre].filter((x) => !(antes.has(x.Id) && !ahora.has(x.Id)));
    cambiados[nombre] = new Set();
    for (const x of local[nombre]) {
      const previo = antes.get(x.Id);
      if (igualQue(previo, x)) continue; // sin tocar en el teléfono
      cambiados[nombre].add(x.Id);
      const i = lista.findIndex((y) => y.Id === x.Id);
      if (i >= 0) lista[i] = structuredClone(x);
      else if (!previo || nombre !== "Reports") lista.push(structuredClone(x)); // un informe borrado en otro equipo no vuelve
    }
    resultado[nombre] = lista;
  }
  if ((local.Consultation || "") !== (base.Consultation || "")) resultado.Consultation = local.Consultation;
  // Un solo día de diario por fecha: si se apuntó el mismo día aquí y en otro equipo, gana el del teléfono.
  const porFecha = new Map();
  for (const d of resultado.Daily) if (!porFecha.has(d.Date) || cambiados.Daily.has(d.Id)) porFecha.set(d.Date, d);
  resultado.Daily = resultado.Daily.filter((d) => porFecha.get(d.Date) === d);
  // Lo que apuntaba a un informe o una ficha borrados en otro equipo se queda sin enlace.
  const informes = new Set(resultado.Reports.map((r) => r.Id));
  const fichas = new Set(resultado.Topics.map((t) => t.Id));
  for (const r of resultado.Readings) if (r.ReportId && !informes.has(r.ReportId)) { r.ReportId = null; r.Page = null; }
  for (const r of resultado.Reports) if (r.TopicId && !fichas.has(r.TopicId)) r.TopicId = null;
  return resultado;
}

// ---------- Marcas de «Tomada» sin conexión ----------

const CLAVE_TOMAS_PENDIENTES = "eii-chron-tomas-pendientes-v1";

function tomasPendientes() {
  try {
    const lista = JSON.parse(localStorage.getItem(CLAVE_TOMAS_PENDIENTES) || "[]");
    return Array.isArray(lista) ? lista.filter((t) => t && typeof t.dia === "string" && typeof t.clave === "string") : [];
  } catch { return []; }
}

function apuntarTomaPendiente(dia, clave, tomada) {
  const lista = tomasPendientes().filter((t) => !(t.dia === dia && t.clave === clave));
  lista.push({ dia, clave, tomada });
  try { localStorage.setItem(CLAVE_TOMAS_PENDIENTES, JSON.stringify(lista.slice(-200))); } catch { /* sin espacio */ }
}

function quitarTomaPendiente(t) {
  const lista = tomasPendientes().filter((x) => !(x.dia === t.dia && x.clave === t.clave && x.tomada === t.tomada));
  try { localStorage.setItem(CLAVE_TOMAS_PENDIENTES, JSON.stringify(lista)); } catch { /* sin espacio */ }
}

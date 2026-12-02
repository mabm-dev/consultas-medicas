"use strict";

// «Hoy»: lo primero al abrir la app. Las tomas de hoy de todos los cuadernos, las próximas citas, el diario de hoy del
// cuaderno elegido y accesos rápidos. Las marcas de «Tomada» se guardan en el servidor (y en el teléfono; sin conexión,
// se suben después).
// Usa el, fecha, hoy, $, estado, mostrarVista, nombreCuaderno y avisosPosibles/suscripcionActual de los otros ficheros.

const CUADERNOS_HOY = { "eii-chron": "EII-Chron", "epoc": "EPOC", "hipoacusia": "Hipoacusia" };
const CLAVE_TOMAS = "eii-chron-tomas-v1";

function tomasMarcadas() {
  try {
    const datos = JSON.parse(localStorage.getItem(CLAVE_TOMAS) || "{}");
    return datos && typeof datos === "object" ? datos : {};
  } catch { return {}; }
}

/** Las marcas de hoy: las del servidor (compartidas con el resumen semanal) o, sin conexión, las del teléfono. */
async function tomasDeHoy() {
  await subirTomasPendientes();
  try {
    const respuesta = await fetch(`/api/tomas?dia=${hoy()}`, { cache: "no-store" });
    if (respuesta.ok) {
      const marcadas = new Set((await respuesta.json()).tomadas);
      for (const t of tomasPendientes()) if (t.dia === hoy()) { if (t.tomada) marcadas.add(t.clave); else marcadas.delete(t.clave); }
      return marcadas;
    }
  } catch { /* sin conexión */ }
  return new Set(tomasMarcadas()[hoy()] || []);
}

async function guardarToma(clave, tomada) {
  const dia = hoy();
  marcarToma(clave, tomada);
  try { await llamar("/api/tomas", { dia, clave, tomada }); }
  catch (error) { if (error.sinConexion) apuntarTomaPendiente(dia, clave, tomada); }
}

/** Las marcas hechas sin conexión se suben en orden; las que el servidor rechaza se descartan. */
async function subirTomasPendientes() {
  for (const t of tomasPendientes()) {
    try { await llamar("/api/tomas", { dia: t.dia, clave: t.clave, tomada: t.tomada }); }
    catch (error) { if (error.sinConexion) return; }
    quitarTomaPendiente(t);
  }
}

function marcarToma(clave, tomada) {
  const datos = tomasMarcadas();
  const dia = hoy();
  const lista = new Set(datos[dia] || []);
  if (tomada) lista.add(clave); else lista.delete(clave);
  // Solo se guardan los últimos días.
  const limite = new Date(); limite.setDate(limite.getDate() - 7);
  const nuevos = {};
  for (const [d, claves] of Object.entries(datos)) if (d >= limite.toLocaleDateString("sv")) nuevos[d] = claves;
  nuevos[dia] = [...lista];
  try { localStorage.setItem(CLAVE_TOMAS, JSON.stringify(nuevos)); } catch { /* sin espacio: no pasa nada */ }
}

/** Los tres cuadernos al día (subiendo antes lo pendiente) o, sin conexión, las copias del teléfono. */
async function leerCuadernos() {
  const resultado = {};
  let sinConexion = false;
  await Promise.all(Object.keys(CUADERNOS_HOY).map(async (area) => {
    try {
      const r = await cuadernoAlDia(area);
      resultado[area] = r.copia.cuaderno;
      if (r.sinConexion) sinConexion = true;
      if (datosCuaderno && datosCuaderno.area === area && !guardando) ponerCuaderno(area, r.copia);
    } catch (error) {
      if (error.copia) resultado[area] = error.copia.cuaderno;
      if (error.sinConexion) sinConexion = true;
    }
  }));
  return { cuadernos: resultado, sinConexion };
}

function horaAhora() {
  const ahora = new Date();
  return `${String(ahora.getHours()).padStart(2, "0")}:${String(ahora.getMinutes()).padStart(2, "0")}`;
}

function irA(vista, subparte) {
  if (subparte) parte = subparte;
  mostrarVista(vista);
}

async function pintarHoy() {
  const zona = $("contenido-hoy");
  const dia = hoy();
  const saludo = new Date().getHours() < 13 ? "Buenos días" : new Date().getHours() < 21 ? "Buenas tardes" : "Buenas noches";
  $("saludo-hoy").textContent = saludo;
  $("fecha-hoy").textContent = new Date().toLocaleDateString("es-ES", { weekday: "long", day: "numeric", month: "long" });
  zona.replaceChildren(el("p", { clase: "nota", texto: "Cargando…" }));
  const { cuadernos, sinConexion } = await leerCuadernos();
  zona.replaceChildren();
  if (Object.keys(cuadernos).length === 0) {
    zona.append(el("div", { clase: "tarjeta" }, el("p", { texto: "No hay conexión con el servidor. Comprueba que Tailscale está activado." }),
      el("button", { clase: "boton secundario", type: "button", texto: "Volver a intentar", onclick: pintarHoy })));
    return;
  }
  if (sinConexion)
    zona.append(el("p", { clase: "nota aviso-sin-conexion", role: "status" },
      "Sin conexión: ves lo guardado en este iPhone. Lo que apuntes se subirá solo cuando vuelva. ",
      el("button", { clase: "enlace", type: "button", texto: "Volver a intentar", onclick: pintarHoy })));

  // Tomas de hoy, de todos los cuadernos.
  const marcadas = await tomasDeHoy();
  const tomas = [];
  for (const [area, c] of Object.entries(cuadernos))
    for (const m of c.Medications || [])
      if ((!m.Start || m.Start <= dia) && (!m.End || m.End >= dia))
        for (const hora of m.Times || []) tomas.push({ area, m, hora, clave: `${m.Id}|${hora}` });
  tomas.sort((a, b) => a.hora.localeCompare(b.hora));
  const ahora = horaAhora();
  if (tomas.length) {
    const lista = el("div", { clase: "tomas" });
    const hechas = tomas.filter((t) => marcadas.has(t.clave)).length;
    for (const t of tomas) {
      const tomada = marcadas.has(t.clave);
      const tarde = !tomada && t.hora <= ahora;
      const boton = el("button", { type: "button", clase: `boton ${tomada ? "secundario" : "principal"} toma-boton`,
        texto: tomada ? "Tomada ✓" : "Tomada", "aria-pressed": tomada ? "true" : "false",
        onclick: async () => { boton.disabled = true; await guardarToma(t.clave, !tomada); pintarHoy(); } });
      lista.append(el("div", { clase: `toma${tomada ? " hecha" : ""}${tarde ? " tarde" : ""}` },
        el("span", { clase: "toma-hora", texto: t.hora }),
        el("span", { clase: "toma-nombre" }, el("strong", { texto: t.m.Name }), t.m.Dose ? ` · ${t.m.Dose}` : "",
          tarde ? el("span", { clase: "toma-aviso", texto: " · pendiente" }) : null),
        boton));
    }
    zona.append(el("section", { clase: "tarjeta" },
      el("h2", { clase: "titulo-tarjeta", texto: `Medicación de hoy · ${hechas} de ${tomas.length}` }), lista));
  }

  // Diario de hoy del cuaderno elegido.
  const area = estado.area in cuadernos ? estado.area : "eii-chron";
  const registro = (cuadernos[area]?.Daily || []).find((d) => d.Date === dia);
  if (registro) {
    const partes = [registro.Pain !== null ? `dolor ${registro.Pain}` : "", registro.Stools !== null ? `${registro.Stools} deposiciones` : "",
      registro.Blood ? "con sangre" : "", registro.Fatigue !== null ? `cansancio ${registro.Fatigue}` : ""].filter(Boolean).join(" · ");
    zona.append(el("section", { clase: "tarjeta" }, el("h2", { clase: "titulo-tarjeta", texto: "Diario de hoy ✓" }),
      el("p", { texto: partes || "Apuntado." }),
      el("button", { clase: "boton secundario pequeno", type: "button", texto: "Cambiarlo", onclick: () => irA("cuaderno", "diario") })));
  } else {
    zona.append(el("button", { clase: "boton principal grande-hoy", type: "button", texto: "Apuntar cómo estoy hoy",
      onclick: () => irA("cuaderno", "diario") }));
  }

  // Próximas citas, de todos los cuadernos.
  const citas = [];
  for (const [a, c] of Object.entries(cuadernos))
    for (const e of c.Timeline || []) if (e.Kind === "Cita" && e.Date >= dia) citas.push({ area: a, e });
  citas.sort((x, y) => x.e.Date.localeCompare(y.e.Date));
  if (citas.length) {
    const lista = el("ul", { clase: "valores" });
    for (const { area: a, e } of citas.slice(0, 3)) {
      const manana = new Date(); manana.setDate(manana.getDate() + 1);
      const cuando = e.Date === dia ? "Hoy" : e.Date === manana.toLocaleDateString("sv") ? "Mañana" : fecha(e.Date);
      lista.append(el("li", {}, el("span", {}, el("strong", { texto: cuando }), ` · ${e.Title}`),
        el("span", { clase: "nota", texto: CUADERNOS_HOY[a] })));
    }
    zona.append(el("section", { clase: "tarjeta" }, el("h2", { clase: "titulo-tarjeta", texto: "Próximas citas" }), lista));
  }

  // Accesos rápidos.
  zona.append(el("section", { clase: "accesos" },
    el("button", { clase: "boton secundario acceso", type: "button", texto: "💬 Preguntar a la IA", onclick: () => irA("preguntar") }),
    el("button", { clase: "boton secundario acceso", type: "button", texto: "📷 Foto de un informe", onclick: () => irA("cuaderno", "informes") }),
    el("button", { clase: "boton secundario acceso", type: "button", texto: "🩺 Preparar la consulta", onclick: () => irA("cuaderno", "consulta") }),
    el("button", { clase: "boton secundario acceso", type: "button", texto: "💊 Medicación", onclick: () => irA("cuaderno", "medicacion") })));

  // Si los avisos no están activados, se recuerda.
  if (tomas.some((t) => t.m.Remind) || citas.length) {
    let activados = false;
    try { activados = avisosPosibles() && Notification.permission === "granted" && Boolean(await suscripcionActual()); } catch { /* sin avisos */ }
    if (!activados) zona.append(el("p", { clase: "nota" }, "Los recordatorios no están activados en este iPhone. ",
      el("button", { clase: "enlace", type: "button", texto: "Activarlos", onclick: () => irA("cuaderno", "medicacion") })));
  }
}

window.abrirHoy = pintarHoy;

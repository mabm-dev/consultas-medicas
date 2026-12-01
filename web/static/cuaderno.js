"use strict";

// Mi cuaderno: resultados con gráfica, informes (foto o PDF) y línea de tiempo. Se guarda cifrado en el servidor,
// en el mismo formato que el cuaderno de la app de Windows. Usa $, estado, llamar y mostrarEstado de app.js.

const TIPOS_INFORME = {
  "eii-chron": ["Analítica", "Colonoscopia", "Biopsia", "Ecografía", "Resonancia", "Otro"],
  "epoc": ["Espirometría", "Oximetría", "Gasometría", "Prueba de marcha", "Radiografía", "Analítica", "Otro"],
  "hipoacusia": ["Audiometría", "Timpanometría", "Logoaudiometría", "Informe de audición", "Analítica", "Otro"],
};
const TIPOS_ANOTACION = ["Síntomas", "Cita", "Tratamiento", "Nota"];
const LADO_FOTO = 2400;

let datosCuaderno = null; // { area, version, cuaderno }
const PARTES = [["sub-resultados", "resultados"], ["sub-diario", "diario"], ["sub-medicacion", "medicacion"], ["sub-informes", "informes"], ["sub-linea", "linea"], ["sub-idi", "idi"], ["sub-consulta", "consulta"]];
let parte = "resultados";
let guardando = false;

// ---------- Utilidades ----------

function el(etiqueta, propiedades = {}, ...hijos) {
  const nodo = document.createElement(etiqueta);
  for (const [clave, valor] of Object.entries(propiedades)) {
    if (clave === "clase") nodo.className = valor;
    else if (clave === "texto") nodo.textContent = valor;
    else if (clave.startsWith("on")) nodo.addEventListener(clave.slice(2), valor);
    else if (valor !== undefined && valor !== null && valor !== false) nodo.setAttribute(clave, valor === true ? "" : valor);
  }
  nodo.append(...hijos.filter((h) => h !== null && h !== undefined && h !== false));
  return nodo;
}

function hoy() { return new Date().toLocaleDateString("sv"); } // AAAA-MM-DD en hora local
function fecha(texto) {
  const [a, m, d] = texto.split("-").map(Number);
  return new Date(a, m - 1, d).toLocaleDateString("es-ES", { day: "numeric", month: "short", year: "numeric" });
}
function nuevoId() {
  if (crypto.randomUUID) return crypto.randomUUID();
  const b = crypto.getRandomValues(new Uint8Array(16));
  b[6] = (b[6] & 15) | 64; b[8] = (b[8] & 63) | 128;
  const h = [...b].map((x) => x.toString(16).padStart(2, "0")).join("");
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}
function avisar(texto, error = false) { mostrarEstado(texto, error, "estado-cuaderno"); }
function urlDocumento(id) { return `/api/documento?area=${encodeURIComponent(datosCuaderno.area)}&id=${id}`; }
function numero(valor) { return Number(valor).toLocaleString("es-ES", { maximumFractionDigits: 6 }); }
function valorTexto(r) { return r.ReportedValue || `${r.Qualifier || ""}${numero(r.Value)}`; }

function campo(texto, control) {
  return el("label", { clase: "campo" }, el("span", { clase: "etiqueta-pequena", texto }), control);
}

// ---------- Cargar y guardar ----------

async function cargarCuaderno() {
  const area = estado.area;
  avisar("Cargando el cuaderno…");
  try {
    const respuesta = await fetch(`/api/cuaderno?area=${encodeURIComponent(area)}`, { cache: "no-store" });
    const datos = await respuesta.json();
    if (!respuesta.ok) throw new Error(datos.error || "No se pudo cargar el cuaderno.");
    if (estado.area !== area) return;
    datosCuaderno = { area, version: datos.version, cuaderno: { Daily: [], Medications: [], ...datos.cuaderno } };
    avisar("");
  } catch (error) {
    datosCuaderno = null;
    avisar(error.message.startsWith("No se") ? error.message : "No hay conexión con el servidor. Comprueba Tailscale.", true);
  }
  pintarCuaderno();
}

/** Aplica un cambio a una copia del cuaderno y la guarda. Si otro equipo guardó antes, recarga y avisa. */
async function cambiarCuaderno(cambio, hecho) {
  if (!datosCuaderno || guardando) return false;
  guardando = true;
  const copia = structuredClone(datosCuaderno.cuaderno);
  cambio(copia);
  avisar("Guardando…");
  try {
    const r = await llamar("/api/cuaderno", { area: datosCuaderno.area, version: datosCuaderno.version, cuaderno: copia });
    datosCuaderno.version = r.version;
    datosCuaderno.cuaderno = copia;
    avisar(hecho);
    pintarCuaderno();
    return true;
  } catch (error) {
    avisar(error.message, true);
    if (error.message.includes("otro equipo")) { guardando = false; await cargarCuaderno(); avisar(error.message, true); }
    return false;
  } finally {
    guardando = false;
  }
}

async function subirArchivo(id, blob, tipo) {
  let respuesta;
  try {
    respuesta = await fetch(urlDocumento(id), { method: "POST", headers: { "Content-Type": tipo }, body: blob });
  } catch {
    throw new Error("No se pudo subir el archivo. Comprueba la conexión.");
  }
  if (!respuesta.ok) {
    let texto = "No se pudo subir el archivo.";
    try { texto = (await respuesta.json()).error || texto; } catch { /* sin cuerpo */ }
    throw new Error(texto);
  }
}

/** Una foto del iPhone pasa a JPEG de como mucho 2.400 px: ocupa poco y se lee bien. */
function reducirFoto(archivo) {
  return new Promise((resolver, rechazar) => {
    const url = URL.createObjectURL(archivo);
    const imagen = new Image();
    imagen.onload = () => {
      const escala = Math.min(1, LADO_FOTO / Math.max(imagen.naturalWidth, imagen.naturalHeight));
      const lienzo = document.createElement("canvas");
      lienzo.width = Math.round(imagen.naturalWidth * escala);
      lienzo.height = Math.round(imagen.naturalHeight * escala);
      lienzo.getContext("2d").drawImage(imagen, 0, 0, lienzo.width, lienzo.height);
      URL.revokeObjectURL(url);
      lienzo.toBlob((blob) => blob ? resolver(blob) : rechazar(new Error("No se pudo preparar la foto.")), "image/jpeg", 0.85);
    };
    imagen.onerror = () => { URL.revokeObjectURL(url); rechazar(new Error("No se pudo abrir la foto.")); };
    imagen.src = url;
  });
}

// ---------- Pintar ----------

function pintarCuaderno() {
  for (const [id, nombre] of PARTES) {
    $(id).classList.toggle("activa", parte === nombre);
    $(id).setAttribute("aria-selected", parte === nombre ? "true" : "false");
  }
  const zona = $("contenido-cuaderno");
  zona.replaceChildren();
  if (!datosCuaderno || datosCuaderno.area !== estado.area) {
    zona.append(el("button", { clase: "boton secundario", type: "button", texto: "Volver a cargar", onclick: cargarCuaderno }));
    return;
  }
  if (parte === "resultados") pintarResultados(zona);
  else if (parte === "informes") pintarInformes(zona);
  else if (parte === "idi") pintarIdi(zona);
  else if (parte === "diario") pintarDiario(zona);
  else if (parte === "medicacion") pintarMedicacion(zona);
  else if (parte === "consulta") pintarConsulta(zona);
  else pintarLinea(zona);
}

/** La diferencia entre dos mediciones, con las reglas de Windows (DateComparison.cs), salvo que si ninguna de las dos
 *  tiene método se resta igualmente con un aviso: en el iPhone el método suele quedarse sin apuntar. */
function diferencia(antes, despues) {
  if (!antes.length || !despues.length) return { cambio: null, motivo: "Solo figura en una fecha." };
  if (antes.length !== 1 || despues.length !== 1) return { cambio: null, motivo: "Hay varias mediciones en una fecha." };
  const [a, b] = [antes[0], despues[0]];
  if (a.Unit !== b.Unit) return { cambio: null, motivo: "Unidades distintas." };
  const [ma, mb] = [(a.Method || "").trim().toLowerCase(), (b.Method || "").trim().toLowerCase()];
  if (Boolean(ma) !== Boolean(mb)) return { cambio: null, motivo: "Falta el método en una de las dos." };
  if (ma !== mb) return { cambio: null, motivo: "Métodos distintos." };
  if (a.Qualifier || b.Qualifier || a.ReportedValue || b.ReportedValue) return { cambio: null, motivo: "Uno de los valores es un límite." };
  return { cambio: Math.round((b.Value - a.Value) * 1e6) / 1e6, motivo: ma ? "" : "Método sin registrar: compáralo con cautela." };
}

function tarjetaComparar(resultados) {
  const dias = [...new Set(resultados.map((r) => r.Date))].sort().reverse();
  if (dias.length < 2) return null;
  const opciones = () => dias.map((d) => el("option", { value: d, texto: fecha(d) }));
  const primera = el("select", { "aria-label": "Fecha anterior" }, ...opciones());
  const segunda = el("select", { "aria-label": "Fecha posterior" }, ...opciones());
  primera.value = dias[1];
  segunda.value = dias[0];
  const tabla = el("div", { clase: "comparacion" });
  const pintar = () => {
    tabla.replaceChildren();
    const [desde, hasta] = [primera.value, segunda.value].sort();
    const marcadores = [...new Set(resultados.filter((r) => r.Date === desde || r.Date === hasta).map((r) => r.Marker.trim()))]
      .sort((x, y) => x.localeCompare(y, "es"));
    for (const m of marcadores) {
      const de = (d) => resultados.filter((r) => r.Date === d && r.Marker.trim().toLowerCase() === m.toLowerCase());
      const [a, b] = [de(desde), de(hasta)];
      const { cambio, motivo } = diferencia(a, b);
      const valor = (lista) => lista.length ? lista.map((r) => `${valorTexto(r)} ${r.Unit}`.trim()).join(" / ") : "—";
      const flecha = cambio === null ? "" : cambio > 0 ? "▲ " : cambio < 0 ? "▼ " : "= ";
      const unidad = (b[0] || a[0])?.Unit || "";
      tabla.append(el("div", { clase: "fila-comparacion" },
        el("strong", { texto: m }),
        el("span", { texto: `${valor(a)} → ${valor(b)}` }),
        el("span", { clase: cambio === null ? "nota" : "cambio", texto: cambio === null ? motivo
          : `${flecha}${cambio > 0 ? "+" : ""}${numero(cambio)} ${unidad}`.trim() + (motivo ? ` · ${motivo}` : "") })));
    }
    if (desde === hasta) tabla.prepend(el("p", { clase: "nota", texto: "Elige dos fechas distintas." }));
  };
  primera.addEventListener("change", pintar);
  segunda.addEventListener("change", pintar);
  pintar();
  return el("article", { clase: "tarjeta" }, el("h2", { clase: "titulo-tarjeta", texto: "Comparar dos fechas" }),
    el("div", { clase: "opciones" }, campo("Antes", primera), campo("Después", segunda)), tabla);
}

function pintarResultados(zona) {
  const resultados = datosCuaderno.cuaderno.Readings;
  const marcadores = [...new Set(resultados.map((r) => r.Marker))].sort((a, b) => a.localeCompare(b, "es"));
  const lista = el("datalist", { id: "lista-marcadores" }, ...marcadores.map((m) => el("option", { value: m })));
  const marcador = el("input", { list: "lista-marcadores", maxlength: "200", placeholder: "Por ejemplo: Calprotectina fecal", required: true });
  const valor = el("input", { inputmode: "decimal", maxlength: "20", placeholder: "210 o <5", required: true });
  const unidad = el("input", { maxlength: "50", placeholder: "µg/g" });
  const dia = el("input", { type: "date", value: hoy(), max: hoy(), required: true });
  const rango = el("input", { maxlength: "200", placeholder: "Opcional, por ejemplo 0–50" });
  const metodo = el("input", { maxlength: "200", placeholder: "Opcional: el que pone el informe o el laboratorio" });
  marcador.addEventListener("change", () => {
    const anterior = resultados.filter((r) => r.Marker.toLowerCase() === marcador.value.trim().toLowerCase()).at(-1);
    if (anterior && !unidad.value) unidad.value = anterior.Unit;
    if (anterior && !rango.value) rango.value = anterior.Range;
    if (anterior && !metodo.value && anterior.Method) metodo.value = anterior.Method;
  });
  const formulario = el("form", { clase: "tarjeta" },
    el("h2", { clase: "titulo-tarjeta", texto: "Apuntar un resultado" }), lista,
    campo("Prueba o marcador", marcador),
    el("div", { clase: "opciones" }, campo("Valor", valor), campo("Unidad", unidad)),
    campo("Fecha en que se realizó la prueba", dia), campo("Rango", rango), campo("Método o laboratorio", metodo),
    el("button", { clase: "boton principal", type: "submit", texto: "Guardar resultado" }));
  formulario.addEventListener("submit", async (evento) => {
    evento.preventDefault();
    const partes = valor.value.trim().replace(",", ".").match(/^([<>]=?)?\s*(\d+(\.\d+)?)$/);
    if (!marcador.value.trim() || !partes || !dia.value) return avisar("Escribe el marcador, un valor numérico (por ejemplo 210 o <5) y la fecha.", true);
    const nuevo = { Id: nuevoId(), Date: dia.value, Marker: marcador.value.trim(), Value: Number(partes[2]), Unit: unidad.value.trim(),
      Range: rango.value.trim(), ReportId: null, Page: null, Qualifier: partes[1] || null, ReportedValue: null,
      Method: metodo.value.trim() || null };
    if (await cambiarCuaderno((c) => c.Readings.push(nuevo), "Resultado guardado.")) window.scrollTo({ top: 0 });
  });
  zona.append(formulario);
  const comparar = tarjetaComparar(resultados);
  if (comparar) zona.append(comparar);

  const grupos = new Map();
  for (const r of resultados) {
    const clave = `${r.Marker.toLowerCase()}|${r.Unit}`;
    if (!grupos.has(clave)) grupos.set(clave, []);
    grupos.get(clave).push(r);
  }
  if (grupos.size === 0) {
    zona.append(el("p", { clase: "vacio", texto: "Aún no hay resultados. Apunta el primero arriba: por ejemplo, la calprotectina de tu última analítica." }));
    return;
  }
  const ordenados = [...grupos.values()].map((g) => g.sort((a, b) => a.Date.localeCompare(b.Date)))
    .sort((a, b) => b.at(-1).Date.localeCompare(a.at(-1).Date));
  for (const grupo of ordenados) {
    const ultimo = grupo.at(-1);
    const tarjeta = el("article", { clase: "tarjeta serie" },
      el("h2", { clase: "titulo-tarjeta", texto: ultimo.Marker }),
      el("p", { clase: "ultimo" }, el("strong", { texto: `${valorTexto(ultimo)} ${ultimo.Unit}`.trim() }),
        ` · ${fecha(ultimo.Date)}${ultimo.Range ? ` · rango ${ultimo.Range}` : ""}`));
    const exactos = grupo.filter((r) => !r.Qualifier && !r.ReportedValue);
    if (exactos.length >= 2) tarjeta.append(grafica(exactos));
    const filas = el("ul", { clase: "valores" });
    for (const r of [...grupo].reverse()) {
      filas.append(el("li", {},
        el("span", { texto: `${fecha(r.Date)} · ${valorTexto(r)} ${r.Unit}`.trim() }),
        el("button", { clase: "borrar", type: "button", "aria-label": `Borrar ${r.Marker} del ${fecha(r.Date)}`, texto: "×",
          onclick: () => borrar(() => cambiarCuaderno((c) => { c.Readings = c.Readings.filter((x) => x.Id !== r.Id); }, "Resultado borrado."),
            `¿Borrar el resultado de ${r.Marker} del ${fecha(r.Date)}?`) })));
    }
    tarjeta.append(filas);
    zona.append(tarjeta);
  }
}

/** Una gráfica sencilla en SVG: los puntos por fecha, con el primer y el último valor. */
function grafica(puntos) {
  const ancho = 320, alto = 130, margen = 18;
  const tiempos = puntos.map((p) => new Date(p.Date).getTime());
  const valores = puntos.map((p) => p.Value);
  const [t0, t1] = [Math.min(...tiempos), Math.max(...tiempos)];
  const [v0, v1] = [Math.min(...valores), Math.max(...valores)];
  const x = (t) => margen + (t1 === t0 ? 0.5 : (t - t0) / (t1 - t0)) * (ancho - 2 * margen);
  const y = (v) => alto - margen - (v1 === v0 ? 0.5 : (v - v0) / (v1 - v0)) * (alto - 2 * margen);
  const ns = "http://www.w3.org/2000/svg";
  const svg = document.createElementNS(ns, "svg");
  svg.setAttribute("viewBox", `0 0 ${ancho} ${alto}`);
  svg.setAttribute("class", "grafica");
  svg.setAttribute("role", "img");
  svg.setAttribute("aria-label", `Evolución: ${puntos.map((p) => `${fecha(p.Date)} ${numero(p.Value)}`).join(", ")}`);
  const linea = document.createElementNS(ns, "polyline");
  linea.setAttribute("points", puntos.map((p, i) => `${x(tiempos[i])},${y(p.Value)}`).join(" "));
  svg.append(linea);
  puntos.forEach((p, i) => {
    const punto = document.createElementNS(ns, "circle");
    punto.setAttribute("cx", x(tiempos[i]));
    punto.setAttribute("cy", y(p.Value));
    punto.setAttribute("r", 4);
    svg.append(punto);
    if (i === 0 || i === puntos.length - 1) {
      const texto = document.createElementNS(ns, "text");
      texto.setAttribute("x", x(tiempos[i]));
      texto.setAttribute("y", y(p.Value) > alto / 2 ? y(p.Value) - 8 : y(p.Value) + 16);
      texto.setAttribute("text-anchor", i === 0 ? "start" : "end");
      texto.textContent = numero(p.Value);
      svg.append(texto);
    }
  });
  return svg;
}

function pintarInformes(zona) {
  const titulo = el("input", { maxlength: "300", placeholder: "Por ejemplo: Analítica de diciembre", required: true });
  const tipo = el("select", {}, ...(TIPOS_INFORME[datosCuaderno.area] || ["Otro"]).map((t) => el("option", { value: t, texto: t })));
  const dia = el("input", { type: "date", value: hoy(), required: true });
  const notas = el("textarea", { rows: "2", maxlength: "20000", placeholder: "Opcional" });
  const archivo = el("input", { type: "file", accept: "image/*,application/pdf" });
  const formulario = el("form", { clase: "tarjeta" },
    el("h2", { clase: "titulo-tarjeta", texto: "Guardar un informe" }),
    campo("Título", titulo), campo("Tipo", tipo), campo("Fecha en que se realizó la prueba", dia),
    campo("Foto o PDF (puedes hacer la foto ahora)", archivo), campo("Notas", notas),
    el("button", { clase: "boton principal", type: "submit", texto: "Guardar informe" }));
  formulario.addEventListener("submit", async (evento) => {
    evento.preventDefault();
    if (!titulo.value.trim() || !dia.value) return avisar("Escribe un título y la fecha del informe.", true);
    const id = nuevoId();
    const informe = { Id: id, Date: dia.value, Title: titulo.value.trim(), Kind: tipo.value, Extension: "", Notes: notas.value.trim(),
      TopicId: null, Photos: null, Status: null, ExpectedDate: null, Laboratory: null, SourceUrl: null };
    const fichero = archivo.files[0];
    if (fichero) {
      const boton = formulario.querySelector("button[type=submit]");
      boton.disabled = true;
      try {
        if (fichero.type === "application/pdf" || fichero.name.toLowerCase().endsWith(".pdf")) {
          avisar("Subiendo el PDF…");
          await subirArchivo(id, fichero, "application/pdf");
          informe.Extension = ".pdf";
        } else {
          avisar("Preparando la foto…");
          const foto = await reducirFoto(fichero);
          const idFoto = nuevoId();
          avisar("Subiendo la foto…");
          await subirArchivo(idFoto, foto, "image/jpeg");
          informe.Photos = [{ Id: idFoto, Rotation: 0 }];
        }
      } catch (error) {
        boton.disabled = false;
        return avisar(error.message, true);
      }
      boton.disabled = false;
    }
    if (await cambiarCuaderno((c) => c.Reports.push(informe), "Informe guardado.")) window.scrollTo({ top: 0 });
  });
  zona.append(formulario);

  const informes = [...datosCuaderno.cuaderno.Reports].sort((a, b) => b.Date.localeCompare(a.Date));
  if (informes.length === 0) {
    zona.append(el("p", { clase: "vacio", texto: "Aún no hay informes. Puedes hacer una foto del papel o elegir un PDF." }));
    return;
  }
  for (const r of informes) {
    const tarjeta = el("article", { clase: "tarjeta informe" },
      el("div", { clase: "tipo", texto: `${fecha(r.Date)} · ${r.Kind}${r.Status ? ` · ${r.Status}` : ""}` }),
      el("h2", { clase: "titulo-tarjeta", texto: r.Title }),
      r.Notes ? el("p", { texto: r.Notes }) : null);
    for (const foto of r.Photos || [])
      tarjeta.append(el("a", { href: urlDocumento(foto.Id), target: "_blank", rel: "noopener" },
        el("img", { src: urlDocumento(foto.Id), alt: `Foto de ${r.Title}`, loading: "lazy", clase: `miniatura giro-${foto.Rotation || 0}` })));
    const acciones = el("div", { clase: "acciones" });
    if (r.Extension) acciones.append(el("a", { clase: "boton secundario pequeno", href: urlDocumento(r.Id), target: "_blank", rel: "noopener", texto: "Ver documento" }));
    const vinculados = datosCuaderno.cuaderno.Readings.filter((x) => x.ReportId === r.Id);
    acciones.append(el("button", { clase: "boton secundario pequeno", type: "button", texto: "Borrar",
      onclick: () => borrar(() => cambiarCuaderno((c) => {
        c.Reports = c.Reports.filter((x) => x.Id !== r.Id);
        c.Readings = c.Readings.map((x) => x.ReportId === r.Id ? { ...x, ReportId: null, Page: null } : x);
      }, "Informe borrado."), `¿Borrar el informe «${r.Title}» y su documento?` +
        (vinculados.length ? ` Sus ${vinculados.length} resultados se conservan.` : "")) }));
    tarjeta.append(acciones);
    zona.append(tarjeta);
  }
}

function pintarLinea(zona) {
  const dia = el("input", { type: "date", value: hoy(), required: true });
  const tipo = el("select", {}, ...TIPOS_ANOTACION.map((t) => el("option", { value: t, texto: t })));
  const titulo = el("input", { maxlength: "300", placeholder: "Por ejemplo: Cansancio por la tarde", required: true });
  const notas = el("textarea", { rows: "2", maxlength: "20000", placeholder: "Opcional. Puedes dictarlo con el micrófono del teclado." });
  const formulario = el("form", { clase: "tarjeta" },
    el("h2", { clase: "titulo-tarjeta", texto: "Anotar" }),
    el("div", { clase: "opciones" }, campo("Fecha", dia), campo("Tipo", tipo)),
    campo("Qué ha pasado", titulo), campo("Notas", notas),
    el("button", { clase: "boton principal", type: "submit", texto: "Guardar anotación" }));
  formulario.addEventListener("submit", async (evento) => {
    evento.preventDefault();
    if (!titulo.value.trim() || !dia.value) return avisar("Escribe qué ha pasado y la fecha.", true);
    const nueva = { Id: nuevoId(), Date: dia.value, Kind: tipo.value, Title: titulo.value.trim(), Notes: notas.value.trim() };
    if (await cambiarCuaderno((c) => c.Timeline.push(nueva), "Anotación guardada.")) window.scrollTo({ top: 0 });
  });
  zona.append(formulario);

  const entradas = [...datosCuaderno.cuaderno.Timeline].sort((a, b) => b.Date.localeCompare(a.Date));
  if (entradas.length === 0) {
    zona.append(el("p", { clase: "vacio", texto: "Aún no hay anotaciones. Apunta síntomas, citas o cambios de tratamiento para llevarlos a la consulta." }));
    return;
  }
  for (const e of entradas) {
    zona.append(el("article", { clase: "tarjeta anotacion" },
      el("div", { clase: "tipo", texto: `${fecha(e.Date)} · ${e.Kind}` }),
      el("h2", { clase: "titulo-tarjeta", texto: e.Title }),
      e.Notes ? el("p", { texto: e.Notes }) : null,
      el("div", { clase: "acciones" }, el("button", { clase: "boton secundario pequeno", type: "button", texto: "Borrar",
        onclick: () => borrar(() => cambiarCuaderno((c) => { c.Timeline = c.Timeline.filter((x) => x.Id !== e.Id); }, "Anotación borrada."),
          `¿Borrar la anotación «${e.Title}»?`) }))));
  }
}

function borrar(accion, pregunta) {
  if (confirm(pregunta)) accion();
}

// ---------- Arranque ----------

window.abrirCuaderno = () => {
  fichaEditando = null;
  medicamentoEditando = null;
  diaDiario = null;
  if (!datosCuaderno || datosCuaderno.area !== estado.area) cargarCuaderno();
  else pintarCuaderno();
};

document.addEventListener("DOMContentLoaded", () => {
  for (const [id, nombre] of PARTES)
    $(id).addEventListener("click", () => { parte = nombre; fichaEditando = null; medicamentoEditando = null; diaDiario = null; avisar(""); pintarCuaderno(); });
});

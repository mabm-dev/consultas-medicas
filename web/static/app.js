"use strict";

// Copia local con sincronización por cuaderno al abrir o guardar.
const CLAVE = "eii-chron-web-v1";
const $ = (id) => document.getElementById(id);

const estado = cargar();
let enCurso = null; // { area, id } de la conversación que espera respuesta

function cargar() {
  try {
    const datos = JSON.parse(localStorage.getItem(CLAVE) || "null");
    if (datos && typeof datos === "object" && datos.conversaciones) return datos;
  } catch { /* datos dañados: se empieza de cero */ }
  return { area: "eii-chron", conversaciones: {}, actual: {}, traducir: true };
}

function guardar() {
  try { localStorage.setItem(CLAVE, JSON.stringify(estado)); }
  catch { mostrarEstado("No se pudo guardar en este teléfono. Borra conversaciones antiguas.", true); }
}

function lista() {
  estado.conversaciones[estado.area] ||= [];
  return estado.conversaciones[estado.area];
}

function actual() {
  const todas = lista();
  let conversacion = todas.find((c) => c.id === estado.actual[estado.area]);
  if (!conversacion) {
    conversacion = todas.find((c) => !c.contexto && c.turnos.length === 0) || nueva(false);
  }
  return conversacion;
}

function nueva(pintarAhora = true) {
  const todas = lista();
  const vacia = todas.find((c) => !c.contexto && c.turnos.length === 0);
  const conversacion = vacia || { id: crypto.randomUUID?.() || String(Date.now()) + Math.random(), titulo: "Nueva conversación", actualizada: Date.now(), turnos: [] };
  if (!vacia) todas.push(conversacion);
  // Conservar también los hilos antiguos intercambiados con Windows.
  todas.sort((a, b) => b.actualizada - a.actualizada);
  if (!todas.includes(conversacion)) todas.unshift(conversacion);
  estado.actual[estado.area] = conversacion.id;
  guardar();
  if (pintarAhora) pintar();
  return conversacion;
}

function titulo(texto) {
  const lineas = texto.split("\n").map((l) => l.trim()).filter(Boolean);
  const base = lineas.length > 1 && lineas[0].startsWith("Explícame este estudio") ? lineas[1] : lineas[0] || texto;
  return base.length > 60 ? base.slice(0, 60).trimEnd() + "…" : base;
}

// ---------- Respuestas con formato: títulos, listas, **negrita** y `código`, sin HTML de la IA ----------

function enLinea(destino, texto) {
  for (const parte of texto.matchAll(/\*\*(.+?)\*\*|`([^`]+)`|[^*`]+|[*`]/g)) {
    if (parte[1] !== undefined) {
      const fuerte = document.createElement("strong");
      fuerte.textContent = parte[1];
      destino.append(fuerte);
    } else if (parte[2] !== undefined) {
      const codigo = document.createElement("code");
      codigo.textContent = parte[2];
      destino.append(codigo);
    } else destino.append(parte[0]);
  }
}

function formato(texto) {
  const caja = document.createDocumentFragment();
  let listaActual = null;
  for (const bruta of texto.replace(/\r\n/g, "\n").split("\n")) {
    const linea = bruta.trim();
    if (!linea || /^([-*_]\s*){3,}$/.test(linea) || /^\|[\s:|-]+\|?$/.test(linea)) { listaActual = null; continue; }
    const titulo = linea.match(/^(#{1,6})\s+(.*)$/);
    const vineta = linea.match(/^[-*•]\s+(.*)$/);
    const numero = linea.match(/^(\d{1,3})[.)]\s+(.*)$/);
    if (vineta || numero) {
      const tipo = vineta ? "UL" : "OL";
      if (!listaActual || listaActual.tagName !== tipo) {
        listaActual = document.createElement(tipo);
        if (numero) listaActual.start = Number(numero[1]);
        caja.append(listaActual);
      }
      const elemento = document.createElement("li");
      enLinea(elemento, vineta ? vineta[1] : numero[2]);
      listaActual.append(elemento);
      continue;
    }
    listaActual = null;
    let bloque;
    if (titulo) {
      bloque = document.createElement(titulo[1].length <= 2 ? "h2" : "h3");
      enLinea(bloque, titulo[2].replace(/\*\*/g, ""));
    } else if (linea.startsWith(">")) {
      bloque = document.createElement("blockquote");
      enLinea(bloque, linea.replace(/^>\s*/, ""));
    } else {
      bloque = document.createElement("p");
      enLinea(bloque, linea);
    }
    caja.append(bloque);
  }
  return caja;
}

// ---------- Pantalla de preguntas ----------

function mensaje(clase, quien, contenido) {
  const caja = document.createElement("article");
  caja.className = "mensaje " + clase;
  const etiqueta = document.createElement("span");
  etiqueta.className = "quien";
  etiqueta.textContent = quien;
  caja.append(etiqueta, contenido);
  return caja;
}

function pintar() {
  if (leyendo) pararLectura();
  const conversacion = actual();
  const zona = $("conversacion");
  zona.replaceChildren();
  if (conversacion.contexto) zona.append(mensaje("ia", "Resumen anterior", formato(conversacion.contexto)));
  if (conversacion.turnos.length === 0) {
    const vacio = document.createElement("p");
    vacio.className = "vacio";
    vacio.textContent = "Pregunta lo que quieras sobre " + nombreCuaderno() + ": un análisis, un informe, un tratamiento o un estudio. " +
      "Para dictar, toca el micrófono del teclado.";
    zona.append(vacio);
  }
  conversacion.turnos.forEach((turno, indice) => {
    const pregunta = document.createElement("div");
    pregunta.textContent = turno.pregunta.length > 700 ? turno.pregunta.slice(0, 700).trimEnd() + "…" : turno.pregunta;
    zona.append(mensaje("tuyo", "Tú", pregunta));
    if (turno.respuesta) {
      const respuesta = formato(turno.respuesta);
      const contenido = document.createElement("div");
      contenido.append(respuesta, accionesRespuesta(turno));
      zona.append(mensaje("ia", "Respuesta de la IA", contenido));
    } else if (!(enCurso && enCurso.id === conversacion.id && indice === conversacion.turnos.length - 1)) {
      const reintentar = document.createElement("button");
      reintentar.className = "boton secundario pequeno";
      reintentar.type = "button";
      reintentar.textContent = "Volver a preguntar";
      reintentar.addEventListener("click", () => enviar(null));
      const caja = document.createElement("div");
      caja.append("Sin respuesta. ", reintentar);
      zona.append(mensaje("ia", "Respuesta de la IA", caja));
    }
  });
  const esperando = Boolean(enCurso);
  if (conversacion.resumen) zona.append(mensaje("ia", "Conversación cerrada", formato(conversacion.resumen)));
  $("nueva").textContent = conversacion.resumen ? "Continuar con resumen" : "Nueva conversación";
  $("borrar-chat").hidden = esperando || (!conversacion.turnos.length && !conversacion.contexto);
  $("enviar").disabled = esperando || Boolean(conversacion.resumen);
  $("nueva").disabled = esperando;
  pintarContexto(conversacion);
  $("pregunta").disabled = Boolean(conversacion.resumen) || esperando && enCurso.id === conversacion.id;
  pintarAnteriores();
}

// ---------- Escuchar, enviar y tamaño de letra ----------

/** El texto de la respuesta sin marcas de formato, para leerlo en voz alta o enviarlo. */
function textoLlano(texto) {
  return texto.replace(/\r/g, "").split("\n")
    .map((l) => l.trim())
    .filter((l) => l && !/^([-*_]\s*){3,}$/.test(l) && !/^\|[\s:|-]+\|?$/.test(l) && !l.startsWith("[Respuesta cortada"))
    .map((l) => l.replace(/^#{1,6}\s+/, "").replace(/^[-*]\s+/, "• ").replace(/^>\s*/, "").replace(/\*\*(.+?)\*\*/g, "$1").replace(/`/g, ""))
    .join("\n");
}

let leyendo = null; // el botón de la respuesta que se está leyendo

function vozEspanola() {
  const voces = speechSynthesis.getVoices();
  return voces.find((v) => v.lang === "es-ES") || voces.find((v) => v.lang?.startsWith("es")) || null;
}

function pararLectura() {
  if (leyendo) leyendo.textContent = "Escuchar";
  leyendo = null;
  // En Safari, cancelar cuando no se lee nada puede dejar mudo el siguiente «speak»: solo si hace falta.
  if ("speechSynthesis" in window && (speechSynthesis.speaking || speechSynthesis.pending)) speechSynthesis.cancel();
}

function escuchar(boton, turno) {
  if (!("speechSynthesis" in window)) return mostrarEstado("Este teléfono no puede leer en voz alta.", true);
  const eraEste = leyendo === boton;
  pararLectura();
  if (eraEste) return; // segundo toque: parar
  // Por frases cortas, una detrás de otra: Safari corta las lecturas largas y a veces pierde las que van en cola.
  const frases = (textoLlano(turno.respuesta).replace(/^• /gm, "").match(/[^.!?\n]+[.!?]*/g) || [])
    .map((f) => f.trim()).filter(Boolean);
  if (frases.length === 0) return;
  const voz = vozEspanola();
  let empezo = false;
  leyendo = boton;
  boton.textContent = "Parar";
  const decir = (i) => {
    if (leyendo !== boton) return;
    if (i >= frases.length) { pararLectura(); return; }
    const parte = new SpeechSynthesisUtterance(frases[i]);
    parte.lang = "es-ES";
    if (voz) parte.voice = voz;
    parte.onstart = () => { empezo = true; };
    parte.onend = () => decir(i + 1);
    parte.onerror = (e) => {
      if (e.error === "canceled" || e.error === "interrupted") return;
      pararLectura();
      mostrarEstado("No se pudo leer en voz alta. Si el iPhone está en silencio, quítalo y vuelve a probar.", true);
    };
    speechSynthesis.speak(parte); // la primera, dentro del toque: iOS lo exige
  };
  decir(0);
  setTimeout(() => {
    if (leyendo === boton && !empezo)
      mostrarEstado("Si no oyes nada, quita el modo silencio del iPhone y sube el volumen.");
  }, 2500);
}

async function enviarRespuesta(turno) {
  const texto = "Pregunta: " + titulo(turno.pregunta) + "\n\n" + textoLlano(turno.respuesta);
  if (navigator.share) {
    try { await navigator.share({ title: "Consulta de salud", text: texto }); }
    catch { /* cancelado */ }
    return;
  }
  try {
    await navigator.clipboard.writeText(texto);
    mostrarEstado("Respuesta copiada. Pégala donde quieras.");
  } catch {
    mostrarEstado("No se pudo compartir desde este navegador.", true);
  }
}

function accionesRespuesta(turno) {
  const fila = document.createElement("div");
  fila.className = "acciones-respuesta";
  const oir = document.createElement("button");
  oir.type = "button";
  oir.className = "boton secundario pequeno";
  oir.textContent = "Escuchar";
  oir.addEventListener("click", () => escuchar(oir, turno));
  const enviarla = document.createElement("button");
  enviarla.type = "button";
  enviarla.className = "boton secundario pequeno";
  enviarla.textContent = "Enviar";
  enviarla.addEventListener("click", () => enviarRespuesta(turno));
  const guardarla = document.createElement("button");
  guardarla.type = "button";
  guardarla.className = "boton secundario pequeno";
  guardarla.textContent = "Guardar en I+D";
  guardarla.addEventListener("click", async () => {
    guardarla.disabled = true;
    const respuesta = turno.respuesta.replace(/\n*\[Respuesta cortada[^\]]*\]\s*$/, "").trim();
    const lineas = turno.pregunta.split("\n").map((l) => l.trim()).filter(Boolean);
    const deEstudio = lineas.length > 1 && lineas[0].startsWith("Explícame este estudio");
    const enlace = (turno.pregunta.match(/https:\/\/\S+/) || [""])[0];
    const texto = await window.guardarEnIdi({ Title: titulo(turno.pregunta).slice(0, 300), Status: "Resumida",
      Question: deEstudio ? "¿Qué aporta este estudio?" : turno.pregunta.slice(0, 5000), Findings: respuesta.slice(0, 50000),
      Source: enlace, ReviewedOn: hoy(), Population: null, OpenQuestions: null, AdvanceLinks: null }, (t) => t.Findings === respuesta);
    mostrarEstado(texto, !texto.startsWith("Guardado") && !texto.startsWith("Ya"));
    guardarla.disabled = false;
  });
  fila.append(oir, enviarla, guardarla);
  return fila;
}

const ESCALAS = [0.85, 1, 1.15, 1.3, 1.5];

function aplicarLetra() {
  const indice = Math.min(Math.max(estado.letra ?? 1, 0), ESCALAS.length - 1);
  estado.letra = indice;
  document.documentElement.style.setProperty("--escala", String(ESCALAS[indice]));
  $("letra-menos").disabled = indice === 0;
  $("letra-mas").disabled = indice === ESCALAS.length - 1;
}

function cambiarLetra(paso) {
  estado.letra = (estado.letra ?? 1) + paso;
  aplicarLetra();
  guardar();
}

const PRESUPUESTO = 24000;

function bytes(texto) { return new TextEncoder().encode(texto || "").length; }

/** Cuánto ocupa la conversación respecto a lo que la IA puede ver, como el «Contexto %» de Windows. */
function porcentajeContexto(conversacion) {
  const total = bytes(conversacion.contexto || "") + conversacion.turnos.reduce((suma, t) => suma + bytes(t.pregunta) + (t.respuesta ? bytes(t.respuesta) + 24 : 0), 0);
  return Math.min(100, Math.round(total * 100 / PRESUPUESTO));
}

function pintarContexto(conversacion) {
  const etiqueta = $("contexto");
  const porcentaje = porcentajeContexto(conversacion);
  etiqueta.textContent = `Contexto ${porcentaje} %`;
  etiqueta.classList.toggle("lleno", porcentaje >= 90);
  etiqueta.title = porcentaje >= 100
    ? "La conversación está llena: la IA ya no ve las primeras preguntas. Empieza una nueva."
    : "Lo que ocupa esta conversación de lo que la IA puede tener en cuenta.";
  $("aviso-lleno").hidden = porcentaje < 90;
  $("aviso-lleno").textContent = porcentaje >= 100
    ? "Esta conversación está llena: la IA ya no tiene en cuenta las primeras preguntas. Pulsa «Nueva conversación»."
    : "Esta conversación está casi llena. Para un tema nuevo, pulsa «Nueva conversación».";
}

function pintarAnteriores() {
  const caja = $("anteriores");
  caja.replaceChildren();
  const conTexto = lista().filter((c) => c.turnos.length > 0 || c.contexto).sort((a, b) => b.actualizada - a.actualizada);
  $("ver-anteriores").hidden = conTexto.length === 0;
  for (const c of conTexto) {
    const boton = document.createElement("button");
    boton.type = "button";
    boton.textContent = c.titulo;
    if (c.id === estado.actual[estado.area]) boton.className = "actual";
    boton.addEventListener("click", () => {
      if (enCurso) return;
      estado.actual[estado.area] = c.id;
      guardar();
      caja.hidden = true;
      pintar();
      window.scrollTo({ top: document.body.scrollHeight });
    });
    caja.append(boton);
  }
}

function mostrarEstado(texto, error = false, id = "estado") {
  const zona = $(id);
  zona.textContent = texto;
  zona.classList.toggle("error", error);
}

/** Un error con el código de la respuesta; sinConexion si no se llegó al servidor (o el servidor no está). */
function errorDeLlamada(texto, codigo, sinConexion = false) {
  const error = new Error(texto);
  error.codigo = codigo;
  error.sinConexion = sinConexion;
  return error;
}

async function llamar(ruta, cuerpo) {
  let respuesta;
  try {
    respuesta = await fetch(ruta, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(cuerpo) });
  } catch {
    throw errorDeLlamada("No hay conexión con el servidor. Comprueba que el iPhone tiene internet y Tailscale activado.", 0, true);
  }
  let datos = {};
  try { datos = await respuesta.json(); } catch { /* sin cuerpo */ }
  if (!respuesta.ok) throw errorDeLlamada(datos.error || "No se pudo completar. Prueba de nuevo.", respuesta.status,
    respuesta.status >= 500 && !datos.error);
  return datos;
}

/** Envía la pregunta escrita, o vuelve a enviar la última sin respuesta si texto es null. */
async function enviar(texto) {
  if (enCurso) return;
  const conversacion = actual();
  if (conversacion.resumen) return;
  if (texto !== null) {
    texto = texto.trim();
    if (!texto) return mostrarEstado("Escribe una pregunta.");
    const ultima = conversacion.turnos.at(-1);
    if (ultima && !ultima.respuesta) conversacion.turnos.pop(); // una pregunta sin respuesta se sustituye
    if (conversacion.turnos.length === 0) conversacion.titulo = titulo(texto);
    conversacion.turnos.push({ pregunta: texto, respuesta: null });
  }
  conversacion.actualizada = Date.now();
  guardar();
  const area = estado.area;
  enCurso = { area, id: conversacion.id };
  $("pregunta").value = "";
  mostrarEstado("Pensando la respuesta…");
  pintar();
  window.scrollTo({ top: document.body.scrollHeight, behavior: "smooth" });
  const mensajes = conversacion.turnos.flatMap((t) => t.respuesta
    ? [{ rol: "user", texto: t.pregunta }, { rol: "assistant", texto: t.respuesta }]
    : [{ rol: "user", texto: t.pregunta }]);
  if (conversacion.contexto) mensajes[0].texto = "Resumen anterior: " + conversacion.contexto + "\n" + mensajes[0].texto;
  try {
    const datos = await llamar("/api/preguntar", { area, mensajes, con_datos: estado.conDatos === true });
    conversacion.turnos.at(-1).respuesta = datos.respuesta;
    conversacion.actualizada = Date.now();
    guardar();
    mostrarEstado("");
  } catch (error) {
    mostrarEstado(error.message, true);
  } finally {
    enCurso = null;
    sincronizarChat(area);
    if (estado.area === area) pintar();
  }
}

function nombreCuaderno() {
  return $("cuaderno").selectedOptions[0]?.textContent || "EII-Chron";
}

// ---------- Estudios ----------

let ultimaBusqueda = null;

async function buscar(evento) {
  evento.preventDefault();
  const texto = $("busqueda").value.trim();
  if (!texto) return mostrarEstado("Escribe qué quieres buscar.", false, "estado-estudios");
  $("busqueda").blur();
  mostrarEstado("Buscando estudios…", false, "estado-estudios");
  $("resultados").replaceChildren();
  try {
    const datos = await llamar("/api/estudios", {
      texto, area: estado.area, tipo: $("tipo").value, recientes: $("orden").value === "recientes", traducir: estado.traducir !== false,
    });
    ultimaBusqueda = datos;
    pintarEstudios(datos);
  } catch (error) {
    mostrarEstado(error.message, true, "estado-estudios");
  }
}

function pintarEstudios(datos) {
  const encontrados = datos.estudios.length;
  mostrarEstado((encontrados === 0 ? "No hay estudios con resumen para esa búsqueda."
    : `${encontrados} de ${datos.total.toLocaleString("es-ES")} estudios con resumen.`) +
    (datos.buscado_como ? ` Buscado en inglés como «${datos.buscado_como}».` : ""), false, "estado-estudios");
  const zona = $("resultados");
  zona.replaceChildren();
  for (const estudio of datos.estudios) {
    const caja = document.createElement("article");
    caja.className = "estudio";
    const tipo = document.createElement("div");
    tipo.className = "tipo";
    tipo.textContent = [estudio.tipo, estudio.anio].filter(Boolean).join(" · ");
    const nombre = document.createElement("h2");
    nombre.textContent = estudio.titulo;
    const cita = document.createElement("p");
    cita.className = "cita";
    cita.textContent = [estudio.autores, estudio.revista, estudio.anio].filter(Boolean).join(" · ");
    const extracto = document.createElement("p");
    extracto.className = "extracto";
    extracto.textContent = estudio.resumen.length > 320 ? estudio.resumen.slice(0, 320).trimEnd() + "…" : estudio.resumen;
    const acciones = document.createElement("div");
    acciones.className = "acciones";
    const explicar = document.createElement("button");
    explicar.type = "button";
    explicar.className = "boton principal pequeno";
    explicar.textContent = "Explícamelo";
    explicar.addEventListener("click", () => explicarEstudio(estudio));
    const fuente = document.createElement("a");
    fuente.className = "boton secundario pequeno";
    fuente.href = estudio.enlace;
    fuente.target = "_blank";
    fuente.rel = "noopener noreferrer";
    fuente.textContent = "Leer fuente";
    const guardarlo = document.createElement("button");
    guardarlo.type = "button";
    guardarlo.className = "boton secundario pequeno";
    guardarlo.textContent = "Guardar en I+D";
    guardarlo.addEventListener("click", async () => {
      guardarlo.disabled = true;
      const cita = [estudio.autores, estudio.revista, estudio.anio].filter(Boolean).join(" · ");
      const texto = await window.guardarEnIdi({ Title: estudio.titulo.slice(0, 300), Status: "Pendiente", Question: "¿Qué aporta este estudio?",
        Findings: `${estudio.tipo} · ${cita}`, Source: estudio.enlace, ReviewedOn: null, Population: null, OpenQuestions: null, AdvanceLinks: null },
        (t) => t.Source === estudio.enlace);
      mostrarEstado(texto, !texto.startsWith("Guardado") && !texto.startsWith("Ya"), "estado-estudios");
      guardarlo.disabled = false;
    });
    acciones.append(explicar, fuente, guardarlo);
    caja.append(tipo, nombre, cita, extracto, acciones);
    zona.append(caja);
  }
}

function explicarEstudio(estudio) {
  if (enCurso) return mostrarEstado("Espera a que termine la respuesta en curso.", false, "estado-estudios");
  const cita = [estudio.autores, estudio.revista, estudio.anio].filter(Boolean).join(" · ");
  const texto = "Explícame este estudio en español sencillo. Dime qué investigaron, a quién estudiaron, qué encontraron y qué límites tiene." +
    " El resumen original completo está abajo: no hace falta abrir el enlace." +
    `\n\n${estudio.titulo}\n${cita}\nTipo: ${estudio.tipo}\n${estudio.enlace}\n\nResumen original:\n${estudio.resumen}`;
  nueva(false);
  mostrarVista("preguntar");
  enviar(texto);
}

// ---------- Navegación ----------

function mostrarVista(nombre) {
  for (const vista of ["hoy", "preguntar", "estudios", "cuaderno"]) {
    const activa = vista === nombre;
    $("vista-" + vista).hidden = !activa;
    $("pestana-" + vista).classList.toggle("activa", activa);
    if (activa) $("pestana-" + vista).setAttribute("aria-current", "page"); else $("pestana-" + vista).removeAttribute("aria-current");
  }
  if (nombre === "cuaderno" && window.abrirCuaderno) window.abrirCuaderno();
  if (nombre === "hoy" && window.abrirHoy) window.abrirHoy();
  window.scrollTo({ top: nombre === "preguntar" ? document.body.scrollHeight : 0 });
}

document.addEventListener("DOMContentLoaded", () => {
  instalarAreas(estado.areas || {});
  actualizarBiblioteca();
  $("crear-area").onclick = async () => {
    const nombre = prompt("Nombre de la enfermedad (hasta 60 caracteres)")?.trim();
    if (!nombre) return;
    try {
      const areas = await llamar("/api/areas", { names: [nombre] });
      instalarAreas(areas);
      guardar();
      const normalizar = s => s.normalize("NFKC").trim().replace(/\s+/gu, " ").toUpperCase();
      const clave = Object.keys(areas).find(k => normalizar(areas[k]) === normalizar(nombre));
      if (clave) {
        $("cuaderno").value = clave;
        $("cuaderno").dispatchEvent(new Event("change"));
      }
    } catch (e) { mostrarEstado(e.message, true, "estado-sync"); }
  };
  $("borrar-chat").onclick = () => {
    if (enCurso || !confirm("¿Borrar la conversación de todos los dispositivos sincronizados?")) return;
    const area = estado.area, id = actual().id;
    estado.bajas ||= {};
    (estado.bajas[area] ||= []).push(id);
    estado.conversaciones[area] = lista().filter(c => c.id !== id);
    delete estado.actual[area];
    guardar();
    pintar();
    sincronizarChat(area);
  };
  $("cuaderno").value = estado.area;
  $("cuaderno").addEventListener("change", () => {
    estado.area = $("cuaderno").value;
    sincronizarChat(estado.area);
    guardar();
    $("anteriores").hidden = true;
    mostrarEstado("");
    pintar();
    if (!$("vista-cuaderno").hidden && window.abrirCuaderno) window.abrirCuaderno();
    if (!$("vista-hoy").hidden && window.abrirHoy) window.abrirHoy();
  });
  $("con-datos").checked = estado.conDatos === true;
  $("con-datos").addEventListener("change", () => { estado.conDatos = $("con-datos").checked; guardar(); });
  $("pestana-cuaderno").addEventListener("click", () => mostrarVista("cuaderno"));
  $("pestana-hoy").addEventListener("click", () => mostrarVista("hoy"));
  $("formulario").addEventListener("submit", (e) => { e.preventDefault(); enviar($("pregunta").value); });
  $("nueva").addEventListener("click", () => {
    $("anteriores").hidden = true;
    const resumen = actual().resumen;
    const c = nueva(false);
    if (resumen) {
      c.contexto = resumen;
      c.actualizada = Date.now();
      guardar();
      sincronizarChat(estado.area);
    }
    pintar();
    $("pregunta").focus();
  });
  $("ver-anteriores").addEventListener("click", () => { $("anteriores").hidden = !$("anteriores").hidden; });
  $("buscador").addEventListener("submit", buscar);
  $("letra-mas").addEventListener("click", () => cambiarLetra(1));
  $("letra-menos").addEventListener("click", () => cambiarLetra(-1));
  aplicarLetra();
  $("pestana-preguntar").addEventListener("click", () => mostrarVista("preguntar"));
  $("pestana-estudios").addEventListener("click", () => mostrarVista("estudios"));
  pintar();
  if ("serviceWorker" in navigator) navigator.serviceWorker.register("/sw.js").catch(() => {});
  setTimeout(() => mostrarVista("hoy"), 0);
  document.addEventListener("visibilitychange", () => {
    if (document.visibilityState !== "visible") return;
    actualizarBiblioteca();
    if (!$("vista-hoy").hidden && window.abrirHoy) window.abrirHoy();
    else if (window.subirPendiente) window.subirPendiente();
  });
  window.addEventListener("online", () => { actualizarBiblioteca(); if (window.subirPendiente) window.subirPendiente(); });
});

// El catálogo contiene etiquetas. Solo se usan claves validadas por el servidor para identificar áreas.
function instalarAreas(areas) {
  estado.areas = { ...estado.areas, ...areas };
  for (const [clave, nombre] of Object.entries(estado.areas)) {
    if (!/^custom-[a-f0-9]{32}$/.test(clave) || CUADERNOS_HOY[clave]) continue;
    CUADERNOS_HOY[clave] = nombre;
    TIPOS_INFORME[clave] = ["Informe", "Analítica", "Prueba", "Imagen", "Otro"];
    $("cuaderno").add(new Option(nombre, clave));
  }
}

async function actualizarBiblioteca() {
  try {
    const antes = Object.keys(CUADERNOS_HOY).length;
    instalarAreas(await llamar("/api/areas", { names: Object.values(estado.areas || {}) }));
    guardar();
    if (antes !== Object.keys(CUADERNOS_HOY).length && !$("vista-hoy").hidden) window.abrirHoy();
    await Promise.all([...new Set([estado.area, ...Object.keys(estado.conversaciones)])].map(sincronizarChat));
  } catch {
    mostrarEstado("Enfermedades pendientes de sincronizar", true, "estado-sync");
  }
}

const pendientesChat = new Map();
const erroresChat = new Set();

function sincronizarChat(area) {
  const anterior = pendientesChat.get(area) || Promise.resolve();
  const tarea = anterior.then(() => intercambiarChat(area)).then(() => erroresChat.delete(area))
    .catch(() => erroresChat.add(area)).finally(() => {
      if (pendientesChat.get(area) === tarea) pendientesChat.delete(area);
      mostrarEstado(erroresChat.size ? "Chats pendientes de sincronizar" : "", true, "estado-sync");
    });
  pendientesChat.set(area, tarea);
  return tarea;
}

async function intercambiarChat(area) {
  if (enCurso?.area === area) return;
  const listaLocal = estado.conversaciones[area] ||= [];
  const control = (estado.control ||= {})[area] || { version: -1, vistos: {} };
  const threads = [];
  for (const c of listaLocal) {
    if (!c.turnos.length && !c.contexto) continue;
    if (!/^[0-9a-f-]{36}$/.test(c.id)) {
      if (estado.actual[area] === c.id) estado.actual[area] = c.id = nuevoId();
      else c.id = nuevoId();
    }
    if (control.vistos[c.id] === c.actualizada) continue;
    threads.push({ Id: c.id, Title: c.titulo, Updated: new Date(c.actualizada).toISOString(),
      Context: c.contexto || null, Summary: c.resumen || null,
      Turns: c.turnos.map(t => ({ Id: t.id ||= nuevoId(), Question: t.pregunta, Answer: t.respuesta })) });
  }
  guardar();
  const bajas = estado.bajas?.[area] || [];
  const foto = JSON.stringify([listaLocal, bajas]);
  const datos = await llamar("/api/chats", { area, version: control.version, threads, deleted: bajas });
  if (!datos.threads || enCurso?.area === area) return;
  if (foto !== JSON.stringify([estado.conversaciones[area], estado.bajas?.[area] || []])) {
    sincronizarChat(area);
    return;
  }
  const recibidos = datos.threads.map(c => ({ id: c.Id, titulo: c.Title, actualizada: Date.parse(c.Updated),
    contexto: c.Context, resumen: c.Summary,
    turnos: c.Turns.map(t => ({ id: t.Id, pregunta: t.Question, respuesta: t.Answer })) }));
  const vacias = listaLocal.filter(c => !c.turnos.length && !c.contexto && !datos.deleted.includes(c.id)
    && !recibidos.some(r => r.id === c.id));
  estado.conversaciones[area] = [...recibidos, ...vacias];
  estado.control[area] = { version: datos.version, vistos: Object.fromEntries(recibidos.map(c => [c.id, c.actualizada])) };
  if (estado.bajas) delete estado.bajas[area];
  if (!estado.conversaciones[area].some(c => c.id === estado.actual[area]) ||
      (recibidos.length && listaLocal.every(c => !c.turnos.length && !c.contexto) && !$("pregunta").value)) {
    estado.actual[area] = recibidos.sort((a,b) => b.actualizada - a.actualizada)[0]?.id;
  }
  guardar();
  if (area === estado.area) pintar();
}

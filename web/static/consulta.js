"use strict";

// I+D y Mi consulta en el cuaderno del iPhone, con el mismo formato que Windows (Topics y Consultation).
// Usa el, campo, fecha, hoy, nuevoId, avisar, cambiarCuaderno, cargarCuaderno, datosCuaderno de cuaderno.js
// y formato, titulo, textoLlano, mostrarEstado de app.js.

const ESTADOS_FICHA = ["Pendiente", "En revisión", "Resumida"];
let fichaEditando = null; // null: lista; "nueva" o el Id de la ficha en edición
let filtroFichas = "Todas";

// ---------- I+D ----------

function pintarIdi(zona) {
  if (fichaEditando) return pintarFormularioFicha(zona);
  const barra = el("div", { clase: "acciones" },
    el("button", { clase: "boton principal", type: "button", texto: "Nueva ficha", onclick: () => { fichaEditando = "nueva"; pintarCuaderno(); } }));
  const filtro = el("select", { "aria-label": "Estado de las fichas" },
    ...["Todas", ...ESTADOS_FICHA].map((e) => el("option", { value: e, texto: e })));
  filtro.value = filtroFichas;
  filtro.addEventListener("change", () => { filtroFichas = filtro.value; pintarCuaderno(); });
  zona.append(el("div", { clase: "tarjeta" }, barra, campo("Mostrar", filtro),
    el("p", { clase: "nota", texto: "Tus preguntas de investigación y lo que has leído. También puedes guardar aquí un estudio o una respuesta de la IA con «Guardar en I+D»." })));
  const fichas = datosCuaderno.cuaderno.Topics.filter((t) => filtroFichas === "Todas" || t.Status === filtroFichas)
    .sort((a, b) => (b.ReviewedOn || "").localeCompare(a.ReviewedOn || ""));
  if (fichas.length === 0) {
    zona.append(el("p", { clase: "vacio", texto: "No hay fichas en este estado." }));
    return;
  }
  for (const t of fichas) {
    const hallazgo = el("div", { clase: "hallazgo" });
    if (t.Findings) hallazgo.append(formato(t.Findings));
    const acciones = el("div", { clase: "acciones" },
      el("button", { clase: "boton secundario pequeno", type: "button", texto: "Editar", onclick: () => { fichaEditando = t.Id; pintarCuaderno(); window.scrollTo({ top: 0 }); } }));
    if (/^https:\/\//.test(t.Source || "")) acciones.append(el("a", { clase: "boton secundario pequeno", href: t.Source, target: "_blank", rel: "noopener noreferrer", texto: "Leer fuente" }));
    acciones.append(el("button", { clase: "boton secundario pequeno", type: "button", texto: "Borrar",
      onclick: () => borrar(() => cambiarCuaderno((c) => {
        c.Topics = c.Topics.filter((x) => x.Id !== t.Id);
        c.Reports = c.Reports.map((r) => r.TopicId === t.Id ? { ...r, TopicId: null } : r);
      }, "Ficha borrada."), `¿Borrar la ficha «${t.Title}»?`) }));
    zona.append(el("article", { clase: "tarjeta ficha" },
      el("div", { clase: "tipo", texto: t.Status + (t.ReviewedOn ? ` · revisada el ${fecha(t.ReviewedOn)}` : "") }),
      el("h2", { clase: "titulo-tarjeta", texto: t.Title }),
      t.Question ? el("p", { clase: "pregunta-ficha", texto: t.Question }) : null,
      t.Findings ? hallazgo : null,
      t.Population ? el("p", { clase: "nota", texto: "Población: " + t.Population }) : null,
      t.OpenQuestions ? el("p", { clase: "nota", texto: "Dudas abiertas: " + t.OpenQuestions }) : null,
      acciones));
  }
}

function pintarFormularioFicha(zona) {
  const previa = fichaEditando === "nueva" ? null : datosCuaderno.cuaderno.Topics.find((t) => t.Id === fichaEditando);
  if (fichaEditando !== "nueva" && !previa) { fichaEditando = null; return pintarIdi(zona); }
  const titulo = el("input", { maxlength: "300", value: previa?.Title || "", required: true });
  const pregunta = el("textarea", { rows: "2", maxlength: "5000" }); pregunta.value = previa?.Question || "";
  const estadoFicha = el("select", {}, ...ESTADOS_FICHA.map((e) => el("option", { value: e, texto: e })));
  estadoFicha.value = previa?.Status || ESTADOS_FICHA[0];
  const hallazgo = el("textarea", { rows: "5", maxlength: "50000" }); hallazgo.value = previa?.Findings || "";
  const poblacion = el("textarea", { rows: "2", maxlength: "5000" }); poblacion.value = previa?.Population || "";
  const dudas = el("textarea", { rows: "2", maxlength: "5000" }); dudas.value = previa?.OpenQuestions || "";
  const revisada = el("input", { type: "date", value: previa?.ReviewedOn || "" });
  const fuente = el("input", { type: "url", maxlength: "2000", placeholder: "https://…", value: previa?.Source || "" });
  const formulario = el("form", { clase: "tarjeta" },
    el("h2", { clase: "titulo-tarjeta", texto: previa ? "Editar ficha" : "Nueva ficha" }),
    campo("Título", titulo), campo("Pregunta", pregunta), campo("Estado", estadoFicha),
    campo("Hallazgo y límites", hallazgo), campo("Población estudiada", poblacion), campo("Dudas abiertas", dudas),
    campo("Fecha de revisión (opcional)", revisada), campo("Enlace a la fuente (opcional)", fuente),
    el("div", { clase: "acciones" },
      el("button", { clase: "boton principal", type: "submit", texto: "Guardar ficha" }),
      el("button", { clase: "boton secundario", type: "button", texto: "Cancelar", onclick: () => { fichaEditando = null; avisar(""); pintarCuaderno(); } })));
  formulario.addEventListener("submit", async (evento) => {
    evento.preventDefault();
    const enlace = fuente.value.trim();
    if (!titulo.value.trim()) return avisar("Escribe un título para la ficha.", true);
    if (enlace && !/^https:\/\/\S+$/.test(enlace)) return avisar("El enlace debe empezar por https://", true);
    const ficha = {
      Id: previa?.Id || nuevoId(), Title: titulo.value.trim(), Status: estadoFicha.value, Question: pregunta.value.trim(),
      Findings: hallazgo.value.trim(), Source: enlace, ReviewedOn: revisada.value || null,
      Population: poblacion.value.trim() || null, OpenQuestions: dudas.value.trim() || null, AdvanceLinks: previa?.AdvanceLinks ?? null,
    };
    const hecho = await cambiarCuaderno((c) => {
      const i = c.Topics.findIndex((t) => t.Id === ficha.Id);
      if (i >= 0) c.Topics[i] = ficha; else c.Topics.push(ficha);
    }, "Ficha guardada.");
    if (hecho) { fichaEditando = null; pintarCuaderno(); window.scrollTo({ top: 0 }); }
  });
  zona.append(formulario);
}

/** Guarda una ficha en I+D desde Estudios o desde una respuesta de la IA. Devuelve el texto para el aviso. */
window.guardarEnIdi = async (ficha, repetida) => {
  if (!datosCuaderno || datosCuaderno.area !== estado.area) await cargarCuaderno();
  if (!datosCuaderno || datosCuaderno.area !== estado.area) return "No se pudo abrir el cuaderno para guardar.";
  if (datosCuaderno.cuaderno.Topics.some(repetida)) return "Ya estaba guardado en I+D.";
  const hecho = await cambiarCuaderno((c) => c.Topics.push({ ...ficha, Id: nuevoId() }), "Guardado en I+D.");
  return hecho ? `Guardado en I+D de ${nombreCuaderno()}.` : ($("estado-cuaderno").textContent || "No se pudo guardar.");
};

// ---------- Mi consulta ----------

/** Lo guardado de una lectura, en texto llano y acotado, como en Windows. */
function hallazgoParaConsulta(t) {
  let texto = textoLlano(t.Findings || "").replace(/^• /gm, "- ");
  if (texto.length > 900) texto = texto.slice(0, 900).trimEnd() + "…";
  return t.Source ? `${texto}\nFuente: ${t.Source}` : texto;
}

function elementosConsulta() {
  const c = datosCuaderno.cuaderno;
  const informePorId = new Map(c.Reports.map((r) => [r.Id, r]));
  const porFecha = (a, b) => b.Date.localeCompare(a.Date);
  return [
    ...[...c.Readings].sort(porFecha).map((r) => {
      const informe = informePorId.get(r.ReportId);
      const detalles = [r.Range ? `Rango del informe: ${r.Range}` : "",
        informe ? `Informe: ${informe.Title}${r.Page ? `, pág. ${r.Page}` : ""}` : "", informe?.Laboratory || ""].filter(Boolean);
      return { grupo: "Resultados", titulo: `${fecha(r.Date)} · ${r.Marker} · ${valorTexto(r)} ${r.Unit}`.trim(), detalle: detalles.join(" · "), dia: r.Date };
    }),
    ...[...c.Reports].sort(porFecha).map((r) => ({ grupo: "Informes", titulo: `${fecha(r.Date)} · ${r.Title} · ${r.Kind}`, detalle: r.Laboratory || "", dia: r.Date })),
    ...[...c.Timeline].sort(porFecha).map((e) => ({ grupo: "Síntomas, citas y cambios", titulo: `${fecha(e.Date)} · ${e.Kind} · ${e.Title}`, detalle: e.Notes || "", dia: e.Date })),
    ...c.Topics.filter((t) => (t.Findings || "").trim()).map((t) => ({ grupo: "Lo que he leído", titulo: t.Title, detalle: hallazgoParaConsulta(t), dia: t.ReviewedOn })),
    ...(c.Medications || []).filter((m) => activoHoy(m)).map((m) => ({ grupo: "Medicación actual", titulo: [m.Name, m.Dose].filter(Boolean).join(" · "),
      detalle: [m.Schedule, m.Start ? `desde ${fecha(m.Start)}` : ""].filter(Boolean).join(" · "), dia: hoy() })),
    ...resumenDiario(c.Daily || []),
  ];
}

/** El diario de las últimas 4 semanas en una línea para el resumen de la consulta. */
function resumenDiario(dias) {
  const desde = new Date(); desde.setDate(desde.getDate() - 28);
  const limite = desde.toLocaleDateString("sv");
  const recientes = dias.filter((d) => d.Date >= limite);
  if (!recientes.length) return [];
  const media = (clave) => {
    const v = recientes.map((d) => d[clave]).filter((x) => x !== null && x !== undefined);
    return v.length ? (v.reduce((a, b) => a + b, 0) / v.length).toLocaleString("es-ES", { maximumFractionDigits: 1 }) : null;
  };
  const maximo = (clave) => {
    const v = recientes.map((d) => d[clave]).filter((x) => x !== null && x !== undefined);
    return v.length ? Math.max(...v) : null;
  };
  const partes = [media("Pain") !== null ? `dolor medio ${media("Pain")}/10 (máximo ${maximo("Pain")})` : "",
    media("Stools") !== null ? `${media("Stools")} deposiciones al día de media (máximo ${maximo("Stools")})` : "",
    `${recientes.filter((d) => d.Blood === true).length} días con sangre`,
    media("Fatigue") !== null ? `cansancio medio ${media("Fatigue")}/10` : "",
    media("Mood") !== null ? `ánimo medio ${media("Mood")}/10` : ""].filter(Boolean);
  const notas = recientes.filter((d) => d.Notes).slice(-5).map((d) => `${fecha(d.Date)}: ${d.Notes}`);
  return [{ grupo: "Diario de síntomas", titulo: `Últimas 4 semanas · ${recientes.length} días apuntados`,
    detalle: partes.join(" · ") + (notas.length ? "\n" + notas.join("\n") : ""), dia: hoy() }];
}

function pintarConsulta(zona) {
  const notas = el("textarea", { rows: "4", maxlength: "50000", placeholder: "Las preguntas que quieres hacer en la próxima visita. Puedes dictarlas con el micrófono del teclado." });
  notas.value = datosCuaderno.cuaderno.Consultation || "";
  zona.append(el("div", { clase: "tarjeta" },
    el("h2", { clase: "titulo-tarjeta", texto: "Preguntas y notas" }), notas,
    el("button", { clase: "boton principal", type: "button", texto: "Guardar notas",
      onclick: () => cambiarCuaderno((c) => { c.Consultation = notas.value; }, "Notas guardadas.") })));

  const elementos = elementosConsulta();
  const casillas = [];
  const lista = el("div", { clase: "lista-consulta" });
  let grupo = null;
  for (const e of elementos) {
    if (e.grupo !== grupo) { grupo = e.grupo; lista.append(el("h2", { clase: "grupo-consulta", texto: grupo })); }
    const casilla = el("input", { type: "checkbox" });
    casillas.push({ e, casilla });
    lista.append(el("label", { clase: "elemento-consulta" }, casilla, el("span", { texto: e.titulo })));
  }
  const desde = new Date(); desde.setMonth(desde.getMonth() - 3);
  const limite = desde.toLocaleDateString("sv");
  const elegidos = () => casillas.filter((x) => x.casilla.checked).map(({ e }) => ({ grupo: e.grupo, titulo: e.titulo, detalle: e.detalle }));

  const compartirPdf = async () => {
    const seleccion = elegidos();
    if (seleccion.length === 0 && !notas.value.trim()) return avisar("Marca algo o escribe una pregunta para el resumen.", true);
    avisar("Preparando el PDF…");
    try {
      const respuesta = await fetch("/api/consulta-pdf", { method: "POST", headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ area: datosCuaderno.area, fecha: fecha(hoy()), notas: notas.value, elementos: seleccion }) });
      if (!respuesta.ok) throw new Error((await respuesta.json().catch(() => ({}))).error || "No se pudo preparar el PDF.");
      const archivo = new File([await respuesta.blob()], `Resumen-consulta-${hoy()}.pdf`, { type: "application/pdf" });
      if (navigator.canShare?.({ files: [archivo] })) {
        try { await navigator.share({ files: [archivo], title: "Resumen para la consulta" }); } catch { /* cancelado */ }
        avisar("");
      } else {
        const url = URL.createObjectURL(archivo);
        window.open(url, "_blank");
        setTimeout(() => URL.revokeObjectURL(url), 60000);
        avisar("PDF abierto. Desde ahí puedes imprimirlo o guardarlo.");
      }
    } catch (error) {
      avisar(error.message || "No se pudo preparar el PDF.", true);
    }
  };
  const compartirTexto = async () => {
    const seleccion = elegidos();
    if (seleccion.length === 0 && !notas.value.trim()) return avisar("Marca algo o escribe una pregunta para el resumen.", true);
    let texto = `${nombreCuaderno()} · Resumen para consulta\n\n${notas.value.trim()}\n`;
    let actual = null;
    for (const e of seleccion) {
      if (e.grupo !== actual) { actual = e.grupo; texto += `\n${actual}\n`; }
      texto += `${e.titulo}\n${e.detalle ? e.detalle + "\n" : ""}`;
    }
    if (navigator.share) { try { await navigator.share({ title: "Resumen para la consulta", text: texto }); } catch { /* cancelado */ } }
    else { try { await navigator.clipboard.writeText(texto); avisar("Resumen copiado."); } catch { avisar("No se pudo compartir.", true); } }
  };

  zona.append(el("div", { clase: "tarjeta" },
    el("h2", { clase: "titulo-tarjeta", texto: "Qué llevar a la consulta" }),
    elementos.length === 0 ? el("p", { clase: "vacio", texto: "Aún no hay resultados, informes, anotaciones ni lecturas en este cuaderno." }) : null,
    elementos.length ? el("div", { clase: "acciones" },
      el("button", { clase: "boton secundario pequeno", type: "button", texto: "Marcar lo de los últimos 3 meses",
        onclick: () => casillas.forEach(({ e, casilla }) => { if (e.dia && e.dia >= limite) casilla.checked = true; }) }),
      el("button", { clase: "boton secundario pequeno", type: "button", texto: "Quitar marcas", onclick: () => casillas.forEach(({ casilla }) => { casilla.checked = false; }) })) : null,
    lista,
    el("div", { clase: "acciones" },
      el("button", { clase: "boton principal", type: "button", texto: "Compartir PDF", onclick: compartirPdf }),
      el("button", { clase: "boton secundario", type: "button", texto: "Compartir texto", onclick: compartirTexto }))));
}

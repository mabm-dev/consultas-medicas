"use strict";

// Diario de síntomas, medicación y avisos en el iPhone. Mismo formato que Windows (Daily y Medications del cuaderno).
// Usa el, campo, fecha, hoy, nuevoId, avisar, cambiarCuaderno, datosCuaderno, grafica, borrar de cuaderno.js.

let diaDiario = null; // la fecha que se está apuntando (por defecto, hoy)
let medicamentoEditando = null; // null, "nuevo" o el Id

// ---------- Diario ----------

function escala(nombre, valor, extremos) {
  const control = el("input", { type: "range", min: "0", max: "10", step: "1", value: String(valor ?? 0), "aria-label": nombre });
  const cifra = el("span", { clase: "cifra", texto: valor === null || valor === undefined ? "–" : String(valor) });
  let tocado = valor !== null && valor !== undefined;
  control.addEventListener("input", () => { tocado = true; cifra.textContent = control.value; });
  const caja = el("div", { clase: "escala" },
    el("div", { clase: "escala-cabecera" }, el("span", { clase: "etiqueta-pequena", texto: nombre }), cifra), control,
    el("div", { clase: "extremos" }, el("span", { texto: extremos[0] }), el("span", { texto: extremos[1] })));
  return { caja, valor: () => (tocado ? Number(control.value) : null) };
}

function pintarDiario(zona) {
  diaDiario = diaDiario || hoy();
  const registro = datosCuaderno.cuaderno.Daily.find((d) => d.Date === diaDiario);
  const dia = el("input", { type: "date", value: diaDiario, max: hoy() });
  dia.addEventListener("change", () => { if (dia.value) { diaDiario = dia.value; pintarCuaderno(); } });
  const dolor = escala("Dolor de tripa", registro?.Pain, ["0 nada", "10 muchísimo"]);
  const cansancio = escala("Cansancio", registro?.Fatigue, ["0 nada", "10 sin fuerzas"]);
  const animo = escala("Ánimo", registro?.Mood, ["0 muy mal", "10 muy bien"]);
  let deposiciones = registro?.Stools ?? null;
  const cuenta = el("span", { clase: "cifra grande", texto: deposiciones === null ? "–" : String(deposiciones) });
  const cambiar = (paso) => { deposiciones = Math.max(0, Math.min(50, (deposiciones ?? 0) + paso)); cuenta.textContent = String(deposiciones); };
  let sangre = registro?.Blood ?? null;
  const si = el("button", { type: "button", clase: "boton secundario opcion", texto: "Sí" });
  const no = el("button", { type: "button", clase: "boton secundario opcion", texto: "No" });
  const marcar = () => { si.classList.toggle("elegida", sangre === true); no.classList.toggle("elegida", sangre === false); };
  si.addEventListener("click", () => { sangre = true; marcar(); });
  no.addEventListener("click", () => { sangre = false; marcar(); });
  marcar();
  const notas = el("textarea", { rows: "2", maxlength: "2000", placeholder: "Opcional: algo que quieras recordar de hoy" });
  notas.value = registro?.Notes || "";

  const formulario = el("form", { clase: "tarjeta" },
    el("h2", { clase: "titulo-tarjeta", texto: registro ? "Cómo estuviste" : "¿Cómo estás hoy?" }),
    campo("Día", dia), dolor.caja,
    el("div", { clase: "campo" }, el("span", { clase: "etiqueta-pequena", texto: "Deposiciones" }),
      el("div", { clase: "contador" },
        el("button", { type: "button", clase: "boton secundario", texto: "−", "aria-label": "Una menos", onclick: () => cambiar(-1) }), cuenta,
        el("button", { type: "button", clase: "boton secundario", texto: "+", "aria-label": "Una más", onclick: () => cambiar(1) }))),
    el("div", { clase: "campo" }, el("span", { clase: "etiqueta-pequena", texto: "¿Sangre en las heces?" }), el("div", { clase: "acciones" }, si, no)),
    cansancio.caja, animo.caja, campo("Notas", notas),
    el("button", { clase: "boton principal", type: "submit", texto: registro ? "Guardar cambios" : "Guardar el día" }));
  formulario.addEventListener("submit", async (evento) => {
    evento.preventDefault();
    const nuevo = { Id: registro?.Id || nuevoId(), Date: diaDiario, Pain: dolor.valor(), Stools: deposiciones, Blood: sangre,
      Fatigue: cansancio.valor(), Mood: animo.valor(), Notes: notas.value.trim() };
    if ([nuevo.Pain, nuevo.Stools, nuevo.Blood, nuevo.Fatigue, nuevo.Mood].every((v) => v === null) && !nuevo.Notes)
      return avisar("Marca al menos una cosa antes de guardar.", true);
    await cambiarCuaderno((c) => { c.Daily = c.Daily.filter((d) => d.Date !== nuevo.Date); c.Daily.push(nuevo); },
      diaDiario === hoy() ? "Día guardado. ¡Gracias!" : `Guardado el ${fecha(diaDiario)}.`);
  });
  zona.append(formulario);

  const dias = [...datosCuaderno.cuaderno.Daily].sort((a, b) => a.Date.localeCompare(b.Date));
  const desde = new Date(); desde.setDate(desde.getDate() - 30);
  const recientes = dias.filter((d) => d.Date >= desde.toLocaleDateString("sv"));
  if (recientes.length >= 2) {
    const tarjeta = el("article", { clase: "tarjeta" }, el("h2", { clase: "titulo-tarjeta", texto: "Últimos 30 días" }));
    for (const [nombre, clave] of [["Dolor", "Pain"], ["Deposiciones", "Stools"], ["Cansancio", "Fatigue"], ["Ánimo", "Mood"]]) {
      const puntos = recientes.filter((d) => d[clave] !== null && d[clave] !== undefined).map((d) => ({ Date: d.Date, Value: d[clave] }));
      if (puntos.length >= 2) tarjeta.append(el("p", { clase: "etiqueta-pequena", texto: nombre }), grafica(puntos));
    }
    const conSangre = recientes.filter((d) => d.Blood === true).length;
    tarjeta.append(el("p", { clase: "nota", texto: `${recientes.length} días apuntados · ${conSangre} con sangre` }));
    zona.append(tarjeta);
  }
  const ultimos = [...dias].reverse().slice(0, 14);
  if (ultimos.length) {
    const lista = el("ul", { clase: "valores" });
    for (const d of ultimos) {
      const partes = [d.Pain !== null ? `dolor ${d.Pain}` : "", d.Stools !== null ? `${d.Stools} dep.` : "", d.Blood ? "sangre" : "",
        d.Fatigue !== null ? `cansancio ${d.Fatigue}` : "", d.Mood !== null ? `ánimo ${d.Mood}` : ""].filter(Boolean).join(" · ");
      lista.append(el("li", {}, el("button", { type: "button", clase: "fila-dia", texto: `${fecha(d.Date)} — ${partes || d.Notes}`,
        onclick: () => { diaDiario = d.Date; pintarCuaderno(); window.scrollTo({ top: 0 }); } })));
    }
    zona.append(el("article", { clase: "tarjeta" }, el("h2", { clase: "titulo-tarjeta", texto: "Días apuntados" }),
      el("p", { clase: "nota", texto: "Toca un día para cambiarlo." }), lista));
  } else {
    zona.append(el("p", { clase: "vacio", texto: "Apunta cada día cómo estás: en unas semanas verás la evolución y podrás llevarla a la consulta." }));
  }
}

// ---------- Medicación ----------

function pintarMedicacion(zona) {
  zona.append(tarjetaAvisos());
  if (medicamentoEditando) return pintarFormularioMedicamento(zona);
  zona.append(el("div", { clase: "acciones" },
    el("button", { clase: "boton principal", type: "button", texto: "Añadir medicamento", onclick: () => { medicamentoEditando = "nuevo"; pintarCuaderno(); } })));
  const todos = datosCuaderno.cuaderno.Medications;
  const actuales = todos.filter((m) => activoHoy(m));
  const anteriores = todos.filter((m) => !activoHoy(m));
  if (!todos.length) zona.append(el("p", { clase: "vacio", texto: "Apunta lo que tomas y a qué horas: la app te avisará y saldrá en el resumen de la consulta." }));
  for (const [titulo, lista] of [["Lo que tomo ahora", actuales], ["Lo que tomé antes", anteriores]]) {
    if (!lista.length) continue;
    zona.append(el("h2", { clase: "grupo-consulta", texto: titulo }));
    for (const m of lista) {
      const detalle = [m.Dose, m.Schedule].filter(Boolean).join(" · ");
      const fechas = [m.Start ? `desde ${fecha(m.Start)}` : "", m.End ? `hasta ${fecha(m.End)}` : ""].filter(Boolean).join(" ");
      const acciones = el("div", { clase: "acciones" },
        el("button", { clase: "boton secundario pequeno", type: "button", texto: "Editar", onclick: () => { medicamentoEditando = m.Id; pintarCuaderno(); window.scrollTo({ top: 0 }); } }));
      if (activoHoy(m)) acciones.append(el("button", { clase: "boton secundario pequeno", type: "button", texto: "Dejar de tomar",
        onclick: () => borrar(() => cambiarCuaderno((c) => {
          c.Medications = c.Medications.map((x) => x.Id === m.Id ? { ...x, End: hoy(), Remind: false } : x);
          c.Timeline.push({ Id: nuevoId(), Date: hoy(), Kind: "Tratamiento", Title: `Deja ${m.Name}`, Notes: m.Dose || "" });
        }, `${m.Name}: apuntado que lo dejas hoy.`), `¿Dejas de tomar ${m.Name} desde hoy? Se apuntará en la línea de tiempo.`) }));
      acciones.append(el("button", { clase: "boton secundario pequeno", type: "button", texto: "Borrar",
        onclick: () => borrar(() => cambiarCuaderno((c) => { c.Medications = c.Medications.filter((x) => x.Id !== m.Id); }, "Medicamento borrado."),
          `¿Borrar ${m.Name} de la lista? (Si solo lo has dejado, mejor «Dejar de tomar».)`) }));
      zona.append(el("article", { clase: "tarjeta medicamento" },
        el("h2", { clase: "titulo-tarjeta", texto: m.Name }),
        detalle ? el("p", { texto: detalle }) : null,
        m.Times.length ? el("p", { clase: "nota", texto: `${m.Remind ? "🔔 Aviso" : "Horas"}: ${m.Times.join(" · ")}` }) : null,
        fechas ? el("p", { clase: "nota", texto: fechas }) : null,
        m.Notes ? el("p", { clase: "nota", texto: m.Notes }) : null, acciones));
    }
  }
}

function activoHoy(m) {
  const dia = hoy();
  return (!m.Start || m.Start <= dia) && (!m.End || m.End >= dia);
}

function pintarFormularioMedicamento(zona) {
  const previo = medicamentoEditando === "nuevo" ? null : datosCuaderno.cuaderno.Medications.find((m) => m.Id === medicamentoEditando);
  if (medicamentoEditando !== "nuevo" && !previo) { medicamentoEditando = null; return pintarCuaderno(); }
  const nombre = el("input", { maxlength: "200", value: previo?.Name || "", placeholder: "Por ejemplo: Azatioprina", required: true });
  const dosis = el("input", { maxlength: "200", value: previo?.Dose || "", placeholder: "50 mg" });
  const forma = el("input", { maxlength: "500", value: previo?.Schedule || "", placeholder: "Por ejemplo: una por la mañana con el desayuno" });
  const desde = el("input", { type: "date", value: previo ? (previo.Start || "") : hoy() });
  const hasta = el("input", { type: "date", value: previo?.End || "" });
  const avisarme = el("input", { type: "checkbox" });
  avisarme.checked = previo ? previo.Remind : true;
  const notas = el("textarea", { rows: "2", maxlength: "2000" }); notas.value = previo?.Notes || "";
  const horas = el("div", { clase: "horas" });
  const anadirHora = (valor = "") => {
    const entrada = el("input", { type: "time", value: valor, "aria-label": "Hora de la toma" });
    const fila = el("div", { clase: "fila-hora" }, entrada,
      el("button", { type: "button", clase: "borrar", texto: "×", "aria-label": "Quitar esta hora", onclick: () => fila.remove() }));
    horas.append(fila);
  };
  (previo?.Times?.length ? previo.Times : ["09:00"]).forEach(anadirHora);
  const formulario = el("form", { clase: "tarjeta" },
    el("h2", { clase: "titulo-tarjeta", texto: previo ? `Editar ${previo.Name}` : "Añadir medicamento" }),
    campo("Medicamento", nombre), campo("Dosis", dosis), campo("Cómo se toma", forma),
    el("div", { clase: "campo" }, el("span", { clase: "etiqueta-pequena", texto: "Horas de las tomas" }), horas,
      el("button", { type: "button", clase: "boton secundario pequeno", texto: "Añadir otra hora", onclick: () => anadirHora() })),
    el("label", { clase: "con-datos" }, avisarme, "Avisarme a esas horas"),
    el("div", { clase: "opciones" }, campo("Desde", desde), campo("Hasta (si ya sabes cuándo acaba)", hasta)),
    campo("Notas", notas),
    el("div", { clase: "acciones" },
      el("button", { clase: "boton principal", type: "submit", texto: "Guardar" }),
      el("button", { clase: "boton secundario", type: "button", texto: "Cancelar", onclick: () => { medicamentoEditando = null; avisar(""); pintarCuaderno(); } })));
  formulario.addEventListener("submit", async (evento) => {
    evento.preventDefault();
    const tiempos = [...new Set([...horas.querySelectorAll("input")].map((i) => i.value).filter(Boolean))].sort();
    if (!nombre.value.trim()) return avisar("Escribe el nombre del medicamento.", true);
    if (hasta.value && desde.value && hasta.value < desde.value) return avisar("La fecha de fin es anterior a la de inicio.", true);
    const medicamento = { Id: previo?.Id || nuevoId(), Name: nombre.value.trim(), Dose: dosis.value.trim(), Schedule: forma.value.trim(),
      Times: tiempos, Start: desde.value || null, End: hasta.value || null, Remind: avisarme.checked && tiempos.length > 0, Notes: notas.value.trim() };
    const hecho = await cambiarCuaderno((c) => {
      const i = c.Medications.findIndex((m) => m.Id === medicamento.Id);
      if (i >= 0) c.Medications[i] = medicamento;
      else {
        c.Medications.push(medicamento);
        c.Timeline.push({ Id: nuevoId(), Date: medicamento.Start || hoy(), Kind: "Tratamiento", Title: `Empieza ${medicamento.Name}`,
          Notes: [medicamento.Dose, medicamento.Schedule].filter(Boolean).join(" · ") });
      }
    }, previo ? "Cambios guardados." : "Medicamento añadido (y apuntado en la línea de tiempo).");
    if (hecho) { medicamentoEditando = null; pintarCuaderno(); }
  });
  zona.append(formulario);
}

// ---------- Avisos (notificaciones) ----------

function avisosPosibles() { return "serviceWorker" in navigator && "PushManager" in window && "Notification" in window; }
function enPantallaDeInicio() { return window.matchMedia("(display-mode: standalone)").matches || navigator.standalone === true; }

async function suscripcionActual() {
  if (!avisosPosibles()) return null;
  const registro = await navigator.serviceWorker.getRegistration();
  return registro ? registro.pushManager.getSubscription() : null;
}

function claveBinaria(base64) {
  const relleno = "=".repeat((4 - (base64.length % 4)) % 4);
  const texto = atob((base64 + relleno).replace(/-/g, "+").replace(/_/g, "/"));
  return Uint8Array.from(texto, (c) => c.charCodeAt(0));
}

function tarjetaAvisos() {
  const estadoAvisos = el("p", { clase: "nota", texto: "Comprobando los avisos…" });
  const acciones = el("div", { clase: "acciones" });
  const tarjeta = el("div", { clase: "tarjeta" }, el("h2", { clase: "titulo-tarjeta", texto: "Avisos en este iPhone" }), estadoAvisos, acciones);
  const boton = (texto, accion, principal = false) =>
    el("button", { type: "button", clase: `boton ${principal ? "principal" : "secundario"} pequeno`, texto, onclick: accion });

  const refrescar = async () => {
    acciones.replaceChildren();
    if (!avisosPosibles()) {
      estadoAvisos.textContent = enPantallaDeInicio()
        ? "Este iPhone no admite avisos de apps web. Hace falta iOS 16.4 o posterior."
        : "Para recibir avisos, abre la app desde su icono de la pantalla de inicio (Safari → Compartir → Añadir a pantalla de inicio).";
      return;
    }
    const actual = await suscripcionActual();
    if (actual && Notification.permission === "granted") {
      estadoAvisos.textContent = "Activados: te avisará a la hora de cada toma con 🔔 y de las citas (la víspera a las 19:00 y el mismo día a las 9:00).";
      acciones.append(boton("Enviar un aviso de prueba", async () => {
        try { const r = await llamar("/api/avisos/prueba", {}); avisar(r.entregados ? "Aviso de prueba enviado." : "No se pudo entregar el aviso.", !r.entregados); }
        catch (error) { avisar(error.message, true); }
      }), boton("Desactivar", async () => {
        try { await llamar("/api/avisos/baja", { endpoint: actual.endpoint }); await actual.unsubscribe(); } catch { /* sigue */ }
        refrescar();
      }));
    } else if (Notification.permission === "denied") {
      estadoAvisos.textContent = "Los avisos están bloqueados. Actívalos en Ajustes → Notificaciones → Consulta.";
    } else {
      estadoAvisos.textContent = "Activa los avisos para que te recuerde la medicación y las citas.";
      acciones.append(boton("Activar avisos", activarAvisos, true));
    }
  };

  const activarAvisos = async () => {
    try {
      const permiso = await Notification.requestPermission(); // dentro del toque: iOS lo exige
      if (permiso !== "granted") return refrescar();
      const { clave } = await (await fetch("/api/avisos/clave")).json();
      const registro = await navigator.serviceWorker.ready;
      const suscripcion = await registro.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: claveBinaria(clave) });
      await llamar("/api/avisos/suscribir", { suscripcion: suscripcion.toJSON() });
      await llamar("/api/avisos/prueba", {});
      avisar("Avisos activados. Te acaba de llegar uno de prueba.");
    } catch (error) {
      avisar("No se pudieron activar los avisos: " + (error.message || "error"), true);
    }
    refrescar();
  };

  refrescar();
  return tarjeta;
}

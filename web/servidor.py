"""EII-Chron web: la consulta a la IA y la búsqueda de estudios para el iPhone.

Un servidor pequeño, sin dependencias, que solo escucha en este equipo (127.0.0.1). Tailscale lo publica con HTTPS
dentro de la red privada («tailscale serve»), así que no queda abierto a internet.

La clave de OpenRouter vive solo aquí, en una variable de entorno. El teléfono nunca la ve: abre la app y pregunta.
Las conversaciones se sincronizan con el servidor y se guardan cifradas por cuaderno.

Los ajustes de la IA son los de la app de Windows (OpenRouter.cs): mismo modelo, proveedor más barato, razonamiento
corto y el mismo texto de contexto por cuaderno.
"""

from __future__ import annotations

import datetime
import html
import json
import mimetypes
import os
import re
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from http import HTTPStatus
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

import avisos
import cuaderno
import pdf

MODELO = os.environ.get("EII_MODELO", "deepseek/deepseek-v4.1-flash-1017")
OPENROUTER_URL = os.environ.get("EII_OPENROUTER_URL", "https://openrouter.ai/api/v1/chat/completions")
EUROPEPMC_URL = os.environ.get("EII_EUROPEPMC_URL", "https://www.ebi.ac.uk/europepmc/webservices/rest/search")
MAX_TOKENS = 4000
PRESUPUESTO = 24000  # bytes de conversación que se envían, como en Windows (AiThreadContext.Budget)
MAX_PREGUNTA = 18000
MAX_BUSQUEDA = 300
MAX_CUERPO = 6 * 1024 * 1024
# Tope de llamadas a la IA por hora, entre todas las pantallas: un bucle o un fallo no puede disparar el gasto.
MAX_POR_HORA = int(os.environ.get("EII_MAX_POR_HORA", "60"))

AVISO_ADMIN = "La IA no está disponible ahora mismo. Consulta con el administrador."
NOTA_CORTADA = "[Respuesta cortada: el modelo llegó al límite de longitud. Pide «continúa» o una versión más breve.]"

INSTRUCCIONES = """Responde en español claro. Si se te da un resumen científico, distingue qué investigaron,
qué encontraron, a quién estudiaron y cuáles son sus límites. Conserva números y unidades.
Si el usuario solo comparte un enlace y no puedes leer su contenido, pídele el texto.
Distingue evidencia científica de consejos personales. No diagnostiques ni recomiendes
cambiar medicación. No inventes citas, datos, resultados ni referencias.
Formato: títulos cortos con ##, listas con guiones y **negrita** solo para lo importante. No uses tablas."""

# El atajo de voz enseña la respuesta en una ventana pequeña (y puede leerla en voz alta): mejor corta.
BREVE = ("\nEsta pregunta llega por voz desde un atajo del iPhone: responde en 120 palabras como mucho, en frases cortas, "
         "sin títulos ni tablas. Si el tema necesita más, dilo y sugiere abrir la app para verlo con calma.")

OTRA_ENFERMEDAD = (" Si la pregunta es sobre otra enfermedad, respóndela igualmente y sugiere usar el cuaderno que "
                   "corresponda.")

CUADERNOS = {
    "eii-chron": {
        "nombre": "EII-Chron",
        "contexto": "Este chat pertenece al cuaderno EII-Chron: enfermedad inflamatoria intestinal, sobre todo enfermedad "
                    "de Crohn. Sirve para entender analíticas (calprotectina fecal, PCR, hemograma, ferritina, albúmina), "
                    "colonoscopias e índices endoscópicos, biopsias, ecografía intestinal y resonancia; para leer estudios "
                    "científicos sobre fármacos (biológicos, inmunomoduladores, moléculas pequeñas), dieta, brotes, "
                    "remisión y cirugía; y para preparar preguntas para el equipo de digestivo o la unidad de EII.",
    },
    "epoc": {
        "nombre": "EPOC",
        "contexto": "Este chat pertenece al cuaderno de EPOC: enfermedad pulmonar obstructiva crónica. Sirve para entender "
                    "espirometrías (FEV1, FVC, FEV1/FVC), oximetrías, gasometrías y la prueba de marcha; para leer estudios "
                    "científicos sobre inhaladores, rehabilitación respiratoria, exacerbaciones, vacunas y oxigenoterapia; "
                    "y para preparar preguntas para neumología.",
    },
    "hipoacusia": {
        "nombre": "Hipoacusia",
        "contexto": "Este chat pertenece al cuaderno de Hipoacusia: pérdida de audición. Sirve para entender audiometrías "
                    "(umbrales en dB por frecuencia), timpanometrías, logoaudiometrías e informes de audición; para leer "
                    "estudios científicos sobre causas, evolución, audífonos, implantes y protección auditiva; y para "
                    "preparar preguntas para otorrinolaringología o audiología.",
    },
}

FILTROS = {
    "todos": "",
    "revisiones": ' AND (PUB_TYPE:"review" OR PUB_TYPE:"systematic-review" OR PUB_TYPE:"meta-analysis")',
    "ensayos": ' AND (PUB_TYPE:"randomized controlled trial" OR PUB_TYPE:"clinical trial")',
}

TIPOS = [
    ("Meta-Analysis", "Metaanálisis"), ("Systematic Review", "Revisión sistemática"),
    ("Randomized Controlled Trial", "Ensayo aleatorizado"), ("Clinical Trial", "Ensayo clínico"),
    ("Practice Guideline", "Guía clínica"), ("Guideline", "Guía clínica"), ("Review", "Revisión"),
    ("Observational Study", "Estudio observacional"), ("Comparative Study", "Estudio comparativo"),
    ("Case Reports", "Caso clínico"), ("Preprint", "Preprint (sin revisión por pares)"),
]

ESTATICOS = Path(__file__).resolve().parent / "static"

_almacen = None
# Reentrante: servicio_avisos() lo toma y dentro llama a almacen(), que lo vuelve a tomar.
_almacen_cerrojo = threading.RLock()


def almacen() -> "cuaderno.Almacen":
    """El cuaderno guardado en el servidor. Se crea al usarlo por primera vez (las pruebas cambian la carpeta)."""
    global _almacen
    with _almacen_cerrojo:
        if _almacen is None:
            cifrador = cuaderno.Cifrador(os.environ.get("EII_CLAVE_DATOS", "").strip() or None,
                                         sin_cifrar=os.environ.get("EII_SIN_CIFRAR") == "1")
            _almacen = cuaderno.Almacen(Path(os.environ.get("EII_DATOS", "/var/lib/eii-chron-web")), cifrador)
        return _almacen


_avisos = None


def servicio_avisos() -> "avisos.Avisos":
    """Los recordatorios: comparten carpeta con el cuaderno. Se crean al usarlos por primera vez."""
    global _avisos
    with _almacen_cerrojo:
        if _avisos is None:
            datos = almacen()
            _avisos = avisos.Avisos(datos.raiz, datos, os.environ.get("EII_URL_PUBLICA", "https://eii-salud.tail461237.ts.net"))
        return _avisos


def tomas() -> "cuaderno.Tomas":
    return cuaderno.Tomas(almacen().raiz)


def api_marcar_toma(datos: dict) -> dict:
    try:
        tomas().marcar(datos.get("dia"), datos.get("clave"), datos.get("tomada"))
        return {"ok": True}
    except cuaderno.ErrorCuaderno as error:
        raise ErrorVisible(error.texto, error.estado) from None


def api_avisos(ruta: str, datos: dict) -> dict:
    try:
        servicio = servicio_avisos()
        if ruta == "/api/avisos/suscribir":
            servicio.suscribir(datos.get("suscripcion"))
            return {"ok": True}
        if ruta == "/api/avisos/baja":
            servicio.baja(str(datos.get("endpoint", "")))
            return {"ok": True}
        entregados = servicio.enviar("✅ Avisos activados", "Así te llegarán los recordatorios de la medicación y de las citas.", "prueba")
        return {"entregados": entregados}
    except cuaderno.ErrorCuaderno as error:
        raise ErrorVisible(error.texto, error.estado) from None


DATOS_IA = ("\n\nDatos del cuaderno de la persona que pregunta (los ha apuntado ella; tenlos en cuenta solo si vienen al "
            "caso, cita la fecha del dato que uses y recuerda que interpretarlos es cosa de su equipo médico):\n")


class ErrorVisible(Exception):
    """Un error con un texto pensado para quien usa la app."""

    def __init__(self, texto: str, estado: int = 502):
        super().__init__(texto)
        self.texto = texto
        self.estado = estado


class Limite:
    """Cuenta las llamadas a la IA de la última hora."""

    def __init__(self, maximo: int):
        self.maximo = maximo
        self.llamadas: list[float] = []
        self.cerrojo = threading.Lock()

    def permitir(self) -> bool:
        ahora = time.monotonic()
        with self.cerrojo:
            self.llamadas = [t for t in self.llamadas if ahora - t < 3600]
            if len(self.llamadas) >= self.maximo:
                return False
            self.llamadas.append(ahora)
            return True


limite = Limite(MAX_POR_HORA)


def contexto(area: str) -> str:
    if area == "todos":
        # El atajo de voz no pregunta el cuaderno: la IA lo deduce de la pregunta.
        return (INSTRUCCIONES + "\nQuien pregunta sigue tres cuadernos de salud. Deduce por la pregunta de cuál se trata y "
                "responde en ese contexto; si no queda claro, responde en general y pregunta a cuál se refiere.\n" +
                "\n".join(c["contexto"] for c in CUADERNOS.values()))
    if area.startswith("custom-"):
        return INSTRUCCIONES + "\nCuaderno personal de salud: " + almacen().areas()[area] + OTRA_ENFERMEDAD
    cuaderno = CUADERNOS.get(area) or CUADERNOS["eii-chron"]
    return INSTRUCCIONES + "\n" + cuaderno["contexto"] + OTRA_ENFERMEDAD


def recortar(mensajes: list[dict]) -> list[dict]:
    """Los mensajes más recientes que caben en el presupuesto, empezando siempre por una pregunta."""
    elegidos: list[dict] = []
    total = 0
    for mensaje in reversed(mensajes):
        tamano = len(mensaje["content"].encode("utf-8")) + 24
        if elegidos and total + tamano > PRESUPUESTO:
            break
        elegidos.append(mensaje)
        total += tamano
    elegidos.reverse()
    while elegidos and elegidos[0]["role"] != "user":
        elegidos.pop(0)
    return elegidos


def texto_error(estado: int) -> str:
    if estado in (401, 402, 403):
        return AVISO_ADMIN  # clave, saldo o límite de gasto: no lo puede arreglar quien usa la app
    if estado == 429:
        return "La IA está recibiendo demasiadas preguntas. Espera un poco y vuelve a intentarlo."
    if estado in (408, 502, 503, 504):
        return "La IA no responde ahora mismo. Prueba de nuevo en unos minutos."
    if estado == 413:
        return "La conversación es demasiado larga. Empieza una nueva."
    return "La IA no pudo completar la consulta."


MAX_PASARELA = 120 * 1024  # bytes de mensajes que acepta la pasarela de Windows


def pasarela(datos: dict) -> tuple[int, bytes]:
    """La app de Windows pregunta por aquí en vez de ir a OpenRouter con su propia clave.

    Acepta el mismo cuerpo que mandaría a OpenRouter, pero solo se usan los mensajes: el modelo, el proveedor barato,
    el razonamiento, el máximo de tokens y la clave los pone el servidor. Devuelve la respuesta de OpenRouter tal cual
    (estado y JSON), para que Windows la lea igual que antes; los errores propios imitan el formato de OpenRouter.
    """
    def error(estado: int, texto: str) -> tuple[int, bytes]:
        return estado, json.dumps({"error": {"code": estado, "message": texto}}, ensure_ascii=False).encode("utf-8")

    mensajes = datos.get("messages")
    if not isinstance(mensajes, list) or not mensajes:
        return error(400, "Faltan los mensajes.")
    limpios = []
    for i, mensaje in enumerate(mensajes):
        rol = mensaje.get("role") if isinstance(mensaje, dict) else None
        contenido = mensaje.get("content") if isinstance(mensaje, dict) else None
        if rol not in ("system", "user", "assistant") or not isinstance(contenido, str) or (rol == "system" and i > 0):
            return error(400, "Los mensajes no tienen un formato válido.")
        limpios.append({"role": rol, "content": contenido})
    if limpios[-1]["role"] != "user" or len(json.dumps(limpios).encode("utf-8")) > MAX_PASARELA:
        return error(400, "Los mensajes no tienen un formato válido.")
    clave = os.environ.get("OPENROUTER_API_KEY", "").strip()
    if not clave:
        return error(401, "Falta la clave en el servidor.")
    if not limite.permitir():
        return error(429, "Demasiadas consultas en la última hora.")
    cuerpo = json.dumps({"model": MODELO, "messages": limpios, "max_tokens": MAX_TOKENS, "stream": False,
                         "provider": {"sort": "price"}, "reasoning": {"effort": "low"}}).encode("utf-8")
    peticion = urllib.request.Request(OPENROUTER_URL, data=cuerpo, method="POST", headers={
        "Authorization": "Bearer " + clave, "Content-Type": "application/json",
    })
    try:
        with urllib.request.urlopen(peticion, timeout=240) as respuesta:
            return respuesta.status, respuesta.read(4 * 1024 * 1024)
    except urllib.error.HTTPError as fallo:
        return fallo.code, fallo.read(64 * 1024)
    except (urllib.error.URLError, TimeoutError, OSError):
        return error(502, "No se pudo conectar con OpenRouter.")


def preguntar_ia(mensajes: list[dict], area: str, breve: bool = False, extra: str = "") -> str:
    clave = os.environ.get("OPENROUTER_API_KEY", "").strip()
    if not clave:
        raise ErrorVisible(AVISO_ADMIN, 503)
    if not limite.permitir():
        raise ErrorVisible("Se han hecho muchas preguntas en la última hora. Espera un poco y vuelve a intentarlo.", 429)
    cuerpo = json.dumps({
        "model": MODELO,
        "messages": [{"role": "system", "content": contexto(area) + (BREVE if breve else "") + extra}] + mensajes,
        "max_tokens": MAX_TOKENS,
        "stream": False,
        "provider": {"sort": "price"},
        "reasoning": {"effort": "low"},
    }).encode("utf-8")
    peticion = urllib.request.Request(OPENROUTER_URL, data=cuerpo, method="POST", headers={
        "Authorization": "Bearer " + clave, "Content-Type": "application/json",
    })
    try:
        with urllib.request.urlopen(peticion, timeout=240) as respuesta:
            datos = json.loads(respuesta.read(4 * 1024 * 1024))
    except urllib.error.HTTPError as error:
        raise ErrorVisible(texto_error(error.code)) from None
    except (urllib.error.URLError, TimeoutError, OSError):
        raise ErrorVisible("No se pudo conectar con la IA. Prueba de nuevo en unos minutos.") from None
    except json.JSONDecodeError:
        raise ErrorVisible("La IA devolvió una respuesta que no se pudo leer.") from None
    if isinstance(datos.get("error"), dict):
        codigo = datos["error"].get("code")
        raise ErrorVisible(texto_error(codigo if isinstance(codigo, int) else 0))
    try:
        eleccion = datos["choices"][0]
    except (KeyError, IndexError, TypeError):
        raise ErrorVisible("La IA no devolvió texto. Prueba a reformular la pregunta.") from None
    contenido = (eleccion.get("message") or {}).get("content")
    cortada = eleccion.get("finish_reason") == "length"
    if isinstance(contenido, str) and contenido.strip():
        return contenido.strip() + ("\n\n" + NOTA_CORTADA if cortada else "")
    if cortada:
        raise ErrorVisible("La IA gastó todo el espacio pensando y no llegó a responder. Prueba con una pregunta más concreta.")
    raise ErrorVisible("La IA no devolvió texto. Prueba a reformular la pregunta.")


def peticion_traduccion(texto: str) -> str:
    return ("Convierte esta búsqueda en términos de búsqueda en inglés para PubMed y Europe PMC. Usa los nombres médicos "
            "en inglés (por ejemplo «Crohn disease», «fatigue», «iron deficiency anemia»). Si la búsqueda no nombra "
            "ninguna enfermedad, añade la del cuaderno. Si ya está en inglés, déjala igual. Responde solo con los términos "
            "en una línea, sin comillas, sin explicación y sin operadores. Máximo 12 palabras.\n\nBúsqueda: " + texto)


def limpiar_terminos(respuesta: str) -> str | None:
    """Los términos en inglés, o None si la respuesta no sirve (entonces se busca tal cual)."""
    if NOTA_CORTADA in respuesta:
        return None
    linea = next((l.strip() for l in respuesta.replace("\r", "").split("\n") if l.strip()), "")
    linea = linea.replace("**", "").strip(" \"'«»“”`.*#")
    for etiqueta in ("Términos:", "Terminos:", "Search terms:", "Búsqueda:"):
        if linea.lower().startswith(etiqueta.lower()):
            linea = linea[len(etiqueta):].strip()
    palabras = linea.split()
    if not palabras or len(palabras) > 16 or len(linea) > MAX_BUSQUEDA:
        return None
    return " ".join(palabras)


def texto_plano(valor: str) -> str:
    texto = re.sub(r"<h4>(.*?)</h4>", r"\n\1: ", valor, flags=re.IGNORECASE)
    # Solo etiquetas reales: los resúmenes traen «P<0.017» y un «<[^>]+>» se comería el texto.
    texto = re.sub(r"</?[A-Za-z][A-Za-z0-9]*(\s[^<>]*)?/?>", "", texto)
    texto = html.unescape(texto)
    texto = re.sub(r"[ \t]+", " ", texto)
    return re.sub(r"\n{2,}", "\n", texto).strip()


def tipo_estudio(tipos: list[str]) -> str:
    minusculas = {t.lower() for t in tipos}
    for ingles, espanol in TIPOS:
        if ingles.lower() in minusculas:
            return espanol
    return "Artículo"


def leer_estudio(item: dict) -> dict | None:
    def campo(origen, nombre):
        valor = origen.get(nombre) if isinstance(origen, dict) else None
        return valor.strip() if isinstance(valor, str) else ""

    titulo = texto_plano(campo(item, "title"))
    resumen = texto_plano(campo(item, "abstractText"))
    if not titulo or not resumen:
        return None
    revista = campo((item.get("journalInfo") or {}).get("journal") or {}, "title") or campo(item, "bookOrReportDetails")
    tipos = ((item.get("pubTypeList") or {}).get("pubType")) or []
    tipos = [t for t in tipos if isinstance(t, str)] if isinstance(tipos, list) else []
    pmid, doi = campo(item, "pmid"), campo(item, "doi")
    if pmid:
        enlace = f"https://pubmed.ncbi.nlm.nih.gov/{urllib.parse.quote(pmid)}/"
    elif doi:
        enlace = f"https://doi.org/{doi}"
    else:
        enlace = (f"https://europepmc.org/article/{urllib.parse.quote(campo(item, 'source'))}/"
                  f"{urllib.parse.quote(campo(item, 'id'))}")
    autores = campo(item, "authorString")
    if len(autores) > 160:
        autores = autores[:160].rstrip(" ,") + "…"
    return {"titulo": titulo, "autores": autores, "revista": texto_plano(revista), "anio": campo(item, "pubYear"),
            "tipo": tipo_estudio(tipos), "resumen": resumen, "enlace": enlace}


def buscar_estudios(terminos: str, filtro: str, recientes: bool) -> tuple[int, list[dict]]:
    consulta = f"({terminos.strip()}) AND HAS_ABSTRACT:y" + FILTROS.get(filtro, "")
    parametros = {"query": consulta, "format": "json", "resultType": "core", "pageSize": "15"}
    if recientes:
        parametros["sort"] = "P_PDATE_D desc"
    direccion = EUROPEPMC_URL + "?" + urllib.parse.urlencode(parametros)
    try:
        with urllib.request.urlopen(direccion, timeout=30) as respuesta:
            datos = json.loads(respuesta.read(4 * 1024 * 1024))
    except (urllib.error.URLError, TimeoutError, OSError):
        raise ErrorVisible("No se pudo conectar con Europe PMC. Prueba de nuevo en unos minutos.") from None
    except json.JSONDecodeError:
        raise ErrorVisible("Europe PMC devolvió una respuesta que no se pudo leer.") from None
    total = datos.get("hitCount") if isinstance(datos.get("hitCount"), int) else 0
    resultados = ((datos.get("resultList") or {}).get("result")) or []
    estudios = [e for e in (leer_estudio(i) for i in resultados if isinstance(i, dict)) if e]
    return total, estudios


def area_solicitada(datos):
    area = datos.get("area")
    if isinstance(area, str) and area.startswith("custom-"):
        if area not in almacen().areas():
            raise ErrorVisible("Cuaderno desconocido.", 404)
        return area
    return area if area in CUADERNOS else "eii-chron"


def api_preguntar(datos: dict) -> dict:
    area = area_solicitada(datos)
    mensajes = []
    for mensaje in datos.get("mensajes") or []:
        if not isinstance(mensaje, dict) or mensaje.get("rol") not in ("user", "assistant"):
            raise ErrorVisible("La conversación no tiene un formato válido.", 400)
        texto = mensaje.get("texto")
        if not isinstance(texto, str) or not texto.strip():
            raise ErrorVisible("La conversación no tiene un formato válido.", 400)
        mensajes.append({"role": mensaje["rol"], "content": texto.strip()})
    if not mensajes or mensajes[-1]["role"] != "user":
        raise ErrorVisible("Escribe una pregunta.", 400)
    if len(mensajes[-1]["content"]) > MAX_PREGUNTA:
        raise ErrorVisible("La pregunta es demasiado larga. Acórtala un poco.", 400)
    extra = ""
    if datos.get("con_datos") is True:
        try:
            resumen = cuaderno.resumen_para_ia(almacen().leer(area)["cuaderno"])
        except Exception:  # noqa: BLE001 - sin datos se responde igual
            resumen = ""
        if resumen:
            extra = DATOS_IA + resumen
    return {"respuesta": preguntar_ia(recortar(mensajes), area, extra=extra)}


ALIAS = {"crohn": "eii-chron", "eii": "eii-chron", "eii-chron": "eii-chron", "epoc": "epoc", "hipoacusia": "hipoacusia",
         "audicion": "hipoacusia", "audición": "hipoacusia", "oido": "hipoacusia", "oído": "hipoacusia"}


def texto_llano(respuesta: str) -> str:
    """La respuesta sin marcas de formato, para el atajo: viñetas con «•» y sin asteriscos, almohadillas ni comillas de código."""
    lineas = []
    for linea in respuesta.replace("\r", "").split("\n"):
        linea = linea.strip()
        if re.fullmatch(r"([-*_]\s*){3,}|\|[\s:|-]+\|?", linea):
            continue
        linea = re.sub(r"^#{1,6}\s+", "", linea)
        linea = re.sub(r"^[-*]\s+", "• ", linea)
        linea = re.sub(r"^>\s*", "", linea)
        linea = re.sub(r"\*\*(.+?)\*\*", r"\1", linea).replace("`", "")
        if linea or (lineas and lineas[-1]):
            lineas.append(linea)
    return "\n".join(lineas).strip()


def api_rapida(datos: dict) -> str:
    """Para el atajo de voz: una pregunta suelta, sin historial; devuelve texto llano."""
    pregunta = datos.get("pregunta")
    if not isinstance(pregunta, str) or not pregunta.strip():
        raise ErrorVisible("No he entendido la pregunta. Vuelve a intentarlo.", 400)
    if len(pregunta) > 2000:
        raise ErrorVisible("La pregunta es demasiado larga para el atajo. Usa la app.", 400)
    # Sin cuaderno (o con uno desconocido) vale para todos: la IA deduce de cuál se trata.
    area = ALIAS.get(str(datos.get("area") or "").strip().lower(), "todos")
    return texto_llano(preguntar_ia([{"role": "user", "content": pregunta.strip()}], area, breve=True,
                                    extra=datos_para_atajo(area)))


def nombre_medicamento(ident: str) -> str:
    for clave in CUADERNOS:
        try:
            for m in almacen().leer(clave)["cuaderno"].get("Medications", []):
                if m["Id"] == ident:
                    return m["Name"]
        except Exception:  # noqa: BLE001
            continue
    return "medicamento"


DIAS = ["lunes", "martes", "miércoles", "jueves", "viernes", "sábado", "domingo"]
MESES = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre",
         "diciembre"]


def datos_para_atajo(area: str, ahora=None) -> str:
    """Lo apuntado en los cuadernos, para que el atajo responda «¿qué me toca tomar hoy?» o «¿cuándo es mi cita?»."""
    ahora = ahora or datetime.datetime.now(avisos.ZONA)
    hoy = ahora.date().isoformat()
    partes = []
    for clave in (CUADERNOS if area == "todos" else [area]):
        try:
            resumen = cuaderno.resumen_para_ia(almacen().leer(clave)["cuaderno"], 3500, hoy=hoy)
        except Exception:  # noqa: BLE001 - un cuaderno ilegible no impide responder
            resumen = ""
        if resumen:
            partes.append(f"Cuaderno {CUADERNOS[clave]['nombre']}:\n{resumen}")
    try:
        marcadas = tomas().del_dia(hoy)
    except Exception:  # noqa: BLE001
        marcadas = []
    if partes:
        partes.append("Tomas de hoy marcadas como tomadas: " + (", ".join(m.split("|")[1] + " (" + nombre_medicamento(m.split("|")[0]) + ")"
                                                                       for m in marcadas) if marcadas else "ninguna todavía") + ".")
    if not partes:
        return ""
    fecha = f"{DIAS[ahora.weekday()]} {ahora.day} de {MESES[ahora.month - 1]} de {ahora.year}, {ahora:%H:%M}"
    return (f"\n\nHoy es {fecha}. Si la pregunta es sobre su medicación, sus citas, sus resultados o cómo se ha "
            "encontrado, responde con estos datos que ha apuntado ella (di la fecha del dato que uses):\n" + "\n\n".join(partes))


def api_estudios(datos: dict) -> dict:
    texto = datos.get("texto")
    if not isinstance(texto, str) or not texto.strip():
        raise ErrorVisible("Escribe qué quieres buscar.", 400)
    texto = " ".join(texto.split())
    if len(texto) > MAX_BUSQUEDA:
        raise ErrorVisible("La búsqueda es demasiado larga.", 400)
    area = area_solicitada(datos)
    terminos, buscado_como = texto, None
    if datos.get("traducir", True):
        try:
            ingles = limpiar_terminos(preguntar_ia([{"role": "user", "content": peticion_traduccion(texto)}], area))
        except ErrorVisible:
            ingles = None  # sin traducción se busca tal cual
        if ingles:
            terminos = ingles
            if ingles.lower() != texto.lower():
                buscado_como = ingles
    filtro = datos.get("tipo") if datos.get("tipo") in FILTROS else "todos"
    total, estudios = buscar_estudios(terminos, filtro, bool(datos.get("recientes")))
    return {"buscado_como": buscado_como, "total": total, "estudios": estudios}


def api_consulta_pdf(datos: dict) -> bytes:
    """El resumen de Mi consulta en PDF con lo que se ha elegido en el teléfono (no lee nada del cuaderno)."""
    def texto(valor, maximo):
        if not isinstance(valor, str) or len(valor) > maximo:
            raise ErrorVisible("El resumen no tiene un formato válido.", 400)
        return valor

    elementos = datos.get("elementos")
    if not isinstance(elementos, list) or len(elementos) > 2000:
        raise ErrorVisible("El resumen no tiene un formato válido.", 400)
    limpios = [{"grupo": texto(e.get("grupo"), 100), "titulo": texto(e.get("titulo"), 1000),
                "detalle": texto(e.get("detalle", ""), 5000)} for e in elementos if isinstance(e, dict)]
    if len(limpios) != len(elementos):
        raise ErrorVisible("El resumen no tiene un formato válido.", 400)
    notas = texto(datos.get("notas", ""), 50000)
    if not limpios and not notas.strip():
        raise ErrorVisible("Elige al menos un elemento o escribe una pregunta para el resumen.", 400)
    area = area_solicitada(datos)
    return pdf.consulta_pdf(CUADERNOS[area]["nombre"] if area in CUADERNOS else almacen().areas()[area], texto(datos.get("fecha", ""), 40), notas, limpios)


def api_guardar_cuaderno(datos: dict) -> dict:
    area = datos.get("area")
    try:
        return {"version": almacen().guardar(area if isinstance(area, str) else "", datos.get("version"), datos.get("cuaderno"))}
    except cuaderno.ErrorCuaderno as error:
        raise ErrorVisible(error.texto, error.estado) from None


class Manejador(BaseHTTPRequestHandler):
    server_version = "EII-Chron-web"
    sys_version = ""

    def log_message(self, formato, *args):  # sin preguntas ni búsquedas en el registro: solo método, ruta y estado
        sys.stderr.write("%s %s\n" % (self.log_date_time_string(), formato % args))

    def cabeceras_seguridad(self):
        self.send_header("Content-Security-Policy",
                         "default-src 'self'; img-src 'self' data: blob:; style-src 'self'; script-src 'self'; "
                         "connect-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Referrer-Policy", "no-referrer")

    def responder_json(self, estado: int, datos: dict):
        cuerpo = json.dumps(datos, ensure_ascii=False).encode("utf-8")
        self.send_response(estado)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(cuerpo)))
        self.send_header("Cache-Control", "no-store")
        self.cabeceras_seguridad()
        self.end_headers()
        self.wfile.write(cuerpo)

    def responder_texto(self, estado: int, texto: str):
        cuerpo = texto.encode("utf-8")
        self.send_response(estado)
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Content-Length", str(len(cuerpo)))
        self.send_header("Cache-Control", "no-store")
        self.cabeceras_seguridad()
        self.end_headers()
        self.wfile.write(cuerpo)

    def do_GET(self):
        ruta = urllib.parse.urlsplit(self.path).path
        if ruta == "/api/avisos/clave":
            try:
                self.responder_json(200, {"clave": servicio_avisos().clave_publica})
            except Exception:  # noqa: BLE001
                self.responder_json(503, {"error": "Los avisos no están disponibles en el servidor."})
            return
        if ruta == "/api/tomas":
            try:
                self.responder_json(200, {"tomadas": tomas().del_dia(self.parametros().get("dia", ""))})
            except cuaderno.ErrorCuaderno as error:
                self.responder_json(error.estado, {"error": error.texto})
            except Exception:  # noqa: BLE001
                self.responder_json(500, {"error": "No se pudieron leer las tomas."})
            return
        if ruta in ("/api/cuaderno", "/api/documento"):
            self.cuaderno_get(ruta)
            return
        if ruta == "/salud":
            self.responder_json(200, {"ok": True})
            return
        nombre = "index.html" if ruta in ("/", "") else ruta.lstrip("/")
        archivo = (ESTATICOS / nombre).resolve()
        if ESTATICOS not in archivo.parents or not archivo.is_file():
            self.send_error(HTTPStatus.NOT_FOUND)
            return
        datos = archivo.read_bytes()
        tipo = {".webmanifest": "application/manifest+json", ".js": "text/javascript"}.get(
            archivo.suffix, mimetypes.guess_type(archivo.name)[0] or "application/octet-stream")
        if tipo.startswith("text/") or tipo.endswith("json"):
            tipo += "; charset=utf-8"
        self.send_response(200)
        self.send_header("Content-Type", tipo)
        self.send_header("Content-Length", str(len(datos)))
        self.send_header("Cache-Control", "no-cache")
        self.cabeceras_seguridad()
        self.end_headers()
        self.wfile.write(datos)

    def parametros(self) -> dict:
        return {k: v[0] for k, v in urllib.parse.parse_qs(urllib.parse.urlsplit(self.path).query).items()}

    def cuaderno_get(self, ruta: str):
        p = self.parametros()
        try:
            if ruta == "/api/cuaderno":
                self.responder_json(200, almacen().leer(p.get("area", "")))
                return
            tipo, datos = almacen().leer_documento(p.get("area", ""), p.get("id", ""))
            self.send_response(200)
            self.send_header("Content-Type", tipo)
            self.send_header("Content-Length", str(len(datos)))
            self.send_header("Cache-Control", "private, max-age=86400")
            self.cabeceras_seguridad()
            self.end_headers()
            self.wfile.write(datos)
        except cuaderno.ErrorCuaderno as error:
            self.responder_json(error.estado, {"error": error.texto})
        except Exception:  # noqa: BLE001
            self.responder_json(500, {"error": "No se pudo leer el cuaderno."})

    def subir_documento(self):
        p = self.parametros()
        try:
            largo = int(self.headers.get("Content-Length") or 0)
        except ValueError:
            largo = -1
        if not 0 < largo <= cuaderno.MAX_DOCUMENTO:
            self.close_connection = True
            self.responder_json(413, {"error": "El documento debe ocupar como mucho 35 MB."})
            return
        datos = self.rfile.read(largo)
        try:
            almacen().subir_documento(p.get("area", ""), p.get("id", ""), (self.headers.get("Content-Type") or "").split(";")[0].strip(), datos)
            self.responder_json(200, {"ok": True})
        except cuaderno.ErrorCuaderno as error:
            self.responder_json(error.estado, {"error": error.texto})
        except Exception:  # noqa: BLE001
            self.responder_json(500, {"error": "No se pudo guardar el documento."})

    def do_POST(self):
        ruta = urllib.parse.urlsplit(self.path).path
        if ruta == "/api/documento":
            self.subir_documento()
            return
        accion = {"/api/areas": lambda d: almacen().areas(d.get("names", [])),
                  "/api/chats": lambda d: almacen().chats(d),
                  "/api/preguntar": api_preguntar, "/api/estudios": api_estudios, "/api/rapida": api_rapida,
                  "/api/ia": pasarela, "/api/cuaderno": api_guardar_cuaderno, "/api/consulta-pdf": api_consulta_pdf,
                  "/api/avisos/suscribir": lambda d: api_avisos("/api/avisos/suscribir", d),
                  "/api/avisos/baja": lambda d: api_avisos("/api/avisos/baja", d),
                  "/api/avisos/prueba": lambda d: api_avisos("/api/avisos/prueba", d), "/api/tomas": api_marcar_toma}.get(ruta)
        if accion is None:
            self.responder_json(404, {"error": "No existe."})
            return
        # El atajo recibe siempre texto, también los errores: el iPhone lo enseña tal cual.
        responder = (lambda estado, valor: self.responder_texto(estado, valor if isinstance(valor, str) else valor["error"])) \
            if accion is api_rapida else self.responder_json
        try:
            largo = int(self.headers.get("Content-Length") or 0)
        except ValueError:
            largo = -1
        if largo <= 0 or largo > MAX_CUERPO or "application/json" not in (self.headers.get("Content-Type") or ""):
            # Se lee y se descarta lo enviado (hasta un tope) para que el cliente reciba la respuesta y no un corte.
            if 0 < largo <= 4 * MAX_CUERPO:
                self.rfile.read(largo)
            else:
                self.close_connection = True
            responder(400, {"error": "La petición no es válida."})
            return
        try:
            datos = json.loads(self.rfile.read(largo))
            if not isinstance(datos, dict):
                raise ValueError
        except ValueError:
            responder(400, {"error": "La petición no es válida."})
            return
        if accion is api_consulta_pdf:
            try:
                documento = api_consulta_pdf(datos)
            except ErrorVisible as error:
                self.responder_json(error.estado, {"error": error.texto})
                return
            self.send_response(200)
            self.send_header("Content-Type", "application/pdf")
            self.send_header("Content-Length", str(len(documento)))
            self.send_header("Content-Disposition", 'attachment; filename="Resumen-consulta.pdf"')
            self.send_header("Cache-Control", "no-store")
            self.cabeceras_seguridad()
            self.end_headers()
            self.wfile.write(documento)
            return
        if accion is pasarela:
            try:
                estado, cuerpo = pasarela(datos)
            except Exception:  # noqa: BLE001
                estado, cuerpo = 500, b'{"error":{"code":500,"message":"Fallo interno."}}'
            self.send_response(estado)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Length", str(len(cuerpo)))
            self.send_header("Cache-Control", "no-store")
            self.cabeceras_seguridad()
            self.end_headers()
            self.wfile.write(cuerpo)
            return
        try:
            responder(200, accion(datos))
        except cuaderno.ErrorCuaderno as error:
            responder(error.estado, {"error": error.texto})
        except ErrorVisible as error:
            responder(error.estado, {"error": error.texto})
        except Exception:  # noqa: BLE001 - nunca se enseña un error interno
            responder(500, {"error": "Algo ha fallado en el servidor. Prueba de nuevo."})


def main():
    anfitrion = os.environ.get("EII_ANFITRION", "127.0.0.1")
    puerto = int(os.environ.get("EII_PUERTO", "8095"))
    if not os.environ.get("OPENROUTER_API_KEY", "").strip():
        sys.stderr.write("Aviso: falta OPENROUTER_API_KEY; la app dirá que consulte con el administrador.\n")
    servidor = ThreadingHTTPServer((anfitrion, puerto), Manejador)
    if os.environ.get("EII_SIN_AVISOS") != "1":
        try:
            servicio_avisos().arrancar()
        except Exception as error:  # noqa: BLE001 - sin avisos, el resto funciona
            sys.stderr.write(f"Aviso: los recordatorios no se pudieron arrancar: {error}\n")
    sys.stderr.write(f"EII-Chron web en http://{anfitrion}:{puerto}\n")
    servidor.serve_forever()


if __name__ == "__main__":
    main()

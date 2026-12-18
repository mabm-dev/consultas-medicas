"""El cuaderno de salud guardado en el servidor, cifrado, en el mismo formato que la app de Windows (Journal).

Cada cuaderno (eii-chron, epoc, hipoacusia) tiene su fichero `cuaderno.bin` y sus documentos (fotos y PDF) en
`documentos/<id>.bin`, todos cifrados con AES-GCM y la clave EII_CLAVE_DATOS (32 bytes en base64, en
/etc/eii-chron-web.env). Sin esa clave los ficheros no se pueden leer: guárdala junto a la de OpenRouter.

Cada guardado lleva el número de versión que se leyó; si otro equipo guardó antes, se rechaza (409) para no pisarlo.
"""

from __future__ import annotations

import base64
import hashlib
import unicodedata
import uuid
from datetime import datetime
import json
import os
import re
import secrets
import threading
from pathlib import Path

CUADERNOS = ("eii-chron", "epoc", "hipoacusia")
MAX_CUADERNO = 5 * 1024 * 1024
MAX_DOCUMENTO = 35 * 1024 * 1024
TIPOS_DOCUMENTO = {"image/jpeg": ".jpg", "image/png": ".png", "application/pdf": ".pdf"}
GUID = re.compile(r"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")
FECHA = re.compile(r"^\d{4}-\d{2}-\d{2}$")
VACIO = {"Readings": [], "Reports": [], "Topics": [], "Timeline": [], "Consultation": "", "Daily": [], "Medications": []}
HORA = re.compile(r"^([01]\d|2[0-3]):[0-5]\d$")


class ErrorCuaderno(Exception):
    def __init__(self, texto: str, estado: int = 400):
        super().__init__(texto)
        self.texto = texto
        self.estado = estado


class Cifrador:
    """AES-GCM con un nonce aleatorio por fichero. Sin clave y con EII_SIN_CIFRAR=1 (solo la demo local) no cifra."""

    def __init__(self, clave_b64: str | None, sin_cifrar: bool = False):
        self.aes = None
        if clave_b64:
            from cryptography.hazmat.primitives.ciphers.aead import AESGCM
            clave = base64.b64decode(clave_b64)
            if len(clave) != 32:
                raise ValueError("EII_CLAVE_DATOS debe tener 32 bytes en base64.")
            self.aes = AESGCM(clave)
        elif not sin_cifrar:
            raise ValueError("Falta EII_CLAVE_DATOS para cifrar el cuaderno.")

    def cifrar(self, datos: bytes, contexto: bytes) -> bytes:
        if self.aes is None:
            return datos
        nonce = secrets.token_bytes(12)
        return b"EII1" + nonce + self.aes.encrypt(nonce, datos, contexto)

    def descifrar(self, datos: bytes, contexto: bytes) -> bytes:
        if self.aes is None:
            return datos
        if not datos.startswith(b"EII1"):
            raise ErrorCuaderno("El cuaderno guardado no se puede leer.", 500)
        return self.aes.decrypt(datos[4:16], datos[16:], contexto)


def _texto(valor, nombre: str, maximo: int, vacio: bool = True) -> str:
    if not isinstance(valor, str) or len(valor) > maximo or (not vacio and not valor.strip()):
        raise ErrorCuaderno(f"El campo «{nombre}» no es válido.")
    return valor


def _opcional(valor, nombre: str, maximo: int):
    return None if valor is None else _texto(valor, nombre, maximo)


def _guid(valor, nombre: str = "Id") -> str:
    if not isinstance(valor, str) or not GUID.match(valor):
        raise ErrorCuaderno(f"El identificador «{nombre}» no es válido.")
    return valor


def _fecha(valor, nombre: str = "Date", opcional: bool = False):
    if opcional and valor is None:
        return None
    if not isinstance(valor, str) or not FECHA.match(valor):
        raise ErrorCuaderno(f"La fecha «{nombre}» no es válida.")
    return valor


def validar(cuaderno) -> dict:
    """Comprueba la forma del cuaderno (la misma que el Journal de Windows) y devuelve solo los campos conocidos."""
    if not isinstance(cuaderno, dict):
        raise ErrorCuaderno("El cuaderno no tiene un formato válido.")
    listas = {}
    for nombre in ("Readings", "Reports", "Topics", "Timeline"):
        valor = cuaderno.get(nombre, [])
        if not isinstance(valor, list) or len(valor) > 20000:
            raise ErrorCuaderno(f"La lista «{nombre}» no es válida.")
        listas[nombre] = valor

    informes, ids_informes = [], set()
    for r in listas["Reports"]:
        if not isinstance(r, dict):
            raise ErrorCuaderno("Un informe no es válido.")
        fotos = r.get("Photos")
        if fotos is not None:
            if not isinstance(fotos, list) or len(fotos) > 24:
                raise ErrorCuaderno("Las fotos de un informe no son válidas.")
            fotos = [{"Id": _guid(f.get("Id")), "Rotation": f.get("Rotation", 0)} for f in fotos if isinstance(f, dict)]
            if any(f["Rotation"] not in (0, 1, 2, 3) for f in fotos):
                raise ErrorCuaderno("Las fotos de un informe no son válidas.")
        extension = _texto(r.get("Extension", ""), "Extension", 8)
        if extension not in ("", ".pdf", ".png", ".jpg", ".jpeg"):
            raise ErrorCuaderno("El tipo de documento de un informe no es válido.")
        informe = {
            "Id": _guid(r.get("Id")), "Date": _fecha(r.get("Date")), "Title": _texto(r.get("Title"), "Title", 300, False),
            "Kind": _texto(r.get("Kind"), "Kind", 100), "Extension": extension, "Notes": _texto(r.get("Notes", ""), "Notes", 20000),
            "TopicId": None if r.get("TopicId") is None else _guid(r.get("TopicId"), "TopicId"), "Photos": fotos,
            "Status": _opcional(r.get("Status"), "Status", 60), "ExpectedDate": _fecha(r.get("ExpectedDate"), "ExpectedDate", True),
            "Laboratory": _opcional(r.get("Laboratory"), "Laboratory", 200), "SourceUrl": _opcional(r.get("SourceUrl"), "SourceUrl", 2000),
        }
        if informe["Id"] in ids_informes:
            raise ErrorCuaderno("Hay dos informes con el mismo identificador.")
        ids_informes.add(informe["Id"])
        informes.append(informe)

    resultados = []
    for x in listas["Readings"]:
        if not isinstance(x, dict) or not isinstance(x.get("Value"), (int, float)) or isinstance(x.get("Value"), bool):
            raise ErrorCuaderno("Un resultado no es válido.")
        informe = x.get("ReportId")
        if informe is not None and _guid(informe, "ReportId") not in ids_informes:
            raise ErrorCuaderno("Un resultado apunta a un informe que no existe.")
        pagina = x.get("Page")
        if pagina is not None and (not isinstance(pagina, int) or isinstance(pagina, bool) or not 0 < pagina < 10000):
            raise ErrorCuaderno("La página de un resultado no es válida.")
        resultados.append({
            "Id": _guid(x.get("Id")), "Date": _fecha(x.get("Date")), "Marker": _texto(x.get("Marker"), "Marker", 200, False),
            "Value": x["Value"], "Unit": _texto(x.get("Unit", ""), "Unit", 50), "Range": _texto(x.get("Range", ""), "Range", 200),
            "ReportId": informe, "Page": pagina, "Qualifier": _opcional(x.get("Qualifier"), "Qualifier", 4),
            "ReportedValue": _opcional(x.get("ReportedValue"), "ReportedValue", 60), "Method": _opcional(x.get("Method"), "Method", 200),
        })

    linea = []
    for e in listas["Timeline"]:
        if not isinstance(e, dict):
            raise ErrorCuaderno("Una anotación no es válida.")
        linea.append({"Id": _guid(e.get("Id")), "Date": _fecha(e.get("Date")), "Kind": _texto(e.get("Kind"), "Kind", 60, False),
                      "Title": _texto(e.get("Title"), "Title", 300, False), "Notes": _texto(e.get("Notes", ""), "Notes", 20000)})

    # Las fichas de I+D, con los campos del Topic de Windows.
    fichas, ids_fichas = [], set()
    for t in listas["Topics"]:
        if not isinstance(t, dict):
            raise ErrorCuaderno("Una ficha de I+D no es válida.")
        enlaces = t.get("AdvanceLinks")
        if enlaces is not None and (not isinstance(enlaces, list) or len(enlaces) > 50 or
                                    not all(isinstance(e, str) and len(e) <= 2000 for e in enlaces)):
            raise ErrorCuaderno("Los avances vinculados de una ficha no son válidos.")
        ficha = {
            "Id": _guid(t.get("Id")), "Title": _texto(t.get("Title"), "Title", 300, False),
            "Status": _texto(t.get("Status"), "Status", 60, False), "Question": _texto(t.get("Question", ""), "Question", 5000),
            "Findings": _texto(t.get("Findings", ""), "Findings", 50000), "Source": _texto(t.get("Source", ""), "Source", 2000),
            "ReviewedOn": _fecha(t.get("ReviewedOn"), "ReviewedOn", True),
            "Population": _opcional(t.get("Population"), "Population", 5000),
            "OpenQuestions": _opcional(t.get("OpenQuestions"), "OpenQuestions", 5000), "AdvanceLinks": enlaces,
        }
        if ficha["Id"] in ids_fichas:
            raise ErrorCuaderno("Hay dos fichas de I+D con el mismo identificador.")
        ids_fichas.add(ficha["Id"])
        fichas.append(ficha)
    if any(r["TopicId"] is not None and r["TopicId"] not in ids_fichas for r in informes):
        raise ErrorCuaderno("Un informe apunta a una ficha de I+D que no existe.")
    consulta = _texto(cuaderno.get("Consultation", ""), "Consultation", 50000)
    return {"Readings": resultados, "Reports": informes, "Topics": fichas, "Timeline": linea, "Consultation": consulta,
            "Daily": _diario(cuaderno.get("Daily") or []), "Medications": _medicacion(cuaderno.get("Medications") or [])}


def _escala(valor, nombre: str, maximo: int):
    if valor is None:
        return None
    if not isinstance(valor, int) or isinstance(valor, bool) or not 0 <= valor <= maximo:
        raise ErrorCuaderno(f"El valor «{nombre}» del diario no es válido.")
    return valor


def _diario(entradas) -> list:
    """Un registro por día: dolor, deposiciones, sangre, cansancio y ánimo (escalas de 0 a 10)."""
    if not isinstance(entradas, list) or len(entradas) > 20000:
        raise ErrorCuaderno("El diario no es válido.")
    limpias, dias = [], set()
    for d in entradas:
        if not isinstance(d, dict) or (d.get("Blood") is not None and not isinstance(d.get("Blood"), bool)):
            raise ErrorCuaderno("Un día del diario no es válido.")
        dia = {"Id": _guid(d.get("Id")), "Date": _fecha(d.get("Date")), "Pain": _escala(d.get("Pain"), "Pain", 10),
               "Stools": _escala(d.get("Stools"), "Stools", 50), "Blood": d.get("Blood"),
               "Fatigue": _escala(d.get("Fatigue"), "Fatigue", 10), "Mood": _escala(d.get("Mood"), "Mood", 10),
               "Notes": _texto(d.get("Notes") or "", "Notes", 2000)}
        if dia["Date"] in dias:
            raise ErrorCuaderno("Hay dos registros del diario el mismo día.")
        dias.add(dia["Date"])
        limpias.append(dia)
    return limpias


def _medicacion(lista) -> list:
    """Lo que toma: nombre, dosis, cómo, horas de aviso, desde y hasta."""
    if not isinstance(lista, list) or len(lista) > 500:
        raise ErrorCuaderno("La medicación no es válida.")
    limpias = []
    for m in lista:
        if not isinstance(m, dict):
            raise ErrorCuaderno("Un medicamento no es válido.")
        horas = m.get("Times") or []
        if not isinstance(horas, list) or len(horas) > 8 or not all(isinstance(h, str) and HORA.match(h) for h in horas):
            raise ErrorCuaderno("Las horas de aviso de un medicamento no son válidas (HH:MM).")
        if not isinstance(m.get("Remind", False), bool):
            raise ErrorCuaderno("Un medicamento no es válido.")
        medicamento = {"Id": _guid(m.get("Id")), "Name": _texto(m.get("Name"), "Name", 200, False),
                       "Dose": _texto(m.get("Dose") or "", "Dose", 200), "Schedule": _texto(m.get("Schedule") or "", "Schedule", 500),
                       "Times": sorted(set(horas)), "Start": _fecha(m.get("Start"), "Start", True),
                       "End": _fecha(m.get("End"), "End", True), "Remind": m.get("Remind", False),
                       "Notes": _texto(m.get("Notes") or "", "Notes", 2000)}
        if medicamento["Start"] and medicamento["End"] and medicamento["End"] < medicamento["Start"]:
            raise ErrorCuaderno(f"«{medicamento['Name']}» termina antes de empezar.")
        limpias.append(medicamento)
    return limpias


def activa(medicamento: dict, hoy: str) -> bool:
    return (not medicamento.get("Start") or medicamento["Start"] <= hoy) and (not medicamento.get("End") or medicamento["End"] >= hoy)


def documentos_de(cuaderno: dict) -> set[str]:
    """Los documentos que usa el cuaderno: el del informe (si tiene extensión) y cada foto."""
    ids = set()
    for informe in cuaderno["Reports"]:
        if informe["Extension"]:
            ids.add(informe["Id"])
        for foto in informe.get("Photos") or []:
            ids.add(foto["Id"])
    return ids


def validar_chat(hilo):
    if not isinstance(hilo, dict) or not isinstance(hilo.get("Turns"), list):
        raise ErrorCuaderno("Conversación inválida.")
    _guid(hilo.get("Id"))
    _texto(hilo.get("Title"), "Title", 500)
    for campo in ("Summary", "Context"):
        _opcional(hilo.get(campo), campo, 100000)
    try:
        fecha = datetime.fromisoformat(_texto(hilo.get("Updated"), "Updated", 40))
        if fecha.tzinfo is None:
            raise ValueError
    except ValueError:
        raise ErrorCuaderno("Fecha inválida.")
    for turno in hilo["Turns"]:
        if not isinstance(turno, dict):
            raise ErrorCuaderno("Turno inválido.")
        _guid(turno.get("Id"))
        _texto(turno.get("Question"), "Question", 100000)
        _opcional(turno.get("Answer"), "Answer", 200000)


def contiene(a, b):
    """Una respuesta completa sustituye a la misma pregunta pendiente, nunca a otra respuesta."""
    return (a.get("Context") == b.get("Context") and
            (not b.get("Summary") or a.get("Summary") == b["Summary"]) and
            len(a["Turns"]) >= len(b["Turns"]) and
            all(x["Question"] == y["Question"] and (not y.get("Answer") or x.get("Answer") == y["Answer"])
                for x, y in zip(a["Turns"], b["Turns"])))


class Almacen:
    def __init__(self, raiz: Path, cifrador: Cifrador):
        self.raiz = raiz
        self.cifrador = cifrador
        self.cerrojo = threading.RLock()  # guardar -> leer -> areas

    def _json(self, ruta, clave, inicial):
        if not ruta.exists():
            return inicial
        return json.loads(self.cifrador.descifrar(ruta.read_bytes(), clave.encode()))

    def _guardar_json(self, ruta, clave, valor):
        datos = json.dumps(valor, ensure_ascii=False, separators=(",", ":")).encode()
        self._escribir(ruta, self.cifrador.cifrar(datos, clave.encode()))

    def areas(self, nombres=()):
        if not isinstance(nombres, (list, tuple)) or len(nombres) > 500:
            raise ErrorCuaderno("Lista de enfermedades inválida.")
        ruta = self.raiz / "areas.bin"
        with self.cerrojo:
            areas = self._json(ruta, "areas", {})
            antes = len(areas)
            for original in nombres:
                nombre = " ".join(unicodedata.normalize("NFKC", _texto(original, "nombre", 200)).split())
                if (not nombre or len(nombre.encode("utf-16-le")) > 120 or
                        not any(c.isalpha() or c.isdecimal() for c in nombre) or
                        any(c in '<>:"/\\|?*' or unicodedata.category(c) == 'Cc' for c in nombre)
                        or nombre.lower() in CUADERNOS):
                    raise ErrorCuaderno("Nombre de enfermedad inválido.")
                # Coincide con HealthArea.Custom y ToUpperInvariant (sin expansiones).
                mayus = "".join(c.upper() if len(c.upper()) == 1 and c != "ı" else c for c in nombre)
                clave = "custom-" + hashlib.sha256(mayus.encode()).hexdigest()[:32]
                areas.setdefault(clave, nombre)
            if len(areas) > 500:
                raise ErrorCuaderno("Demasiados cuadernos.")
            if len(areas) != antes:
                self._guardar_json(ruta, "areas", areas)
            return areas

    def chats(self, datos):
        area = datos.get("area")
        ruta = self._carpeta(area) / "chats.bin"
        clave = area + "/chats"
        nuevos, bajas = datos.get("threads", []), datos.get("deleted", [])
        if not isinstance(nuevos, list) or not isinstance(bajas, list):
            raise ErrorCuaderno("Historial inválido.")
        with self.cerrojo:
            estado = self._json(ruta, clave, {"threads": {}, "deleted": [], "version": 0})
            hilos = estado["threads"]
            borrados = set(estado["deleted"])
            cambio = False
            for ident in bajas:
                if _guid(ident) not in borrados:
                    borrados.add(ident)
                    hilos.pop(ident, None)
                    cambio = True
            for hilo in nuevos:
                validar_chat(hilo)
                ident = hilo["Id"]
                while ident not in borrados:
                    previo = hilos.get(ident)
                    if previo and contiene(previo, hilo):
                        break
                    if not previo or contiene(hilo, previo):
                        hilos[ident] = dict(hilo, Id=ident)
                        cambio = True
                        break
                    # Dos continuaciones incompatibles. Conserva ambas incluso al reintentar.
                    ident = str(uuid.uuid5(uuid.UUID(ident), json.dumps(hilo["Turns"], sort_keys=True)))
            if cambio:
                estado["version"] += 1
                estado["deleted"] = sorted(borrados)
                self._guardar_json(ruta, clave, estado)
            if datos.get("version") == estado["version"] and not nuevos and not bajas:
                return {"version": estado["version"]}
            return {"version": estado["version"], "threads": list(hilos.values()), "deleted": estado["deleted"]}

    def _carpeta(self, area: str) -> Path:
        if area not in CUADERNOS and (not isinstance(area, str) or
                not re.fullmatch("custom-[a-f0-9]{32}", area) or area not in self.areas()):
            raise ErrorCuaderno("Ese cuaderno no existe.", 404)
        return self.raiz / area

    def _escribir(self, ruta: Path, datos: bytes):
        ruta.parent.mkdir(parents=True, exist_ok=True)
        temporal = ruta.with_name(f".{secrets.token_hex(8)}.tmp")
        with open(temporal, "wb") as salida:
            salida.write(datos)
            salida.flush()
            os.fsync(salida.fileno())
        os.replace(temporal, ruta)

    def leer(self, area: str) -> dict:
        ruta = self._carpeta(area) / "cuaderno.bin"
        if not ruta.exists():
            return {"version": 0, "cuaderno": json.loads(json.dumps(VACIO))}
        sobre = json.loads(self.cifrador.descifrar(ruta.read_bytes(), area.encode()))
        return {"version": sobre["version"], "cuaderno": sobre["cuaderno"]}

    def guardar(self, area: str, version, cuaderno) -> int:
        if not isinstance(version, int) or isinstance(version, bool):
            raise ErrorCuaderno("Falta la versión del cuaderno.")
        limpio = validar(cuaderno)
        carpeta = self._carpeta(area)
        with self.cerrojo:
            actual = self.leer(area)
            if actual["version"] != version:
                raise ErrorCuaderno("El cuaderno ha cambiado desde otro equipo. Se ha vuelto a cargar: repite el cambio.", 409)
            # Una versión antigua de Windows no conoce el diario ni la medicación y no los manda: se conservan los guardados.
            for apartado in ("Daily", "Medications"):
                if isinstance(cuaderno, dict) and apartado not in cuaderno:
                    limpio[apartado] = actual["cuaderno"].get(apartado, [])
            datos = json.dumps({"version": version + 1, "cuaderno": limpio}, ensure_ascii=False).encode("utf-8")
            if len(datos) > MAX_CUADERNO:
                raise ErrorCuaderno("El cuaderno es demasiado grande.", 413)
            faltan = documentos_de(limpio) - {p.stem for p in (carpeta / "documentos").glob("*.bin")}
            if faltan:
                raise ErrorCuaderno("Falta subir algún documento del informe. Vuelve a intentarlo.", 409)
            self._escribir(carpeta / "cuaderno.bin", self.cifrador.cifrar(datos, area.encode()))
            # Los documentos que ya no usa ningún informe se borran.
            sobran = {p.stem for p in (carpeta / "documentos").glob("*.bin")} - documentos_de(limpio) - self._pendientes(carpeta)
            for documento in sobran:
                (carpeta / "documentos" / f"{documento}.bin").unlink(missing_ok=True)
        return version + 1

    def _pendientes(self, carpeta: Path) -> set[str]:
        """Documentos subidos hace menos de una hora: pueden ser de un informe que se está guardando ahora."""
        import time
        limite = time.time() - 3600
        return {p.stem for p in (carpeta / "documentos").glob("*.bin") if p.stat().st_mtime > limite}

    def subir_documento(self, area: str, ident: str, tipo: str, datos: bytes):
        _guid(ident, "documento")
        if tipo not in TIPOS_DOCUMENTO:
            raise ErrorCuaderno("Solo se admiten fotos JPG o PNG y PDF.", 415)
        if not 0 < len(datos) <= MAX_DOCUMENTO:
            raise ErrorCuaderno("El documento debe ocupar como mucho 35 MB.", 413)
        firma = {"image/jpeg": b"\xff\xd8\xff", "image/png": b"\x89PNG", "application/pdf": b"%PDF"}[tipo]
        if not datos.startswith(firma):
            raise ErrorCuaderno("El archivo no es del tipo indicado.", 415)
        sobre = json.dumps({"tipo": tipo}).encode() + b"\n" + datos
        self._escribir(self._carpeta(area) / "documentos" / f"{ident}.bin",
                       self.cifrador.cifrar(sobre, f"{area}/{ident}".encode()))

    def leer_documento(self, area: str, ident: str) -> tuple[str, bytes]:
        _guid(ident, "documento")
        ruta = self._carpeta(area) / "documentos" / f"{ident}.bin"
        if not ruta.exists():
            raise ErrorCuaderno("Ese documento no existe.", 404)
        cabecera, _, datos = self.cifrador.descifrar(ruta.read_bytes(), f"{area}/{ident}".encode()).partition(b"\n")
        return json.loads(cabecera)["tipo"], datos


TOMA = re.compile(r"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\|([01]\d|2[0-3]):[0-5]\d$")


class Tomas:
    """Las tomas marcadas como «Tomada» en el iPhone: {día: ["idMedicamento|HH:MM", ...]}, aparte del cuaderno.

    Solo guarda identificadores y horas (no nombres), en la carpeta de datos del servicio. Se conservan 120 días.
    """

    def __init__(self, carpeta: Path):
        self.ruta = carpeta / "tomas.json"
        self.cerrojo = threading.Lock()

    def leer(self) -> dict:
        try:
            datos = json.loads(self.ruta.read_text(encoding="utf-8"))
            return datos if isinstance(datos, dict) else {}
        except (OSError, ValueError):
            return {}

    def del_dia(self, dia: str) -> list[str]:
        _fecha(dia, "dia")
        return sorted(self.leer().get(dia, []))

    def marcar(self, dia: str, clave: str, tomada: bool):
        _fecha(dia, "dia")
        if not isinstance(clave, str) or not TOMA.match(clave) or not isinstance(tomada, bool):
            raise ErrorCuaderno("La toma no es válida.")
        import datetime
        limite = (datetime.date.fromisoformat(dia) - datetime.timedelta(days=120)).isoformat()
        with self.cerrojo:
            datos = {d: v for d, v in self.leer().items() if d >= limite}
            claves = set(datos.get(dia, []))
            if tomada:
                claves.add(clave)
            else:
                claves.discard(clave)
            datos[dia] = sorted(claves)
            self.ruta.parent.mkdir(parents=True, exist_ok=True)
            temporal = self.ruta.with_name(f".{secrets.token_hex(6)}.tmp")
            temporal.write_text(json.dumps(datos), encoding="utf-8")
            os.replace(temporal, self.ruta)


def resumen_para_ia(cuaderno: dict, maximo: int = 8000, hoy: str | None = None) -> str:
    """Los datos del cuaderno en texto, para que la IA los tenga en cuenta: lo más reciente primero y acotado."""
    import datetime
    hoy = hoy or datetime.date.today().isoformat()
    partes = []
    medicacion = [m for m in cuaderno.get("Medications", []) if activa(m, hoy)]
    if medicacion:
        partes.append("Medicación actual:")
        for m in medicacion:
            detalle = " · ".join(x for x in (m.get("Dose"), m.get("Schedule"), f"desde {m['Start']}" if m.get("Start") else "") if x)
            partes.append(f"- {m['Name']}" + (f" ({detalle})" if detalle else ""))
    diario = sorted(cuaderno.get("Daily", []), key=lambda d: d["Date"], reverse=True)[:14]
    if diario:
        partes.append("Diario de síntomas, últimos días (dolor, cansancio y ánimo de 0 a 10):")
        for d in diario:
            datos = [f"dolor {d['Pain']}" if d.get("Pain") is not None else "",
                     f"{d['Stools']} deposiciones" if d.get("Stools") is not None else "",
                     ("con sangre" if d["Blood"] else "sin sangre") if d.get("Blood") is not None else "",
                     f"cansancio {d['Fatigue']}" if d.get("Fatigue") is not None else "",
                     f"ánimo {d['Mood']}" if d.get("Mood") is not None else "", d.get("Notes", "")[:200]]
            partes.append(f"- {d['Date']}: " + ", ".join(x for x in datos if x))
    resultados = sorted(cuaderno.get("Readings", []), key=lambda r: r["Date"], reverse=True)[:60]
    if resultados:
        partes.append("Resultados (más recientes primero):")
        for r in resultados:
            valor = r.get("ReportedValue") or f"{r.get('Qualifier') or ''}{r['Value']:g}"
            extra = f" (rango {r['Range']})" if r.get("Range") else ""
            partes.append(f"- {r['Date']} · {r['Marker']}: {valor} {r.get('Unit', '')}{extra}".rstrip())
    linea = sorted(cuaderno.get("Timeline", []), key=lambda e: e["Date"], reverse=True)[:40]
    if linea:
        partes.append("Línea de tiempo (más recientes primero):")
        for e in linea:
            notas = f": {e['Notes'][:300]}" if e.get("Notes") else ""
            partes.append(f"- {e['Date']} · {e['Kind']} · {e['Title']}{notas}")
    citas = sorted((e for e in cuaderno.get("Timeline", []) if e.get("Kind") == "Cita" and e["Date"] >= hoy),
                   key=lambda e: e["Date"])[:5]
    if citas:
        partes.append("Próximas citas:")
        partes.extend(f"- {e['Date']} · {e['Title']}" + (f": {e['Notes'][:200]}" if e.get("Notes") else "") for e in citas)
    informes = sorted(cuaderno.get("Reports", []), key=lambda r: r["Date"], reverse=True)[:30]
    if informes:
        partes.append("Informes guardados:")
        for r in informes:
            notas = f": {r['Notes'][:200]}" if r.get("Notes") else ""
            partes.append(f"- {r['Date']} · {r['Kind']} · {r['Title']}{notas}")
    texto = "\n".join(partes)
    return texto if len(texto) <= maximo else texto[:maximo].rsplit("\n", 1)[0] + "\n[…]"

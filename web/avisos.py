"""Recordatorios en el iPhone: notificaciones Web Push (RFC 8291 y RFC 8292) enviadas por el propio servidor.

- El iPhone se suscribe desde la app (tiene que estar en la pantalla de inicio, iOS 16.4 o posterior).
- Cada medio minuto se mira la medicación con «Avisarme» y sus horas, y las citas de la línea de tiempo: la víspera a
  las 19:00 y el mismo día a las 9:00 (hora de Madrid). Cada aviso se manda una sola vez.
- Si a los 30 minutos de una toma no se ha pulsado «Tomada» en la app, se vuelve a avisar una vez.
- Las claves VAPID y las suscripciones se guardan en la carpeta de datos (solo las lee el servicio).
"""

from __future__ import annotations

import base64
import datetime
import json
import os
import secrets
import struct
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path
from zoneinfo import ZoneInfo

import cuaderno

try:
    ZONA = ZoneInfo(os.environ.get("EII_ZONA", "Europe/Madrid"))
except Exception:  # noqa: BLE001 - sin base de zonas horarias (Python de Windows): hora de Madrid sin cambio de verano
    ZONA = datetime.timezone(datetime.timedelta(hours=1), "Europe/Madrid")
MARGEN = datetime.timedelta(minutes=15)  # si el servidor estaba parado justo a la hora, aún avisa durante este rato
SEGUNDO = datetime.timedelta(minutes=30)  # sin «Tomada» a los 30 minutos, se recuerda otra vez
TITULOS = {"eii-chron": "EII-Chron", "epoc": "EPOC", "hipoacusia": "Hipoacusia"}


def b64u(datos: bytes) -> str:
    return base64.urlsafe_b64encode(datos).rstrip(b"=").decode()


def unb64u(texto: str) -> bytes:
    return base64.urlsafe_b64decode(texto + "=" * (-len(texto) % 4))


# ---------- Cifrado del mensaje (RFC 8291, aes128gcm) ----------

def cifrar(mensaje: bytes, p256dh: str, auth: str, sal: bytes | None = None, privada=None) -> bytes:
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import ec
    from cryptography.hazmat.primitives.ciphers.aead import AESGCM
    from cryptography.hazmat.primitives.kdf.hkdf import HKDF

    publica_ua = unb64u(p256dh)
    secreto = unb64u(auth)
    privada = privada or ec.generate_private_key(ec.SECP256R1())
    publica_as = privada.public_key().public_bytes(serialization.Encoding.X962, serialization.PublicFormat.UncompressedPoint)
    compartido = privada.exchange(ec.ECDH(), ec.EllipticCurvePublicKey.from_encoded_point(ec.SECP256R1(), publica_ua))
    ikm = HKDF(hashes.SHA256(), 32, salt=secreto, info=b"WebPush: info\x00" + publica_ua + publica_as).derive(compartido)
    sal = sal or secrets.token_bytes(16)
    cek = HKDF(hashes.SHA256(), 16, salt=sal, info=b"Content-Encoding: aes128gcm\x00").derive(ikm)
    nonce = HKDF(hashes.SHA256(), 12, salt=sal, info=b"Content-Encoding: nonce\x00").derive(ikm)
    cuerpo = AESGCM(cek).encrypt(nonce, mensaje + b"\x02", None)
    return sal + struct.pack(">I", 4096) + bytes([len(publica_as)]) + publica_as + cuerpo


# ---------- Claves VAPID (RFC 8292) ----------

class Vapid:
    def __init__(self, carpeta: Path):
        from cryptography.hazmat.primitives import serialization
        from cryptography.hazmat.primitives.asymmetric import ec
        ruta = carpeta / "vapid.pem"
        if ruta.exists():
            self.privada = serialization.load_pem_private_key(ruta.read_bytes(), None)
        else:
            self.privada = ec.generate_private_key(ec.SECP256R1())
            carpeta.mkdir(parents=True, exist_ok=True)
            pem = self.privada.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.PKCS8,
                                             serialization.NoEncryption())
            descriptor = os.open(ruta, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
            with os.fdopen(descriptor, "wb") as salida:
                salida.write(pem)
        self.publica = self.privada.public_key().public_bytes(serialization.Encoding.X962,
                                                              serialization.PublicFormat.UncompressedPoint)

    def cabecera(self, destino: str, sujeto: str) -> str:
        from cryptography.hazmat.primitives import hashes
        from cryptography.hazmat.primitives.asymmetric import ec
        from cryptography.hazmat.primitives.asymmetric.utils import decode_dss_signature
        partes = urllib.parse.urlsplit(destino)
        cabeza = b64u(json.dumps({"typ": "JWT", "alg": "ES256"}).encode())
        datos = b64u(json.dumps({"aud": f"{partes.scheme}://{partes.netloc}", "exp": int(time.time()) + 12 * 3600,
                                 "sub": sujeto}).encode())
        r, s = decode_dss_signature(self.privada.sign(f"{cabeza}.{datos}".encode(), ec.ECDSA(hashes.SHA256())))
        firma = b64u(r.to_bytes(32, "big") + s.to_bytes(32, "big"))
        return f"vapid t={cabeza}.{datos}.{firma}, k={b64u(self.publica)}"


# ---------- Suscripciones y envío ----------

class Avisos:
    esquemas: tuple[str, ...] = ("https://",)  # los servicios de push reales siempre van por HTTPS

    def __init__(self, carpeta: Path, almacen: "cuaderno.Almacen", sujeto: str):
        self.carpeta = carpeta
        self.almacen = almacen
        self.sujeto = sujeto
        self.vapid = Vapid(carpeta)
        self.tomas = cuaderno.Tomas(carpeta)
        self.cerrojo = threading.Lock()
        self.ruta_suscripciones = carpeta / "suscripciones.json"
        self.ruta_enviados = carpeta / "avisos-enviados.json"
        self.suscripciones: list[dict] = self._leer(self.ruta_suscripciones, [])
        self.enviados: dict[str, str] = self._leer(self.ruta_enviados, {})

    @staticmethod
    def _leer(ruta: Path, defecto):
        try:
            return json.loads(ruta.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            return defecto

    def _guardar(self, ruta: Path, datos):
        temporal = ruta.with_name(f".{secrets.token_hex(6)}.tmp")
        temporal.write_text(json.dumps(datos, ensure_ascii=False), encoding="utf-8")
        os.chmod(temporal, 0o600)
        os.replace(temporal, ruta)

    @property
    def clave_publica(self) -> str:
        return b64u(self.vapid.publica)

    def suscribir(self, suscripcion: dict):
        destino = suscripcion.get("endpoint") if isinstance(suscripcion, dict) else None
        claves = suscripcion.get("keys") if isinstance(suscripcion, dict) else None
        if not (isinstance(destino, str) and destino.startswith(self.esquemas) and len(destino) < 2000 and isinstance(claves, dict)
                and isinstance(claves.get("p256dh"), str) and isinstance(claves.get("auth"), str)):
            raise cuaderno.ErrorCuaderno("La suscripción a los avisos no es válida.")
        with self.cerrojo:
            self.suscripciones = [s for s in self.suscripciones if s["endpoint"] != destino][-19:]
            self.suscripciones.append({"endpoint": destino, "keys": {"p256dh": claves["p256dh"], "auth": claves["auth"]}})
            self._guardar(self.ruta_suscripciones, self.suscripciones)

    def baja(self, destino: str):
        with self.cerrojo:
            self.suscripciones = [s for s in self.suscripciones if s["endpoint"] != destino]
            self._guardar(self.ruta_suscripciones, self.suscripciones)

    def enviar(self, titulo: str, texto: str, etiqueta: str) -> int:
        """Manda el aviso a todos los teléfonos suscritos. Devuelve a cuántos llegó."""
        mensaje = json.dumps({"title": titulo, "body": texto, "tag": etiqueta, "url": "/"}, ensure_ascii=False).encode()
        entregados, caducados = 0, []
        for s in list(self.suscripciones):
            peticion = urllib.request.Request(s["endpoint"], method="POST", data=cifrar(mensaje, s["keys"]["p256dh"], s["keys"]["auth"]),
                                              headers={"Authorization": self.vapid.cabecera(s["endpoint"], self.sujeto),
                                                       "Content-Encoding": "aes128gcm", "Content-Type": "application/octet-stream",
                                                       "TTL": "3600", "Urgency": "high"})
            try:
                with urllib.request.urlopen(peticion, timeout=20):
                    entregados += 1
            except urllib.error.HTTPError as error:
                if error.code in (404, 410):
                    caducados.append(s["endpoint"])  # el teléfono quitó el permiso o borró la app
            except (urllib.error.URLError, OSError):
                pass
        for destino in caducados:
            self.baja(destino)
        return entregados

    # ---------- Qué toca avisar ----------

    def pendientes(self, ahora: datetime.datetime) -> list[tuple[str, str, str]]:
        """(clave única, título, texto) de los avisos que tocan ahora y no se han mandado."""
        hoy = ahora.date()
        avisos = []
        marcadas: set[str] | None = None  # las tomas de hoy, solo se leen si hace falta
        for area in cuaderno.CUADERNOS:
            try:
                datos = self.almacen.leer(area)["cuaderno"]
            except Exception:  # noqa: BLE001 - un cuaderno ilegible no para los demás
                continue
            for m in datos.get("Medications", []):
                if not m.get("Remind") or not cuaderno.activa(m, hoy.isoformat()):
                    continue
                for hora in m.get("Times", []):
                    momento = datetime.datetime.combine(hoy, datetime.time.fromisoformat(hora), ZONA)
                    if momento <= ahora < momento + MARGEN:
                        dosis = f" ({m['Dose']})" if m.get("Dose") else ""
                        avisos.append((f"med|{m['Id']}|{hoy}|{hora}", "💊 Hora de la medicación", f"{m['Name']}{dosis} · {hora}"))
                    if momento + SEGUNDO <= ahora < momento + SEGUNDO + MARGEN:
                        if marcadas is None:
                            marcadas = set(self.tomas.del_dia(hoy.isoformat()))
                        if f"{m['Id']}|{hora}" not in marcadas:
                            avisos.append((f"med2|{m['Id']}|{hoy}|{hora}", "💊 ¿Ya la has tomado?",
                                           f"{m['Name']} · {hora}. Si ya la tomaste, márcala como «Tomada» en la app."))
            for e in datos.get("Timeline", []):
                if e.get("Kind") != "Cita":
                    continue
                dia = datetime.date.fromisoformat(e["Date"])
                for cuando, momento, texto in (
                        ("vispera", datetime.datetime.combine(dia - datetime.timedelta(days=1), datetime.time(19), ZONA), "Mañana"),
                        ("hoy", datetime.datetime.combine(dia, datetime.time(9), ZONA), "Hoy")):
                    if momento <= ahora < momento + MARGEN:
                        avisos.append((f"cita|{e['Id']}|{cuando}|{dia}", f"📅 Cita · {TITULOS[area]}", f"{texto}: {e['Title']}"))
        return [a for a in avisos if a[0] not in self.enviados]

    def revisar(self, ahora: datetime.datetime | None = None) -> int:
        ahora = ahora or datetime.datetime.now(ZONA)
        mandados = 0
        for clave, titulo, texto in self.pendientes(ahora):
            if self.suscripciones:
                self.enviar(titulo, texto, clave)
            mandados += 1
            with self.cerrojo:
                self.enviados[clave] = ahora.date().isoformat()
        if mandados:
            limite = (ahora.date() - datetime.timedelta(days=3)).isoformat()
            with self.cerrojo:
                self.enviados = {k: v for k, v in self.enviados.items() if v >= limite}
                self._guardar(self.ruta_enviados, self.enviados)
        return mandados

    def arrancar(self):
        def bucle():
            while True:
                try:
                    self.revisar()
                except Exception as error:  # noqa: BLE001 - el bucle no debe morir
                    print(f"Avisos: {error}", flush=True)
                time.sleep(30)
        threading.Thread(target=bucle, name="avisos", daemon=True).start()

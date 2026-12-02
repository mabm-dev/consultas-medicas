"""Pruebas de los recordatorios. Necesitan cryptography (en Debian: python3-cryptography); sin ella se saltan.

    python -m unittest -v test_avisos
"""

import base64
import datetime
import json
import shutil
import struct
import tempfile
import threading
import unittest
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

import cuaderno

try:
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import ec
    from cryptography.hazmat.primitives.asymmetric.utils import encode_dss_signature
    from cryptography.hazmat.primitives.ciphers.aead import AESGCM
    from cryptography.hazmat.primitives.kdf.hkdf import HKDF
    import avisos
    HAY = True
except ImportError:
    HAY = False


def descifrar(cuerpo: bytes, privada_ua, auth: bytes) -> bytes:
    """Lo que hace el teléfono al recibir el aviso (RFC 8291), para comprobar que el cifrado es correcto."""
    sal, _, largo = cuerpo[:16], cuerpo[16:20], cuerpo[20]
    publica_as = cuerpo[21:21 + largo]
    publica_ua = privada_ua.public_key().public_bytes(serialization.Encoding.X962, serialization.PublicFormat.UncompressedPoint)
    compartido = privada_ua.exchange(ec.ECDH(), ec.EllipticCurvePublicKey.from_encoded_point(ec.SECP256R1(), publica_as))
    ikm = HKDF(hashes.SHA256(), 32, salt=auth, info=b"WebPush: info\x00" + publica_ua + publica_as).derive(compartido)
    cek = HKDF(hashes.SHA256(), 16, salt=sal, info=b"Content-Encoding: aes128gcm\x00").derive(ikm)
    nonce = HKDF(hashes.SHA256(), 12, salt=sal, info=b"Content-Encoding: nonce\x00").derive(ikm)
    texto = AESGCM(cek).decrypt(nonce, cuerpo[21 + largo:], None)
    assert texto.endswith(b"\x02")
    return texto[:-1]


class Telefono(BaseHTTPRequestHandler):
    """El servicio de push de Apple, simulado: guarda lo recibido; un endpoint «caducado» devuelve 410."""
    recibido: list = []

    def log_message(self, *args):
        pass

    def do_POST(self):
        cuerpo = self.rfile.read(int(self.headers["Content-Length"]))
        Telefono.recibido.append((self.path, dict(self.headers), cuerpo))
        self.send_response(410 if self.path.endswith("caducado") else 201)
        self.send_header("Content-Length", "0")
        self.end_headers()


def nuevo_id():
    return str(uuid.uuid4())


@unittest.skipUnless(HAY, "falta cryptography")
class PruebasAvisos(unittest.TestCase):
    def setUp(self):
        self.carpeta = Path(tempfile.mkdtemp())
        self.almacen = cuaderno.Almacen(self.carpeta, cuaderno.Cifrador(None, sin_cifrar=True))
        self.avisos = avisos.Avisos(self.carpeta, self.almacen, "https://eii-salud.ejemplo.ts.net")
        self.avisos.esquemas = ("https://", "http://127.0.0.1:")  # solo en la prueba: el teléfono simulado no tiene HTTPS
        self.telefono = ThreadingHTTPServer(("127.0.0.1", 0), Telefono)
        threading.Thread(target=self.telefono.serve_forever, daemon=True).start()
        Telefono.recibido = []
        self.privada_ua = ec.generate_private_key(ec.SECP256R1())
        self.auth = b"0123456789abcdef"
        publica = self.privada_ua.public_key().public_bytes(serialization.Encoding.X962, serialization.PublicFormat.UncompressedPoint)
        self.suscripcion = {"endpoint": f"http://127.0.0.1:{self.telefono.server_address[1]}/push/uno",
                            "keys": {"p256dh": avisos.b64u(publica), "auth": avisos.b64u(self.auth)}}

    def tearDown(self):
        self.telefono.shutdown()
        shutil.rmtree(self.carpeta, ignore_errors=True)

    def test_cifrado_se_descifra_como_lo_haria_el_telefono(self):
        mensaje = "Hora de la medicación · ñ".encode()
        cuerpo = avisos.cifrar(mensaje, self.suscripcion["keys"]["p256dh"], self.suscripcion["keys"]["auth"])
        self.assertEqual(struct.unpack(">I", cuerpo[16:20])[0], 4096)
        self.assertEqual(descifrar(cuerpo, self.privada_ua, self.auth), mensaje)

    def test_firma_vapid_valida(self):
        cabecera = self.avisos.vapid.cabecera("https://web.push.apple.com/abc", "https://eii-salud.ejemplo.ts.net")
        token = cabecera.split("t=")[1].split(",")[0]
        clave = cabecera.split("k=")[1]
        cabeza, datos, firma = token.split(".")
        reclamos = json.loads(avisos.unb64u(datos))
        self.assertEqual(reclamos["aud"], "https://web.push.apple.com")
        self.assertEqual(reclamos["sub"], "https://eii-salud.ejemplo.ts.net")
        crudo = avisos.unb64u(firma)
        publica = ec.EllipticCurvePublicKey.from_encoded_point(ec.SECP256R1(), avisos.unb64u(clave))
        publica.verify(encode_dss_signature(int.from_bytes(crudo[:32], "big"), int.from_bytes(crudo[32:], "big")),
                       f"{cabeza}.{datos}".encode(), ec.ECDSA(hashes.SHA256()))
        # La clave se conserva entre arranques.
        self.assertEqual(avisos.Avisos(self.carpeta, self.almacen, "x").clave_publica, self.avisos.clave_publica)

    def test_suscribir_enviar_y_quitar_caducados(self):
        self.avisos.suscribir(self.suscripcion)
        self.avisos.suscribir(self.suscripcion)  # repetida: no se duplica
        caducada = dict(self.suscripcion, endpoint=self.suscripcion["endpoint"].replace("uno", "caducado"))
        self.avisos.suscribir(caducada)
        self.assertEqual(self.avisos.enviar("Título", "Texto", "prueba"), 1)
        self.assertEqual(len(self.avisos.suscripciones), 1)
        ruta, cabeceras, cuerpo = next(r for r in Telefono.recibido if r[0].endswith("uno"))
        self.assertEqual(cabeceras["Content-Encoding"], "aes128gcm")
        self.assertTrue(cabeceras["Authorization"].startswith("vapid t="))
        self.assertEqual(json.loads(descifrar(cuerpo, self.privada_ua, self.auth))["title"], "Título")
        self.assertEqual(avisos.Avisos.esquemas, ("https://",))
        for mala in ({}, {"endpoint": "http://inseguro", "keys": {"p256dh": "a", "auth": "b"}}, {"endpoint": "https://x"}):
            with self.assertRaises(cuaderno.ErrorCuaderno):
                self.avisos.suscribir(mala)

    def test_medicacion_y_citas_a_su_hora_una_sola_vez(self):
        zona = avisos.ZONA
        datos = json.loads(json.dumps(cuaderno.VACIO))
        datos["Medications"] = [
            {"Id": nuevo_id(), "Name": "Azatioprina", "Dose": "50 mg", "Times": ["08:00", "20:00"], "Remind": True},
            {"Id": nuevo_id(), "Name": "Sin aviso", "Times": ["08:00"], "Remind": False},
            {"Id": nuevo_id(), "Name": "Ya terminada", "Times": ["08:00"], "Remind": True, "End": "2026-11-01"},
            {"Id": nuevo_id(), "Name": "Aún no empieza", "Times": ["08:00"], "Remind": True, "Start": "2027-01-01"}]
        datos["Timeline"] = [{"Id": nuevo_id(), "Date": "2026-12-03", "Kind": "Cita", "Title": "Digestivo"},
                             {"Id": nuevo_id(), "Date": "2026-12-03", "Kind": "Nota", "Title": "No es cita"}]
        self.almacen.guardar("eii-chron", 0, datos)
        self.avisos.suscribir(self.suscripcion)

        def en(dia, hora, minuto=0):
            return datetime.datetime(2026, 12, dia, hora, minuto, tzinfo=zona)

        self.assertEqual([t for _, _, t in self.avisos.pendientes(en(2, 8, 5))], ["Azatioprina (50 mg) · 08:00"])
        self.assertEqual(self.avisos.pendientes(en(2, 8, 20)), [])  # pasado el margen de 15 minutos
        self.assertEqual([t for _, _, t in self.avisos.pendientes(en(2, 19, 0))], ["Mañana: Digestivo"])
        self.assertEqual([t for _, _, t in self.avisos.pendientes(en(3, 9, 3))], ["Hoy: Digestivo"])
        self.assertEqual(self.avisos.revisar(en(2, 20, 1)), 1)
        self.assertEqual(self.avisos.revisar(en(2, 20, 2)), 0)  # no se repite
        self.assertEqual(json.loads(descifrar(Telefono.recibido[-1][2], self.privada_ua, self.auth))["body"], "Azatioprina (50 mg) · 20:00")
        # Lo enviado se recuerda tras reiniciar el servidor.
        self.assertEqual(avisos.Avisos(self.carpeta, self.almacen, "x").pendientes(en(2, 20, 3)), [])

    def test_segundo_aviso_si_no_se_marca_tomada(self):
        zona = avisos.ZONA
        id_med = nuevo_id()
        datos = json.loads(json.dumps(cuaderno.VACIO))
        datos["Medications"] = [{"Id": id_med, "Name": "Azatioprina", "Times": ["08:00", "20:00"], "Remind": True},
                                {"Id": nuevo_id(), "Name": "Sin aviso", "Times": ["08:00"], "Remind": False}]
        self.almacen.guardar("eii-chron", 0, datos)

        def en(hora, minuto):
            return datetime.datetime(2026, 12, 2, hora, minuto, tzinfo=zona)

        self.assertEqual(self.avisos.pendientes(en(8, 29)), [])
        segundo = self.avisos.pendientes(en(8, 31))
        self.assertEqual([c.split("|")[0] for c, _, _ in segundo], ["med2"])
        self.assertIn("Azatioprina · 08:00", segundo[0][2])
        self.assertEqual(self.avisos.pendientes(en(8, 46)), [])  # pasado el margen
        self.assertEqual(self.avisos.revisar(en(8, 32)), 1)
        self.assertEqual(self.avisos.revisar(en(8, 33)), 0)  # una sola vez
        # Marcada como «Tomada»: no se recuerda.
        cuaderno.Tomas(self.carpeta).marcar("2026-12-02", f"{id_med}|20:00", True)
        self.assertEqual(self.avisos.pendientes(en(20, 31)), [])


@unittest.skipUnless(HAY, "falta cryptography")
class PruebasArranque(unittest.TestCase):
    def test_arrancar_los_avisos_no_bloquea_el_servidor(self):
        import os
        import servidor
        carpeta = tempfile.mkdtemp()
        anteriores = {k: os.environ.get(k) for k in ("EII_DATOS", "EII_SIN_CIFRAR")}
        os.environ.update(EII_DATOS=carpeta, EII_SIN_CIFRAR="1")
        servidor._almacen = servidor._avisos = None
        hilo = threading.Thread(target=servidor.servicio_avisos, daemon=True)
        try:
            hilo.start()
            hilo.join(5)
            self.assertFalse(hilo.is_alive(), "servicio_avisos() se quedó bloqueado")
            self.assertTrue(Path(carpeta, "vapid.pem").exists())
        finally:
            servidor._almacen = servidor._avisos = None
            for clave, valor in anteriores.items():
                if valor is None:
                    os.environ.pop(clave, None)
                else:
                    os.environ[clave] = valor
            shutil.rmtree(carpeta, ignore_errors=True)


class PruebasDiarioYMedicacion(unittest.TestCase):
    def test_validacion_y_resumen(self):
        datos = json.loads(json.dumps(cuaderno.VACIO))
        datos["Daily"] = [{"Id": nuevo_id(), "Date": "2026-11-30", "Pain": 4, "Stools": 3, "Blood": False, "Fatigue": 6, "Mood": 7, "Notes": ""}]
        datos["Medications"] = [{"Id": nuevo_id(), "Name": "Mesalazina", "Dose": "1 g", "Schedule": "cada 12 h",
                                 "Times": ["20:00", "08:00", "08:00"], "Start": "2026-01-01", "End": None, "Remind": True, "Notes": ""}]
        limpio = cuaderno.validar(datos)
        self.assertEqual(limpio["Medications"][0]["Times"], ["08:00", "20:00"])
        texto = cuaderno.resumen_para_ia(limpio, hoy="2026-12-01")
        self.assertIn("Mesalazina (1 g · cada 12 h · desde 2026-01-01)", texto)
        self.assertIn("2026-11-30: dolor 4, 3 deposiciones, sin sangre, cansancio 6, ánimo 7", texto)
        for cambio in (lambda d: d["Daily"][0].update(Pain=11), lambda d: d["Daily"][0].update(Blood="no"),
                       lambda d: d["Daily"].append(dict(d["Daily"][0], Id=nuevo_id())),
                       lambda d: d["Medications"][0].update(Times=["8:00"]), lambda d: d["Medications"][0].update(Name=""),
                       lambda d: d["Medications"][0].update(End="2025-01-01")):
            malo = json.loads(json.dumps(datos))
            cambio(malo)
            with self.assertRaises(cuaderno.ErrorCuaderno):
                cuaderno.validar(malo)
        # Un cuaderno antiguo (sin diario ni medicación) sigue valiendo.
        viejo = {k: v for k, v in datos.items() if k not in ("Daily", "Medications")}
        self.assertEqual(cuaderno.validar(viejo)["Daily"], [])
        # Y si lo guarda una versión antigua de Windows, no borra el diario ni la medicación que ya había.
        carpeta = Path(tempfile.mkdtemp())
        try:
            almacen = cuaderno.Almacen(carpeta, cuaderno.Cifrador(None, sin_cifrar=True))
            almacen.guardar("epoc", 0, datos)
            almacen.guardar("epoc", 1, dict(viejo, Consultation="Desde Windows 1.12"))
            guardado = almacen.leer("epoc")["cuaderno"]
            self.assertEqual((guardado["Consultation"], len(guardado["Daily"]), len(guardado["Medications"])), ("Desde Windows 1.12", 1, 1))
            almacen.guardar("epoc", 2, dict(viejo, Daily=[], Medications=[]))  # una versión nueva que los borra a propósito
            self.assertEqual(almacen.leer("epoc")["cuaderno"]["Daily"], [])
        finally:
            shutil.rmtree(carpeta, ignore_errors=True)


if __name__ == "__main__":
    unittest.main()

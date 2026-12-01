"""Pruebas del aviso diario con el servicio, OpenRouter, Tailscale y Matrix simulados.

    python -m unittest -v test_aviso
"""

import json
import os
import subprocess
import threading
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from unittest import mock

import aviso


class Falso(BaseHTTPRequestHandler):
    salud = (200, {"ok": True})
    clave = (200, {"data": {"limit": 5.0, "limit_remaining": 4.2, "usage": 0.8}})
    mensajes: list = []

    def log_message(self, *args):
        pass

    def enviar(self, estado, datos):
        cuerpo = json.dumps(datos).encode()
        self.send_response(estado)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(cuerpo)))
        self.end_headers()
        self.wfile.write(cuerpo)

    def do_GET(self):
        if self.path == "/salud":
            self.enviar(*Falso.salud)
        else:
            Falso.cabecera = self.headers.get("Authorization")
            self.enviar(*Falso.clave)

    def do_PUT(self):
        Falso.mensajes.append((self.path, self.headers.get("Authorization"),
                               json.loads(self.rfile.read(int(self.headers["Content-Length"])))))
        self.enviar(200, {"event_id": "$1"})


def publicado(*args, **kwargs):
    return subprocess.CompletedProcess(args, 0, stdout="https://eii-salud.ts.net (tailnet only)\n|-- / proxy http://127.0.0.1:8095\n")


class PruebasAviso(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.falso = ThreadingHTTPServer(("127.0.0.1", 0), Falso)
        threading.Thread(target=cls.falso.serve_forever, daemon=True).start()
        base = f"http://127.0.0.1:{cls.falso.server_address[1]}"
        aviso.SERVICIO = base + "/salud"
        aviso.OPENROUTER_CLAVE_URL = base + "/key"
        cls.base = base

    @classmethod
    def tearDownClass(cls):
        cls.falso.shutdown()

    def setUp(self):
        Falso.salud = (200, {"ok": True})
        Falso.clave = (200, {"data": {"limit": 5.0, "limit_remaining": 4.2, "usage": 0.8}})
        Falso.mensajes = []
        self.entorno = mock.patch.dict(os.environ, {"OPENROUTER_API_KEY": "sk-prueba", "MATRIX_URL": self.base,
                                                     "MATRIX_TOKEN": "token-bot", "MATRIX_SALA": "!sala:ejemplo"})
        self.entorno.start()
        self.tailscale = mock.patch.object(aviso.subprocess, "run", side_effect=publicado)
        self.tailscale.start()

    def tearDown(self):
        self.tailscale.stop()
        self.entorno.stop()

    def test_todo_bien_no_avisa(self):
        self.assertEqual(aviso.problemas(), [])
        self.assertEqual(aviso.main([]), 0)
        self.assertEqual(Falso.mensajes, [])
        self.assertEqual(Falso.cabecera, "Bearer sk-prueba")

    def test_prueba_envia_siempre(self):
        self.assertEqual(aviso.main(["--prueba"]), 0)
        ruta, token, cuerpo = Falso.mensajes[-1]
        self.assertTrue(ruta.startswith("/_matrix/client/v3/rooms/%21sala%3Aejemplo/send/m.room.message/eii-aviso-"))
        self.assertEqual(token, "Bearer token-bot")
        self.assertIn("aviso de prueba", cuerpo["body"])

    def test_cada_problema_se_avisa(self):
        casos = [
            (("salud", (503, {})), "El servicio no responde"),
            (("clave", (401, {})), "rechaza la clave"),
            (("clave", (402, {})), "no hay saldo"),
            (("clave", (500, {})), "No se pudo consultar la clave"),
            (("clave", (200, {"data": {"limit": 5.0, "limit_remaining": 0.4}})), "le quedan 0.40 $"),
        ]
        for (campo, valor), texto in casos:
            self.setUp_valores()
            setattr(Falso, campo, valor)
            self.assertEqual(aviso.main([]), 1, texto)
            self.assertIn(texto, Falso.mensajes[-1][2]["body"])

    def setUp_valores(self):
        Falso.salud = (200, {"ok": True})
        Falso.clave = (200, {"data": {"limit": 5.0, "limit_remaining": 4.2}})

    def test_sin_limite_de_gasto_no_avisa_por_margen(self):
        Falso.clave = (200, {"data": {"limit": None, "limit_remaining": None, "usage": 12.0}})
        self.assertEqual(aviso.problemas(), [])

    def test_tailscale_sin_publicar_y_sin_clave(self):
        self.tailscale.stop()
        with mock.patch.object(aviso.subprocess, "run", return_value=subprocess.CompletedProcess([], 0, stdout="No serve config\n")):
            with mock.patch.dict(os.environ, {"OPENROUTER_API_KEY": ""}):
                encontrados = aviso.problemas()
        self.tailscale.start()
        self.assertTrue(any("Tailscale no está publicando" in p for p in encontrados))
        self.assertTrue(any("Falta la clave" in p for p in encontrados))

    def test_sin_matrix_solo_queda_en_el_registro(self):
        Falso.salud = (503, {})
        with mock.patch.dict(os.environ, {"MATRIX_URL": "", "MATRIX_TOKEN": "", "MATRIX_SALA": ""}):
            self.assertEqual(aviso.main([]), 1)
        self.assertEqual(Falso.mensajes, [])


if __name__ == "__main__":
    unittest.main()

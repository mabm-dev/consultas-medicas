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


class MatrixFalso(BaseHTTPRequestHandler):
    recibido: list = []

    def log_message(self, *args):
        pass

    def do_POST(self):
        cuerpo = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        MatrixFalso.recibido.append((self.path, self.headers.get("Authorization"), cuerpo))
        respuesta = {"access_token": "token-secreto"} if self.path.endswith("/login") else {"room_id": "!sala:anima"}
        datos = json.dumps(respuesta).encode()
        self.send_response(200)
        self.send_header("Content-Length", str(len(datos)))
        self.end_headers()
        self.wfile.write(datos)

    do_PUT = do_POST


class PruebasConfigurarMatrix(unittest.TestCase):
    def test_crea_sala_invita_y_guarda_sin_mostrar_token(self):
        import tempfile
        import configurar_matrix
        servidor = ThreadingHTTPServer(("127.0.0.1", 0), MatrixFalso)
        threading.Thread(target=servidor.serve_forever, daemon=True).start()
        destino = os.path.join(tempfile.mkdtemp(), "aviso.env")
        try:
            with mock.patch.object(configurar_matrix, "SERVIDOR", f"http://127.0.0.1:{servidor.server_address[1]}"), \
                 mock.patch.object(configurar_matrix, "DESTINO", destino):
                sala = configurar_matrix.configurar("aviso-salud", "clave", "miguel", "anima")
        finally:
            servidor.shutdown()
        login, sala_creada, mensaje = MatrixFalso.recibido
        self.assertEqual(login[2]["identifier"]["user"], "aviso-salud")
        self.assertEqual(sala_creada[1], "Bearer token-secreto")
        self.assertEqual(sala_creada[2]["invite"], ["@miguel:anima"])
        self.assertEqual(sala_creada[2]["preset"], "private_chat")
        self.assertIn("%21sala%3Aanima/send/m.room.message", mensaje[0])
        self.assertEqual(sala, "!sala:anima")
        with open(destino, encoding="utf-8") as fichero:
            self.assertIn("MATRIX_TOKEN=token-secreto\nMATRIX_SALA=!sala:anima\n", fichero.read())
        if os.name == "posix":
            self.assertEqual(os.stat(destino).st_mode & 0o777, 0o600)


if __name__ == "__main__":
    unittest.main()

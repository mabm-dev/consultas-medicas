"""Pruebas del catálogo y los historiales con datos ficticios."""
import base64
import secrets
import tempfile
import unittest
import uuid
from pathlib import Path
from cuaderno import Almacen, Cifrador, ErrorCuaderno, VACIO


class Biblioteca(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.store = Almacen(Path(tmp.name), Cifrador(None, sin_cifrar=True))
        self.hilo = dict(Id=str(uuid.uuid4()), Title="Ejemplo", Updated="2026-03-01T10:00:00Z",
                         Turns=[dict(Id=str(uuid.uuid4()), Question="Pregunta", Answer=None)])

    def test_catalogo(self):
        clave, = self.store.areas([" Migraña  ", "MIGRAÑA"])
        self.assertEqual(self.store.areas()[clave], "Migraña")
        self.store.guardar(clave, 0, dict(VACIO, Consultation="Ejemplo"))
        self.assertEqual(self.store.leer(clave)["cuaderno"]["Consultation"], "Ejemplo")
        self.assertEqual(self.store.leer("epoc")["cuaderno"]["Consultation"], "")
        for area in ("../", "custom-" + "0"*32, "epoc/.."):
            with self.assertRaises(ErrorCuaderno):
                self.store.chats(dict(area=area))
        with self.assertRaises(ErrorCuaderno):
            self.store.areas(["../privado"])

    def test_ramas_y_borrado(self):
        def enviar(hilo):
            return self.store.chats(dict(area="epoc", threads=[hilo]))
        def respuesta(texto):
            return dict(self.hilo, Turns=[dict(self.hilo["Turns"][0], Answer=texto)])
        enviar(self.hilo)
        enviar(respuesta("A"))
        self.assertEqual(enviar(self.hilo)["threads"], [respuesta("A")])
        directo = enviar(respuesta("B"))
        self.assertEqual(len(directo["threads"]), 2)
        self.assertEqual(directo, enviar(respuesta("B")))
        self.assertEqual(self.store.chats(dict(area="hipoacusia"))["threads"], [])
        self.store.chats(dict(area="epoc", deleted=[self.hilo["Id"]]))
        self.assertEqual(len(enviar(respuesta("A"))["threads"]), 1)

    def test_cifrado(self):
        try:
            self.store.cifrador = Cifrador(base64.b64encode(secrets.token_bytes(32)).decode())
        except ImportError:
            self.skipTest("Falta cryptography")
        clave, = self.store.areas(["Ejemplo"])
        self.store.chats(dict(area=clave, threads=[self.hilo]))
        for fichero in self.store.raiz.rglob("*.bin"):
            self.assertNotIn(b"Ejemplo", fichero.read_bytes())
        self.assertEqual(self.store.chats(dict(area=clave))["threads"], [self.hilo])

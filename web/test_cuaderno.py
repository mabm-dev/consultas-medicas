"""Pruebas del cuaderno guardado en el servidor.

    python -m unittest -v test_cuaderno
Las de cifrado necesitan la librería cryptography (en Debian: python3-cryptography); sin ella se saltan.
"""

import base64
import json
import os
import secrets
import shutil
import tempfile
import unittest
import urllib.error
import urllib.request
import uuid
from pathlib import Path

import cuaderno
import servidor
from test_servidor import Simulado, arrancar

try:
    import cryptography  # noqa: F401
    HAY_CIFRADO = True
except ImportError:
    HAY_CIFRADO = False

JPEG = b"\xff\xd8\xff\xe0" + b"foto" * 100
PDF = b"%PDF-1.4\n" + b"x" * 200


def nuevo_id() -> str:
    return str(uuid.uuid4())


def ejemplo(foto: str | None = None, pdf: str | None = None) -> dict:
    informe = nuevo_id()
    informes = [{"Id": informe, "Date": "2026-11-18", "Title": "Analítica de noviembre", "Kind": "Analítica", "Extension": "",
                 "Notes": "", "Photos": [{"Id": foto, "Rotation": 0}] if foto else None}]
    if pdf:
        informes.append({"Id": pdf, "Date": "2026-10-20", "Title": "Colonoscopia", "Kind": "Colonoscopia", "Extension": ".pdf",
                         "Notes": "Sin lesiones nuevas"})
    return {
        "Readings": [{"Id": nuevo_id(), "Date": "2026-11-18", "Marker": "Calprotectina fecal", "Value": 210, "Unit": "µg/g",
                      "Range": "0–50", "ReportId": informe, "Page": None},
                     {"Id": nuevo_id(), "Date": "2026-08-02", "Marker": "Calprotectina fecal", "Value": 150.5, "Unit": "µg/g",
                      "Range": "0–50", "ReportId": None, "Page": None}],
        "Reports": informes,
        "Timeline": [{"Id": nuevo_id(), "Date": "2026-11-09", "Kind": "Síntomas", "Title": "Cansancio", "Notes": "Por las tardes"}],
        "Topics": [{"Id": nuevo_id(), "Title": "Ficha de Windows", "Status": "Pendiente", "Question": "¿?", "Findings": "",
                    "Source": "", "ReviewedOn": None, "Population": None, "OpenQuestions": None,
                    "AdvanceLinks": ["https://pubmed.ncbi.nlm.nih.gov/1/"]}],
        "Consultation": "Preguntar por la ferritina",
    }


class PruebasAlmacen(unittest.TestCase):
    def setUp(self):
        self.carpeta = Path(tempfile.mkdtemp())
        self.almacen = cuaderno.Almacen(self.carpeta, cuaderno.Cifrador(None, sin_cifrar=True))

    def tearDown(self):
        shutil.rmtree(self.carpeta, ignore_errors=True)

    def test_vacio_y_guardado_con_versiones(self):
        self.assertEqual(self.almacen.leer("epoc"), {"version": 0, "cuaderno": cuaderno.VACIO})
        datos = ejemplo()
        self.assertEqual(self.almacen.guardar("epoc", 0, datos), 1)
        leido = self.almacen.leer("epoc")
        self.assertEqual(leido["version"], 1)
        self.assertEqual(leido["cuaderno"]["Readings"][1]["Value"], 150.5)
        self.assertEqual(leido["cuaderno"]["Topics"][0]["AdvanceLinks"], ["https://pubmed.ncbi.nlm.nih.gov/1/"])
        self.assertEqual(self.almacen.leer("hipoacusia")["version"], 0)
        with self.assertRaises(cuaderno.ErrorCuaderno) as fallo:
            self.almacen.guardar("epoc", 0, datos)  # otro equipo guardó antes
        self.assertEqual(fallo.exception.estado, 409)
        self.assertEqual(self.almacen.guardar("epoc", 1, datos), 2)

    def test_documentos_se_suben_antes_y_los_sobrantes_se_borran(self):
        foto, pdf = nuevo_id(), nuevo_id()
        with self.assertRaises(cuaderno.ErrorCuaderno) as fallo:
            self.almacen.guardar("eii-chron", 0, ejemplo(foto, pdf))
        self.assertEqual(fallo.exception.estado, 409)
        self.almacen.subir_documento("eii-chron", foto, "image/jpeg", JPEG)
        self.almacen.subir_documento("eii-chron", pdf, "application/pdf", PDF)
        self.assertEqual(self.almacen.guardar("eii-chron", 0, ejemplo(foto, pdf)), 1)
        self.assertEqual(self.almacen.leer_documento("eii-chron", foto), ("image/jpeg", JPEG))
        self.assertEqual(self.almacen.leer_documento("eii-chron", pdf), ("application/pdf", PDF))
        # Quitar el PDF del cuaderno: su documento se borra (pasada la hora de gracia de las subidas).
        ruta = self.carpeta / "eii-chron" / "documentos" / f"{pdf}.bin"
        os.utime(ruta, (1, 1))
        self.almacen.guardar("eii-chron", 1, ejemplo(foto))
        self.assertFalse(ruta.exists())
        self.assertTrue((self.carpeta / "eii-chron" / "documentos" / f"{foto}.bin").exists())

    def test_documentos_no_validos(self):
        casos = [(nuevo_id(), "image/gif", JPEG, 415), (nuevo_id(), "image/jpeg", PDF, 415),
                 ("../../etc/passwd", "image/jpeg", JPEG, 400), (nuevo_id(), "image/jpeg", b"", 413)]
        for ident, tipo, datos, estado in casos:
            with self.assertRaises(cuaderno.ErrorCuaderno) as fallo:
                self.almacen.subir_documento("epoc", ident, tipo, datos)
            self.assertEqual(fallo.exception.estado, estado)
        with self.assertRaises(cuaderno.ErrorCuaderno):
            self.almacen.subir_documento("../otro", nuevo_id(), "image/jpeg", JPEG)
        with self.assertRaises(cuaderno.ErrorCuaderno) as fallo:
            self.almacen.leer_documento("epoc", nuevo_id())
        self.assertEqual(fallo.exception.estado, 404)

    def test_validacion(self):
        malos = []
        for cambio in (
            lambda d: d["Readings"][0].update(Value="210"),
            lambda d: d["Readings"][0].update(Value=True),
            lambda d: d["Readings"][0].update(Date="18/11/2026"),
            lambda d: d["Readings"][0].update(ReportId=nuevo_id()),
            lambda d: d["Readings"][0].update(Marker=" "),
            lambda d: d["Reports"][0].update(Id="no-es-un-id"),
            lambda d: d["Reports"][0].update(Extension=".exe"),
            lambda d: d["Reports"].append(dict(d["Reports"][0])),
            lambda d: d["Timeline"].append("texto"),
            lambda d: d.update(Readings="nada"),
            lambda d: d["Topics"][0].update(Title=""),
            lambda d: d["Topics"][0].update(ReviewedOn="ayer"),
            lambda d: d["Topics"][0].update(AdvanceLinks="x"),
            lambda d: d["Reports"][0].update(TopicId=nuevo_id()),
        ):
            datos = ejemplo()
            cambio(datos)
            malos.append(datos)
        for datos in malos:
            with self.assertRaises(cuaderno.ErrorCuaderno):
                cuaderno.validar(datos)
        limpio = cuaderno.validar({**ejemplo(), "Desconocido": 1})
        self.assertNotIn("Desconocido", limpio)

    def test_resumen_para_la_ia(self):
        texto = cuaderno.resumen_para_ia(cuaderno.validar(ejemplo()))
        self.assertIn("2026-11-18 · Calprotectina fecal: 210 µg/g (rango 0–50)", texto)
        self.assertIn("2026-08-02 · Calprotectina fecal: 150.5 µg/g", texto)
        self.assertIn("2026-11-09 · Síntomas · Cansancio: Por las tardes", texto)
        self.assertIn("Analítica de noviembre", texto)
        self.assertLess(texto.index("2026-11-18"), texto.index("2026-08-02"))
        self.assertEqual(cuaderno.resumen_para_ia(cuaderno.VACIO), "")
        largo = cuaderno.validar({**ejemplo(), "Timeline": [
            {"Id": nuevo_id(), "Date": "2026-01-01", "Kind": "Nota", "Title": "t", "Notes": "n" * 300} for _ in range(40)]})
        self.assertLessEqual(len(cuaderno.resumen_para_ia(largo, 2000)), 2000)

    @unittest.skipUnless(HAY_CIFRADO, "falta cryptography")
    def test_cifrado_en_disco(self):
        clave = base64.b64encode(secrets.token_bytes(32)).decode()
        almacen = cuaderno.Almacen(self.carpeta, cuaderno.Cifrador(clave))
        foto = nuevo_id()
        almacen.subir_documento("epoc", foto, "image/jpeg", JPEG)
        almacen.guardar("epoc", 0, ejemplo(foto))
        en_disco = (self.carpeta / "epoc" / "cuaderno.bin").read_bytes()
        self.assertTrue(en_disco.startswith(b"EII1"))
        self.assertNotIn("Calprotectina".encode(), en_disco)
        self.assertNotIn(b"foto", (self.carpeta / "epoc" / "documentos" / f"{foto}.bin").read_bytes())
        self.assertEqual(almacen.leer("epoc")["cuaderno"]["Consultation"], "Preguntar por la ferritina")
        self.assertEqual(almacen.leer_documento("epoc", foto)[1], JPEG)
        otra = cuaderno.Almacen(self.carpeta, cuaderno.Cifrador(base64.b64encode(secrets.token_bytes(32)).decode()))
        with self.assertRaises(Exception):
            otra.leer("epoc")
        # Un cuaderno copiado a otra carpeta no se descifra: el nombre del cuaderno va en el cifrado.
        shutil.copytree(self.carpeta / "epoc", self.carpeta / "hipoacusia")
        with self.assertRaises(Exception):
            almacen.leer("hipoacusia")

    def test_sin_clave_no_arranca(self):
        with self.assertRaises(ValueError):
            cuaderno.Cifrador(None)


class PruebasApi(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.simulado = arrancar(Simulado)
        servidor.OPENROUTER_URL = f"http://127.0.0.1:{cls.simulado.server_address[1]}/ia"
        cls.app = arrancar(servidor.Manejador)
        cls.base = f"http://127.0.0.1:{cls.app.server_address[1]}"

    @classmethod
    def tearDownClass(cls):
        cls.app.shutdown()
        cls.simulado.shutdown()

    def setUp(self):
        self.carpeta = Path(tempfile.mkdtemp())
        servidor._almacen = cuaderno.Almacen(self.carpeta, cuaderno.Cifrador(None, sin_cifrar=True))
        os.environ["OPENROUTER_API_KEY"] = "sk-prueba-no-real"
        servidor.limite = servidor.Limite(100)
        Simulado.recibidas = []
        Simulado.respuesta_ia = (200, {"choices": [{"message": {"content": "Respuesta de prueba."}}]})

    def tearDown(self):
        servidor._almacen = None
        shutil.rmtree(self.carpeta, ignore_errors=True)

    def pedir(self, ruta, cuerpo=None, tipo="application/json"):
        datos = cuerpo if isinstance(cuerpo, bytes) or cuerpo is None else json.dumps(cuerpo).encode()
        peticion = urllib.request.Request(self.base + ruta, data=datos, headers={"Content-Type": tipo} if datos is not None else {})
        try:
            with urllib.request.urlopen(peticion) as r:
                return r.status, r.headers, r.read()
        except urllib.error.HTTPError as e:
            return e.code, e.headers, e.read()

    def test_leer_subir_y_guardar(self):
        estado, _, cuerpo = self.pedir("/api/cuaderno?area=eii-chron")
        self.assertEqual((estado, json.loads(cuerpo)["version"]), (200, 0))
        foto = nuevo_id()
        estado, _, _ = self.pedir(f"/api/documento?area=eii-chron&id={foto}", JPEG, "image/jpeg")
        self.assertEqual(estado, 200)
        estado, _, cuerpo = self.pedir("/api/cuaderno", {"area": "eii-chron", "version": 0, "cuaderno": ejemplo(foto)})
        self.assertEqual((estado, json.loads(cuerpo)), (200, {"version": 1}))
        estado, cabeceras, cuerpo = self.pedir(f"/api/documento?area=eii-chron&id={foto}")
        self.assertEqual((estado, cabeceras["Content-Type"], cuerpo), (200, "image/jpeg", JPEG))
        estado, _, cuerpo = self.pedir("/api/cuaderno", {"area": "eii-chron", "version": 0, "cuaderno": ejemplo(foto)})
        self.assertEqual(estado, 409)
        self.assertIn("otro equipo", json.loads(cuerpo)["error"])
        self.assertEqual(self.pedir("/api/cuaderno?area=otro")[0], 404)
        self.assertEqual(self.pedir("/api/cuaderno", {"area": "epoc", "version": 0, "cuaderno": {"Readings": 5}})[0], 400)
        self.assertEqual(self.pedir(f"/api/documento?area=epoc&id={nuevo_id()}", b"GIF89a", "image/gif")[0], 415)

    def test_preguntar_con_mis_datos(self):
        self.pedir("/api/cuaderno", {"area": "epoc", "version": 0, "cuaderno": ejemplo()})
        mensajes = [{"rol": "user", "texto": "¿Cómo va mi calprotectina?"}]
        self.pedir("/api/preguntar", {"area": "epoc", "mensajes": mensajes, "con_datos": True})
        sistema = Simulado.recibidas[-1][1]["messages"][0]["content"]
        self.assertIn("Datos del cuaderno", sistema)
        self.assertIn("Calprotectina fecal: 210", sistema)
        self.pedir("/api/preguntar", {"area": "epoc", "mensajes": mensajes})
        self.assertNotIn("Datos del cuaderno", Simulado.recibidas[-1][1]["messages"][0]["content"])
        self.pedir("/api/preguntar", {"area": "hipoacusia", "mensajes": mensajes, "con_datos": True})
        self.assertNotIn("Datos del cuaderno", Simulado.recibidas[-1][1]["messages"][0]["content"])


class PruebasPdf(unittest.TestCase):
    def test_estructura_y_paginas(self):
        import re
        import pdf
        elementos = [{"grupo": "Resultados", "titulo": f"18 nov 2026 · Calprotectina · {i} µg/g", "detalle": "Rango 0–50"}
                     for i in range(60)]
        datos = pdf.consulta_pdf("EII-Chron", "1 dic 2026", "¿Qué pasa con la ñ?", elementos)
        self.assertTrue(datos.startswith(b"%PDF-1.4") and datos.rstrip().endswith(b"%%EOF"))
        paginas = datos.count(b"/Type /Page ")
        self.assertGreaterEqual(paginas, 3)
        self.assertIn(f"/Count {paginas}".encode(), datos)
        # Cada entrada de la tabla xref apunta exactamente al comienzo de su objeto.
        inicio = int(re.search(rb"startxref\n(\d+)", datos).group(1))
        tabla = datos[inicio:].split(b"\n")
        cantidad = int(tabla[1].split()[1])
        for numero, linea in enumerate(tabla[3:3 + cantidad - 1], start=1):
            posicion = int(linea[:10])
            self.assertTrue(datos[posicion:].startswith(f"{numero} 0 obj".encode()), numero)
        self.assertIn("(\xbfQu\xe9 pasa con la \xf1?)".encode("latin-1"), datos)  # WinAnsi
        self.assertIn(b"\xb5g/g", datos)

    def test_cortar_lineas(self):
        import pdf
        lineas = pdf.cortar("palabra " * 40 + "https://" + "x" * 300, 10, 200)
        self.assertTrue(all(pdf.ancho(l, 10) <= 200 for l in lineas))
        self.assertEqual(" ".join(lineas).replace(" ", ""), ("palabra" * 40 + "https://" + "x" * 300))


class PruebasPdfApi(PruebasApi):
    def test_pdf_por_la_api(self):
        cuerpo = {"area": "epoc", "fecha": "1 dic 2026", "notas": "Preguntar por el inhalador",
                  "elementos": [{"grupo": "Resultados", "titulo": "FEV1 · 1,85 L", "detalle": ""}]}
        estado, cabeceras, datos = self.pedir("/api/consulta-pdf", cuerpo)
        self.assertEqual((estado, cabeceras["Content-Type"]), (200, "application/pdf"))
        self.assertTrue(datos.startswith(b"%PDF") and b"(EPOC)" in datos.upper() or b"EPOC" in datos)
        self.assertEqual(self.pedir("/api/consulta-pdf", {"area": "epoc", "notas": " ", "elementos": []})[0], 400)
        self.assertEqual(self.pedir("/api/consulta-pdf", {"area": "epoc", "elementos": [{"grupo": 5}]})[0], 400)


if __name__ == "__main__":
    unittest.main()

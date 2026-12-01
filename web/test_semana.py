"""Pruebas de las tomas en el servidor, el resumen semanal y los datos que recibe el atajo de voz.

    python -m unittest -v test_semana
"""

import datetime
import json
import os
import shutil
import tempfile
import unittest
import uuid
from pathlib import Path

import cuaderno
import resumen
import servidor
from test_servidor import Simulado, arrancar


def nuevo_id():
    return str(uuid.uuid4())


AZA, TIO = nuevo_id(), nuevo_id()


def cuadernos_ejemplo():
    crohn = json.loads(json.dumps(cuaderno.VACIO))
    crohn["Medications"] = [{"Id": AZA, "Name": "Azatioprina", "Dose": "50 mg", "Times": ["08:00", "20:00"], "Remind": True,
                             "Start": "2026-11-01", "End": None}]
    crohn["Daily"] = [{"Id": nuevo_id(), "Date": "2026-11-29", "Pain": 6, "Stools": 5, "Blood": True, "Fatigue": 7, "Mood": None, "Notes": ""},
                      {"Id": nuevo_id(), "Date": "2026-11-30", "Pain": 2, "Stools": 2, "Blood": False, "Fatigue": 3, "Mood": None, "Notes": ""},
                      {"Id": nuevo_id(), "Date": "2026-11-01", "Pain": 9, "Stools": 9, "Blood": True, "Fatigue": 9, "Mood": None, "Notes": ""}]
    crohn["Timeline"] = [{"Id": nuevo_id(), "Date": "2026-12-03", "Kind": "Cita", "Title": "Digestivo", "Notes": ""},
                         {"Id": nuevo_id(), "Date": "2027-02-01", "Kind": "Cita", "Title": "Lejana", "Notes": ""}]
    epoc = json.loads(json.dumps(cuaderno.VACIO))
    epoc["Medications"] = [{"Id": TIO, "Name": "Tiotropio", "Dose": "", "Times": ["09:00"], "Remind": True,
                            "Start": "2026-11-28", "End": None}]
    return {"eii-chron": crohn, "epoc": epoc, "hipoacusia": json.loads(json.dumps(cuaderno.VACIO))}


class PruebasTomas(unittest.TestCase):
    def setUp(self):
        self.carpeta = Path(tempfile.mkdtemp())
        self.tomas = cuaderno.Tomas(self.carpeta)

    def tearDown(self):
        shutil.rmtree(self.carpeta, ignore_errors=True)

    def test_marcar_y_desmarcar(self):
        self.tomas.marcar("2026-12-01", f"{AZA}|08:00", True)
        self.tomas.marcar("2026-12-01", f"{AZA}|20:00", True)
        self.tomas.marcar("2026-12-01", f"{AZA}|20:00", False)
        self.assertEqual(self.tomas.del_dia("2026-12-01"), [f"{AZA}|08:00"])
        self.assertEqual(self.tomas.del_dia("2026-12-02"), [])
        for dia, clave, tomada in (("ayer", f"{AZA}|08:00", True), ("2026-12-01", "x|08:00", True),
                                   ("2026-12-01", f"{AZA}|8:00", True), ("2026-12-01", f"{AZA}|08:00", "sí")):
            with self.assertRaises(cuaderno.ErrorCuaderno):
                self.tomas.marcar(dia, clave, tomada)

    def test_se_olvidan_los_dias_muy_antiguos(self):
        self.tomas.marcar("2026-01-01", f"{AZA}|08:00", True)
        self.tomas.marcar("2026-12-01", f"{AZA}|08:00", True)
        self.assertNotIn("2026-01-01", self.tomas.leer())


class PruebasResumen(unittest.TestCase):
    def test_semana(self):
        tomadas = {"2026-11-30": [f"{AZA}|08:00", f"{AZA}|20:00", f"{TIO}|09:00"], "2026-12-01": [f"{AZA}|08:00"]}
        texto = resumen.componer(cuadernos_ejemplo(), tomadas, datetime.date(2026, 12, 1))
        self.assertIn("Resumen de la semana (25/11 – 01/12)", texto)
        self.assertIn("Azatioprina 50 mg: 3 de 14 tomas marcadas ⚠️", texto)
        self.assertIn("Tiotropio: 1 de 4 tomas marcadas ⚠️", texto)  # empezó el 28: 4 días
        self.assertIn("Diario · EII-Chron", texto)
        self.assertIn("2 de 7 días apuntados · dolor medio 4,0/10 (máx. 6) · 3,5 deposiciones al día · 1 días con sangre ⚠️", texto)
        self.assertIn("03/12 · Digestivo (EII-Chron)", texto)
        self.assertNotIn("Lejana", texto)
        self.assertNotIn("Hipoacusia", texto)

    def test_semana_vacia(self):
        vacio = {a: json.loads(json.dumps(cuaderno.VACIO)) for a in cuaderno.CUADERNOS}
        texto = resumen.componer(vacio, {}, datetime.date(2026, 12, 1))
        self.assertIn("no se ha apuntado ningún día", texto)
        self.assertNotIn("Medicación", texto)


class PruebasAtajoConDatos(unittest.TestCase):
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
        for area, datos in cuadernos_ejemplo().items():
            servidor._almacen.guardar(area, 0, datos)
        os.environ["OPENROUTER_API_KEY"] = "sk-prueba-no-real"
        servidor.limite = servidor.Limite(100)
        Simulado.recibidas = []
        Simulado.respuesta_ia = (200, {"choices": [{"message": {"content": "Respuesta de prueba."}}]})

    def tearDown(self):
        servidor._almacen = None
        shutil.rmtree(self.carpeta, ignore_errors=True)

    def pedir(self, ruta, cuerpo=None):
        import urllib.error
        import urllib.request
        datos = json.dumps(cuerpo).encode() if cuerpo is not None else None
        peticion = urllib.request.Request(self.base + ruta, data=datos, headers={"Content-Type": "application/json"} if datos else {})
        try:
            with urllib.request.urlopen(peticion) as r:
                return r.status, r.read()
        except urllib.error.HTTPError as e:
            return e.code, e.read()

    def test_datos_para_el_atajo(self):
        servidor.tomas().marcar("2026-12-01", f"{AZA}|08:00", True)
        ahora = datetime.datetime(2026, 12, 1, 10, 30)
        texto = servidor.datos_para_atajo("todos", ahora)
        self.assertIn("Hoy es martes 1 de diciembre de 2026, 10:30", texto)
        self.assertIn("Cuaderno EII-Chron:", texto)
        self.assertIn("Cuaderno EPOC:", texto)
        self.assertIn("- Azatioprina (50 mg · desde 2026-11-01)", texto)
        self.assertIn("Próximas citas:\n- 2026-12-03 · Digestivo", texto)
        self.assertIn("Tomas de hoy marcadas como tomadas: 08:00 (Azatioprina).", texto)
        self.assertNotIn("Cuaderno Hipoacusia", texto)  # sin datos
        self.assertNotIn("EPOC", servidor.datos_para_atajo("eii-chron", ahora).split("Tomas de hoy")[0])

    def test_el_atajo_los_manda_a_la_ia(self):
        self.pedir("/api/rapida", {"pregunta": "¿Qué me toca tomar hoy?"})
        sistema = Simulado.recibidas[-1][1]["messages"][0]["content"]
        self.assertIn("Azatioprina", sistema)
        self.assertIn("120 palabras", sistema)

    def test_api_tomas(self):
        estado, _ = self.pedir("/api/tomas", {"dia": "2026-12-01", "clave": f"{TIO}|09:00", "tomada": True})
        self.assertEqual(estado, 200)
        estado, cuerpo = self.pedir("/api/tomas?dia=2026-12-01")
        self.assertEqual((estado, json.loads(cuerpo)), (200, {"tomadas": [f"{TIO}|09:00"]}))
        self.assertEqual(self.pedir("/api/tomas", {"dia": "2026-12-01", "clave": "mala", "tomada": True})[0], 400)
        self.assertEqual(self.pedir("/api/tomas?dia=hoy")[0], 400)


if __name__ == "__main__":
    unittest.main()

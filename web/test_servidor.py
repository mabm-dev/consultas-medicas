"""Pruebas del servidor con OpenRouter y Europe PMC simulados. No usan red ni clave real.

    python -m unittest -v test_servidor
"""

import json
import os
import threading
import unittest
import urllib.error
import urllib.parse
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import servidor


class Simulado(BaseHTTPRequestHandler):
    """Hace de OpenRouter (POST) y de Europe PMC (GET). Guarda lo que recibe para comprobarlo."""
    recibidas: list = []
    busquedas: list = []
    respuesta_ia: tuple = (200, {"choices": [{"message": {"content": "Respuesta de prueba."}}]})
    respuesta_traduccion: tuple = (200, {"choices": [{"message": {"content": "**Términos:** Crohn disease fatigue anemia"}}]})

    def log_message(self, *args):
        pass

    def enviar(self, estado, datos):
        cuerpo = json.dumps(datos).encode()
        self.send_response(estado)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(cuerpo)))
        self.end_headers()
        self.wfile.write(cuerpo)

    def do_POST(self):
        datos = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        Simulado.recibidas.append((self.headers.get("Authorization"), datos))
        ultima = datos["messages"][-1]["content"]
        self.enviar(*(Simulado.respuesta_traduccion if ultima.startswith("Convierte esta búsqueda") else Simulado.respuesta_ia))

    def do_GET(self):
        consulta = urllib.parse.parse_qs(urllib.parse.urlsplit(self.path).query)
        Simulado.busquedas.append(consulta)
        self.enviar(200, {"hitCount": 1234, "resultList": {"result": [
            {"title": "Fatigue in <i>Crohn</i> disease", "abstractText": "<h4>Results</h4>Fatigue fell (P<0.017) in 41 adults.",
             "authorString": "Pérez A, Gómez B.", "journalInfo": {"journal": {"title": "J Crohns Colitis"}},
             "pubYear": "2025", "pmid": "123", "pubTypeList": {"pubType": ["Journal Article", "Randomized Controlled Trial"]}},
            {"title": "Sin resumen", "abstractText": ""},
        ]}})


def arrancar(manejador):
    servicio = ThreadingHTTPServer(("127.0.0.1", 0), manejador)
    threading.Thread(target=servicio.serve_forever, daemon=True).start()
    return servicio


class PruebasServidor(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.simulado = arrancar(Simulado)
        base = f"http://127.0.0.1:{cls.simulado.server_address[1]}"
        servidor.OPENROUTER_URL = base + "/ia"
        servidor.EUROPEPMC_URL = base + "/pmc"
        cls.app = arrancar(servidor.Manejador)
        cls.base = f"http://127.0.0.1:{cls.app.server_address[1]}"

    @classmethod
    def tearDownClass(cls):
        cls.app.shutdown()
        cls.simulado.shutdown()

    def setUp(self):
        os.environ["OPENROUTER_API_KEY"] = "sk-prueba-no-real"
        servidor.limite = servidor.Limite(100)
        Simulado.recibidas = []
        Simulado.busquedas = []
        Simulado.respuesta_ia = (200, {"choices": [{"message": {"content": "Respuesta de prueba."}}]})
        Simulado.respuesta_traduccion = (200, {"choices": [{"message": {"content": "**Términos:** Crohn disease fatigue anemia"}}]})

    def pedir(self, ruta, datos=None, crudo=None, tipo="application/json"):
        cuerpo = crudo if crudo is not None else (json.dumps(datos).encode() if datos is not None else None)
        peticion = urllib.request.Request(self.base + ruta, data=cuerpo, headers={"Content-Type": tipo} if cuerpo is not None else {})
        try:
            with urllib.request.urlopen(peticion) as respuesta:
                return respuesta.status, respuesta.headers, respuesta.read()
        except urllib.error.HTTPError as error:
            return error.code, error.headers, error.read()

    def preguntar(self, mensajes, area="eii-chron"):
        estado, _, cuerpo = self.pedir("/api/preguntar", {"area": area, "mensajes": mensajes})
        return estado, json.loads(cuerpo)

    def test_pregunta_con_los_ajustes_baratos_y_el_cuaderno(self):
        estado, datos = self.preguntar([{"rol": "user", "texto": "¿Qué es la calprotectina?"}], "epoc")
        self.assertEqual((estado, datos), (200, {"respuesta": "Respuesta de prueba."}))
        clave, enviado = Simulado.recibidas[-1]
        self.assertEqual(clave, "Bearer sk-prueba-no-real")
        self.assertEqual(enviado["model"], "deepseek/deepseek-v4.1-flash-1017")
        self.assertEqual(enviado["provider"], {"sort": "price"})
        self.assertEqual(enviado["reasoning"], {"effort": "low"})
        self.assertEqual(enviado["max_tokens"], 4000)
        self.assertEqual(enviado["messages"][0]["role"], "system")
        self.assertIn("EPOC", enviado["messages"][0]["content"])
        self.assertIn("No diagnostiques", enviado["messages"][0]["content"])
        self.assertEqual(enviado["messages"][1:], [{"role": "user", "content": "¿Qué es la calprotectina?"}])

    def test_cuaderno_desconocido_usa_eii_chron(self):
        self.preguntar([{"rol": "user", "texto": "Hola"}], "otra")
        self.assertIn("enfermedad de Crohn", Simulado.recibidas[-1][1]["messages"][0]["content"])

    def test_saldo_clave_o_limite_piden_consultar_al_administrador(self):
        for codigo in (401, 402, 403):
            Simulado.respuesta_ia = (codigo, {"error": {"code": codigo, "message": "x"}})
            estado, datos = self.preguntar([{"rol": "user", "texto": "Hola"}])
            self.assertEqual(datos["error"], servidor.AVISO_ADMIN)
            self.assertNotIn("402", json.dumps(datos))
        os.environ["OPENROUTER_API_KEY"] = ""
        estado, datos = self.preguntar([{"rol": "user", "texto": "Hola"}])
        self.assertEqual((estado, datos["error"]), (503, servidor.AVISO_ADMIN))

    def test_respuesta_cortada_se_avisa(self):
        Simulado.respuesta_ia = (200, {"choices": [{"finish_reason": "length", "message": {"content": "Qué tasas"}}]})
        _, datos = self.preguntar([{"rol": "user", "texto": "Explica"}])
        self.assertEqual(datos["respuesta"], "Qué tasas\n\n" + servidor.NOTA_CORTADA)

    def test_conversacion_larga_se_recorta_desde_el_principio(self):
        largo = "x" * 9000
        mensajes = []
        for i in range(5):
            mensajes += [{"rol": "user", "texto": f"P{i} {largo}"}, {"rol": "assistant", "texto": f"R{i}"}]
        mensajes.append({"rol": "user", "texto": "Última"})
        self.preguntar(mensajes)
        enviados = Simulado.recibidas[-1][1]["messages"][1:]
        self.assertEqual(enviados[-1]["content"], "Última")
        self.assertEqual(enviados[0]["role"], "user")
        self.assertLessEqual(sum(len(m["content"].encode()) + 24 for m in enviados), servidor.PRESUPUESTO)
        self.assertTrue(enviados[0]["content"].startswith("P3"))

    def test_peticiones_no_validas(self):
        self.assertEqual(self.preguntar([])[0], 400)
        self.assertEqual(self.preguntar([{"rol": "assistant", "texto": "x"}])[0], 400)
        self.assertEqual(self.preguntar([{"rol": "system", "texto": "x"}])[0], 400)
        self.assertEqual(self.preguntar([{"rol": "user", "texto": "x" * 18001}])[0], 400)
        self.assertEqual(self.pedir("/api/preguntar", crudo=b"no es json")[0], 400)
        self.assertEqual(self.pedir("/api/preguntar", crudo=b"{}", tipo="text/plain")[0], 400)
        self.assertEqual(self.pedir("/api/preguntar", crudo=b"x" * (servidor.MAX_CUERPO + 1))[0], 400)
        self.assertEqual(self.pedir("/api/otra", {"a": 1})[0], 404)
        self.assertEqual(Simulado.recibidas, [])

    def test_limite_por_hora(self):
        servidor.limite = servidor.Limite(2)
        self.assertEqual(self.preguntar([{"rol": "user", "texto": "1"}])[0], 200)
        self.assertEqual(self.preguntar([{"rol": "user", "texto": "2"}])[0], 200)
        estado, datos = self.preguntar([{"rol": "user", "texto": "3"}])
        self.assertEqual(estado, 429)
        self.assertEqual(len(Simulado.recibidas), 2)

    def test_busqueda_en_espanol_se_traduce(self):
        estado, _, cuerpo = self.pedir("/api/estudios", {"texto": "  cansancio   y anemia ", "tipo": "ensayos", "recientes": True})
        datos = json.loads(cuerpo)
        self.assertEqual(estado, 200)
        self.assertEqual(datos["buscado_como"], "Crohn disease fatigue anemia")
        consulta = Simulado.busquedas[-1]
        self.assertTrue(consulta["query"][0].startswith("(Crohn disease fatigue anemia) AND HAS_ABSTRACT:y AND (PUB_TYPE"))
        self.assertEqual(consulta["sort"], ["P_PDATE_D desc"])
        self.assertEqual(consulta["resultType"], ["core"])
        traduccion = Simulado.recibidas[-1][1]["messages"]
        self.assertEqual(len(traduccion), 2)
        self.assertTrue(traduccion[1]["content"].endswith("Búsqueda: cansancio y anemia"))
        self.assertEqual(datos["total"], 1234)
        self.assertEqual(len(datos["estudios"]), 1)
        estudio = datos["estudios"][0]
        self.assertEqual(estudio["titulo"], "Fatigue in Crohn disease")
        self.assertEqual(estudio["resumen"], "Results: Fatigue fell (P<0.017) in 41 adults.")
        self.assertEqual(estudio["tipo"], "Ensayo aleatorizado")
        self.assertEqual(estudio["enlace"], "https://pubmed.ncbi.nlm.nih.gov/123/")

    def test_busqueda_sin_traduccion_o_si_falla_la_ia(self):
        self.pedir("/api/estudios", {"texto": "crohn diet", "traducir": False})
        self.assertTrue(Simulado.busquedas[-1]["query"][0].startswith("(crohn diet) AND HAS_ABSTRACT:y"))
        self.assertNotIn("sort", Simulado.busquedas[-1])
        self.assertEqual(Simulado.recibidas, [])
        Simulado.respuesta_traduccion = (402, {"error": {"code": 402}})
        _, _, cuerpo = self.pedir("/api/estudios", {"texto": "cansancio"})
        self.assertIsNone(json.loads(cuerpo)["buscado_como"])
        self.assertTrue(Simulado.busquedas[-1]["query"][0].startswith("(cansancio)"))
        self.assertEqual(self.pedir("/api/estudios", {"texto": "  "})[0], 400)

    def test_limpiar_terminos(self):
        self.assertEqual(servidor.limpiar_terminos("«ulcerative colitis diet»."), "ulcerative colitis diet")
        self.assertIsNone(servidor.limpiar_terminos("Qué tasas\n\n" + servidor.NOTA_CORTADA))
        self.assertIsNone(servidor.limpiar_terminos(" ".join(["palabra"] * 30)))
        self.assertIsNone(servidor.limpiar_terminos(""))

    def test_atajo_de_voz_devuelve_texto_llano_y_breve(self):
        Simulado.respuesta_ia = (200, {"choices": [{"message": {"content":
            "## Calprotectina\nEs una **proteína** de `inflamación`.\n\n---\n- Normal: menos de 50\n> Consulta a tu médico"}}]})
        estado, cabeceras, cuerpo = self.pedir("/api/rapida", {"pregunta": " ¿Qué es la calprotectina? ", "area": "EPOC"})
        self.assertEqual(estado, 200)
        self.assertEqual(cabeceras["Content-Type"], "text/plain; charset=utf-8")
        self.assertEqual(cuerpo.decode(), "Calprotectina\nEs una proteína de inflamación.\n\n• Normal: menos de 50\nConsulta a tu médico")
        enviado = Simulado.recibidas[-1][1]["messages"]
        self.assertIn("120 palabras", enviado[0]["content"])
        self.assertIn("EPOC", enviado[0]["content"])
        self.assertEqual(enviado[1:], [{"role": "user", "content": "¿Qué es la calprotectina?"}])
        self.pedir("/api/rapida", {"pregunta": "¿Qué es un audífono?"})
        sistema = Simulado.recibidas[-1][1]["messages"][0]["content"]
        for cuaderno in ("enfermedad de Crohn", "EPOC", "Hipoacusia", "Deduce por la pregunta", "120 palabras"):
            self.assertIn(cuaderno, sistema)
        self.assertNotIn("sugiere usar el cuaderno", sistema)
        self.pedir("/api/rapida", {"pregunta": "Hola", "area": "Hipoacusia"})
        self.assertNotIn("EPOC", Simulado.recibidas[-1][1]["messages"][0]["content"])
        self.pedir("/api/preguntar", {"area": "todos", "mensajes": [{"rol": "user", "texto": "Hola"}]})
        self.assertNotIn("Deduce por la pregunta", Simulado.recibidas[-1][1]["messages"][0]["content"])
        self.preguntar([{"rol": "user", "texto": "Hola"}])
        self.assertNotIn("120 palabras", Simulado.recibidas[-1][1]["messages"][0]["content"])

    def test_atajo_de_voz_errores_en_texto(self):
        Simulado.respuesta_ia = (402, {"error": {"code": 402}})
        estado, cabeceras, cuerpo = self.pedir("/api/rapida", {"pregunta": "Hola"})
        self.assertEqual((estado, cuerpo.decode()), (502, servidor.AVISO_ADMIN))
        self.assertTrue(cabeceras["Content-Type"].startswith("text/plain"))
        self.assertEqual(self.pedir("/api/rapida", {"pregunta": ""})[2].decode(), "No he entendido la pregunta. Vuelve a intentarlo.")
        self.assertEqual(self.pedir("/api/rapida", crudo=b"x", tipo="text/plain")[2].decode(), "La petición no es válida.")

    def test_pasarela_de_windows_pone_la_clave_y_los_ajustes(self):
        cuerpo = {"model": "openai/gpt-caro", "max_tokens": 99999, "provider": {"sort": "throughput"},
                  "messages": [{"role": "system", "content": "Contexto del cuaderno"}, {"role": "user", "content": "Hola"}]}
        estado, _, respuesta = self.pedir("/api/ia", cuerpo)
        self.assertEqual(estado, 200)
        self.assertEqual(json.loads(respuesta)["choices"][0]["message"]["content"], "Respuesta de prueba.")
        clave, enviado = Simulado.recibidas[-1]
        self.assertEqual(clave, "Bearer sk-prueba-no-real")
        self.assertEqual(enviado["model"], "deepseek/deepseek-v4.1-flash-1017")
        self.assertEqual(enviado["max_tokens"], 4000)
        self.assertEqual(enviado["provider"], {"sort": "price"})
        self.assertEqual(enviado["reasoning"], {"effort": "low"})
        self.assertEqual(enviado["messages"], cuerpo["messages"])

    def test_pasarela_devuelve_los_errores_de_openrouter(self):
        Simulado.respuesta_ia = (402, {"error": {"code": 402, "message": "Insufficient credits"}})
        estado, _, respuesta = self.pedir("/api/ia", {"messages": [{"role": "user", "content": "Hola"}]})
        self.assertEqual((estado, json.loads(respuesta)["error"]["code"]), (402, 402))
        Simulado.respuesta_ia = (200, {"choices": [{"finish_reason": "length", "message": {"content": "Qué"}}]})
        self.assertEqual(json.loads(self.pedir("/api/ia", {"messages": [{"role": "user", "content": "x"}]})[2])
                         ["choices"][0]["finish_reason"], "length")
        os.environ["OPENROUTER_API_KEY"] = ""
        self.assertEqual(self.pedir("/api/ia", {"messages": [{"role": "user", "content": "x"}]})[0], 401)

    def test_pasarela_rechaza_lo_que_no_es_una_consulta(self):
        malos = [{}, {"messages": []}, {"messages": [{"role": "assistant", "content": "x"}]},
                 {"messages": [{"role": "user", "content": "x"}, {"role": "system", "content": "y"}, {"role": "user", "content": "z"}]},
                 {"messages": [{"role": "tool", "content": "x"}]}, {"messages": [{"role": "user", "content": 5}]},
                 {"messages": [{"role": "user", "content": "x" * (servidor.MAX_PASARELA + 10)}]}]
        for cuerpo in malos:
            self.assertEqual(self.pedir("/api/ia", cuerpo)[0], 400, str(cuerpo)[:80])
        self.assertEqual(Simulado.recibidas, [])
        servidor.limite = servidor.Limite(1)
        self.pedir("/api/ia", {"messages": [{"role": "user", "content": "1"}]})
        self.assertEqual(self.pedir("/api/ia", {"messages": [{"role": "user", "content": "2"}]})[0], 429)

    def test_paginas_y_cabeceras(self):
        estado, cabeceras, cuerpo = self.pedir("/")
        self.assertEqual(estado, 200)
        self.assertIn(b"Consulta de salud", cuerpo)
        self.assertIn("default-src 'self'", cabeceras["Content-Security-Policy"])
        self.assertEqual(self.pedir("/manifest.webmanifest")[1]["Content-Type"], "application/manifest+json; charset=utf-8")
        self.assertEqual(self.pedir("/icono-180.png")[1]["Content-Type"], "image/png")
        for ruta in ("/../servidor.py", "/%2e%2e/servidor.py", "/no-existe.js", "/static/../servidor.py"):
            self.assertEqual(self.pedir(ruta)[0], 404, ruta)
        self.assertEqual(json.loads(self.pedir("/salud")[2]), {"ok": True})


if __name__ == "__main__":
    unittest.main()

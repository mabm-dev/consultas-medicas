"""Arranca la app con la IA y Europe PMC simulados, para verla en el navegador sin clave ni gasto.

    python demo_local.py        # http://127.0.0.1:8096
"""

import os
import time

import servidor
from test_servidor import Simulado, arrancar

RESPUESTA = """## Qué es la calprotectina
Es una proteína de los **glóbulos blancos** que aparece en las heces cuando hay inflamación en el intestino.

## Cómo se interpreta
- Por debajo de `50 µg/g` suele considerarse normal.
- Valores altos apuntan a **inflamación activa**, pero no dicen dónde ni por qué.
1. Se compara siempre con tus valores anteriores.
2. Tu equipo de digestivo la valora junto a síntomas y pruebas.

> Esto no sustituye la opinión de tu médico."""

if __name__ == "__main__":
    Simulado.respuesta_ia = (200, {"choices": [{"message": {"content": RESPUESTA}}]})
    simulado = arrancar(Simulado)
    base = f"http://127.0.0.1:{simulado.server_address[1]}"
    servidor.OPENROUTER_URL = base + "/ia"
    servidor.EUROPEPMC_URL = base + "/pmc"
    os.environ["OPENROUTER_API_KEY"] = "sk-demo-no-real"
    # El cuaderno de la demo se guarda sin cifrar en una carpeta temporal (EII_SIN_CIFRAR solo existe para esto).
    import tempfile
    os.environ.setdefault("EII_DATOS", tempfile.mkdtemp(prefix="eii-demo-"))
    os.environ["EII_SIN_CIFRAR"] = "1"
    os.environ["EII_PUERTO"] = os.environ.get("EII_PUERTO", "8096")
    servidor.main()

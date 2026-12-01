"""Comprobación diaria de EII-Chron web. Si algo falla, avisa por Matrix.

Comprueba que el servicio responde, que Tailscale lo publica y que la clave de OpenRouter vale y le queda margen
(GET /api/v1/key: no gasta nada). Si todo está bien no envía nada.

Configuración en /etc/eii-chron-aviso.env (permisos 600):
    MATRIX_URL=https://matrix.ejemplo        # el servidor de Matrix
    MATRIX_TOKEN=...                          # token de acceso de un usuario bot
    MATRIX_SALA=!idDeLaSala:ejemplo          # la sala donde quieres el aviso (el bot debe estar dentro)
Sin esa configuración, el resultado solo queda en el registro (journalctl -u eii-chron-aviso).

    python3 aviso.py            # comprueba y avisa si hay problemas
    python3 aviso.py --prueba   # envía siempre un mensaje, para comprobar que el aviso llega
"""

from __future__ import annotations

import json
import os
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

SERVICIO = os.environ.get("EII_SALUD_URL", "http://127.0.0.1:8095/salud")
OPENROUTER_CLAVE_URL = os.environ.get("EII_OPENROUTER_CLAVE_URL", "https://openrouter.ai/api/v1/key")
MARGEN = 0.2  # avisa cuando queda menos del 20 % del límite de gasto


def leer_json(url: str, clave: str | None = None) -> tuple[int, dict]:
    cabeceras = {"Authorization": "Bearer " + clave} if clave else {}
    try:
        with urllib.request.urlopen(urllib.request.Request(url, headers=cabeceras), timeout=20) as respuesta:
            return respuesta.status, json.loads(respuesta.read(256 * 1024) or b"{}")
    except urllib.error.HTTPError as error:
        return error.code, {}
    except (urllib.error.URLError, TimeoutError, OSError, json.JSONDecodeError):
        return 0, {}


def problemas() -> list[str]:
    encontrados = []
    estado, datos = leer_json(SERVICIO)
    if estado != 200 or datos.get("ok") is not True:
        encontrados.append("El servicio no responde (systemctl status eii-chron-web).")

    try:
        publicado = subprocess.run(["tailscale", "serve", "status"], capture_output=True, text=True, timeout=20).stdout
        if "127.0.0.1:8095" not in publicado:
            encontrados.append("Tailscale no está publicando la app (tailscale serve status).")
    except (OSError, subprocess.SubprocessError):
        encontrados.append("No se pudo consultar Tailscale.")

    clave = os.environ.get("OPENROUTER_API_KEY", "").strip()
    if not clave:
        encontrados.append("Falta la clave de OpenRouter en /etc/eii-chron-web.env.")
    else:
        estado, datos = leer_json(OPENROUTER_CLAVE_URL, clave)
        info = datos.get("data") if isinstance(datos.get("data"), dict) else {}
        if estado in (401, 403):
            encontrados.append("OpenRouter rechaza la clave: ya no vale o se ha borrado.")
        elif estado == 402:
            encontrados.append("OpenRouter dice que no hay saldo.")
        elif estado != 200:
            encontrados.append(f"No se pudo consultar la clave en OpenRouter (respuesta {estado or 'sin conexión'}).")
        else:
            limite, queda = info.get("limit"), info.get("limit_remaining")
            if isinstance(limite, (int, float)) and limite > 0 and isinstance(queda, (int, float)) and queda < limite * MARGEN:
                encontrados.append(f"A la clave le quedan {queda:.2f} $ de un límite de {limite:.2f} $. "
                                   "Cuando llegue a cero, la app dirá «Consulta con el administrador».")
    return encontrados


def enviar_matrix(texto: str) -> bool:
    url, token, sala = (os.environ.get(n, "").strip() for n in ("MATRIX_URL", "MATRIX_TOKEN", "MATRIX_SALA"))
    if not (url and token and sala):
        return False
    destino = (f"{url.rstrip('/')}/_matrix/client/v3/rooms/{urllib.parse.quote(sala, safe='')}"
               f"/send/m.room.message/eii-aviso-{int(time.time() * 1000)}")
    cuerpo = json.dumps({"msgtype": "m.text", "body": texto}).encode("utf-8")
    peticion = urllib.request.Request(destino, data=cuerpo, method="PUT", headers={
        "Authorization": "Bearer " + token, "Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(peticion, timeout=20) as respuesta:
            return 200 <= respuesta.status < 300
    except (urllib.error.URLError, TimeoutError, OSError):
        return False


def main(argumentos: list[str]) -> int:
    prueba = "--prueba" in argumentos
    encontrados = problemas()
    if encontrados:
        texto = "⚠️ EII-Chron web (consulta de salud) tiene problemas:\n" + "\n".join("• " + p for p in encontrados)
    elif prueba:
        texto = "✅ EII-Chron web: aviso de prueba. Servicio, Tailscale y clave de OpenRouter, bien."
    else:
        print("Todo bien.")
        return 0
    print(texto)
    if enviar_matrix(texto):
        print("Aviso enviado por Matrix.")
    elif os.environ.get("MATRIX_URL"):
        print("No se pudo enviar el aviso por Matrix.")
        return 2
    else:
        print("Matrix sin configurar: el aviso solo queda en el registro.")
    return 1 if encontrados else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

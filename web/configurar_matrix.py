"""Configura el aviso diario por Matrix sin que el token del bot se vea en ningún momento.

Se ejecuta como root en el contenedor del servidor (después de crear el usuario del bot en Matrix):

    python3 configurar_matrix.py

Pide el usuario y la contraseña del bot (la contraseña no se muestra al escribirla) y tu usuario de Matrix. Inicia
sesión como el bot, crea la sala privada «Avisos salud», te invita, guarda /etc/eii-chron-aviso.env (permisos 600) y
envía un mensaje de prueba. Solo tienes que aceptar la invitación en Element.
"""

from __future__ import annotations

import getpass
import json
import os
import sys
import urllib.error
import urllib.parse
import urllib.request

SERVIDOR = os.environ.get("MATRIX_URL", "https://anima.tail461237.ts.net").rstrip("/")
DESTINO = os.environ.get("EII_AVISO_ENV", "/etc/eii-chron-aviso.env")


def llamar(metodo: str, ruta: str, cuerpo: dict | None = None, token: str | None = None) -> dict:
    cabeceras = {"Content-Type": "application/json"}
    if token:
        cabeceras["Authorization"] = "Bearer " + token
    datos = json.dumps(cuerpo).encode() if cuerpo is not None else None
    peticion = urllib.request.Request(SERVIDOR + ruta, data=datos, method=metodo, headers=cabeceras)
    try:
        with urllib.request.urlopen(peticion, timeout=30) as respuesta:
            return json.loads(respuesta.read() or b"{}")
    except urllib.error.HTTPError as error:
        try:
            detalle = json.loads(error.read()).get("error", "")
        except ValueError:
            detalle = ""
        raise SystemExit(f"Matrix respondió {error.code}: {detalle or 'error'}") from None
    except (urllib.error.URLError, OSError) as error:
        raise SystemExit(f"No se pudo conectar con {SERVIDOR}: {error}") from None


def configurar(bot: str, clave: str, persona: str, servidor_nombre: str) -> str:
    sesion = llamar("POST", "/_matrix/client/v3/login", {
        "type": "m.login.password", "identifier": {"type": "m.id.user", "user": bot}, "password": clave,
        "initial_device_display_name": "eii-salud aviso diario"})
    token = sesion["access_token"]
    persona = persona if persona.startswith("@") else f"@{persona}:{servidor_nombre}"
    sala = llamar("POST", "/_matrix/client/v3/createRoom", {
        "name": "Avisos salud", "topic": "Avisos de EII-Chron web (eii-salud)", "preset": "private_chat",
        "invite": [persona]}, token)["room_id"]
    viejo = os.umask(0o077)
    try:
        with open(DESTINO, "w", encoding="utf-8") as salida:
            salida.write(f"MATRIX_URL={SERVIDOR}\nMATRIX_TOKEN={token}\nMATRIX_SALA={sala}\n")
    finally:
        os.umask(viejo)
    os.chmod(DESTINO, 0o600)
    llamar("PUT", f"/_matrix/client/v3/rooms/{urllib.parse.quote(sala, safe='')}/send/m.room.message/configuracion",
           {"msgtype": "m.text", "body": "✅ Aviso de EII-Chron web configurado. Aquí llegarán los avisos si algo falla."}, token)
    return sala


def main():
    if os.geteuid() != 0:
        sys.exit("Ejecútalo como root.")
    print(f"Servidor Matrix: {SERVIDOR}")
    bot = input("Usuario del bot (por ejemplo aviso-salud): ").strip().lstrip("@").split(":")[0]
    clave = getpass.getpass("Contraseña del bot (no se ve al escribirla): ")
    persona = input("Tu usuario de Matrix, a quien invitar (por ejemplo miguel): ").strip()
    nombre = urllib.parse.urlsplit(SERVIDOR).hostname.split(".")[0]
    sala = configurar(bot, clave, persona, nombre)
    print(f"Hecho. Sala creada: {sala}. Configuración guardada en {DESTINO} (permisos 600).")
    print("Acepta la invitación a «Avisos salud» en Element: ya tienes allí un mensaje de prueba.")


if __name__ == "__main__":
    main()

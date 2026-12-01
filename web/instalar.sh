#!/bin/sh
# Instala o actualiza EII-Chron web en un Debian o Ubuntu (pensado para un contenedor LXC pequeño).
# Se ejecuta como root desde la carpeta web/ del repositorio:   sh instalar.sh
# La primera vez pide la clave de OpenRouter (no se muestra al escribirla). Al actualizar, la clave se conserva.
set -eu

[ "$(id -u)" -eq 0 ] || { echo "Ejecútalo como root."; exit 1; }
ORIGEN=$(cd "$(dirname "$0")" && pwd)
[ -f "$ORIGEN/servidor.py" ] || { echo "No encuentro servidor.py junto a este script."; exit 1; }

command -v python3 >/dev/null || { apt-get update -q && apt-get install -y -q python3; }
# Cifrado del cuaderno (AES-GCM): librería oficial de Debian.
python3 -c 'import cryptography' 2>/dev/null || { apt-get update -q && apt-get install -y -q python3-cryptography; }
python3 -c 'import sys; sys.exit(0 if sys.version_info >= (3, 10) else 1)' || { echo "Hace falta Python 3.10 o posterior."; exit 1; }

id eii-web >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin eii-web

# Código: se copia entero (solo el servidor y la carpeta static; las pruebas y la demo no hacen falta).
install -d -m 755 /opt/eii-chron-web /opt/eii-chron-web/static
install -m 644 "$ORIGEN/servidor.py" /opt/eii-chron-web/servidor.py
install -m 644 "$ORIGEN/aviso.py" /opt/eii-chron-web/aviso.py
install -m 644 "$ORIGEN/cuaderno.py" /opt/eii-chron-web/cuaderno.py
install -m 644 "$ORIGEN/pdf.py" /opt/eii-chron-web/pdf.py
install -m 644 "$ORIGEN/avisos.py" /opt/eii-chron-web/avisos.py
install -m 644 "$ORIGEN/resumen.py" /opt/eii-chron-web/resumen.py
rm -f /opt/eii-chron-web/static/*
install -m 644 "$ORIGEN"/static/* /opt/eii-chron-web/static/

# Clave: solo la primera vez.
if [ ! -s /etc/eii-chron-web.env ]; then
    printf "Clave de OpenRouter para esta app (empieza por sk-or-): "
    stty -echo 2>/dev/null || true
    read -r CLAVE
    stty echo 2>/dev/null || true
    echo
    case "$CLAVE" in sk-*) ;; *) echo "Eso no parece una clave de OpenRouter."; exit 1 ;; esac
    umask 077
    printf 'OPENROUTER_API_KEY=%s\nEII_MAX_POR_HORA=60\n' "$CLAVE" > /etc/eii-chron-web.env
    unset CLAVE
fi
# Clave del cuaderno: se crea una vez. Sin ella el cuaderno guardado no se puede leer: no la borres.
if ! grep -q '^EII_CLAVE_DATOS=' /etc/eii-chron-web.env; then
    printf 'EII_CLAVE_DATOS=%s\n' "$(python3 -c 'import base64, secrets; print(base64.b64encode(secrets.token_bytes(32)).decode())')" >> /etc/eii-chron-web.env
    echo "Creada la clave de cifrado del cuaderno en /etc/eii-chron-web.env."
fi
chown root:root /etc/eii-chron-web.env
chmod 600 /etc/eii-chron-web.env

install -m 644 "$ORIGEN/eii-chron-web.service" /etc/systemd/system/eii-chron-web.service
install -m 644 "$ORIGEN/eii-chron-aviso.service" /etc/systemd/system/eii-chron-aviso.service
install -m 644 "$ORIGEN/eii-chron-aviso.timer" /etc/systemd/system/eii-chron-aviso.timer
install -m 644 "$ORIGEN/eii-chron-resumen.service" /etc/systemd/system/eii-chron-resumen.service
install -m 644 "$ORIGEN/eii-chron-resumen.timer" /etc/systemd/system/eii-chron-resumen.timer
[ -f /etc/eii-chron-aviso.env ] && chown root:root /etc/eii-chron-aviso.env && chmod 600 /etc/eii-chron-aviso.env
systemctl daemon-reload
systemctl enable --quiet eii-chron-web
systemctl enable --quiet --now eii-chron-aviso.timer
systemctl enable --quiet --now eii-chron-resumen.timer
systemctl restart eii-chron-web
sleep 2
if python3 -c 'import urllib.request; urllib.request.urlopen("http://127.0.0.1:8095/salud", timeout=5)'; then
    echo "EII-Chron web funciona en http://127.0.0.1:8095 (solo dentro de este equipo)."
else
    echo "El servicio no responde. Mira: journalctl -u eii-chron-web -n 30"
    exit 1
fi

if command -v tailscale >/dev/null; then
    tailscale serve --bg --https=443 http://127.0.0.1:8095 >/dev/null
    echo "Publicado en Tailscale con HTTPS:"
    tailscale serve status | head -3
else
    echo "Falta Tailscale. Instálalo y vuelve a ejecutar este script (mira README.md)."
fi

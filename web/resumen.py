"""Resumen semanal por Matrix: tomas marcadas, diario y citas de los próximos días. Lo lanza eii-chron-resumen.timer
cada domingo a las 20:00 (hora de Madrid). Usa la misma configuración que el aviso diario (/etc/eii-chron-aviso.env).

    python3 resumen.py            # envía el resumen de los últimos 7 días
    python3 resumen.py --mostrar  # solo lo enseña, sin enviarlo
"""

from __future__ import annotations

import datetime
import os
import sys
from pathlib import Path

import aviso
import cuaderno

NOMBRES = {"eii-chron": "EII-Chron", "epoc": "EPOC", "hipoacusia": "Hipoacusia"}


def _media(valores) -> str | None:
    valores = [v for v in valores if v is not None]
    return f"{sum(valores) / len(valores):.1f}".replace(".", ",") if valores else None


def componer(cuadernos: dict, tomadas: dict, hoy: datetime.date) -> str:
    """El texto del resumen de los 7 días que terminan hoy."""
    dias = [(hoy - datetime.timedelta(days=i)).isoformat() for i in range(6, -1, -1)]
    lineas = [f"🗓️ Resumen de la semana ({datetime.date.fromisoformat(dias[0]):%d/%m} – {hoy:%d/%m})"]

    # Medicación: tomas marcadas frente a las previstas.
    tomas = []
    for area, c in cuadernos.items():
        for m in c.get("Medications", []):
            if not m.get("Times"):
                continue
            previstas = [(d, h) for d in dias if cuaderno.activa(m, d) for h in m["Times"]]
            if not previstas:
                continue
            hechas = sum(1 for d, h in previstas if f"{m['Id']}|{h}" in tomadas.get(d, []))
            dosis = f" {m['Dose']}" if m.get("Dose") else ""
            aviso_falta = " ⚠️" if hechas < len(previstas) * 0.8 else ""
            tomas.append(f"• {m['Name']}{dosis}: {hechas} de {len(previstas)} tomas marcadas{aviso_falta}")
    if tomas:
        lineas += ["", "💊 Medicación"] + tomas

    # Diario de síntomas, por cuaderno.
    for area, c in cuadernos.items():
        semana = [d for d in c.get("Daily", []) if d["Date"] in dias]
        if not semana:
            continue
        partes = [f"{len(semana)} de 7 días apuntados"]
        if (dolor := _media(d.get("Pain") for d in semana)) is not None:
            partes.append(f"dolor medio {dolor}/10 (máx. {max(d['Pain'] for d in semana if d.get('Pain') is not None)})")
        if (dep := _media(d.get("Stools") for d in semana)) is not None:
            partes.append(f"{dep} deposiciones al día")
        sangre = sum(1 for d in semana if d.get("Blood") is True)
        if sangre:
            partes.append(f"{sangre} días con sangre ⚠️")
        if (cansancio := _media(d.get("Fatigue") for d in semana)) is not None:
            partes.append(f"cansancio {cansancio}/10")
        lineas += ["", f"📓 Diario · {NOMBRES[area]}", "• " + " · ".join(partes)]
    if not any(c.get("Daily") and any(d["Date"] in dias for d in c["Daily"]) for c in cuadernos.values()):
        lineas += ["", "📓 Diario: no se ha apuntado ningún día esta semana."]

    # Citas de los próximos 7 días.
    limite = (hoy + datetime.timedelta(days=7)).isoformat()
    citas = sorted(((e["Date"], e["Title"], NOMBRES[a]) for a, c in cuadernos.items() for e in c.get("Timeline", [])
                    if e.get("Kind") == "Cita" and hoy.isoformat() <= e["Date"] <= limite))
    if citas:
        lineas += ["", "📅 Citas próximas"] + [f"• {datetime.date.fromisoformat(d):%d/%m} · {t} ({n})" for d, t, n in citas]
    return "\n".join(lineas)


def main(argumentos: list[str]) -> int:
    clave = os.environ.get("EII_CLAVE_DATOS", "").strip() or None
    almacen = cuaderno.Almacen(Path(os.environ.get("EII_DATOS", "/var/lib/eii-chron-web")),
                               cuaderno.Cifrador(clave, sin_cifrar=os.environ.get("EII_SIN_CIFRAR") == "1"))
    cuadernos = {}
    for area in cuaderno.CUADERNOS:
        try:
            cuadernos[area] = almacen.leer(area)["cuaderno"]
        except Exception as error:  # noqa: BLE001
            print(f"No se pudo leer {area}: {error}")
    texto = componer(cuadernos, cuaderno.Tomas(almacen.raiz).leer(), datetime.date.today())
    print(texto)
    if "--mostrar" in argumentos:
        return 0
    if aviso.enviar_matrix(texto):
        print("Resumen enviado por Matrix.")
        return 0
    print("No se pudo enviar por Matrix (¿falta /etc/eii-chron-aviso.env?).")
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

"""Dibuja los iconos de la app (sin dependencias): un bocadillo de conversación blanco con una cruz verde, sobre verde.

    python iconos.py      # escribe static/icono-180.png, icono-192.png e icono-512.png
"""

import struct
import zlib
from pathlib import Path

VERDE = (23, 103, 79)
BLANCO = (255, 254, 250)


def color(x: float, y: float) -> tuple[int, int, int]:
    """El color en coordenadas 0..1. El fondo llena todo el cuadro: iOS redondea las esquinas."""
    # Bocadillo: rectángulo redondeado con una punta abajo a la izquierda.
    izq, der, arr, aba, radio = 0.2, 0.8, 0.22, 0.68, 0.1
    cx = min(max(x, izq + radio), der - radio)
    cy = min(max(y, arr + radio), aba - radio)
    dentro = (x - cx) ** 2 + (y - cy) ** 2 <= radio ** 2 and izq <= x <= der and arr <= y <= aba
    punta = 0.66 <= y <= 0.82 and 0.3 <= x <= 0.44 and (x - 0.3) >= (y - 0.66) * 0.0 and x <= 0.44 - (y - 0.66) * 0.875
    if not (dentro or punta):
        return VERDE
    # Cruz de salud en el centro del bocadillo.
    centro_x, centro_y, brazo, grosor = 0.5, 0.45, 0.14, 0.05
    if (abs(x - centro_x) <= grosor and abs(y - centro_y) <= brazo) or (abs(y - centro_y) <= grosor and abs(x - centro_x) <= brazo):
        return VERDE
    return BLANCO


def png(lado: int) -> bytes:
    muestras = 3  # suavizado de bordes
    filas = bytearray()
    for fila in range(lado):
        filas.append(0)
        for columna in range(lado):
            r = g = b = 0
            for i in range(muestras):
                for j in range(muestras):
                    c = color((columna + (i + 0.5) / muestras) / lado, (fila + (j + 0.5) / muestras) / lado)
                    r, g, b = r + c[0], g + c[1], b + c[2]
            n = muestras * muestras
            filas += bytes((r // n, g // n, b // n))

    def bloque(tipo: bytes, datos: bytes) -> bytes:
        return struct.pack(">I", len(datos)) + tipo + datos + struct.pack(">I", zlib.crc32(tipo + datos) & 0xFFFFFFFF)

    cabecera = struct.pack(">IIBBBBB", lado, lado, 8, 2, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + bloque(b"IHDR", cabecera) + bloque(b"IDAT", zlib.compress(bytes(filas), 9)) + bloque(b"IEND", b"")


if __name__ == "__main__":
    destino = Path(__file__).resolve().parent / "static"
    for lado in (180, 192, 512):
        (destino / f"icono-{lado}.png").write_bytes(png(lado))
        print(f"icono-{lado}.png")

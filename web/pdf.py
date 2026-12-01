"""El resumen de «Mi consulta» en PDF, sin librerías: el mismo diseño que el PDF de la app de Windows (ConsultationPdf).

Usa las fuentes estándar Helvetica y Helvetica-Bold (todo lector de PDF las tiene) con la codificación WinAnsi, que
cubre el español (tildes, ñ, ¿¡, µ, ·, –). Lo que no cabe en esa codificación sale como «?».
"""

from __future__ import annotations

A4 = (595.28, 841.89)
MARGEN = 46.0

# Anchos de Helvetica en milésimas de cuerpo (ASCII 32-126), para cortar las líneas donde toca.
_ANCHOS = [278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278] + [556] * 10 + \
          [278, 278, 584, 584, 584, 556, 1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
           667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556, 333, 556, 556, 500, 556, 556,
           278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334,
           260, 334, 584]
_OTROS = {"á": 556, "é": 556, "í": 278, "ó": 556, "ú": 556, "ü": 556, "ñ": 556, "Á": 667, "É": 667, "Í": 278, "Ó": 778,
          "Ú": 722, "Ü": 722, "Ñ": 722, "¿": 611, "¡": 333, "·": 278, "µ": 556, "º": 365, "ª": 370, "–": 556, "—": 1000,
          "€": 556, "“": 333, "”": 333, "‘": 222, "’": 222, "…": 1000, "•": 350, "°": 400, "«": 556, "»": 556}

TINTA = (27, 48, 43)
ACENTO = (23, 103, 79)
APAGADO = (78, 99, 88)
LINEA = (205, 222, 212)


def ancho(texto: str, cuerpo: float, negrita: bool = False) -> float:
    total = 0
    for c in texto:
        o = ord(c)
        total += _ANCHOS[o - 32] if 32 <= o <= 126 else _OTROS.get(c, 556)
    # Helvetica-Bold es algo más ancha: se mide con margen para no salirse.
    return total * cuerpo / 1000 * (1.08 if negrita else 1)


def cortar(texto: str, cuerpo: float, maximo: float, negrita: bool = False) -> list[str]:
    lineas = []
    for parrafo in texto.replace("\r\n", "\n").replace("\r", "\n").split("\n"):
        linea = ""
        for palabra in parrafo.split():
            prueba = f"{linea} {palabra}" if linea else palabra
            if ancho(prueba, cuerpo, negrita) <= maximo:
                linea = prueba
                continue
            if linea:
                lineas.append(linea)
            # Una palabra más larga que la línea (un enlace) se parte por caracteres.
            while ancho(palabra, cuerpo, negrita) > maximo:
                corte = len(palabra)
                while corte > 1 and ancho(palabra[:corte], cuerpo, negrita) > maximo:
                    corte -= 1
                lineas.append(palabra[:corte])
                palabra = palabra[corte:]
            linea = palabra
        lineas.append(linea)
    return lineas


def _cadena(texto: str) -> str:
    datos = texto.encode("cp1252", errors="replace")
    return "(" + "".join(chr(b) for b in datos).replace("\\", "\\\\").replace("(", "\\(").replace(")", "\\)") + ")"


def _color(rgb) -> str:
    return " ".join(f"{v / 255:.3f}" for v in rgb) + " rg"


class _Paginas:
    def __init__(self, area: str, fecha: str):
        self.area, self.fecha = area, fecha
        self.paginas: list[list[str]] = []
        self.ancho, self.alto = A4
        self.derecha = self.ancho - MARGEN
        self.fondo = 61.0
        self.nueva()

    def texto(self, x, y, texto, cuerpo, color, negrita=False):
        self.actual.append(f"BT /{'F2' if negrita else 'F1'} {cuerpo} Tf {_color(color)} {x:.2f} {self.alto - y:.2f} Td "
                           f"{_cadena(texto)} Tj ET")

    def raya(self, y):
        self.actual.append(f"{' '.join(f'{v / 255:.3f}' for v in LINEA)} RG 1 w {MARGEN:.2f} {self.alto - y:.2f} m "
                           f"{self.derecha:.2f} {self.alto - y:.2f} l S")

    def nueva(self):
        self.actual = []
        self.paginas.append(self.actual)
        self.y = 45.0
        self.texto(MARGEN, self.y, self.area.upper(), 10, ACENTO, True)
        self.texto(self.derecha - ancho(self.fecha, 9), self.y, self.fecha, 9, APAGADO)
        self.y += 31
        primera = len(self.paginas) == 1
        self.texto(MARGEN, self.y, "Resumen para consulta" if primera else "Resumen para consulta · continuación",
                   24 if primera else 14, TINTA)
        self.y += 19
        self.raya(self.y)
        self.y += 23
        pie = self.alto - self.fondo + 10
        self.raya(pie)
        self.texto(MARGEN, pie + 17, "Datos seleccionados del cuaderno personal", 8, APAGADO)
        numero = f"Página {len(self.paginas)}"
        self.texto(self.derecha - ancho(numero, 8), pie + 17, numero, 8, APAGADO)

    def asegurar(self, alto):
        if self.y + alto > self.alto - self.fondo:
            self.nueva()

    def escribir(self, texto, cuerpo, color, interlineado, negrita=False):
        for linea in cortar(texto, cuerpo, self.derecha - MARGEN, negrita):
            self.asegurar(interlineado)
            self.texto(MARGEN, self.y, linea, cuerpo, color, negrita)
            self.y += interlineado


def consulta_pdf(area: str, fecha: str, notas: str, elementos: list[dict]) -> bytes:
    """elementos: [{"grupo": "Resultados", "titulo": "...", "detalle": "..."}], en el orden en que deben salir."""
    p = _Paginas(area, fecha)
    if notas.strip():
        p.escribir("Preguntas y notas", 14, ACENTO, 19, True)
        p.escribir(notas.strip(), 10, TINTA, 15)
        p.y += 10
    grupos: dict[str, list[dict]] = {}
    for e in elementos:
        grupos.setdefault(e["grupo"], []).append(e)
    for grupo, lista in grupos.items():
        p.asegurar(44)
        p.escribir(grupo, 14, ACENTO, 21, True)
        for e in lista:
            p.asegurar(32)
            p.escribir(e["titulo"], 10, TINTA, 14, True)
            if e.get("detalle", "").strip():
                p.escribir(e["detalle"], 9, APAGADO, 13)
            p.y += 8

    objetos: list[bytes] = []
    hijos = []
    for i, contenido in enumerate(p.paginas):
        flujo = "\n".join(contenido).encode("latin-1")
        n_pagina, n_flujo = 5 + 2 * i, 6 + 2 * i
        hijos.append(f"{n_pagina} 0 R")
        objetos.append(f"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {A4[0]} {A4[1]}] "
                       f"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {n_flujo} 0 R >>".encode())
        objetos.append(f"<< /Length {len(flujo)} >>\nstream\n".encode() + flujo + b"\nendstream")
    cabecera = [
        b"<< /Type /Catalog /Pages 2 0 R >>",
        f"<< /Type /Pages /Kids [{' '.join(hijos)}] /Count {len(hijos)} >>".encode(),
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>",
    ]
    titulo = _cadena(f"{area} · Resumen para consulta")
    todos = cabecera + objetos + [f"<< /Title {titulo} /Producer (EII-Chron web) >>".encode("latin-1")]
    salida = bytearray(b"%PDF-1.4\n%\xe2\xe3\xcf\xd3\n")
    posiciones = []
    for numero, cuerpo in enumerate(todos, start=1):
        posiciones.append(len(salida))
        salida += f"{numero} 0 obj\n".encode() + cuerpo + b"\nendobj\n"
    xref = len(salida)
    salida += f"xref\n0 {len(todos) + 1}\n0000000000 65535 f \n".encode()
    for posicion in posiciones:
        salida += f"{posicion:010d} 00000 n \n".encode()
    salida += (f"trailer\n<< /Size {len(todos) + 1} /Root 1 0 R /Info {len(todos)} 0 R >>\n"
               f"startxref\n{xref}\n%%EOF\n").encode("latin-1")
    return bytes(salida)

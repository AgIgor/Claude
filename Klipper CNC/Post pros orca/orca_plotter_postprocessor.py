#!/usr/bin/env python3
"""Pos-processador do OrcaSlicer: desenha a primeira camada com caneta no Klipper.

A caneta desce nos movimentos com extrusao e sobe em todo o resto. O desenho e
movido para comecar em X0 Y0 e o arquivo gerado roda no modo CNC, com Z0 sendo
a caneta encostada na placa (ver README.md do projeto).

Em caso de erro o arquivo original nao e alterado e a saida e diferente de zero.
"""
import argparse
import math
import os
import re
import sys

HEADER = "; pcb plot"
WORD = re.compile(r"([A-Z])\s*([+-]?(?:\d+\.?\d*|\.\d+))")
SKIPPED_TYPES = ("skirt", "brim", "prime tower", "wipe tower")
Z_TOLERANCE = 0.001


class ConversionError(Exception):
    pass


def number(value):
    text = f"{value:.3f}".rstrip("0").rstrip(".")
    return "0" if text in ("", "-0") else text


class OrcaReader:
    """Le o G-code do Orca e separa os tracos da primeira camada."""

    def __init__(self):
        self.x = self.y = None
        self.z = 0.0
        self.e = 0.0
        self.relative_xy = False
        self.relative_e = False
        self.skip_type = False
        self.draw_z = None
        self.ignored_layers = False
        self.strokes = []
        self.open_stroke = False

    def read(self, lines):
        if lines and lines[0].startswith(HEADER):
            raise ConversionError("arquivo ja convertido")
        for number_, line in enumerate(lines, 1):
            try:
                self.line(line)
            except ConversionError as error:
                raise ConversionError(f"linha {number_}: {error}: {line.strip()}")
        if not self.strokes:
            raise ConversionError("nenhum traco na primeira camada")
        return self.strokes

    def line(self, line):
        text, _, comment = line.partition(";")
        comment = comment.strip()
        if comment.startswith("TYPE:"):
            kind = comment[5:].strip().lower()
            self.skip_type = kind.startswith(SKIPPED_TYPES)
        text = text.strip().upper()
        if not text or not text[0] in "GM":
            return
        head = text.split()[0]
        args = {letter: float(value) for letter, value in WORD.findall(text[len(head):])}
        code = head[0] + head[1:].lstrip("0") if head[1:].strip("0") else head[0] + "0"
        if code in ("G0", "G1"):
            self.linear(args)
        elif code in ("G2", "G3"):
            self.arc(code, args)
        elif code == "G90":
            self.relative_xy = False
        elif code == "G91":
            self.relative_xy = True
        elif code == "M82":
            self.relative_e = False
        elif code == "M83":
            self.relative_e = True
        elif code == "G92" and "E" in args:
            self.e = args["E"]

    def extrudes(self, args):
        if "E" not in args:
            return False
        delta = args["E"] if self.relative_e else args["E"] - self.e
        self.e = self.e + args["E"] if self.relative_e else args["E"]
        return delta > 0

    def target(self, args):
        if self.relative_xy and ("X" in args or "Y" in args):
            raise ConversionError("movimento relativo em XY nao suportado")
        if "Z" in args:
            self.z = self.z + args["Z"] if self.relative_xy else args["Z"]
        return args.get("X", self.x), args.get("Y", self.y)

    def draws(self, extruding):
        """Marca a altura da primeira camada e recusa as seguintes."""
        if not extruding or self.skip_type:
            return False
        if self.draw_z is None:
            self.draw_z = self.z
        if self.z > self.draw_z + Z_TOLERANCE:
            self.ignored_layers = True
            return False
        return True

    def stroke(self):
        if not self.open_stroke:
            self.strokes.append([("L", self.x, self.y)])
            self.open_stroke = True
        return self.strokes[-1]

    def linear(self, args):
        extruding = self.extrudes(args)
        x, y = self.target(args)
        moves_xy = (x, y) != (self.x, self.y)
        if moves_xy and self.x is not None and self.draws(extruding):
            self.stroke().append(("L", x, y))
        elif moves_xy:
            self.open_stroke = False
        self.x, self.y = x, y

    def arc(self, code, args):
        extruding = self.extrudes(args)
        x, y = self.target(args)
        if "R" in args:
            raise ConversionError("arco com R nao suportado")
        if self.draws(extruding):
            if self.x is None:
                raise ConversionError("arco sem posicao inicial")
            self.stroke().append((code, x, y, args.get("I", 0), args.get("J", 0)))
        else:
            self.open_stroke = False
        self.x, self.y = x, y


def arc_points(start, segment):
    """Pontos ao longo do arco, usados so para calcular os limites."""
    code, x1, y1, i, j = segment
    x0, y0 = start
    cx, cy = x0 + i, y0 + j
    radius = math.hypot(i, j)
    begin = math.atan2(y0 - cy, x0 - cx)
    sweep = math.atan2(y1 - cy, x1 - cx) - begin
    if code == "G2" and sweep >= 0:
        sweep -= 2 * math.pi
    elif code == "G3" and sweep <= 0:
        sweep += 2 * math.pi
    return [(cx + radius * math.cos(begin + sweep * s / 64),
             cy + radius * math.sin(begin + sweep * s / 64)) for s in range(65)]


def stroke_points(stroke):
    points = [stroke[0][1:3]]
    for segment in stroke[1:]:
        if segment[0] == "L":
            points.append(segment[1:3])
        else:
            points.extend(arc_points(points[-1], segment))
    return points


def build_output(strokes, args):
    points = [point for stroke in strokes for point in stroke_points(stroke)]
    min_x = min(point[0] for point in points)
    min_y = min(point[1] for point in points)
    width = max(point[0] for point in points) - min_x
    height = max(point[1] for point in points) - min_y

    output = [
        HEADER,
        f"CNC_JOB_START XMIN=0 XMAX={number(width)} YMIN=0 YMAX={number(height)}"
        f" ZMIN={number(args.pen_down)} ZMAX={number(args.pen_up)} MESH=0",
        f"G0 Z{number(args.pen_up)} F{number(args.z_feed)}",
    ]
    for stroke in strokes:
        _, x, y = stroke[0]
        output.append(f"G0 X{number(x - min_x)} Y{number(y - min_y)} F{number(args.travel_feed)}")
        output.append(f"G1 Z{number(args.pen_down)} F{number(args.z_feed)}")
        for segment in stroke[1:]:
            if segment[0] == "L":
                command = f"G1 X{number(segment[1] - min_x)} Y{number(segment[2] - min_y)}"
            else:
                code, x1, y1, i, j = segment
                command = (f"{code} X{number(x1 - min_x)} Y{number(y1 - min_y)}"
                           f" I{number(i)} J{number(j)}")
            output.append(f"{command} F{number(args.draw_feed)}")
        output.append(f"G0 Z{number(args.pen_up)} F{number(args.z_feed)}")
    output.append("CNC_JOB_END")
    return output, width, height


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("arquivo", help="G-code do Orca; e substituido pelo resultado")
    parser.add_argument("--pen-up", type=float, default=1.0, help="mm acima de Z0")
    parser.add_argument("--pen-down", type=float, default=0.0, help="Z do desenho, em mm")
    parser.add_argument("--draw-feed", type=float, default=1200, help="mm/min desenhando")
    parser.add_argument("--travel-feed", type=float, default=3000, help="mm/min com a caneta no alto")
    parser.add_argument("--z-feed", type=float, default=600, help="mm/min subindo e descendo")
    args = parser.parse_args()

    reader = OrcaReader()
    try:
        with open(args.arquivo, encoding="utf-8", errors="replace") as source:
            lines = source.read().splitlines()
        strokes = reader.read(lines)
        output, width, height = build_output(strokes, args)
        temporary = args.arquivo + ".tmp"
        with open(temporary, "w", encoding="utf-8", newline="\n") as target:
            target.write("\n".join(output) + "\n")
        os.replace(temporary, args.arquivo)
    except (ConversionError, OSError) as error:
        print(f"ERRO: {error}", file=sys.stderr)
        return 1

    if reader.ignored_layers:
        print("AVISO: o modelo tem mais de uma camada; so a primeira foi desenhada")
    print(f"{len(strokes)} tracos, {width:.2f} x {height:.2f} mm: {args.arquivo}")
    return 0


if __name__ == "__main__":
    sys.exit(main())

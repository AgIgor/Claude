#!/usr/bin/env python3
"""Converte G-code de fresagem (FlatCAM, pcb2gcode) para rodar no Klipper.

Qualquer comando fora da lista conhecida interrompe a conversao: no Klipper,
um comando desconhecido e ignorado sem erro e a placa seria perdida.
"""
import argparse
import math
import re
import sys
from pathlib import Path

WORD = re.compile(r"([A-Z])\s*([+-]?(?:\d+\.?\d*|\.\d+))")
COMMENT = re.compile(r"\(.*?\)|;.*$")

IGNORED_G = {"17", "21", "40", "49", "54", "61", "64", "80", "90", "91.1", "94"}
IGNORED_M = {"2", "7", "8", "9", "30"}
REJECTED = {
    "G18": "plano de arco XZ nao suportado",
    "G19": "plano de arco YZ nao suportado",
    "G20": "o Klipper so aceita milimetros; gere o arquivo em mm",
    "G91": "coordenadas relativas nao suportadas; gere o arquivo em G90",
    "G90.1": "centro de arco absoluto nao suportado",
    "G92": "o arquivo nao pode alterar o zero da peca",
    "G10": "no Klipper o G10 e retracao de filamento",
    "G53": "coordenadas de maquina nao suportadas",
    "M4": "spindle reverso nao suportado",
}


class ConversionError(Exception):
    pass


def number(value):
    text = f"{value:.4f}".rstrip("0").rstrip(".")
    return "0" if text in ("", "-0") else text


def parse_words(line):
    """Separa a linha em palavras (letra, valor); erro se sobrar texto."""
    text = COMMENT.sub("", line.upper()).strip()
    if not text or text == "%":
        return []
    words = WORD.findall(text)
    leftover = WORD.sub("", text).strip()
    if leftover:
        raise ConversionError(f"texto nao reconhecido: {leftover!r}")
    return words


def normalize(code):
    """G00 -> 0, G01 -> 1, G91.1 -> 91.1"""
    whole, _, fraction = code.partition(".")
    whole = whole.lstrip("0") or "0"
    return f"{whole}.{fraction}" if fraction.strip("0") else whole


class Bounds:
    def __init__(self):
        self.low = {"X": math.inf, "Y": math.inf, "Z": math.inf}
        self.high = {"X": -math.inf, "Y": -math.inf, "Z": -math.inf}

    def add(self, axis, value):
        self.low[axis] = min(self.low[axis], value)
        self.high[axis] = max(self.high[axis], value)

    def header(self):
        if not math.isfinite(self.low["X"] + self.low["Y"] + self.low["Z"]):
            raise ConversionError("o arquivo precisa ter movimentos em X, Y e Z")
        return "CNC_JOB_START " + " ".join(
            f"{axis}MIN={number(self.low[axis])} {axis}MAX={number(self.high[axis])}"
            for axis in "XYZ")


class Converter:
    def __init__(self, rapid, rapid_z, max_feed, dwell_unit):
        self.rapid = rapid
        self.rapid_z = rapid_z
        self.max_feed = max_feed
        self.dwell_scale = 1000 if dwell_unit == "s" else 1
        self.pos = {"X": None, "Y": None, "Z": None}
        self.motion = None
        self.feed = None
        self.spindle = False
        self.tool = None
        self.cut_started = False
        self.bounds = Bounds()
        self.output = []
        self.warnings = []

    def convert(self, lines):
        for number_, line in enumerate(lines, 1):
            try:
                self.line(parse_words(line))
            except ConversionError as error:
                raise ConversionError(f"linha {number_}: {error}: {line.strip()}")
        if not self.output:
            raise ConversionError("nenhum movimento encontrado")
        return [
            "; gerado por pcb2klipper",
            self.bounds.header(),
            *self.output,
            "CNC_JOB_END",
        ]

    def line(self, words):
        words = [(letter, value) for letter, value in words
                 if letter not in ("N", "O")]
        args = {}
        codes = []
        for letter, value in words:
            if letter in "GM":
                codes.append((letter, normalize(value)))
            elif letter == "T":
                self.tool = int(float(value))
            elif letter != "S":
                args[letter] = float(value)

        if "F" in args:
            self.feed = args.pop("F")
            if self.feed <= 0 or self.feed > self.max_feed:
                raise ConversionError(f"avanco {self.feed:g} fora de 0..{self.max_feed:g}")

        move_pending = False
        for letter, code in codes:
            name = letter + code
            if name in REJECTED:
                raise ConversionError(REJECTED[name])
            if letter == "G":
                if code in ("0", "1", "2", "3"):
                    self.motion = code
                    move_pending = True
                elif code == "4":
                    self.dwell(args)
                    args = {}
                elif code == "28":
                    self.warnings.append("G28 removido: o home nao pode mudar o zero da peca")
                    args = {}
                elif code not in IGNORED_G:
                    raise ConversionError(f"{name} nao suportado")

        if any(axis in args for axis in "XYZIJR"):
            self.move(args)
        elif move_pending and args:
            raise ConversionError("parametros sem coordenadas")

        for letter, code in codes:
            if letter == "M":
                self.machine_code(code)

    def dwell(self, args):
        milliseconds = args.get("P", args.get("S", 0)) * self.dwell_scale
        self.output.append(f"G4 P{number(milliseconds)}")

    def machine_code(self, code):
        if code == "3":
            self.spindle = True
            self.output.append("M3")
        elif code == "5":
            self.spindle = False
            self.output.append("M5")
        elif code == "6":
            # a primeira fresa ja esta montada quando o trabalho comeca
            if self.cut_started:
                self.output.append(f"CNC_TOOL_CHANGE T={self.tool or 0}")
        elif code in ("0", "1"):
            self.output.append("PAUSE")
        elif code not in IGNORED_M:
            raise ConversionError(f"M{code} nao suportado")

    def move(self, args):
        if self.motion is None:
            raise ConversionError("movimento sem G0/G1/G2/G3 ativo")
        if self.motion == "0":
            self.rapid_move(args)
        elif self.motion == "1":
            self.cut_move(args)
        else:
            self.arc_move(args)

    def target(self, args):
        return {axis: args.get(axis, self.pos[axis]) for axis in "XYZ"}

    def rapid_move(self, args):
        target = self.target(args)
        moves_xy = "X" in args or "Y" in args
        in_material = self.pos["Z"] is not None and self.pos["Z"] < 0
        if target["Z"] is not None and target["Z"] < 0:
            raise ConversionError("G0 nao pode entrar no material")
        if moves_xy and in_material and "Z" not in args:
            raise ConversionError("G0 em XY com a fresa dentro do material")
        feed = self.rapid_z if "Z" in args else self.rapid
        self.emit("G0", args, feed)
        self.advance(args)

    def cut_move(self, args):
        self.require_cut(args)
        self.emit("G1", args, self.feed)
        self.advance(args)

    def arc_move(self, args):
        if "R" in args:
            raise ConversionError("arco com R nao suportado; gere com I e J")
        if "I" not in args and "J" not in args:
            raise ConversionError("arco sem I ou J")
        if self.pos["X"] is None or self.pos["Y"] is None:
            raise ConversionError("arco sem posicao XY inicial")
        self.require_cut(args)
        self.add_arc_bounds(args)
        self.emit("G" + self.motion, args, self.feed)
        self.advance(args)

    def require_cut(self, args):
        if self.feed is None:
            raise ConversionError("corte sem avanco F definido")
        z = args.get("Z", self.pos["Z"])
        if z is not None and z < 0:
            if not self.spindle:
                raise ConversionError("corte com o spindle desligado")
            self.cut_started = True

    def add_arc_bounds(self, args):
        x0, y0 = self.pos["X"], self.pos["Y"]
        x1, y1 = args.get("X", x0), args.get("Y", y0)
        cx, cy = x0 + args.get("I", 0), y0 + args.get("J", 0)
        radius = math.hypot(x0 - cx, y0 - cy)
        start = math.atan2(y0 - cy, x0 - cx)
        sweep = math.atan2(y1 - cy, x1 - cx) - start
        clockwise = self.motion == "2"
        if clockwise and sweep >= 0:
            sweep -= 2 * math.pi
        elif not clockwise and sweep <= 0:
            sweep += 2 * math.pi
        for step in range(65):
            angle = start + sweep * step / 64
            self.bounds.add("X", cx + radius * math.cos(angle))
            self.bounds.add("Y", cy + radius * math.sin(angle))

    def emit(self, command, args, feed):
        parts = [command]
        parts += [f"{axis}{number(args[axis])}" for axis in "XYZIJ" if axis in args]
        parts.append(f"F{number(feed)}")
        self.output.append(" ".join(parts))

    def advance(self, args):
        for axis in "XYZ":
            if axis in args:
                self.pos[axis] = args[axis]
                self.bounds.add(axis, args[axis])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("entrada", type=Path, help="arquivo do FlatCAM ou pcb2gcode")
    parser.add_argument("-o", "--saida", type=Path, help="padrao: <entrada>_klipper.gcode")
    parser.add_argument("--rapid", type=float, default=1500, help="mm/min em G0 XY")
    parser.add_argument("--rapid-z", type=float, default=300, help="mm/min em G0 com Z")
    parser.add_argument("--max-feed", type=float, default=1000, help="maior F aceito em mm/min")
    parser.add_argument("--dwell", choices=("s", "ms"), default="s",
                        help="unidade do P no G4 de entrada (FlatCAM e GRBL usam segundos)")
    args = parser.parse_args()

    saida = args.saida or args.entrada.with_name(args.entrada.stem + "_klipper.gcode")
    converter = Converter(args.rapid, args.rapid_z, args.max_feed, args.dwell)
    try:
        lines = args.entrada.read_text(encoding="utf-8", errors="replace").splitlines()
        result = converter.convert(lines)
    except (ConversionError, OSError) as error:
        print(f"ERRO: {error}", file=sys.stderr)
        return 1

    saida.write_text("\n".join(result) + "\n", encoding="utf-8", newline="\n")
    for warning in dict.fromkeys(converter.warnings):
        print(f"AVISO: {warning}")
    print(saida)
    print(result[1])
    return 0


if __name__ == "__main__":
    sys.exit(main())

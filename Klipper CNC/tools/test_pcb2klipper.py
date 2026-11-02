import unittest

from pcb2klipper import ConversionError, Converter


def convert(text, dwell="s"):
    return Converter(1500, 300, 1000, dwell).convert(text.strip().splitlines())


PREFIX = """
G21
G90
G94
T1
M6
G00 Z2.0
G00 X0 Y0
M3 S10000
G04 P1.0
"""


class ConvertTest(unittest.TestCase):
    def test_flatcam_style_job(self):
        out = convert(PREFIX + """
(comentario solto)
G01 Z-0.1 F60 (mergulho)
G01 X10.0 Y0.0 F120
X10 Y5
G02 X15 Y10 I5 J0
G00 Z2.0
M05
M30
""")
        self.assertEqual(out[1], "CNC_JOB_START XMIN=0 XMAX=15 YMIN=0 YMAX=10 ZMIN=-0.1 ZMAX=2")
        self.assertEqual(out[2:], [
            "G0 Z2 F300",
            "G0 X0 Y0 F1500",
            "M3",
            "G4 P1000",
            "G1 Z-0.1 F60",
            "G1 X10 Y0 F120",
            "G1 X10 Y5 F120",
            "G2 X15 Y10 I5 J0 F120",
            "G0 Z2 F300",
            "M5",
            "CNC_JOB_END",
        ])

    def test_compact_words_and_line_numbers(self):
        out = convert("N1 G0Z2\nN2 G0X0Y0\nN3 M3\nN4 G1Z-0.1F60\nN5 G0Z2")
        self.assertIn("G1 Z-0.1 F60", out)

    def test_arc_bounds_cross_the_quadrant(self):
        out = convert("G0 Z1\nG0 X10 Y0\nM3\nG1 Z-0.1 F60\nG3 X-10 Y0 I-10 J0")
        self.assertIn("YMAX=10", out[1])

    def test_later_tool_change_pauses_but_first_does_not(self):
        out = convert(PREFIX + "G1 Z-0.1 F60\nG0 Z2\nM5\nT2\nM6\nM3\nG1 Z-0.1 F60\nG0 Z2")
        self.assertEqual([l for l in out if "TOOL" in l], ["CNC_TOOL_CHANGE T=2"])

    def test_dwell_in_milliseconds(self):
        self.assertIn("G4 P500", convert("G4 P500\nG0 X0 Y0 Z1", dwell="ms"))

    def test_g28_is_removed_with_warning(self):
        converter = Converter(1500, 300, 1000, "s")
        out = converter.convert(["G28", "G0 X1 Y1 Z2"])
        self.assertFalse(any("G28" in line for line in out))
        self.assertTrue(converter.warnings)

    def test_rejections(self):
        cases = {
            "inches": "G20\nG0 X1 Y1 Z1",
            "relative": "G91\nG0 X1 Y1 Z1",
            "reverse spindle": "M4\nG0 X1 Y1 Z1",
            "unknown": "G0 X1 Y1 Z1\nM800",
            "canned drill": "G81 X1 Y1 Z-1",
            "rapid into material": "G0 Z-0.1",
            "rapid inside material": "M3\nG0 Z2\nG1 Z-0.1 F60\nG0 X5",
            "spindle off": "G0 Z2\nG1 Z-0.1 F60",
            "missing feed": "M3\nG1 Z-0.1",
            "excessive feed": "M3\nG1 Z-0.1 F5000",
            "radius arc": "G0 X0 Y0 Z1\nM3\nG1 Z-0.1 F60\nG2 X1 Y1 R1",
            "garbage": "G0 X1 abc",
            "changes work zero": "G92 X0",
            "filament retract": "G10 L2 P1",
            "empty": "(nada)",
            "no z": "G0 X1 Y1",
        }
        for name, text in cases.items():
            with self.subTest(name):
                with self.assertRaises(ConversionError):
                    convert(text)


if __name__ == "__main__":
    unittest.main()

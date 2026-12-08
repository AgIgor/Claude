import argparse
import unittest

from orca_plotter_postprocessor import (ConversionError, OrcaReader, build_output, order_strokes,
                                        travel_length)

SETTINGS = argparse.Namespace(pen_up=1.0, pen_down=0.0, draw_feed=1200,
                              travel_feed=3000, z_feed=600)


def convert(text):
    lines = text.strip().splitlines()
    return build_output(OrcaReader().read(lines), SETTINGS)[0]


class ConvertTest(unittest.TestCase):
    def test_travel_lifts_the_pen_without_z_hop(self):
        out = convert("""
M83
G1 Z.2 F600
G1 X100 Y100 F9000
;TYPE:Outer wall
G1 X110 Y100 E1 F1200
G1 X120 Y110 F9000
G1 X130 Y110 E1 F1200
""")
        self.assertEqual(out[1:], [
            "CNC_JOB_START XMIN=0 XMAX=30 YMIN=0 YMAX=10 ZMIN=0 ZMAX=1 MESH=0",
            "G0 Z1 F600",
            "G0 X0 Y0 F3000",
            "G1 Z0 F600",
            "G1 X10 Y0 F1200",
            "G0 Z1 F600",
            "G0 X20 Y10 F3000",
            "G1 Z0 F600",
            "G1 X30 Y10 F1200",
            "G0 Z1 F600",
            "CNC_JOB_END",
        ])

    def test_retraction_wipe_is_not_drawn(self):
        out = convert("M83\nG1 Z.2\nG1 X0 Y0\nG1 X5 E1\nG1 X3 E-.5\nG1 X5 Y5 E1")
        self.assertIn("G0 X3 Y0 F3000", out)

    def test_only_first_layer_is_drawn(self):
        reader = OrcaReader()
        strokes = reader.read("M83\nG1 Z.2\nG1 X0 Y0\nG1 X5 E1\nG1 Z.4\nG1 X0 E1".splitlines())
        self.assertEqual(len(strokes), 1)
        self.assertTrue(reader.ignored_layers)

    def test_z_hop_does_not_change_the_layer(self):
        out = convert("M83\nG1 Z.2\nG1 X0 Y0\nG1 X5 E1\nG1 Z.6\nG1 X9 F9000\nG1 Z.2\nG1 X12 E1")
        self.assertIn("G1 X12 Y0 F1200", out)

    def test_skirt_and_brim_are_skipped(self):
        out = convert("""
M83
G1 Z.2
G1 X0 Y0
;TYPE:Skirt
G1 X50 E1
;TYPE:Brim
G1 X60 E1
;TYPE:Inner wall
G1 X70 E1
""")
        self.assertEqual(out[1].split()[2], "XMAX=10")

    def test_absolute_extrusion(self):
        out = convert("M82\nG92 E0\nG1 Z.2\nG1 X0 Y0\nG1 X5 E1\nG1 X9 E.5\nG1 X12 E1.5")
        self.assertIn("G0 X9 Y0 F3000", out)

    def test_arc_bounds_cross_the_quadrant(self):
        out = convert("M83\nG1 Z.2\nG1 X10 Y0\nG3 X-10 Y0 I-10 J0 E1")
        self.assertIn("YMAX=10", out[1])

    def test_ordering_reverses_and_rotates_to_cut_travel(self):
        strokes = [
            [("L", 0, 0), ("L", 1, 0)],
            [("L", 50, 0), ("L", 2, 0)],                       # melhor invertido
            [("L", 60, 10), ("L", 60, 20), ("L", 51, 20), ("L", 51, 10), ("L", 60, 10)],
        ]
        ordered = order_strokes(strokes, (0, 0))
        self.assertEqual(ordered[1][0][1:], (2, 0))
        self.assertEqual(ordered[2][0][1:], (51, 10))           # contorno comeca no vertice mais perto
        self.assertEqual(ordered[2][0], ordered[2][-1])         # e continua fechado
        self.assertLess(travel_length(ordered, (0, 0)), travel_length(strokes, (0, 0)))

    def test_arc_strokes_keep_their_direction(self):
        strokes = [[("L", 10, 0), ("G3", -10, 0, -10, 0)], [("L", -9, 0), ("L", -20, 0)]]
        ordered = order_strokes(strokes, (-20, 0))
        arc = next(s for s in ordered if s[-1][0] == "G3")
        self.assertEqual(arc[0][1:], (10, 0))

    def test_rejections(self):
        for name, text in {
            "nothing drawn": "M83\nG1 X5 Y5 F900",
            "already converted": "; pcb plot\nG1 X1",
            "relative xy": "G91\nG1 X5 Y5",
            "radius arc": "M83\nG1 Z.2\nG1 X0 Y0\nG2 X5 Y5 R5 E1",
        }.items():
            with self.subTest(name):
                with self.assertRaises(ConversionError):
                    convert(text)


if __name__ == "__main__":
    unittest.main()

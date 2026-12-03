from pathlib import Path
import sys
import tempfile
import unittest
import ezdxf
from ezdxf import units

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "engine"))
from dxf_reader import read_dxf


class DxfTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.file = Path(self.temp.name) / "drawing.dxf"

    def tearDown(self): self.temp.cleanup()

    def document(self):
        doc = ezdxf.new("R2010"); doc.units = units.MM
        return doc

    def test_primitives_closed_curves_and_splines(self):
        doc = self.document(); m = doc.modelspace()
        m.add_line((0, 0), (1, 1)); m.add_circle((5, 5), 2); m.add_arc((0, 0), 3, 0, 90)
        m.add_ellipse((10, 0), major_axis=(2, 0), ratio=0.5)
        m.add_spline([(0, 0), (1, 2), (3, 1), (4, 0)])
        m.add_lwpolyline([(0, 0), (2, 0), (2, 2)], close=True); doc.saveas(self.file)
        result = read_dxf(self.file)
        self.assertEqual(len(result["paths"]), 6)
        self.assertEqual(sum(p["closed"] for p in result["paths"]), 3)
        self.assertFalse(result["warnings"])
        for path in result["paths"]:
            if path["closed"]: self.assertEqual(path["points"][0], path["points"][-1])

    def test_units_auto_and_override(self):
        doc = self.document(); doc.units = units.IN
        doc.modelspace().add_line((0, 0), (1, 0)); doc.saveas(self.file)
        self.assertAlmostEqual(read_dxf(self.file)["paths"][0]["points"][-1][0], 25.4)
        self.assertEqual(read_dxf(self.file, unit="mm")["paths"][0]["points"][-1][0], 1)
        doc.units = 0; doc.saveas(self.file)
        self.assertTrue(read_dxf(self.file)["warnings"])

    def test_nested_insert_rotation_scale_and_layer(self):
        doc = self.document(); doc.layers.new("stitches")
        inner = doc.blocks.new("inner"); inner.add_line((0, 0), (1, 0))
        outer = doc.blocks.new("outer"); outer.add_blockref("inner", (1, 0))
        doc.modelspace().add_blockref("outer", (10, 20), dxfattribs={"layer": "stitches", "xscale": 2, "yscale": 2, "rotation": 90})
        doc.saveas(self.file); path = read_dxf(self.file)["paths"][0]
        self.assertEqual(path["layer"], "stitches")
        for actual, expected in zip(path["points"], [(10, 22), (10, 24)]):
            self.assertAlmostEqual(actual[0], expected[0]); self.assertAlmostEqual(actual[1], expected[1])

    def test_bulge_is_a_curve_not_a_straight_chord(self):
        doc = self.document(); doc.modelspace().add_lwpolyline([(0, 0, 1), (2, 0, 0)], format="xyb"); doc.saveas(self.file)
        path = read_dxf(self.file)["paths"][0]
        self.assertGreater(len(path["points"]), 5)
        self.assertGreater(max(abs(p[1]) for p in path["points"]), 0.9)

    def test_binary_dxf(self):
        doc = self.document(); doc.modelspace().add_line((0, 0), (3, 4)); doc.saveas(self.file, fmt="bin")
        self.assertEqual(read_dxf(self.file)["paths"][0]["points"][-1], [3, 4])

    def test_hidden_text_and_3d_are_reported(self):
        doc = self.document(); m = doc.modelspace()
        doc.layers.new("hidden"); doc.layers.get("hidden").off()
        m.add_line((0, 0), (1, 0)); m.add_line((20, 0), (30, 0), dxfattribs={"layer": "hidden"})
        m.add_text("test"); m.add_polyline3d([(0, 0, 0), (2, 0, 5)]); doc.saveas(self.file)
        result = read_dxf(self.file)
        self.assertEqual(len(result["paths"]), 1)
        self.assertIn("TEXT", " ".join(result["warnings"])); self.assertIn("3D", " ".join(result["warnings"]))

    def test_unsupported_only_is_an_error(self):
        doc = self.document(); doc.modelspace().add_text("text only"); doc.saveas(self.file)
        with self.assertRaisesRegex(ValueError, "контуров"): read_dxf(self.file)

    def test_tolerance_is_applied_in_mm(self):
        doc = self.document(); doc.units = units.M
        doc.modelspace().add_circle((0, 0), 0.01); doc.saveas(self.file)
        points = read_dxf(self.file, tolerance=0.005)["paths"][0]["points"]
        self.assertGreater(len(points), 40)
        self.assertAlmostEqual(max(p[0] for p in points), 10, places=5)


if __name__ == "__main__": unittest.main()

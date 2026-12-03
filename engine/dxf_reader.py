"""Read DXF modelspace into planar millimetre contours, without executing code."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path
import sys

import ezdxf
from ezdxf import units
from ezdxf.colors import aci2rgb
from ezdxf.math import Matrix44
from ezdxf.path import make_path

SUPPORTED = {"LINE", "LWPOLYLINE", "POLYLINE", "ARC", "CIRCLE", "ELLIPSE", "SPLINE"}
UNIT_CHOICES = {"mm": units.MM, "cm": units.CM, "in": units.IN, "m": units.M}


def read_dxf(filename, unit="auto", tolerance=0.01):
    filename = Path(filename)
    if filename.stat().st_size > 64 * 1024 * 1024:
        raise ValueError("DXF больше 64 МБ; разделите чертёж на части")
    if not math.isfinite(tolerance) or not 0.000001 <= tolerance <= 1:
        raise ValueError("Недопустимая точность DXF")
    doc = ezdxf.readfile(filename)
    warnings = []
    source_units = int(doc.units)
    chosen = source_units if unit == "auto" else UNIT_CHOICES[unit]
    if chosen == 0:
        chosen = units.MM
        warnings.append("В DXF не заданы единицы: принято 1 единица = 1 мм. При необходимости измените единицы импорта.")
    try:
        factor = units.conversion_factor(chosen, units.MM)
    except (ValueError, TypeError):
        raise ValueError("Неизвестные единицы DXF; выберите мм, см, дюймы или метры")
    skipped = Counter()
    paths = []
    point_count = 0

    def layer_visible(name):
        if name not in doc.layers:
            return True
        layer = doc.layers.get(name)
        return not layer.is_off() and not layer.is_frozen()

    def entity_rgb(entity, layer, adaptive=False):
        true_color = entity.dxf.get("true_color")
        if true_color is not None:
            return int(true_color)
        aci = int(entity.dxf.get("color", 256))
        if aci == 256 and layer in doc.layers:
            aci = abs(int(doc.layers.get(layer).dxf.color))
        if not 1 <= aci <= 255:
            return None
        if adaptive and aci == 7:
            return 0x202020
        r, g, b = aci2rgb(aci)
        return (r << 16) | (g << 8) | b

    # Associative HATCH supplies colour only; its linked supported boundary
    # entities supply geometry. Unlinked hatches remain explicitly unsupported.
    fill_colors = {}
    handled_hatches = set()
    for hatch in doc.modelspace().query("HATCH"):
        layer = hatch.dxf.get("layer", "0")
        if not layer_visible(layer) or hatch.dxf.get("invisible", 0):
            continue
        color = entity_rgb(hatch, layer)
        references = [handle for boundary in hatch.paths for handle in boundary.source_boundary_objects]
        if color is not None and references:
            handled_hatches.add(hatch.dxf.handle)
            for handle in references:
                fill_colors[handle] = color

    def expand(entity, inherited="0", depth=0):
        if depth > 32:
            raise ValueError("Слишком глубокая или циклическая вложенность блоков DXF")
        name = entity.dxf.get("layer", "0")
        layer = inherited if name == "0" else name
        if not layer_visible(layer) or entity.dxf.get("invisible", 0):
            skipped["скрытые объекты"] += 1
            return
        kind = entity.dxftype()
        if kind == "HATCH" and entity.dxf.handle in handled_hatches:
            return
        if kind == "INSERT":
            block = doc.blocks.get(entity.dxf.name)
            if block is None or block.block.dxf.flags & 4:
                skipped["внешние ссылки XREF"] += 1
                return
            # XCLIP would change the visible contour: never import unclipped
            # geometry silently when a spatial filter is attached.
            if entity.has_extension_dict and "ACAD_FILTER" in entity.get_extension_dict():
                skipped["блоки с XCLIP"] += 1
                return
            inserts = entity.multi_insert() if entity.mcount > 1 else [entity]
            for insert in inserts:
                for child in insert.virtual_entities(skipped_entity_callback=lambda e, reason: skipped.update([e.dxftype()])):
                    yield from expand(child, layer, depth + 1)
        elif kind in SUPPORTED:
            yield entity, layer
        else:
            skipped[kind] += 1

    for original in doc.modelspace():
        for entity, layer in expand(original):
            try:
                path = make_path(entity).transform(Matrix44.scale(factor))
                for part in path.sub_paths():
                    vertices = []
                    z_min, z_max = math.inf, -math.inf
                    for vertex in part.flattening(distance=tolerance, segments=8):
                        if not all(math.isfinite(v) for v in vertex):
                            raise ValueError("DXF содержит нечисловые координаты")
                        z_min, z_max = min(z_min, vertex.z), max(z_max, vertex.z)
                        if max(abs(vertex.x), abs(vertex.y)) > 1e12:
                            raise ValueError("Координаты DXF слишком велики")
                        point = [vertex.x, vertex.y]
                        if not vertices or math.dist(point, vertices[-1]) > 1e-9:
                            vertices.append(point)
                            point_count += 1
                        if point_count > 500_000:
                            raise ValueError("DXF слишком сложный: больше 500 000 точек аппроксимации")
                    if z_max - z_min > 0.0001:
                        skipped["неплоская 3D-геометрия"] += 1
                        continue
                    if len(vertices) >= 2:
                        closed = part.is_closed or math.dist(vertices[0], vertices[-1]) < 1e-7
                        if closed and math.dist(vertices[0], vertices[-1]) > 1e-9:
                            vertices.append(vertices[0])
                        paths.append({"points": vertices, "closed": closed, "layer": layer,
                                      "fillRgb": fill_colors.get(entity.dxf.get("handle")),
                                      "outlineRgb": entity_rgb(entity, layer, adaptive=True)})
                        if len(paths) > 20_000:
                            raise ValueError("DXF содержит больше 20 000 контуров; разделите рисунок")
            except (TypeError, ezdxf.DXFError) as exc:
                skipped[entity.dxftype()] += 1
                warnings.append(f"Не удалось прочитать {entity.dxftype()}: {exc}")
    if skipped:
        warnings.append("Пропущены: " + ", ".join(f"{name}: {count}" for name, count in sorted(skipped.items())))
    if not paths:
        raise ValueError("В DXF нет поддерживаемых плоских контуров. Нужны линии, полилинии, дуги, окружности, эллипсы или сплайны. " + " ".join(warnings))
    return {"paths": paths, "warnings": warnings[:50], "unitFactor": factor,
            "unitsName": units.unit_name(chosen), "sourceUnits": source_units, "tolerance": tolerance}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("file")
    parser.add_argument("--units", choices=["auto", "mm", "cm", "in", "m"], default="auto")
    parser.add_argument("--tolerance", type=float, default=0.01)
    args = parser.parse_args()
    try:
        result = read_dxf(args.file, args.units, args.tolerance)
        print(json.dumps(result, ensure_ascii=False, allow_nan=False))
    except Exception as exc:
        print(json.dumps({"error": str(exc)}, ensure_ascii=False))
        sys.exit(1)


if __name__ == "__main__":
    main()

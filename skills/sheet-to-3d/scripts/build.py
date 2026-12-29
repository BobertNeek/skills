# /// script
# requires-python = ">=3.13,<3.14"
# dependencies = [
#     "numpy==2.4.2",
#     "scipy==1.17.1",
#     "scikit-image==0.26.0",
#     "pillow==13.0.0",
#     "fast-simplification==0.2.0",
#     "trimesh==5.2.6",
#     "xatlas==0.0.11",
# ]
# ///
"""Offline turnaround sheet -> UV-textured glTF. Coordinates: +Y up, +Z front."""

import argparse
import io
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time

import fast_simplification
import numpy as np
from PIL import Image
from scipy import ndimage as nd
from skimage.measure import marching_cubes
import trimesh
import xatlas


def read_view(path):
    im = np.asarray(Image.open(path).convert("RGBA"))
    h, w = im.shape[:2]
    if min(h, w) < 96:
        raise ValueError("View too small. Use at least 96 pixels per view.")
    rgb = im[:, :, :3]
    a = im[:, :, 3]
    edges = np.r_[rgb[0], rgb[-1], rgb[:, 0], rgb[:, -1]].astype("f")
    if (a < 50).mean() > 0.03:
        mask = a > 130
    else:
        bg = np.median(edges, axis=0)
        if np.percentile(abs(edges - bg), 92) > 18:
            raise ValueError(
                "Need transparency or a single flat background, no grid or scenery."
            )
        mask = np.max(abs(rgb.astype("f") - bg), axis=2) > 29
    labels, n = nd.label(mask)
    sizes = np.bincount(labels.ravel())
    if n == 0 or sizes[1:].max() < h * w * 0.025:
        raise ValueError("Empty or undersized view. Check the four quadrants.")
    keep = sizes > max(12, sizes[1:].max() * 0.002)
    keep[0] = False
    mask = keep[labels]
    y, x = np.where(mask)
    if min(x.min(), y.min(), w - 1 - x.max(), h - 1 - y.max()) < 1:
        raise ValueError("A view crosses a cell edge. Request larger clear gutters.")
    box = np.s_[y.min() : y.max() + 1, x.min() : x.max() + 1]
    mask, rgb = mask[box], rgb[box]
    outside = nd.distance_transform_edt(
        ~mask, return_distances=False, return_indices=True
    )
    return mask, rgb[tuple(outside)]


def decode(paths):
    if len(paths) == 4:
        return [read_view(p) for p in paths]
    if len(paths) != 1:
        raise ValueError(
            "Supply a sheet or four files in front, left-facing side, back, top order."
        )
    with Image.open(paths[0]) as sheet:
        w, h = sheet.size
        result = []
        for y in (0, h // 2):
            for x in (0, w // 2):
                buf = io.BytesIO()
                sheet.crop((x, y, x + w // 2, y + h // 2)).save(buf, format="PNG")
                result.append(read_view(buf))
        return result


def sample(mask, w, h):
    return np.asarray(
        Image.fromarray(mask.astype("f")).resize((w, h), Image.Resampling.BILINEAR)
    )


def run_metric(mask):
    # Distance from the center of each contiguous horizontal span. Preserve holes.
    i = np.arange(mask.shape[1])[None, :]
    lo = np.maximum.accumulate(np.where(mask, -1, i), axis=1) + 1
    hi = (
        np.minimum.accumulate(np.where(mask, mask.shape[1], i)[:, ::-1], axis=1)[
            :, ::-1
        ]
        - 1
    )
    return np.where(
        mask, np.abs(2 * i - hi - lo) / np.maximum(1, hi - lo + 1), 2.0
    ).astype("f")


def reconstruct(views, args, report):
    front, side, back, top = [v[0] for v in views]

    def ar(m):
        return m.shape[1] / m.shape[0]

    width = 0.8 * ar(front) + 0.2 * ar(back)
    depth = ar(side)
    aspect = width / (depth * ar(top))
    if not 0.5 < aspect < 2:
        raise ValueError("Overhead aspect disagrees with profile. Check orientation.")
    unit = args.grid / max(width, 1.0, depth)
    size = np.rint(np.array([width, 1.0, depth]) * unit).astype(int)
    x, y, z = size
    if min(size) < 9:
        raise ValueError("Object too thin for this grid.")
    f = sample(front, x, y)[::-1]
    b = sample(back, x, y)[::-1, ::-1]
    s = sample(side, z, y)[::-1, ::-1]
    t = sample(top, x, z).T
    overlap = np.minimum(f, b).sum() / np.maximum(f, b).sum()
    report.update(front_back_iou=round(float(overlap), 3), top_ratio=round(aspect, 3))
    if overlap < 0.56:
        raise ValueError("Front and rear disagree. Check pose and view order.")
    if overlap < 0.84 or not 0.8 < aspect < 1.25:
        report["warnings"].append("Views disagree on proportions. Inspect the preview.")
    mode = args.shape
    if mode == "auto":
        mode = "hard" if min(front.mean(), side.mean(), top.mean()) > 0.84 else "round"
    report["shape"] = mode
    p = 2.22 if mode == "round" else 16
    fm = run_metric((0.75 * f + 0.25 * b) > 0.48)
    sm = run_metric(s > 0.47)
    field = ((fm.T[:, :, None] ** p + sm[None, :, :] ** p) < 1) & (t[:, None, :] > 0.43)
    labels, count = nd.label(field)
    if not count:
        raise ValueError("Views do not intersect.")
    counts = np.bincount(labels.ravel())[1:]
    lost = 1 - counts.max() / counts.sum()
    if lost > 0.01:
        report["warnings"].append(f"Discarded {lost:.1%} disconnected volume.")
    if lost > 0.25:
        raise ValueError(
            "Major disconnected parts. Generate connected views or build parts separately."
        )
    field = nd.gaussian_filter(
        np.pad((labels == 1 + counts.argmax()).astype("f"), 4),
        1.52 if mode == "round" else 0.81,
    )
    verts, faces, _, _ = marching_cubes(field, 0.46, allow_degenerate=False)
    verts = (verts - 4) / unit
    original = trimesh.Trimesh(verts, faces, process=True)
    if original.volume < 0:
        original.invert()
    for target in (args.faces, args.faces * 2, len(original.faces)):
        if target < len(original.faces):
            v, f = fast_simplification.simplify(
                original.vertices.copy(), original.faces.copy(), target_count=target
            )
            mesh = trimesh.Trimesh(v, f, process=True)
        else:
            mesh = original
        if mesh.is_volume and mesh.body_count == 1:
            break
    else:
        raise ValueError("Surface check failed. Try another grid size.")
    if len(mesh.faces) > args.faces + 2:
        report["warnings"].append("Retained more faces to keep a closed mesh.")
    # Align samples to actual extremities after rounding.
    points = (mesh.vertices - mesh.bounds[0]) / mesh.extents
    mesh.apply_translation(-mesh.bounds[0] - mesh.extents * [0.5, 0, 0.5])
    mesh.apply_scale(args.height / mesh.extents[1])
    return mesh, points


def project(views, points, normals):
    x, y, z = points.T
    nx, ny, nz = normals.T
    # Broad front and back coverage. Downward surfaces inherit nearby flank colors.
    weights = (
        np.stack(
            [
                np.maximum(nz, 0) * 1.34,
                abs(nx),
                np.maximum(-nz, 0) * 1.18,
                np.maximum(ny, 0) * 0.85,
            ],
            axis=1,
        )
        ** 6
    )
    weights[:, 1] += np.maximum(-ny, 0) ** 8 * 0.012
    # Avoid double-printing eyes from the side profile at the front of rounded heads.
    front_zone = np.clip((z - 0.64) * 7, 0, 1)
    weights[:, 1] *= 1 - 0.999 * front_zone
    weights[:, 0] += front_zone * 0.48
    coords = ((x, 1 - y), (1 - z, 1 - y), (1 - x, 1 - y), (x, z))
    color = np.zeros((len(x), 3), dtype="f")
    for i, ((u, v), (mask, rgb)) in enumerate(zip(coords, views)):
        rows = np.clip(v * (len(rgb) - 1), 0, len(rgb) - 1)
        cols = np.clip(u * (rgb.shape[1] - 1), 0, rgb.shape[1] - 1)
        iy, ix = np.rint(rows).astype(int), np.rint(cols).astype(int)
        weights[:, i] *= np.where(mask[iy, ix], 1.0, 0.02)
        for k in range(3):
            color[:, k] += weights[:, i] * nd.map_coordinates(
                rgb[:, :, k], [rows, cols], order=1, mode="nearest"
            )
    return np.clip(
        color / np.maximum(weights.sum(axis=1, keepdims=True), 1e-12), 0, 255
    ).astype("uint8")


def raster(uv, faces, res):
    # Generate covered texels in bounded batches of triangle bounding boxes.
    tri = uv[faces] * res - 0.5
    low = np.maximum(0, np.floor(tri.min(axis=1)).astype(int))
    span = np.minimum(res, np.ceil(tri.max(axis=1)).astype(int) + 1) - low
    areas = span.prod(axis=1)
    start = 0
    while start < len(areas):
        end = start + max(1, np.searchsorted(areas[start:].cumsum(), 350000))
        counts = areas[start:end]
        idx = np.repeat(np.arange(start, start + len(counts)), counts)
        offset = np.arange(len(idx)) - np.repeat(counts.cumsum() - counts, counts)
        x = low[idx, 0] + offset % span[idx, 0]
        y = low[idx, 1] + offset // span[idx, 0]
        a, b, c = np.moveaxis(tri[idx], 1, 0)
        dx, dy = x - a[:, 0], y - a[:, 1]
        bx, by = (b - a).T
        cx, cy = (c - a).T
        d = bx * cy - by * cx
        with np.errstate(divide="ignore", invalid="ignore"):
            v = (dx * cy - dy * cx) / d
            w = (dy * bx - dx * by) / d
        keep = (v >= 0) & (w >= 0) & (v + w <= 1)
        yield (
            y[keep],
            x[keep],
            faces[idx[keep]],
            np.stack([1 - v - w, v, w], axis=1)[keep],
        )
        start = end


def textured(mesh, points, views, res):
    atlas = xatlas.Atlas()
    atlas.add_mesh(mesh.vertices.astype("f"), mesh.faces.astype("uint32"))
    opt = xatlas.PackOptions()
    opt.resolution = res
    opt.padding = max(4, res // 160)
    atlas.generate(pack_options=opt)
    remap, faces, uv = atlas[0]
    if atlas.atlas_count != 1 or len(faces) != len(mesh.faces):
        raise ValueError("UV chart packing failed.")
    rgb = np.zeros((res, res, 3), np.uint8)
    empty = np.ones((res, res), bool)
    vn = mesh.vertex_normals
    for y, x, tri, weights in raster(uv, faces, res):
        ids = remap[tri]
        pos = np.einsum("ij,ijk->ik", weights, points[ids])
        nor = np.einsum("ij,ijk->ik", weights, vn[ids])
        rgb[y, x] = project(views, pos, nor)
        empty[y, x] = False
    if empty.all():
        raise ValueError("Empty UV bake.")
    rgb = rgb[
        tuple(
            nd.distance_transform_edt(
                empty, return_distances=False, return_indices=True
            )
        )
    ]
    mat = trimesh.visual.material.PBRMaterial(
        baseColorTexture=Image.fromarray(rgb), metallicFactor=0.0, roughnessFactor=0.72
    )
    vis = trimesh.visual.TextureVisuals(uv=uv * [1, -1] + [0, 1], material=mat)
    return trimesh.Trimesh(
        mesh.vertices[remap], faces, vertex_normals=vn[remap], visual=vis, process=False
    )


def blender_export(out):
    exe = os.getenv("BLENDER_EXE") or shutil.which("blender")
    if not exe and sys.platform == "win32":
        for key, subdir in (("LOCALAPPDATA", "Programs"), ("ProgramFiles", "")):
            if os.environ.get(key):
                folder = Path(os.environ[key]) / subdir
                exe = next(iter(sorted(folder.glob("Blender*/*/blender.exe"), reverse=True)), None)
                if exe:
                    break
    if not exe and sys.platform == "darwin":
        app = Path("/Applications/Blender.app/Contents/MacOS/Blender")
        if app.is_file():
            exe = app
    if not exe:
        raise ValueError("GLB complete. Set BLENDER_EXE for optional Blender export.")
    run = subprocess.run(
        [
            str(exe),
            "-b",
            "--factory-startup",
            "--disable-autoexec",
            "--offline-mode",
            "--python-exit-code",
            "1",
            "--python",
            str(Path(__file__).with_name("studio.py")),
            "--",
            str(out),
        ],
        capture_output=True,
        timeout=180,
    )
    if (
        run.returncode
        or not out.with_suffix(".blend").exists()
        or not out.with_suffix(".jpg").exists()
    ):
        out.with_suffix(".log").write_bytes(run.stdout + run.stderr)
        raise ValueError(
            "GLB complete. Check Blender log at " + str(out.with_suffix(".log"))
        )


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("inputs", type=Path, nargs="+")
    parser.add_argument("-o", "--out", type=Path, required=True)
    parser.add_argument("--shape", choices=["round", "hard", "auto"], default="auto")
    parser.add_argument(
        "--grid", type=int, default=128, choices=range(48, 257), metavar="48..256"
    )
    parser.add_argument("--faces", type=int, default=12000)
    parser.add_argument("--height", type=float, default=1.0)
    parser.add_argument(
        "--texture", type=int, choices=[512, 1024, 2048, 4096], default=1024
    )
    parser.add_argument("--blend", action="store_true")
    args = parser.parse_args()
    out = args.out.expanduser().absolute()
    if out.suffix.lower() != ".glb" or not 0 < args.height < 1e5 or args.faces < 100:
        parser.error(
            "Use a .glb path, positive height in meters and at least 100 triangles."
        )
    for ext in (
        [".glb", ".json", ".blend", ".jpg", ".log"] if args.blend else [".glb", ".json"]
    ):
        if os.path.lexists(out.with_suffix(ext)):
            raise ValueError(
                "Choose a new output name. Existing: " + str(out.with_suffix(ext))
            )
    start = time.perf_counter()
    report = dict(warnings=[])
    views = decode(args.inputs)
    mesh, points = reconstruct(views, args, report)
    obj = textured(mesh, points, views, args.texture)
    binary = obj.export(file_type="glb", include_normals=True)
    check = trimesh.load(
        io.BytesIO(binary), file_type="glb", force="mesh", process=False
    )
    if (
        check.visual.material.baseColorTexture is None
        or not np.isfinite(check.visual.uv).all()
    ):
        raise ValueError("Missing embedded texture or invalid UV.")
    check.merge_vertices(merge_tex=True, merge_norm=True)
    if not check.is_volume or len(check.faces) != len(mesh.faces):
        raise ValueError("GLB round trip failed.")
    out.parent.mkdir(parents=True, exist_ok=True)
    with out.open("xb") as f:
        f.write(binary)
    report.update(
        glb=str(out),
        triangles=len(check.faces),
        closed=True,
        texture=args.texture,
        conversion_sec=round(time.perf_counter() - start, 2),
    )
    if args.blend:
        blender_export(out)
        report.update(
            blend=str(out.with_suffix(".blend")), preview=str(out.with_suffix(".jpg"))
        )
    with out.with_suffix(".json").open("x", encoding="utf8") as f:
        json.dump(report, f, indent=2)
    print(json.dumps(report))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, subprocess.TimeoutExpired) as e:
        sys.exit(str(e))

---
name: sheet-to-3d
description: Turn a prompt or orthographic images into a textured GLB or Blender asset using local reconstruction and the active provider's built-in image tool.
---

Reuse supplied sheets. Otherwise use the active provider's built-in image tool, such as GPT Image or Gemini Nano Banana. Prefer the latest precise model if selectable. Never assume a version, switch providers silently or use a separately billed API. If generation is unavailable, accept a sheet.

Generate once with this layout.

> Square transparent PNG or flat contrasting solid background (JPEG works). Same connected [subject] four times, exact orthographic 2×2. Top left front, top right side facing LEFT, bottom left back, bottom right overhead with front toward BOTTOM. Identical pose, scale and markings. Center each complete view in its cell at 78% size. Clear gutters. Diffuse even color. No borders, labels, scenery or shadows.

Resolve scripts/build.py beside this file. Substitute absolute paths and choose a fresh output name. Use uv to run the script with its declared dependencies.

```sh
uv run --script "<skill>/scripts/build.py" "<sheet.png>" -o "<subject.glb>"
```

Add `--blend` for Blender and a preview when requested or when Blender is available and no output format was specified. Blender must be discoverable on PATH or via BLENDER_EXE. Four separate files work in the same view order. Optional `--shape hard` for boxes, `--faces 6000` for lighter meshes.

Check the one-line result and preview if made. Link outputs and mention visible flaws. Expect one static shell, a mirrored profile and inferred recesses. Reuse the sheet for revisions. Skip reading scripts or manual modeling unless troubleshooting.

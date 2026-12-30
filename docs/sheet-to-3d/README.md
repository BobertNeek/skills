# Sheet to 3D vs. Blender Python

[Back to the skill entry](../../README.md#sheet-to-3d)

For these three parts, the best reason to use a sheet was the painted surface detail. The biggest reason to model directly in Blender was control over the shape. Look at where the bands wrap around the horns and where the claws meet the toes.

| Astra · Sheet | Astra · Blender | Neon · Sheet | Neon · Blender |
| --- | --- | --- | --- |
| ![Astra horn from a sheet, three-quarter view](renders/astra-sheet-horn-oblique.png) | ![Astra horn from Blender Python, three-quarter view](renders/astra-blender-horn-oblique.png) | ![Neon horn from a sheet, three-quarter view](renders/neon-sheet-horn-oblique.png) | ![Neon horn from Blender Python, three-quarter view](renders/neon-blender-horn-oblique.png) |
| ![Astra ear from a sheet, three-quarter view](renders/astra-sheet-ear-oblique.png) | ![Astra ear from Blender Python, three-quarter view](renders/astra-blender-ear-oblique.png) | ![Neon ear from a sheet, three-quarter view](renders/neon-sheet-ear-oblique.png) | ![Neon ear from Blender Python, three-quarter view](renders/neon-blender-ear-oblique.png) |
| ![Astra paw from a sheet, three-quarter view](renders/astra-sheet-paw-oblique.png) | ![Astra paw from Blender Python, three-quarter view](renders/astra-blender-paw-oblique.png) | ![Neon paw from a sheet, three-quarter view](renders/neon-sheet-paw-oblique.png) | ![Neon paw from Blender Python, three-quarter view](renders/neon-blender-paw-oblique.png) |

<details>
<summary>Compare side views</summary>

| Astra · Sheet | Astra · Blender | Neon · Sheet | Neon · Blender |
| --- | --- | --- | --- |
| ![Astra horn from a sheet, side view](renders/astra-sheet-horn-side.png) | ![Astra horn from Blender Python, side view](renders/astra-blender-horn-side.png) | ![Neon horn from a sheet, side view](renders/neon-sheet-horn-side.png) | ![Neon horn from Blender Python, side view](renders/neon-blender-horn-side.png) |
| ![Astra ear from a sheet, side view](renders/astra-sheet-ear-side.png) | ![Astra ear from Blender Python, side view](renders/astra-blender-ear-side.png) | ![Neon ear from a sheet, side view](renders/neon-sheet-ear-side.png) | ![Neon ear from Blender Python, side view](renders/neon-blender-ear-side.png) |
| ![Astra paw from a sheet, side view](renders/astra-sheet-paw-side.png) | ![Astra paw from Blender Python, side view](renders/astra-blender-paw-side.png) | ![Neon paw from a sheet, side view](renders/neon-sheet-paw-side.png) | ![Neon paw from Blender Python, side view](renders/neon-blender-paw-side.png) |

</details>

Each row shows the same brief. The agents worked independently from text, so the proportions and artistic choices differ. Blender 5.2.1 imported all 12 GLBs and rendered them in Cycles with matching lighting and camera angles. Each part was framed individually.

- **Horn.** The sheet versions captured the ivory grain and shading. Astra's bands fade out along the side, and Neon's horn has a visible seam. The Blender bands follow the curve all the way around.
- **Ear.** Pink from the inner panel spilled onto the outer rim of both sheet models. The side views show how much of the apparent recess comes from the texture. Both Blender scripts modeled the recess directly.
- **Paw.** The sheets gave the toes more color variation, but the claws merged into the shell. Astra used overlapping shapes in Blender. Neon remeshed the paw body and kept the claws separate.

## Text tokens for three parts

Astra used GPT Image in Codex. Neon used Nano Banana in Antigravity. Each generated one four-view sheet per part and ran the local converter once per sheet at its default settings. For the direct Blender comparison, each wrote one script with shared helpers.

| Agent | Image prompts | Reconstruction commands | Sheet total | Blender Python | Launch command | Blender total |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Astra | 374 | 45 | **419** | 909 | 49 | **958** |
| Neon | 574 | 125 | **699** | 6,727 | 92 | **6,819** |

Using sheets reduced the authored text by **56.3% for Astra** and **89.7% for Neon**. Neon's longer Blender script included custom curves, smoothing and voxel remeshing. The gap depends on how the agent writes code and how much geometry it builds. Reusing a script for another batch could change the result.

Counting one read of the installed skill brings the sheet totals to **771** and **1,051** tokens. That leaves a **19.5%** reduction for Astra and **84.6%** for Neon. This calculation adds 352 input tokens to the authored text. The [v0.1.2 instructions](https://github.com/BobertNeek/skills/blob/v0.1.2/skills/sheet-to-3d/SKILL.md) use 362 tokens and a different launch command. The tested local converter used the same reconstruction code.

Both runs used `o200k_base` for comparison. Each prompt was counted separately, without file headings. The counts include the reconstruction commands, or the final Blender source and one launch command. Files were normalized to LF with surrounding whitespace removed. Native provider counts may differ.

These figures exclude image processing, reasoning, tool responses, setup, verification and revisions. Astra ran Blender three times to fix material colors. Neon ran it twice to refine the ear and paw. Neither provider exposed comparable end-to-end usage by method. The counts measure text length. They cannot predict billing or quota use.

## Exported models

| Three-part batch | Triangles | Total GLB size |
| --- | ---: | ---: |
| Astra · Sheet | 36,000 | 3.64 MB |
| Astra · Blender | 14,924 | 0.30 MB |
| Neon · Sheet | 36,000 | 3.08 MB |
| Neon · Blender | 34,984 | 0.64 MB |

Each sheet produced one 12,000-triangle shell with a baked texture. The Blender scripts used solid materials. All 12 models passed closure and winding checks after welding vertices split at UV or normal boundaries. Closed components can still overlap. The converter flagged inconsistent view proportions on Astra's ear and Neon's horn.

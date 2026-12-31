---
name: blender-character
description: "Model, sculpt, rig or review an editable Blender character against reference images. Check silhouettes, facial expressions, joint deformation and exported animation."
---

# Blender characters

Deliver an editable character that matches the requested design and intended use. A successful script or attractive render alone does not establish anatomical, topology, or animation quality.

## Start with the design

Use the user's approved references, intended camera distance, style, and animation needs. For a new visual direction, follow the requested concept workflow. Reuse an approved design. Define observable targets such as silhouette, head/body ratio, facial landmarks, hand/foot shape, and expression range. If budgets are unspecified, use modest preview settings and defer export budgets until the target is known.

Read [character workflow](references/character-workflow.md) for new anatomy, facial design, sculpting, or rigging. Small changes need only the relevant section.

## Choose the execution path

Read [local setup and execution](references/execution.md) when connecting, launching, or troubleshooting Blender. Verify the actual Blender version, active file, and intended collection once. Preserve the user's scene and save a checkpoint before destructive geometry edits.

When Blender MCP is available, use it for short live edits and inspection. Batch related mesh operations into one Python call. Keep dependent mutations serial. Use saved scripts and a separate Blender process for long remesh, bake, render, or export jobs. After a timeout, inspect the scene before retrying.

Prefer `bpy.data`, BMesh, and named objects over selection-dependent operators. For necessary operators, set their mode, active object, selection, and context explicitly. Inspect version-sensitive API properties instead of guessing. Make reruns update only task-owned objects. Return compact diagnostics, never whole mesh arrays or repeated scene dumps.

## Model, inspect, correct

Work from silhouette and major anatomical masses to face, hands, and surface detail. Use primitives to block out the form. For organic skin, replace accidental intersections and visible primitive seams with continuous surfaces. Choose intentional topology or an appropriate licensed base mesh when it serves the target better than remeshing.

After a meaningful shape pass, inspect matched front, side, and three-quarter views with neutral shading; include back or close-up views when they reveal the change. Judge proportions and silhouette before materials. Then check the character at its intended screen size. Keep camera, pose, framing, and lighting consistent across comparisons. Correct the largest visible mismatch before adding detail.

For repeatable geometry reviews, run `scripts/review_character.py` in a separate background Blender process against a saved checkpoint. It creates four clay views and a compact mesh report for one named collection, without saving changes to the input file. Open the images to judge anatomy and appeal. Inspect wireframes for edge flow.

From the skill folder, substitute the saved file, named collection and a fresh output directory.

```sh
blender --background "character.blend" --python-exit-code 1 --python scripts/review_character.py -- --collection "Character" --output-dir "review"
```

## Deliver and verify

For animated deliverables, test representative joint bends and expressions before calling the asset rigged or animation-ready. Export only the intended asset, preserve the editable `.blend`, and reload the export in the target runtime when integration is requested. Report appearance, deformation, and runtime evidence separately. Keep existing rigs and clips usable when revising an asset.

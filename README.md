# BobertNeek's agent skills

Install individual skills for 3D modeling, interactive HTML and project work. [Download the current collection](https://github.com/BobertNeek/skills/archive/refs/heads/main.zip) or choose one below. Each folder under [skills](skills) contains an entry point called `SKILL.md` and the scripts or references it needs.

## Sheet to 3D

![Four views of a blue and gold owl on the left and its reconstructed 3D model rendered in Blender on the right](skills/sheet-to-3d/examples/owl.jpg)

[See the four-view input](skills/sheet-to-3d/examples/owl-sheet.png) · [Three-angle preview](skills/sheet-to-3d/examples/owl-views.jpg) · [Download the skill](https://github.com/BobertNeek/skills/releases/latest/download/sheet-to-3d.zip) · [Read the skill](skills/sheet-to-3d/SKILL.md)

The example pairs the original image sheet with a studio render of the 12,000-triangle GLB. The three-angle preview shows the default Blender output.

Ask for a model in a thread that has a built-in image tool, or supply your own images. The agent requests one sheet, then a local script reconstructs the geometry, creates UVs, bakes a texture and checks the exported GLB. Blender can also save an editable scene and a three-angle preview in the background.

The converter uses [uv](https://docs.astral.sh/uv/) to set up Python 3.13 and its dependencies on first use. It needs no image API key. Generating new images depends on the tools and quota available in your session. I tested the workflow with GPT Image in Codex and Nano Banana in Antigravity on Windows.

### Install one skill

With Node.js and the Skills CLI, run this in the project where you want to use it.

```sh
npx skills add BobertNeek/skills --skill sheet-to-3d -a codex
```

Replace `codex` with `antigravity` or use `npx skills add BobertNeek/skills --list` to browse. For manual installation, copy the desired folder into your agent's skills directory. Keep the folder name and its contents together. Start a fresh session.

> Use $sheet-to-3d to make a midnight-blue owl with gold details and teal wings. Give me the GLB and a Blender preview.

### Try it without generating an image

From the root of this repository, run the example with a fresh output name.

```sh
uv run --script skills/sheet-to-3d/scripts/build.py skills/sheet-to-3d/examples/owl-sheet.png -o output/owl.glb --texture 2048
```

Add `--blend` to get a packed Blender scene and JPEG preview. Use Blender on PATH or set `BLENDER_EXE` to the executable. The example was tested with Blender 5.2.1. A JSON report beside the GLB records the mesh checks and any warnings.

| Top row | Bottom row |
| --- | --- |
| Front, then side facing left | Back, then overhead with the front pointing down |

A square sheet or four separate files in that order will work. Use a transparent or uniform contrasting background. Keep each object away from the cell borders and the pose consistent. Try `--shape hard` for a crate or `--faces 6000` for a lighter mesh.

This works best for compact, connected objects. The result is one static shell. The opposite side borrows the profile texture. Recesses can appear painted on, thin parts can disappear, and handles can fuse into the body. The skill does not rig characters.

### Sheet to 3D vs. Blender Python

Astra and Neon each made a curved horn, a leaf-shaped ear and a three-toed paw twice. One workflow used a generated sheet per part. The other used a single Blender Python script for all three parts.

| Agent | Sheet prompts and commands | Blender script and command | Fewer text tokens with sheets |
| --- | ---: | ---: | ---: |
| Astra | 419 | 958 | 56.3% |
| Neon | 699 | 6,819 | 89.7% |

These counts cover the text needed to generate the final three models. They exclude image generation, reasoning, retries and verification, so they can't establish total cost savings. Counting one read of the tested skill adds 352 tokens per batch and reduces the savings to **19.5% for Astra** and **84.6% for Neon**.

The sheets captured more surface detail. Blender produced cleaner horn bands, deeper ear recesses and distinct claws in smaller files. [Compare all 12 models from two angles and see how the tokens were counted](docs/sheet-to-3d/README.md).

## Other skills

| Skill | What it does |
| --- | --- |
| [blender-character](skills/blender-character) | Plan characters and check silhouettes, poses and deformation with a four-view Blender review script. |
| [ferracotta-use](skills/ferracotta-use) | Create, rig and animate creatures with the [Ferracotta](https://github.com/BobertNeek/Ferracotta) CLI. |
| [html-artifacts](skills/html-artifacts) | Build interactive documents and editors that work offline. |
| [deep-planning](skills/deep-planning) | Break design fixation by posing a problem to a fresh agent in another field. Translate its answers into a concrete plan. [Original v1.0.0](https://clawhub.ai/bobertneek/skills/deep-planning-skill) |
| [weight-space-workbench](skills/weight-space-workbench) | Trace N2048 decisions, edit neural circuits and compare behavior with a verified baseline. |

Project-specific skills are snapshots from [A-Life](https://github.com/BobertNeek/A-Life/tree/e19ad8b50e6b9eabddc9c435afffb55d19cb9e49/.codex/skills) and [Ferracotta](https://github.com/BobertNeek/Ferracotta/tree/ea992e49a631c368c823a17211bbae80806f9269/crates/ferracotta/skills/ferracotta-use). Use the matching project for its tools and data. Ferracotta's license files are included with its skill.

# BobertNeek's agent skills

Install individual skills for 3D modeling, Windows automation, writing and project work. Each folder under [skills](skills) contains an entry point called `SKILL.md` and the scripts or references it needs.

## Sheet to 3D

![Blender render of a reconstructed ceramic fox from three angles](skills/sheet-to-3d/examples/fox.jpg)

[See the four-view input](skills/sheet-to-3d/examples/fox-sheet.png) · [Download the skill](https://github.com/BobertNeek/skills/releases/latest/download/sheet-to-3d.zip) · [Read the skill](skills/sheet-to-3d/SKILL.md)

Ask for a model in a thread that has a built-in image tool, or supply your own images. The agent requests one sheet, then a local script reconstructs the geometry, creates UVs, bakes a texture and checks the exported GLB. Blender can also save an editable scene and a three-angle preview in the background.

The converter uses [uv](https://docs.astral.sh/uv/) to set up Python 3.13 and its dependencies on first use. It needs no image API key. Generating new images depends on the tools and quota available in your session. I tested the workflow with GPT Image in Codex and Nano Banana in Antigravity on Windows.

### Install one skill

With Node.js and the Skills CLI, run this in the project where you want to use it.

```sh
npx skills add BobertNeek/skills --skill sheet-to-3d -a codex
```

Replace `codex` with `antigravity` or use `npx skills add BobertNeek/skills --list` to browse. For manual installation, copy the desired folder into your agent's skills directory. Keep the folder name and its contents together. Start a fresh session.

> Use $sheet-to-3d to make a little ceramic fox. Give me the GLB and a Blender preview.

### Try it without generating an image

From the root of this repository, run the example with a fresh output name.

```sh
uv run --script skills/sheet-to-3d/scripts/build.py skills/sheet-to-3d/examples/fox-sheet.png -o output/fox.glb
```

Add `--blend` to get a packed Blender scene and JPEG preview. Use Blender on PATH or set `BLENDER_EXE` to the executable. The example was tested with Blender 5.2.1. A JSON report beside the GLB records the mesh checks and any warnings.

| Top row | Bottom row |
| --- | --- |
| Front, then side facing left | Back, then overhead with the front pointing down |

A square sheet or four separate files in that order will work. Use a transparent or uniform contrasting background. Keep each object away from the cell borders and the pose consistent. Try `--shape hard` for a crate or `--faces 6000` for a lighter mesh.

This works best for compact, connected objects. The result is one static shell. The opposite side borrows the profile texture. Recesses can appear painted on, thin parts can disappear, and handles can fuse into the body. The skill does not rig characters.

## Other skills

| Skill | What it does |
| --- | --- |
| [blender-character](skills/blender-character) | Plan characters and check silhouettes, poses and deformation with a four-view Blender review script. |
| [ferracotta-use](skills/ferracotta-use) | Create and edit creatures with the [Ferracotta](https://github.com/BobertNeek/Ferracotta) CLI. |
| [html-artifacts](skills/html-artifacts) | Build interactive documents and editors that work offline. |
| [unslop](skills/unslop) | Edit formulaic prose while preserving voice and uncertainty. |
| [deep-planning](skills/deep-planning) | Compare designs against evidence, costs and recovery options. |
| [graphify](skills/graphify) | Query an existing code graph through the A-Life project wrappers. |
| [weight-space-workbench](skills/weight-space-workbench) | Inspect and test N2048 brain recipes with the A-Life workbench. |
| [windows-computer-use](skills/windows-computer-use) | Build a native Windows UI Automation CLI from source with the .NET 10 SDK. |
| [local-computer-use](skills/local-computer-use) | Operate desktop apps through the host's existing UI tools. |
| [local-browser-automation](skills/local-browser-automation) | Work in an existing browser session using the host's browser client. |
| [organize-desktop](skills/organize-desktop) | Apply a three-monitor Windows icon layout. Check the fixed geometry before using `-Apply`. |
| [hey-bob](skills/hey-bob) | Manage an opt-in local wake phrase for Codex voice on Windows. The install action adds a login task. |
| [roku-control](skills/roku-control) | Discover and control a local Roku and check playback state. |

The desktop and browser guides rely on the host's existing permissions and tools. Review scripts before running them. The native helper can send input and capture windows. The wake listener uses a microphone. Neither starts when you download this collection.

Project-specific skills are snapshots from [A-Life](https://github.com/BobertNeek/A-Life/tree/a1f3a699bc1c30b4befabb88a5c1b9840cce14d9/.codex/skills) and [Ferracotta](https://github.com/BobertNeek/Ferracotta/tree/8d40a997653a9cd9780865d67740e3ff4ea94aa3/crates/ferracotta/skills/ferracotta-use). Use the matching project for its tools and data. Ferracotta's license files are included with its skill.

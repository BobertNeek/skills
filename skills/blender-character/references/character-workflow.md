# Character design and construction

## Reference and proportions

Use a consistent front/side/three-quarter reference set. Generated concept views can disagree; resolve landmarks and proportions before using them as construction guides. For a requested new design, use the user's Image 2 blueprint workflow. For an existing approved character, work from that approval and the actual source asset.

Read silhouette in a small image, then check head, ribcage, pelvis, limb lengths, spine, joint placement, and center of mass. Compare negative spaces between arms, torso, and legs. A stylized character still needs intentional structural relationships. For A-Life, preserve the approved expressive Creatures-like direction and tactile modernized Black & White art direction; do not substitute generic primitive mascots.

## Build forms before detail

Choose by the deliverable:

- An animation character benefits from an intentional low-resolution cage or licensed, proportion-compatible base mesh. Mirror while designing; introduce asymmetry deliberately after the proportions work.
- A design sculpt can begin from joined masses and coarse voxel remeshing. Keep separate eyes, teeth, and intended clothing layers. Use remeshing before UVs, shape keys, and rig weights, and retain a pre-remesh checkpoint.
- A procedural creature may use profile rings, lofts, BMesh, or reusable parameterized parts. Design cross-sections and joint transitions. More subdivisions do not repair a poor silhouette or accidental intersections.

Do not treat automatic quadrangulation or decimation as finished deformation topology. Place loops for eyelids, mouth corners, shoulders, elbows, hips, and knees according to the intended motion. Keep poles away from high-strain creases. Preserve joint volume through bend tests. Avoid globally applying modifiers or joining all scene objects.

Use subdivision or multiresolution only where the base topology supports it. Check the installed version's remesh/multires restrictions before combining them. Fine pores, fur, wrinkles, and elaborate shaders come after form and articulation.

## Face and expression

Establish skull/jaw mass, muzzle or nose projection, eye socket depth, eyelid thickness, brow plane, mouth corners, and ear attachment in profile as well as front view. Floating eyeballs and a line on a sphere do not make an expressive face.

Test expressions while design is still cheap to change. For a talking character, inspect a blink, jaw-open shape, and contrasting positive/negative expressions. Use eyes, lids, cheeks, brows, and mouth together. Inspect for lid penetration, collapsing lips, empty mouth cavities, or loss of the character's identity. Add teeth/tongue/inner mouth only to the degree the expected shots need them.

Lock final topology before production shape keys and weights. Keep test expressions disposable until then. Do not delete or reorder vertices under existing shape keys without an explicit migration plan.

## Deformation, materials, and delivery

Normalize object transforms before binding, preserving existing rigs when editing. Check bone axes, rest pose, deform groups, unweighted vertices, and expected weight sums. Test shoulders/hips, bent elbows/knees, and the target facial range. Automatic weights are a starting point, not proof.

Review clay shading and wireframe first. Then review intended materials under neutral lighting and the target game/cinematic lighting. Material color lives on shader inputs when nodes are used. Keep a simple Principled material path for export unless the target supports more.

Match triangle, texture, bone, and material budgets to the runtime and visible character count. Bake fine detail when appropriate; do not decimate the face merely to hit an arbitrary budget. Verify exported skinning, shape keys, animations, scale, axes, and textures with a reload. For browser asset packaging, use the installed web-3d-asset-pipeline skill only at that stage.

## Research basis and limits

Checked 2026-09-15. The workflow combines established Blender character practice with Astra's visual feedback strengths. It is an engineering recommendation, not a measured Astra character-modeling benchmark.

- [OpenAI: Architectural visualization with Astra](https://developers.openai.com/blog/architectural-visualization-with-astra): editable Blender scenes, preview inspection, matched views, and corrections before final renders. The article covers environments and hard-surface work; applying that feedback loop to anatomy is an inference.
- [OpenAI: Astra model guidance](https://developers.openai.com/api/docs/guides/latest-model): clear completion boundaries and proportional verification. No model setting is changed by this skill.
- [Blender Studio: Stylized Character Workflow](https://studio.blender.org/training/stylized-character-workflow/): design sculpting, early expression tests, clean retopology, and presentation. This is an older Blender 2.8 course; use its art principles, not its version-specific UI steps.
- [Blender Studio: Generic Retopology](https://studio.blender.org/training/realistic-human-research/retopology/): deformation-aware topology and the cost of changing it late.
- [Blender manual: Remeshing](https://docs.blender.org/manual/en/latest/modeling/meshes/retopology.html): sculpt remeshing and deformation topology are different tasks. Consult the installed-version manual for details.

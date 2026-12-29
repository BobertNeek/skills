"""Run inside a separate background Blender process. Never saves the input blend."""
import argparse
import json
import math
from pathlib import Path
import sys

import bpy
import bmesh
from mathutils import Vector


def mesh_report(obj):
    mesh = obj.data
    bm = bmesh.new()
    try:
        bm.from_mesh(mesh)
        topology = {
            "boundary_edges": sum(e.is_boundary for e in bm.edges),
            "nonmanifold_edges": sum(not e.is_manifold for e in bm.edges),
            "loose_vertices": sum(not v.link_edges for v in bm.verts),
        }
    finally:
        bm.free()
    armatures = [m.object for m in obj.modifiers
                 if m.type == "ARMATURE" and m.object is not None]
    deform_names = {bone.name for arm in armatures for bone in arm.data.bones
                    if bone.use_deform}
    group_ids = {g.index for g in obj.vertex_groups if g.name in deform_names}
    sums = [sum(g.weight for g in v.groups if g.group in group_ids)
            for v in mesh.vertices] if armatures else []
    return {
        "object": obj.name,
        "base_vertices": len(mesh.vertices),
        "base_faces": len(mesh.polygons),
        "base_topology": topology,
        "uv_layers": len(mesh.uv_layers),
        "material_slots": len(obj.material_slots),
        "armatures": [a.name for a in armatures],
        "unweighted_vertices": sum(s < 1e-6 for s in sums) if armatures else None,
        "weight_sums_outside_0_99_to_1_01": sum(abs(s - 1) > .01 for s in sums) if armatures else None,
        "shape_keys": [k.name for k in mesh.shape_keys.key_blocks] if mesh.shape_keys else [],
        "scale": [round(v, 6) for v in obj.scale],
    }


def aim(obj, target):
    obj.rotation_euler = (target - obj.location).to_track_quat('-Z', 'Y').to_euler()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--collection', required=True)
    parser.add_argument('--output-dir', required=True)
    parser.add_argument('--resolution', type=int, default=512)
    args = parser.parse_args(sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else [])
    if not bpy.app.background:
        raise RuntimeError('Use a separate --background process; this helper creates a review scene.')
    if not 128 <= args.resolution <= 2048:
        raise ValueError('Review resolution must be between 128 and 2048.')
    collection = bpy.data.collections.get(args.collection)
    if collection is None:
        raise ValueError(f'No collection named {args.collection!r}')
    objects = list(collection.all_objects)
    meshes = [o for o in objects if o.type == 'MESH']
    if not meshes:
        raise ValueError('The selected collection contains no mesh objects.')
    output = Path(args.output_dir).resolve()
    output.mkdir(parents=True, exist_ok=False)
    source = bpy.context.scene
    report = {
        "blender_version": bpy.app.version_string,
        "source_file": bpy.data.filepath,
        "collection": args.collection,
        "frame": source.frame_current,
        "facing_convention": "Z-up, front is -Y",
        "omitted_non_mesh_objects": [{"name": o.name, "type": o.type}
                                     for o in objects if o.type not in {'MESH', 'ARMATURE'}],
        "meshes": [mesh_report(o) for o in meshes],
        "limits": "Base-mesh topology and weight diagnostics only. No anatomy, edge-flow, self-intersection, or runtime certification.",
    }
    # Freeze the current evaluated pose while the source scene is still active.
    depsgraph = bpy.context.evaluated_depsgraph_get()
    review = bpy.data.scenes.new('CharacterReview')
    points = []
    for original, row in zip(meshes, report['meshes']):
        evaluated = original.evaluated_get(depsgraph)
        data = bpy.data.meshes.new_from_object(evaluated, depsgraph=depsgraph)
        data.calc_loop_triangles()
        row['evaluated_triangles'] = len(data.loop_triangles)
        obj = bpy.data.objects.new(original.name + '_review', data)
        obj.matrix_world = original.matrix_world.copy()
        review.collection.objects.link(obj)
        points.extend(obj.matrix_world @ v.co for v in data.vertices)
    if not points or not all(math.isfinite(x) for p in points for x in p):
        raise ValueError('No finite evaluated geometry to frame.')
    lower = Vector(tuple(min(p[i] for p in points) for i in range(3)))
    upper = Vector(tuple(max(p[i] for p in points) for i in range(3)))
    center = (lower + upper) * .5
    radius = (upper - lower).length * .5
    if radius < 1e-6:
        raise ValueError('Degenerate bounds.')
    report['world_bounds'] = {'min': list(lower), 'max': list(upper)}
    material = bpy.data.materials.new('ReviewClay')
    material.use_nodes = True
    shader = next(n for n in material.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    shader.inputs['Base Color'].default_value = (.48, .52, .57, 1)
    shader.inputs['Roughness'].default_value = .72
    review.view_layers[0].material_override = material
    review.world = bpy.data.worlds.new('ReviewWorld')
    review.world.use_nodes = True
    background = next(n for n in review.world.node_tree.nodes if n.type == 'BACKGROUND')
    background.inputs['Color'].default_value = (.12, .12, .12, 1)
    background.inputs['Strength'].default_value = .5
    review.render.engine = 'CYCLES'
    review.cycles.device = 'CPU'
    review.cycles.samples = 12
    review.cycles.use_denoising = True
    review.render.resolution_x = review.render.resolution_y = args.resolution
    review.render.resolution_percentage = 100
    review.render.image_settings.file_format = 'PNG'
    review.render.film_transparent = False
    camera = bpy.data.objects.new('ReviewCamera', bpy.data.cameras.new('ReviewCamera'))
    review.collection.objects.link(camera)
    camera.data.type = 'ORTHO'
    camera.data.ortho_scale = radius * 2.4
    camera.data.clip_start = max(radius * .001, .0001)
    camera.data.clip_end = radius * 20
    review.camera = camera
    lights = []
    for name, power, size in [('Key', 220, 2.5), ('Fill', 90, 3), ('Rim', 160, 2)]:
        data = bpy.data.lights.new(name, 'AREA')
        data.energy = power * radius * radius
        data.shape = 'DISK'
        data.size = size * radius
        obj = bpy.data.objects.new(name, data)
        review.collection.objects.link(obj)
        lights.append(obj)
    views = {'front': (0, -1, 0), 'side': (1, 0, 0),
             'back': (0, 1, 0), 'three_quarter': (1, -1, .35)}
    report['renders'] = []
    for label, direction in views.items():
        outward = Vector(direction).normalized()
        right = outward.cross(Vector((0, 0, 1))).normalized()
        up = Vector((0, 0, 1))
        camera.location = center + outward * radius * 5
        aim(camera, center)
        for light, offset in zip(lights, [outward * 3 - right * 2 + up * 3,
                                         outward * 2 + right * 3 + up,
                                         -outward * 2 + right + up * 3]):
            light.location = center + offset * radius
            aim(light, center)
        path = output / (label + '.png')
        review.render.filepath = str(path)
        bpy.ops.render.render(write_still=True, scene=review.name)
        if not path.is_file():
            raise RuntimeError(f'Missing rendered image: {path}')
        report['renders'].append(str(path))
    (output / 'review.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    print('CHARACTER_REVIEW=' + json.dumps({
        'report': str(output / 'review.json'), 'meshes': len(meshes),
        'triangles': sum(r['evaluated_triangles'] for r in report['meshes']),
        'renders': report['renders'], 'source_saved': False,
    }))


if __name__ == '__main__':
    main()

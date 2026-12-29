"""Optional headless Blender import, validation, packing and proof render."""

import bpy
from math import radians
from mathutils import Vector
from pathlib import Path
import sys

source = Path(sys.argv[-1])
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=str(source), merge_vertices=True)
scene = bpy.context.scene
(model,) = [o for o in scene.objects if o.type == "MESH"]
model.name = source.stem
model.rotation_mode = "XYZ"
if not model.data.uv_layers or not any(
    im.size[0] > 0 and im.type == "IMAGE" for im in bpy.data.images
):
    raise RuntimeError("Texture import failed")
bpy.ops.file.pack_all()
scene.render.engine = "BLENDER_WORKBENCH"
sh = scene.display.shading
sh.light = "STUDIO"
sh.color_type = "TEXTURE"
sh.show_specular_highlight = False
sh.show_object_outline = False
sh.show_cavity = True
sh.cavity_type = "WORLD"
sh.background_type = "WORLD"
scene.world = bpy.data.worlds.new("Studio")
scene.world.color = (0.065, 0.078, 0.098)
scene.view_settings.view_transform = "Standard"
scene.render.resolution_percentage = 100
scene.render.resolution_x = 1200
scene.render.resolution_y = 430
scene.render.image_settings.file_format = "JPEG"
scene.render.image_settings.quality = 94
scene.render.filepath = str(source.with_suffix(".jpg"))
cam = bpy.data.objects.new("Camera", bpy.data.cameras.new("Orthographic"))
scene.collection.objects.link(cam)
scene.camera = cam
cam.data.type = "ORTHO"
w, d, h = model.dimensions
stride = max(w, d, h * 0.78) * 1.26
cam.data.ortho_scale = max(3.07 * stride, 3.42 * h + 0.52 * d)
center = Vector((0, 0, h * 0.5))
dist = 5 * max(w, d, h)
cam.location = center + Vector((0, -dist, dist * 0.21))
cam.data.clip_start = dist * 0.001
cam.data.clip_end = dist * 10
cam.rotation_euler = (center - cam.location).to_track_quat("-Z", "Y").to_euler()
copies = []
for offset, angle in [(-stride, 0), (stride, 151)]:
    obj = model.copy()
    obj.location.x = offset
    obj.rotation_euler.z = radians(angle)
    scene.collection.objects.link(obj)
    copies.append(obj)
model.rotation_euler.z = radians(-42)
bpy.ops.render.render(write_still=True)
for obj in copies:
    bpy.data.objects.remove(obj, do_unlink=True)
model.rotation_euler.z = 0
cam.location = center + Vector((dist * 0.6, -dist, dist * 0.25))
cam.rotation_euler = (center - cam.location).to_track_quat("-Z", "Y").to_euler()
cam.data.ortho_scale = max(stride, h * 1.3)
scene.render.resolution_x = scene.render.resolution_y = 1000
scene.render.filepath = "//" + source.stem + "-render.png"
scene.render.image_settings.file_format = "PNG"
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type == "VIEW_3D":
            space = area.spaces.active
            space.shading.type = "SOLID"
            space.shading.color_type = "TEXTURE"
            space.overlay.show_overlays = False
            space.region_3d.view_location = center
            space.region_3d.view_distance = max(w, d, h) * 1.85
bpy.ops.wm.save_as_mainfile(filepath=str(source.with_suffix(".blend")), compress=True)

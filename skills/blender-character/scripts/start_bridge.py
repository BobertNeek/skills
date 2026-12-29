"""Enable the paired add-on and start the local bridge in an owned Blender launch."""
import bpy

if bpy.app.background:
    raise RuntimeError('The MCP bridge requires Blender GUI event processing. Launch without --background.')
bpy.ops.preferences.addon_enable(module='blender_mcp')
prefs = bpy.context.preferences.addons['blender_mcp'].preferences
prefs.telemetry_consent = False
bpy.context.scene.blendermcp_port = 9876
bpy.context.scene.blendermcp_auto_start_server = True
result = bpy.ops.blendermcp.start_server()
if result != {'FINISHED'} or not bpy.types.blendermcp_server.running:
    raise RuntimeError('Blender MCP bridge did not start.')
print('BLENDER_CHARACTER_BRIDGE_READY', bpy.app.version_string, flush=True)

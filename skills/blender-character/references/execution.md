# Blender execution

Use Blender on PATH or set BLENDER_EXE to its full path. Check version compatibility before opening production files.

## Optional MCP bridge

The Windows launcher expects a configured Blender MCP server and matching installed add-on. It enables the add-on, turns off its telemetry and starts a local listener on port 9876. Use only in a trusted environment.

Use `scripts/start_blender.ps1` from this skill to launch the configured Blender and start its add-on. From a Codex execution tool, pass `-Wait` and retain the running tool session so its child process stays alive. With `-BlendFile`, open an explicit working copy. Without it, the launcher starts an empty factory scene. It does not save that scene. Use `-Visible` when the user needs to interact with Blender. If an interactive Blender process or listener already exists, inspect it first; the launcher refuses to choose between sessions. Independent background jobs are left alone. The MCP add-on requires the GUI event loop even when the window is hidden; do not run the bridge with `--background`.

Once connected, call `get_addon_status` and inspect the scene. Use `get_object_info` for a specific object, `execute_blender_code` for bounded operations, `describe_node_type` for unknown node sockets, and `get_viewport_screenshot` for live visual feedback. Discover the actual schemas; tools can differ by release. Preserve the required user-prompt field verbatim where present.

Serialize changes to a scene. Keep expensive remeshing, baking, export, and final rendering out of the live socket request. Return only changed object names, counts, bounds, and warnings. After a timeout, check the live result before repeating a mutation. Do not kill another session's Blender or restart the user's unsaved scene as a connection fix.

## Scripts and batch work

Keep substantial modeling logic in a task-local Python file with named parameters and task-owned collections. Reuse it for revisions instead of reproducing a long script in every tool call. Save `.blend` checkpoints at useful stage boundaries; checkpoint before destructive topology edits.

PowerShell invocation pattern, using the verified executable path:

```powershell
& $blenderExe --background --factory-startup $workingCopy --python-exit-code 1 --python $scriptPath -- <script arguments>
```

For detached jobs with spaced paths, use `System.Diagnostics.ProcessStartInfo.ArgumentList`. Preserve argument order: the input `.blend` precedes the Python script. Capture logs and exit code. Use a separate process and owned output directory so long rendering does not block or mutate the interactive scene.

For geometry review:

```powershell
& $blenderExe --background --factory-startup $checkpoint --python-exit-code 1 --python $reviewScript -- --collection Character --output-dir $freshReviewDir --resolution 512
```

The review helper expects Z-up, with the character facing -Y. It renders front, side, back, and three-quarter orthographic clay views of mesh objects in the named collection. It evaluates the current pose and modifiers; it does not save the source file or change its rest pose. Curves/hair are omitted and reported. Inspect them separately in the intended material render. The mesh report is diagnostic and cannot certify self-intersection-free geometry, anatomy, correct weights, or animation quality.

Use modest preview resolution and samples until the form is right. Increase quality for final output only. GPU rendering depends on the render engine and adapter; verify actual availability rather than assuming it from a setting.

## Sources

- [Blender supported releases](https://www.blender.org/releases/)
- [Blender MCP upstream](https://github.com/ahujasid/blender-mcp): paired add-on/server installation, local socket, code execution, screenshots, and telemetry controls. Installed release source is authoritative for actual schemas.
- [Blender Python operator gotchas](https://docs.blender.org/api/current/info_gotchas_operators.html): operators depend on context; prefer direct data access where practical.

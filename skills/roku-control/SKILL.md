---
name: roku-control
description: "Control a local Roku or Plex Companion and verify playback."
---

Target the requested device. Run `python scripts/roku_control.py discover` from the skill folder if unsure. Use `info` or `active` with `--device IP`. For requested actions use `keypress --key KEY` or `launch --app NAME` with that device. Use `--dry-run` for validation. A 403 may require Settings > System > Advanced system settings > Control by mobile apps > Network access > Enabled.

For Plex use [Companion](references/plex.md) first. For other apps use ECP launch and keys. Deep links need exact app-specific contentId and mediaType.

Report observed state separately from command delivery. ECP has no live picture. For requested visual proof use authorized capture of the target TV or an available camera aimed at it. HDMI inputs cannot capture built-in TV apps.

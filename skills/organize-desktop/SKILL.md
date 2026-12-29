---
name: organize-desktop
description: Arrange Windows desktop icons on a three-monitor layout with utilities on the left, games in the middle and development tools on the right.
---

This is a fixed layout template. Check actual geometry first. It assumes left 1680×1050, center 1920×1080 and right 1600×900, in that order. Adapt the coordinate arrays and shortcut groups in a working copy for other layouts. Check the available space per group.

Run `scripts/Organize-Desktop3Screens.ps1` from a fresh PowerShell session to see its assumptions. Use `-Apply` only for a requested rearrangement. It repositions existing icons in the current interactive session. It does not move files or create shortcuts. Inspect the reported positions and monitor counts, then verify the result on screen.

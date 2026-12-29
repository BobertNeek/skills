---
name: hey-bob
description: "Manage the Windows “Hey Bob” wake phrase for Codex voice chat."
---

Use Windows PowerShell for System.Speech. Run from the installed skill directory. Start with status.

```powershell
powershell.exe -NoProfile -File ".\scripts\manage-hey-bob.ps1" -Action status
```

Substitute start or stop for a session. Install registers and starts the hidden login task. Uninstall removes it and stops only the verified listener. Change persistence only when requested.

Say “Hey Bob” and wait for the beep and native Voice UI. Wake recognition is local. Voice chat then uses the app's permissions and network. For misses inspect the last events in `%LOCALAPPDATA%\HeyBob\listener.log`, en-US recognizer, microphone and UI Automation voice controls. Restart after microphone changes. Avoid coordinate clicks and repeated launches. Test listener changes with Pester on `scripts/HeyBob.Tests.ps1`.

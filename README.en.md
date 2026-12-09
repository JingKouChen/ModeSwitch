# ModeSwitch 1.4.0

> **AI authorship disclosure**　OpenAI Codex wrote this project based on the project owner's feature requirements.

[简体中文](README.md) · [English](README.en.md)

ModeSwitch is a Windows 11 x64 utility for switching between gaming and daily-use profiles. Each profile can set the default audio output and microphone and, when supported by the NVIDIA app, control the statistics overlay and Instant Replay.

## Install and update

Download the Windows x64 installer from [GitHub Releases](https://github.com/JingKouChen/ModeSwitch/releases/latest). You can choose the installation folder. Existing profiles and rules are preserved during upgrades.

To update an existing installation, open **Software update** and drop in the newer installer EXE or release ZIP. GitHub auto-update is off by default. If enabled, the app downloads the next release and applies it the next time you exit from the system tray.

## Process rules

- Open **Running programs** to filter or refresh the list of local EXEs. Select a process to edit its rule. Saving adds it directly to your existing rule list and checks for a match immediately. If the running process meets the trigger and the rule takes priority, the settings apply on save. Existing rules retain their order, and new rules go to the end.
- Trigger a rule while the process runs or while it is in the foreground. Choose how to restore the mode when the process exits.
- Export rules as JSON and import them from **Process rules**. Rule order determines priority.
- Game discovery uses installation records, known game executable names, and engine runtime files. You can configure a detected program or ignore it. Discovery has its own setting.

## Language and notifications

By default, the app follows the Windows display language, using Simplified Chinese on Chinese systems and English otherwise. Choose Simplified Chinese or English in Settings to override it. Pop-ups have a master switch and separate controls for game suggestions, rule switch results, manual switch confirmations, software update confirmations, and error notices. When pop-ups are off, actions that require confirmation are shown inline. With game discovery enabled, open the main window to see suggestions if its pop-up is off. The main window shows rule switch results.

## NVIDIA setup

Enable the in-game overlay and AI Agents and App Connections in the NVIDIA app, then grant control permission. Use **Check NVIDIA connection** in a mode's settings to check whether the functions are available.

ModeSwitch reads Windows process names and foreground window IDs for rule matching. It changes Windows default audio and uses the NVIDIA app's local interface for supported features. The desktop notifications may be hidden in exclusive fullscreen. Game recognition uses heuristics, so some games may need a manual rule.

## Build from source

On Windows, run `./installer/Build-Setup.ps1` in PowerShell. The script uses the Windows .NET Framework C# compiler to build the installer. To publish a release, update the app version and commit the `VERSION` change to `main`. GitHub Actions builds the installer, runs regression tests, and publishes the release.

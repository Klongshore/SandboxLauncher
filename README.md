# Sandbox Launcher

Open a file you don't trust in Windows Sandbox, run it there, and get a report of what it tried to change. When you close the sandbox, everything the file did is thrown away. Only the report comes back to your PC.

Built 2026-12-14. Compiled on Linux for Windows x64. **It hasn't been run on Windows yet.** See "What was and wasn't tested" below.

## What you need

- Windows 10 (1903 or later) or Windows 11, **Pro, Enterprise or Education**. Windows Home doesn't include Windows Sandbox.
- Virtualization turned on in the PC's firmware (BIOS/UEFI).
- The Windows Sandbox feature turned on. The app checks this and tells you what's missing. It can turn the feature on for you, but only when you press **Turn on Windows Sandbox**. That asks for administrator permission, and the PC then needs a restart.

## The two builds

This repo holds the source only, not ready-made exe files. Build one first (see [Building from source](#building-from-source)).

| Build | Size | Use it when |
|---|---|---|
| Small | about 4 MB | You have the **.NET 10 Desktop Runtime (x64)** installed. The sandbox borrows your PC's runtime, read-only. |
| Standalone | about 51 MB | You don't want to install anything. It carries its own runtime. |

Both do the same thing. Neither needs installing: put it anywhere and run it.

## How to use it

1. Run the exe. The top of the window says whether Windows Sandbox is ready.
2. Press **Open a file in Windows Sandbox…** and pick a file, or add the right-click entry (below) and right-click any file.
3. Pick the options:
   - **Networking**: off by default. Turn it on only if the file needs the internet to show its behaviour. With it on, the report lists the addresses it contacted.
   - **Graphics acceleration (vGPU)**: off by default. Faster, but shares your graphics driver with the sandbox.
   - **Arguments**: passed to the file when it runs.
   - **Finish by itself when the file and everything it started have exited**: on by default.
   - **Remember these choices**.
4. Windows Sandbox opens. A small helper window inside it takes a "before" snapshot, runs the file, and watches. When you're done trying the file, press **Done, write the report** in that window. If you left auto-finish on, it finishes by itself once the file and everything it started have exited and things have been quiet for a few seconds.
5. The report shows up on your PC. Close the sandbox whenever you like. You can export the report as HTML or Markdown.

Past reports are listed in the main window. They're kept in `%LOCALAPPDATA%\SandboxLauncher\reports`.

### The right-click entry

In the main window, press **Add "Open in Windows Sandbox" to the right-click menu**. It's added for your user account only (under `HKCU\Software\Classes\*\shell\SandboxLauncher.Open`), so no administrator permission is needed. On Windows 11 it's under **Show more options**. **Remove it from the right-click menu** takes it out again. If you move the exe, add it again so it points at the new place.

## What the report covers

- Programs installed or removed
- Services and drivers
- Startup entries (Run keys, Startup folders)
- Scheduled tasks
- Registry areas that malware and adware like to touch: Run/RunOnce, Winlogon, Image File Execution Options, AppInit_DLLs, shell extensions, file associations, policies, proxy settings, Defender exclusions and others
- Browser extensions, firewall rules, environment variables
- New and changed files, with programs and scripts dropped into AppData or Temp called out
- Every process it started, with command lines
- Network: DNS lookups and connections (only when networking was on), and listening ports
- A short highlights list at the top saying what looks worth a closer look

## How it keeps your PC safe

- The file is shared into the sandbox **read-only**. The sandbox can't change the original.
- The helper and its instructions are shared read-only too. The app runs the helper from its own copy in `%LOCALAPPDATA%\SandboxLauncher\app`, so the sandbox never sees the folder you keep the exe in.
- The only folder the sandbox can write to is a per-run output folder. The app treats everything in it as untrusted. It reads just two files: a one-word status (64 bytes at most) and the report (32 MB at most, checked and cleaned before it's shown). It ignores anything else, and deletes the folder when the sandbox closes.
- Nothing else is copied out of the sandbox.
- Clipboard, printer, microphone and camera sharing are off.
- The report is shown with web links and navigation blocked, and all text from the sandbox is escaped.
- The app runs without administrator rights. The only step that asks for them is **Turn on Windows Sandbox**, and only when you press it.

Windows Sandbox only allows one sandbox at a time. If one is already open, the app says so.

## What was and wasn't tested

Built and tested on Linux:

- The whole app compiles for Windows x64, with warnings treated as errors.
- 331 automated tests pass (MSTest and Moq). They cover the `.wsb` file, path handling, the sandbox plan, reading the sandbox's status and report safely, the snapshot diff, process tree tracking, the auto-finish rule, file and network activity logs, the highlights, the HTML and Markdown export, the availability check, the right-click entry, and saved reports. The tests found 4 bugs, which are fixed.

**Not tested, because it needs a real Windows PC with Windows Sandbox:**

- Any of the windows, and the report view (uses the built-in Windows web control).
- Launching Windows Sandbox, and the helper actually running inside it.
- The small exe borrowing the PC's .NET runtime inside the sandbox. If it fails to start in the sandbox, use the standalone build.
- Detecting that the sandbox has closed on Windows 11 24H2 and later, where Windows Sandbox changed process names.
- Network capture (Windows event tracing and the TCP table), process command lines, and the registry-area snapshot.
- Turning the feature on with DISM.

If something there misbehaves, the riskiest parts are the network capture and the sandbox-closed detection. The before/after snapshot and report should still work without them.

## Building from source

Needs the .NET 10 SDK. On Linux or Windows:

```
dotnet test tests/SandboxLauncher.Core.Tests
dotnet publish src/SandboxLauncher.App -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none

# Standalone build
dotnet publish src/SandboxLauncher.App -c Release -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none
```

- `src/SandboxLauncher.Core`: plain .NET with no Windows code. Has the `.wsb` writer, the sandbox plan, the snapshot diff (reused from Install Change Tracker), the report builder, the highlights and the HTML and Markdown export.
- `src/SandboxLauncher.App`: the Windows app and the helper that runs inside the sandbox. It's the same exe, started with `--agent`.
- `tests/SandboxLauncher.Core.Tests`: the tests.

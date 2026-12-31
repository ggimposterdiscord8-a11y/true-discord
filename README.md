# TRUE DISCORD (unofficial)
A WPF / .NET Framework 4.8 / WebView2 window for https://discord.com/app. Not affiliated with or endorsed by Discord.
No script or CSS injection, token or cookie access, or API interception.

## Build and install
Windows 10 x64, .NET SDK, .NET 4.8 and the WebView2 Evergreen Runtime:
`dotnet build src/TrueDiscord -c Release -o publish`
Pushing to GitHub builds the ZIP and unsigned installer (Actions tab); a `v*` tag creates a release.

## Tray modes
- **Connected** (default): the page keeps running.
- **Eco Suspend**: the page is suspended, so messages, notifications and connectivity stop until restore.
  It is skipped if mic/camera was allowed since the last load or audio is playing. A silent listen-only call may not be detected.

## Refresh
After 10 focused minutes a bar asks before reloading; it never reloads by itself. Change `RefreshMinutes` in
`%LOCALAPPDATA%\TrueDiscord\settings.xml`. Login data is in the `Profile` folder there and survives uninstall.

## Diagnosing stutter
Intermittent stutter has **not** been reproduced or confirmed fixed. These tools are for finding its cause.

1. Settings → **Diagnostic logging**. Use the app normally.
2. When it stutters, press **Ctrl+Alt+F12** (or tray → Mark stutter now) while it is happening.
3. Settings → **Export diagnostic log…**, then turn logging off again.

**Diagnostics** in the menu shows the same numbers live. Sampling runs every 2 s with the panel open,
5 s when only logging, and not at all otherwise.

| Around a `STUTTER` line | Likely direction |
|---|---|
| `STALL WPF UI thread` | The native app is blocked |
| `STALL process timer late`, low free memory, many pages read/s | Windows is paging or the CPU is contended; check `TOPCPU` |
| Renderer main thread busy near 100% | The Discord page itself is working hard |
| `PROCESS GpuProcessExited` | Graphics driver or GPU process crash |
| CPU clock vs. nominal well below 100% under load | Power plan or heat throttling |
| All of the above normal | Check the GPU report; capture frames with [PresentMon](https://github.com/GameTechDev/PresentMon) |

These are leads, not proof. The log holds times, numbers, errors, GPU driver details and, on a stall or mark,
the names of the busiest processes. It holds no messages, tokens, cookies or page addresses. Read it before sharing.

**GPU check:** Diagnostics → GPU report. Under *Graphics Feature Status*, Compositing and Rasterization should
say "Hardware accelerated".

**Temporary A/B test without GPU** (exit the app from the tray first; not a recommended setting):

```powershell
$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS="--disable-gpu"
& "$env:ProgramFiles\True Discord\TrueDiscord.exe"
Remove-Item Env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS
```

## Tests and icon
`dotnet run --project tests/TrueDiscord.Tests -c Release` covers calculations, log, settings and icon sizes.
`python tools/make_icon.py` (needs Pillow) rebuilds `app.ico` from `original.png`.

## Limits
Memory varies with servers and media; 100–300 MB is not guaranteed. Screen sharing is unverified.
"Page navigation" times the browser's navigation, not the moment Discord becomes usable.
The refresh reminder bar resizes the page when it appears; accepting it reloads Discord, which is slow on low-end PCs.
Not included yet: .sln, screenshots, custom title bar.

## Manual tests (all not yet run)
- [ ] Login survives restart
- [ ] Startup and first load; time it three times before and after
- [ ] Scrolling and typing over a long session
- [ ] Close, restore (also from maximized), second launch
- [ ] Eco suspend and resume
- [ ] Refresh clock pauses when unfocused
- [ ] Microphone and camera prompts, voice, video, screen share, device choice
- [ ] Notifications, upload, download, popups, media playback
- [ ] Ctrl+Alt+F12, log export, GPU report
- [ ] New icon: exe, window, taskbar, tray, installer, both shortcuts
- [ ] Memory and CPU: active, background, tray

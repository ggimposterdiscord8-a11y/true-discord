# True Discord (unofficial)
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

## Limits
Memory varies with servers and media; 100–300 MB is not guaranteed. Screen sharing is unverified.
Not included yet: unit tests, .sln, screenshots, custom title bar, build/package scripts, separate CI/release files.

## Manual tests (all not yet run)
- [ ] Login survives restart
- [ ] Close, restore, second launch
- [ ] Eco suspend and resume
- [ ] Refresh clock pauses when unfocused
- [ ] Voice, video, screen share, device choice
- [ ] Notifications, upload, download, popups
- [ ] Memory and CPU: active, background, tray

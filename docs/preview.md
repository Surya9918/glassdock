# GlassDock 0.1 — personal preview

Built for Windows on ARM64, matching the computer used for this task. This is an unsigned, self-contained Windows installer: no source compilation, ZIP extraction, or .NET installation is required. The web drawer additionally needs Microsoft Edge WebView2 Runtime, normally supplied with Edge.

**This is not the complete, production-grade NotchPixel replacement requested.** It is a working development preview with substantial features and explicit gaps. Do not interpret a successful build or a limited test pass as proof that every integration works.

## Install and use

1. Run `GlassDock-Setup-ARM64.exe` and choose **Install GlassDock**.
2. Launch it from the installer or Start menu. Hover over the compact island to expand it.
3. Use Settings for glass tint, theme, animation speed, reduced motion, monitor selection, top-attached notch, startup, and keyboard shortcuts.
4. The tray menu opens Settings or quits the app. Windows Settings → Apps provides uninstall.

Default shortcuts use **Ctrl + Alt + Shift** plus N (open/close), P (play/pause), M (mute/unmute active microphones), H (hide), S (screenshot), or C (colour picker). They can be changed. If another program owns a shortcut, Settings reports the conflict.

## Feature coverage

| Area | Current implementation / limitation |
|---|---|
| Glass UI | Windows acrylic backdrop, glossy gradient borders, eased expansion, reduced-motion option. **Not a refractive Liquid Glass renderer.** Smoothness has not been benchmarked across refresh rates or graphics drivers. |
| Media | Windows media sessions, artwork, previous/next, play/pause, seeking. Optional plain/synchronized lyrics from LRCLIB when available. Playback depends on the media app's Windows integration. |
| Clipboard | Opt-in text, links, images and file references; search, pins, expiry, account-encrypted persistence. Recognized password-manager copies are skipped; this is not a guarantee that every sensitive copy is detected. |
| Shelf | Add/drop files, drag out individual items, reveal in Explorer, remove references without deleting originals. Multi-selection drag is not implemented. |
| Reminders | Relative-time reminders, daily repeats, task list and focus timer. GlassDock must be running. Delivery uses Windows tray notifications; Focus settings may suppress them. |
| Widgets | Floating clock, PC statistics and photo windows; world clocks, weather, tasks. Widget windows do not yet restore after restart. |
| Calendar | HTTPS ICS event listing. Recurrence expansion and timezone conversion are incomplete. |
| Controls | Default playback volume, active microphone mute, supported built-in display brightness. Wi-Fi, Bluetooth, night light, focus and power buttons open their Windows settings pages. |
| PC Deck | Opt-in HTTPS local server; desktop-approved pairing; pointer/click, media/volume, slide navigation and shelf downloads. Private-network adapter only. Browser certificate trust and a second-device test are still required. No phone keyboard/app-launcher implementation yet. |
| Web | WebView2 HTTPS drawer and pinned sites. Sites have their own cookies and privacy policies. |
| Streaming | Twitch chat drawer, user-provided YouTube chat links, OBS WebSocket recording-status query. Not a continuously updating OBS recording pill yet. |
| Agents | Reads explicitly configured local JSON status files. No automatic Codex/Claude integration. |
| Games | CPU/RAM strip, optional GPU performance counters, optional elevated DXGI present-event helper. DXGI present rate is not displayed-frame timing. Sensor temperatures are unavailable. Exclusive fullscreen is unsupported. |
| Desktop dock | Pinned app launcher dock. **Does not replace the Windows taskbar or mirror tray icons.** |
| Capture | Screenshots, delayed colour picker, MP4 screen recording at 20 fps with optional system/microphone mixing, camera mirror. Real audio devices and camera still need manual testing. |
| Windows notifications | **Aggregation of other apps' notifications is not implemented.** It requires packaged identity/capability and user consent. |

## Privacy and storage

No analytics or account. Clipboard is off by default. PC Deck is off at startup. Camera and microphone recording start only from their controls. Weather queries send the entered city to Open-Meteo; enabled lyrics send track information to LRCLIB. Calendar/web/chat access the addresses you choose.

Settings and local logs: `%LOCALAPPDATA%\GlassDock\Data`. Clipboard uses Windows account encryption. Preferences, including a private calendar URL if entered, are stored locally in a settings file. WebView2 has its own local browser data.

Screenshots: `Pictures\GlassDock`. Recordings: `Videos\GlassDock`.

Uninstall preserves personal settings and captures. The installer does not enable startup automatically, alter firewall rules, trust certificates, change privacy settings, or install sensor drivers. There is no automatic update service.

## PC Deck notes

PC and phone must be on the same private network. The preview creates a local self-signed HTTPS certificate and shows its fingerprint. The browser needs a trusted certificate setup; do not disable browser security. A QR pairing code expires after two minutes. Each phone must be approved on the PC. Disabling Deck revokes all sessions; sessions also expire after eight hours. A Windows firewall prompt or existing firewall rule may prevent connections. End-to-end phone use has not been verified.

## Validation

See `GlassDock-Verification.md` for checks actually performed. Features that require a phone, supported gaming/hardware events, OBS, camera permissions, or different audio devices are not certified by the automated tests.

## Source reference for notification limitation

[Microsoft: Notification listener capability and consent](https://learn.microsoft.com/en-us/windows/uwp/design/shell/tiles-and-notifications/notification-listener)


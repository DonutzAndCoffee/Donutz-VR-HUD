# Donutz VR HUD

A configurable **VR HUD / overlay panel system for OpenXR-based sim racing**, built to inject 2D overlay panels (web dashboards, images, telemetry text, panel highlights, etc.) directly into the OpenXR session of games such as **iRacing** — similar in spirit to OpenKneeboard.

The project consists of two cooperating components:

- **WPF configuration app** (`Donutz VR HUD.csproj`, .NET 10 / `net10.0-windows`) — lets you create, position, and configure overlay panels, and acts as the frame source (WebView2 web dashboards, window capture, images, HUD text, etc.).
- **Native OpenXR API layer** (`NativeLayer/`, C++) — a native DLL that hooks into the target application's OpenXR session (`xrCreateSession`, `xrEndFrame`, controller input, etc.) and renders the panels as OpenXR quad layers, since API layers can only be implemented as native code.

The two components communicate via a local **named pipe IPC channel** (panel transforms + D3D11 shared texture handles), defined in [`Shared/OverlayIpcContract.cs`](Shared/OverlayIpcContract.cs).

> **Note:** Parts of this project were developed with the assistance of GitHub Copilot (AI-assisted coding).

## Features

- Multiple independently configurable overlay **panels**, each with its own position, rotation, size, and source type:
  - Web dashboards (via WebView2/CEF)
  - Captured application windows
  - Static images
  - System indicator (Windows default microphone mute state)
  - HUD text
  - Panel highlight overlays
  - Test pattern (for calibration)
- Per-panel **head-locked** or **cockpit-fixed** placement, with optional opaque or alpha-blended background.
- Optionally show each non-visor panel only while the driver is in the car in iRacing. This reads iRacing's `IsOnTrackCar` live telemetry directly, including in the pits; no SimHub bridge is needed. The panel is hidden if telemetry is unavailable or stale, and its desktop preview is unaffected. Existing panels retain their previous behavior by default.
- Optional **iRacing peripheral spotter**: a soft, configurable edge shade indicates cars on either side using live iRacing spotter telemetry.
- Optional per-panel **3D housing**: a bezel/case that adapts to the panel size, with independently adjustable top, bottom, left and right thickness. Choose a logo image and place it at the top center or in any frame corner. Depth, display recess, color, roughness, metallic and corner size are also configurable. It is lit only by the sim's own rendered image, so it automatically gets dark at night or in tunnels.
- **VR controller interaction** (experimental): grab-and-move panels with the grip button and fine-nudge them with the thumbstick, using standard OpenXR actions — no SteamVR-specific SDK required, so it works with any OpenXR runtime.
- **Profiles** for saving/restoring different panel layouts per game or session.
- **SimHub** integration for telemetry data and optional per-housing LED effects on all four edges.
- Automatic detection of the active game/process.
- A system tray icon remains available while the app runs. Its menu can open the window or exit the app; the optional close-to-tray setting hides the window instead of exiting.
- Version display and GitHub release check at startup, with a manual retry and a link to the latest release downloads. The check contacts the public GitHub API and does not install updates automatically.
- English UI.
- Dark mode support (WPF-UI).

Demo Video: https://www.youtube.com/watch?v=1OoOyWGcSLQ


<img width="946" height="953" alt="image" src="https://github.com/user-attachments/assets/a9ae346d-7974-41b3-be7d-5a1b32d3ea4b" />

<img width="2560" height="1440" alt="Screenshot 2026-09-27 06-24-59" src="https://github.com/user-attachments/assets/6bccecb7-72d9-4066-8698-42a4f3346338" />

<img width="1444" height="361" alt="image" src="https://github.com/user-attachments/assets/a2bbcea6-cd5e-47bb-a094-b6852a79c5f6" />




## iRacing peripheral spotter

In the fixed **iRacing peripheral spotter** panel, enable the spotter and adjust its color, intensity and gradient width. **Blink warning** alternates between the configured intensity and a reduced shade; at 100% flicker strength the shade disappears between flashes. Speed is in flashes per second. Earlier flicker settings migrate to 100% strength; adjust it afterwards for a subtler pulse. The spotter is off by default, independent of regular panels and the visor, and saved globally rather than in profiles. With the overlay connected, **Preview both sides in VR** shows the effect without live traffic; the preview ends when disabled or the overlay stops. The indicator extends farther sideways while retaining the original gradient position, but its coverage still depends on the headset's field of view. Check the effect in the headset and adjust it before driving.

The spotter reads iRacing's `CarLeftRight` shared-memory telemetry directly; SimHub is not required. The left/right shade refers to the car's sides, but stays fixed to the headset when looking around. Clear/off, disconnected, invalid, busy or stale telemetry hides the warning; the status in settings distinguishes available data from unavailable or off. A missing warning does **not** prove the sides are clear. This is an aid, not a substitute for checking your surroundings. If the HUD stops responding, the updated native layer hides the transient indicator after one second. Update the HUD app and native layer together. Actual iRacing and headset testing is still needed.

## System panel

Select **System** as a panel source for a transparent microphone indicator. Green means the Windows default recording device is unmuted, red means muted, and amber with a question mark means the device status is unavailable. The default multimedia recording device is checked twice per second, including after device changes. This is the Windows device mute state, not an application's mute or push-to-talk state; no audio is recorded. Use a small square panel, disable **Black instead of transparency**, and position it in the cockpit. The usual panel visibility and profile settings also apply.

Enable **Show OpenXR CPU and GPU headroom** to display estimated application reserve against the runtime's predicted frame period. CPU time is the elapsed interval between return from `xrWaitFrame` and entry into the next `xrWaitFrame`; GPU time uses asynchronous D3D11 timestamp queries between `xrBeginFrame` and `xrEndFrame`, excluding HUD rendering. Reserve is `100 * (1 - time / predicted period)`, not iRacing CPU/GPU utilization. Green means at least 20%, amber 10–19%, and red under 10%, based on the rounded value; negative means the measurement exceeds the period. Gray `--` means unavailable or stale. CPU is suppressed when frame pipelining makes it unreliable; GPU requires D3D11 and valid completed queries. A live OpenXR session and matching app and native layer are required. The predicted period is not necessarily the actual application target under reprojection or frame-rate caps, and these values do not include compositor cost or prove a bottleneck. A wide panel leaves more room for the display.

## Panel preview

Expand a non-visor panel to see its actual web dashboard, captured window, image, or animated test pattern, even while the VR overlay is stopped. The housing is shown from the front, not with the VR renderer's 3D lighting, and reflects the independently configured bezel widths and logo placement. With housing enabled, its opening and LED strips fit the visible content, excluding transparent outer margins using the same alpha threshold as the VR renderer. The cropped screen retains its physical scale relative to the bezel; disabling housing shows the entire source again. Fully transparent frames fall back to the full source dimensions. Transparency inside the content uses a checkerboard unless **Black instead of transparency** is enabled. Preview sources run only while the preview is visible and are separate from VR sources; web dashboards therefore have a separate browser session.

LEDs show the real SimHub stream by default, including effects driven by SimHub test data or forced activations. Enable **Simulate RPM LEDs in preview** for an animated test without SimHub; it affects only the desktop preview, never LEDs in VR. Both modes use the panel's edge enables, channel ranges, reversal, strip width, shape, size, and brightness. Vertical strips run bottom to top, horizontal strips left to right, unless reversed. Without live packets for two seconds, preview LEDs turn off just like in VR. The status below the preview reports missing data, source failures, and receiver errors.

## 3D housing and world scale

If a stereo 3D housing looks distorted in depth, check the VR runtime's world-scale settings. In an iRacing test with SteamVR, a per-application world scale of **107%** caused visible distortion; setting it to **100%** resolved it. This is a tested workaround, not a requirement for every headset or runtime. The housing's **Render scale** setting controls image resolution and is unrelated to world scale.

Donutz VR HUD currently has no runtime-independent world-scale correction. OpenXR provides view poses but no standard world-scale value that the HUD can reliably use to compensate for differences between runtimes. Other runtimes, including Pimax Play, have not been verified for this issue; if a similar distortion occurs, check their scale settings if available and try their neutral/default setting.

The optional **React subtly to bumps and suspension** housing setting uses SimHub vertical acceleration (heave) to add adjustable vibration. Install or update the bundled SimHub bridge and enable it in SimHub. Motion requires active driving telemetry and is disabled by default for existing profiles.

## SimHub RPM LEDs

Enable **3D housing**, then **SimHub RPM LEDs** on a panel. LEDs can be enabled on each housing edge (top defaults to 16 LEDs). Mesh rendering is used while enabled; disabling LEDs restores the selected housing render mode. Existing profiles keep LEDs disabled.

The HUD does not calculate RPM effects itself. The bundled bridge uses SimHub's LED editor for effects and profiles:

1. In the HUD, open **SimHub LED bridge setup and status** in a panel's LED settings, or open global settings. If SimHub is not found automatically, choose its installation folder.
2. Close SimHub completely and click **Install / update bridge**. If Windows denies access, accept the administrator restart and click the button again. Only the bridge DLL is copied; no SimHub assemblies are replaced.
3. Start SimHub, enable **Donutz VR HUD LEDs** in Plugins, and configure its LED effects. The setup shows both the installed DLL version and whether valid LED data is currently arriving; an installed DLL alone does not mean the plugin is enabled. Data reception can be checked without connecting the overlay or starting a game.
4. In the HUD, enable the housing and desired edges, then connect the overlay. Start with **Start LED = 1**, **LED count = 16**.

Each edge selects a contiguous range from a shared **256-LED color stream**. LED count (1-64), start channel (1-based), and order are saved per edge; strip width, brightness, LED size and LED shape (round, rectangular or square) are shared by the housing. LED size scales each lens from 25% to 200% independently of strip spacing; at large sizes LEDs may overlap or extend beyond the bezel. The desktop preview and VR use the selected size and shape. Settings are saved with the panel/profile; existing profiles default to 100%. Ranges stop at channel 256. Multiple edges or panels can mirror a range or use separate ranges. Update the HUD app and native layer together for the size setting.

For developers and release packaging, first build `NativeLayer\NativeLayer.vcxproj` in Release x64 and `SimHubBridge\Donutz.SimHubLedBridge.csproj` in Release (the bridge requires the .NET Framework 4.8 targeting pack and an installed SimHub). For a non-default SimHub installation, pass `-p:SimHubDirectory="C:\Your\SimHub"`. Publish the HUD afterwards: it includes the native layer and the bridge in `SimHubBridge\Donutz.SimHubLedBridge.dll` next to the executable. Publishing fails if either component was not built; ordinary development builds without the bridge show a missing-package status instead.

The bridge sends full snapshots at approximately 30 Hz over **UDP 127.0.0.1:26741**; the HUD binds only to loopback. Missing/short effects clear unused channels. With no valid update for **2 seconds**, the native renderer switches emission off (also after SimHub or the HUD crashes), leaving the dark reflective lenses visible. Receiver/bind errors and malformed packets are reported in the HUD app log; sender errors appear in SimHub's log. Only one HUD instance can receive on this port.

Protocol v1: ASCII `DLED`, version byte `1`, reserved byte `0`, little-endian `uint16` color count (0-256), then exactly that many RGB byte triples. Bridge snapshots contain 256 colors; alpha is composited against black. Static strip configuration and dynamic colors use separate IPC messages, so animated effects do not rebuild housing meshes.

**Compatibility:** the bridge compiles against the installed SimHub LED engine (`RGBLedsDriver`), which is not part of SimHub's stable public plugin SDK. It was build-checked against the locally installed engine; future SimHub updates may require rebuilding/adapting the bridge. End-to-end testing in SimHub and an OpenXR headset is still required. Material presets/textures are not included.

## Repository layout

| Path | Description |
|---|---|
| `Donutz VR HUD.csproj` | WPF configuration UI and overlay frame sources (.NET 10) |
| `NativeLayer/` | Native C++ OpenXR API layer project (see [`NativeLayer/README.md`](NativeLayer/README.md) for build details) |
| `Shared/OverlayIpcContract.cs` | Shared IPC message contract between the WPF app and the native layer |
| `SimHubBridge/` | Optional .NET Framework 4.8 SimHub LED editor bridge (built separately) |
| `Sources/` | Overlay frame source implementations (web, image, HUD text, window capture, etc.) |
| `Settings/` | Persisted app settings, profiles, and panel configuration |
| `OpenXR/` | Managed-side OpenXR layer registration and IPC client |
| `OpenXR-SDK/` | Vendored Khronos OpenXR SDK (headers used by the native layer) |

## Installation (prebuilt release)

1. Install the [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) if not already present.
2. Download `DonutzVRHUD-v1.10.0-win-x64.zip` from the [Releases](https://github.com/DonutzAndCoffee/Donutz-VR-HUD/releases) page and extract it to a permanent folder (the OpenXR layer is registered from this location).
3. Start `Donutz VR HUD.exe` and use the layer registration button in the app to register the OpenXR API layer (requires administrator rights).
4. Start your OpenXR sim (e.g. iRacing) in VR.

When upgrading, close the HUD and your VR application, extract the complete new package, and register the layer from the new location. The v1.10 app and native layer use updated spotter, frame-metrics, housing, cockpit, and LED IPC formats and must be updated together. Follow the SimHub LED setup above to update the bridge for motion telemetry.

## Changelog

### v1.8.0
- Choose round, rectangular or square LEDs and adjust their size from 25% to 200% in VR and the desktop preview. Existing profiles retain round LEDs at 100%.
- Optionally animate the housing with adjustable suspension vibration using SimHub vertical acceleration. Update the bundled SimHub bridge and enable it for telemetry.
- Update the app and native layer together because housing and LED IPC formats changed. Real SimHub and headset testing remains necessary.

### v1.7.1
- Make display-plane Stereo 3D the recommended housing mode and default, improving dashboard alignment compared with the earlier head-facing stereo mode.
- Offer only Stereo 3D (recommended) and Mesh. Keep experimental and legacy renderers in the code; saved experimental/projection/head-facing stereo modes migrate to the recommended mode, and legacy Quads migrate to Mesh.
- Support independent bezel widths and housing logos in VR and desktop previews.
- Prioritize edit helpers, including the shortcut HUD, when the OpenXR layer budget is tight.
- Document the tested SteamVR world-scale workaround: use 100% if a scaled world causes housing depth distortion. No automatic world-scale compensation is provided.
- Update the app and native OpenXR layer together: the housing IPC format has changed.

### v1.7.0
- Add a recommended true-stereo housing projection mode with a sharp, separate dashboard, while retaining the compositor-stabilized stereo mode for comparison.
- Live desktop previews for web dashboards, captured windows, images and test patterns, without starting the VR overlay; helmet visors remain excluded.
- Preview actual SimHub LED effects and test data, or enable a preview-only animated RPM simulation without SimHub.
- Automatically fit preview housings and LED strips to visible content, ignoring transparent outer margins using the native renderer's alpha threshold.
- Correct LED edge placement, channel direction, reversal, brightness and the two-second live-data timeout in previews.
- Repair Windows capture interop and keep the capture context alive across frames; release preview resources when hidden.

### v1.6.2
- Show the installed version and check GitHub for new releases, with a manual retry and download link.
- Add an optional experimental stereo 3D housing mode while retaining the existing mesh and quad modes. The automated D3D11 test does not replace testing with a real VR runtime.
- Improve VR controller interaction and housing rendering, including layer-budget and fallback handling.

### v1.6.1
- Added a per-panel display recess setting (0–20 mm, default 3 mm) for the 3D housing.
- LED colors now render without ambient reflections, keeping fast color transitions such as red/blue flashing distinct.

### v1.6.0
- Optional SimHub-driven LEDs on the top, bottom, left and right housing edges, with separate channel ranges and order per edge and per panel.
- SimHub bridge bundled with the app, with installation, update and live-data status in the UI. SimHub LED effects and car-specific panel profiles remain independently configurable.
- OpenXR layer registration moved to the top of global settings; controller fine-tuning is collapsed by default.
- LED data goes dark after two seconds without updates. The bridge uses SimHub's internal LED engine; compatibility may change with SimHub updates.

### v1.5.0
- New optional per-panel 3D housing: bezel/case around the panel with configurable bezel width, depth, color, roughness, metallic and corner size (mm). The display sits 1 mm recessed behind the bezel; the panel content stays fully sharp.
- Housing lighting follows the sim's own rendered image (gets darker at night or in tunnels).
- Housing render mode per panel (current selection): "Stereo 3D" (recommended; housing and dashboard on per-eye quads lying in the display plane) or "Mesh" (stable housing quads). Experimental stereo diagnostics, legacy "Quads", the earlier head-facing stereo quads and a true per-eye projection mode remain in the native code but are not selectable; the projection mode was misplaced and jittery in testing on SteamVR. Housing profiles (Flat, Rounded, Chamfered; custom profiles in `%LocalAppData%\Donutz VR HUD\housing-profiles.json`) and render scale of 50–100 % are supported.
- Housing layers are dropped automatically if the runtime's layer limit would be exceeded; panels themselves stay visible.
- Robustness: if the VR runtime rejects a frame because of too many layers, the HUD falls back to the sim's own layers instead of freezing the headset.

### v1.4.0
- Helmet visor can now be opened/closed with a short animation (wheel button or "Toggle visor"); when open, the raised lower glass edge stays visible at the top of the view.
- More realistic visor: polished lower glass edge with light reflection, padded helmet eyeport framing the view, slight fog at the lower edge.
- New visor settings: open angle (default 58°) and edge curve.
- Visor configuration reorganized into groups (Glass, Sun strip, Wear & dirt, Fit, Open visor, Strip lettering) with value read-outs and detailed tooltips for every option; panel position/size fields are hidden for helmet visors.

### v1.3.0
- Web dashboard URL field now offers a dropdown of locally installed SimHub dashboards (read from SimHub's DashTemplates folder), so URLs no longer need to be copied manually.

### v1.2.0
- Added native helmet visor rendering (procedural visor drawn by the OpenXR layer as a projection layer).
- Added visor controls, presets and helmet library persistence in the app.
- Cycle visors with the VR controller thumbstick in edit mode.
- Updated edit-mode labels and localization.

### v1.1.0
- Fixed overlay reconnect after restarting the app or the game, and panel interactivity after reconnect.
- Improved panel grab handling and hit cursor visuals for VR controller interaction.
- Added close-to-tray window behavior.
- Documented OpenComposite setup for OpenVR-only sims (Assetto Corsa, AMS2, ...).
- Localized overlay status messages.

### v1.0.0
- Initial release.

## Getting started (building from source)

### Prerequisites

- Visual Studio 2026 with:
  - **.NET desktop development** workload (for the WPF app, targets .NET 10)
  - **Desktop development with C++** workload (for the native OpenXR layer)
- A VR headset/runtime supporting OpenXR (e.g. SteamVR).
- iRacing (or another OpenXR-based sim) for in-game testing.

### Build

1. Open `Donutz VR HUD.slnx` in Visual Studio.
2. Build the `Donutz VR HUD` (WPF) project — this is the configuration UI.
3. Build `NativeLayer\NativeLayer.vcxproj` for `x64` (Debug or Release, matching your WPF build configuration) — this produces the OpenXR API layer DLL and its manifest.
4. Register the native layer as an implicit OpenXR API layer using [`NativeLayer/register-dev-layer.ps1`](NativeLayer/register-dev-layer.ps1), which points the registry at the generated `XR_APILAYER_DONUTZ_vrhud.json` manifest.

> **Note:** the native layer's manifest path must match the build configuration (Debug vs. Release) currently registered in the registry, otherwise the game will load a stale DLL.

### Run

1. Launch the `Donutz VR HUD` WPF app to configure your overlay panels (source, position, size, etc.) and save a profile.
2. Start iRacing (or another OpenXR title) with the layer registered — the native layer will pick up panel updates from the WPF app over the IPC channel and render them as quad layers in the VR session.

Enable automatic profile loading and saving in the Profiles section. With SimHub's web server running, the HUD tracks the detected game and car independently of the selected profile. On a car change or sim exit, automatic saving updates the exact game/car profile or creates one; a fallback or another car's profile is not overwritten. If SimHub has not reported both a game and a car, saving is skipped and reported. A temporary SimHub connection failure does not count as a sim exit. Check the profile status and application log if saving fails.

### Using OpenVR-only sims (Assetto Corsa, AMS2, …) via OpenComposite

Some sims (e.g. the original **Assetto Corsa** or **Automobilista 2**) only support OpenVR/SteamVR. Because Donutz VR HUD is an OpenXR API layer, it isn't loaded by these games directly. Use [OpenComposite](https://gitlab.com/znixian/OpenOVR) to translate OpenVR to OpenXR, and the layer then works as usual:

1. Install OpenComposite, either system-wide with the **OpenComposite Switcher** ("Switch to OpenComposite") or per game by replacing `openvr_api.dll` in the game folder.
2. Make sure your headset's OpenXR runtime (Meta/Oculus, WMR, Pimax, Virtual Desktop, SteamVR, …) is set as the active OpenXR runtime.
3. Start the Donutz VR HUD app, then launch the game in VR mode.
4. If the panels don't show up, check `%ProgramData%\DonutzVrHud\DonutzVrHudLayer.log` to see whether the layer was loaded.

Telemetry and auto-profile game detection for these sims work through SimHub. For process-based auto-loading, set the profile's game process name, e.g.:

| Sim | Process name |
|---|---|
| iRacing | `iRacingSim64DX11` |
| Assetto Corsa | `acs` |
| Automobilista 2 | `AMS2AVX` (or `AMS2`) |

## Third-party components & licenses

This project builds on several open-source components, each under its own license. If you distribute binaries built from this repository (e.g. installers, releases), make sure to include attribution/license texts for at least the following:

### Managed (NuGet) dependencies

| Package | License |
|---|---|
| [CefSharp.OffScreen.NETCore](https://github.com/cefsharp/CefSharp) (Chromium Embedded Framework) | BSD-3-Clause (CefSharp) / BSD (Chromium/CEF) |
| [Silk.NET.\*](https://github.com/dotnet/Silk.NET) (OpenXR, Direct3D11, DXGI, Core, OpenXR.Extensions.KHR) | MIT |
| [OpenXR.Loader](https://www.nuget.org/packages/OpenXR.Loader) | Apache-2.0 |
| [SharpDX.DirectInput](https://github.com/sharpdx/SharpDX) | MIT |
| [WPF-UI](https://github.com/lepoco/wpfui) | MIT |

### Vendored native components (`OpenXR-SDK/`)

The `OpenXR-SDK/` directory is a vendored copy of the [Khronos OpenXR-SDK](https://github.com/KhronosGroup/OpenXR-SDK), which itself bundles third-party sources. See `OpenXR-SDK/LICENSE` and `OpenXR-SDK/LICENSES/` for the full set (Apache-2.0, MIT, BSD-3-Clause, Khronos Free Use License, Unlicense, etc.), including:

- OpenXR loader/headers — Apache-2.0 / MIT (Khronos Group)
- [jsoncpp](https://github.com/open-source-parsers/jsoncpp) (`OpenXR-SDK/src/external/jsoncpp/`) — MIT (public-domain-equivalent)
- [jnipp](https://github.com/mitchdowd/jnipp) (`OpenXR-SDK/src/external/jnipp/`) — MIT
- [android-jni-wrappers](OpenXR-SDK/src/external/android-jni-wrappers/) — Apache-2.0
- [sanitizers-cmake](https://github.com/arsenm/sanitizers-cmake) (`OpenXR-SDK/src/external/sanitizers-cmake/`) — MIT

### Recommendation

Since several of these licenses (BSD-3-Clause, MIT, Apache-2.0) require reproducing the copyright/license notice when redistributing binaries, consider adding a `THIRD-PARTY-NOTICES.txt` (or similar) to release artifacts that consolidates the notices above, and/or generating one automatically via `dotnet-project-licenses` or a NuGet license-report tool as part of the release process.

## License

The Donutz VR HUD source code (WPF app and `NativeLayer/`) is licensed under **[CC BY-NC 4.0](LICENSE)** (Attribution – NonCommercial): you're free to use, modify, and share it with credit to the original author, but **commercial use is not permitted**. Vendored/dependency components retain their own licenses as listed above.

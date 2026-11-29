# CameraDock

**Development branch: software crop/zoom prototype.** The released v1.0.0 installer below does not provide software zoom. This branch adds a native processing component and tray controls, but the component is **not installed in the physical camera pipeline**. See the [feasibility report](docs/software-zoom-feasibility.md) for tested behavior and the signing/integration blockers. No zoom-enabled replacement release has been published.

A small Windows 11 system tray panel for your existing webcam and microphone. Click the mint camera icon beside the clock to open it. Windows may initially put the icon under the tray's **^** menu.

**[Download the Windows installer](https://github.com/Tech-Savant20/CameraDock/releases/latest/download/CameraDock-Setup-1.0.0-win-x64.exe)** · [All releases and portable ZIP](https://github.com/Tech-Savant20/CameraDock/releases/latest)

## Use

Run `CameraDock.exe` from the release folder. The app opens its panel on first launch. Escape, the close button, or clicking outside hides it to the tray. Right-click the tray icon for settings shortcuts or Quit. Running the app again opens the existing instance.

- Select a camera to see the effects and framing controls its driver exposes.
- **Background blur** changes the driver's native effect and saves a Windows camera default. It is available only on cameras that expose the standard background-segmentation property. Individual calling apps can override the default.
- **Zoom, pan, and tilt** change the camera's own controls where supported. Reset framing restores the driver-reported defaults. These settings are read back after changes; persistence between camera sessions depends on the driver.
- **Open preview** shows a live image without recording. Closing the preview, hiding the panel, switching cameras, and quitting release its capture resources. Short capability checks can briefly light the camera indicator.
- **Noise reduction** reports effects exposed for the selected microphone's communications processing mode. **Manage in sound settings** opens Windows, where you can select that microphone and check its enhancements or manufacturer settings. CameraDock does not claim to globally switch microphone processing from a stream-specific API.
- **Refresh** detects newly connected devices and rereads settings. Settings are also reread whenever you open the panel.
- **Launch at sign-in** is optional and off by default. It starts the app quietly in the tray.

There is no virtual camera or microphone, software blur, audio forwarding, custom driver, cloud processing, or recording. Keep selecting your original devices in other apps. Supported effects depend on the hardware, driver, and receiving app. Exam software compatibility and permission to use effects must be checked with that exam provider.

## Install or run portably

The release is self-contained for **Windows 11 22H2 or newer, x64** and needs no separately installed .NET runtime.

Download **CameraDock-Setup-1.0.0-win-x64.exe** from [GitHub Releases](https://github.com/Tech-Savant20/CameraDock/releases/latest) and double-click it. The wizard installs for your Windows account, adds a Start menu shortcut, offers a desktop shortcut, and registers an uninstaller in **Settings → Apps → Installed apps**. Administrator access is not required. Launch at sign-in is off until you enable it in the app.

The installer is currently unsigned, so Windows may display a publisher or reputation warning. Release downloads include `SHA256SUMS.txt` for file verification.

Alternatively, extract the portable ZIP and run `CameraDock.exe`. The ZIP also includes an optional PowerShell shortcut installer:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

The installer copies the executable to `%LOCALAPPDATA%\Programs\CameraDock`. It does not enable sign-in startup automatically. You can also run the executable directly, or pin its shortcut to the taskbar; its controls live in the system tray.

To remove a setup installation, quit CameraDock from its tray menu, then uninstall it through Windows Installed apps. The uninstaller removes its sign-in entry if it points at that installation and preserves preferences in `%LOCALAPPDATA%\CameraDock\preferences.json`. For a portable or PowerShell installation, disable launch at sign-in, quit, and delete its folder and shortcuts.

## Build and validate

Install the .NET 10 SDK, then run from the repository root:

```powershell
.\scripts\build.ps1 -Installer
```

The script prefers a project-local SDK at `.tools\dotnet` if present. It runs eight camera property/range checks and eight UI integration scenarios, then publishes the self-contained app and builds the EXE installer. It bootstraps a pinned, checksum-verified Inno Setup compiler if needed. Use `-Publish` instead for just the portable app and ZIP. Outputs are in `artifacts`, with SHA-256 hashes for release assets.

For the experimental native crop component, install Visual Studio C++ Build Tools and the Windows SDK, then run `scripts/build-native.ps1`. Its harness loads the DLL directly into its own test process; it does not register COM components or modify a camera driver. Run `scripts/test-driver-package.ps1` for the WDK INF and catalog checks; it downloads a pinned, checksum-verified Microsoft WDK package and generates an unsigned catalog. Run `scripts/inspect-camera-driver.ps1` and `scripts/driver-preflight.ps1` for read-only feasibility checks. The extension package passes the WDK checks but is unsigned and has not been installation-tested. The release workflow is gated until signed live-camera integration and rollback are validated.

GitHub Actions tests builds on pushes and pull requests. To publish a future release, update the project version, release notes, and download filename, then push a matching `v` tag (for example `v1.0.1`). The release workflow builds and uploads the installer, portable ZIP, and checksums.

`scripts/test-installer.ps1` tests per-user installation, bundled-runtime launch, reinstall, and uninstall on a clean Windows account. It changes the account's CameraDock installation and shortcuts. Use `-KeepInstalled` to restore the installation after testing when running on a development PC. Both workflows run this installer check before uploading downloads.

The UI scenarios use fake devices to verify supported/unsupported capabilities, explicit writes, rejected changes, access errors, camera switching, reset, preview release, and disconnection. They do not alter real device settings or your app preferences.

Optional real-device checks, from the release folder:

```powershell
.\CameraDock.exe --diagnose --output diagnostics.json
.\CameraDock.exe --diagnose --verify-preview --output diagnostics.json
.\CameraDock.exe --smoke-test --output panel.png
```

Diagnostics read capabilities and saved defaults without modifying them. `--verify-preview` additionally waits for a frame, stops capture, and confirms the camera can reopen; it saves no camera images. `--smoke-test` renders the panel UI without starting preview or changing device settings.

## Implementation

WPF and Windows Forms `NotifyIcon` provide the panel and tray integration. `MediaCapture`/`MediaFrameReader` handle camera access and preview. Standard KS extended camera properties control native blur, and `IMFCameraConfigurationManager` preserves Windows blur defaults without clearing other saved controls. `AudioCaptureEffectsManager` inspects microphone communications effects. Native camera work runs away from the UI thread and is serialized with preview operations.

No manufacturer-specific private interfaces are used. Additional OEM effects can be managed through the Windows settings links. Native blur writes require compatible hardware for end-to-end validation; the current integrated camera cannot exercise that path.

API references: [camera companion apps and persisted defaults](https://learn.microsoft.com/en-us/windows-hardware/drivers/stream/camera-companion-apps), [Windows Studio Effects](https://learn.microsoft.com/en-us/windows/apps/develop/windows-integration/studio-effects), [Microsoft's camera control sample](https://github.com/microsoft/Windows-Camera/tree/master/Samples/WindowsStudio), and [audio capture effects](https://learn.microsoft.com/en-us/uwp/api/windows.media.effects.audiocaptureeffectsmanager).

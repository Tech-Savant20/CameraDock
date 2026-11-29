# Original-camera software zoom: prototype results

The crop/zoom component works in an isolated native test harness, and its package now passes the WDK INF and catalog-generation checks. **Software zoom has not been enabled in the physical camera pipeline.** Receiving apps still get the original camera image. This is an experimental implementation, not a completed zoom-enabled release or a cropped-preview workaround.

**Current user instruction: retain the original camera drivers and stop driver changes.** The original driver and all three processing-chain entries match the pre-trial snapshot, the experimental package/trust/watchdog have been removed, and capture/reopen succeeds after the laptop restart. Driver trials are disabled in `driver/validation.json` and blocked in both the controller and direct administrator helper. The desktop test shortcut has been removed. Do not resume driver installation or camera-pipeline changes without a new explicit user request. The source and driver backups are retained.

Restoration verification compared the published OEM INF and all 14 files in the exported original driver package against the installed original package: every SHA-256 matched. The three original processing chains also retain their `REG_MULTI_SZ` type. This verification performed reads only; no original driver was reinstalled, replaced, removed, or restarted.

## Implemented

- Native C++ Device MFT DLL, activated by a COM class factory, with the required camera-transform, event, control, allocator, shutdown, and real-time interfaces.
- 1×–4× CPU crop/rescale for NV12, YUY2, and RGB32/BGRA. Position uses normalized horizontal and vertical values from 0 to 1. At 1×, the original sample passes through unchanged. Reset restores the full frame.
- Matching output dimensions, sample timestamps, duration, flags, and sample attributes. Even crop boundaries preserve chroma alignment. This prototype uses nearest-neighbour sampling; it does not recover image detail lost through enlargement.
- Stream IDs and upstream attributes/types are retained. Non-camera controls are forwarded upstream. Type/state negotiation uses Device Transform Manager events. Each stream holds at most one output sample; flush and shutdown discard queued samples.
- Device-scoped KS control contract shared by the native extension and C# app. The companion uses the existing Windows camera access path rather than a global pipe or writable shared file.
- A visible software-zoom slider, preview drag positioning, full-frame reset, extension detection, state readback, per-camera preferences, and Windows custom-control default persistence. Without the extension, the controls are disabled and explain why. Windows default persistence for this custom property remains unverified on a live installed extension.
- A device-specific extension INF that appends CameraDock after the existing components, plus read-only inventory and preflight scripts. The INF passes the WDK checks. Separate, explicit laptop-trial scripts have installed and removed a temporary test-signed copy; live streaming through the extension remains unsuccessful.

## Findings on the target laptop

| Item | Observed result |
| --- | --- |
| Camera | USB `VID_04F2&PID_B7B8&MI_00`, Integrated Camera |
| Driver | SunplusIT 5.0.18.267, using the `usbvideo` service |
| Windows | Build 26200 |
| Processing chain | Microsoft platform DMFT → SunplusIT DMFT → Lenovo `LnvDmft64.dll` |
| Chain coverage | The same three entries occur on the video-camera, video, and capture interfaces |
| Formats | NV12 up to 1280×720 at 30 fps; YUY2 up to 1280×720 at 10 fps, with smaller formats also available |
| Current CameraDock extension | Not present |
| Available private code-signing identities | None found in the current user's certificate store |

The earlier class-key inspection missed the OEM chain because its registration is on the **device interfaces**. The new inventory examines those locations. The extension draft retains all three existing entries and adds a fourth; the preflight refuses a different device, base-driver version, or chain.

Windows 11 22H2 and later support up to four chained DMFTs. Windows 24H2 and later require the newer device COM registration directives used in the draft, so the extension package targets build 26100 and later. These are platform mechanisms intended for device-specific camera processing, not a universal installer for every webcam. [Device MFT design](https://learn.microsoft.com/en-us/windows-hardware/drivers/stream/dmft-design), [AddComServer](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/inf-addcomserver-directive).

## Validation completed

Run these from the repository root:

```powershell
.\scripts\build-native.ps1
.\scripts\test-driver-package.ps1
.\.tools\dotnet\dotnet.exe run --project tests/CameraDock.Checks -c Release
.\.tools\dotnet\dotnet.exe run --project tests/CameraDock.UiChecks -c Release -p:Platform=x64
.\scripts\inspect-camera-driver.ps1
.\scripts\driver-preflight.ps1
```

The native harness loads the actual DLL without registering it. It checks identity, 2× center crop, 4× edge crop, reset, invalid settings and buffer sizes, chroma pairing, COM activation and interfaces, non-contiguous stream IDs, input-state negotiation, sample metadata, backpressure, OEM property forwarding, flush, shutdown, and COM object cleanup. It also processes NV12 through a padded Windows 2D buffer and YUY2 through a linear buffer using the actual DLL.

The measured 1280×720 NV12 kernel time was approximately **2.5 ms/frame** on this laptop. This excludes capture, scheduling, copying by the surrounding stack, and presentation; it is not an end-to-end frame-rate guarantee.

Nine managed checks cover native wire contracts, range handling, invalid data, and preservation of a camera error's failing operation and original HRESULT. Eight UI scenarios cover unsupported controls, access errors, device switching, rejected writes, reset, preview release, extension detection, software-zoom readback, per-camera persistence, and disconnection. The UI's installed-extension path uses fake devices; it does not establish live driver compatibility.

Real-camera diagnostics confirmed the formats above, received a live preview frame, closed the preview, and reopened the device successfully. They did **not** run the new DLL inside that camera's pipeline or save camera images. Logs and device inventory are under ignored `artifacts/` files.

## Gates still open

### Laptop trial on 2026-11-29

The user approved testing on the physical laptop. A temporary, locally test-signed extension was installed through an elevated helper while preserving the three original processing components. A SYSTEM rollback watchdog was registered before installation. No boot-security or signature-enforcement settings were changed.

The package installed successfully as `oem110.inf`, but camera initialization failed with **`0x80004002` / "No such interface supported"** before zoom could be exercised. The helper restored the three original interface chains, removed the test package and temporary machine trust, and restarted the camera. Post-rollback capture delivered a frame, stopped, and reopened successfully. Independent checks confirmed the package, current-user signing identity, machine trust certificates, and rollback task were removed.

An in-process probe of the installed Lenovo component (`LnvDmft64.dll`) confirmed it exposes `IMFDeviceTransform` and `IKsControl` but **does not expose `IMFTransform`**. The extension previously required that optional classic interface during initialization. A device-transform-only upstream regression reproduced the exact failure against the real CameraDock DLL. Initialization now prefers `IMFDeviceTransform` and falls back to `IMFTransform` for legacy sources. The regression, existing native tests, and package checks pass after this change. **The corrected DLL has not yet completed another live laptop trial.**

The desktop **CameraDock Camera Test** shortcut runs `scripts/test-camera-on-laptop.ps1 -LiveLaptopTest -ShowAdminWindow`. It prepares a new signed test copy from the latest built DLL, requires Windows administrator confirmation, backs up the base driver and original chain, runs the diagnostic, and attempts rollback in `finally`. The SYSTEM watchdog provides an additional recovery attempt if the helper hangs. These scripts are experimental, require an explicit local-test switch, and refuse overlapping controller runs. The trial diagnostic does not save camera images or write crop defaults; successful control readback and frame delivery alone are not treated as visual or cross-application verification.

Subsequent laptop trials repeatedly returned **3010 (system restart required)** when restarting the device, before the corrected zoom code could be exercised. The one-session trial then removed the extension, so it could not progress into testing through that restart. Local driver trials are now **paused in `driver/validation.json`**, and the desktop launcher refuses another installation. Repeating the same install/rollback cycle is not a useful test.

The latest trial restored configuration with no recorded cleanup errors, removed the extension and temporary trust, and left no watchdog task. A fresh independent camera check after removal received a frame, closed preview, and reopened the camera **without another laptop restart**. The report's reboot-required flag therefore must not be mistaken for proof that the original camera remains unusable. The helper now records accepted reboot-required operations separately from errors, stops further device restarts once Windows requests a reboot, and distinguishes restored configuration from runtime recovery. A baseline streaming check also blocks trials when the original camera is already unhealthy.

Before resuming local trials, investigate whether capture/device lifetime is preventing an in-place restart and design a bounded recovery-tested restart/resume path if needed. Do not enable the launcher solely because the laptop has rebooted or the normal camera is healthy. The native interface fix remains covered by regression tests; its live behavior is still unverified.

Follow-up investigation found a concrete workflow error in the existing logs. SetupAPI recorded that each package installation had **already restarted the device successfully**. The helper then explicitly ran `/restart-device` again. Kernel-PnP event 225 identified the `CameraMonitor` service host as vetoing that extra restart because it held an outstanding device handle. The explicit restart after install and both explicit restarts around uninstall have now been removed. Package installation/removal own reconfiguration; the helper consumes their return values directly and still handles a genuine installer-requested reboot without claiming the camera is operational.

`tests/CameraDock.PowerShellChecks/TrialWorkflow.Tests.ps1` failed against the previous helper with three redundant restart calls, then passed after removal. It also exercises the real PnP wrapper against a fake native-command boundary to check success, reboot-required success, and actual failure without touching a device. CI now runs these checks. This corrects the demonstrated redundant-restart bug; the revised live workflow and the native zoom feature still need a controlled laptop test. No service was stopped, driver installed, or reboot requested during this investigation.

The corrected workflow, native harness, WDK checks, application build, and installer checks subsequently passed on a [clean Windows CI runner](https://github.com/Tech-Savant20/CameraDock/actions/runs/46247962848). The local desktop launcher was then re-enabled for one controlled trial using the corrected workflow. That readiness was not a live zoom pass: receiving-app behavior, visual cropping, and full working-path rollback remain unverified, and the public release gate is still closed.

The subsequent trial at 15:07 on 2026-11-29 installed the package successfully and reached the camera diagnostic without a redundant device restart. Camera access then failed with **`0x80004003` / "Invalid pointer"**, before zoom controls or frame delivery could be tested. This is a new, unresolved failure; it does not establish which native call rejected a pointer. The earlier interface correction has therefore not established working live initialization.

Rollback restored all three original interface chains, deleted the test package, and removed the temporary certificates and watchdog. Package removal returned **3010**, and independent checks at 15:09 and 15:11 still reported **`0xC00D7167` / "We need to reboot the machine"**. Configuration cleanup succeeded, but camera runtime recovery has not yet been confirmed for this latest trial. A laptop restart is required by the current camera check. Local trials are paused again, including after a restart, pending diagnosis of the pointer failure. Do not repeat installation as a diagnostic substitute.

After the laptop restarted at 16:56 on 2026-11-29, the 16:59 recovery diagnostic received a live frame, stopped preview, and reopened the original camera successfully. Independent checks confirmed all three original chains, no remaining trial package, no temporary signing/trust certificates, and no watchdog task. The original camera has recovered. Local trials remain paused because recovery does not resolve the extension's pointer failure; software zoom is still unverified.

Follow-up offline investigation did not reproduce the pointer failure. The OEM interface probe now also reports stream counts and stream-ID query results before initialization; both OEM components reported zero streams at that point and accepted zero-length queries with either a non-null or null input array. This narrow probe does not recreate the initialized pipeline or establish the live failure's cause. No pointer-handling change was made to the native transform on this evidence.

The old diagnostic report discarded the failing operation and exception stack, so the recorded live error does not distinguish `MediaCapture.InitializeAsync` from later capability/default queries. New reports include `FailedAt` and `Detail` alongside the original HRESULT, with separate context for camera initialization, each capability/default read, preview steps, and software-zoom trial errors. An exception-preservation regression first failed because the operation was missing, then passed after annotation was added. The application build, nine managed checks, eight UI checks, native harness, WDK package checks, and fresh original-camera capture/reopen check passed. These are diagnostic improvements, not a fix for the live pointer failure; local driver trials remain paused. No driver was installed during this investigation.

On 2026-11-29, Microsoft WDK package **10.0.26100.6584** was obtained from NuGet and verified with `dotnet nuget verify --all`. A checksum-pinned bootstrap now makes the checks repeatable without installing the WDK system-wide.

| Package test | Result |
| --- | --- |
| `InfVerif /w /v` (Windows Driver INF rules) | Passed |
| `InfVerif /h /v` (signature-requirements INF rules) | Passed; this is not WHQL certification |
| `Inf2Cat /os:10_GE_X64,10_25H2_X64` | Passed with no errors or warnings; generated a catalog for Windows 11 24H2 and 25H2 |
| Evidence matches current INF, DLL, catalog hashes | Passed |
| Changed-catalog negative test | Passed: stale evidence was rejected |
| Native harness rerun | Passed; 720p NV12 kernel approximately 3.5 ms/frame during this run |
| Real-camera preview, close, and reopen | Passed; CameraDock extension still absent |

The logs and hash-bound evidence are in `artifacts/infverif-windows.log`, `artifacts/infverif-signing.log`, `artifacts/inf2cat.log`, and `artifacts/driver/wdk-validation.json`. The source summary in `driver/validation.json` is descriptive; the preflight checks the actual evidence and current file hashes. GitHub CI also runs these package checks.

The ordinary generated catalog and native DLL remain **unsigned**; the separate laptop trial creates and removes a short-lived test-signing identity. Local test-package installation and failure rollback have now been exercised. Physical-pipeline initialization with the corrected DLL, visual cropping, cross-application zoom, and rollback after successful streaming remain unverified. Catalog generation does not sign a package or establish that Windows will load it. Production distribution and any additional secure-capture signing requirements remain open. [Driver package components](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/components-of-a-driver-package), [driver signing options](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings).

Before live installation or public distribution:

1. With the INF/catalog checks now passing, confirm device-isolated COM registration and compatible signing for the hosting process. Produce the signed DLL/catalog package and verify its trusted signature and catalog membership.
2. In an isolated Windows test environment, snapshot the base package, exact interface registry values and types, and device configuration. Test install and removal of only the CameraDock extension. Establish whether removal restores the original chain automatically; if not, validate reapplying the original base package and restoring the saved values. Do not assume uninstall alone restores OEM registry values.
3. Validate physical-camera loading, restarts, resolution changes, multiple streams, Windows Camera, and browser capture. Both receiving apps must select the **original camera identity** and show the changed field of view. Preview-only cropping is not a pass.
4. Verify live default persistence, active-session control, concurrent access, sleep/resume, and disconnect recovery. Test rendering quality and end-to-end performance across the exposed formats.
5. Verify rollback restores all three OEM/Microsoft components and the original feed, then record evidence in `driver/validation.json`. Only then remove the release gate and build a replacement installer.

The temporary laptop trial did install and remove a camera extension and restart the camera. Temporary certificate trust was removed after testing. No boot-policy or driver-signature-enforcement setting was changed. The installed/public v1.0.0 application was not replaced. Exam-app compatibility is untested and cannot be inferred from retaining the camera's name or identity.

![Deadzone. From center to full tilt.](assets/brand/banner.png)

# Deadzone 2.1.2 · Local test build

Deadzone helps you tune thumbsticks on Windows. Compare raw and corrected movement, then send each controller’s adjusted input to its own virtual Xbox Series X|S controller. The app reads input with SDL3 and creates virtual output with HIDMaestro.

**Testing two controllers?** Use the local 2.1.2 build or [build it from this source](#build-and-test). Each controller has its own saved settings, idle timer and output switch. The public 2.1.0 downloads below support one active controller at a time.

## Stable downloads · 2.1.0 for Windows x64

[Setup wizard](https://github.com/waynepopi/redeadzone/releases/download/v2.1.0/Deadzone-v2.1.0-Setup.exe) · [Standalone ZIP](https://github.com/waynepopi/redeadzone/releases/download/v2.1.0/Deadzone-v2.1.0-win-x64.zip) · [SHA-256 checksums](https://github.com/waynepopi/redeadzone/releases/download/v2.1.0/SHA256SUMS.txt) · [Release notes](https://github.com/waynepopi/redeadzone/releases/tag/v2.1.0)

Both 2.1.0 packages include the .NET runtime. The setup wizard also offers HidHide as an optional driver. In 2.1.0 switching controllers stops output. Check the preview after reconnecting identical controllers because the older build can confuse them.

## Test two controllers with 2.1.2

Close any running copy of Deadzone. Both versions share `%LOCALAPPDATA%\Deadzone\settings.json`. Back up that file first if you want to restore your original settings later.

1. Extract the entire local `Deadzone-v2.1.2-win-x64.zip` to a separate folder. Launch **Deadzone.exe** and check that **Settings** shows 2.1.2.
2. Connect both controllers before starting output. Open the controller menu and choose the first profile. If you see **Identify pad**, select it, release **A**, then press **A** on the intended controller. A held button or a press on an already assigned pad won’t claim another profile. Repeat for the second pad if prompted.
3. Move one stick at a time. Check the preview for each pad and set different inner zones, for example 5% on one and 12% on the other. Switch between them to verify that each keeps its values.
4. Turn on **Auto-adjust inner** for one pad. Leave it untouched for eight seconds while playing on the other. At the default wait time, the resting pad should start calibrating. Its **Active inner** value rises only if drift warrants it.
5. To test in a game, select **Start output** for each pad separately. Switching the menu changes the preview and controls while both outputs keep running. **Stop output** affects the selected pad.
6. Unplug one pad. Its output stops while the other keeps working. Reconnect the pad, identify it again if prompted and check its settings. **Output starts off after every reconnect.** Start it again when ready.

Some XInput connections give Deadzone too little information to distinguish a newly connected physical pad from a virtual output. If discovery is deferred, stop output on **all** pads, wait a few seconds and refresh the controller list. Identify the reconnected pad if prompted, then restart the outputs you want.

### Performance in 2.1.2

Connected pads keep the same input polling interval. Each change to a corrected stick, trigger, button or D-pad goes to the virtual controller on the poll that detects it. If the entire corrected state stays the same, Deadzone refreshes it every 100 ms. Small movements inside a dead zone still reach the raw preview and drift calibration.

Minimizing the window or hiding it in the tray suspends preview updates. Input, drift monitoring and active outputs continue. Restoring the window shows the latest values.

## What's new in 2.1.0

- **Tune both ends of each stick.** Set an inner zone to filter small movements and an outer zone to reach full response early. A 10% outer setting gives full output at 90% travel.
- **Adapt to changing drift.** Enable auto-adjust on either stick. After eight quiet seconds by default, it learns at rest and pauses during play. The minimum, wait time and automatic limit are adjustable.
- **Try it without a controller.** Drag either stick in the redesigned preview. Compare the raw ring with the output dot, watch the live percentages and reset each stick independently.
- **Measure drift on demand.** Run a three-second test, cancel it, or apply the suggested inner zone when it finishes.
- **Keep existing profiles.** Manual values carry forward. Auto-adjust starts off and outer zones start at zero. Reconnecting restores the last selected profile when the device can be identified.
- **Start virtual output when needed.** Driver setup waits until you select **Start output**. Preview still works if output setup fails. The app reuses unchanged frames and skips rendering while hidden.

![Deadzone 2.1.0 showing live input, independent inner and outer controls, and idle calibration in preview mode](assets/brand/preview.png)

## Quick start

1. Run the installer, or extract the entire ZIP to a folder and run **Deadzone.exe**. Windows requests administrator access at launch.
2. Connect a gamepad and choose it from the list. Use the refresh button if it does not appear. With no controller connected, drag inside either circle to try the response. The arrow keys move a focused preview by one percentage point. Double-click or press Home to center it. Preview edits are temporary.
3. Compare the amber **Raw input** ring with the green **Output** dot. Tune each stick independently. Settings save automatically for the connected controller.
4. Select **Start output** to initialize the HIDMaestro driver and create a virtual controller. Select **Stop output** to turn it off. Reconnecting a controller always leaves its output off.

The app is designed for Windows 10 and 11 on x64. The build is unsigned. The ZIP does not contain the optional HidHide installer. Keep the supporting files and license notices alongside the executable.

## Tune a stick

| Control | What changes | Initial value |
| --- | --- | --- |
| Inner zone | Input inside the center circle gives zero output. This is also the minimum for auto-adjust. | 8% |
| Outer zone | The shaded outer band gives full output in the direction of the stick. | 0% |
| Auto-adjust inner | Adjust the inner zone of this stick during inactivity. | Off |
| Wait | Whole-controller rest time before calibration, from 5 to 10 seconds. | 8 seconds |
| Auto limit | Maximum automatic correction, from 1% to 30%, shared by both sticks. | 15% |

For example, with 8% inner and 10% outer, the first 8% of travel gives zero output. At 49% travel you get half output. From 90% to the edge you get full output. The app scales the distance between those thresholds linearly and preserves direction. The circles show the thresholds. Exact axis values appear beside them, even when a diagonal extends past the circle.

Increasing the inner slider can reduce the outer zone to leave at least one percentage point of active travel. A 100% inner zone disables the stick. An outer setting of 0% preserves the previous version’s diagonal behavior. **Reset** restores just that stick to 8% inner, 0% outer and manual control.

### Inconsistent drift

Turn on **Auto-adjust inner** for the affected stick. Choose a manual minimum below the automatic limit. If the minimum is 8%, calibration can grow the zone above 8% and bring it back to 8%. For a stick whose drift varies between 3% and 7%, try a lower minimum so it can regain sensitivity as drift subsides.

Leave both sticks near center and release the buttons, triggers and D-pad. The countdown shows when calibration will begin. The app uses stable raw readings and ignores one isolated high sample per measurement window. It adds a one-point margin, rounds up to a whole percentage and respects the available travel. **Active inner** shows the actual correction.

After the initial wait, calibration checks once a second while idle. The correction rises to cover sustained drift and falls by at most one percentage point per check. Movement pauses learning and keeps the last correction. Editing a profile or reconnecting its pad restarts calibration from the manual values. Learned values stay in memory. In 2.1.2, switching the preview leaves each pad’s timer running.

The idle check allows two percentage points of movement from each starting position and up to 2% trigger noise. Both sticks must remain within 15% of center, or the chosen auto limit if higher. Large changes restart the wait. A steady, very light hold can resemble drift. Use a conservative limit or turn off automatic adjustment if you often hold small aim inputs.

### One-time measurement

Select **Test drift**, leave that stick untouched for three seconds and inspect the peak reading. The suggested inner zone is the peak rounded up plus one percentage point. Apply it with **Set inner** or leave the slider unchanged. A movement to the edge prompts another test. The measured value only becomes a new minimum when you apply it.

## Controller selection and settings

In 2.1.2 the controller menu selects the pad to edit. A reliable device ID lets Deadzone restore the matching profile. The pad number helps you find that profile in Deadzone. Your game can assign its own player numbers.

**For identical pads without unique IDs, connect both together once to create separate profiles.** Deadzone asks you to confirm a saved profile when a pad without a unique ID reconnects, even if it is the only pad connected. Choose the profile by its pad number, select **Identify pad** and press **A** on that physical controller. Hold **A** on a paired pad to see its number at the bottom of the window.

Use **Settings** to start at sign-in through Windows Task Scheduler, start in the tray, or minimize to the tray. Double-click the tray icon to restore the window. Closing the window exits the application.

Profiles and preferences are stored in `%LOCALAPPDATA%\Deadzone\settings.json`. Profiles from before 2.1 retain their manual values with outer adjustment at zero and auto-adjust off. When a usable device serial is available, 2.1.2 uses a hash of it in the profile key. The application does not require an account or transmit controller readings.

## Troubleshooting

| Symptom | What to try |
| --- | --- |
| Controller not detected | Reconnect it, refresh the list, and confirm it is available to SDL3. In 2.1.2, stop all outputs before refreshing if discovery was deferred. If you use HidHide, check its Applications list. |
| No output in a game | Check for **Output on** beside the selected pad. If initialization fails, read the message at the bottom of the window. Physical input and tuning remain available. |
| Double input | Some games see both the physical and virtual controllers. Select only the virtual device in the game or configure HidHide below. |
| Auto-adjust stays paused | Release all controls and watch the raw readings. Check for a held button or trigger, movement, or a stick resting beyond the idle threshold. |
| Auto range has no room | Lower the inner minimum or the outer zone, or raise the automatic limit. Manual settings take priority. |

### Optional HidHide setup

HidHide is a separate Windows driver for hiding a physical device from games that read both controllers. When using the setup wizard, installation of HidHide is optional. For ZIP builds, see the [upstream releases](https://github.com/nefarius/HidHide/releases). Restart Windows if requested.

In **HidHide Configuration Client**, verify that **Applications** contains the exact path to this copy of `Deadzone.exe`. Under **Devices**, select only the physical controllers you intend to hide and enable device hiding. Confirm that Deadzone still sees those pads and that the game receives one virtual controller per active output. Disable device hiding to undo the change.

## Build and test

Use the .NET 10 SDK on Windows x64. From the source folder, run

```powershell
dotnet restore Deadzone.sln
dotnet build Deadzone.sln -c Release --no-restore
dotnet test Deadzone.sln -c Release --no-build
```

Create a self-contained ZIP and checksums in `artifacts\release` with

```powershell
.\scripts\package.ps1 -Version 2.1.2 -ZipOnly
```

Omit `-ZipOnly` to also build the installer. This requires [Inno Setup 7](https://jrsoftware.org/isinfo.php). The full packaging script verifies the pinned HidHide installer hash before including it. Building a package does not install the driver.

## Licenses

Deadzone is an independent project distributed under the [MIT license](LICENSE). It is not affiliated with or endorsed by Microsoft or Xbox. See [third-party notices](THIRD_PARTY_NOTICES.md) for runtime components, driver components, build tools, test dependencies, versions, licenses and upstream links. The interface and new calibration logic use the existing WPF and .NET stack.

![Deadzone. From center to full tilt.](assets/brand/banner.png)

# Deadzone 2.1.2

Tune each thumbstick on Windows, compare raw and corrected movement, and send each controller’s input to its own virtual Xbox Series X|S controller. Deadzone uses SDL3 for input and HIDMaestro for virtual output.

## Download for Windows x64

[**Windows installer**](https://github.com/waynepopi/redeadzone/releases/download/v2.1.2/Deadzone-v2.1.2-Setup.exe) · [**Standalone ZIP**](https://github.com/waynepopi/redeadzone/releases/download/v2.1.2/Deadzone-v2.1.2-win-x64.zip) · [SHA-256 checksums](https://github.com/waynepopi/redeadzone/releases/download/v2.1.2/SHA256SUMS.txt) · [Release notes](https://github.com/waynepopi/redeadzone/releases/tag/v2.1.2)

Both packages include the .NET runtime and require administrator access on Windows 10 or 11. The installer offers the optional HidHide driver for games that detect duplicate input. The ZIP leaves out that installer. Both builds are unsigned.

**Upgrading from 2.1.0?** Close Deadzone first. Both versions use `%LOCALAPPDATA%\Deadzone\settings.json`. Back up this file if you plan to switch back.

## What's new in 2.1.2

- **Use multiple controllers at once.** Each pad has its own settings, idle timer and output switch. One can calibrate while you play on another.
- **Identify identical pads.** If a controller has no unique ID, choose its profile and press **A** when prompted. A button held before the prompt cannot claim a profile.
- **Switch previews without interrupting play.** Changing the selected pad leaves other outputs running. Unplugging a controller stops only its own output.
- **Reduce background work.** The app reuses input buffers, skips duplicate reports between periodic refreshes and pauses drawing when hidden.

![Deadzone 2.1.2 with two simulated controllers sending output and Pad 1 selected for tuning](assets/brand/preview.png)

## Quick start

1. Run the installer or extract the entire ZIP. Launch **Deadzone.exe** and approve the Windows administrator prompt.
2. Connect your controllers before starting output. Choose a pad from the menu. If you see **Identify pad**, follow the [pairing steps](#using-two-controllers).
3. Compare the amber **Raw input** ring with the green **Output** dot. Tune each stick independently. Deadzone saves the connected pad’s settings automatically.
4. Select **Start output** to initialize HIDMaestro and create the selected pad’s virtual controller. Repeat for each pad you want to use in a game. **Stop output** affects only the selected pad.

**No controller connected?** Drag inside either circle to try the response. The arrow keys move a focused preview by one percentage point. Double-click or press Home to center it. Preview edits are temporary.

## Using two controllers

1. Connect both pads together once so Deadzone can create separate profiles. Select the first profile in the controller menu.
2. If prompted, select **Identify pad**. Release **A** on all unassigned controllers, then press **A** on the intended pad only. Repeat for the second profile. Hold **A** on a paired controller to see its pad number at the bottom of the window.
3. Move one stick at a time to check the preview. Try different inner zones, such as 5% on Pad 1 and 12% on Pad 2. Switch between them to check that each keeps its values.
4. Turn on **Auto-adjust inner** for one pad and leave it untouched for eight seconds while playing on the other. At the default wait time, the resting pad starts monitoring drift. **Active inner** rises only if the drift warrants a larger correction.

**After reconnecting**, confirm the profile again if prompted. Output always starts off for the returning pad. Choose **Start output** when ready.

Some XInput connections give Deadzone too little information to distinguish a newly connected physical pad from a virtual output. If a pad is missing, stop output on **all** pads, wait a few seconds and refresh the controller list. Identify the returning controller if prompted, then restart the outputs you want.

## Performance

Connected pads keep the same input polling interval. Each change to a corrected stick, trigger, button or D-pad goes to the virtual controller on the poll that detects it. When the corrected state stays the same, Deadzone refreshes it every 100 ms. Small movements inside a dead zone still reach the raw preview and drift calibration.

Minimizing the window or hiding it in the tray suspends preview updates. Input, calibration and active outputs continue. Restoring the window shows the latest values.

In a simulation with a 4 ms polling interval, unchanged input produced 10,000 output reports over 250,000 polls. Continuously changing output produced all 250,000 reports. These counts measure calls to the output interface. Tests with two physical controllers and live HIDMaestro output are still pending.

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

After the initial wait, calibration checks once a second while idle. The correction rises to cover sustained drift and falls by at most one percentage point per check. Movement pauses learning and keeps the last correction. Editing a profile or reconnecting its pad restarts calibration from the manual values. Learned values stay in memory. Switching the preview leaves each pad’s timer running.

The idle check allows two percentage points of movement from each starting position and up to 2% trigger noise. Both sticks must remain within 15% of center, or the chosen auto limit if higher. Large changes restart the wait. A steady, very light hold can resemble drift. Use a conservative limit or turn off automatic adjustment if you often hold small aim inputs.

### One-time measurement

Select **Test drift**, leave that stick untouched for three seconds and inspect the peak reading. The suggested inner zone is the peak rounded up plus one percentage point. Apply it with **Set inner** or leave the slider unchanged. A movement to the edge prompts another test. The measured value only becomes a new minimum when you apply it.

## Controller selection and settings

The controller menu selects the pad to edit. A reliable device ID lets Deadzone restore the matching profile. If a pad has no unique ID, Deadzone asks for confirmation before restoring its profile, even when only one pad is connected. Your game may assign different player numbers.

Use **Settings** to start at sign-in through Windows Task Scheduler, start in the tray, or minimize to the tray. Double-click the tray icon to restore the window. Closing the window exits the application.

Profiles and preferences are stored in `%LOCALAPPDATA%\Deadzone\settings.json`. Profiles from before 2.1 retain their manual values with outer adjustment at zero and auto-adjust off. When a usable device serial is available, Deadzone uses a hash of it in the profile key. The application does not require an account or transmit controller readings.

## Troubleshooting

| Symptom | What to try |
| --- | --- |
| Controller not detected | Reconnect it, refresh the list, and confirm it is available to SDL3. Stop all outputs before refreshing if discovery was deferred. If you use HidHide, check its Applications list. |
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

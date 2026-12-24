# NO-HOTAS 0.5.1 — test build

Requires Nuclear Option and BepInEx 5. CNO-EVIL is optional.
With the game closed, extract the archive's `BepInEx` folder into the Nuclear Option folder.
The only plugin file is `BepInEx/plugins/NO-HOTAS/NoHotas.dll`.

## Public servers

Install on the client only. NO-HOTAS reads local input and calls the game's normal countermeasure controls for the local aircraft. It adds no network messages, equipment, server dependencies or changes to matchmaking. Batch mode skips initialization.

For an unmodded lobby, use a client profile with just BepInEx and NO-HOTAS. Content packs such as AryxWeaponsPack can change lobby compatibility. Server policies still apply. If a server requires a completely stock client, launch without BepInEx. Saved game bindings can still work there; the HOTAS tab and direct actions require the plugin.

Flares, ECM and chaff require actual equipment on the aircraft. Decoys appear in Settings only with CNO-EVIL installed and require an active CNO-EVIL session. The plugin respects CNO-EVIL station restrictions. If its API is incompatible the editor remains available and direct actions are disabled.

## Bind controls

1. Open **Settings > HOTAS**. The tab uses the game's Settings navigation. Switching tabs or leaving Settings cancels pending capture. The old Ctrl+F5 overlay has been removed. If a device is missing, check Controls and InputDeviceLock. The editor only lists joysticks assigned to player 0.
2. Select your stick, throttle or pedals under **Assigned Controllers**. With more than three devices, **Next device** cycles through the list. The button below the controller name cycles maps. The initial choice favors the active map with the most bindings.
3. Choose **Defense**, **Flight**, **Weapons**, **View**, **Map** or **Other**. Search finds actions across all categories. Selecting a category clears the search. Scroll the table with the wheel or scrollbar. Keyboard and mouse columns show active mappings in the same map category for reference.
4. Click an assigned controller input to replace it, or **+** to add another. For an empty row, choose **+ Button** or **+ Axis**. Press the button or move the axis, check the reading and conflicts, then apply. **Cancel** discards the pending change. Capture expires after 12 seconds.
5. Invert and Remove take effect immediately. **Done** returns to Controls. Use the game's mapper there for keyboard and mouse changes, split axes, restoring defaults and calibration.

Native edits use Rewired's controller save provider. Check persistence after restarting. Removing the plugin leaves native edits in place; remove those mappings in Controls to undo them.

## Direct countermeasures

Click **Unbound** alongside Flares, ECM, Chaff or Decoys. Press a joystick button and apply. These assignments work across maps on that assigned device. Each button can have only one direct action. Avoid sharing it with a native action; both may run. No buttons are assigned by default.

In **Defense**, click **Hold** beside an action to switch it to **Tap**. Modes save separately per action and device. Hold (default) deploys while pressed. Tap sends one short trigger pulse per press, even if you keep holding. For ECM this gives a brief burst. Release and press again to repeat.

The trigger stays on for at least 0.1 seconds of game time under normal flight conditions, then restores the prior station when released. The aircraft controls how many cartridges a pulse dispenses. Equipment, ammo, cooldowns and CNO-EVIL settings still apply. The game has one trigger. Simultaneous requests prioritize flares, ECM, chaff, then decoys. Native trigger, station cycling and CNO-EVIL programs take precedence. Taps during a conflicting request are not queued.

Direct assignments live in `BepInEx/config/local.nuclearoption.hotas.cfg`. Devices without an instance GUID use their Rewired slot and hardware identifier; check these after changing USB order. The plugin does not edit InputDeviceLock, CNO-Extensions or NO-GPD settings or provide bindings for their keyboard-only shortcuts.

## Verification

Run `.\test.ps1 -Game 'path to Nuclear Option'` to compile, package, check the pilot input call site and simulate direct controls. It does not install or launch the game.

For a first flight, use single player. Verify separate stick and throttle assignments, inversion and persistence after restart. With all four systems equipped, test each button above ground, check station restoration and ECM release, then try the native trigger and a CNO program. Verify CNO-Extensions displays, NO-GPD shortcuts and InputDeviceLock removals. Hardware, HUD behavior, save persistence and multiplayer require live testing.

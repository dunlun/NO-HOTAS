# NO-HOTAS user guide

Requires Nuclear Option and BepInEx 5. CNO-EVIL is optional.
With the game closed, extract the archive's `BepInEx` folder into the Nuclear Option folder.
The only plugin file is `BepInEx/plugins/NO-HOTAS/NoHotas.dll`.

## Public servers

Install on the client only. NO-HOTAS reads local input and changes local airbrake deployment and HUD indications. It adds no network messages, equipment, server dependencies or changes to matchmaking. Batch mode skips initialization. The game's `CompressedInputs` transmits pitch, roll, yaw, throttle, wheel brake and custom axis 1. There is no independent airbrake field. `Airbrake.FixedUpdate` skips drag on remote simulations. Other clients may see stock deployment at idle. Multiplayer physics and synchronization are unverified.

For an unmodded lobby, use a client profile with just BepInEx and NO-HOTAS. Content packs such as AryxWeaponsPack can change lobby compatibility. Server policies still apply. If a server requires a completely stock client, launch without BepInEx. Saved game bindings can still work there; the HOTAS tab and direct actions require the plugin.

Flares, ECM and chaff require actual equipment on the aircraft. Decoys appear in Settings only with CNO-EVIL installed and require an active CNO-EVIL session. The plugin respects CNO-EVIL station restrictions. If its API is incompatible the editor remains available and direct actions are disabled.

## Bind controls

1. Open **Settings > HOTAS**. Keyboard is the default. Mouse clicks navigate the menu; mouse bindings are managed in the game's Controls menu. Existing native mouse mappings are unchanged. Extra mouse actions from 0.8.0 are no longer read.
2. With no joystick assigned, only the keyboard binding column appears. Connected sticks, throttles and pedals are selectable under **Input devices**. The button below **Editing** cycles maps. Switching tabs or leaving Settings cancels pending capture.
3. Choose **Defense**, **Flight**, **Weapons**, **View**, **Map**, **Other** or **Mods**. Search covers all categories. Click an assignment to replace it, or **+** to add another. Scroll with the wheel or scrollbar.
4. Click **+ Key**, **Unbound** or an existing binding, then press a key or a modifier shortcut for a game action. Release a modifier by itself to bind it alone. For a digital axis, choose **Positive** or **Negative**; add a second binding for the other direction. On a joystick, press a button or move an axis.
5. Review conflicts and choose **Apply**. **Cancel** discards the pending change. Keyboard and joystick capture expires after 12 seconds. Invert and Remove take effect immediately. **Done** returns to Controls for calibration and restoring defaults.

Native edits use Rewired's controller save provider. Check persistence after restarting. Removing the plugin leaves native edits in place; remove those mappings in Controls to undo them.

## Shared setup

Start with **Settings > HOTAS > Setup tools > Export all**. The backup at `BepInEx/config/NO-HOTAS-all.json` contains editable native bindings across all loaded keyboard and joystick maps, direct controls and tap modes, registered mod buttons, advanced bindings and axis settings. It excludes mouse controls, device calibration, game settings, plugin startup options and the original shortcuts in other mods.

- **Import all** requires the same connected device identities, layouts and the actions referenced in the backup. New auto-discovered and V2 actions absent from older backups keep their assignments. Click twice. The plugin checks the file before applying changes, saves the previous setup as `NO-HOTAS-all.json.before` and attempts rollback if a write fails. To recover manually, copy the `.before` file over `NO-HOTAS-all.json` and import. Full imports and resets clear Undo history.
- **Reset action** and **Reset category** restore editable game defaults in the selected map, clear corresponding direct and mod bindings on the device and reset matching advanced controls in the selected setup. **Reset all** restores every connected device's maps and shared controls, preserving existing aircraft overrides. A missing factory map cancels the reset. Confirm each reset with a second click.
- **Shared inputs** lists active map overlaps, modifier conflicts, missing modifiers and competing axis overrides. The same button number on different controllers is independent. A warning can be intentional: for example, a tuned axis can also have a native assignment.
- **Advanced > Monitor** shows a live grid of buttons and axis travel bars. Select a control to find its uses. Device changes cancel capture and reset latched input. Devices without a stable instance ID still depend on their slot and hardware identifier.

## Advanced controls

Select a device in **Settings > HOTAS**, then open **Advanced**. Scroll below the axes and existing assignments to add a binding. These controls are optional and active in flight. **Monitor** shows live inputs. **Find button** and **Find axis** list assignments for a physical input in the selected profile and shared maps.

- **Mode:** on a supported flight, direct or mod row, click **Mode** to move an existing plain assignment into the gesture editor. Apply removes that original assignment and creates a flight-only binding. **+ Mode** adds a separate binding, leaving existing shortcuts intact. Back cancels. Advanced bindings appear in their category and search results. Flight Assist keeps the game's original timed auto-hover controls; advanced gestures trigger its release action. Keep native controls for functions needed outside flight.
- **Modifier:** choose the main button first. Cycle **Modifier device** to the keyboard, throttle, stick or pedals, then click **Modifier** and press a button there. Hold that modifier before the main button. The shifted binding takes priority over the unmodified advanced binding for that button. Native and direct assignments remain active. Avoid holding multiple modifiers at once.
- **Switches:** assign **Gear up / SwitchOn** and **Gear down / SwitchOff** to the same switch. Reverse the pair if needed. Engine and radar also have separate on/off commands. Only transitions issue commands; check switch positions when entering an aircraft. Normal equipment and flight restrictions apply.
- **Gestures:** Hold follows the button. Tap pulses on release. Long activates after 0.5 seconds and stays active until release. Double recognizes a second press within 0.3 seconds of release. Pairing Tap with Double delays the single tap. Toggle latches selected continuous controls until pressed again or input resets. Fire allows Hold and Long only. Game actions retain their usual press or release behavior.
- **Axis tuning:** choose Pitch, Roll, Yaw, Throttle or Custom Axis 1, click the input field and move a physical axis. Adjust the graph and click **Apply override**. This replaces the game's input for that pilot axis, including keyboard contributions. Remove the override to restore native input. If several devices override the same axis, the first joystick in Rewired order wins. Relative throttle bypasses throttle tuning. Idle and full power set thresholds after curve and gain; actual afterburner behavior depends on the aircraft.
- **Profiles:** Default applies until an aircraft has its own profile. While seated, **Use aircraft** selects or creates one from Default for this device. **Profile >** cycles saved profiles for editing. Flight automatically selects by aircraft model. Native mappings and regular direct bindings stay shared.
- **Transfer:** Export writes all advanced profiles for the selected device to `BepInEx/config/NO-HOTAS-Keyboard.json` or `NO-HOTAS-Joystick.json`. Each type shares one transfer file. Rename it before exporting more devices; the prior file is backed up as `.bak`. Use matching hardware and installed mods. Import twice to confirm replacement. Check element IDs in Monitor before flying.
- **Conflicts and history:** Replace in this map + direct clears matching assignments in the selected map and regular direct slots. Advanced conflicts are replaced separately in the profile. Undo/Redo keeps up to 24 edits until you switch device/map or leave the tab.

## Manual airbrakes

At 0% throttle, airbrakes stay retracted. Hold **Backslash** (`\`) to deploy at any throttle and release to retract. Ctrl+Backslash is reserved for display controls. Wheel brakes and automatic deployment with reverse thrust retain their original behavior.

Open **Settings > HOTAS > Flight > Airbrake** to change the default key or assign a joystick button. Avoid sharing it with **Brake** or another action. This binding works across maps on the assigned device. Click **Hold** to switch to **Toggle**. A second press releases the brakes. Direct toggle buttons share one latch, which clears on input reset, including loss of focus or changing aircraft.

- **Axis:** Select a joystick, then **Advanced > Airbrake > Tune axis**. Click the input field, move a spare axis and check the graph before applying. Full travel maps −1 to closed, 0 to 50% and +1 to fully open. Use Invert as needed. A held or latched button requests full deployment; releasing returns control to the axis. Existing game bindings on that axis stay active.
- **Landing:** In **Keyboard > Advanced**, click **Landing: Manual** to enable automatic deployment. After climbing above 5 m radar altitude, descending to 0.2 m or lower triggers deployment with gear down, speed at least 15 m/s, throttle at most 25% and brakes nearly closed. This uses the game's radar altitude threshold, not a wheel contact sensor. Press Toggle once, hold and release the button, or move the axis by over five percentage points to take control. Automatic deployment also ends above 25% power, with gear up, above 2 m or below 5 m/s.
- **HUD:** Both throttle displays keep their normal throttle reading. **AIRBRK** uses a ten-segment bar and percentage in the HUD color. It dims when closed and shows the most open dedicated brake or split surface. Differential yaw can open one split panel even with the brakes released.
- **Remap visibility:** In **Settings > HOTAS > Flight > Airbrake HUD**, choose **+ Key** or **+ Button** to assign a shortcut. It starts unbound. Press once to switch visibility and again to restore it. This leaves deployment unchanged. Input resets (including focus loss and changing aircraft) restore the default set in **Keyboard > Advanced > HUD**.
- **Per aircraft:** Use **Advanced > Use aircraft** while seated, then edit that model's settings. Button mode and axis tuning follow the selected device profile. Landing and HUD settings always use the keyboard profile, including when flying with a joystick. Default settings are Hold, manual landing and HUD on.

In `BepInEx/config/local.nuclearoption.hotas.cfg` under `[Flight]`, `AirbrakeKey` stores the keyboard binding. `None` disables that key. Set `SeparateAirbrake = false` to restore automatic deployment at idle. Restart after editing the file.

## Direct countermeasures

Click **Unbound** alongside Flares, ECM, Chaff or Decoys. Choose a single key or joystick button and apply. These assignments work across maps on that assigned device. Each button can have only one direct action. Avoid sharing it with a native action; both may run. No countermeasure buttons are assigned by default.

In **Defense**, click **Hold** beside an action to switch it to **Tap**. Modes save separately per action and device. Hold (default) deploys while pressed. Tap sends one short trigger pulse per press, even if you keep holding. For ECM this gives a brief burst. Release and press again to repeat.

The trigger stays on for at least 0.1 seconds of game time under normal flight conditions, then restores the prior station when released. The aircraft controls how many cartridges a pulse dispenses. Equipment, ammo, cooldowns and CNO-EVIL settings still apply. The game has one trigger. Simultaneous requests prioritize flares, ECM, chaff, then decoys. Native trigger, station cycling and CNO-EVIL programs take precedence. Taps during a conflicting request are not queued.

Direct assignments live in `BepInEx/config/local.nuclearoption.hotas.cfg`. Devices without an instance GUID use their Rewired slot and hardware identifier; check these after changing USB order.

## Mods

Open **Settings > HOTAS > Mods**. Choose a device and click **+ Key** or **+ Button**. Press a key, keyboard shortcut or controller button, then choose **Apply**. Click a binding to change it, **+** to add another, or **Remove** to delete only that assignment. Search, live input, Undo and Redo work here too.

**Apply anyway** keeps shared assignments. **Replace in this map + direct** clears matching HOTAS mod assignments, matching native assignments in the selected map and unmodified direct bindings for a plain button. Keyboard shortcuts match the exact modifiers captured. Mod bindings apply across maps on the selected device. Existing single-button assignments carry over. The source mod's own keyboard shortcuts remain active and are configured in that mod.

- **NO-GPD 0.9.0**: Place, Cycle, Remove and Clear all. Clear all deletes every marker with one press. Native Select and Cancel stay in the regular controls.
- **CNO-Extensions**: toggle displays and switch VL-49 outer stores displays.
- **CNO-EVIL 1.1.9**: minimap zoom, CM programs, cockpit page, thermal window and zoom, HMD pages and four MFD page buttons. Hold MFD range while pressing a page button. Actions disabled with `None` in CNO-EVIL stay hidden. Restart after changing CNO keyboard configuration.

### Automatic discovery

Restart the game after installing a mod. Search **Mods** for the plugin name or setting, e.g. **NO-VFX / Keys / Editor** or **NO-Audio / Mix / Toggle**. Extra assignments start unbound. The original shortcut and the mod's own activation conditions remain in effect. NO-HOTAS reads extra buttons during unpaused gameplay. It leaves the other plugin's configuration and global Unity input alone.

At startup NO-HOTAS recognizes direct `Input.GetKeyDown(entry.Value)` and `Input.GetKey(entry.Value)` calls on `ConfigEntry<KeyCode>` fields, plus `entry.Value.IsDown()` and `entry.Value.IsPressed()` on `ConfigEntry<KeyboardShortcut>` fields. It checks methods on the BepInEx plugin class and only connects matching input calls. Disabled, mouse and joystick key codes are skipped. Existing integrations and plugins with an explicit registration method take priority. Set `[Mods] DiscoverShortcuts = false` in `local.nuclearoption.hotas.cfg` and restart to disable automatic detection.

### Register actions from another mod

For custom input systems, cached keys, helper classes or hard-coded shortcuts, add this public instance method to your BepInEx plugin. It uses standard delegates and has no compile-time dependency on NO-HOTAS.

```csharp
private System.Func<bool> nextPage, zoom;

public void RegisterNoHotasV2(
    System.Func<string,string,string,bool,System.Func<bool>> bind)
{
    // Stable ID, menu label, existing shortcut hint, continuous hold.
    nextPage = bind("next-page", "Next page", "F8", false);
    zoom = bind("zoom", "Zoom", "F9", true);
}

void Update()
{
    if (UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.F8) ||
        (nextPage != null && nextPage())) NextPage();
    SetZoom(UnityEngine.Input.GetKey(UnityEngine.KeyCode.F9) ||
        (zoom != null && zoom()));
}
```

NO-HOTAS calls registration once during `Start`. Register synchronously, then poll the returned functions alongside your usual input. `false` requests a press; `true` requests a held state. The plugin GUID and stable action ID identify the saved binding, so two mods can use the same label. Keep IDs short and unique within your plugin. The original `public void RegisterNoHotas(Func<string,string,Func<bool>> bind)` API remains supported for press-only actions with globally unique names. If both methods exist, V2 wins.

## Verification

On the KR-67, check idle with yaw centered and watch **AIRBRK** return to 0%. Hold Backslash at partial power and verify both panels open, then release to retract. `BepInEx/LogOutput.log` records `Split airbrake control active` and `Airbrake HUD attached` when those hooks first run.

Run `.\test.ps1 -Game 'path to Nuclear Option'` to compile, package, check the pilot input call site, simulate direct controls and verify the airbrake patch against the game and both HUD methods. It does not install or launch the game.

In single player, check idle with reverse thrust off. Test Hold and Toggle at idle and steady partial power. Check surface movement, drag, both HUDs and unchanged throttle. Check 0%, 50% and 100% axis positions. Enable automatic landing for one model, check a landing and go-around, then switch models and verify the default remains manual.

For a first flight, use single player. Verify separate stick and throttle assignments, inversion and persistence after restart. With all four systems equipped, test each button above ground, check station restoration and ECM release, then try the native trigger and a CNO program. Verify CNO-Extensions displays, NO-GPD shortcuts and InputDeviceLock removals. Hardware, HUD behavior, save persistence and multiplayer require live testing.

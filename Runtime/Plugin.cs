using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Rewired;
using UnityEngine;

[assembly: System.Reflection.AssemblyVersion("0.9.0.0")]

namespace NoHotas
{
    [BepInPlugin(Id, "NO-HOTAS", "0.9.0")]
    [BepInDependency(CnoId, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        const string Id = "local.nuclearoption.hotas";
        const string CnoId = "com.cnoevil.nuclearoption.overhaul";
        static Plugin self;
        Harmony harmony;
        readonly Dictionary<Controller, ConfigEntry<int>[]> devices = new Dictionary<Controller, ConfigEntry<int>[]>();
        readonly Dictionary<Controller, ConfigEntry<bool>[]> tapModes = new Dictionary<Controller, ConfigEntry<bool>[]>();
        Controller editing;
        readonly List<Controller> available = new List<Controller>();
        ControllerWithAxes Analog { get { return editing as ControllerWithAxes; } }
        Pole direction;
        ModifierKeyFlags modifiers;
        int pendingModifier;
        ControllerMap map;
        bool open;
        string status = "Select a controller, then choose an action.";
        string filter = "";
        InputAction target;
        ActionElementMap replacing;
        int direct = -1, candidate = -1;
        float[] baseline;
        float deadline;
        bool listening, axis, invert;
        string conflicts;

        void Awake()
        {
            if (Application.isBatchMode) { enabled = false; return; }
            self = this;
            harmony = new Harmony(Id);
            harmony.Patch(AccessTools.Method(typeof(SettingsMenu), "Start"),
                postfix: new HarmonyMethod(typeof(Plugin), "AddTab"));
            try { InstallAirbrakes(); }
            catch (Exception ex) { Logger.LogError(ex); }
            try
            {
                PluginInfo info;
                if (BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(CnoId, out info) && info.Instance)
                    cno = new CnoSupport(info.Instance.GetType().Assembly);
                Logger.LogInfo(cno == null ? "Local input: stock stations." : "Local input: CNO-EVIL support available.");
                harmony.Patch(AccessTools.Method(typeof(PilotPlayerState), "PlayerControls"),
                    transpiler: new HarmonyMethod(typeof(Plugin), "ReplaceQuery"));
            }
            catch (Exception ex) { failed = true; Logger.LogError(ex); }
            try { InstallPilotInput(); }
            catch (Exception ex) { Logger.LogError(ex); }
        }

        void OnDestroy()
        {
            if (self != this) return;
            Release();
            if (rounded) Destroy(rounded);
            if (cornerTexture) Destroy(cornerTexture);
            harmony.UnpatchSelf();
            self = null;
        }

        static string DeviceKey(Controller j)
        {
            string key = j.type.ToString();
            if (j is Joystick) key = j.deviceInstanceGuid.ToString("N");
            if (j is Joystick && j.deviceInstanceGuid == Guid.Empty)
                key = "Slot_" + j.id + "_" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(j.hardwareIdentifier ?? j.name)).TrimEnd('=');
            return key;
        }

        ConfigEntry<int>[] Buttons(Controller j)
        {
            ConfigEntry<int>[] entries;
            if (devices.TryGetValue(j, out entries)) return entries;
            string key=DeviceKey(j);
            entries = new ConfigEntry<int>[Names.Count];
            var modes = new ConfigEntry<bool>[Names.Count];
            bool save = Config.SaveOnConfigSet;
            Config.SaveOnConfigSet = false;
            try
            {
                for (int i = 0; i < entries.Length; i++)
                {
                    entries[i] = Config.Bind(key, Names[i], -1, "Rewired button element ID for " + j.name + "; -1 disables.");
                    if (i < AirbrakeSlot)
                        modes[i] = Config.Bind(key, Names[i]+"Tap", false, "Send one short trigger pulse per press instead of holding.");
                }
            }
            finally { Config.SaveOnConfigSet = save; }
            tapModes.Add(j, modes);
            devices.Add(j, entries);
            return entries;
        }

        int Held(Player p)
        {
            int count = cno == null ? 3 : AirbrakeSlot;
            int best = count;
            if (SamplePilot())
                for (int i=0;i<best;i++) if (heldActions.Contains(Names[i])) best=i;
            for (int n = 0; n <= p.controllers.Joysticks.Count; n++)
            {
                var j = DeviceAt(p,n);
                if (j == null) continue;
                var entries = Buttons(j);
                var modes = tapModes[j];
                for (int i = 0; i < best; i++)
                {
                    int id = entries[i].Value;
                    if (id >= 0 && j.GetButtonIndexById(id) >= 0 &&
                        Requested(modes[i].Value,j.GetButtonDownById(id),j.GetButtonById(id))) best = i;
                }
            }
            return best == count ? -1 : best;
        }

        static Player Pilot { get { return ReInput.players.GetPlayer(0); } }
        IList<ControllerMap> Maps { get { return Pilot.controllers.maps.GetMaps(editing); } }
        void Select(Controller j)
        {
            LeaveAdvanced();
            undo.Clear(); redo.Clear();
            scope="";
            Cancel();
            int categoryId = map == null ? -1 : map.categoryId;
            editing = j;
            map = null;
            scrollTop = 0;
            if (j == null) return;
            foreach (var m in Maps)
            {
                if (m.categoryId == categoryId) { map = m; break; }
                if (map == null || (m.enabled && (!map.enabled || m.AllMaps.Count > map.AllMaps.Count))) map = m;
            }
            status = "Editing " + j.name + ". Select a binding to change it.";
        }

        void Update()
        {
            if (!ReInput.isReady) return;
            if (localPilot && (open || !Application.isFocused || !GameManager.flightControlsEnabled || Time.timeScale<=0))
                ResetPilot();
            if (owner && (!GameManager.flightControlsEnabled || !Application.isFocused || failed ||
                Time.frameCount - lastQuery > 1)) Release();
            if (!open || !page) return;
            var player = Pilot;
            int next = 0;
            for (int i=0; i<=player.controllers.Joysticks.Count; i++)
            {
                var device = DeviceAt(player,i);
                if (device == null) continue;
                if (next == available.Count) available.Add(device);
                else if (available[next] != device) { available[next]=device; dirty=true; }
                next++;
            }
            if (available.Count>next) available.RemoveRange(next,available.Count-next);
            if (editing == null ? available.Count > 0 : !available.Contains(editing) ||
                (map != null && !Maps.Contains(map)) || (map == null && Maps.Count > 0))
                Select(PreferredDevice(available,editing));
            if (listening && candidate < 0)
            {
                if (!Application.isFocused || Time.unscaledTime > deadline) { Cancel(); status = "Capture cancelled."; }
                else Capture();
            }
            RefreshPage();
        }

        void Cancel()
        {
            picking=null;
            listening = false;
            candidate = direct = -1;
            target = null;
            replacing = null;
            replacingMod=null;
            modifiers = ModifierKeyFlags.None;
            pendingModifier = -1;
            conflicts = "";
            dirty = true;
        }

        void StartCapture(InputAction action, int special, ActionElementMap existing = null)
        {
            Cancel();
            listening = true;
            target = action;
            replacing = existing;
            direct = special;
            direction = existing == null ? Pole.Positive : existing.axisContribution;
            axis = !(editing is Keyboard) && (existing != null ? existing.elementType == ControllerElementType.Axis :
                action != null && action.type == InputActionType.Axis);
            invert = existing != null && existing.invert;
            deadline = Time.unscaledTime + 12;
            if (!axis) return;
            baseline = new float[Analog.AxisElementIdentifiers.Count];
            for (int i = 0; i < baseline.Length; i++) baseline[i] = Analog.GetAxisById(Analog.AxisElementIdentifiers[i].id);
        }

        static string ActionName(int id)
        {
            var action = ReInput.mapping.GetAction(id);
            return action == null ? "#" + id : action.name;
        }

        void Capture()
        {
            if (editing is Keyboard) CaptureKey((Keyboard)editing);
            else if (axis)
            {
                float largest = .35f;
                for (int i = 0; i < baseline.Length; i++)
                {
                    float delta = Mathf.Abs(Analog.GetAxisById(Analog.AxisElementIdentifiers[i].id)-baseline[i]);
                    if (delta <= largest) continue;
                    largest = delta;
                    candidate = Analog.AxisElementIdentifiers[i].id;
                }
            }
            else foreach (var b in editing.ButtonElementIdentifiers)
                if (editing.GetButtonDownById(b.id)) { candidate = b.id; break; }
            CheckCandidate();
        }

        void CheckCandidate()
        {
            if (candidate < 0) return;
            if (picking!=null)
            {
                var accept=picking;
                int id=candidate;
                Cancel();
                accept(id);
                return;
            }
            var used = new List<string>();
            foreach (var m in Maps)
                foreach (var e in m.AllMaps)
                    if (e != replacing && e.elementIdentifierId == candidate && e.modifierKeyFlags==modifiers)
                        used.Add(ActionName(e.actionId)+(m==map ? "" : " (other map)"));
            foreach (var b in Current.buttons)
                if (b.button==candidate || b.shift==candidate) used.Add(b.action+" (advanced)");
            for (int i = 0; i <= AirbrakeSlot; i++)
                if (i != direct && DirectId(editing,i) == candidate) used.Add(Names[i]);
            var mods=ModMaps(editing);
            for (int i=AirbrakeSlot+1;i<mods.Length;i++)
                if (mods[i].inputs.Exists(b=>b!=replacingMod && b.Matches(candidate,modifiers))) used.Add(Names[i]);
            conflicts = String.Join(", ", used.ToArray());
            dirty = true;
        }

        void SaveMap()
        {
            status = "Changed for this session. No Rewired save provider.";
            try
            {
                if (ReInput.userDataStore == null) return;
                ReInput.userDataStore.SaveControllerData(Pilot.id, editing.type, editing.id);
                status = "Controller changes sent to Rewired for saving.";
            }
            catch (Exception ex) { Logger.LogError(ex); status = "Save failed. Change is live for this session."; }
        }

        void Apply()
        {
            CommitBinding(false);
        }

        void CommitBinding(bool replace)
        {
            var before=SnapshotNow();
            try
            {
                if (replace) RemoveConflicts(candidate,replacing,modifiers);
                if (WriteCandidate())
                {
                    if (replace && direct>=0 && map!=null) SaveMap();
                    Remember(before);
                }
                else if (replace) Restore(before);
            }
            catch { Restore(before); throw; }
            finally { Cancel(); }
        }

        bool WriteCandidate()
        {
            if (direct>AirbrakeSlot) return WriteMod();
            if (direct >= 0)
            {
                for (int i = 0; i <= AirbrakeSlot; i++)
                    if (i != direct && DirectId(editing,i) == candidate) AssignDirect(i,-1);
                AssignDirect(direct,candidate);
                status = Names[direct] + " saved.";
            }
            else
            {
                foreach (var e in map.AllMaps)
                    if (e!=replacing && e.actionId == target.id && e.elementIdentifierId == candidate &&
                        e.axisContribution == direction && e.modifierKeyFlags == modifiers)
                    { status = "Already assigned."; return false; }
                if (WriteBinding()) SaveMap();
                else { status = "Rewired rejected this binding."; return false; }
            }
            return true;
        }

        bool Match(string text) { return text.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0; }
        int DirectId(Controller device,int slot)
        {
            if (device is Keyboard && slot==AirbrakeSlot && brakeKey!=null)
            {
                if (brakeKey.Value==KeyCode.None) return -1;
                var key = ((Keyboard)device).GetElementIdentifierByKeyCode(brakeKey.Value);
                return key==null ? -1 : key.id;
            }
            return Buttons(device)[slot].Value;
        }

        void AssignDirect(int slot,int id)
        {
            if (editing is Keyboard && slot==AirbrakeSlot && brakeKey!=null)
                brakeKey.Value = id<0 ? KeyCode.None : ((Keyboard)editing).GetKeyCodeById(id);
            else Buttons(editing)[slot].Value = id;
        }

        string Label(Controller device,int id)
        {
            if (id < 0) return "Unbound";
            if (device is Keyboard) return Keyboard.GetKeyName(((Keyboard)device).GetKeyCodeById(id),ModifierKeyFlags.None);
            var element = device.GetElementIdentifierById(id);
            return element == null ? "Missing #" + id : element.name + "  [" + id + "]";
        }

    }
}

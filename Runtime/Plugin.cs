using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Rewired;
using UnityEngine;
using Input = UnityEngine.Input;

[assembly: System.Reflection.AssemblyVersion("0.1.0.0")]

namespace NoHotas
{
    [BepInPlugin(Id, "NO-HOTAS", "0.1.0")]
    [BepInDependency("com.cnoevil.nuclearoption.overhaul")]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        const string Id = "local.nuclearoption.hotas";
        static Plugin self;
        Harmony harmony;
        ConfigEntry<KeyboardShortcut> toggle;
        readonly Dictionary<Joystick, ConfigEntry<int>[]> devices = new Dictionary<Joystick, ConfigEntry<int>[]>();
        Joystick stick;
        ControllerMap map;
        bool open;
        string status = "Select a controller, then choose an action.";
        string filter = "";
        Vector2 scroll;
        Rect window;
        InputAction target;
        int direct = -1, candidate = -1;
        float[] baseline;
        float deadline;
        bool listening, axis, invert;
        string conflicts;

        void Awake()
        {
            self = this;
            toggle = Config.Bind("Editor", "Toggle", new KeyboardShortcut(KeyCode.F5, KeyCode.LeftControl), "Open from the main menu.");
            harmony = new Harmony(Id);
            try
            {
                harmony.Patch(AccessTools.Method(typeof(PilotPlayerState), "PlayerControls"),
                    transpiler: new HarmonyMethod(typeof(Plugin), "ReplaceQuery"));
            }
            catch (Exception ex) { failed = true; Logger.LogError(ex); }
        }

        void OnDestroy()
        {
            if (self != this) return;
            Release();
            harmony.UnpatchSelf();
            self = null;
        }

        ConfigEntry<int>[] Buttons(Joystick j)
        {
            ConfigEntry<int>[] entries;
            if (devices.TryGetValue(j, out entries)) return entries;
            string key = j.deviceInstanceGuid.ToString("N");
            if (j.deviceInstanceGuid == Guid.Empty)
                key = "Slot_" + j.id + "_" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(j.hardwareIdentifier ?? j.name)).TrimEnd('=');
            entries = new ConfigEntry<int>[Names.Length];
            for (int i = 0; i < entries.Length; i++)
                entries[i] = Config.Bind(key, Names[i], -1, "Rewired button element ID for " + j.name + "; -1 disables.");
            devices.Add(j, entries);
            return entries;
        }

        int Held(Player p)
        {
            var sticks = p.controllers.Joysticks;
            int best = Names.Length;
            for (int n = 0; n < sticks.Count; n++)
            {
                var j = sticks[n];
                var entries = Buttons(j);
                for (int i = 0; i < best; i++)
                {
                    int id = entries[i].Value;
                    if (id >= 0 && j.GetButtonIndexById(id) >= 0 && j.GetButtonById(id)) best = i;
                }
            }
            return best == Names.Length ? -1 : best;
        }

        static Player Pilot { get { return ReInput.players.GetPlayer(0); } }
        IList<ControllerMap> Maps { get { return Pilot.controllers.maps.GetMaps(stick); } }
        void Select(Joystick j)
        {
            Cancel();
            stick = j;
            map = null;
            scroll = Vector2.zero;
            if (j == null) return;
            foreach (var m in Maps)
                if (map == null || (m.enabled && (!map.enabled || m.AllMaps.Count > map.AllMaps.Count))) map = m;
        }

        void Update()
        {
            if (!ReInput.isReady) { open = false; return; }
            if (owner && (!GameManager.flightControlsEnabled || !Application.isFocused || failed ||
                Time.frameCount - lastQuery > 1)) Release();
            if (toggle.Value.IsDown())
            {
                open = !open;
                Cancel();
                window = new Rect(30, 30, Mathf.Min(800, Screen.width-60), Mathf.Min(680, Screen.height-60));
            }
            if (!open) return;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (listening) Cancel(); else open = false;
                return;
            }
            Aircraft local;
            if (GameManager.GetLocalAircraft(out local) && local)
            {
                open = false;
                Logger.LogInfo("Open NO-HOTAS from the main menu.");
                return;
            }
            var sticks = Pilot.controllers.Joysticks;
            if (stick == null || !sticks.Contains(stick) || (map != null && !Maps.Contains(map)) ||
                (map == null && Maps.Count > 0))
                Select(sticks.Count == 0 ? null : sticks[0]);
            if (listening && candidate < 0)
            {
                if (!Application.isFocused || Time.unscaledTime > deadline) { Cancel(); status = "Capture cancelled."; }
                else Capture();
            }
        }

        void Cancel()
        {
            listening = false;
            candidate = direct = -1;
            target = null;
            conflicts = "";
        }

        void StartCapture(InputAction action, int special)
        {
            Cancel();
            listening = true;
            target = action;
            direct = special;
            axis = action != null && action.type == InputActionType.Axis;
            invert = false;
            deadline = Time.unscaledTime + 12;
            baseline = new float[stick.AxisElementIdentifiers.Count];
            for (int i = 0; i < baseline.Length; i++) baseline[i] = stick.GetAxisById(stick.AxisElementIdentifiers[i].id);
        }

        static string ActionName(int id)
        {
            var action = ReInput.mapping.GetAction(id);
            return action == null ? "#" + id : action.name;
        }

        void Capture()
        {
            if (axis)
            {
                float largest = .35f;
                for (int i = 0; i < baseline.Length; i++)
                {
                    float delta = Mathf.Abs(stick.GetAxisById(stick.AxisElementIdentifiers[i].id)-baseline[i]);
                    if (delta <= largest) continue;
                    largest = delta;
                    candidate = stick.AxisElementIdentifiers[i].id;
                }
            }
            else foreach (var b in stick.ButtonElementIdentifiers)
                if (stick.GetButtonDownById(b.id)) { candidate = b.id; break; }
            if (candidate < 0) return;
            var used = new List<string>();
            foreach (var m in Maps)
                foreach (var e in m.AllMaps)
                    if (e.elementIdentifierId == candidate) used.Add(ActionName(e.actionId));
            for (int i = 0; i < Names.Length; i++)
                if (Buttons(stick)[i].Value == candidate) used.Add(Names[i]);
            conflicts = String.Join(", ", used.ToArray());
        }

        void SaveMap()
        {
            status = "Changed for this session. No Rewired save provider.";
            try
            {
                if (ReInput.userDataStore == null) return;
                ReInput.userDataStore.SaveControllerData(Pilot.id, ControllerType.Joystick, stick.id);
                status = "Controller changes sent to Rewired for saving.";
            }
            catch (Exception ex) { Logger.LogError(ex); status = "Save failed. Change is live for this session."; }
        }

        void Apply()
        {
            if (direct >= 0)
            {
                var entries = Buttons(stick);
                for (int i = 0; i < entries.Length; i++)
                    if (entries[i].Value == candidate) entries[i].Value = -1;
                entries[direct].Value = candidate;
                status = Names[direct] + " saved.";
            }
            else
            {
                foreach (var e in map.AllMaps)
                    if (e.actionId == target.id && e.elementIdentifierId == candidate)
                    { status = "Already assigned."; Cancel(); return; }
                if (map.CreateElementMap(target.id, Pole.Positive, candidate,
                    axis ? ControllerElementType.Axis : ControllerElementType.Button, AxisRange.Full, invert)) SaveMap();
                else status = "Rewired rejected this binding.";
            }
            Cancel();
        }

        void OnGUI()
        {
            if (!open || !ReInput.isReady) return;
            GUI.depth = -100;
            window = GUILayout.Window(GetInstanceID(), window, Draw, "NO-HOTAS    /    Controller bindings",
                GUILayout.Width(window.width), GUILayout.Height(window.height));
        }

        bool Match(string text) { return text.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0; }
        string Label(int id)
        {
            if (id < 0) return "Unbound";
            var element = stick.GetElementIdentifierById(id);
            return element == null ? "Missing #" + id : element.name + "  [" + id + "]";
        }

        void Draw(int id)
        {
            if (GUILayout.Button("Close", GUILayout.Width(75))) { Cancel(); open = false; return; }
            if (stick == null) { GUILayout.Label("No assigned joystick. Add one in the game's Controls menu."); return; }
            if (listening)
            {
                GUILayout.Label(stick.name + "    /    " + (direct >= 0 ? Names[direct] : target.name));
                if (candidate < 0) GUILayout.Label(axis ? "Move an axis through at least 35% of center-to-end travel." : "Press a joystick button.");
                else
                {
                    GUILayout.Label(Label(candidate));
                    if (axis)
                    {
                        invert = GUILayout.Toggle(invert, "Invert");
                        GUILayout.Label("Live: " + (stick.GetAxisById(candidate)*(invert ? -1 : 1)).ToString("F2"));
                    }
                    if (conflicts.Length > 0) GUILayout.Label("Already used by: " + conflicts + ". Native bindings stay; duplicate direct buttons move.");
                    if (GUILayout.Button(conflicts.Length == 0 ? "Apply" : "Apply anyway")) { Apply(); return; }
                }
                if (GUILayout.Button("Cancel")) Cancel();
                return;
            }
            var sticks = Pilot.controllers.Joysticks;
            if (GUILayout.Button("Device  " + (sticks.IndexOf(stick)+1) + "/" + sticks.Count + "    " + stick.name + "    >"))
                Select(sticks[(sticks.IndexOf(stick)+1)%sticks.Count]);
            if (map != null)
            {
                var maps = Maps;
                if (GUILayout.Button("Map: " + ReInput.mapping.GetMapCategory(map.categoryId).name + "    Layout " + map.layoutId +
                    (map.enabled ? "   /   active" : "   /   inactive") + "    >"))
                    map = maps[(maps.IndexOf(map)+1)%maps.Count];
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label("Search", GUILayout.Width(60));
            filter = GUILayout.TextField(filter);
            if (GUILayout.Button("Clear", GUILayout.Width(65))) filter = "";
            GUILayout.EndHorizontal();
            GUILayout.Label(status);
            scroll = GUILayout.BeginScrollView(scroll);
            GUILayout.Label(failed ? "DIRECT CONTROLS UNAVAILABLE — check BepInEx log" : "DIRECT COUNTERMEASURES    /    hold to deploy");
            for (int i = 0; i < Names.Length && !failed; i++)
            {
                if (!Match(Names[i])) continue;
                var entry = Buttons(stick)[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(Names[i], GUILayout.Width(175));
                bool down = entry.Value >= 0 && stick.GetButtonIndexById(entry.Value) >= 0 && stick.GetButtonById(entry.Value);
                if (GUILayout.Button(Label(entry.Value) + (down ? "   ON" : ""))) StartCapture(null, i);
                if (entry.Value >= 0 && GUILayout.Button("Remove", GUILayout.Width(80))) entry.Value = -1;
                GUILayout.EndHorizontal();
            }
            GUILayout.Label(map == null ? "No native map. Configure the controller in game first." : "GAME CONTROLS    /    changes save immediately");
            if (map != null) foreach (var action in ReInput.mapping.UserAssignableActions)
            {
                if (!Match(action.name)) continue;
                GUILayout.BeginHorizontal();
                GUILayout.Label(action.name, GUILayout.Width(175));
                if (GUILayout.Button(action.type == InputActionType.Axis ? "+ Axis" : "+ Button", GUILayout.Width(85))) StartCapture(action, -1);
                GUILayout.BeginVertical();
                foreach (var e in map.AllMaps)
                {
                    if (e.actionId != action.id) continue;
                    GUILayout.BeginHorizontal();
                    bool analog = e.elementType == ControllerElementType.Axis;
                    string live = analog ? "   " + stick.GetAxisById(e.elementIdentifierId).ToString("F2") :
                        stick.GetButtonById(e.elementIdentifierId) ? "   ON" : "";
                    GUILayout.Label(e.elementIdentifierName + live);
                    if (analog && GUILayout.Button(e.invert ? "Inverted" : "Invert", GUILayout.Width(75))) { e.invert = !e.invert; SaveMap(); }
                    bool remove = GUILayout.Button("Remove", GUILayout.Width(80));
                    GUILayout.EndHorizontal();
                    if (remove) { if (map.DeleteElementMap(e.id)) SaveMap(); break; }
                }
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUI.DragWindow(new Rect(0,0,window.width,20));
        }
    }
}

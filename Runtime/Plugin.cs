using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Rewired;
using UnityEngine;

[assembly: System.Reflection.AssemblyVersion("0.7.0.0")]

namespace NoHotas
{
    [BepInPlugin(Id, "NO-HOTAS", "0.7.0")]
    [BepInDependency(CnoId, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        const string Id = "local.nuclearoption.hotas";
        const string CnoId = "com.cnoevil.nuclearoption.overhaul";
        static Plugin self;
        Harmony harmony;
        readonly Dictionary<Joystick, ConfigEntry<int>[]> devices = new Dictionary<Joystick, ConfigEntry<int>[]>();
        readonly Dictionary<Joystick, ConfigEntry<bool>[]> tapModes = new Dictionary<Joystick, ConfigEntry<bool>[]>();
        Joystick stick;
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

        ConfigEntry<int>[] Buttons(Joystick j)
        {
            ConfigEntry<int>[] entries;
            if (devices.TryGetValue(j, out entries)) return entries;
            string key = j.deviceInstanceGuid.ToString("N");
            if (j.deviceInstanceGuid == Guid.Empty)
                key = "Slot_" + j.id + "_" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(j.hardwareIdentifier ?? j.name)).TrimEnd('=');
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
            var sticks = p.controllers.Joysticks;
            int count = cno == null ? 3 : AirbrakeSlot;
            int best = count;
            for (int n = 0; n < sticks.Count; n++)
            {
                var j = sticks[n];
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
        IList<ControllerMap> Maps { get { return Pilot.controllers.maps.GetMaps(stick); } }
        void Select(Joystick j)
        {
            Cancel();
            stick = j;
            map = null;
            scrollTop = 0;
            if (j == null) return;
            foreach (var m in Maps)
                if (map == null || (m.enabled && (!map.enabled || m.AllMaps.Count > map.AllMaps.Count))) map = m;
        }

        void Update()
        {
            if (!ReInput.isReady) return;
            if (owner && (!GameManager.flightControlsEnabled || !Application.isFocused || failed ||
                Time.frameCount - lastQuery > 1)) Release();
            if (!open || !page) return;
            var sticks = Pilot.controllers.Joysticks;
            if (stick == null ? sticks.Count > 0 : !sticks.Contains(stick) ||
                (map != null && !Maps.Contains(map)) || (map == null && Maps.Count > 0))
                Select(stick != null && sticks.Contains(stick) ? stick : sticks.Count == 0 ? null : sticks[0]);
            if (listening && candidate < 0)
            {
                if (!Application.isFocused || Time.unscaledTime > deadline) { Cancel(); status = "Capture cancelled."; }
                else Capture();
            }
            RefreshPage();
        }

        void Cancel()
        {
            listening = false;
            candidate = direct = -1;
            target = null;
            replacing = null;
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
            axis = existing != null ? existing.elementType == ControllerElementType.Axis :
                action != null && action.type == InputActionType.Axis;
            invert = existing != null && existing.invert;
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
            for (int i = 0; i < Names.Count; i++)
                if (Buttons(stick)[i].Value == candidate) used.Add(Names[i]);
            conflicts = String.Join(", ", used.ToArray());
            dirty = true;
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
                var kind = axis ? ControllerElementType.Axis : ControllerElementType.Button;
                bool changed = replacing == null
                    ? map.CreateElementMap(target.id, Pole.Positive, candidate, kind, AxisRange.Full, invert)
                    : map.ContainsElementMap(replacing) && map.ReplaceElementMap(replacing.id, target.id,
                        replacing.axisContribution, candidate, kind, replacing.axisRange, invert);
                if (changed) SaveMap();
                else status = "Rewired rejected this binding.";
            }
            Cancel();
        }

        bool Match(string text) { return text.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0; }
        string Label(int id)
        {
            if (id < 0) return "Unbound";
            var element = stick.GetElementIdentifierById(id);
            return element == null ? "Missing #" + id : element.name + "  [" + id + "]";
        }

    }
}

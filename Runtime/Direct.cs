using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using CnoEvil.Core;
using CnoEvil.Patches;
using HarmonyLib;
using Rewired;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        static readonly string[] Names = { "Flares", "ECM", "Chaff", "Decoys" };
        Aircraft owner;
        byte selected, previous;
        float minimumHold;
        int lastQuery;
        bool failed;

        // Change just the pilot's trigger query. The game's flight and G-LOC
        // checks still run, and all other Rewired consumers remain untouched.
        static IEnumerable<CodeInstruction> ReplaceQuery(IEnumerable<CodeInstruction> input)
        {
            var code = new List<CodeInstruction>(input);
            var get = AccessTools.Method(typeof(Player), "GetButton", new[] { typeof(string) });
            int count = 0;
            for (int i = 1; i < code.Count; ++i)
                if (code[i-1].opcode == OpCodes.Ldstr && (string)code[i-1].operand == "Countermeasures" && code[i].Calls(get))
                {
                    code[i].opcode = OpCodes.Call;
                    code[i].operand = AccessTools.Method(typeof(Plugin), "Trigger");
                    count++;
                }
            if (count != 1) throw new InvalidOperationException("Unexpected pilot input code");
            return code;
        }

        static bool Trigger(Player player, string action)
        {
            bool native = player.GetButton(action);
            if (!self || self.failed) return native;
            try { return self.ReadTrigger(player, native); }
            catch (Exception ex)
            {
                self.failed = true;
                self.Logger.LogError(ex);
                return native;
            }
        }

        static int Station(CountermeasureManager manager, int type)
        {
            var stations = ChaffDispenserSetup.Stations(manager);
            if (stations == null) return -1;
            for (int i = 0; i < stations.Count && i < 255; ++i)
            {
                object s = stations[i];
                int kind = DecoyDispenserSetup.IsDecoyStation(s) ? 3 :
                    ChaffDispenserSetup.IsChaffStation(s) ? 2 :
                    ChaffDispenserSetup.FirstCountermeasure(s) is RadarJammer ? 1 :
                    ChaffDispenserSetup.FirstCountermeasure(s) is FlareEjector ? 0 : -1;
                if (kind == type && !CountermeasureManager_NextCountermeasure_Patch.Blocked(manager, i))
                    return i;
            }
            return -1;
        }

        void Release()
        {
            var a = owner;
            owner = null;
            if (!a || !GameManager.IsLocalAircraft(a) || CountermeasureProgram.Runs(a)) return;
            var manager = a.countermeasureManager;
            byte? current = manager.activeIndex;
            if (current == selected && previous < manager.StationCount &&
                !CountermeasureManager_NextCountermeasure_Patch.Blocked(manager, previous))
                current = previous;
            if (current.HasValue && current.Value < manager.StationCount)
            {
                a.Countermeasures(false, current);
                manager.UpdateHUD();
            }
        }

        bool ReadTrigger(Player player, bool native)
        {
            lastQuery = Time.frameCount;
            Aircraft a;
            if (!GameManager.GetLocalAircraft(out a) || !a || a.disabled || a.radarAlt <= .2f ||
                !Application.isFocused || open || native || player.GetButtonDown("Next Countermeasure"))
            {
                Release();
                return native;
            }
            if (owner != a) owner = null;
            if (CountermeasureProgram.Runs(a)) { owner = null; return native; }
            int type = Held(player);
            if (type < 0 && !owner) return native;
            var manager = a.countermeasureManager;
            if (owner && Time.time < minimumHold && manager.activeIndex == selected) return true;
            int index = type < 0 ? -1 : Station(manager, type);
            if (index < 0) { Release(); return native; }
            if (owner && selected == index && manager.activeIndex == selected) return true;
            if (!owner) previous = manager.activeIndex.GetValueOrDefault();
            owner = a;
            selected = (byte)index;
            minimumHold = Time.time + .10f;
            // A station change must reach the game even if the trigger is already down.
            if (a.countermeasureTrigger) a.Countermeasures(true, selected);
            else manager.activeIndex = selected;
            manager.UpdateHUD();
            return true;
        }
    }
}

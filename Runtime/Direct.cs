using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Reflection;
using HarmonyLib;
using Rewired;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        const int AirbrakeSlot = 4;
        readonly List<string> Names = new List<string> { "Flares", "ECM", "Chaff", "Decoys", "Airbrake" };
        Aircraft owner;
        byte selected, previous;
        float minimumHold;
        int lastQuery;
        bool failed;
        static CnoSupport cno;

        static bool Requested(bool tap, bool pressed, bool held)
        {
            // The pilot query stretches a single press to the minimum trigger duration.
            return tap ? pressed : held;
        }

        // Resolve only the installed plugin. Never load a content mod on a vanilla client.
        sealed class CnoSupport
        {
            public readonly Func<Aircraft,bool> Running;
            public readonly Func<CountermeasureManager,int,bool> Blocked, Decoy;
            public readonly Func<bool> Active;

            static T Bind<T>(Assembly dll, string type, string name) where T : class
            {
                var method = dll.GetType("CnoEvil." + type, true).GetMethod(name, BindingFlags.Public | BindingFlags.Static);
                return (T)(object)Delegate.CreateDelegate(typeof(T), method);
            }

            public CnoSupport(Assembly dll)
            {
                Running = Bind<Func<Aircraft,bool>>(dll,"Core.CountermeasureProgram","Runs");
                Blocked = Bind<Func<CountermeasureManager,int,bool>>(dll,"Patches.CountermeasureManager_NextCountermeasure_Patch","Blocked");
                Decoy = Bind<Func<CountermeasureManager,int,bool>>(dll,"Core.DecoyDispenserSetup","IsDecoyIndex");
                Active = Bind<Func<bool>>(dll,"Config.CnoEvilConfig","get_IsModActive");
            }
        }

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
            try { return self.ReadTrigger(player, native || self.AdvancedTrigger()); }
            catch (Exception ex)
            {
                self.failed = true;
                self.Logger.LogError(ex);
                return native;
            }
        }

        static int Station(CountermeasureManager manager, int type)
        {
            if (type == 3 && (cno == null || !cno.Active())) return -1;
            byte? saved = manager.activeIndex;
            try
            {
                // The public getter reads the local selection. Restore it even on a failed lookup.
                for (int i = 0; i < manager.StationCount && i < 255; ++i)
                {
                    if (cno != null && cno.Blocked(manager,i)) continue;
                    manager.activeIndex = (byte)i;
                    var equipment = manager.GetActiveCountermeasure();
                    int kind = cno != null && cno.Decoy(manager,i) ? 3 :
                        equipment is ChaffEjector ? 2 : equipment is RadarJammer ? 1 :
                        equipment is FlareEjector ? 0 : -1;
                    if (kind == type) return i;
                }
                return -1;
            }
            finally { manager.activeIndex = saved; }
        }

        void Release()
        {
            var a = owner;
            owner = null;
            if (!a || !GameManager.IsLocalAircraft(a) || (cno != null && cno.Running(a))) return;
            var manager = a.countermeasureManager;
            byte? current = manager.activeIndex;
            if (current == selected && previous < manager.StationCount &&
                (cno == null || !cno.Blocked(manager, previous)))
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
                !Application.isFocused || open || native || player.GetButtonDown("Next Countermeasure") || AdvancedCycle())
            {
                Release();
                return native;
            }
            if (owner != a) owner = null;
            if (cno != null && cno.Running(a)) { owner = null; return native; }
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

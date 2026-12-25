using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using Rewired;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        ConfigEntry<KeyCode> brakeKey;
        bool airbrakesReady;

        void InstallAirbrakes()
        {
            if (!Config.Bind("Flight", "SeparateAirbrake", true,
                "Use manual airbrakes instead of automatic deployment at idle. Restart to apply.").Value) return;
            brakeKey = Config.Bind("Flight", "AirbrakeKey", KeyCode.Backslash,
                "Hold to deploy airbrakes. None disables the keyboard binding.");
            var change = new HarmonyMethod(typeof(Plugin), "ChangeIdleTest");
            harmony.Patch(AccessTools.Method(typeof(ThrottleGauge), "UpdateThrottleDisplay"), transpiler: change);
            harmony.Patch(AccessTools.Method(typeof(PhysicalThrottleGauge), "UpdateText"), transpiler: change);
            harmony.Patch(AccessTools.Method(typeof(ThrottleGauge), "Refresh"),
                prefix: new HarmonyMethod(typeof(Plugin), "RefreshBrake"));
            harmony.Patch(AccessTools.Method(typeof(PhysicalThrottleGauge), "Refresh"),
                prefix: new HarmonyMethod(typeof(Plugin), "RefreshPhysicalBrake"));
            harmony.Patch(AccessTools.Method(typeof(Airbrake), "Update"), transpiler: change);
            airbrakesReady = true;
            Logger.LogInfo("Manual airbrakes enabled. Hold " + brakeKey.Value + " or bind HOTAS > Flight > Airbrake.");
        }

        bool BrakeHeld()
        {
            if (open || !Application.isFocused || !GameManager.flightControlsEnabled) return false;
            // CNO-Extensions uses Ctrl+Backslash for the outer displays.
            if (brakeKey.Value != KeyCode.None && Input.GetKey(brakeKey.Value) &&
                (brakeKey.Value != KeyCode.Backslash || !(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))) return true;
            if (!ReInput.isReady) return false;
            if (SamplePilot() && heldActions.Contains("Airbrake")) return true;
            var player = Pilot;
            for (int i = 1; i <= player.controllers.Joysticks.Count; i++)
            {
                var j = DeviceAt(player,i);
                if (j==null) continue;
                int id = Buttons(j)[AirbrakeSlot].Value;
                if (id >= 0 && j.GetButtonIndexById(id) >= 0 && j.GetButtonById(id)) return true;
            }
            return false;
        }

        // Only substitute the operand of the idle comparison. Never write the engine input.
        static float BrakeComparison(float original, ControlInputs inputs)
        {
            Aircraft aircraft;
            if (!self || !self.airbrakesReady || inputs == null ||
                !GameManager.GetLocalAircraft(out aircraft) || aircraft.GetInputs() != inputs) return original;
            return self.BrakeHeld() ? 0f : 1f;
        }

        static IEnumerable<CodeInstruction> ChangeIdleTest(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            Type type = original.DeclaringType;
            bool part = type == typeof(Airbrake);
            bool physical = type == typeof(PhysicalThrottleGauge);
            var inputs = AccessTools.Field(type, part ? "controlInputs" : "inputs");
            var throttle = AccessTools.Field(typeof(ControlInputs), "throttle");
            var flag = part ? null : AccessTools.Field(type, "airbrake");
            int match = -1;
            for (int i = 0; i + 2 < code.Count; i++)
            {
                if (physical ? code[i].opcode != OpCodes.Ldarg_1 : !code[i].LoadsField(throttle)) continue;
                int guard = i - (physical ? 2 : 4);
                if (!part && (guard < 0 || !code[guard].LoadsField(flag))) continue;
                if (code[i+1].opcode != OpCodes.Ldc_R4 || (float)code[i+1].operand != (physical ? .001f : 0f)) continue;
                if (match >= 0) throw new InvalidOperationException("Ambiguous airbrake check in " + original);
                match = i;
            }
            if (match < 0 || inputs == null) throw new InvalidOperationException("Missing airbrake check in " + original);
            code.InsertRange(match + 1, new[] {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, inputs),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Plugin), "BrakeComparison"))
            });
            return code;
        }

        // The gauges normally skip text updates while the throttle is stationary.
        sealed class GaugeState { public float comparison = -1f; }
        static readonly ConditionalWeakTable<object,GaugeState> gauges = new ConditionalWeakTable<object,GaugeState>();

        static void RefreshBrake(object __instance, ControlInputs ___inputs, ref float ___throttlePrev)
        {
            if (___inputs == null) return;
            var state = gauges.GetOrCreateValue(__instance);
            float comparison = BrakeComparison(___inputs.throttle, ___inputs);
            if (state.comparison != comparison) ___throttlePrev = -1f;
            state.comparison = comparison;
        }

        static void RefreshPhysicalBrake(object __instance, ControlInputs ___inputs, ref float ___textThrottlePrev)
        {
            RefreshBrake(__instance, ___inputs, ref ___textThrottlePrev);
        }
    }
}

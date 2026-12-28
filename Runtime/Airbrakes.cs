using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.Jobs;
using NuclearOption.PhysicalHUD;
using Rewired;
using TMPro;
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
            var display = new HarmonyMethod(typeof(Plugin), "RefreshBrake");
            harmony.Patch(AccessTools.Method(typeof(ThrottleGauge), "Refresh"), postfix: display);
            harmony.Patch(AccessTools.Method(typeof(PhysicalThrottleGauge), "Refresh"), postfix: display);
            harmony.Patch(AccessTools.Method(typeof(Airbrake), "Update"), transpiler: change,
                postfix: new HarmonyMethod(typeof(Plugin), "MeasureBrake"));
            harmony.Patch(AccessTools.Method(typeof(ControlSurface),"UpdateJobFields"),
                transpiler:new HarmonyMethod(typeof(Plugin),"SplitInput"));
            harmony.Patch(AccessTools.Method(typeof(ControlSurface),"ApplyJobFields"),
                postfix:new HarmonyMethod(typeof(Plugin),"MeasureSplit"));
            airbrakesReady = true;
            Logger.LogInfo("Independent airbrakes enabled. Bind HOTAS > Flight > Airbrake.");
        }

        BrakeState brakes;
        partial void SetBrakeGesture(Binding binding)
        {
            if (Current.toggleBrake) binding.gesture=Gesture.Toggle;
        }

        partial void ResetBrakeSettings()
        {
            Current.toggleBrake=Current.landingBrake=Current.hideBrake=false;
        }
        int commandFrame=-1, measuredFrame=-1;
        float command, measured, measuredAt;
        ControlInputs loggedSplit;
        ControlInputs measuredInputs;
        int brakeHudSlot=-1;
        bool hideBrake, brakeHudOverride;

        void ResetBrakes()
        {
            brakes=new BrakeState();
            commandFrame=measuredFrame=-1;
            measuredInputs=null;
            hideBrake=brakeHudOverride=false;
        }

        float BrakeCommand(Aircraft a, ControlInputs inputs)
        {
            if (!SamplePilot() || localPilot!=a) return 0f;
            // Each surface updates separately. Consume a toggle edge once per frame.
            if (commandFrame==Time.frameCount) return command;
            bool held=heldActions.Contains("Airbrake"), toggle=false, landing=false;
            hideBrake=false;
            foreach (var pair in running)
            {
                var device=pair.Key;
                var setup=pair.Value;
                if (device is Keyboard)
                {
                    landing=setup.landingBrake;
                    hideBrake=setup.hideBrake;
                    var key=brakeKey.Value;
                    if (key==KeyCode.None || (key==KeyCode.Backslash &&
                        (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))) continue;
                    if (setup.toggleBrake) toggle|=Input.GetKeyDown(key);
                    else held|=Input.GetKey(key);
                }
                else
                {
                    int id=Buttons(device)[AirbrakeSlot].Value;
                    if (id<0 || device.GetButtonIndexById(id)<0) continue;
                    if (setup.toggleBrake) toggle|=device.GetButtonDownById(id);
                    else held|=device.GetButtonById(id);
                }
            }
            AxisTune tune;
            float axisValue=axesNow.TryGetValue("Airbrake",out tune)
                ? tune.Output(sources["Airbrake"].GetAxisById(tune.element),false) : 0f;
            command=brakes.Step(landing,a.gearDeployed,a.radarAlt,a.speed,inputs.throttle,held,toggle,axisValue);
            commandFrame=Time.frameCount;
            return command;
        }

        static bool LocalBrake(ControlInputs inputs, out Aircraft a)
        {
            a=null;
            return self && self.airbrakesReady && inputs!=null && GameManager.GetLocalAircraft(out a)
                && a.GetInputs()==inputs;
        }

        static float BrakeTarget(float stock, ControlInputs inputs)
        {
            Aircraft a;
            return LocalBrake(inputs,out a) && self.pilotHooks ? self.BrakeCommand(a,inputs) : stock;
        }

        // Keep the numeric throttle reading independent of brake deployment.
        static float BrakeComparison(float original, ControlInputs inputs)
        {
            Aircraft a;
            return LocalBrake(inputs,out a) && self.pilotHooks ? 1f : original;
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
            if (part)
            {
                // Both idle branches converge at stloc.0. Override only this initial
                // target, before reverse thrust and the game's normal rate limiting.
                int store=match+6;
                if (store+2>=code.Count || code[store].opcode!=OpCodes.Stloc_0 ||
                    !code[store+2].LoadsField(AccessTools.Field(type,"deployWithReverseThrust")))
                    throw new InvalidOperationException("Airbrake target changed");
                code.InsertRange(store+1,new[] {
                    new CodeInstruction(OpCodes.Ldloc_0),
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Ldfld,inputs),
                    new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Plugin),"BrakeTarget")),
                    new CodeInstruction(OpCodes.Stloc_0)
                });
                return code;
            }
            code.InsertRange(match + 1, new[] {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, inputs),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Plugin), "BrakeComparison"))
            });
            return code;
        }

        // Split panels use the Burst job instead of Airbrake.Update. Intercept the
        // completed job input copy on the main thread, before the job is scheduled.
        static IEnumerable<CodeInstruction> SplitInput(IEnumerable<CodeInstruction> instructions)
        {
            var code=new List<CodeInstruction>(instructions);
            var field=AccessTools.Field(typeof(ControlSurfaceFields),"controlInputs");
            int end=code.FindIndex(c=>c.opcode==OpCodes.Stfld && field.Equals(c.operand));
            if (end<1 || code[end-1].opcode!=OpCodes.Ldloc_0 || end!=code.Count-2)
                throw new InvalidOperationException("Unexpected control surface job input layout");
            // Preserve the managed reference to ControlSurfaceFields across stfld.
            code.Insert(end-1,new CodeInstruction(OpCodes.Dup));
            int pos=end+2;
            foreach (string name in new[]{"maxSplit","yawSplitFactor","controlInputs","locked"})
            {
                code.Insert(pos++,new CodeInstruction(OpCodes.Ldarg_0));
                code.Insert(pos++,new CodeInstruction(OpCodes.Ldfld,AccessTools.Field(typeof(ControlSurface),name)));
            }
            code.Insert(pos,new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Plugin),"SetSplitInput")));
            return code;
        }

        static void SetSplitInput(ref ControlSurfaceFields job,float max,float yawFactor,ControlInputs inputs,bool locked)
        {
            if (max<=0f) return;
            // These fields persist between jobs, including after a change of pilot.
            job.maxSplit=max;
            job.yawSplitFactor=yawFactor;
            Aircraft a;
            if (!LocalBrake(inputs,out a) || !self.pilotHooks) return;
            if (locked)
            {
                // Stock locked surfaces receive zeroed inputs, which also means idle.
                job.controlInputs.throttle=1f;
                return;
            }
            float requested=self.BrakeCommand(a,inputs);
            if (self.loggedSplit!=inputs)
            {
                self.loggedSplit=inputs;
                self.Logger.LogInfo("Split airbrake control active: "+Model(a));
            }
            // The job selects maxSplit at zero throttle and otherwise selects zero.
            // Fold yaw into the target once. Keep a positive limit while closing
            // because the job skips the servo completely when maxSplit is zero.
            SplitBrake.Encode(requested,job.controlInputs.yaw,yawFactor,max,
                out job.controlInputs.throttle,out job.maxSplit);
            job.yawSplitFactor=0f;
        }

        static void MeasureSplit(ControlInputs ___controlInputs,float ___maxSplit,float ___splitAmount)
        {
            if (___maxSplit>0f) MeasureBrake(___controlInputs,___splitAmount/___maxSplit);
        }

        static void MeasureBrake(ControlInputs ___controlInputs, float ___openAmount)
        {
            Aircraft a;
            if (!LocalBrake(___controlInputs,out a)) return;
            if (self.measuredFrame!=Time.frameCount || self.measuredInputs!=___controlInputs)
                self.measured=0;
            self.measuredInputs=___controlInputs;
            self.measuredFrame=Time.frameCount;
            self.measuredAt=Time.unscaledTime;
            self.measured=Mathf.Max(self.measured,___openAmount);
        }

        sealed class GaugeState { public TMP_Text label; public int percent=-1; }
        readonly ConditionalWeakTable<TMP_Text,GaugeState> gauges=new ConditionalWeakTable<TMP_Text,GaugeState>();

        static void RefreshBrake(ControlInputs ___inputs, TMP_Text ___throttleReading)
        {
            var source=___throttleReading;
            if (!self || !source) return;
            var state=self.gauges.GetOrCreateValue(source);
            Aircraft a;
            bool local=LocalBrake(___inputs,out a) && self.pilotHooks;
            // Aircraft-specific throttle regions can write AIRBRAKE independently
            // of the stock idle check. Correct the final reading on either HUD.
            if (local && IsBrakeLabel(source.text))
                source.text=Mathf.RoundToInt(Mathf.Clamp01(___inputs.throttle)*100f)+"%";
            if (!local || (self.hideBrake ^ self.brakeHudOverride) ||
                self.measuredInputs!=___inputs || Time.unscaledTime-self.measuredAt>.5f)
            {
                if (state.label) state.label.enabled=false;
                return;
            }
            if (!state.label)
            {
                var go=new GameObject("NO-HOTAS Airbrake",typeof(RectTransform));
                go.layer=source.gameObject.layer;
                var rect=(RectTransform)go.transform;
                rect.SetParent(source.transform,false);
                // TMP glyph positions are relative to the parent text's pivot.
                // Start at the throttle digits instead of centering over the bracket.
                rect.anchorMin=rect.anchorMax=new Vector2(source.rectTransform.pivot.x,.5f);
                rect.pivot=new Vector2(0f,.5f);
                float size=source.fontSize*(source is TextMeshPro ? .1f : 1f);
                rect.sizeDelta=new Vector2(size*10.5f,size*1.2f);
                rect.anchoredPosition=new Vector2(0,size*1.28f);
                var text=(TMP_Text)go.AddComponent(source.GetType());
                text.font=source.font;
                text.fontSharedMaterial=source.fontSharedMaterial;
                text.fontSize=source.fontSize*.70f;
                text.richText=true;
                text.textWrappingMode=TextWrappingModes.NoWrap;
                text.alignment=TextAlignmentOptions.Left;
                text.raycastTarget=false;
                state.label=text;
                state.percent=-1;
                self.Logger.LogInfo("Airbrake HUD attached: "+source.GetType().Name);
            }
            var info=source.textInfo;
            if (info!=null && info.characterCount>0)
            {
                var rect=state.label.rectTransform;
                var pos=rect.anchoredPosition;
                float left=info.characterInfo[0].origin;
                if (!Mathf.Approximately(pos.x,left)) rect.anchoredPosition=new Vector2(left,pos.y);
            }
            int pct=Mathf.RoundToInt(Mathf.Clamp01(self.measured)*100f);
            state.label.enabled=source.enabled;
            var tint=source.color;
            if (pct==0) tint.a*=.78f;
            state.label.color=tint;
            if (state.percent==pct) return;
            state.percent=pct;
            state.label.text=BrakeGaugeText(pct,source.font.HasCharacter('|') ? '|' : 'I');
        }

        // Fixed-width cells keep the scale and digits steady as the panels move.
        static string BrakeGaugeText(int pct,char tick)
        {
            int lit=pct==0 ? 0 : Math.Max(1,pct/10);
            return "<size=85%>AIRBRK</size> <mspace=0.28em>"+new string(tick,lit)+
                "<alpha=#28>"+new string(tick,10-lit)+"<alpha=#FF></mspace> "+
                "<mspace=0.60em>"+pct.ToString()+"</mspace>%";
        }

        static bool IsBrakeLabel(string text)
        {
            return text!=null && String.Equals(text.Trim(),"AIRBRAKE",StringComparison.OrdinalIgnoreCase);
        }
    }
}

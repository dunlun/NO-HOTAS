using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Rewired;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        static readonly string[] FlightButtons = {
            "Gear up","Gear down","Engine on","Engine off","Radar on","Radar off",
            "Gear","Radar","Toggle Engine","Nav Lights","Brake","Free Look","Axis Modifier",
            "Next Weapon","Previous Weapon","Link Guns","Turret Control","Fire","Next Countermeasure"
        };
        static readonly string[] FlightAxes = {"Pitch","Roll","Yaw","Throttle","Custom Axis 1"};
        readonly HashSet<string> heldActions=new HashSet<string>(), pressedActions=new HashSet<string>(),
            releasedActions=new HashSet<string>();
        readonly Dictionary<string,AxisTune> axesNow=new Dictionary<string,AxisTune>();
        readonly Dictionary<string,Joystick> sources=new Dictionary<string,Joystick>();
        readonly Dictionary<Controller,Setup> running=new Dictionary<Controller,Setup>();
        int advancedFrame=-1;
        Aircraft localPilot;
        bool pilotHooks;

        void InstallPilotInput()
        {
            foreach (string method in new[]{"PlayerControls","PlayerAxisControls","PlayerThrottleAxis1Controls"})
                harmony.Patch(AccessTools.Method(typeof(PilotPlayerState),method),
                    transpiler:new HarmonyMethod(typeof(Plugin),"PilotQueries"));
            pilotHooks=true;
        }

        // Only replace the game's own local pilot queries. Do not patch Rewired or other players.
        static IEnumerable<CodeInstruction> PilotQueries(IEnumerable<CodeInstruction> instructions)
        {
            bool trigger=false;
            foreach (var c in instructions)
            {
                var m=c.operand as MethodInfo;
                if (!trigger && m!=null && m.DeclaringType==typeof(Player) && (c.opcode==OpCodes.Call || c.opcode==OpCodes.Callvirt)
                    && m.GetParameters().Length==1 && m.GetParameters()[0].ParameterType==typeof(string))
                {
                    switch(m.Name)
                    {
                        case "GetButtonDown": case "GetButtonUp": case "GetButton":
                        case "GetAxis": case "GetAxisRaw": case "GetAxisRawPrev":
                            c.opcode=OpCodes.Call;
                            c.operand=AccessTools.Method(typeof(Plugin),"Pilot"+m.Name);
                            break;
                    }
                }
                trigger=c.opcode==OpCodes.Ldstr && (string)c.operand=="Countermeasures";
                yield return c;
            }
        }

        static string Model(Aircraft a)
        {
            return a && a.definition ? a.definition.name : "";
        }

        void ResetPilot()
        {
            foreach (var setup in running.Values) setup.Reset();
            running.Clear();
            heldActions.Clear(); pressedActions.Clear(); releasedActions.Clear();
            sources.Clear(); axesNow.Clear();
            localPilot=null;
            advancedFrame=-1;
        }

        bool SamplePilot()
        {
            if (!pilotHooks || open || !Application.isFocused || !ReInput.isReady || Time.timeScale<=0 ||
                !GameManager.flightControlsEnabled)
            {
                if (localPilot) ResetPilot();
                return false;
            }
            if (advancedFrame==Time.frameCount) return localPilot;
            try
            {
                Aircraft a;
                if (!GameManager.GetLocalAircraft(out a) || !a || a.disabled) a=null;
                if (!a || a!=localPilot || Time.frameCount-advancedFrame>1) ResetPilot();
                advancedFrame=Time.frameCount;
                localPilot=a;
                if (!a) return false;
                heldActions.Clear(); pressedActions.Clear(); releasedActions.Clear();
                axesNow.Clear(); sources.Clear();
                string model=Model(a);
                var player=Pilot;
                if (running.Count!=0)
                {
                    foreach (var device in running.Keys)
                        if (device is Joystick && !player.controllers.Joysticks.Contains((Joystick)device))
                        {
                            foreach (var profile in running.Values) profile.Reset();
                            running.Clear();
                            break;
                        }
                }
                for (int i=0;i<=player.controllers.Joysticks.Count;i++)
                {
                    var device=DeviceAt(player,i);
                    if (device==null) continue;
                    var profile=Book(device).For(model);
                    Setup old;
                    if (!running.TryGetValue(device,out old) || old!=profile)
                    {
                        profile.Reset();
                        running[device]=profile;
                    }
                    SampleButtons(device,profile);
                    var joy=device as Joystick;
                    if (joy==null) continue;
                    foreach (var axisRule in profile.axes)
                    {
                        if (axesNow.ContainsKey(axisRule.action) || joy.GetAxisIndexById(axisRule.element)<0) continue;
                        axesNow.Add(axisRule.action,axisRule);
                        sources.Add(axisRule.action,joy);
                    }
                }
                return true;
            }
            catch (Exception ex)
            {
                pilotHooks=false;
                ResetPilot();
                Logger.LogError(ex);
                return false;
            }
        }

        static bool Physical(Controller d,int id)
        {
            return id>=0 && d.GetButtonIndexById(id)>=0 && d.GetButtonById(id);
        }

        void SampleButtons(Controller device,Setup profile)
        {
            foreach (var b in profile.buttons)
            {
                if (!Names.Contains(b.action) && Array.IndexOf(FlightButtons,b.action)<0) continue;
                bool layer=b.shift<0 || Physical(device,b.shift);
                bool hasDouble=false,hasLong=false;
                foreach (var other in profile.buttons)
                {
                    if (other.button!=b.button) continue;
                    if (b.shift<0 && Physical(device,other.shift)) layer=false;
                    if (other.shift!=b.shift) continue;
                    if (other.gesture==Gesture.Double) hasDouble=true;
                    if (other.gesture==Gesture.Long) hasLong=true;
                }
                b.state.Step(b.gesture,Physical(device,b.button),layer,Time.unscaledTime,hasDouble,hasLong);
                if (b.state.value) heldActions.Add(b.action);
                if (b.state.down) pressedActions.Add(b.action);
                if (b.state.up) releasedActions.Add(b.action);
            }
        }

        static bool PilotGetButton(Player p,string name)
        {
            return p.GetButton(name) || (self && self.SamplePilot() && self.heldActions.Contains(name));
        }

        static bool PilotGetButtonUp(Player p,string name)
        {
            return p.GetButtonUp(name) || (self && self.SamplePilot() && self.releasedActions.Contains(name));
        }

        static bool PilotGetButtonDown(Player p,string name)
        {
            if (p.GetButtonDown(name)) return true;
            if (!self || !self.SamplePilot()) return false;
            var a=self.localPilot;
            var edges=self.pressedActions;
            if (edges.Contains(name)) return true;
            switch (name)
            {
                case "Gear": return (a.gearState==LandingGear.GearState.LockedExtended && edges.Contains("Gear up")) ||
                    (a.gearState==LandingGear.GearState.LockedRetracted && edges.Contains("Gear down"));
                case "Radar": return a.radar!=null && edges.Contains(a.radar.activated ? "Radar off" : "Radar on");
                case "Toggle Engine": return edges.Contains(a.Ignition ? "Engine off" : "Engine on");
            }
            return false;
        }

        static float Shaped(string name,float original,bool previous)
        {
            AxisTune tune;
            if (!self || !self.SamplePilot() || !self.axesNow.TryGetValue(name,out tune)) return original;
            if (name=="Throttle" && PlayerSettings.throttleUseRelative) return original;
            var joy=self.sources[name];
            float value=previous ? joy.GetAxisPrevById(tune.element) : joy.GetAxisById(tune.element);
            return tune.Output(value,PlayerSettings.throttleUseNegative);
        }
        static float PilotGetAxis(Player p,string name) { return Shaped(name,p.GetAxis(name),false); }
        static float PilotGetAxisRaw(Player p,string name) { return Shaped(name,p.GetAxisRaw(name),false); }
        static float PilotGetAxisRawPrev(Player p,string name) { return Shaped(name,p.GetAxisRawPrev(name),true); }
    }
}

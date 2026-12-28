using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Rewired;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        readonly List<string> modKeys = new List<string>();
        int rangeSlot = -1;
        bool registering;
        bool[] modPressed,modHeld;
        int sampledFrame = -1;
        ModInput replacingMod;
        sealed class ModMap
        {
            public ConfigEntry<string> config;
            public List<ModInput> inputs;
            public void Save() { config.Value=ModInput.Encode(inputs); }
        }
        readonly Dictionary<Controller,ModMap[]> modMaps=new Dictionary<Controller,ModMap[]>();

        ModMap[] ModMaps(Controller device)
        {
            ModMap[] result;
            if (modMaps.TryGetValue(device,out result)) return result;
            var legacy=Buttons(device);
            result=new ModMap[Names.Count];
            string section=DeviceKey(device)+"_ModBindings";
            bool save=Config.SaveOnConfigSet;
            Config.SaveOnConfigSet=false;
            try
            {
                for (int i=AirbrakeSlot+1;i<result.Length;i++)
                {
                    var entry=Config.Bind(section,Names[i],"","Button ID:modifier flags, comma separated. Empty inherits the original binding.");
                    result[i]=new ModMap {config=entry,inputs=ModInput.Decode(entry.Value,legacy[i].Value)};
                }
            }
            finally { Config.SaveOnConfigSet=save; }
            modMaps.Add(device,result);
            return result;
        }

        bool WriteMod()
        {
            var row=ModMaps(editing)[direct];
            if (row.inputs.Exists(b=>b!=replacingMod && b.Matches(candidate,modifiers)))
            { status="Already assigned."; return false; }
            var input=new ModInput(candidate,modifiers);
            if (replacingMod==null) row.inputs.Add(input);
            else
            {
                int index=row.inputs.IndexOf(replacingMod);
                if (index<0) { status="Binding changed. Try again."; return false; }
                row.inputs[index]=input;
            }
            row.Save();
            status=DisplayAction(Names[direct])+" saved.";
            return true;
        }

        // All BepInEx plugins have completed Awake before the first Start.
        // Share only framework delegates so neither plugin requires the other.
        void Start()
        {
            if (self != this) return;
            registering = true;
            if (airbrakesReady)
            {
                brakeHudSlot=Names.Count;
                RegisterButton("Airbrake HUD",null);
            }
            var register = new Func<string,string,Func<bool>>(RegisterButton);
            bool discover=Config.Bind("Mods","DiscoverShortcuts",true,
                "Detect direct BepInEx keyboard checks in other plugins at startup. Restart to change.").Value;
            foreach (var info in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
            {
                if (!info.Instance || info.Instance==this) continue;
                try
                {
                    var type = info.Instance.GetType();
                    var add=new Func<string,string,string,bool,Func<bool>>((key,title,shortcut,held)=>
                        RegisterAction(info,key,title,shortcut,held));
                    var modern=type.GetMethod("RegisterNoHotasV2",BindingFlags.Public|BindingFlags.Instance,
                        null,new[]{add.GetType()},null);
                    var bind = type.GetMethod("RegisterNoHotas", BindingFlags.Public | BindingFlags.Instance,
                        null, new[] { register.GetType() }, null);
                    if (modern!=null) modern.Invoke(info.Instance,new object[]{add});
                    else if (bind != null) bind.Invoke(info.Instance, new object[] { register });
                    else if (info.Metadata.GUID == "local.nuclearoption.cnoextensions")
                        ExtensionButtons(info.Instance);
                    else if (info.Metadata.GUID == CnoId) InstallCnoButtons(type.Assembly);
                    else if (discover) pendingDiscovery.Add(info);
                }
                catch (Exception e) { Logger.LogWarning(info.Metadata.GUID + " controls: " + e); }
            }
            registering = false;
            RefreshModSlots();
            Logger.LogInfo("HOTAS mod buttons: " + String.Join(", ", Names.GetRange(AirbrakeSlot+1,modKeys.Count).ToArray()));
        }

        void RefreshModSlots()
        {
            modPressed = new bool[Names.Count];
            modHeld = new bool[Names.Count];
            sampledFrame=-1;
            devices.Clear();
            modMaps.Clear();
            tapModes.Clear();
            undo.Clear(); redo.Clear();
            dirty=true;
        }

        Func<bool> RegisterButton(string name, string keyboard)
        {
            if (!registering || String.IsNullOrEmpty(name) || Names.Contains(name) ||
                name.IndexOfAny(new[] {'=', '[', ']', '\n', '\r', '\t', '\\', '"', '\''}) >= 0)
                throw new ArgumentException("Invalid or duplicate HOTAS button: " + name);
            int slot = Names.Count;
            Names.Add(name);
            modKeys.Add(keyboard ?? "");
            return () => self && self == this && ReadMod(slot);
        }

        bool ReadMod(int slot)
        {
            return ReadModState(slot,slot==rangeSlot || holdSlots.Contains(slot));
        }

        bool ReadModState(int slot,bool held)
        {
            if (open || listening || modPressed == null || slot <= AirbrakeSlot || slot >= modPressed.Length)
                return false;
            int frame = Time.frameCount;
            if (frame == sampledFrame) return held ? modHeld[slot] : modPressed[slot];
            sampledFrame = frame;
            Array.Clear(modPressed,0,modPressed.Length);
            Array.Clear(modHeld,0,modHeld.Length);
            if (!Application.isFocused || !ReInput.isReady || Time.timeScale <= 0 ||
                (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer))
                return false;
            var player = Pilot;
            if (player == null) return false;
            if (SamplePilot())
                for (int j=AirbrakeSlot+1;j<Names.Count;j++)
                {
                    modPressed[j]=pressedActions.Contains(Names[j]);
                    modHeld[j]=heldActions.Contains(Names[j]);
                }
            for (int i=0; i<=player.controllers.Joysticks.Count; i++)
            {
                var stick = DeviceAt(player,i);
                if (stick == null || (i==0 && !GameManager.flightControlsEnabled)) continue;
                var entries = ModMaps(stick);
                for (int j=AirbrakeSlot+1; j<entries.Length; j++)
                {
                    foreach (var input in entries[j].inputs)
                    {
                        if (!modPressed[j] && input.Active(stick,false)) modPressed[j]=true;
                        if (!modHeld[j] && input.Active(stick,true)) modHeld[j]=true;
                        if (modPressed[j] && modHeld[j]) break;
                    }
                }
            }
            return held ? modHeld[slot] : modPressed[slot];
        }

        // Adapt only the installed CNO input checks. Never synthesize keystrokes
        // or modify shared Unity input: e.g. RightBracket is also GPD Cycle.
        readonly Dictionary<MethodBase,int[]> cnoSlots = new Dictionary<MethodBase,int[]>();
        void ExtensionButtons(BaseUnityPlugin extension)
        {
            Type type = extension.GetType();
            var target = AccessTools.DeclaredMethod(type,"UpdateDisplays");
            var toggle = (ConfigEntry<KeyboardShortcut>)AccessTools.Field(type,"toggle").GetValue(extension);
            var stores = (ConfigEntry<KeyboardShortcut>)AccessTools.Field(type,"storesKey").GetValue(extension);
            int first = Names.Count;
            cnoSlots.Add(target,new[] { first, first+1 });
            harmony.Patch(target,transpiler:new HarmonyMethod(typeof(Plugin),"AddCnoButtons"));
            RegisterButton("CNO-Ext Displays",toggle.Value.ToString());
            RegisterButton("CNO-Ext Outer stores",stores.Value.ToString());
        }

        void InstallCnoButtons(Assembly dll)
        {
            CnoButtons(dll,"Patches.MinimapPatches","CenterMinimizedMap_Prefix",
                "MinimapZoomInKey","Map zoom in","MinimapZoomOutKey","Map zoom out");
            CnoButtons(dll,"Core.CountermeasureProgram","Tick",
                "Program1Key","CM program 1","Program2Key","CM program 2");
            CnoButtons(dll,"Components.CockpitAttitudeDisplay","HandlePageKey","CockpitDisplayPageKey","Display page");
            CnoButtons(dll,"Components.HMDThermalWindow","Update",
                "HMDThermalWindowKey","Thermal window","HMDThermalZoomKey","Thermal zoom");
            CnoButtons(dll,"Components.HMDPortalPages","Update","HMDPortalPagesKey","HMD pages");
            CnoButtons(dll,"Components.TacScreenPortalMFD","HandleKey",
                "PortalMFDLeftPageKey","MFD left","PortalMFDRightPageKey","MFD right",
                "PortalMFDCenterPageKey","MFD center","PortalMFDLowerPageKey","MFD lower",
                "PortalMFDRangeModifierKey","MFD range");
        }

        void CnoButtons(Assembly dll, string type, string method, params string[] pairs)
        {
            int start = Names.Count;
            try
            {
                var target = AccessTools.DeclaredMethod(dll.GetType("CnoEvil."+type,true),method);
                var config = dll.GetType("CnoEvil.Config.CnoEvilConfig",true);
                var slots = new int[pairs.Length/2];
                for (int i=0; i<slots.Length; i++)
                {
                    var field = AccessTools.Field(config,pairs[2*i]);
                    var key = ((ConfigEntry<KeyCode>)field.GetValue(null)).Value;
                    slots[i] = -1;
                    if (key == KeyCode.None) continue; // Disabled in CNO itself.
                    slots[i] = Names.Count;
                    RegisterButton("CNO "+pairs[2*i+1],key.ToString());
                }
                if (Names.Count == start) return;
                cnoSlots.Add(target,slots);
                harmony.Patch(target,transpiler:new HarmonyMethod(typeof(Plugin),"AddCnoButtons"));
                if (method=="HandleKey") { pageSlots = slots; rangeSlot = slots[4]; }
            }
            catch (Exception e)
            {
                modKeys.RemoveRange(start-AirbrakeSlot-1,Names.Count-start);
                Names.RemoveRange(start,Names.Count-start);
                Logger.LogWarning(type+" controls unavailable: "+e.Message);
            }
        }

        static bool WithButton(bool keyboard, int slot)
        {
            return keyboard || (self && self.ReadMod(slot));
        }

        static bool WithPageButton(bool keyboard, int role)
        {
            if (keyboard || !self || role<0 || role>3) return keyboard;
            return self.ReadMod(self.pageSlots[role]);
        }

        int[] pageSlots;
        static IEnumerable<CodeInstruction> AddCnoButtons(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            return RewriteButtons(instructions, original, self.cnoSlots[original]);
        }

        static IEnumerable<CodeInstruction> RewriteButtons(IEnumerable<CodeInstruction> instructions, MethodBase original, int[] slots)
        {
            bool pages = original.Name=="HandleKey";
            int seen = 0;
            foreach (var op in instructions)
            {
                yield return op;
                var call = op.operand as MethodInfo;
                if (call == null || call.ReturnType != typeof(bool)) continue;
                bool tap = call.DeclaringType.FullName=="CnoEvil.Core.TapKey" && call.Name=="Pressed";
                bool shortcut = original.Name=="UpdateDisplays" && call.DeclaringType==typeof(KeyboardShortcut) && call.Name=="IsDown";
                if (original.Name=="UpdateDisplays" && !shortcut) continue;
                if (!shortcut && !tap && !(call.DeclaringType==typeof(Input) &&
                    (call.Name=="GetKeyDown" || (pages && call.Name=="GetKey")))) continue;
                if (pages && seen==0)
                {
                    var role = AccessTools.Field(original.GetParameters()[0].ParameterType,"Role");
                    if (role==null || call.Name!="GetKeyDown") throw new InvalidOperationException("MFD role changed");
                    yield return new CodeInstruction(OpCodes.Ldarg_1);
                    yield return new CodeInstruction(OpCodes.Ldfld,role);
                    yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Plugin),"WithPageButton"));
                }
                else
                {
                    yield return new CodeInstruction(OpCodes.Ldc_I4,slots[pages ? 4 : seen]);
                    yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Plugin),"WithButton"));
                }
                seen++;
            }
            if (seen != (pages ? 2 : slots.Length)) throw new InvalidOperationException("CNO key checks changed");
        }
    }
}

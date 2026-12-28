using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace NoHotas
{
    public sealed partial class Plugin
    {
        readonly Dictionary<string,string> modLabels=new Dictionary<string,string>();
        readonly HashSet<int> holdSlots=new HashSet<int>();
        readonly List<PluginInfo> pendingDiscovery=new List<PluginInfo>();
        readonly Dictionary<MethodBase,Dictionary<FieldInfo,int>> shortcutSlots=
            new Dictionary<MethodBase,Dictionary<FieldInfo,int>>();

        string DisplayAction(string action)
        {
            string label;
            return modLabels.TryGetValue(action,out label) ? label : action;
        }

        static string ModId(string guid,string section,string key)
        {
            if (String.IsNullOrWhiteSpace(guid) || String.IsNullOrWhiteSpace(key))
                throw new ArgumentException("Missing mod or action ID");
            string name="Mod:"+Uri.EscapeDataString(guid)+":"+Uri.EscapeDataString(section)+":"+Uri.EscapeDataString(key);
            if (name.Length>160) throw new ArgumentException("Mod action ID too long");
            return name;
        }

        Func<bool> RegisterAction(PluginInfo info,string key,string title,string shortcut,bool held)
        {
            string id=ModId(info.Metadata.GUID,"",key);
            int slot=Names.Count;
            var read=RegisterButton(id,shortcut);
            modLabels[id]=info.Metadata.Name+" / "+(String.IsNullOrWhiteSpace(title) ? key : title);
            if (held) holdSlots.Add(slot);
            return read;
        }

        // Wait for other plugins' Start methods to finish binding their settings.
        void LateUpdate()
        {
            if (pendingDiscovery.Count==0 || self!=this) return;
            int before=Names.Count;
            registering=true;
            try
            {
                foreach (var info in pendingDiscovery)
                {
                    if (!info.Instance) continue;
                    try { Discover(info); }
                    catch (Exception ex) { Logger.LogWarning(info.Metadata.GUID+" shortcut discovery: "+ex.Message); }
                }
            }
            finally
            {
                registering=false;
                pendingDiscovery.Clear();
                if (Names.Count!=before)
                {
                    RefreshModSlots();
                    Logger.LogInfo("Discovered "+(Names.Count-before)+" additional mod actions.");
                }
            }
        }

        static bool KeyboardOnly(KeyCode key)
        {
            return key!=KeyCode.None && key<KeyCode.Mouse0 && key.ToString()!="WheelUp" && key.ToString()!="WheelDown";
        }

        static bool SupportedShortcut(ConfigEntryBase entry)
        {
            var key=entry as ConfigEntry<KeyCode>;
            if (key!=null) return KeyboardOnly(key.Value);
            var shortcut=entry as ConfigEntry<KeyboardShortcut>;
            if (shortcut==null || !KeyboardOnly(shortcut.Value.MainKey)) return false;
            foreach (var modifier in shortcut.Value.Modifiers) if (!KeyboardOnly(modifier)) return false;
            return true;
        }

        // Only recognize a direct read from a specific configuration field. Never
        // compare shortcut values: two unrelated mods can both use the same key.
        static FieldInfo ShortcutField(List<CodeInstruction> code,int index,out bool held)
        {
            held=false;
            var call=code[index].operand as MethodInfo;
            if (call==null || call.ReturnType!=typeof(bool) || code[index].opcode!=OpCodes.Call) return null;
            int getter=index-1;
            Type config;
            if (call.DeclaringType==typeof(Input) && (call.Name=="GetKeyDown" || call.Name=="GetKey") &&
                call.GetParameters().Length==1 && call.GetParameters()[0].ParameterType==typeof(KeyCode))
            {
                config=typeof(ConfigEntry<KeyCode>);
                held=call.Name=="GetKey";
            }
            else if (call.DeclaringType==typeof(KeyboardShortcut) && (call.Name=="IsDown" || call.Name=="IsPressed"))
            {
                config=typeof(ConfigEntry<KeyboardShortcut>);
                held=call.Name=="IsPressed";
                if (getter<3 || (code[getter].opcode!=OpCodes.Ldloca && code[getter].opcode!=OpCodes.Ldloca_S)) return null;
                int local=LocalIndex(code[getter]);
                var store=code[getter-1];
                if (local<0 || !store.opcode.Name.StartsWith("stloc",StringComparison.Ordinal) || LocalIndex(store)!=local) return null;
                getter-=2;
            }
            else return null;
            if (getter<1) return null;
            var value=code[getter].operand as MethodInfo;
            if (value==null || value.Name!="get_Value" || value.DeclaringType!=config) return null;
            var load=code[getter-1];
            var field=load.operand as FieldInfo;
            return field!=null && field.FieldType==config && (load.opcode==OpCodes.Ldfld || load.opcode==OpCodes.Ldsfld)
                ? field : null;
        }

        static int LocalIndex(CodeInstruction op)
        {
            if (op.opcode==OpCodes.Stloc_0) return 0;
            if (op.opcode==OpCodes.Stloc_1) return 1;
            if (op.opcode==OpCodes.Stloc_2) return 2;
            if (op.opcode==OpCodes.Stloc_3) return 3;
            var local=op.operand as LocalVariableInfo;
            if (local!=null) return local.LocalIndex;
            return op.operand is IConvertible ? Convert.ToInt32(op.operand) : -1;
        }

        void Discover(PluginInfo info)
        {
            const BindingFlags flags=BindingFlags.DeclaredOnly|BindingFlags.Public|BindingFlags.NonPublic|
                BindingFlags.Instance|BindingFlags.Static;
            var type=info.Instance.GetType();
            var entries=new Dictionary<FieldInfo,ConfigEntryBase>();
            foreach (var field in type.GetFields(flags))
            {
                if (field.FieldType!=typeof(ConfigEntry<KeyCode>) && field.FieldType!=typeof(ConfigEntry<KeyboardShortcut>)) continue;
                var entry=field.GetValue(info.Instance) as ConfigEntryBase;
                if (entry!=null && entry.ConfigFile==info.Instance.Config && SupportedShortcut(entry)) entries[field]=entry;
            }
            if (entries.Count==0) return;
            foreach (var method in type.GetMethods(flags))
            {
                if (method.IsAbstract || method.IsSpecialName || method.ContainsGenericParameters) continue;
                int start=Names.Count;
                try
                {
                    var body=method.GetMethodBody();
                    if (body==null || !ReadsShortcut(body.GetILAsByteArray(),entries.Keys)) continue;
                    var code=PatchProcessor.GetOriginalInstructions(method);
                    var slots=new Dictionary<FieldInfo,int>();
                    for (int i=0;i<code.Count;i++)
                    {
                        bool held;
                        var field=ShortcutField(code,i,out held);
                        ConfigEntryBase entry;
                        if (field==null || !entries.TryGetValue(field,out entry) || slots.ContainsKey(field)) continue;
                        var def=entry.Definition;
                        string name=ModId(info.Metadata.GUID,def.Section,def.Key);
                        int slot=Names.IndexOf(name);
                        if (slot<0)
                        {
                            slot=Names.Count;
                            RegisterButton(name,entry.BoxedValue.ToString());
                            modLabels[name]=info.Metadata.Name+" / "+def.Section+" / "+def.Key;
                        }
                        slots[field]=slot;
                    }
                    if (slots.Count==0) continue;
                    shortcutSlots.Add(method,slots);
                    harmony.Patch(method,transpiler:new HarmonyMethod(typeof(Plugin),"AddDiscoveredInputs"));
                    Logger.LogInfo("Mods: "+info.Metadata.Name+"."+method.Name+" ("+slots.Count+" shortcuts)");
                }
                catch (Exception ex)
                {
                    shortcutSlots.Remove(method);
                    for (int i=start;i<Names.Count;i++) modLabels.Remove(Names[i]);
                    modKeys.RemoveRange(start-AirbrakeSlot-1,Names.Count-start);
                    Names.RemoveRange(start,Names.Count-start);
                    Logger.LogWarning("Skipping "+type.Name+"."+method.Name+": "+ex.Message);
                }
            }
        }

        // Cheap prefilter for fields declared on this plugin. The instruction
        // matcher still verifies the complete call before any method is patched.
        static bool ReadsShortcut(byte[] il,IEnumerable<FieldInfo> fields)
        {
            if (il==null) return false;
            for (int i=0;i+4<il.Length;i++)
            {
                if (il[i]!=OpCodes.Ldfld.Value && il[i]!=OpCodes.Ldsfld.Value) continue;
                int token=BitConverter.ToInt32(il,i+1);
                foreach (var field in fields) if (field.MetadataToken==token) return true;
            }
            return false;
        }

        static IEnumerable<CodeInstruction> AddDiscoveredInputs(IEnumerable<CodeInstruction> instructions,MethodBase original)
        {
            return InjectShortcuts(instructions,self.shortcutSlots[original]);
        }

        static IEnumerable<CodeInstruction> InjectShortcuts(IEnumerable<CodeInstruction> instructions,Dictionary<FieldInfo,int> slots)
        {
            var code=new List<CodeInstruction>(instructions);
            var matched=new HashSet<FieldInfo>();
            for (int i=0;i<code.Count;i++)
            {
                yield return code[i];
                bool held;
                var field=ShortcutField(code,i,out held);
                int slot;
                if (field==null || !slots.TryGetValue(field,out slot)) continue;
                matched.Add(field);
                yield return new CodeInstruction(OpCodes.Ldc_I4,slot);
                yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(Plugin),held ? "WithHeldButton" : "WithButton"));
            }
            if (matched.Count!=slots.Count) throw new InvalidOperationException("Shortcut checks changed");
        }

        static bool WithHeldButton(bool native,int slot)
        {
            return native || (self && self.ReadModState(slot,true));
        }
    }
}

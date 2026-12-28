using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using HarmonyLib;

class ModChecks
{
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
            string simple = new AssemblyName(e.Name).Name;
            foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
                if (loaded.GetName().Name == simple) return loaded;
            foreach (string dir in new[] { @"BepInEx\core", @"NuclearOption_Data\Managed", @"BepInEx\plugins\CNO-EVIL" })
            {
                string path = Path.Combine(args[0],dir,simple+".dll");
                if (File.Exists(path)) return Assembly.Load(File.ReadAllBytes(path));
            }
            return null;
        };
        Run(args[0],args[1]);
    }

    static void Run(string root, string dll)
    {
        var type = Assembly.Load(File.ReadAllBytes(dll)).GetType("NoHotas.Plugin",true);
        var id=AccessTools.Method(type,"ModId");
        var aId=id.Invoke(null,new object[]{"sample.one","Keys","Toggle"});
        var bId=id.Invoke(null,new object[]{"sample.two","Keys","Toggle"});
        if (aId.Equals(bId) || !aId.Equals(id.Invoke(null,new object[]{"sample.one","Keys","Toggle"})))
            throw new Exception("Mod IDs must be stable and distinct");
        foreach (var name in new[]{"NO-Audio","NO-VFX"})
        {
            string path=Path.Combine(root,@"BepInEx\plugins",name,name+".dll");
            if (!File.Exists(path)) continue;
            var asm=Assembly.Load(File.ReadAllBytes(path));
            int matches=0;
            using (var source=Mono.Cecil.AssemblyDefinition.ReadAssembly(path))
            foreach (var definition in source.MainModule.Types)
            {
                if (definition.BaseType==null || definition.BaseType.FullName!="BepInEx.BaseUnityPlugin") continue;
                var plugin=asm.GetType(definition.FullName,true);
                foreach (var method in plugin.GetMethods(BindingFlags.DeclaredOnly|BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic))
                {
                    if (method.Name!="Update" && method.Name!="LateUpdate") continue;
                    // The desktop CLR cannot load Unity's default interface methods.
                    // Read IL with Cecil and resolve only the relevant tokens.
                    var body=((Mono.Cecil.MethodDefinition)source.MainModule.LookupToken(method.MetadataToken)).Body;
                    var code=new List<CodeInstruction>();
                    foreach (var instruction in body.Instructions)
                    {
                        object operand=null;
                        var fieldRef=instruction.Operand as Mono.Cecil.FieldReference;
                        var methodRef=instruction.Operand as Mono.Cecil.MethodReference;
                        var local=instruction.Operand as Mono.Cecil.Cil.VariableDefinition;
                        if (fieldRef!=null && fieldRef.FieldType.FullName.StartsWith("BepInEx.Configuration.ConfigEntry`1"))
                            operand=asm.ManifestModule.ResolveField(fieldRef.MetadataToken.ToInt32());
                        if (methodRef!=null && (methodRef.DeclaringType.FullName=="UnityEngine.Input" ||
                            methodRef.DeclaringType.FullName=="BepInEx.Configuration.KeyboardShortcut" ||
                            (methodRef.Name=="get_Value" && methodRef.DeclaringType.FullName.StartsWith("BepInEx.Configuration.ConfigEntry`1"))))
                            operand=asm.ManifestModule.ResolveMethod(methodRef.MetadataToken.ToInt32());
                        if (local!=null) operand=local.Index;
                        var op=typeof(System.Reflection.Emit.OpCodes).GetField(instruction.OpCode.Code.ToString());
                        code.Add(new CodeInstruction(op==null ? System.Reflection.Emit.OpCodes.Nop :
                            (System.Reflection.Emit.OpCode)op.GetValue(null),operand));
                    }
                    var fields=new Dictionary<FieldInfo,int>();
                    int count=0;
                    for(int i=0;i<code.Count;i++)
                    {
                        var field=(FieldInfo)AccessTools.Method(type,"ShortcutField").Invoke(null,new object[]{code,i,false});
                        if (field==null) continue;
                        if (!fields.ContainsKey(field)) fields.Add(field,fields.Count+5);
                        count++;
                        Console.WriteLine("Discovered "+name+" / "+field.Name);
                    }
                    var result=new List<CodeInstruction>((IEnumerable<CodeInstruction>)AccessTools.Method(type,"InjectShortcuts")
                        .Invoke(null,new object[]{code,fields}));
                    if (result.Count!=code.Count+2*count) throw new Exception("Unexpected mod callback count");
                    if (fields.Count>0)
                    {
                        var raw=new List<byte>();
                        foreach (var field in fields.Keys)
                        {
                            raw.Add((byte)System.Reflection.Emit.OpCodes.Ldfld.Value);
                            raw.AddRange(BitConverter.GetBytes(field.MetadataToken));
                        }
                        var scan=AccessTools.Method(type,"ReadsShortcut");
                        if (!(bool)scan.Invoke(null,new object[]{raw.ToArray(),fields.Keys}) ||
                            (bool)scan.Invoke(null,new object[]{new byte[12],fields.Keys}))
                            throw new Exception("Invalid field prefilter");
                    }
                    matches+=fields.Count;
                }
            }
            if (matches<(name=="NO-Audio" ? 1 : 2)) throw new Exception("Missing shortcuts: "+name);
        }
        var patch = AccessTools.Method(type,"RewriteButtons");
        foreach (var path in new[] { @"CNO-EVIL\CNOEVIL.dll", @"CNO-Extensions\CnoExtensions.dll" })
        {
            var file = Path.Combine(root,@"BepInEx\plugins",path);
            if (!File.Exists(file)) continue;
            var assembly = Assembly.Load(File.ReadAllBytes(file));
            using (var a = Mono.Cecil.AssemblyDefinition.ReadAssembly(file))
            foreach (string check in path.StartsWith("CNO-EVIL") ? new[] {
                "CnoEvil.Patches.MinimapPatches:CenterMinimizedMap_Prefix:2",
                "CnoEvil.Core.CountermeasureProgram:Tick:2",
                "CnoEvil.Components.CockpitAttitudeDisplay:HandlePageKey:1",
                "CnoEvil.Components.HMDThermalWindow:Update:2",
                "CnoEvil.Components.HMDPortalPages:Update:1",
                "CnoEvil.Components.TacScreenPortalMFD:HandleKey:5"
            } : new[] {"CnoExtensions.Plugin:UpdateDisplays:2"})
            {
                var parts = check.Split(':');
                var method = AccessTools.DeclaredMethod(assembly.GetType(parts[0],true),parts[1]);
                var body = ((Mono.Cecil.MethodDefinition)a.MainModule.LookupToken(method.MetadataToken)).Body;
                var ops = new List<CodeInstruction>();
                foreach (var i in body.Instructions)
                {
                    var m = i.Operand as Mono.Cecil.MethodReference;
                    if (m == null || (m.Name!="Pressed" && m.Name!="GetKeyDown" && m.Name!="GetKey" && m.Name!="IsDown")) continue;
                    ops.Add(new CodeInstruction(System.Reflection.Emit.OpCodes.Call,assembly.ManifestModule.ResolveMethod(m.MetadataToken.ToInt32())));
                }
                var slots = new int[int.Parse(parts[2])];
                for (int j=0; j<slots.Length; j++) slots[j] = 5+j;
                var output = new List<CodeInstruction>((IEnumerable<CodeInstruction>)patch.Invoke(null,new object[]{ops,method,slots}));
                if (output.Count != ops.Count+(slots.Length==5 ? 5 : slots.Length*2)) throw new Exception(check);
                if (method.Name=="UpdateDisplays")
                    foreach (var op in ops)
                    {
                        var m=(MethodInfo)op.operand;
                        int index=output.IndexOf(op);
                        bool hooked=index+1<output.Count && output[index+1].opcode==System.Reflection.Emit.OpCodes.Ldc_I4;
                        if (hooked!=(m.Name=="IsDown")) throw new Exception("Unexpected extension shortcut hook");
                    }
                Console.WriteLine("Mod button hooks verified: "+parts[0]+"."+parts[1]);
            }
        }
    }
}

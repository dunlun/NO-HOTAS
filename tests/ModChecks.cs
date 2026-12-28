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

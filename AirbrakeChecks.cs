using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using HarmonyLib;

class AirbrakeChecks
{
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
            string simple = new AssemblyName(e.Name).Name;
            foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
                if (loaded.GetName().Name == simple) return loaded;
            string file = simple + ".dll";
            foreach (string dir in new[] { @"BepInEx\core", @"NuclearOption_Data\Managed" })
            {
                string path = Path.Combine(args[0], dir, file);
                if (File.Exists(path)) return Assembly.Load(File.ReadAllBytes(path));
            }
            return null;
        };
        Check(args[1], Path.Combine(args[0], @"NuclearOption_Data\Managed\Assembly-CSharp.dll"));
    }

    static void Check(string pluginPath, string gamePath)
    {
        var game = Assembly.Load("Assembly-CSharp");
        var module = Mono.Cecil.AssemblyDefinition.ReadAssembly(gamePath).MainModule;
        var plugin = Assembly.Load(File.ReadAllBytes(pluginPath)).GetType("NoHotas.Plugin", true);
        var patch = AccessTools.Method(plugin, "ChangeIdleTest");
        var opcodes = new Dictionary<short,System.Reflection.Emit.OpCode>();
        foreach (var f in typeof(System.Reflection.Emit.OpCodes).GetFields())
        {
            var op = (System.Reflection.Emit.OpCode)f.GetValue(null);
            opcodes[op.Value] = op;
        }
        foreach (var target in new[] { "Airbrake:Update", "ThrottleGauge:UpdateThrottleDisplay",
            "NuclearOption.PhysicalHUD.PhysicalThrottleGauge:UpdateText" })
        {
            var parts = target.Split(':');
            var type = game.GetType(parts[0], true);
            var method = AccessTools.Method(type, parts[1]);
            // Read with Cecil: desktop CLR cannot load every Unity interface in the method body.
            // Resolve just the field operands inspected by the transpiler.
            var definition = (Mono.Cecil.MethodDefinition)module.LookupToken(method.MetadataToken);
            var source = new List<CodeInstruction>();
            foreach (var instruction in definition.Body.Instructions)
            {
                var opcode = opcodes[instruction.OpCode.Value];
                object operand = instruction.Operand;
                var field = operand as Mono.Cecil.FieldReference;
                if (field != null)
                    operand = field.Name == "airbrake" || field.Name == "throttle"
                        ? game.ManifestModule.ResolveField(field.MetadataToken.ToInt32()) : null;
                source.Add(new CodeInstruction(opcode, operand));
            }
            var result = new List<CodeInstruction>((IEnumerable<CodeInstruction>)
                patch.Invoke(null, new object[] { source, method }));
            int i = result.FindIndex(c => c.Calls(AccessTools.Method(plugin, "BrakeComparison")));
            if (result.Count != source.Count + 3 || i < 3 ||
                !result[i-1].LoadsField(AccessTools.Field(type, parts[0]=="Airbrake" ? "controlInputs" : "inputs")) ||
                result[i+2].opcode.FlowControl != System.Reflection.Emit.FlowControl.Cond_Branch)
                throw new Exception("Unexpected comparison in " + target);
            if (parts[0] != "Airbrake" && (AccessTools.Method(type,"Refresh") == null ||
                AccessTools.Field(type, parts[0]=="ThrottleGauge" ? "throttlePrev" : "textThrottlePrev") == null))
                throw new Exception("Missing gauge cache in " + target);
            Console.WriteLine("Manual airbrake comparison verified: " + target);
        }
    }
}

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
        var isBrake=(Func<string,bool>)Delegate.CreateDelegate(typeof(Func<string,bool>),
            AccessTools.Method(plugin,"IsBrakeLabel"));
        if (!isBrake("AIRBRAKE") || !isBrake(" Airbrake ") || isBrake("AIRBRK 0%") ||
            isBrake("AFTERBURNER") || isBrake("0%") || isBrake(null))
            throw new Exception("Unexpected throttle label replacement");
        Console.WriteLine("Idle label filter verified; AIRBRK percentage and afterburner preserved.");
        var gauge=(Func<int,char,string>)Delegate.CreateDelegate(typeof(Func<int,char,string>),
            AccessTools.Method(plugin,"BrakeGaugeText"));
        for (int percent=0;percent<=100;percent++)
        {
            string text=gauge(percent,'|');
            int lit=text.Split(new[]{"<alpha=#28>"},StringSplitOptions.None)[0].Split('|').Length-1;
            if (text.Split('|').Length!=11 || !text.Contains(">"+percent.ToString()+"</mspace>%") ||
                lit!=(percent==0 ? 0 : Math.Max(1,percent/10)))
                throw new Exception("Incorrect airbrake gauge at "+percent);
        }
        Console.WriteLine("Airbrake meter and percentage verified from 0 to 100.");
        var opcodes = new Dictionary<short,System.Reflection.Emit.OpCode>();
        foreach (var f in typeof(System.Reflection.Emit.OpCodes).GetFields())
        {
            var op = (System.Reflection.Emit.OpCode)f.GetValue(null);
            opcodes[op.Value] = op;
        }
        var queries=new HashSet<string>();
        foreach (string name in new[]{"PlayerControls","PlayerAxisControls","PlayerThrottleAxis1Controls"})
        {
            var method=AccessTools.Method(game.GetType("PilotPlayerState"),name);
            var body=((Mono.Cecil.MethodDefinition)module.LookupToken(method.MetadataToken)).Body;
            var code=new List<CodeInstruction>();
            foreach (var i in body.Instructions)
            {
                var call=i.Operand as Mono.Cecil.MethodReference;
                object arg=i.Operand as string;
                if (call!=null && call.DeclaringType.FullName=="Rewired.Player")
                    arg=game.ManifestModule.ResolveMethod(call.MetadataToken.ToInt32());
                code.Add(new CodeInstruction(opcodes[i.OpCode.Value],arg));
            }
            if (name=="PlayerControls")
                code=new List<CodeInstruction>((IEnumerable<CodeInstruction>)AccessTools.Method(plugin,"ReplaceQuery").Invoke(null,new object[]{code}));
            var output=new List<CodeInstruction>((IEnumerable<CodeInstruction>)AccessTools.Method(plugin,"PilotQueries").Invoke(null,new object[]{code}));
            for (int i=1;i<output.Count;i++)
            {
                var call=output[i].operand as MethodInfo;
                if (call!=null && call.DeclaringType==plugin) queries.Add(output[i-1].operand+":"+call.Name);
            }
        }
        foreach (string q in new[]{"Gear:PilotGetButtonDown","Radar:PilotGetButtonDown","Toggle Engine:PilotGetButtonDown",
            "Brake:PilotGetButton","Fire:PilotGetButton","Next Weapon:PilotGetButtonUp","Countermeasures:Trigger",
            "Pitch:PilotGetAxis","Roll:PilotGetAxis","Yaw:PilotGetAxis","Throttle:PilotGetAxisRaw",
            "Throttle:PilotGetAxisRawPrev","Custom Axis 1:PilotGetAxisRaw"})
            if (!queries.Contains(q)) throw new Exception("Missing pilot query: "+q);
        Console.WriteLine("Pilot input hooks verified with direct countermeasures.");
        var surface=game.GetType("ControlSurface",true);
        var update=AccessTools.Method(surface,"UpdateJobFields");
        var splitCode=new List<CodeInstruction>();
        foreach (var ins in ((Mono.Cecil.MethodDefinition)module.LookupToken(update.MetadataToken)).Body.Instructions)
        {
            var f=ins.Operand as Mono.Cecil.FieldReference;
            object arg=f!=null && f.DeclaringType.Name=="ControlSurfaceFields" && f.Name=="controlInputs"
                ? game.ManifestModule.ResolveField(f.MetadataToken.ToInt32()) : null;
            splitCode.Add(new CodeInstruction(opcodes[ins.OpCode.Value],arg));
        }
        var split=new List<CodeInstruction>((IEnumerable<CodeInstruction>)AccessTools.Method(plugin,"SplitInput")
            .Invoke(null,new object[]{splitCode}));
        int tail=split.Count-1;
        if (split.Count!=splitCode.Count+10 || split[tail].opcode!=System.Reflection.Emit.OpCodes.Ret ||
            !split[tail-1].Calls(AccessTools.Method(plugin,"SetSplitInput")) ||
            split[tail-12].opcode!=System.Reflection.Emit.OpCodes.Dup ||
            split[tail-11].opcode!=System.Reflection.Emit.OpCodes.Ldloc_0 ||
            split[tail-10].opcode!=System.Reflection.Emit.OpCodes.Stfld ||
            AccessTools.Method(surface,"ApplyJobFields")==null || AccessTools.Field(surface,"splitAmount")==null)
            throw new Exception("Invalid split panel job hook");
        int argIndex=tail-8;
        foreach (string fieldName in new[]{"maxSplit","yawSplitFactor","controlInputs","locked"})
        {
            if (!split[argIndex].LoadsField(AccessTools.Field(surface,fieldName))) throw new Exception(fieldName);
            argIndex+=2;
        }
        Console.WriteLine("Split surface job input and HUD measurement hooks verified.");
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
                    operand = field.Name == "airbrake" || field.Name == "throttle" || field.Name=="deployWithReverseThrust"
                        ? game.ManifestModule.ResolveField(field.MetadataToken.ToInt32()) : null;
                source.Add(new CodeInstruction(opcode, operand));
            }
            var result = new List<CodeInstruction>((IEnumerable<CodeInstruction>)
                patch.Invoke(null, new object[] { source, method }));
            bool part=parts[0]=="Airbrake";
            int i = result.FindIndex(c => c.Calls(AccessTools.Method(plugin, part ? "BrakeTarget" : "BrakeComparison")));
            if (result.Count != source.Count + (part ? 5 : 3) || i < 3 ||
                !result[i-1].LoadsField(AccessTools.Field(type, part ? "controlInputs" : "inputs")) ||
                (part ? result[i+1].opcode!=System.Reflection.Emit.OpCodes.Stloc_0 ||
                    !result[i+3].LoadsField(AccessTools.Field(type,"deployWithReverseThrust")) ||
                    AccessTools.Field(type,"openAmount")==null :
                    result[i+2].opcode.FlowControl != System.Reflection.Emit.FlowControl.Cond_Branch))
                throw new Exception("Unexpected comparison in " + target);
            if (parts[0] != "Airbrake" && (AccessTools.Method(type,"Refresh") == null ||
                AccessTools.Field(type,"throttleReading") == null))
                throw new Exception("Missing gauge reading in " + target);
            Console.WriteLine("Manual airbrake comparison verified: " + target);
        }
    }
}

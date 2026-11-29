using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class Probe
{
    internal static void Extract(AssemblyDefinition plugin, AssemblyDefinition game, string template, string output)
    {
        using var f = AssemblyDefinition.ReadAssembly(template); var target = f.MainModule;
        var sourceClosure = plugin.MainModule.GetType(Program.Hooks + "/<>c");
        var closure = target.GetType(Program.Hooks + "/Closure");
        closure.Name = "<>c";
        closure.Fields.Single(x => x.Name == "Instance").Name = "<>9";
        var copied = new List<string>();
        for (int n = 0; n < 3; n++)
        {
            closure.Fields.Single(x => x.Name == "Fn" + n).Name = "<>9__17_" + n;
            var method = closure.Methods.Single(x => x.Name == "Predicate" + n);
            method.Name = "<DynamicBonesBeforeLateUpdate>b__17_" + n;
            Clone.Body(sourceClosure.Methods.Single(x => x.Name == method.Name), method, target);
            copied.Add(method.FullName);
        }
        foreach (string name in Program.Targets)
        {
            var src = Program.Method(plugin.MainModule, Program.Hooks, name);
            Clone.Body(src, Program.Method(target, Program.Hooks, name), target); copied.Add(src.FullName);
        }
        foreach (string name in Program.Variants)
        {
            var native = Program.Method(game.MainModule, name, "UpdateDynamicBones");
            var dest = Program.Method(target, name, "UpdateDynamicBones");
            dest.Body = new MethodBody(dest);
            var endGate = Instruction.Create(OpCodes.Ldarg_0);
            foreach (var i in native.Body.Instructions.Take(6))
            {
                var copy = Instruction.Create(OpCodes.Nop); copy.OpCode = i.OpCode;
                copy.Operand = i.Operand switch {
                    Instruction => endGate,
                    FieldReference field => target.GetType(name).Fields.Single(x => x.Name == field.Name),
                    MethodReference method => Clone.MethodRef(method, target), _ => i.Operand
                };
                dest.Body.Instructions.Add(copy);
            }
            dest.Body.Instructions.Add(endGate);
            dest.Body.Instructions.Add(Instruction.Create(OpCodes.Call, Program.Method(target, "FixtureRuntime", "NativeReached")));
            dest.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        }
        Program.Require(!target.AssemblyReferences.Any(r => r.Name.StartsWith("UnityEngine") || r.Name is "Assembly-CSharp" or "BepInEx" or "Performancer.KoikatsuSunshine"), "Probe depends on live assemblies");
        Program.Write(f, output);
        Program.Json(output + ".receipt.json", new { pluginSha256 = Program.Hash(plugin.MainModule.FileName), completeCilMethods = copied, completeCilMethodCount = copied.Count, nativeRootGuardSlices = 3, nativeGuardInstructionsPerSlice = 6, syntheticBoundaries = "Unity Object equality, transforms, particle apply, positions, config and external integration state. Native guard success body is a counter. No Unity/game execution." });
    }
}

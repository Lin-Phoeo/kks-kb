using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class PushupProbeExtractor
{
    internal static void Run(string vanity, string fixture, string output, string scenario)
    {
        if (File.Exists(output)) throw new InvalidOperationException("Probe output exists");
        using var source = AssemblyDefinition.ReadAssembly(vanity);
        using var probe = AssemblyDefinition.ReadAssembly(fixture);
        var module = probe.MainModule;
        var bridge = source.MainModule.GetType("Freelancer604.Wardrobe.KoiPushupCompatibility");
        var target = module.GetType(bridge.FullName);
        var helper = source.MainModule.GetType("Codex.VanityCompatibility.PushupIdentity");
        if (helper != null)
        {
            var imported = Clone.Type(helper, module);
            // Only the filesystem identity boundary is substituted. ReadHash itself remains executable.
            var hashBoundary = imported.Methods.Single(m => m.Name == "HashForIdentity");
            hashBoundary.Body = new MethodBody(hashBoundary);
            var il = hashBoundary.Body.GetILProcessor();
            il.Append(il.Create(OpCodes.Call, module.GetType("ProbeEnv").Methods.Single(m => m.Name == "ReadHash")));
            il.Append(il.Create(OpCodes.Ret));
        }
        foreach (string name in new[] { ".cctor", "Supported", "ControllerType", "Controller", "Member", "SetMember", "TryReadBodyShape", "TryWriteBodyShape", "Recalculate" })
            Copy(bridge.Methods.Single(m => m.Name == name), target.Methods.Single(m => m.Name == name));
        if (module.AssemblyReferences.Any(r => r.Name.StartsWith("KKS_F604") || r.Name == "PushupIdentity"))
            throw new InvalidOperationException("Probe must not load a target plugin or helper assembly");
        var controller = module.GetType("KK_Plugins.Pushup/PushupController");
        if (scenario == "wrong-assembly") probe.Name.Name = "UnreviewedPushup";
        if (scenario == "assembly-version") probe.Name.Version = new Version(1, 5, 2, 1);
        if (scenario == "missing-base") controller.Fields.Single(f => f.Name == "BaseData").Name = "OtherBaseData";
        if (scenario == "readonly-base") controller.Fields.Single(f => f.Name == "BaseData").IsInitOnly = true;
        if (scenario == "missing-dictionary") controller.Fields.Single(f => f.Name == "BraDataDictionary").Name = "OtherDictionary";
        if (scenario == "missing-recalculate") controller.Methods.Single(m => m.Name == "RecalculateBody").Name = "OtherRecalculate";
        if (scenario == "private-body-setter") module.GetType("KK_Plugins.Pushup/BodyData").Properties.Single(p => p.Name == "Weight").SetMethod.IsPrivate = true;
        if (scenario == "missing-cloth-property") module.GetType("KK_Plugins.Pushup/ClothData").Properties.Single(p => p.Name == "Firmness").Name = "OtherFirmness";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        using var file = new FileStream(output, FileMode.CreateNew);
        probe.Write(file);

        TypeReference Type(TypeReference t)
        {
            if (t is ByReferenceType b) return new ByReferenceType(Type(b.ElementType));
            if (t is ArrayType a) return new ArrayType(Type(a.ElementType));
            if (t is GenericInstanceType g)
            {
                var mapped = new GenericInstanceType(Type(g.ElementType));
                foreach (var argument in g.GenericArguments) mapped.GenericArguments.Add(Type(argument));
                return mapped;
            }
            return module.GetType(t.FullName) ?? module.ImportReference(t);
        }
        MethodReference Method(MethodReference m)
        {
            if (m is GenericInstanceMethod g)
            {
                var mapped = new GenericInstanceMethod(Method(g.ElementMethod));
                foreach (var argument in g.GenericArguments) mapped.GenericArguments.Add(Type(argument));
                return mapped;
            }
            if (m.DeclaringType is GenericInstanceType)
            {
                var mapped = module.ImportReference(m);
                mapped.DeclaringType = Type(m.DeclaringType);
                return mapped;
            }
            var local = module.GetType(m.DeclaringType.FullName);
            return local == null ? module.ImportReference(m) : local.Methods.Single(x => x.Name == m.Name && x.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(m.Parameters.Select(p => p.ParameterType.FullName)));
        }
        FieldReference Field(FieldReference f)
        {
            var local = module.GetType(f.DeclaringType.FullName);
            return local == null ? module.ImportReference(f) : local.Fields.Single(x => x.Name == f.Name);
        }
        void Copy(MethodDefinition src, MethodDefinition dst)
        {
            dst.Body = new MethodBody(dst) { InitLocals = src.Body.InitLocals, MaxStackSize = src.Body.MaxStackSize };
            var locals = src.Body.Variables.ToDictionary(v => v, v => new VariableDefinition(Type(v.VariableType)));
            foreach (var local in src.Body.Variables) dst.Body.Variables.Add(locals[local]);
            var map = src.Body.Instructions.ToDictionary(i => i, _ => Instruction.Create(OpCodes.Nop));
            foreach (var i in src.Body.Instructions)
            {
                var d = map[i]; d.OpCode = i.OpCode;
                d.Operand = i.Operand switch
                {
                    Instruction jump => map[jump], Instruction[] jumps => jumps.Select(j => map[j]).ToArray(),
                    VariableDefinition v => locals[v], ParameterDefinition p => dst.Parameters[p.Index],
                    MethodReference m => Method(m), FieldReference f => Field(f), TypeReference t => Type(t), _ => i.Operand
                };
                dst.Body.Instructions.Add(d);
            }
            foreach (var h in src.Body.ExceptionHandlers)
                dst.Body.ExceptionHandlers.Add(new ExceptionHandler(h.HandlerType) { CatchType = h.CatchType == null ? null : Type(h.CatchType), TryStart = map[h.TryStart], TryEnd = h.TryEnd == null ? null : map[h.TryEnd], HandlerStart = map[h.HandlerStart], HandlerEnd = h.HandlerEnd == null ? null : map[h.HandlerEnd] });
        }
    }
}

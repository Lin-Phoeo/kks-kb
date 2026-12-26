using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

internal static class Audit
{
    internal static string Body(MethodDefinition m, int skip = 0, int? take = null, bool allowExit = false)
    {
        if (!m.HasBody) return "no-body";
        var ins = m.Body.Instructions.Skip(skip).Take(take ?? int.MaxValue).ToList();
        string Index(Instruction i) { if (i == null) return "end"; int n = ins.IndexOf(i); Program.Require(n >= 0 || allowExit, "Branch escapes preserved body"); return n.ToString(CultureInfo.InvariantCulture); }
        string Op(object o) => o switch {
            Instruction i => "@" + Index(i), Instruction[] a => string.Join(",", a.Select(Index)),
            VariableDefinition v => "local:" + v.Index, ParameterDefinition p => "arg:" + p.Index,
            MemberReference r => Member(r), float f => BitConverter.SingleToInt32Bits(f).ToString("x8"), double d => BitConverter.DoubleToInt64Bits(d).ToString("x16"),
            _ => Convert.ToString(o, CultureInfo.InvariantCulture) ?? "null"
        };
        return string.Join("\n", ins.Select(i => i.OpCode.Name + ":" + Op(i.Operand))) + "\nlocals:" + string.Join(";", m.Body.Variables.Select(v => Member(v.VariableType))) + "\ninit:" + m.Body.InitLocals + "\nstack:" + m.Body.MaxStackSize + "\neh:" + string.Join(";", m.Body.ExceptionHandlers.Select(e => $"{e.HandlerType}:{Member(e.CatchType)}:{Index(e.TryStart)}:{Index(e.TryEnd)}:{Index(e.HandlerStart)}:{Index(e.HandlerEnd)}:{Index(e.FilterStart)}"));
    }
    static string Member(MemberReference r) => r == null ? "null" : r.FullName + "@" + (r is TypeReference t ? t.Scope?.Name : r.DeclaringType?.Scope?.Name);
    static string Value(object v) => v switch { null => "null", byte[] bytes => Convert.ToHexString(bytes), TypeReference t => Member(t), CustomAttributeArgument a => Arg(a), CustomAttributeArgument[] a => string.Join(";", a.Select(Arg)), _ => v.GetType().FullName + ":" + Convert.ToString(v, CultureInfo.InvariantCulture) };
    static string Arg(CustomAttributeArgument a) => Member(a.Type) + "=" + Value(a.Value);
    static string Attributes(ICustomAttributeProvider p) => string.Join("|", p.CustomAttributes.Select(a => Member(a.Constructor) + "(" + string.Join(",", a.ConstructorArguments.Select(Arg)) + ")F:" + string.Join(",", a.Fields.Select(f => f.Name + "=" + Arg(f.Argument))) + "P:" + string.Join(",", a.Properties.Select(f => f.Name + "=" + Arg(f.Argument)))));
    static string Generics(IGenericParameterProvider p) => string.Join(";", p.GenericParameters.Select(g => g.Name + ":" + g.Attributes + ":" + Attributes(g) + ":" + string.Join(",", g.Constraints.Select(Member))));
    static string Security(ISecurityDeclarationProvider p) => string.Join(";", p.SecurityDeclarations.Select(s => s.Action + ":" + Convert.ToHexString(s.GetBlob())));
    static string Parameter(ParameterDefinition p) { Program.Require(!p.HasMarshalInfo, "Unexpected parameter marshal metadata"); return p.Name + ":" + p.Attributes + ":" + Member(p.ParameterType) + ":" + Value(p.Constant) + ":" + Attributes(p); }

    internal static string Contract(AssemblyDefinition a)
    {
        var b = new StringBuilder(); void Line(object value) => b.AppendLine(value?.ToString());
        Line(a.Name.FullName); Line(a.Name.Attributes); Line(Value(a.Name.PublicKey)); Line(a.Name.HashAlgorithm); Line(Attributes(a)); Line(Security(a));
        foreach (var m in a.Modules)
        {
            Line($"{m.Name}|{m.Kind}|{m.RuntimeVersion}|{m.Architecture}|{m.Attributes}|{m.Characteristics}|{m.Mvid}|{m.EntryPoint?.FullName}"); Line(Attributes(m));
            foreach (var r in m.AssemblyReferences) Line($"ref:{r.FullName}:{r.Attributes}:{Value(r.PublicKey)}:{Value(r.PublicKeyToken)}:{r.HashAlgorithm}:{Value(r.Hash)}");
            foreach (var r in m.ModuleReferences) Line("modref:" + r.Name);
            foreach (var t in m.ExportedTypes) Line($"export:{t.FullName}:{t.Attributes}:{t.Scope}:{t.Identifier}");
            foreach (var resource in m.Resources) Line($"res:{resource.Name}:{resource.Attributes}:{resource.ResourceType}:" + (resource is EmbeddedResource e ? Convert.ToHexString(SHA256.HashData(e.GetResourceData())) : throw new InvalidOperationException("Unexpected linked resource")));
            foreach (var t in m.Types.SelectMany(Program.All))
            {
                Line($"type:{t.FullName}:{t.Attributes}:{Member(t.BaseType)}:{t.PackingSize}:{t.ClassSize}:{Generics(t)}:{Attributes(t)}:{Security(t)}");
                foreach (var i in t.Interfaces) Line("interface:" + Member(i.InterfaceType) + Attributes(i));
                foreach (var f in t.Fields) { Program.Require(!f.HasMarshalInfo, "Unexpected field marshal metadata"); Line($"field:{f.FullName}:{f.Attributes}:{f.Offset}:{Value(f.Constant)}:{Value(f.InitialValue)}:{Attributes(f)}"); }
                foreach (var method in t.Methods)
                {
                    Program.Require(!method.HasPInvokeInfo && !method.MethodReturnType.HasMarshalInfo, "Unexpected PInvoke/return marshal metadata");
                    Line($"method:{method.FullName}:{method.Attributes}:{method.ImplAttributes}:{method.SemanticsAttributes}:{method.CallingConvention}:{method.HasThis}:{method.ExplicitThis}:{Generics(method)}:{Attributes(method)}:{Security(method)}");
                    Line($"return:{Member(method.ReturnType)}:{method.MethodReturnType.Attributes}:{Value(method.MethodReturnType.Constant)}:{Attributes(method.MethodReturnType)}");
                    foreach (var p in method.Parameters) Line(Parameter(p));
                    foreach (var o in method.Overrides) Line("override:" + Member(o));
                }
                foreach (var p in t.Properties) Line($"property:{p.FullName}:{p.Attributes}:{Value(p.Constant)}:{p.GetMethod?.FullName}:{p.SetMethod?.FullName}:{string.Join(",", p.OtherMethods.Select(x => x.FullName))}:{string.Join(",", p.Parameters.Select(Parameter))}:{Attributes(p)}");
                foreach (var e in t.Events) Line($"event:{e.FullName}:{e.Attributes}:{e.AddMethod?.FullName}:{e.RemoveMethod?.FullName}:{e.InvokeMethod?.FullName}:{string.Join(",", e.OtherMethods.Select(x => x.FullName))}:{Attributes(e)}");
            }
        }
        return b.ToString();
    }
    internal static object Compare(AssemblyDefinition original, AssemblyDefinition candidate)
    {
        var before = original.MainModule.Types.SelectMany(Program.All).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var after = candidate.MainModule.Types.SelectMany(Program.All).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        Program.Require(before.Keys.SequenceEqual(after.Keys), "Method list changed");
        var changed = before.Keys.Where(k => Body(before[k]) != Body(after[k])).ToArray();
        var expected = Program.Targets.Select(n => Program.Method(original.MainModule, Program.Hooks, n).FullName).ToArray();
        Program.Require(changed.SequenceEqual(expected), "Exactly two target bodies must change");
        var suffix = expected.Select(k => {
            int count = after[k].Body.Instructions.Count - before[k].Body.Instructions.Count;
            Program.Require(count == (before[k].ReturnType.MetadataType == MetadataType.Boolean ? 39 : 36), "Unexpected gate size");
            CheckGate(after[k], count);
            Program.Require(Body(before[k]) == Body(after[k], skip: count), "Original CIL/locals/EH changed");
            return new { method = k, preservedInstructions = before[k].Body.Instructions.Count, addedInstructions = count, originalBodyPreserved = true };
        }).ToArray();
        var v = Program.Plugin(original); var old = v.ConstructorArguments[2];
        Program.Require((string)old.Value == "1.2.6.10" && (string)Program.Plugin(candidate).ConstructorArguments[2].Value == Program.LocalVersion, "Version delta differs");
        v.ConstructorArguments[2] = new CustomAttributeArgument(original.MainModule.TypeSystem.String, Program.LocalVersion);
        var contract = Contract(original);
        Program.Require(contract == Contract(candidate), "Metadata beyond BepInPlugin version changed");
        v.ConstructorArguments[2] = old;
        var oldMembers = original.MainModule.GetMemberReferences().Select(x => x.FullName).ToArray();
        var newMembers = candidate.MainModule.GetMemberReferences().Select(x => x.FullName).ToArray();
        var oldTypes = original.MainModule.GetTypeReferences().Select(x => x.FullName).ToArray();
        var newTypes = candidate.MainModule.GetTypeReferences().Select(x => x.FullName).ToArray();
        var addedMembers = newMembers.Except(oldMembers).Order().ToArray();
        var removedMembers = oldMembers.Except(newMembers).Order().ToArray();
        var removedTypes = oldTypes.Except(newTypes).Order().ToArray();
        Program.Require(addedMembers.SequenceEqual(Program.Variants.Select((name, n) => "UnityEngine.Transform " + name + "::" + (n == 2 ? "Root" : "m_Root")).Order()), "Unexpected added MemberRef");
        Program.Require(removedMembers.SequenceEqual(new[] { "System.Void System.Security.Permissions.SecurityPermissionAttribute::.ctor(System.Security.Permissions.SecurityAction)" }) && removedTypes.SequenceEqual(new[] { "System.Security.Permissions.SecurityAction", "System.Security.Permissions.SecurityPermissionAttribute" }) && !newTypes.Except(oldTypes).Any(), "Unexpected reference pruning");
        return new { totalMethods = before.Count, changedMethods = changed, unchangedMethods = before.Count - changed.Length, suffix, metadataChanges = new[] { "Performancer.Performancer BepInEx.BepInPlugin constructor argument 2: 1.2.6.10 -> " + Program.LocalVersion }, allOtherDefinitionMetadataPreserved = true, assemblyVersion = candidate.Name.Version.ToString(), fileVersion = candidate.CustomAttributes.Single(x => x.AttributeType.FullName == "System.Reflection.AssemblyFileVersionAttribute").ConstructorArguments[0].Value, versionConstant = candidate.MainModule.GetType("Performancer.Performancer").Fields.Single(x => x.Name == "Version").Constant, newTypes = 0, newMethods = 0, newFields = 0, newAssemblyReferences = 0, addedMemberRefs = addedMembers, removedUnusedMemberRefs = removedMembers, removedUnusedTypeRefs = removedTypes, securityDeclarationBlobsPreserved = true, definitionContractSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(contract))).ToLowerInvariant() };
    }
    static void CheckGate(MethodDefinition method, int count)
    {
        var i = method.Body.Instructions; bool prefix = method.ReturnType.MetadataType == MetadataType.Boolean;
        int width = prefix ? 13 : 12;
        for (int n = 0; n < 3; n++)
        {
            int b = n * width; var type = Program.Variants[n]; var root = n == 2 ? "Root" : "m_Root";
            var expected = new[] { OpCodes.Ldarg_0, OpCodes.Isinst, OpCodes.Dup, OpCodes.Brtrue, OpCodes.Pop, OpCodes.Br, OpCodes.Ldfld, OpCodes.Ldnull, OpCodes.Call, OpCodes.Brfalse };
            Program.Require(expected.Select((op, k) => i[b + k].OpCode == op).All(x => x), "Unexpected root gate opcode");
            Program.Require(((TypeReference)i[b + 1].Operand).FullName == type && ReferenceEquals(i[b + 3].Operand, i[b + 6]) && ReferenceEquals(i[b + 5].Operand, i[b + width - 1]) && ReferenceEquals(i[b + 9].Operand, i[count]), "Unexpected gate type/branch");
            Program.Require(((FieldReference)i[b + 6].Operand).FullName == "UnityEngine.Transform " + type + "::" + root, "Unexpected gate root field");
            var eq = (MethodReference)i[b + 8].Operand;
            Program.Require(eq.FullName == "System.Boolean UnityEngine.Object::op_Equality(UnityEngine.Object,UnityEngine.Object)" && eq.DeclaringType.Scope.Name == "UnityEngine.CoreModule" && !eq.HasThis, "Gate must use Unity equality");
            Program.Require((!prefix || i[b + 10].OpCode == OpCodes.Ldc_I4_1) && i[b + width - 2].OpCode == OpCodes.Ret && i[b + width - 1].OpCode == OpCodes.Nop, "Unexpected early return");
        }
    }
    internal static object Negatives(string input, string candidatePath, string gamePath)
    {
        var mutations = new Dictionary<string, Action<AssemblyDefinition>> {
            ["unchanged-method-body"] = a => { var m = a.MainModule.Types.SelectMany(Program.All).SelectMany(t => t.Methods).First(m => m.HasBody && !Program.Targets.Contains(m.Name)); m.Body.Instructions.Insert(0, Instruction.Create(OpCodes.Nop)); },
            ["original-prefix-suffix"] = a => Program.Method(a.MainModule, Program.Hooks, Program.Targets[0]).Body.Instructions[39].OpCode = OpCodes.Nop,
            ["original-postfix-suffix"] = a => Program.Method(a.MainModule, Program.Hooks, Program.Targets[1]).Body.Instructions[36].OpCode = OpCodes.Nop,
            ["wrong-root-field"] = a => ((FieldReference)Program.Method(a.MainModule, Program.Hooks, Program.Targets[0]).Body.Instructions[6].Operand).Name = "m_Other",
            ["wrong-unity-equality"] = a => ((MethodReference)Program.Method(a.MainModule, Program.Hooks, Program.Targets[0]).Body.Instructions[8].Operand).Name = "op_Inequality",
            ["wrong-fallback-result"] = a => Program.Method(a.MainModule, Program.Hooks, Program.Targets[0]).Body.Instructions[10].OpCode = OpCodes.Ldc_I4_0,
            ["wrong-original-branch"] = a => { var m = Program.Method(a.MainModule, Program.Hooks, Program.Targets[0]); m.Body.Instructions[9].Operand = m.Body.Instructions[40]; },
            ["wrong-plugin-version"] = a => Program.Plugin(a).ConstructorArguments[2] = new CustomAttributeArgument(a.MainModule.TypeSystem.String, "1.2.6.11"),
            ["changed-guid"] = a => Program.Plugin(a).ConstructorArguments[0] = new CustomAttributeArgument(a.MainModule.TypeSystem.String, "wrong-guid"),
            ["changed-assembly-version"] = a => a.Name.Version = new Version(9, 9, 9, 9),
            ["changed-version-constant"] = a => a.MainModule.GetType("Performancer.Performancer").Fields.Single(x => x.Name == "Version").Constant = "wrong",
            ["added-field"] = a => a.MainModule.GetType(Program.Hooks).Fields.Add(new FieldDefinition("unexpected", FieldAttributes.Public, a.MainModule.TypeSystem.Int32))
        };
        var results = new List<object>();
        foreach (var (name, mutate) in mutations)
        {
            using var original = Program.Read(input, gamePath: gamePath); using var candidate = Program.Read(candidatePath, input, gamePath);
            mutate(candidate); bool rejected = false;
            try { Compare(original, candidate); } catch (InvalidOperationException) { rejected = true; }
            Program.Require(rejected, "Audit accepted mutation: " + name); results.Add(new { name, rejected });
        }
        return new { checks = results.Count, failures = 0, results };
    }
}

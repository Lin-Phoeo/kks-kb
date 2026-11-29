using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;
using System.Text.Json;

internal static class PushupBridgePatch
{
    internal const string PushupHash = "5ef927a965f5088f357c4003153fee94f4f3c1b103e11270a6a235332a0b3bb5";
    internal static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    internal static void Run(string input, string pushup, string helper, string output, string gameRoot)
    {
        var identities = new Dictionary<string, (string guid, string before, string after)>
        {
            ["6961ec6cc0dcc52b0f593dde2f4034056f6734c3ad40420c721b37b7f467b91e"] = ("com.freelancer604.wardrobe", "1.11.9.1", "1.11.9.2"),
            ["6f4271ccb0d92b6745f1cdce91c415d87da224d5a81e758395a43d1538fdc222"] = ("com.freelancer604.makeup", "1.0.3.1", "1.0.3.2")
        };
        string inputHash = Hash(input);
        if (!identities.TryGetValue(inputHash, out var identity) || Hash(pushup) != PushupHash)
            throw new InvalidOperationException("Unknown Vanity or Pushup identity");
        if (File.Exists(output) || File.Exists(output + ".receipt.json")) throw new InvalidOperationException("Output must be new");
        using var resolver = new DefaultAssemblyResolver();
        foreach (string dir in new[] { "CharaStudio_Data/Managed", "BepInEx/core", "BepInEx/plugins" }) resolver.AddSearchDirectory(Path.Combine(gameRoot, dir));
        using var assembly = AssemblyDefinition.ReadAssembly(input, new ReaderParameters { AssemblyResolver = resolver });
        using var support = AssemblyDefinition.ReadAssembly(helper);
        using var targetPushup = AssemblyDefinition.ReadAssembly(pushup);
        var contract = ValidateContract(targetPushup);
        var module = assembly.MainModule;
        if (module.GetType("Codex.VanityCompatibility.PseudoMakerIdentity") == null) throw new InvalidOperationException("Existing PseudoMaker safeguard missing");
        var imported = Clone.Type(support.MainModule.GetType("Codex.VanityCompatibility.PushupIdentity"), module);
        var bridge = module.GetType("Freelancer604.Wardrobe.KoiPushupCompatibility");
        var gate = bridge.Methods.Single(m => m.Name == "Supported");
        var fallback = gate.Body.Instructions[gate.Body.Instructions.Count - 2];
        if (fallback.OpCode != OpCodes.Ldc_I4_0 || gate.Body.Instructions.Last().OpCode != OpCodes.Ret
            || gate.Body.Variables.Count != 1 || gate.Body.Variables[0].VariableType.FullName != "System.Version")
            throw new InvalidOperationException("Unexpected original gate");
        var controllerType = bridge.Methods.Single(m => m.Name == "ControllerType");
        MethodReference Call(string type, string name) => (MethodReference)controllerType.Body.Instructions.Single(i => i.Operand is MethodReference m && m.DeclaringType.FullName == type && m.Name == name).Operand;
        var il = gate.Body.GetILProcessor();
        fallback.OpCode = OpCodes.Ldloc_0;
        var cursor = fallback;
        foreach (var next in new[] {
            il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldind_Ref),
            il.Create(OpCodes.Callvirt, Call("BepInEx.PluginInfo", "get_Instance")),
            il.Create(OpCodes.Callvirt, Call("System.Object", "GetType")),
            il.Create(OpCodes.Callvirt, Call("System.Type", "get_Assembly")),
            il.Create(OpCodes.Call, imported.Methods.Single(m => m.Name == "SupportsReviewed")) })
        { il.InsertAfter(cursor, next); cursor = next; }
        var plugin = All(module.Types).SelectMany(t => t.CustomAttributes).Single(a => a.AttributeType.FullName == "BepInEx.BepInPlugin");
        if ((string)plugin.ConstructorArguments[0].Value != identity.guid || (string)plugin.ConstructorArguments[2].Value != identity.before)
            throw new InvalidOperationException("Unexpected input plugin version");
        plugin.ConstructorArguments[2] = new CustomAttributeArgument(module.TypeSystem.String, identity.after);
        using var bytes = new MemoryStream();
        assembly.Write(bytes); bytes.Position = 0;
        using var reread = AssemblyDefinition.ReadAssembly(bytes);
        using var original = AssemblyDefinition.ReadAssembly(input);
        var before = All(original.MainModule.Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        var after = All(reread.MainModule.Types).SelectMany(t => t.Methods).ToDictionary(m => m.FullName);
        if (before.Keys.Any(k => !after.ContainsKey(k))) throw new InvalidOperationException("Original method removed");
        var changed = before.Where(p => Shape(p.Value) != Shape(after[p.Key])).Select(p => p.Key).ToArray();
        if (changed.Length != 1 || changed[0] != gate.FullName) throw new InvalidOperationException("Unexpected changed methods");
        var originalGate = before[gate.FullName];
        var candidateGate = after[gate.FullName];
        int originalPrefixLength = originalGate.Body.Instructions.Count - 2;
        if (!originalGate.Body.Instructions.Take(originalPrefixLength).Select(i => InstructionShape(originalGate, i))
            .SequenceEqual(candidateGate.Body.Instructions.Take(originalPrefixLength).Select(i => InstructionShape(candidateGate, i))))
            throw new InvalidOperationException("Original discovery or legacy prefix changed");
        if (!original.MainModule.AssemblyReferences.Select(r => r.FullName).SequenceEqual(reread.MainModule.AssemblyReferences.Select(r => r.FullName))) throw new InvalidOperationException("New runtime reference");
        string outputHash = Convert.ToHexString(SHA256.HashData(bytes.ToArray())).ToLowerInvariant();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        using (var file = new FileStream(output, FileMode.CreateNew)) file.Write(bytes.ToArray());
        var receipt = new { inputHash, outputHash, pushupHash = PushupHash, identity.guid, inputVersion = identity.before, localPatchVersion = identity.after, changedMethods = changed, unchangedOriginalMethods = before.Count - 1, legacyPrefixUnchanged = true, preservedGateInstructions = originalPrefixLength, referencesUnchanged = true, contract, installed = false };
        File.WriteAllText(output + ".receipt.json", JsonSerializer.Serialize(receipt, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(receipt));
    }

    internal static string[] ValidateContract(AssemblyDefinition assembly)
    {
        var verified = new List<string>();
        void Require(bool condition, string name) { if (!condition) throw new InvalidOperationException("Pushup contract mismatch: " + name); verified.Add(name); }
        Require(assembly.Name.Name == "KKS_Pushup" && assembly.Name.Version == new Version(1, 5, 2, 0), "assembly identity");
        var plugin = assembly.MainModule.GetType("KK_Plugins.Pushup").CustomAttributes.Single(a => a.AttributeType.FullName == "BepInEx.BepInPlugin");
        Require((string)plugin.ConstructorArguments[0].Value == "com.deathweasel.bepinex.pushup" && (string)plugin.ConstructorArguments[2].Value == "1.5.2", "plugin identity");
        var body = assembly.MainModule.GetType("KK_Plugins.Pushup/BodyData");
        var cloth = assembly.MainModule.GetType("KK_Plugins.Pushup/ClothData");
        var controller = assembly.MainModule.GetType("KK_Plugins.Pushup/PushupController");
        Require(cloth.BaseType.FullName == body.FullName, "ClothData inherits BodyData");
        void Property(TypeDefinition type, string name, string value, bool writable = true)
        {
            var p = type.Properties.SingleOrDefault(p => p.Name == name);
            Require(p != null && p.PropertyType.FullName == value && p.Parameters.Count == 0 && p.GetMethod is { IsPublic: true, IsStatic: false } && (!writable || p.SetMethod is { IsPublic: true, IsStatic: false }), type.Name + "." + name);
        }
        foreach (string name in new[] { "Size", "VerticalPosition", "HorizontalAngle", "HorizontalPosition", "VerticalAngle", "Depth", "Roundness", "AreolaDepth", "NippleWidth", "NippleDepth", "Softness", "Weight" }) Property(body, name, "System.Single");
        foreach (string name in new[] { "Firmness", "Lift", "PushTogether", "Squeeze", "CenterNipples" }) Property(cloth, name, "System.Single");
        foreach (string name in new[] { "EnablePushup", "FlattenNipples", "UseAdvanced" }) Property(cloth, name, "System.Boolean");
        var baseData = controller.Fields.Single(f => f.Name == "BaseData");
        Require(baseData.IsPublic && !baseData.IsStatic && !baseData.IsInitOnly && baseData.FieldType.FullName == body.FullName, "BaseData field");
        Property(controller, "CurrentBraData", cloth.FullName); Property(controller, "CurrentTopData", cloth.FullName);
        Property(controller, "CurrentCoordinateIndex", "System.Int32", false);
        Require(cloth.Methods.Any(m => m.IsConstructor && m.IsPublic && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == body.FullName), "ClothData(BodyData)");
        foreach (string name in new[] { "BraDataDictionary", "TopDataDictionary" })
        {
            var field = controller.Fields.Single(f => f.Name == name);
            Require(field.IsPrivate && !field.IsStatic && field.FieldType.FullName == "System.Collections.Generic.Dictionary`2<System.Int32," + cloth.FullName + ">", name);
        }
        foreach (string name in new[] { "GetBraData", "GetTopData" })
            Require(controller.Methods.Any(m => m.Name == name && m.IsPublic && !m.IsStatic && !m.HasGenericParameters && m.ReturnType.FullName == cloth.FullName && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.Int32"), name + "(int)");
        Require(controller.Methods.Any(m => m.Name == "RecalculateBody" && m.IsPublic && !m.IsStatic && !m.HasGenericParameters && m.ReturnType.FullName == "System.Void" && m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(new[] { "System.Boolean", "System.Boolean" })), "RecalculateBody(bool,bool)");
        return verified.ToArray();
    }

    private static IEnumerable<TypeDefinition> All(IEnumerable<TypeDefinition> types)
    {
        foreach (var type in types) { yield return type; foreach (var nested in All(type.NestedTypes)) yield return nested; }
    }
    private static string Shape(MethodDefinition m)
    {
        if (!m.HasBody) return "none";
        int Index(Instruction i) => i == null ? -1 : m.Body.Instructions.IndexOf(i);
        string Operand(object o) => o switch { Instruction i => "#" + Index(i), Instruction[] a => string.Join(",", a.Select(Index)), MemberReference r => r.FullName, _ => o?.ToString() ?? "" };
        return m.Attributes + ":" + m.Body.InitLocals + ":" + string.Join("|", m.Body.Variables.Select(v => v.VariableType.FullName))
            + string.Join("\n", m.Body.Instructions.Select(i => i.OpCode.Name + " " + Operand(i.Operand)))
            + string.Join("|", m.Body.ExceptionHandlers.Select(h => $"{h.HandlerType}:{h.CatchType?.FullName}:{Index(h.TryStart)}:{Index(h.TryEnd)}:{Index(h.HandlerStart)}:{Index(h.HandlerEnd)}:{Index(h.FilterStart)}"));
    }

    private static string InstructionShape(MethodDefinition method, Instruction instruction)
    {
        string operand = instruction.Operand switch
        {
            Instruction branch => "#" + method.Body.Instructions.IndexOf(branch),
            MemberReference member => member.FullName,
            _ => instruction.Operand?.ToString() ?? ""
        };
        return instruction.OpCode.Name + " " + operand;
    }
}

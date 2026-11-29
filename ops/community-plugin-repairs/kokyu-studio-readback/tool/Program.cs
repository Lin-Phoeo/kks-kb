using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

const string Original = "ad2751af5be75e6a3b0274d6cc31ede1b80b889758845fc2f3c0802d7815faf4";
const string Candidate = "52a24a99d9825e630f48a341a24a1be9a4de2c81dbcd3349a5f0de57ffb68029";
const string Owner = "Kokyu.KokyuGui/<>c";
const string Controller = "Kokyu.KokyuCharaController";
var names = new[] { "<RegisterStudioControls>b__4_2", "<RegisterStudioControls>b__4_3", "<RegisterStudioControls>b__4_4" };
var getters = new[] { "get_BreathSpeed", "get_BreathMagnitude", "get_BreathRotation" };

string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
IEnumerable<TypeDefinition> All(TypeDefinition type)
{
    yield return type;
    foreach (var nested in type.NestedTypes)
        foreach (var item in All(nested)) yield return item;
}
string Fingerprint(MethodDefinition method)
{
    if (!method.HasBody) return "no-body";
    var body = method.Body;
    var ins = body.Instructions;
    string Operand(object value) => value switch
    {
        Instruction i => "@" + ins.IndexOf(i),
        Instruction[] items => string.Join(",", items.Select(i => "@" + ins.IndexOf(i))),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value?.ToString() ?? ""
    };
    return string.Join("\n", ins.Select(i => i.OpCode.Name + ":" + Operand(i.Operand)))
        + "\nI=" + body.InitLocals + ";M=" + body.MaxStackSize
        + "\nV=" + string.Join(",", body.Variables.Select(v => v.VariableType.FullName))
        + "\nEH=" + string.Join(";", body.ExceptionHandlers.Select(e =>
            $"{e.HandlerType}:{e.CatchType?.FullName}:{ins.IndexOf(e.TryStart)}:{ins.IndexOf(e.TryEnd)}:{ins.IndexOf(e.HandlerStart)}:{ins.IndexOf(e.HandlerEnd)}:{ins.IndexOf(e.FilterStart)}"));
}
string ExtractedFingerprint(MethodDefinition method)
{
    string TypeName(TypeReference type) => type switch
    {
        GenericParameter p => (p.Type == GenericParameterType.Method ? "!!" : "!") + p.Position,
        GenericInstanceType g => TypeName(g.ElementType) + "<" + string.Join(",", g.GenericArguments.Select(TypeName)) + ">",
        ByReferenceType b => TypeName(b.ElementType) + "&",
        _ => type.FullName
    };
    string CallName(MethodReference call) => TypeName(call.ReturnType) + " " + TypeName(call.DeclaringType)
        + "::" + call.Name + (call is GenericInstanceMethod g ? "<" + string.Join(",", g.GenericArguments.Select(TypeName)) + ">" : "")
        + "(" + string.Join(",", call.Parameters.Select(p => TypeName(p.ParameterType))) + ")";
    return string.Join("\n", method.Body.Instructions.Select(i => i.OpCode.Name + ":"
        + (i.Operand is MethodReference call ? CallName(call) : i.Operand?.ToString() ?? "")))
        + "\nV=" + method.Body.Variables.Count + ";EH=" + method.Body.ExceptionHandlers.Count;
}
string Attributes(ICustomAttributeProvider provider) => string.Join(";", provider.CustomAttributes.Select(a => a.AttributeType.FullName + ":" + Convert.ToHexString(a.GetBlob())));
string Contract(AssemblyDefinition assembly)
{
    var module = assembly.MainModule;
    return string.Join("\n", new[] { assembly.Name.FullName, Attributes(assembly), module.Name,
        module.Mvid.ToString(), module.RuntimeVersion, module.Kind.ToString(), module.Attributes.ToString(),
        module.Architecture.ToString(), Attributes(module) }
        .Concat(module.AssemblyReferences.Select(r => r.FullName))
        .Concat(module.Types.SelectMany(All).SelectMany(t =>
            new[] { t.FullName + ":" + t.Attributes + ":" + t.BaseType?.FullName + ":" + Attributes(t) }
            .Concat(t.Fields.Select(f => f.FullName + ":" + f.Attributes + ":" + f.Constant + ":" + Attributes(f)))
            .Concat(t.Methods.Select(m => m.FullName + ":" + m.Attributes + ":" + m.ImplAttributes + ":" + Attributes(m)
                + ":" + string.Join(",", m.Parameters.Select(p => p.Name + ":" + p.Attributes + ":" + p.Constant + ":" + Attributes(p)))))
            .Concat(t.Properties.Select(p => p.FullName + ":" + p.Attributes + ":" + p.GetMethod?.FullName + ":" + p.SetMethod?.FullName + ":" + Attributes(p)))
            .Concat(t.Events.Select(e => e.FullName + ":" + e.Attributes + ":" + e.AddMethod?.FullName + ":" + e.RemoveMethod?.FullName + ":" + Attributes(e)))))
        .Concat(module.Resources.Select(r => r.Name + ":" + r.Attributes + ":" +
            (r is EmbeddedResource e ? Convert.ToHexString(SHA256.HashData(e.GetResourceData())) : r.ResourceType.ToString()))));
}
void NewOutput(string output, params string[] inputs)
{
    output = Path.GetFullPath(output);
    if (inputs.Any(p => output.Equals(Path.GetFullPath(p), StringComparison.OrdinalIgnoreCase))
        || File.Exists(output) || Directory.Exists(output) || File.Exists(output + ".receipt.json"))
        throw new InvalidOperationException("A new distinct output is required.");
    for (var d = new DirectoryInfo(Path.GetDirectoryName(output)!); d != null; d = d.Parent)
    {
        try { if ((File.GetAttributes(d.FullName) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("Linked output ancestor denied."); }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        if (new[] { "BepInEx", "UserData", "mods", "abdata" }.Contains(d.Name, StringComparer.OrdinalIgnoreCase)
            || d.Name.EndsWith("_Data", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Runtime/content output denied.");
        if (File.Exists(Path.Combine(d.FullName, ".git")) || Directory.Exists(Path.Combine(d.FullName, ".git")))
            throw new InvalidOperationException("Repository output denied.");
        if (File.Exists(Path.Combine(d.FullName, "CharaStudio.exe"))
            && Path.GetRelativePath(d.FullName, output).Split(Path.DirectorySeparatorChar)[0] != ".scratch")
            throw new InvalidOperationException("Game output must be private scratch.");
    }
}
MethodDefinition[] Readers(AssemblyDefinition assembly, bool corrected)
{
    var type = assembly.MainModule.Types.SelectMany(All).Single(t => t.FullName == Owner);
    var result = names.Select(name => type.Methods.Single(m => m.Name == name)).ToArray();
    for (var n = 0; n < result.Length; n++)
    {
        var m = result[n]; var body = m.Body; var ins = body.Instructions;
        var expectedGetter = corrected ? getters[n] : "get_BreathRotation";
        if (!m.HasThis || m.Parameters.Count != 1 || m.Parameters[0].ParameterType.FullName != "Studio.OCIChar"
            || m.ReturnType.FullName != "System.Single" || body.Variables.Count != 0 || body.ExceptionHandlers.Count != 0
            || ins.Count != 5 || ins[0].OpCode != OpCodes.Ldarg_1 || ins[1].OpCode != OpCodes.Call
            || ins[1].Operand is not MethodReference first || first.FullName != "ChaControl KKAPI.Studio.StudioObjectExtensions::GetChaControl(Studio.OCIChar)"
            || ins[2].OpCode != OpCodes.Callvirt || ins[2].Operand is not GenericInstanceMethod component
            || component.Name != "GetComponent" || component.DeclaringType.FullName != "UnityEngine.Component"
            || component.GenericArguments.Count != 1 || component.GenericArguments[0].FullName != Controller
            || ins[3].OpCode != OpCodes.Callvirt || ins[3].Operand is not MethodReference getter
            || getter.FullName != "System.Single " + Controller + "::" + expectedGetter + "()"
            || ins[4].OpCode != OpCodes.Ret)
            throw new InvalidOperationException("Unexpected exact getter shape: " + m.Name);
    }
    return result;
}
byte[] Serialize(AssemblyDefinition assembly)
{
    using var buffer = new MemoryStream(); assembly.Write(buffer); return buffer.ToArray();
}
void WriteNew(string path, byte[] bytes)
{
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
    using var stream = new FileStream(path, FileMode.CreateNew); stream.Write(bytes);
}
if (args.Length < 3 || args[0] != "patch" && args[0] != "extract")
    throw new ArgumentException("patch exact-original new-output | extract reviewed-input synthetic-fixture new-output");
var mode = args[0]; var input = args[1]; var output = args[^1]; var inputHash = Hash(input);
if (mode == "patch" && args.Length != 3 || mode == "extract" && args.Length != 4)
    throw new ArgumentException("Wrong argument count.");
if (inputHash != Original && (mode == "patch" || inputHash != Candidate))
    throw new InvalidOperationException("Unsupported input SHA-256.");
NewOutput(output, mode == "extract" ? new[] { input, args[2] } : new[] { input });
using var assembly = AssemblyDefinition.ReadAssembly(input);
var readers = Readers(assembly, inputHash == Candidate);
if (mode == "extract")
{
    using var fixture = AssemblyDefinition.ReadAssembly(args[2]);
    var target = fixture.MainModule.GetType("Kokyu.ProbeReaders");
    if (target == null || fixture.Name.Name != "Probe") throw new InvalidOperationException("Synthetic fixture required.");
    var targetNames = new[] { "Speed", "Magnitude", "Rotation" };
    for (var n = 0; n < 3; n++) Clone.Body(readers[n], target.Methods.Single(m => m.Name == targetNames[n]), fixture.MainModule);
    var bytes = Serialize(fixture);
    using (var check = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes)))
    {
        var methods = check.MainModule.GetType("Kokyu.ProbeReaders").Methods;
        for (var n = 0; n < 3; n++)
            if (ExtractedFingerprint(readers[n]) != ExtractedFingerprint(methods.Single(m => m.Name == targetNames[n])))
                throw new InvalidOperationException("Extracted instruction contract changed.");
        if (check.MainModule.AssemblyReferences.Any(r => r.Name.StartsWith("UnityEngine") || r.Name == "KKSAPI" || r.Name == "KKS_Kokyu"))
            throw new InvalidOperationException("Probe must not load game assemblies.");
    }
    WriteNew(output, bytes);
    Console.WriteLine(JsonSerializer.Serialize(new { inputSha256 = inputHash, actualCilMethods = 3, syntheticCollaborators = true }));
    return;
}
var all = assembly.MainModule.Types.SelectMany(All).SelectMany(t => t.Methods).ToArray();
var before = all.ToDictionary(m => m.FullName, Fingerprint); var contract = Contract(assembly);
var controller = assembly.MainModule.GetType(Controller);
for (var n = 0; n < 2; n++) readers[n].Body.Instructions[3].Operand = controller.Methods.Single(m => m.Name == getters[n] && m.Parameters.Count == 0);
var expectedChanged = readers.Take(2).Select(m => m.FullName).ToArray();
var intended = all.ToDictionary(m => m.FullName, Fingerprint);
var bytesOut = Serialize(assembly);
using (var check = AssemblyDefinition.ReadAssembly(new MemoryStream(bytesOut)))
{
    Readers(check, true);
    var after = check.MainModule.Types.SelectMany(All).SelectMany(t => t.Methods).ToDictionary(m => m.FullName, Fingerprint);
    if (before.Count != after.Count || before.Keys.Any(k => !after.ContainsKey(k)) || Contract(check) != contract)
        throw new InvalidOperationException("Metadata, references or resources changed.");
    var changed = before.Where(p => after[p.Key] != p.Value).Select(p => p.Key).ToArray();
    if (!changed.Order().SequenceEqual(expectedChanged.Order())) throw new InvalidOperationException("Unexpected method change closure.");
    foreach (var m in intended)
        if (after[m.Key] != m.Value) throw new InvalidOperationException("Serialized CIL differs from intended patch.");
}
WriteNew(output, bytesOut);
var receipt = new { originalSha256 = inputHash, outputSha256 = Hash(output), changedMethods = expectedChanged,
    totalMethods = all.Length, unchangedMethods = all.Length - 2, referencesMetadataResourcesUnchanged = true,
    rotationAndSettersUnchanged = true, versionUnchanged = true, installed = false, runtimeVerified = false,
    scope = "Only two Studio reader callvirt targets changed. No effect algorithm, setter or default changes." };
WriteNew(output + ".receipt.json", JsonSerializer.SerializeToUtf8Bytes(receipt, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(receipt));

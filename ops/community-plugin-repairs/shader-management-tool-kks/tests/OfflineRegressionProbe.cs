using System.Reflection;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;
using CecilMethodAttributes = Mono.Cecil.MethodAttributes;
using CecilTypeAttributes = Mono.Cecil.TypeAttributes;

// This program reads metadata only. It never loads or executes a game assembly.
if (args.Length < 2) throw new ArgumentException("synthetic <Tool.dll> <fixture-dir> | references <original> <candidate>");
if (args[0] == "references")
{
    using var original = AssemblyDefinition.ReadAssembly(args[1]);
    using var candidate = AssemblyDefinition.ReadAssembly(args[2]);
    var before = original.MainModule.AssemblyReferences.Select(r => r.FullName).Order().ToArray();
    var after = candidate.MainModule.AssemblyReferences.Select(r => r.FullName).Order().ToArray();
    var coreBefore = original.MainModule.TypeSystem.CoreLibrary.ToString();
    var coreAfter = candidate.MainModule.TypeSystem.CoreLibrary.ToString();
    var forbidden = candidate.MainModule.AssemblyReferences
        .Where(r => r.Name is "System.Private.CoreLib" or "System.Runtime" or "netstandard")
        .Select(r => r.FullName).ToArray();
    var dictionaryScopes = candidate.MainModule.GetTypeReferences()
        .Where(t => t.FullName == "System.Collections.IDictionary")
        .Select(t => t.Scope.ToString()).Distinct().ToArray();
    var unlistedScopes = candidate.MainModule.GetTypeReferences()
        .Where(t => t.Scope is AssemblyNameReference reference && !before.Contains(reference.FullName))
        .Select(t => $"{t.FullName}: {t.Scope}").ToArray();
    var passed = before.SequenceEqual(after) && coreBefore == coreAfter
        && original.MainModule.TypeSystem.CoreLibrary.Name == "mscorlib"
        && forbidden.Length == 0 && unlistedScopes.Length == 0
        && dictionaryScopes.Length > 0 && dictionaryScopes.All(s => s == coreBefore);
    Write(new { Passed = passed, OriginalReferences = before, CandidateReferences = after,
        OriginalCore = coreBefore, CandidateCore = coreAfter, ForbiddenReferences = forbidden,
        DictionaryScopes = dictionaryScopes, UnlistedTypeScopes = unlistedScopes });
    return passed ? 0 : 1;
}
if (args[0] != "synthetic" || args.Length != 3) throw new ArgumentException("Unknown probe command.");
var tool = Assembly.LoadFrom(Path.GetFullPath(args[1]));
var productionType = tool.GetType("Program") ?? throw new InvalidOperationException("Tool Program type is missing.");
var branchAnalyzer = FindProductionFunction("InvalidBranches", typeof(TypeDefinition));
var promoter = FindProductionFunction("PromoteShortBranches", typeof(MethodDefinition));
var cases = new List<ProbeCase>();
Directory.CreateDirectory(args[2]);
using (var unrelated = Fixture()) unrelated.Assembly.Write(Path.Combine(args[2], "unrelated.dll"));

foreach (var delta in new[] { -129, -128, 127, 128 })
{
    Run($"short_branch_displacement_{delta}", () =>
    {
        using var fixture = Branch(delta, OpCodes.Br_S);
        var bytes = Serialize(fixture.Assembly);
        var expectedValid = delta is -128 or 127;
        var errors = Analyze(fixture.Type);
        Check(expectedValid ? errors.Count == 0 : errors.Count == 1 && errors[0].Contains("out of range"),
            $"Signed one-byte branch displacement {delta} returned: {string.Join("; ", errors)}");
        return new { Delta = delta, ExpectedValid = expectedValid, Errors = errors, SerializedBytes = bytes.Length };
    });
}

foreach (var delta in new[] { -512, 512 })
{
    Run($"long_branch_displacement_{delta}_roundtrip", () =>
    {
        using var fixture = Branch(delta, OpCodes.Br);
        using var disk = AssemblyDefinition.ReadAssembly(new MemoryStream(Serialize(fixture.Assembly)));
        var errors = Analyze(disk.MainModule.GetType("OfflineFixtures.Example"));
        Check(errors.Count == 0, string.Join("; ", errors));
        return new { Errors = errors };
    });
}

foreach (var delta in new[] { -128, 127, 128 })
{
    Run($"short_branch_displacement_{delta}_disk", () =>
    {
        using var fixture = Branch(delta, OpCodes.Br_S);
        var path = Path.Combine(args[2], $"branch-{delta}.dll");
        fixture.Assembly.Write(path);
        using var disk = AssemblyDefinition.ReadAssembly(path);
        var errors = Analyze(disk.MainModule.GetType("OfflineFixtures.Example"));
        Check(delta == 128 ? errors.Count > 0 : errors.Count == 0,
            $"Reopened branch displacement {delta}: {string.Join("; ", errors)}");
        return new { ExpectedValid = delta != 128, Errors = errors };
    });
}

foreach (var kind in new[] { "detached", "null", "other_method" })
{
    Run($"branch_target_{kind}", () =>
    {
        using var fixture = Branch(8, OpCodes.Br);
        Serialize(fixture.Assembly);
        var branch = fixture.Method.Body.Instructions[0];
        if (kind == "null") branch.Operand = null;
        else if (kind == "detached") branch.Operand = Instruction.Create(OpCodes.Ret);
        else
        {
            var other = AddMethod(fixture.Type, "Other");
            other.Body.GetILProcessor().Emit(OpCodes.Ret);
            branch.Operand = other.Body.Instructions[0];
        }
        var errors = Analyze(fixture.Type);
        Check(errors.Count == 1 && errors[0].Contains("no valid branch target"), string.Join("; ", errors));
        return new { Errors = errors };
    });
}

foreach (var kind in new[] { "valid", "empty", "detached", "null_element", "null_array" })
{
    Run($"switch_target_{kind}", () =>
    {
        using var fixture = Fixture();
        var il = fixture.Method.Body.GetILProcessor();
        var end = Instruction.Create(OpCodes.Ret);
        il.Emit(OpCodes.Ldc_I4_0);
        var branch = Instruction.Create(OpCodes.Switch, kind == "empty" ? Array.Empty<Instruction>() : new[] { end, end });
        il.Append(branch);
        il.Append(end);
        Serialize(fixture.Assembly);
        if (kind == "detached") branch.Operand = new[] { end, Instruction.Create(OpCodes.Ret) };
        if (kind == "null_element") branch.Operand = new Instruction[] { end, null! };
        if (kind == "null_array") branch.Operand = null;
        var errors = Analyze(fixture.Type);
        var expectedValid = kind is "valid" or "empty";
        Check(expectedValid ? errors.Count == 0 : errors.Count == 1 && errors[0].Contains("invalid switch target"),
            string.Join("; ", errors));
        return new { ExpectedValid = expectedValid, Errors = errors };
    });
}

Run("bodyless_method_is_ignored", () =>
{
    using var fixture = Fixture();
    fixture.Type.Methods.Add(new MethodDefinition("AbstractMethod",
        CecilMethodAttributes.Public | CecilMethodAttributes.Abstract | CecilMethodAttributes.Virtual,
        fixture.Type.Module.TypeSystem.Void));
    fixture.Method.Body.GetILProcessor().Emit(OpCodes.Ret);
    Check(Analyze(fixture.Type).Count == 0, "Abstract method caused a branch error.");
    return new { Passed = true };
});

// Fixed ECMA-335 opcode pairs, rather than expectations computed by Tool's mapping.
var promotionPairs = new (OpCode Short, OpCode Long)[]
{
    (OpCodes.Br_S, OpCodes.Br), (OpCodes.Brfalse_S, OpCodes.Brfalse), (OpCodes.Brtrue_S, OpCodes.Brtrue),
    (OpCodes.Beq_S, OpCodes.Beq), (OpCodes.Bge_S, OpCodes.Bge), (OpCodes.Bge_Un_S, OpCodes.Bge_Un),
    (OpCodes.Bgt_S, OpCodes.Bgt), (OpCodes.Bgt_Un_S, OpCodes.Bgt_Un), (OpCodes.Ble_S, OpCodes.Ble),
    (OpCodes.Ble_Un_S, OpCodes.Ble_Un), (OpCodes.Blt_S, OpCodes.Blt), (OpCodes.Blt_Un_S, OpCodes.Blt_Un),
    (OpCodes.Bne_Un_S, OpCodes.Bne_Un), (OpCodes.Leave_S, OpCodes.Leave)
};
foreach (var pair in promotionPairs)
{
    Run($"promotion_{pair.Short.Name}_preserves_destination", () =>
    {
        using var fixture = Branch(128, pair.Short);
        var branch = fixture.Method.Body.Instructions[0];
        var destination = branch.Operand;
        var originalCount = fixture.Method.Body.Instructions.Count;
        promoter.Invoke(null, new object[] { fixture.Method });
        Check(branch.OpCode == pair.Long && ReferenceEquals(branch.Operand, destination), "Opcode or destination changed incorrectly.");
        Check(fixture.Method.Body.Instructions.Count == originalCount, "Promotion changed the instruction count.");
        using var disk = AssemblyDefinition.ReadAssembly(new MemoryStream(Serialize(fixture.Assembly)));
        var method = disk.MainModule.GetType("OfflineFixtures.Example").Methods.Single();
        Check(ReferenceEquals(method.Body.Instructions[0].Operand, method.Body.Instructions.Last()),
            "Reopened promoted branch no longer points to its original ret.");
        Check(Analyze(method.DeclaringType).Count == 0, "Promoted long branch failed actual Tool analysis.");
        return new { Opcode = pair.Long.Name, InstructionCount = originalCount };
    });
}

Run("promotion_is_idempotent_and_preserves_other_instructions", () =>
{
    using var fixture = Branch(128, OpCodes.Br_S);
    var before = fixture.Method.Body.Instructions.ToArray();
    var remainingOpcodes = before.Skip(1).Select(i => i.OpCode).ToArray();
    promoter.Invoke(null, new object[] { fixture.Method });
    var once = Serialize(fixture.Assembly);
    promoter.Invoke(null, new object[] { fixture.Method });
    var twice = Serialize(fixture.Assembly);
    Check(before.SequenceEqual(fixture.Method.Body.Instructions), "Instruction identities changed.");
    Check(remainingOpcodes.SequenceEqual(before.Skip(1).Select(i => i.OpCode)), "Non-branch instructions changed.");
    Check(once.SequenceEqual(twice), "Second promotion changed the serialized assembly.");
    return new { IdenticalSerializedBytes = true };
});

Write(new { Passed = cases.All(c => c.Status == "passed"), Analyzer = branchAnalyzer.Name,
    Promoter = promoter.Name, CecilVersion = typeof(AssemblyDefinition).Assembly.GetName().Version?.ToString(), Cases = cases });
return cases.All(c => c.Status == "passed") ? 0 : 1;

MethodInfo FindProductionFunction(string name, Type parameter) => productionType
    .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
    .Single(m => (m.Name == name || m.Name.Contains($"g__{name}|", StringComparison.Ordinal))
        && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == parameter);

List<string> Analyze(TypeDefinition type) => ((IEnumerable<string>)branchAnalyzer.Invoke(null, new object[] { type })!).ToList();

void Run(string name, Func<object> action)
{
    try { cases.Add(new(name, "passed", action(), null)); }
    catch (Exception ex)
    {
        var error = ex is TargetInvocationException { InnerException: not null } target ? target.InnerException! : ex;
        cases.Add(new(name, "failed", null, $"{error.GetType().Name}: {error.Message}"));
    }
}

static SyntheticFixture Fixture()
{
    var assembly = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("OfflineFixture", new Version(1, 0)), "OfflineFixture", ModuleKind.Dll);
    var type = new TypeDefinition("OfflineFixtures", "Example", CecilTypeAttributes.Public | CecilTypeAttributes.Abstract,
        assembly.MainModule.TypeSystem.Object);
    assembly.MainModule.Types.Add(type);
    return new(assembly, type, AddMethod(type, "Example"));
}

static MethodDefinition AddMethod(TypeDefinition type, string name)
{
    var method = new MethodDefinition(name, CecilMethodAttributes.Public | CecilMethodAttributes.Static, type.Module.TypeSystem.Void);
    type.Methods.Add(method);
    return method;
}

static SyntheticFixture Branch(int displacement, OpCode opcode)
{
    var fixture = Fixture();
    var il = fixture.Method.Body.GetILProcessor();
    var target = Instruction.Create(displacement >= 0 ? OpCodes.Ret : OpCodes.Nop);
    var branch = Instruction.Create(opcode, target);
    if (displacement >= 0)
    {
        il.Append(branch);
        for (var n = 0; n < displacement; n++) il.Emit(OpCodes.Nop);
        il.Append(target);
    }
    else
    {
        il.Append(target);
        var prefixLength = -displacement - branch.GetSize();
        for (var n = 1; n < prefixLength; n++) il.Emit(OpCodes.Nop);
        il.Append(branch);
        il.Emit(OpCodes.Ret);
    }
    return fixture;
}

// Cecil's writer computes real offsets; hand-assigned offsets would hide layout mistakes.
static byte[] Serialize(AssemblyDefinition assembly)
{
    using var stream = new MemoryStream();
    assembly.Write(stream);
    return stream.ToArray();
}

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Write(object value) => Console.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));

sealed record ProbeCase(string Name, string Status, object? Details, string? Error);
sealed record SyntheticFixture(AssemblyDefinition Assembly, TypeDefinition Type, MethodDefinition Method) : IDisposable
{
    public void Dispose() => Assembly.Dispose();
}

using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;
using System.Text.Json;

internal static class Program
{
    internal const string Original = "bace0307c112620e864d549b5898243e95ffa479b377f3cc1d2767bc3a189c66";
    internal const string MainGame = "d6a1fc24375fdc05165dfd268f524df373a844ef43847dd5818e13b0c7dd9924";
    internal const string StudioGame = "ef0896bfc9ec4475825d3003281b699be3c21f54f3cfea77a0f2b622a3c29b89";
    internal const string LocalVersion = "1.2.6.12";
    internal const string Candidate = "2a7f1e66eccd0b9e886b9df86cc221fa5bf46e85649d25817893d22dba30eceb";
    internal const string Hooks = "Performancer.HookPatch/Hooks";
    internal static readonly string[] Targets = { "DynamicBonesBeforeLateUpdate", "DynamicBonesAfterUpdate" };
    internal static readonly string[] Variants = { "DynamicBone", "DynamicBone_Ver01", "DynamicBone_Ver02" };
    internal static string Hash(string p) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))).ToLowerInvariant();
    internal static string GameIdentity(string path) => Hash(path) switch { StudioGame => "CharaStudio_Data/Managed/Assembly-CSharp.dll", MainGame => "KoikatsuSunshine_Data/Managed/Assembly-CSharp.dll", _ => throw new InvalidOperationException("Unsupported game assembly SHA256") };
    internal static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    internal static void Json(string path, object value) => File.WriteAllText(path, JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
    internal static IEnumerable<TypeDefinition> All(TypeDefinition t) { yield return t; foreach (var n in t.NestedTypes) foreach (var x in All(n)) yield return x; }
    internal static MethodDefinition Method(ModuleDefinition m, string type, string name) => m.GetType(type).Methods.Single(x => x.Name == name);
    internal static CustomAttribute Plugin(AssemblyDefinition a) => a.MainModule.GetType("Performancer.Performancer").CustomAttributes.Single(x => x.AttributeType.FullName == "BepInEx.BepInPlugin");
    internal static AssemblyDefinition Read(string path, string originalPath = null, string gamePath = null)
    {
        var resolver = new DefaultAssemblyResolver();
        foreach (var p in new[] { path, originalPath, gamePath }.Where(x => x != null))
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(p))!;
            resolver.AddSearchDirectory(directory);
            var parent = Directory.GetParent(directory);
            if (parent != null) resolver.AddSearchDirectory(Path.Combine(parent.FullName, "core"));
            if (parent?.Parent != null) resolver.AddSearchDirectory(Path.Combine(parent.Parent.FullName, "BepInEx", "core"));
        }
        return AssemblyDefinition.ReadAssembly(path, new ReaderParameters { AssemblyResolver = resolver });
    }

    internal static void NewOutput(string output, params string[] inputs)
    {
        output = Path.GetFullPath(output);
        Require(!inputs.Any(p => Path.GetFullPath(p).Equals(output, StringComparison.OrdinalIgnoreCase)) && !File.Exists(output) && !Directory.Exists(output) && !File.Exists(output + ".receipt.json"), "A new distinct output is required");
        for (var d = new DirectoryInfo(Path.GetDirectoryName(output)!); d != null; d = d.Parent)
        {
            Require(!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) == 0, "Linked output ancestor denied");
            Require(!new[] { "BepInEx", "UserData", "mods", "abdata" }.Contains(d.Name, StringComparer.OrdinalIgnoreCase) && !d.Name.EndsWith("_Data", StringComparison.OrdinalIgnoreCase), "Runtime/content output denied");
            Require(!File.Exists(Path.Combine(d.FullName, ".git")) && !Directory.Exists(Path.Combine(d.FullName, ".git")), "Repository output denied");
            if (File.Exists(Path.Combine(d.FullName, "CharaStudio.exe"))) Require(Path.GetRelativePath(d.FullName, output).Split(Path.DirectorySeparatorChar)[0] == ".scratch", "Game output must be private scratch");
        }
    }
    internal static void Write(AssemblyDefinition a, string p, bool candidate = false)
    {
        using var buffer = new MemoryStream();
        a.Write(buffer, new WriterParameters { Timestamp = 0 });
        if (candidate) Require(Convert.ToHexString(SHA256.HashData(buffer.ToArray())).ToLowerInvariant() == Candidate, "Candidate differs from frozen reviewed bytes");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(p))!);
        using var file = new FileStream(p, FileMode.CreateNew);
        buffer.Position = 0; buffer.CopyTo(file);
    }

    internal static object[] CheckNative(AssemblyDefinition game)
    {
        return Variants.Select(name =>
        {
            var t = game.MainModule.GetType(name);
            var field = t.Fields.Single(x => x.Name == (name == "DynamicBone_Ver02" ? "Root" : "m_Root"));
            Require(field.IsPublic && !field.IsStatic && field.FieldType.FullName == "UnityEngine.Transform", "Unexpected root field");
            var m = t.Methods.Single(x => x.Name == "UpdateDynamicBones"); var i = m.Body.Instructions;
            Require(i[0].OpCode == OpCodes.Ldarg_0 && i[1].OpCode == OpCodes.Ldfld && ((FieldReference)i[1].Operand).FullName == field.FullName && i[2].OpCode == OpCodes.Ldnull && i[3].OpCode == OpCodes.Call && ((MethodReference)i[3].Operand).FullName == "System.Boolean UnityEngine.Object::op_Equality(UnityEngine.Object,UnityEngine.Object)" && i[4].OpCode == OpCodes.Brfalse_S && ReferenceEquals(i[4].Operand, i[6]) && i[5].OpCode == OpCodes.Ret, "Native Unity root gate differs: " + name);
            return (object)new { variant = name, root = field.FullName, nativeMethod = m.FullName, nativeGuardInstructions = 6, nativeGuard = Audit.Body(m, take: 6, allowExit: true) };
        }).ToArray();
    }

    internal static void AddGate(MethodDefinition method, ModuleDefinition module, ModuleDefinition game)
    {
        var original = method.Body.Instructions[0]; var il = method.Body.GetILProcessor();
        var gate = new List<Instruction>();
        foreach (string name in Variants)
        {
            var type = module.GetTypeReferences().Single(t => t.FullName == name);
            var rootName = name == "DynamicBone_Ver02" ? "Root" : "m_Root";
            var native = Method(game, name, "UpdateDynamicBones");
            var root = new FieldReference(rootName, module.GetTypeReferences().Single(t => t.FullName == "UnityEngine.Transform"), type);
            var eqNative = (MethodReference)native.Body.Instructions[3].Operand;
            var obj = module.GetTypeReferences().Single(t => t.FullName == "UnityEngine.Object");
            var equality = new MethodReference(eqNative.Name, module.TypeSystem.Boolean, obj);
            equality.Parameters.Add(new ParameterDefinition(obj)); equality.Parameters.Add(new ParameterDefinition(obj));
            var readRoot = il.Create(OpCodes.Ldfld, root);
            var next = il.Create(OpCodes.Nop);
            gate.AddRange(new[] { il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Isinst, type), il.Create(OpCodes.Dup), il.Create(OpCodes.Brtrue, readRoot), il.Create(OpCodes.Pop), il.Create(OpCodes.Br, next), readRoot, il.Create(OpCodes.Ldnull), il.Create(OpCodes.Call, equality), il.Create(OpCodes.Brfalse, original) });
            if (method.ReturnType.MetadataType == MetadataType.Boolean) gate.Add(il.Create(OpCodes.Ldc_I4_1));
            gate.Add(il.Create(OpCodes.Ret)); gate.Add(next);
        }
        foreach (var instruction in gate) il.InsertBefore(original, instruction);
    }

    static int Main(string[] args)
    {
        try
        {
            Require(args.Length == 4 || args.Length == 5, "patch original game new-output | probe reviewed-input game fixture new-output | audit|audit-tests original candidate game report | compare-native studio main-game report");
            string mode = args[0], input = args[1];
            if (mode == "compare-native")
            {
                Require(args.Length == 4 && Hash(input) == StudioGame && Hash(args[2]) == MainGame, "Supply exact Studio then main-game assemblies");
                NewOutput(args[3], input, args[2]);
                using var studio = Read(input); using var main = Read(args[2]);
                var studioGuards = JsonSerializer.Serialize(CheckNative(studio)); var mainGuards = JsonSerializer.Serialize(CheckNative(main));
                Require(studioGuards == mainGuards, "Native guards differ");
                var methods = Variants.Select(name => {
                    var left = Method(studio.MainModule, name, "UpdateDynamicBones"); var right = Method(main.MainModule, name, "UpdateDynamicBones");
                    Require(Audit.Body(left) == Audit.Body(right) && left.Attributes == right.Attributes, "Native UpdateDynamicBones differs: " + name);
                    return new { variant = name, fullNativeUpdateBodyEqual = true, instructions = left.Body.Instructions.Count, attributes = left.Attributes.ToString() };
                }).ToArray();
                Json(args[3], new { studioSha256 = StudioGame, mainGameSha256 = MainGame, studioMvid = studio.MainModule.Mvid, mainGameMvid = main.MainModule.Mvid, threeGuardSlicesEqual = true, methods, scope = "Two shipped application assemblies, not publicized references. Exact guard and entire UpdateDynamicBones CIL comparison." }); return 0;
            }
            if (mode == "audit" || mode == "audit-tests")
            {
                Require(args.Length == 5 && Hash(input) == Original, "Unsupported audit inputs"); GameIdentity(args[3]);
                NewOutput(args[4], input, args[2], args[3]);
                if (mode == "audit-tests") { Json(args[4], Audit.Negatives(input, args[2], args[3])); return 0; }
                using var original = Read(input, gamePath: args[3]); using var candidate = Read(args[2], input, args[3]);
                Json(args[4], Audit.Compare(original, candidate)); return 0;
            }
            Require(mode == "patch" || mode == "probe", "Unknown mode");
            string gamePath = args[2], output = args[^1];
            NewOutput(output, args.Skip(1).SkipLast(1).ToArray());
            var gameIdentity = GameIdentity(gamePath);
            Require(mode != "patch" || args.Length == 4 && Hash(input) == Original, "Unsupported original SHA256");
            using var game = Read(gamePath); var native = CheckNative(game);
            using var a = Read(input, gamePath: gamePath);
            if (mode == "probe")
            {
                Require(args.Length == 5, "Probe requires fixture");
                if (Hash(input) != Original)
                {
                    using var receipt = JsonDocument.Parse(File.ReadAllText(input + ".receipt.json"));
                    Require(receipt.RootElement.GetProperty("originalSha256").GetString() == Original && receipt.RootElement.GetProperty("candidateSha256").GetString() == Hash(input), "Unreviewed candidate");
                }
                Probe.Extract(a, game, args[3], output); return 0;
            }
            Require((string)Plugin(a).ConstructorArguments[2].Value == "1.2.6.10", "Unexpected BepInEx version");
            foreach (string name in Targets) AddGate(Method(a.MainModule, Hooks, name), a.MainModule, game.MainModule);
            Plugin(a).ConstructorArguments[2] = new CustomAttributeArgument(a.MainModule.TypeSystem.String, LocalVersion);
            Write(a, output, candidate: true);
            using var originalAssembly = Read(input, gamePath: gamePath); using var readback = Read(output, input, gamePath);
            var audit = Audit.Compare(originalAssembly, readback);
            var result = new { originalSha256 = Original, candidateSha256 = Hash(output), gameAssembly = gameIdentity, gameSha256 = Hash(gamePath), localBepInExVersion = LocalVersion, native, audit, installed = false };
            Json(output + ".receipt.json", result); Console.WriteLine(JsonSerializer.Serialize(result)); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.Message); return 2; }
    }
}

using System.Security.Cryptography;
using Mono.Cecil;
using Mono.Cecil.Cil;

const string OriginalSha = "31af0e869fb96a0f00a686c910b3e34e31d28bd8e6b1b2d7ecbbe56286141529";
const string TypeName = "ShaderManagementToolKKS.ShaderManagementTool";
var json = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
if (args.Length < 2) throw new ArgumentException("analyze <input> | patch <input> <game-root> <new-output>");
var input = Path.GetFullPath(args[1]);
if (!File.Exists(input)) throw new FileNotFoundException("Input assembly is missing.", input);
if (args[0] == "patch" && Hash(input) != OriginalSha) throw new InvalidOperationException("Exact KKS 2.2.0.0 build required.");
using var asm = AssemblyDefinition.ReadAssembly(input);
var type = asm.MainModule.GetType(TypeName) ?? throw new InvalidOperationException("KKS plugin type missing.");
if (args[0] == "analyze") { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(Analyze(type), json)); return; }
if (args[0] != "patch" || args.Length != 4) throw new ArgumentException("patch <input> <game-root> <new-output>");
var output = Path.GetFullPath(args[3]); var gameRoot = Path.GetFullPath(args[2]);
if (File.Exists(output) || Directory.Exists(output) || Within(output, gameRoot) || Within(output, Path.GetDirectoryName(input)!))
    throw new InvalidOperationException("Output must be new and outside game/source directories.");
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
Patch(type);
PresetConversionOptimization.Apply(type);
var branchSafety = BranchSafetyFix.Apply(type);
asm.Write(output);
using var written = AssemblyDefinition.ReadAssembly(output);
var result = Analyze(written.MainModule.GetType(TypeName));
Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { candidateSha256 = Hash(output), analysis = result, branchSafety }, json));
if (!result.Passed) throw new InvalidOperationException("Candidate checks failed; retain output for diagnosis.");

static string Hash(string p) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))).ToLowerInvariant();
static bool Within(string p, string root) => Path.GetFullPath(p).StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
static FieldReference Field(TypeDefinition t, string n) => t.Fields.Single(f => f.Name == n);
static List<string> FlagOrder(Instruction call)
{
    var fields = new List<string>();
    for (var i = call.Previous; i is not null && fields.Count < 4; i = i.Previous)
        if (i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference f && (f.Name is "shaderprop" or "colprop" or "floatprop" or "texprop")) fields.Add(f.Name);
    fields.Reverse(); return fields;
}
static Analysis Analyze(TypeDefinition t)
{
    var calls = t.Methods.SelectMany(m => m.Body.Instructions
        .Where(i => i.Operand is MethodReference mr && mr.Name == "setProperty")
        .Select(i => (Method: m.Name, Flags: FlagOrder(i)))).ToArray();
    var originalFlags = calls.Where(x => !x.Flags.SequenceEqual(new[] { "colprop", "shaderprop", "floatprop", "texprop" }))
        .Select(x => $"{x.Method}: {string.Join(",", x.Flags)}").ToArray();
    var read = t.Methods.Single(m => m.Name == "readfile");
    var writesAfterCorruptRead = read.Body.ExceptionHandlers.Any(handler =>
        handler.HandlerStart is not null && read.Body.Instructions.Skip(read.Body.Instructions.IndexOf(handler.HandlerStart))
            .Any(i => i.Operand is MethodReference mr && mr.Name == "writefile"));
    var readGuarded = ReadFileIsGuarded(read);
    var loop = t.Methods.Single(m => m.Name == "itemshaderchange");
    var multiMaterial = loop.Body.Instructions.Any(i => i.Operand is MethodReference { Name: "get_materials" });
    var itemBatch = multiMaterial ? ItemBatchRepair.Analyze(loop) : null;
    var obj = multiMaterial ? null : loop.Body.Instructions.First(i => i.OpCode == OpCodes.Stloc_S && i.Operand is VariableDefinition v && v.Index == 4);
    var mat = multiMaterial ? null : loop.Body.Instructions.First(i => i.OpCode == OpCodes.Stloc_S && i.Operand is VariableDefinition v && v.Index == 9);
    var objectGuard = itemBatch?.ObjectGuarded ?? (obj?.Next?.Next?.OpCode.Code is Code.Brfalse or Code.Brfalse_S);
    var materialGuard = itemBatch?.MaterialGuarded ?? (mat?.Next?.Next?.OpCode.Code is Code.Brfalse or Code.Brfalse_S);
    var guardedButtons = new[] { ("batchs", 1, "Set", "selGridInt02"), ("itembatch", 1, "Set", "selGridInt02i"),
        ("loadw", 0, "Load", "selGridInt2"), ("delw", 0, "Delete", "selGridInt00") };
    var guardResults = guardedButtons.Select(x => new ButtonGuard(x.Item1, HasValidIndexGuard(t.Methods.Single(m => m.Name == x.Item1), x.Item2, x.Item3, x.Item4))).ToArray();
    var partsCalls = t.Methods.Single(m => m.Name == "selectParts").Body.Instructions
        .Where(i => i.Operand is MethodReference mr && mr.Name == "setProperty").ToArray();
    var partsMethod = t.Methods.Single(m => m.Name == "selectParts");
    var partsGuards = partsCalls.All(i => HasCallsiteIndexGuard(partsMethod, i, "selGridInt02"));
    var presetGuards = guardResults.All(x => x.Guarded) && partsCalls.Length == 7 && partsGuards;
    var resetMethod = t.Methods.Single(m => m.Name == "setProperty");
    var resetCall = resetMethod.Body.Instructions.FirstOrDefault(i => i.Operand is MethodReference mr && mr.Name == "ClearAll");
    var copyReset = resetCall?.Previous?.OpCode == OpCodes.Ldsfld
        && resetCall.Previous.Operand is FieldReference copyField && copyField.Name == "CopyData";
    var invalidBranches = InvalidBranches(t);
    var passed = calls.Length == 10 && originalFlags.Length == 0 && !writesAfterCorruptRead && readGuarded && objectGuard && materialGuard && copyReset && invalidBranches.Count == 0 && (itemBatch?.Passed ?? true);
    return new Analysis(passed && presetGuards, calls.Length, originalFlags, writesAfterCorruptRead, readGuarded, objectGuard, materialGuard, guardResults, partsCalls.Length, partsGuards, copyReset, invalidBranches, itemBatch);
}
static List<string> InvalidBranches(TypeDefinition type)
{
    var errors = new List<string>();
    foreach (var method in type.Methods.Where(m => m.HasBody))
    {
        var instructions = method.Body.Instructions.ToHashSet();
        foreach (var instruction in instructions)
        {
            if (instruction.OpCode.OperandType is OperandType.InlineBrTarget or OperandType.ShortInlineBrTarget)
            {
                if (instruction.Operand is not Instruction target || !instructions.Contains(target))
                    errors.Add($"{method.Name}: IL_{instruction.Offset:x4} has no valid branch target");
                else if (instruction.OpCode.OperandType == OperandType.ShortInlineBrTarget
                    && target.Offset - (instruction.Offset + instruction.GetSize()) is < sbyte.MinValue or > sbyte.MaxValue)
                    errors.Add($"{method.Name}: IL_{instruction.Offset:x4} short branch is out of range");
            }
            else if (instruction.OpCode.OperandType == OperandType.InlineSwitch
                && (instruction.Operand is not Instruction[] targets || targets.Any(t => t is null || !instructions.Contains(t))))
                errors.Add($"{method.Name}: IL_{instruction.Offset:x4} has an invalid switch target");
        }
    }
    return errors;
}
static bool HasCallsiteIndexGuard(MethodDefinition method, Instruction call, string indexName)
{
    var callIndex = method.Body.Instructions.IndexOf(call);
    for (var i = callIndex - 1; i >= Math.Max(0, callIndex - 40); i--)
    {
        var hasCall = method.Body.Instructions[i];
        if (hasCall.OpCode != OpCodes.Call || hasCall.Operand is not MethodReference { Name: "HasPresetIndex" }) continue;
        var loadIndex = hasCall.Previous;
        var loadThis = loadIndex?.Previous;
        var branch = hasCall.Next;
        if (loadIndex?.OpCode != OpCodes.Ldfld || loadIndex.Operand is not FieldReference index || index.Name != indexName
            || loadThis?.OpCode != OpCodes.Ldarg_0
            || branch?.OpCode.Code is not (Code.Brfalse or Code.Brfalse_S)
            || branch.Operand is not Instruction destination) continue;
        if (method.Body.Instructions.IndexOf(destination) > callIndex) return true;
    }
    return false;
}
static bool ReadFileIsGuarded(MethodDefinition method)
{
    var instructions = method.Body.Instructions;
    var backupStore = instructions.FirstOrDefault(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference field && field.Name == "readfileBackup");
    var helperCalls = instructions.Where(i => i.Operand is MethodReference mr && mr.Name == "RestorePresetData").ToArray();
    var handler = method.Body.ExceptionHandlers.FirstOrDefault(e => e.HandlerType == ExceptionHandlerType.Catch);
    var saveBackup = backupStore?.Previous?.OpCode == OpCodes.Ldfld && backupStore.Previous.Operand is FieldReference prior && prior.Name == "saveData"
        && backupStore.Previous.Previous?.OpCode == OpCodes.Ldarg_0 && backupStore.Previous.Previous.Previous?.OpCode == OpCodes.Ldarg_0;
    if (!saveBackup || handler?.HandlerStart is null || helperCalls.Length != 2) return false;
    var successInit = helperCalls.FirstOrDefault(i => instructions.IndexOf(i) < instructions.IndexOf(handler.HandlerStart));
    var failureInit = helperCalls.FirstOrDefault(i => instructions.IndexOf(i) > instructions.IndexOf(handler.HandlerStart));
    if (successInit?.Previous?.OpCode != OpCodes.Ldarg_0 || failureInit?.Previous?.OpCode != OpCodes.Ldarg_0) return false;
    var handlerStart = instructions.IndexOf(handler.HandlerStart);
    var catchHelper = instructions.IndexOf(failureInit);
    var hasCloseInCatch = catchHelper > handlerStart && instructions.Skip(handlerStart).Take(catchHelper - handlerStart)
        .Any(i => i.Operand is MethodReference { Name: "Close" });
    var helper = method.DeclaringType.Methods.SingleOrDefault(m => m.Name == "RestorePresetData");
    var restoresExistingData = helper is not null && helper.Body.Instructions.Any(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference f && f.Name == "saveData")
        && helper.Body.Instructions.Any(i => i.OpCode.Code is Code.Brfalse or Code.Brfalse_S)
        && helper.Body.Instructions.Any(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference f && f.Name == "readfileBackup");
    return hasCloseInCatch && restoresExistingData;
}
static bool HasValidIndexGuard(MethodDefinition method, int occurrence, string label, string indexName)
{
    var labels = method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldstr && Equals(i.Operand, label)).ToArray();
    if (occurrence >= labels.Length) return false;
    var button = labels[occurrence].Next;
    while (button is not null && !(button.OpCode == OpCodes.Call && button.Operand is MethodReference mr && mr.Name == "Button")) button = button.Next;
    var branch = button?.Next?.Next?.Next;
    if (branch is null || branch.OpCode.Code is not (Code.Brfalse or Code.Brfalse_S)) return false;
    var sequence = new[] { branch.Next, branch.Next?.Next, branch.Next?.Next?.Next, branch.Next?.Next?.Next?.Next, branch.Next?.Next?.Next?.Next?.Next };
    if (sequence[0]?.OpCode != OpCodes.Ldarg_0 || sequence[1]?.OpCode != OpCodes.Ldarg_0
        || sequence[2] is not { OpCode: var loadField, Operand: FieldReference index } || loadField != OpCodes.Ldfld || index.Name != indexName
        || sequence[3]?.Operand is not MethodReference { Name: "HasPresetIndex" }
        || sequence[4] is not { OpCode.Code: Code.Brfalse or Code.Brfalse_S, Operand: Instruction target }) return false;
    return Equals(target, branch.Operand);
}
static void Patch(TypeDefinition t)
{
    foreach (var method in t.Methods)
        foreach (var call in method.Body.Instructions.Where(i => i.Operand is MethodReference mr && mr.Name == "setProperty").ToArray())
            PatchPresetFlags(method, call);
    var hasIndex = AddPresetIndexCheck(t, t.Module);
    GuardPresetButtons(t, hasIndex);
    GuardPresetMutators(t, AddHasPreset(t, t.Module));
    PreserveCorruptPresetFile(t.Methods.Single(m => m.Name == "readfile"));
    ItemBatchRepair.Apply(t);
    ClearCopyDataBeforePresetSelection(t.Methods.Single(m => m.Name == "setProperty"));
}

static void ClearCopyDataBeforePresetSelection(MethodDefinition method)
{
    var copyContainer = method.DeclaringType.Methods.Single(m => m.Name == "translation").Parameters[0].ParameterType;
    var editorReference = method.Module.GetTypeReferences().FirstOrDefault(t => t.FullName == "MaterialEditorAPI.MaterialEditorPluginBase")
        ?? throw new InvalidOperationException("MaterialEditorPluginBase reference is missing.");
    var copyData = new FieldReference("CopyData", copyContainer, editorReference);
    var clear = new MethodReference("ClearAll", method.Module.TypeSystem.Void, copyData.FieldType) { HasThis = true };
    var il = method.Body.GetILProcessor();
    var first = method.Body.Instructions[0];
    var guard = new[]
    {
        il.Create(OpCodes.Ldsfld, copyData),
        il.Create(OpCodes.Callvirt, method.Module.ImportReference(clear))
    };
    il.InsertBefore(first, guard[0]);
    il.InsertAfter(guard[0], guard[1]);
}

static MethodDefinition AddPresetIndexCheck(TypeDefinition t, ModuleDefinition module)
{
    var saveData = Field(t, "saveData");
    var saveDic = saveData.FieldType.Resolve()!.Fields.Single(f => f.Name == "saveDic");
    var count = new MethodReference("get_Count", module.TypeSystem.Int32, saveDic.FieldType) { HasThis = true };
    var method = new MethodDefinition("HasPresetIndex", MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
    method.Parameters.Add(new ParameterDefinition("index", ParameterAttributes.None, module.TypeSystem.Int32));
    t.Methods.Add(method);
    var il = method.Body.GetILProcessor();
    var no = il.Create(OpCodes.Ldc_I4_0);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, saveData); il.Emit(OpCodes.Brfalse, no);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, saveData); il.Emit(OpCodes.Ldfld, saveDic); il.Emit(OpCodes.Brfalse, no);
    il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Blt, no);
    il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, saveData); il.Emit(OpCodes.Ldfld, saveDic);
    il.Emit(OpCodes.Callvirt, count); il.Emit(OpCodes.Clt); il.Emit(OpCodes.Ret);
    il.Append(no); il.Emit(OpCodes.Ret);
    return method;
}

static void GuardPresetButtons(TypeDefinition t, MethodDefinition hasIndex)
{
    GuardPresetButton(t.Methods.Single(m => m.Name == "batchs"), hasIndex, 1, "Set", "selGridInt02");
    GuardPresetButton(t.Methods.Single(m => m.Name == "itembatch"), hasIndex, 1, "Set", "selGridInt02i");
    GuardPresetButton(t.Methods.Single(m => m.Name == "loadw"), hasIndex, 0, "Load", "selGridInt2");
    GuardPresetButton(t.Methods.Single(m => m.Name == "delw"), hasIndex, 0, "Delete", "selGridInt00");
    GuardSelectPartsPresetActions(t.Methods.Single(m => m.Name == "selectParts"), hasIndex);
}

static void GuardSelectPartsPresetActions(MethodDefinition method, MethodDefinition hasIndex)
{
    PromoteShortBranches(method);
    var il = method.Body.GetILProcessor();
    var calls = method.Body.Instructions.Where(i => i.Operand is MethodReference mr && mr.Name == "setProperty").ToArray();
    if (calls.Length != 7) throw new InvalidOperationException($"Expected seven preset Set branches, got {calls.Length}.");
    foreach (var call in calls)
    {
        var callIndex = method.Body.Instructions.IndexOf(call);
        var branch = method.Body.Instructions.Take(callIndex).LastOrDefault(i =>
            (i.OpCode.Code is Code.Brfalse or Code.Brfalse_S)
            && i.Previous?.OpCode.Code is Code.Ldloc or Code.Ldloc_S or Code.Ldloc_0 or Code.Ldloc_1 or Code.Ldloc_2 or Code.Ldloc_3
            && i.Operand is Instruction destination && method.Body.Instructions.IndexOf(destination) > callIndex)
            ?? throw new InvalidOperationException("Preset category branch not found.");
        if (branch.Operand is not Instruction destination) throw new InvalidOperationException("Preset category destination missing.");
        var index = Field(method.DeclaringType, "selGridInt02");
        var insertionPoint = branch;
        foreach (var instruction in new[] { il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, index),
                     il.Create(OpCodes.Call, hasIndex), il.Create(OpCodes.Brfalse, destination) })
        {
            il.InsertAfter(insertionPoint, instruction);
            insertionPoint = instruction;
        }
    }
}

static void PromoteShortBranches(MethodDefinition method)
{
    var longBranches = new Dictionary<Code, OpCode>
    {
        [Code.Br_S] = OpCodes.Br,
        [Code.Brfalse_S] = OpCodes.Brfalse,
        [Code.Brtrue_S] = OpCodes.Brtrue,
        [Code.Beq_S] = OpCodes.Beq,
        [Code.Bge_S] = OpCodes.Bge,
        [Code.Bge_Un_S] = OpCodes.Bge_Un,
        [Code.Bgt_S] = OpCodes.Bgt,
        [Code.Bgt_Un_S] = OpCodes.Bgt_Un,
        [Code.Ble_S] = OpCodes.Ble,
        [Code.Ble_Un_S] = OpCodes.Ble_Un,
        [Code.Blt_S] = OpCodes.Blt,
        [Code.Blt_Un_S] = OpCodes.Blt_Un,
        [Code.Bne_Un_S] = OpCodes.Bne_Un,
        [Code.Leave_S] = OpCodes.Leave
    };
    foreach (var instruction in method.Body.Instructions)
        if (longBranches.TryGetValue(instruction.OpCode.Code, out var promoted)) instruction.OpCode = promoted;
}

static void GuardPresetButton(MethodDefinition method, MethodDefinition hasIndex, int occurrence, string label, string indexName)
{
    var labels = method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldstr && Equals(i.Operand, label)).ToArray();
    if (occurrence >= labels.Length) throw new InvalidOperationException($"Button label {label}[{occurrence}] missing in {method.Name}.");
    var cursor = labels[occurrence].Next;
    while (cursor is not null && !(cursor.OpCode == OpCodes.Call && cursor.Operand is MethodReference mr && mr.Name == "Button")) cursor = cursor.Next;
    if (cursor?.Next?.OpCode != OpCodes.Stloc_0 && cursor?.Next?.OpCode != OpCodes.Stloc_1 && cursor?.Next?.OpCode != OpCodes.Stloc_2 && cursor?.Next?.OpCode != OpCodes.Stloc_3 && cursor?.Next?.OpCode != OpCodes.Stloc_S)
        throw new InvalidOperationException($"Button local store missing in {method.Name}.");
    var branch = cursor.Next!.Next!.Next!;
    if (branch.OpCode.Code is not (Code.Brfalse or Code.Brfalse_S) || branch.Operand is not Instruction destination)
        throw new InvalidOperationException($"Button branch missing in {method.Name}.");
    var index = Field(method.DeclaringType, indexName);
    var il = method.Body.GetILProcessor();
    var insertionPoint = branch;
    foreach (var instruction in new[] { il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldfld, index),
                 il.Create(OpCodes.Call, hasIndex), il.Create(OpCodes.Brfalse, destination) })
    {
        il.InsertAfter(insertionPoint, instruction);
        insertionPoint = instruction;
    }
}

static MethodDefinition AddHasPreset(TypeDefinition t, ModuleDefinition module)
{
    var data = Field(t, "saveData");
    var dictionaryField = data.FieldType.Resolve()!.Fields.Single(f => f.Name == "saveDic");
    var nonGenericDictionary = new TypeReference("System.Collections", "IDictionary", module, module.TypeSystem.CoreLibrary);
    var contains = new MethodReference("Contains", module.TypeSystem.Boolean, nonGenericDictionary) { HasThis = true };
    contains.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
    var method = new MethodDefinition("HasPreset", MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Boolean);
    method.Parameters.Add(new ParameterDefinition("name", ParameterAttributes.None, module.TypeSystem.String)); t.Methods.Add(method);
    var il = method.Body.GetILProcessor(); var no = il.Create(OpCodes.Ldc_I4_0);
    il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Brfalse, no);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, data); il.Emit(OpCodes.Brfalse, no);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, data); il.Emit(OpCodes.Ldfld, dictionaryField); il.Emit(OpCodes.Brfalse, no);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, data); il.Emit(OpCodes.Ldfld, dictionaryField);
    il.Emit(OpCodes.Castclass, nonGenericDictionary);
    il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Callvirt, contains); il.Emit(OpCodes.Ret); il.Append(no); il.Emit(OpCodes.Ret); return method;
}

static void GuardPresetMutators(TypeDefinition t, MethodDefinition hasPreset)
{
    foreach (var name in new[] { "setProperty", "deletePreset" })
    {
        var method = t.Methods.Single(m => m.Name == name); var first = method.Body.Instructions[0];
        var ret = method.Body.Instructions.Last(i => i.OpCode == OpCodes.Ret); var il = method.Body.GetILProcessor();
        var guard = new[] { il.Create(OpCodes.Ldarg_0), il.Create(OpCodes.Ldarg_1), il.Create(OpCodes.Call, hasPreset), il.Create(OpCodes.Brfalse, ret) };
        il.InsertBefore(first, guard[0]);
        for (var i = 1; i < guard.Length; i++) il.InsertAfter(guard[i - 1], guard[i]);
    }
}
static void PatchPresetFlags(MethodDefinition m, Instruction call)
{
    var loads = new List<Instruction>();
    for (var i = call.Previous; i is not null && loads.Count < 4; i = i.Previous)
        if (i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference f && (f.Name is "shaderprop" or "colprop" or "floatprop" or "texprop")) loads.Add(i);
    loads.Reverse();
    var current = loads.Select(i => ((FieldReference)i.Operand).Name).ToArray();
    var allowed = new[] { "shaderprop", "colprop", "floatprop", "texprop" };
    if (loads.Count != 4 || current.Any(x => !allowed.Contains(x)) || current.Distinct().Count() != 4)
        throw new InvalidOperationException($"Unexpected preset argument shape in {m.Name}: {string.Join(",", current)}.");
    var expected = new[] { "colprop", "shaderprop", "floatprop", "texprop" };
    for (var i = 0; i < expected.Length; i++) loads[i].Operand = Field(m.DeclaringType, expected[i]);
}
static void PreserveCorruptPresetFile(MethodDefinition m)
{
    var write = m.Body.Instructions.First(i => i.Operand is MethodReference mr && mr.Name == "writefile");
    var receiver = write.Previous ?? throw new InvalidOperationException("readfile fallback receiver missing");
    var close = m.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().First(x => x.Name == "Close" && x.Parameters.Count == 0);
    var helper = new MethodDefinition("RestorePresetData", MethodAttributes.Private | MethodAttributes.HideBySig, m.Module.TypeSystem.Void);
    m.DeclaringType.Methods.Add(helper);
    var data = Field(m.DeclaringType, "saveData");
    var format = data.FieldType.Resolve()!;
    var dic = format.Fields.Single(f => f.Name == "saveDic");
    var backup = new FieldDefinition("readfileBackup", FieldAttributes.Private, data.FieldType);
    m.DeclaringType.Fields.Add(backup);
    var il = helper.Body.GetILProcessor();
    var restoreLabel = il.Create(OpCodes.Nop);
    var validReturn = il.Create(OpCodes.Ret);
    var done = il.Create(OpCodes.Ret);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, data); il.Emit(OpCodes.Brfalse, restoreLabel);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, data); il.Emit(OpCodes.Ldfld, dic); il.Emit(OpCodes.Brfalse, restoreLabel);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Stfld, backup);
    il.Append(validReturn);
    il.Append(restoreLabel);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, backup); il.Emit(OpCodes.Stfld, data);
    il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Stfld, backup);
    il.Append(done);
    var ilRead = m.Body.GetILProcessor();
    var init = new MethodReference(helper.Name, m.Module.TypeSystem.Void, m.DeclaringType) { HasThis = true };
    var first = m.Body.Instructions[0];
    var saveBackup = new[] { ilRead.Create(OpCodes.Ldarg_0), ilRead.Create(OpCodes.Ldarg_0), ilRead.Create(OpCodes.Ldfld, data), ilRead.Create(OpCodes.Stfld, backup) };
    ilRead.InsertBefore(first, saveBackup[0]);
    for (var i = 1; i < saveBackup.Length; i++)
    {
        ilRead.InsertAfter(saveBackup[i - 1], saveBackup[i]);
    }
    var store = m.Body.Instructions.First(i => i.OpCode == OpCodes.Stfld && i.Operand is FieldReference field && field.Name == "saveData");
    ilRead.InsertAfter(store, ilRead.Create(OpCodes.Ldarg_0));
    ilRead.InsertAfter(store.Next!, ilRead.Create(OpCodes.Call, init));
    var skipClose = ilRead.Create(OpCodes.Nop);
    var closeInstructions = new[]
    {
        ilRead.Create(OpCodes.Ldloc_0), ilRead.Create(OpCodes.Brfalse, skipClose),
        ilRead.Create(OpCodes.Ldloc_0), ilRead.Create(OpCodes.Callvirt, close), skipClose
    };
    var insertionPoint = receiver.Previous;
    foreach (var instruction in closeInstructions)
    {
        if (insertionPoint is null) ilRead.InsertBefore(receiver, instruction);
        else ilRead.InsertAfter(insertionPoint, instruction);
        insertionPoint = instruction;
    }
    ilRead.Replace(write, Instruction.Create(OpCodes.Call, init));
}
sealed record ButtonGuard(string Method, bool Guarded);
sealed record Analysis(bool Passed, int PresetSetPropertyCallCount, IReadOnlyList<string> IncorrectPresetFlagCalls, bool CorruptPresetReadOverwritesFile, bool PresetReadNormalizesAndCloses, bool NullSelectedObjectGuarded, bool NullSelectedMaterialGuarded, IReadOnlyList<ButtonGuard> EmptyPresetActionsGuarded, int SelectPartsPresetCalls, bool SelectPartsPresetActionsGuarded, bool CopyDataClearedBeforePresetSelection, IReadOnlyList<string> InvalidBranchTargets, ItemBatchRepair.Report? ItemBatch);

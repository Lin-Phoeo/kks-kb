// BranchSafetyFix.cs — r32 add-on for the KKS ShaderManagementTool 2.2.0.0 Cecil patcher.
// Drop next to Program.cs (same project). Hook: in Program.cs replace
//     Patch(type); asm.Write(output);
// with
//     Patch(type); var safety = BranchSafetyFix.Apply(type); asm.Write(output);
//     Console.Error.WriteLine(System.Text.Json.JsonSerializer.Serialize(safety, json));
// Must run AFTER every IL insertion (including any later setProperty/revtranslation edits) and BEFORE Write.
//
// Why: Mono.Cecil writes short branches as an unchecked (sbyte) cast. Inserting IL between a *.s branch and its
// target can wrap the displacement onto another valid instruction. The existing post-write InvalidBranches()
// re-reads the file, where every short displacement is in range by construction, so it can only catch wraps that
// land between instructions. This pass computes real offsets on the in-memory body before writing and promotes
// only the branches that no longer fit. When nothing overflows, no opcode changes and output bytes are identical.
using Mono.Cecil;
using Mono.Cecil.Cil;

static class BranchSafetyFix
{
    public sealed record Report(
        IReadOnlyList<string> PromotedShortBranches,
        string ObjectSkipTarget,
        string MaterialSkipTarget);

    static readonly Dictionary<Code, OpCode> LongForm = new()
    {
        [Code.Br_S] = OpCodes.Br, [Code.Brfalse_S] = OpCodes.Brfalse, [Code.Brtrue_S] = OpCodes.Brtrue,
        [Code.Beq_S] = OpCodes.Beq, [Code.Bge_S] = OpCodes.Bge, [Code.Bge_Un_S] = OpCodes.Bge_Un,
        [Code.Bgt_S] = OpCodes.Bgt, [Code.Bgt_Un_S] = OpCodes.Bgt_Un, [Code.Ble_S] = OpCodes.Ble,
        [Code.Ble_Un_S] = OpCodes.Ble_Un, [Code.Blt_S] = OpCodes.Blt, [Code.Blt_Un_S] = OpCodes.Blt_Un,
        [Code.Bne_Un_S] = OpCodes.Bne_Un, [Code.Leave_S] = OpCodes.Leave
    };

    public static Report Apply(TypeDefinition type)
    {
        var promoted = new List<string>();
        var errors = new List<string>();
        foreach (var method in type.Methods.Where(m => m.HasBody))
        {
            promoted.AddRange(PromoteOutOfRange(method));
            errors.AddRange(CheckProtectedRegions(method));
            errors.AddRange(CheckEarlyReturnGuards(method));
        }
        var loop = type.Methods.SingleOrDefault(m => m.Name == "itemshaderchange");
        var rewritten = loop?.Body.Instructions.Any(i => i.Operand is MethodReference { Name: "get_materials" }) == true;
        var itemReport = rewritten ? ItemBatchRepair.Analyze(loop!) : null;
        if (itemReport is { Passed: false }) errors.AddRange(itemReport.Errors);
        var objectSkip = rewritten ? "verified by item batch semantic analysis: " + itemReport!.ObjectGuarded
            : loop is null ? "itemshaderchange missing" : CheckForeachSkip(loop, 4);
        var materialSkip = rewritten ? "verified full material loop and null skip: " + itemReport!.MaterialGuarded
            : loop is null ? "itemshaderchange missing" : CheckForSkip(loop, 9, 7);
        foreach (var s in new[] { objectSkip, materialSkip })
            if (s.StartsWith("mismatch", StringComparison.Ordinal)) errors.Add("itemshaderchange: " + s);
        if (errors.Count > 0)
            throw new InvalidOperationException("Branch safety check failed:\n" + string.Join("\n", errors));
        return new Report(promoted, objectSkip, materialSkip);
    }

    // Offsets as Cecil's CodeWriter will lay them out.
    public static void ComputeOffsets(MethodBody body)
    {
        var offset = 0;
        foreach (var i in body.Instructions) { i.Offset = offset; offset += i.GetSize(); }
    }

    public static List<string> PromoteOutOfRange(MethodDefinition method)
    {
        var body = method.Body; var promoted = new List<string>();
        bool changed;
        do
        {
            changed = false;
            ComputeOffsets(body);
            foreach (var i in body.Instructions)
            {
                if (i.OpCode.OperandType != OperandType.ShortInlineBrTarget || i.Operand is not Instruction target) continue;
                var delta = target.Offset - (i.Offset + i.GetSize());
                if (delta is >= sbyte.MinValue and <= sbyte.MaxValue) continue;
                promoted.Add($"{method.Name}: IL_{i.Offset:x4} {i.OpCode.Name} -> {LongForm[i.OpCode.Code].Name} (delta {delta})");
                i.OpCode = LongForm[i.OpCode.Code];
                changed = true; // sizes moved; recompute and rescan until stable (promotion only grows code, so this terminates)
            }
        } while (changed);
        return promoted;
    }

    // ECMA-335: a br*/switch may not enter a try/handler/filter except by falling into (or targeting) the try start,
    // and may not leave one except with leave/leave.s.
    public static List<string> CheckProtectedRegions(MethodDefinition method)
    {
        var body = method.Body; var errors = new List<string>();
        if (!body.HasExceptionHandlers) return errors;
        ComputeOffsets(body);
        var end = body.Instructions.Count == 0 ? 0 : body.Instructions[^1].Offset + body.Instructions[^1].GetSize();
        int Off(Instruction? i) => i?.Offset ?? end;
        var regions = new List<(string Kind, int Start, int End)>();
        foreach (var h in body.ExceptionHandlers)
        {
            regions.Add(("try", Off(h.TryStart), Off(h.TryEnd)));
            regions.Add(("handler", Off(h.HandlerStart), Off(h.HandlerEnd)));
            if (h.FilterStart is not null) regions.Add(("filter", Off(h.FilterStart), Off(h.HandlerStart)));
        }
        foreach (var i in body.Instructions)
        {
            var targets = i.Operand switch { Instruction t => new[] { t }, Instruction[] ts => ts, _ => null };
            if (targets is null) continue;
            var isLeave = i.OpCode.Code is Code.Leave or Code.Leave_S;
            foreach (var t in targets)
                foreach (var r in regions)
                {
                    bool srcIn = i.Offset >= r.Start && i.Offset < r.End, dstIn = t.Offset >= r.Start && t.Offset < r.End;
                    if (!srcIn && dstIn && !(r.Kind == "try" && t.Offset == r.Start))
                        errors.Add($"{method.Name}: IL_{i.Offset:x4} {i.OpCode.Name} enters {r.Kind} IL_{r.Start:x4}..IL_{r.End:x4} at IL_{t.Offset:x4}");
                    if (srcIn && !dstIn && !isLeave)
                        errors.Add($"{method.Name}: IL_{i.Offset:x4} {i.OpCode.Name} exits {r.Kind} IL_{r.Start:x4}..IL_{r.End:x4} without leave");
                }
        }
        return errors;
    }

    // GuardPresetMutators jumps from an empty stack straight to the method's last `ret`. Valid only for void methods.
    public static List<string> CheckEarlyReturnGuards(MethodDefinition method)
    {
        var errors = new List<string>();
        if (method.ReturnType.MetadataType == MetadataType.Void) return errors;
        foreach (var i in method.Body.Instructions)
            if (i.Operand is MethodReference { Name: "HasPreset" or "HasPresetIndex" }
                && i.Next is { OpCode.Code: Code.Brfalse or Code.Brfalse_S, Operand: Instruction { OpCode.Code: Code.Ret } })
                errors.Add($"{method.Name}: early-return guard in non-void method ({method.ReturnType.FullName})");
        return errors;
    }

    // Object guard from GuardSelectedObjects: `stloc.s V4; ldloc.s V4; brfalse X` — X must reload the SAME enumerator
    // that produced V4 and call MoveNext, otherwise a null entry would jump into a different loop.
    public static string CheckForeachSkip(MethodDefinition method, int elementIndex)
    {
        var ins = method.Body.Instructions;
        var store = ins.FirstOrDefault(i => StoredVar(method, i) is { } v && v.Index == elementIndex);
        if (store is null) return $"unverified: no store to V_{elementIndex}";
        var skip = store.Next?.Next;
        if (skip is not { OpCode.Code: Code.Brfalse or Code.Brfalse_S, Operand: Instruction target }) return "unverified: no null-skip branch after store";
        var p = store.Previous;
        while (p is not null && p.OpCode.Code is Code.Castclass or Code.Isinst or Code.Unbox_Any or Code.Unbox) p = p.Previous;
        if (p?.Operand is not MethodReference { Name: "get_Current" }) return "unverified: element not produced by get_Current";
        var producer = LoadedVar(method, p.Previous);
        var consumer = LoadedVar(method, target);
        var moveNext = target.Next?.Operand is MethodReference { Name: "MoveNext" };
        if (producer is null || consumer is null) return "unverified: enumerator load pattern not recognised";
        if (producer != consumer || !moveNext)
            return $"mismatch: V_{elementIndex} comes from enumerator V_{producer.Index}, skip goes to V_{consumer.Index}{(moveNext ? "" : " (no MoveNext)")}";
        return $"verified: skip -> enumerator V_{producer.Index}.MoveNext";
    }

    // Material guard: `stloc.s V9; ldloc.s V9; brfalse X` — X must be `ldloc V7; ldc.i4.1; add` and V9 must be indexed by V7.
    public static string CheckForSkip(MethodDefinition method, int elementIndex, int counterIndex)
    {
        var ins = method.Body.Instructions;
        var store = ins.FirstOrDefault(i => StoredVar(method, i) is { } v && v.Index == elementIndex);
        if (store is null) return $"unverified: no store to V_{elementIndex}";
        var skip = store.Next?.Next;
        if (skip is not { OpCode.Code: Code.Brfalse or Code.Brfalse_S, Operand: Instruction target }) return "unverified: no null-skip branch after store";
        var incrementOk = LoadedVar(method, target)?.Index == counterIndex && target.Next?.OpCode.Code == Code.Ldc_I4_1 && target.Next.Next?.OpCode.Code == Code.Add;
        if (!incrementOk) return $"mismatch: skip target is not V_{counterIndex}++";
        var indexed = store.Previous is { OpCode.Code: Code.Ldelem_Ref or Code.Ldelem_Any } || store.Previous?.Operand is MethodReference { Name: "get_Item" };
        var indexVar = indexed ? LoadedVar(method, store.Previous!.Previous) : null;
        if (indexVar is null) return $"verified increment V_{counterIndex}++ (element index source unrecognised)";
        return indexVar.Index == counterIndex ? $"verified: skip -> V_{counterIndex}++ (element[V_{counterIndex}])"
                                              : $"mismatch: V_{elementIndex} indexed by V_{indexVar.Index}, skip increments V_{counterIndex}";
    }

    static VariableDefinition? LoadedVar(MethodDefinition m, Instruction? i) => i?.OpCode.Code switch
    {
        Code.Ldloc_0 => m.Body.Variables[0], Code.Ldloc_1 => m.Body.Variables[1],
        Code.Ldloc_2 => m.Body.Variables[2], Code.Ldloc_3 => m.Body.Variables[3],
        Code.Ldloc or Code.Ldloc_S or Code.Ldloca or Code.Ldloca_S => i.Operand as VariableDefinition,
        _ => null
    };

    static VariableDefinition? StoredVar(MethodDefinition m, Instruction i) => i.OpCode.Code switch
    {
        Code.Stloc_0 => m.Body.Variables[0], Code.Stloc_1 => m.Body.Variables[1],
        Code.Stloc_2 => m.Body.Variables[2], Code.Stloc_3 => m.Body.Variables[3],
        Code.Stloc or Code.Stloc_S => i.Operand as VariableDefinition,
        _ => null
    };
}

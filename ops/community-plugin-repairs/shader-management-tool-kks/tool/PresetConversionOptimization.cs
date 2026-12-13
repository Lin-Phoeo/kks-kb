using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class PresetConversionOptimization
{
    public static void Apply(TypeDefinition type)
    {
        if (type.FullName != "ShaderManagementToolKKS.ShaderManagementTool")
            throw new InvalidOperationException("Unexpected Shader Management Tool type.");
        var method = type.Methods.Single(m => m.Name == "setProperty");
        var convert = type.Methods.Single(m => m.Name == "revtranslation");
        if (!method.HasThis || !method.HasBody || method.ReturnType.MetadataType != MetadataType.Void
            || method.Parameters.Count != 5 || method.Parameters[0].ParameterType.MetadataType != MetadataType.String
            || method.Parameters.Skip(1).Any(p => p.ParameterType.MetadataType != MetadataType.Boolean)
            || !convert.HasThis || convert.Parameters.Count != 1 || convert.ReturnType.IsValueType
            || method.Body.ExceptionHandlers.Count != 0 || method.Body.Variables.Count == 0
            || method.Body.Variables[0].VariableType.FullName != convert.Parameters[0].ParameterType.FullName)
            throw new InvalidOperationException("Unexpected preset conversion signature or body.");

        var instructions = method.Body.Instructions;
        var calls = instructions.Where(i => i.Operand is MethodReference r && r.Name == "revtranslation").ToArray();
        var fields = new[] { "MaterialColorPropertyList", "MaterialFloatPropertyList", "MaterialTexturePropertyList", "MaterialShaderList" };
        if (calls.Length != fields.Length)
            throw new InvalidOperationException("Expected four original preset conversions; refusing a changed or already optimized body.");

        for (var index = 0; index < calls.Length; index++)
        {
            var call = calls[index];
            if (call.OpCode != OpCodes.Call || call.Operand is not MethodReference reference || reference.FullName != convert.FullName
                || call.Previous?.OpCode != OpCodes.Ldloc_0 || call.Previous.Previous?.OpCode != OpCodes.Ldarg_0
                || call.Previous.Previous.Previous is not { OpCode: var copyOpcode, Operand: FieldReference copy }
                || copyOpcode != OpCodes.Ldsfld || copy.Name != "CopyData" || copy.FieldType.FullName != convert.ReturnType.FullName
                || call.Next is not { OpCode: var readOpcode, Operand: FieldReference read }
                || readOpcode != OpCodes.Ldfld || read.Name != fields[index] || read.DeclaringType.FullName != convert.ReturnType.FullName
                || call.Next.Next is not { OpCode: var writeOpcode, Operand: FieldReference write }
                || writeOpcode != OpCodes.Stfld || write.FullName != read.FullName)
                throw new InvalidOperationException($"Unexpected preset conversion/assignment shape at occurrence {index}.");
        }

        var sourceStore = instructions.Single(i => i.OpCode == OpCodes.Stloc_0);
        var firstFlag = sourceStore.Next;
        if (sourceStore.Previous?.OpCode != OpCodes.Callvirt
            || sourceStore.Previous.Operand is not MethodReference { Name: "get_Item" }
            || firstFlag?.OpCode != OpCodes.Ldarg_2 || instructions.IndexOf(sourceStore) >= instructions.IndexOf(calls[0]))
            throw new InvalidOperationException("Expected the original preset lookup before the flag checks.");

        // A prepended long name guard is compatible. Do not grow an unfamiliar short jump across this insertion.
        var insertionIndex = instructions.IndexOf(firstFlag);
        foreach (var instruction in instructions)
        {
            if (instruction.OpCode.OperandType != OperandType.ShortInlineBrTarget || instruction.Operand is not Instruction target)
                continue;
            if ((instructions.IndexOf(instruction) < insertionIndex) != (instructions.IndexOf(target) < insertionIndex))
                throw new InvalidOperationException("Unexpected short branch crossing the conversion insertion point.");
        }

        var converted = new VariableDefinition(convert.ReturnType);
        method.Body.Variables.Add(converted);
        var il = method.Body.GetILProcessor();
        var once = new List<Instruction> { il.Create(OpCodes.Ldarg, method.Parameters[1]) };
        foreach (var parameter in method.Parameters.Skip(2))
        {
            once.Add(il.Create(OpCodes.Ldarg, parameter));
            once.Add(il.Create(OpCodes.Or));
        }
        once.Add(il.Create(OpCodes.Brfalse, firstFlag));
        once.Add(il.Create(OpCodes.Ldarg_0));
        once.Add(il.Create(OpCodes.Ldloc_0));
        once.Add(il.Create(OpCodes.Call, (MethodReference)calls[0].Operand));
        once.Add(il.Create(OpCodes.Stloc, converted));
        foreach (var instruction in once) il.InsertBefore(firstFlag, instruction);

        // Keep instruction identities so existing branch destinations remain attached.
        foreach (var call in calls)
        {
            call.Previous.Previous.OpCode = OpCodes.Ldloc;
            call.Previous.Previous.Operand = converted;
            call.Previous.OpCode = OpCodes.Nop;
            call.Previous.Operand = null;
            call.OpCode = OpCodes.Nop;
            call.Operand = null;
        }
    }
}

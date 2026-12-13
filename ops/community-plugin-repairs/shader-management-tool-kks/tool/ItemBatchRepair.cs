using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class ItemBatchRepair
{
    public sealed record Report(bool Passed, bool UsesMaterials, bool IncludesInactiveRenderers,
        bool SelectedGuarded, bool MissingShaderGuarded, bool SelectedEntryGuarded,
        bool ObjectGuarded, bool RendererGuarded, bool MaterialGuarded,
        bool RendererLoop, bool MaterialLoop, bool EnumeratorDisposed,
        bool UsesMaterialEditor, bool PreservesRenderQueue, IReadOnlyList<string> Errors);

    public static Report Apply(TypeDefinition type)
    {
        if (type.FullName != "ShaderManagementToolKKS.ShaderManagementTool"
            || type.Module.TypeSystem.CoreLibrary.Name != "mscorlib")
            throw new InvalidOperationException("Expected the original KKS plugin and mscorlib target.");
        var method = type.Methods.Single(m => m.Name == "itemshaderchange");
        if (!method.HasThis || !method.HasBody || method.Parameters.Count != 0
            || method.ReturnType.MetadataType != MetadataType.Void)
            throw new InvalidOperationException("Unexpected itemshaderchange signature.");
        var original = method.Body;
        var references = original.Instructions.Select(i => i.Operand).OfType<MethodReference>().ToArray();
        MethodReference Ref(string owner, string name) => references.Where(r => r.DeclaringType.FullName == owner && r.Name == name)
            .GroupBy(r => r.FullName).Select(g => g.First()).Single();
        FieldDefinition Flag(string name) => type.Fields.Single(f => f.Name == name && f.FieldType.MetadataType == MetadataType.Boolean);
        var selected = Flag("selected");
        var usePreset = Flag("usePreseti");
        var keepQueue = Flag("excluderenQ");
        var sourceShader = type.Fields.Single(f => f.Name == "srcshader" && f.FieldType.FullName == "UnityEngine.Shader");
        var getSelected = Ref("KKAPI.Studio.StudioAPI", "GetSelectedObjects");
        var getEnumerator = references.Single(r => r.Name == "GetEnumerator");
        var current = references.Single(r => r.Name == "get_Current");
        var moveNext = Ref("System.Collections.IEnumerator", "MoveNext");
        var dispose = Ref("System.IDisposable", "Dispose");
        var getId = Ref("KK_Plugins.MaterialEditor.MEStudio", "GetObjectID");
        var getObject = Ref(type.FullName, "Getobject");
        var components = (GenericInstanceMethod)Ref("UnityEngine.GameObject", "GetComponentsInChildren");
        var getMaterial = Ref("UnityEngine.Renderer", "get_material");
        var getController = Ref("KK_Plugins.MaterialEditor.MEStudio", "GetSceneController");
        var paste = Ref("KK_Plugins.MaterialEditor.SceneController", "MaterialPasteEdits");
        var setShader = Ref("KK_Plugins.MaterialEditor.SceneController", "SetMaterialShader");
        var getQueue = Ref("UnityEngine.Material", "get_renderQueue");
        var setQueue = new MethodReference("SetMaterialShaderRenderQueue", type.Module.TypeSystem.Void, getController.ReturnType) { HasThis = true };
        setQueue.Parameters.Add(new ParameterDefinition(type.Module.TypeSystem.Int32));
        setQueue.Parameters.Add(new ParameterDefinition(getMaterial.ReturnType));
        setQueue.Parameters.Add(new ParameterDefinition(type.Module.TypeSystem.Int32));
        setQueue.Parameters.Add(new ParameterDefinition(type.Module.TypeSystem.Boolean));
        var getName = Ref("UnityEngine.Object", "get_name");
        var unityObject = getName.DeclaringType;
        var alive = new MethodReference("op_Inequality", type.Module.TypeSystem.Boolean, unityObject);
        alive.Parameters.Add(new ParameterDefinition(unityObject));
        alive.Parameters.Add(new ParameterDefinition(unityObject));
        var materialsType = new ArrayType(getMaterial.ReturnType);
        var getMaterials = new MethodReference("get_materials", materialsType, getMaterial.DeclaringType) { HasThis = true };
        if (components.GenericArguments.Count != 1 || components.GenericArguments[0].FullName != "UnityEngine.Renderer"
            || components.Parameters.Count != 1 || components.Parameters[0].ParameterType.MetadataType != MetadataType.Boolean)
            throw new InvalidOperationException("Expected GetComponentsInChildren<Renderer>(bool).");
        var enumeratorType = new GenericInstanceType(((GenericInstanceType)getEnumerator.ReturnType).ElementType);
        enumeratorType.GenericArguments.Add(getId.Parameters[0].ParameterType);

        var body = new MethodBody(method) { InitLocals = true, MaxStackSize = 5 };
        VariableDefinition Local(TypeReference reference)
        {
            var local = new VariableDefinition(reference);
            body.Variables.Add(local);
            return local;
        }
        var sequence = Local(getSelected.ReturnType);
        var enumerator = Local(enumeratorType);
        var controller = Local(getController.ReturnType);
        var entry = Local(getId.Parameters[0].ParameterType);
        var id = Local(type.Module.TypeSystem.Int32);
        var gameObject = Local(getObject.ReturnType);
        var renderers = Local(new ArrayType(getMaterial.DeclaringType));
        var rendererIndex = Local(type.Module.TypeSystem.Int32);
        var renderer = Local(getMaterial.DeclaringType);
        var materials = Local(materialsType);
        var materialIndex = Local(type.Module.TypeSystem.Int32);
        var material = Local(getMaterial.ReturnType);
        var queue = Local(type.Module.TypeSystem.Int32);
        var il = body.GetILProcessor();
        var end = il.Create(OpCodes.Ret);
        var prepare = il.Create(OpCodes.Call, getController);
        var advance = il.Create(OpCodes.Ldloc, enumerator);
        var entryBody = il.Create(OpCodes.Ldloc, enumerator);
        var rendererBody = il.Create(OpCodes.Ldloc, renderers);
        var rendererIncrement = il.Create(OpCodes.Ldloc, rendererIndex);
        var rendererCheck = il.Create(OpCodes.Ldloc, rendererIndex);
        var materialBody = il.Create(OpCodes.Ldloc, materials);
        var materialIncrement = il.Create(OpCodes.Ldloc, materialIndex);
        var materialCheck = il.Create(OpCodes.Ldloc, materialIndex);
        var edit = il.Create(OpCodes.Ldarg_0);
        var shaderEdit = il.Create(OpCodes.Ldloc, controller);
        var restoreQueue = il.Create(OpCodes.Ldarg_0);
        var handler = il.Create(OpCodes.Ldloc, enumerator);
        var handlerEnd = il.Create(OpCodes.Endfinally);
        void UnityGuard(VariableDefinition value, Instruction skip)
        {
            il.Emit(OpCodes.Ldloc, value); il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Call, alive); il.Emit(OpCodes.Brfalse, skip);
        }

        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, selected); il.Emit(OpCodes.Brfalse, end);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, usePreset); il.Emit(OpCodes.Brtrue, prepare);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, sourceShader);
        il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Call, alive); il.Emit(OpCodes.Brfalse, end);
        il.Append(prepare); il.Emit(OpCodes.Stloc, controller); il.Emit(OpCodes.Ldloc, controller); il.Emit(OpCodes.Brfalse, end);
        il.Emit(OpCodes.Call, getSelected); il.Emit(OpCodes.Stloc, sequence);
        il.Emit(OpCodes.Ldloc, sequence); il.Emit(OpCodes.Brfalse, end);
        il.Emit(OpCodes.Ldloc, sequence); il.Emit(OpCodes.Callvirt, getEnumerator); il.Emit(OpCodes.Stloc, enumerator);
        il.Emit(OpCodes.Ldloc, enumerator); il.Emit(OpCodes.Brfalse, end);
        var tryStart = il.Create(OpCodes.Br, advance);
        il.Append(tryStart);
        il.Append(entryBody); il.Emit(OpCodes.Callvirt, current); il.Emit(OpCodes.Stloc, entry);
        il.Emit(OpCodes.Ldloc, entry); il.Emit(OpCodes.Brfalse, advance);
        il.Emit(OpCodes.Ldloc, entry); il.Emit(OpCodes.Call, getId); il.Emit(OpCodes.Stloc, id);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldloc, id); il.Emit(OpCodes.Call, getObject); il.Emit(OpCodes.Stloc, gameObject);
        UnityGuard(gameObject, advance);
        il.Emit(OpCodes.Ldloc, gameObject); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Callvirt, components); il.Emit(OpCodes.Stloc, renderers);
        il.Emit(OpCodes.Ldloc, renderers); il.Emit(OpCodes.Brfalse, advance);
        il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Stloc, rendererIndex); il.Emit(OpCodes.Br, rendererCheck);
        il.Append(rendererBody); il.Emit(OpCodes.Ldloc, rendererIndex); il.Emit(OpCodes.Ldelem_Ref); il.Emit(OpCodes.Stloc, renderer);
        UnityGuard(renderer, rendererIncrement);
        il.Emit(OpCodes.Ldloc, renderer); il.Emit(OpCodes.Callvirt, getMaterials); il.Emit(OpCodes.Stloc, materials);
        il.Emit(OpCodes.Ldloc, materials); il.Emit(OpCodes.Brfalse, rendererIncrement);
        il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Stloc, materialIndex); il.Emit(OpCodes.Br, materialCheck);
        il.Append(materialBody); il.Emit(OpCodes.Ldloc, materialIndex); il.Emit(OpCodes.Ldelem_Ref); il.Emit(OpCodes.Stloc, material);
        UnityGuard(material, materialIncrement);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, keepQueue); il.Emit(OpCodes.Brfalse, edit);
        il.Emit(OpCodes.Ldloc, material); il.Emit(OpCodes.Callvirt, getQueue); il.Emit(OpCodes.Stloc, queue);
        il.Append(edit); il.Emit(OpCodes.Ldfld, usePreset); il.Emit(OpCodes.Brfalse, shaderEdit);
        il.Emit(OpCodes.Ldloc, controller); il.Emit(OpCodes.Ldloc, id); il.Emit(OpCodes.Ldloc, material); il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Callvirt, paste); il.Emit(OpCodes.Br, restoreQueue);
        il.Append(shaderEdit); il.Emit(OpCodes.Ldloc, id); il.Emit(OpCodes.Ldloc, material);
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, sourceShader); il.Emit(OpCodes.Callvirt, getName); il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Callvirt, setShader);
        // Restore through ME so the retained queue is also saved with the scene.
        il.Append(restoreQueue); il.Emit(OpCodes.Ldfld, keepQueue); il.Emit(OpCodes.Brfalse, materialIncrement);
        il.Emit(OpCodes.Ldloc, controller); il.Emit(OpCodes.Ldloc, id); il.Emit(OpCodes.Ldloc, material);
        il.Emit(OpCodes.Ldloc, queue); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Callvirt, setQueue);
        il.Append(materialIncrement); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stloc, materialIndex);
        il.Append(materialCheck); il.Emit(OpCodes.Ldloc, materials); il.Emit(OpCodes.Ldlen); il.Emit(OpCodes.Conv_I4); il.Emit(OpCodes.Blt, materialBody);
        il.Append(rendererIncrement); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Add); il.Emit(OpCodes.Stloc, rendererIndex);
        il.Append(rendererCheck); il.Emit(OpCodes.Ldloc, renderers); il.Emit(OpCodes.Ldlen); il.Emit(OpCodes.Conv_I4); il.Emit(OpCodes.Blt, rendererBody);
        il.Append(advance); il.Emit(OpCodes.Callvirt, moveNext); il.Emit(OpCodes.Brtrue, entryBody); il.Emit(OpCodes.Leave, end);
        il.Append(handler); il.Emit(OpCodes.Brfalse, handlerEnd); il.Emit(OpCodes.Ldloc, enumerator); il.Emit(OpCodes.Callvirt, dispose);
        il.Append(handlerEnd); il.Append(end);
        body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
            { TryStart = tryStart, TryEnd = handler, HandlerStart = handler, HandlerEnd = end });
        method.Body = body;
        var report = Analyze(method);
        if (!report.Passed)
        {
            method.Body = original;
            throw new InvalidOperationException("Item batch rewrite failed structural checks: " + string.Join("; ", report.Errors));
        }
        return report;
    }

    public static Report Analyze(MethodDefinition method)
    {
        var errors = new List<string>();
        var instructions = method.Body.Instructions;
        Instruction? Call(string owner, string name) => instructions.FirstOrDefault(i => IsCall(i, owner, name));
        Instruction? Field(string name) => instructions.FirstOrDefault(i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference f && f.Name == name);
        Instruction? Store(VariableDefinition? variable) => variable is null ? null : instructions.FirstOrDefault(i => Stored(method, i) == variable);
        bool Check(bool value, string error) { if (!value) errors.Add(error); return value; }
        var selected = Field("selected");
        var sourceShader = Field("srcshader");
        var selectedCall = Call("KKAPI.Studio.StudioAPI", "GetSelectedObjects");
        var controllerCall = Call("KK_Plugins.MaterialEditor.MEStudio", "GetSceneController");
        var currentCall = instructions.FirstOrDefault(i => i.Operand is MethodReference { Name: "get_Current" });
        var moveNextCall = Call("System.Collections.IEnumerator", "MoveNext");
        var advance = moveNextCall?.Previous;
        var objectCall = Call(method.DeclaringType.FullName, "Getobject");
        var componentsCall = Call("UnityEngine.GameObject", "GetComponentsInChildren");
        var materialsCall = Call("UnityEngine.Renderer", "get_materials");
        var getQueue = Call("UnityEngine.Material", "get_renderQueue");
        var setQueue = Call("KK_Plugins.MaterialEditor.SceneController", "SetMaterialShaderRenderQueue");
        var paste = Call("KK_Plugins.MaterialEditor.SceneController", "MaterialPasteEdits");
        var shader = Call("KK_Plugins.MaterialEditor.SceneController", "SetMaterialShader");
        var renderer = Loaded(method, materialsCall?.Previous);
        var material = Loaded(method, getQueue?.Previous);
        var rendererStore = Store(renderer);
        var materialStore = Store(material);
        var rendererLoop = FindArrayLoop(method, componentsCall?.Next, rendererStore);
        var materialLoop = FindArrayLoop(method, materialsCall?.Next, materialStore);
        var usesMaterials = Check(materialsCall is not null && !instructions.Any(i => IsCall(i, "UnityEngine.Renderer", "get_material")), "Renderer.materials call missing or scalar material call remains.");
        var includeInactive = Check(componentsCall?.Previous?.OpCode == OpCodes.Ldc_I4_1
            && componentsCall.Operand is GenericInstanceMethod generic && generic.GenericArguments.SingleOrDefault()?.FullName == "UnityEngine.Renderer", "Inactive renderers are not included.");
        var selectionGuard = Check(selected?.Previous?.OpCode == OpCodes.Ldarg_0 && IsFalseBranch(selected.Next, instructions.Last())
            && selectedCall is not null && instructions.IndexOf(selected) < instructions.IndexOf(selectedCall), "Selected flag does not guard enumeration.");
        var presetBypass = Field("usePreseti");
        var shaderGuard = Check(sourceShader?.Previous?.OpCode == OpCodes.Ldarg_0 && sourceShader.Next?.OpCode == OpCodes.Ldnull
            && IsCall(sourceShader.Next.Next, "UnityEngine.Object", "op_Inequality")
            && IsFalseBranch(sourceShader.Next.Next?.Next, instructions.Last())
            && presetBypass?.Next is { OpCode.Code: Code.Brtrue or Code.Brtrue_S, Operand: Instruction bypass }
            && bypass == controllerCall && selectedCall is not null && instructions.IndexOf(sourceShader) < instructions.IndexOf(selectedCall)
            && !instructions.Any(i => i.Operand is MethodReference { Name: "ClearAll" }), "Missing/destroyed source shader is not safely bypassed in preset mode or rejected before mutation.");
        var entryGuard = Check(currentCall is not null && Stored(method, currentCall.Next) is { } entry
            && Loaded(method, currentCall.Next?.Next) == entry && IsFalseBranch(currentCall.Next?.Next?.Next, advance), "Null selection entry does not skip to MoveNext.");
        var objectGuard = Check(UnityGuardAfterStore(method, objectCall?.Next, advance), "Null/destroyed/non-item object does not skip to MoveNext.");
        var rendererGuard = Check(UnityGuardAfterStore(method, rendererStore, rendererLoop?.Increment), "Null/destroyed renderer does not skip to its increment.");
        var materialGuard = Check(UnityGuardAfterStore(method, materialStore, materialLoop?.Increment), "Null/destroyed material does not skip to its slot increment.");
        var rendererLoopValid = Check(rendererLoop is not null && ArrayNullGuard(method, componentsCall?.Next, advance), "Renderer array loop or null-array skip is invalid.");
        var materialLoopValid = Check(materialLoop is not null && ArrayNullGuard(method, materialsCall?.Next, rendererLoop?.Increment), "Material array is not fully indexed or its null-array skip is invalid.");
        var enumerator = Loaded(method, moveNextCall?.Previous);
        var dispose = Call("System.IDisposable", "Dispose");
        var handler = method.Body.ExceptionHandlers.SingleOrDefault(h => h.HandlerType == ExceptionHandlerType.Finally);
        var disposed = Check(enumerator is not null && Loaded(method, currentCall?.Previous) == enumerator
            && Loaded(method, dispose?.Previous) == enumerator && handler is not null
            && Loaded(method, handler.HandlerStart) == enumerator && dispose is not null
            && instructions.IndexOf(dispose) >= instructions.IndexOf(handler.HandlerStart)
            && instructions.IndexOf(dispose) < instructions.IndexOf(handler.HandlerEnd)
            && handler.HandlerEnd?.Previous?.OpCode == OpCodes.Endfinally, "Selection enumerator finally/dispose is missing.");
        var persistence = Check(paste?.Previous?.OpCode == OpCodes.Ldc_I4_1 && shader?.Previous?.OpCode == OpCodes.Ldc_I4_1
            && Loaded(method, paste.Previous.Previous) == material && material is not null
            && instructions.Any(i => IsCall(i, "KK_Plugins.MaterialEditor.MEStudio", "GetObjectID"))
            && controllerCall is not null, "Original MaterialEditor edit/save entry points are missing.");
        var queueLocal = Stored(method, getQueue?.Next);
        var idLocal = Stored(method, Call("KK_Plugins.MaterialEditor.MEStudio", "GetObjectID")?.Next);
        var controllerLocal = Stored(method, controllerCall?.Next);
        var queueStores = instructions.Where(i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference { Name: "excluderenQ" }).ToArray();
        var queuePreserved = Check(queueLocal is not null && idLocal is not null && controllerLocal is not null
            && setQueue is { OpCode.Code: Code.Callvirt, Operand: MethodReference queueMethod }
            && queueMethod.HasThis && queueMethod.ReturnType.MetadataType == MetadataType.Void
            && queueMethod.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(new[]
                { "System.Int32", "UnityEngine.Material", "System.Int32", "System.Boolean" })
            && setQueue.Previous?.OpCode == OpCodes.Ldc_I4_1
            && Loaded(method, setQueue.Previous.Previous) == queueLocal
            && Loaded(method, setQueue.Previous.Previous?.Previous) == material
            && Loaded(method, setQueue.Previous.Previous?.Previous?.Previous) == idLocal
            && Loaded(method, setQueue.Previous.Previous?.Previous?.Previous?.Previous) == controllerLocal
            && queueStores.Length == 2 && queueStores[0].Next is { OpCode.Code: Code.Brfalse or Code.Brfalse_S, Operand: Instruction editStart }
            && instructions.IndexOf(getQueue!) < instructions.IndexOf(editStart)
            && editStart.OpCode == OpCodes.Ldarg_0 && editStart.Next?.Operand is FieldReference { Name: "usePreseti" }
            && IsFalseBranch(queueStores[1].Next, materialLoop?.Increment)
            && queueStores[1].Next?.Next == setQueue.Previous.Previous?.Previous?.Previous?.Previous
            && setQueue.Next == materialLoop?.Increment,
            "Keep RenderQueue must restore the captured queue through ME with the same controller, item ID, material and setProperty=true.");
        foreach (var instruction in instructions)
        {
            if (instruction.OpCode.OperandType is OperandType.InlineBrTarget or OperandType.ShortInlineBrTarget
                && (instruction.Operand is not Instruction target || !instructions.Contains(target)))
                errors.Add("Detached branch target in itemshaderchange.");
            if (instruction.OpCode.OperandType == OperandType.ShortInlineBrTarget)
                errors.Add("Expected long branches in the rewritten item batch method.");
        }
        return new Report(errors.Count == 0, usesMaterials, includeInactive, selectionGuard, shaderGuard, entryGuard,
            objectGuard, rendererGuard, materialGuard, rendererLoopValid, materialLoopValid, disposed, persistence, queuePreserved, errors);
    }

    private sealed record ArrayLoop(Instruction Increment);

    private static ArrayLoop? FindArrayLoop(MethodDefinition method, Instruction? arrayStore, Instruction? elementStore)
    {
        var array = Stored(method, arrayStore);
        var elementStart = elementStore?.Previous?.Previous?.Previous;
        var index = Loaded(method, elementStore?.Previous?.Previous);
        if (array is null || index is null || elementStore?.Previous?.OpCode != OpCodes.Ldelem_Ref
            || Loaded(method, elementStart) != array) return null;
        var zero = arrayStore?.Next?.Next?.Next;
        if (zero?.OpCode != OpCodes.Ldc_I4_0 || Stored(method, zero.Next) != index
            || zero.Next?.Next is not { OpCode.Code: Code.Br or Code.Br_S, Operand: Instruction check }) return null;
        if (Loaded(method, check) != index || Loaded(method, check.Next) != array
            || check.Next?.Next?.OpCode != OpCodes.Ldlen || check.Next.Next.Next?.OpCode != OpCodes.Conv_I4
            || check.Next.Next.Next.Next is not { OpCode.Code: Code.Blt or Code.Blt_S, Operand: Instruction destination }
            || destination != elementStart) return null;
        var increment = check.Previous?.Previous?.Previous?.Previous;
        if (Loaded(method, increment) != index || increment?.Next?.OpCode != OpCodes.Ldc_I4_1
            || increment.Next.Next?.OpCode != OpCodes.Add || Stored(method, increment.Next.Next.Next) != index) return null;
        return new ArrayLoop(increment);
    }

    private static bool UnityGuardAfterStore(MethodDefinition method, Instruction? store, Instruction? skip) =>
        Stored(method, store) is { } local && Loaded(method, store?.Next) == local && store?.Next?.Next?.OpCode == OpCodes.Ldnull
        && IsCall(store.Next.Next.Next, "UnityEngine.Object", "op_Inequality") && IsFalseBranch(store.Next.Next.Next?.Next, skip);

    private static bool ArrayNullGuard(MethodDefinition method, Instruction? store, Instruction? skip) =>
        Stored(method, store) is { } local && Loaded(method, store?.Next) == local && IsFalseBranch(store?.Next?.Next, skip);

    private static bool IsFalseBranch(Instruction? instruction, Instruction? destination) => destination is not null
        && instruction is { OpCode.Code: Code.Brfalse or Code.Brfalse_S } && ReferenceEquals(instruction.Operand, destination);

    private static bool IsCall(Instruction? instruction, string owner, string name) =>
        instruction is { OpCode.Code: Code.Call or Code.Callvirt, Operand: MethodReference method }
        && method.DeclaringType.FullName == owner && method.Name == name;

    private static VariableDefinition? Loaded(MethodDefinition method, Instruction? instruction) => instruction?.OpCode.Code switch
    {
        Code.Ldloc_0 => method.Body.Variables[0], Code.Ldloc_1 => method.Body.Variables[1],
        Code.Ldloc_2 => method.Body.Variables[2], Code.Ldloc_3 => method.Body.Variables[3],
        Code.Ldloc or Code.Ldloc_S => instruction.Operand as VariableDefinition, _ => null
    };

    private static VariableDefinition? Stored(MethodDefinition method, Instruction? instruction) => instruction?.OpCode.Code switch
    {
        Code.Stloc_0 => method.Body.Variables[0], Code.Stloc_1 => method.Body.Variables[1],
        Code.Stloc_2 => method.Body.Variables[2], Code.Stloc_3 => method.Body.Variables[3],
        Code.Stloc or Code.Stloc_S => instruction.Operand as VariableDefinition, _ => null
    };
}

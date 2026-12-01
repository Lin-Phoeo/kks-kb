using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;

[BepInPlugin("local.kks.fyuv.straightalpha", "FYUV straight alpha composite", "1.0.0")]
[BepInProcess("CharaStudio")]
[BepInDependency(FyId)]
public sealed class StraightAlpha : BaseUnityPlugin
{
    const string FyId = "com.fox.fuckyouruvs";
    const string Digest = "42ad384ca5372364d821903205ffe0a80b99083ccb40e6efd3a4e08f74d185bc";
    static FieldInfo layers, opacity;
    static MethodInfo simple;
    Harmony patch;

    void Awake()
    {
        var asm = Chainloader.PluginInfos[FyId].Instance.GetType().Assembly;
        using (var file = File.OpenRead(asm.Location))
        using (var sha = SHA256.Create())
            if (!String.Equals(BitConverter.ToString(sha.ComputeHash(file)).Replace("-", ""), Digest, StringComparison.OrdinalIgnoreCase))
            { Logger.LogWarning("Unknown FYUV build; original compositor retained."); return; }
        var canvas = asm.GetType("KoikatsuUVEditor.Runtime.ImageGpuCanvas", true);
        layers = AccessTools.Field(canvas, "_sourceLayers");
        opacity = AccessTools.Field(asm.GetType("KoikatsuUVEditor.Runtime.ImageLayer", true), "Opacity");
        simple = AccessTools.DeclaredMethod(canvas, "RebuildSimpleComposite");
        if (layers == null || opacity == null || simple == null) throw new MissingMemberException("FYUV compositor signature differs");
        patch = new Harmony(Info.Metadata.GUID);
        patch.Patch(AccessTools.DeclaredMethod(canvas,"RebuildComposite"),
            transpiler: new HarmonyMethod(typeof(StraightAlpha), nameof(UseStraightAlpha)));
        Logger.LogInfo("Straight-alpha GPU compositing enabled; the single-layer copy remains available.");
    }
    void OnDestroy() { if (patch != null) patch.UnpatchSelf(); }

    static bool IsCopyOnly(object data)
    {
        var list = data as IList;
        return list != null && list.Count == 1 && (float)opacity.GetValue(list[0]) >= 0.9999f;
    }
    static IEnumerable<CodeInstruction> UseStraightAlpha(IEnumerable<CodeInstruction> instructions)
    {
        var il = instructions.ToList();
        int call = il.FindIndex(x => x.Calls(simple));
        if (call < 2 || il.Count(x => x.Calls(simple)) != 1 || il[call-1].opcode != OpCodes.Ldarg_0 ||
            (il[call-2].opcode != OpCodes.Brfalse_S && il[call-2].opcode != OpCodes.Brfalse))
            throw new InvalidProgramException("FYUV fast-path branch not recognized");
        var fullPass = il[call-2].operand;
        il.InsertRange(call-1, new[] {
            new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, layers),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(StraightAlpha),nameof(IsCopyOnly))),
            new CodeInstruction(OpCodes.Brfalse, fullPass)
        });
        return il;
    }
}

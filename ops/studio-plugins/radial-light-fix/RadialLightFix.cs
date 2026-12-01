using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

[BepInPlugin("codex.radialmenu.lightfix", "Radial Menu KKS Light Fix", "1.0.0")]
[BepInDependency("com.yourname.radialmenu", BepInDependency.DependencyFlags.HardDependency)]
[BepInIncompatibility("local.studiofocus.radial-light-fix")]
[BepInProcess("CharaStudio")]
public sealed class RadialLightFix : BaseUnityPlugin
{
    private const string ExpectedHash = "07ea408b28a254337a880536b89176704c80bb16b6e9d868c815c8597e31ec6f";
    private const string OldButton = "04_System/00_Root/Viewport/Content/Light";
    private const string NativeButton = "04_System/Viewport/Content/Light";
    private Harmony patch;

    private void Awake()
    {
        var info = Chainloader.PluginInfos["com.yourname.radialmenu"];
        using (var sha = SHA256.Create())
        using (var stream = File.OpenRead(info.Location))
        {
            string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
            if (hash != ExpectedHash) throw new InvalidOperationException("Light Fix supports only the inspected RadialMenu 1.2.0 DLL; got " + hash);
        }
        Type iterator = info.Instance.GetType().GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
            .Single(t => t.Name.StartsWith("<ExecuteMenuOption>", StringComparison.Ordinal));
        MethodInfo moveNext = AccessTools.Method(iterator, "MoveNext");
        if (moveNext == null || moveNext.DeclaringType != iterator || moveNext.IsStatic ||
            moveNext.ReturnType != typeof(bool) || moveNext.GetParameters().Length != 0)
            throw new InvalidOperationException("Unexpected ExecuteMenuOption iterator MoveNext signature");
        patch = new Harmony("codex.radialmenu.lightfix");
        try
        {
            patch.Patch(moveNext, transpiler: new HarmonyMethod(typeof(RadialLightFix), "Rewrite"));
            Logger.LogInfo("Light Fix 1.0.0 applied: native Light button path and CanvasGroup visibility; original DLL and two IL sites verified.");
        }
        catch { patch.UnpatchSelf(); patch = null; throw; }
    }

    private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        int paths = 0, visibility = 0;
        bool atLightPanel = false;
        foreach (var code in codes)
        {
            if (code.opcode == OpCodes.Ldstr && Equals(code.operand, OldButton))
            {
                code.operand = NativeButton;
                paths++;
            }
            if (code.opcode == OpCodes.Ldstr && Equals(code.operand, "04_System/03_Light")) atLightPanel = true;
            var called = code.operand as MethodInfo;
            if (atLightPanel && code.opcode == OpCodes.Callvirt && called != null &&
                called.DeclaringType == typeof(GameObject) && called.Name == "get_activeSelf")
            {
                code.opcode = OpCodes.Call;
                code.operand = AccessTools.Method(typeof(RadialLightFix), "LightIsVisible");
                atLightPanel = false;
                visibility++;
            }
        }
        if (paths != 1 || visibility != 1 || atLightPanel)
            throw new InvalidOperationException("Unexpected CharacterLighting IL; path=" + paths + " visibility=" + visibility);
        return codes;
    }

    private static bool LightIsVisible(GameObject panel)
    {
        if (panel == null || !panel.activeInHierarchy) return false;
        var group = panel.GetComponent<CanvasGroup>();
        return group != null && group.alpha > 0f && group.interactable && group.blocksRaycasts;
    }

    private void OnDestroy()
    {
        if (patch != null) patch.UnpatchSelf();
    }
}

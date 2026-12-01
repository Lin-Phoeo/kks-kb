using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using HarmonyLib;
using UnityEngine;

internal static class BoundaryTests
{
    private const string OldButton = "04_System/00_Root/Viewport/Content/Light";
    private const string NativeButton = "04_System/Viewport/Content/Light";
    private const string LightPanel = "04_System/03_Light";
    private const string Owner = "codex.radialmenu.lightfix";
    private static readonly MethodInfo ActiveSelf = typeof(GameObject).GetProperty("activeSelf").GetGetMethod();
    private static readonly List<CaseResult> Results = new List<CaseResult>();

    private sealed class CaseResult
    {
        public string group { get; set; }
        public string name { get; set; }
        public string status { get; set; }
        public string error { get; set; }
    }

    private sealed class InstructionSnapshot
    {
        public OpCode Opcode;
        public object Operand;
        public Label[] Labels;
        public ExceptionBlock[] Blocks;

        public InstructionSnapshot(CodeInstruction code)
        {
            Opcode = code.opcode;
            Operand = code.operand;
            Labels = code.labels.ToArray();
            Blocks = code.blocks.ToArray();
        }
    }

    private sealed class OtherActiveObject
    {
        public bool activeSelf { get { return true; } }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Run(string group, string name, Action test)
    {
        try
        {
            test();
            Results.Add(new CaseResult { group = group, name = name, status = "passed" });
        }
        catch (Exception error)
        {
            Results.Add(new CaseResult
            {
                group = group, name = name, status = "failed",
                error = error.GetType().FullName + ": " + error.Message
            });
        }
    }

    private static object InvokeProduction(string name, object instance, params object[] arguments)
    {
        MethodInfo method = typeof(RadialLightFix).GetMethod(name,
            BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
        Check(method != null, "Missing production method: " + name);
        try
        {
            return method.Invoke(instance, arguments);
        }
        catch (TargetInvocationException error)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private static List<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
    {
        // The only rewrite is the private method in the separately compiled production assembly.
        return ((IEnumerable<CodeInstruction>)InvokeProduction("Rewrite", null, instructions)).ToList();
    }

    private static IEnumerable<CodeInstruction> Stream(IEnumerable<CodeInstruction> instructions)
    {
        foreach (CodeInstruction code in instructions) yield return code;
    }

    private static List<CodeInstruction> Sites(int paths, int visibility)
    {
        var codes = new List<CodeInstruction>();
        for (int index = 0; index < paths; index++)
        {
            codes.Add(new CodeInstruction(OpCodes.Ldstr, OldButton));
            codes.Add(new CodeInstruction(OpCodes.Pop));
        }
        for (int index = 0; index < visibility; index++)
        {
            codes.Add(new CodeInstruction(OpCodes.Ldstr, LightPanel));
            codes.Add(new CodeInstruction(OpCodes.Pop));
            codes.Add(new CodeInstruction(OpCodes.Ldarg_0));
            codes.Add(new CodeInstruction(OpCodes.Callvirt, ActiveSelf));
            codes.Add(new CodeInstruction(OpCodes.Pop));
        }
        return codes;
    }

    private static void Reject(IEnumerable<CodeInstruction> instructions, int paths, int visibility)
    {
        InvalidOperationException rejection = null;
        try { Rewrite(instructions); }
        catch (InvalidOperationException error) { rejection = error; }
        Check(rejection != null, "Unexpected IL was accepted");
        Check(rejection.Message.Contains("path=" + paths + " visibility=" + visibility),
            "Rejection did not identify observed site counts: " + rejection.Message);
    }

    private static void ExactTwoChanges()
    {
        var codes = new List<CodeInstruction>
        {
            new CodeInstruction(OpCodes.Ldstr, "04_System/OtherPanel"),
            new CodeInstruction(OpCodes.Pop),
            new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Callvirt, ActiveSelf),
            new CodeInstruction(OpCodes.Pop)
        };
        int pathIndex = codes.Count;
        codes.AddRange(Sites(1, 1));
        int visibilityIndex = codes.Count - 2;
        codes.Add(new CodeInstruction(OpCodes.Ldstr, NativeButton));
        codes.Add(new CodeInstruction(OpCodes.Pop));
        codes.Add(new CodeInstruction(OpCodes.Ldstr, OldButton + "/Child"));
        codes.Add(new CodeInstruction(OpCodes.Pop));
        codes.Add(new CodeInstruction(OpCodes.Ldstr, "04_System/03_Light/Child"));
        codes.Add(new CodeInstruction(OpCodes.Pop));
        codes.Add(new CodeInstruction(OpCodes.Ldarg_2));
        codes.Add(new CodeInstruction(OpCodes.Callvirt, ActiveSelf));
        codes.Add(new CodeInstruction(OpCodes.Ret));

        ILGenerator labels = new DynamicMethod("SyntheticLabels", typeof(void), Type.EmptyTypes).GetILGenerator();
        codes[pathIndex].labels.Add(labels.DefineLabel());
        codes[visibilityIndex].labels.Add(labels.DefineLabel());
        codes[0].blocks.Add(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock));
        codes[visibilityIndex].blocks.Add(new ExceptionBlock(ExceptionBlockType.EndExceptionBlock));
        var before = codes.Select(code => new InstructionSnapshot(code)).ToArray();
        List<CodeInstruction> after = Rewrite(Stream(codes));

        Check(after.Count == before.Length, "Instruction count changed");
        int changes = 0;
        for (int index = 0; index < before.Length; index++)
        {
            InstructionSnapshot original = before[index];
            CodeInstruction rewritten = after[index];
            Check(original.Labels.SequenceEqual(rewritten.labels), "Labels changed at " + index);
            Check(original.Blocks.SequenceEqual(rewritten.blocks), "Exception metadata changed at " + index);
            bool changed = original.Opcode != rewritten.opcode || !Equals(original.Operand, rewritten.operand);
            if (changed) changes++;
            if (index != pathIndex && index != visibilityIndex)
                Check(!changed, "Unrelated instruction changed at " + index);
        }
        Check(changes == 2, "Expected exactly two modified instructions; got " + changes);
        Check(after[pathIndex].opcode == OpCodes.Ldstr && Equals(after[pathIndex].operand, NativeButton),
            "Native Light button path was not substituted");
        Check(after[visibilityIndex].opcode == OpCodes.Call, "Visibility must be a static call");
        MethodInfo replacement = after[visibilityIndex].operand as MethodInfo;
        Check(replacement != null && replacement.DeclaringType == typeof(RadialLightFix) &&
            replacement.Name == "LightIsVisible" && replacement.IsStatic &&
            replacement.ReturnType == typeof(bool) &&
            replacement.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(new[] { typeof(GameObject) }),
            "Visibility replacement does not target the production helper");
    }

    private static void RewriteCases()
    {
        Run("rewrite", "exactly_two_changes_preserve_unrelated_activeSelf_and_metadata", ExactTwoChanges);
        for (int paths = 0; paths <= 2; paths++)
        {
            for (int visibility = 0; visibility <= 2; visibility++)
            {
                if (paths == 1 && visibility == 1) continue;
                int pathCount = paths;
                int visibilityCount = visibility;
                Run("rewrite", "reject_sites_" + paths + "_" + visibility,
                    () => Reject(Sites(pathCount, visibilityCount), pathCount, visibilityCount));
            }
        }
        Run("rewrite", "reject_dangling_panel_after_valid_sites", () =>
        {
            var codes = Sites(1, 1);
            codes.Add(new CodeInstruction(OpCodes.Ldstr, LightPanel));
            Reject(codes, 1, 1);
        });
        Run("rewrite", "reject_panel_without_getter", () =>
        {
            var codes = Sites(1, 0);
            codes.Add(new CodeInstruction(OpCodes.Ldstr, LightPanel));
            Reject(codes, 1, 0);
        });
        Run("rewrite", "reject_getter_before_panel_marker", () =>
        {
            var codes = Sites(1, 0);
            codes.Add(new CodeInstruction(OpCodes.Callvirt, ActiveSelf));
            codes.Add(new CodeInstruction(OpCodes.Ldstr, LightPanel));
            Reject(codes, 1, 0);
        });
        Run("rewrite", "reject_call_instead_of_callvirt", () =>
        {
            var codes = Sites(1, 1);
            codes[codes.Count - 2].opcode = OpCodes.Call;
            Reject(codes, 1, 0);
        });
        Run("rewrite", "reject_activeSelf_from_other_type", () =>
        {
            var codes = Sites(1, 1);
            codes[codes.Count - 2].operand = typeof(OtherActiveObject).GetProperty("activeSelf").GetGetMethod();
            Reject(codes, 1, 0);
        });
        Run("rewrite", "reject_other_GameObject_getter", () =>
        {
            var codes = Sites(1, 1);
            codes[codes.Count - 2].operand = typeof(GameObject).GetProperty("activeInHierarchy").GetGetMethod();
            Reject(codes, 1, 0);
        });
        Run("rewrite", "reject_non_MethodInfo_operand", () =>
        {
            var codes = Sites(1, 1);
            codes[codes.Count - 2].operand = "get_activeSelf";
            Reject(codes, 1, 0);
        });
        Run("rewrite", "reject_already_native_button_path", () =>
        {
            var codes = Sites(1, 1);
            codes[0].operand = NativeButton;
            Reject(codes, 0, 1);
        });
    }

    private static Func<GameObject, bool> EmittedVisibility()
    {
        var input = Sites(1, 1);
        input.RemoveAt(input.Count - 1);
        input.Add(new CodeInstruction(OpCodes.Ret));
        var method = new DynamicMethod("RewrittenVisibility", typeof(bool), new[] { typeof(GameObject) },
            typeof(RadialLightFix), true);
        ILGenerator il = method.GetILGenerator();
        foreach (CodeInstruction code in Rewrite(input))
        {
            if (code.operand == null) il.Emit(code.opcode);
            else if (code.operand is string) il.Emit(code.opcode, (string)code.operand);
            else if (code.operand is MethodInfo) il.Emit(code.opcode, (MethodInfo)code.operand);
            else throw new InvalidOperationException("Unsupported synthetic operand");
        }
        return (Func<GameObject, bool>)method.CreateDelegate(typeof(Func<GameObject, bool>));
    }

    private static GameObject Panel(bool hierarchy, float alpha, bool interactable, bool raycasts)
    {
        return new GameObject
        {
            activeSelf = true,
            activeInHierarchy = hierarchy,
            Group = new CanvasGroup { alpha = alpha, interactable = interactable, blocksRaycasts = raycasts }
        };
    }

    private static void VisibilityCases()
    {
        // Explicit truth-table expectations: hierarchy, positive alpha, interactable, raycasts.
        string[] states =
        {
            "0000", "0001", "0010", "0011", "0100", "0101", "0110", "0111",
            "1000", "1001", "1010", "1011", "1100", "1101", "1110", "1111"
        };
        bool[] expected =
        {
            false, false, false, false, false, false, false, false,
            false, false, false, false, false, false, false, true
        };
        for (int index = 0; index < states.Length; index++)
        {
            string state = states[index];
            bool answer = expected[index];
            Run("visibility", "CanvasGroup_matrix_" + state, () =>
            {
                GameObject panel = Panel(state[0] == '1', state[1] == '1' ? 1f : 0f,
                    state[2] == '1', state[3] == '1');
                Check(EmittedVisibility()(panel) == answer, "Wrong visibility for " + state);
            });
        }
        Run("visibility", "null_panel_is_hidden", () =>
            Check(!EmittedVisibility()(null), "Null panel was visible"));
        Run("visibility", "missing_CanvasGroup_is_hidden", () =>
            Check(!EmittedVisibility()(new GameObject { activeSelf = true, activeInHierarchy = true }),
                "Panel without CanvasGroup was visible"));
        Run("visibility", "negative_alpha_is_hidden", () =>
            Check(!EmittedVisibility()(Panel(true, -0.01f, true, true)), "Negative alpha was visible"));
        Run("visibility", "smallest_positive_alpha_is_visible", () =>
            Check(EmittedVisibility()(Panel(true, float.Epsilon, true, true)), "Positive alpha was hidden"));
        Run("visibility", "NaN_alpha_is_hidden", () =>
            Check(!EmittedVisibility()(Panel(true, float.NaN, true, true)), "NaN alpha was visible"));
    }

    private static void SetPatch(RadialLightFix plugin, Harmony patch)
    {
        FieldInfo field = typeof(RadialLightFix).GetField("patch", BindingFlags.Instance | BindingFlags.NonPublic);
        Check(field != null, "Production patch field is missing");
        field.SetValue(plugin, patch);
    }

    private static void SeedPatch(Harmony patch)
    {
        patch.Patch(ActiveSelf, new HarmonyMethod(typeof(BoundaryTests), "NoOpTranspiler"));
    }

    private static void NoOpTranspiler() { }

    private static void UnloadCases()
    {
        Run("unload", "OnDestroy_unpatches_only_its_owner", () =>
        {
            Harmony.ResetSpy();
            var own = new Harmony(Owner);
            var upstream = new Harmony("com.yourname.radialmenu");
            var neighbor = new Harmony(Owner + ".neighbor");
            SeedPatch(own);
            SeedPatch(upstream);
            SeedPatch(neighbor);
            var plugin = new RadialLightFix();
            SetPatch(plugin, own);
            InvokeProduction("OnDestroy", plugin);
            Check(Harmony.UnpatchRequests.SequenceEqual(new[] { Owner }), "Unexpected unpatch owner/call count");
            Check(Harmony.Registrations.Select(record => record.Owner).SequenceEqual(new[] { upstream.Id, neighbor.Id }),
                "Other owners on the same method were removed");
            Check(Harmony.Registrations.All(record => record.Original == ActiveSelf), "Other patch targets changed");
        });
        Run("unload", "OnDestroy_without_patch_has_no_unpatch_calls", () =>
        {
            Harmony.ResetSpy();
            var upstream = new Harmony("com.yourname.radialmenu");
            SeedPatch(upstream);
            InvokeProduction("OnDestroy", new RadialLightFix());
            Check(Harmony.UnpatchRequests.Count == 0, "Unpatch was called without an owned patch");
            Check(Harmony.Registrations.Count == 1 && Harmony.Registrations[0].Owner == upstream.Id,
                "An unrelated registration changed");
        });
    }

    public static int Main(string[] args)
    {
        if (args.Length != 1) throw new ArgumentException("Pass the test-results JSON path");
        RewriteCases();
        VisibilityCases();
        UnloadCases();
        int failures = Results.Count(result => result.status == "failed");
        var summary = new
        {
            schema_version = 1,
            scope = "synthetic-production-source",
            status = failures == 0 ? "passed" : "failed",
            total = Results.Count,
            passed = Results.Count - failures,
            failed = failures,
            skipped = 0,
            groups = Results.GroupBy(result => result.group).Select(group => new
            {
                name = group.Key, total = group.Count(),
                passed = group.Count(result => result.status == "passed"),
                failed = group.Count(result => result.status == "failed")
            }).ToArray(),
            production_assembly = typeof(RadialLightFix).Assembly.GetName().FullName,
            cases = Results
        };
        string json = JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(args[0], json + Environment.NewLine, new UTF8Encoding(false));
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            summary.status, summary.total, summary.passed, summary.failed, summary.skipped
        }));
        return failures == 0 ? 0 : 1;
    }
}

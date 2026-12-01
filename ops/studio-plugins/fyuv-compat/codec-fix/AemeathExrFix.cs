using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

[assembly: AssemblyVersion("1.0.0.0")]

namespace Kks.AemeathExr
{
    [BepInPlugin(Id, "KKS Aemeath EXR Fix", "1.0.0")]
    [BepInProcess("CharaStudio")]
    [BepInDependency(FyuvId)]
    public sealed class AemeathExrFix : BaseUnityPlugin
    {
        private const string Id = "local.kks.aemeath.exr2019";
        private const string FyuvId = "com.fox.fuckyouruvs";
        private const string CandidateName = "Aemeath, Version=1.0.9740.40837, Culture=neutral, PublicKeyToken=null";
        private const string CandidateMvid = "62fa1bfa-84a4-4f28-a9d8-109a6440def1";
        private const string CandidateSha256 = "ba3bdc0f1bd9e1170d598b0874973b0cc9244275a6754eda51caf8debbf8b44a";
        private Harmony hooks;

        private void Awake()
        {
            if (!string.Equals(Path.GetFileNameWithoutExtension(Paths.ExecutablePath), "CharaStudio",
                    StringComparison.OrdinalIgnoreCase) || Application.unityVersion != "2019.4.9f1")
            {
                Logger.LogInfo("EXR patch inactive: requires CharaStudio / Unity 2019.4.9f1.");
                return;
            }

            try
            {
                // The runtime binding is authoritative even when FYUV requests an older assembly version.
                var fyuv = Chainloader.PluginInfos[FyuvId].Instance.GetType().Assembly;
                var editor = fyuv.GetType("Fuck_Your_UVs.UI.UVEditorWindow", true);
                var tabs = editor.GetField("_editorTabs", BindingFlags.Instance | BindingFlags.NonPublic |
                    BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (tabs == null || tabs.FieldType.FullName != "Aemeath.Tabs")
                    throw new MissingFieldException(editor.FullName, "_editorTabs (Aemeath.Tabs)");
                var candidate = tabs.FieldType.Assembly;
                if (!MatchesCandidate(candidate))
                {
                    Logger.LogWarning("EXR patch inactive: FYUV's bound Aemeath does not match the measured candidate.");
                    return;
                }

                var element = candidate.GetType("TexFac.Buffered.TextureElement", true);
                var format = candidate.GetType("TexFac.ImageType", true);
                var save = element.GetMethod("Save", BindingFlags.Public | BindingFlags.Instance |
                    BindingFlags.DeclaredOnly, null, new[] { typeof(string), format }, null);
                if (save == null || save.ReturnType != element)
                    throw new MissingMethodException(element.FullName, "Save(string, ImageType)");

                hooks = new Harmony(Id);
                hooks.Patch(save, transpiler: new HarmonyMethod(typeof(AemeathExrFix), nameof(ReplaceExrCall)));
                Logger.LogInfo("EXR patch active: TextureElement.Save / " + CandidateSha256);
            }
            catch (Exception e)
            {
                if (hooks != null) hooks.UnpatchSelf();
                hooks = null;
                Logger.LogError("EXR patch inactive: " + e);
            }
        }

        internal static bool MatchesCandidate(Assembly assembly)
        {
            if (assembly.FullName != CandidateName || assembly.ManifestModule.ModuleVersionId != new Guid(CandidateMvid)
                || string.IsNullOrEmpty(assembly.Location))
                return false;
            using (var file = File.OpenRead(assembly.Location))
            using (var sha = SHA256.Create())
                return string.Equals(BitConverter.ToString(sha.ComputeHash(file)).Replace("-", ""),
                    CandidateSha256, StringComparison.OrdinalIgnoreCase);
        }

        internal static IEnumerable<CodeInstruction> ReplaceExrCall(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var original = typeof(ImageConversion).GetMethod(nameof(ImageConversion.EncodeToEXR), new[] { typeof(Texture2D) });
            var calls = code.FindAll(i => i.opcode == OpCodes.Call && Equals(i.operand, original));
            if (calls.Count != 1)
                throw new InvalidOperationException("Expected one EncodeToEXR(Texture2D) call, found " + calls.Count);
            // Keep the branch labels, exception blocks, return value and file write of the original Save.
            calls[0].operand = typeof(ExrEncoder).GetMethod(nameof(ExrEncoder.EncodeOwnedRgba32));
            return code;
        }

        private void OnDestroy()
        {
            if (hooks != null) hooks.UnpatchSelf();
        }
    }

    public static class ExrEncoder
    {
        private static readonly float[] SrgbToLinear = BuildSrgbTable();

        private static float[] BuildSrgbTable()
        {
            var table = new float[256];
            for (int i = 0; i < table.Length; i++)
            {
                double s = i / 255.0;
                table[i] = (float)(s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4));
            }
            return table;
        }

        internal static Color ToLinear(Color32 p)
        {
            return new Color(SrgbToLinear[p.r], SrgbToLinear[p.g], SrgbToLinear[p.b], p.a / 255f);
        }

        public static byte[] EncodeOwnedRgba32(Texture2D source)
        {
            // In this exact Save body the argument is a fresh ToTexture2D(null), owned only by this call.
            Texture2D hdr = null;
            try
            {
                if (!source || source.format != TextureFormat.RGBA32 || source.mipmapCount != 1)
                    throw new InvalidOperationException("Expected Aemeath's single-level RGBA32 staging texture.");
                hdr = new Texture2D(source.width, source.height, TextureFormat.RGBAFloat, false, true);
                var input = source.GetRawTextureData<Color32>();
                var output = hdr.GetRawTextureData<Color>();
                if (input.Length != output.Length)
                    throw new InvalidDataException("RGBA32 and RGBAFloat pixel counts differ.");
                for (int i = 0; i < input.Length; i++)
                    output[i] = ToLinear(input[i]);

                hdr.Apply(false, false);
                var bytes = ImageConversion.EncodeToEXR(hdr, Texture2D.EXRFlags.None);
                if (bytes == null || bytes.Length <= 8)
                    throw new InvalidDataException("Unity returned no EXR payload for the RGBAFloat texture.");
                return bytes;
            }
            finally
            {
                if (hdr) UnityEngine.Object.Destroy(hdr);
                if (source) UnityEngine.Object.Destroy(source);
            }
        }
    }
}

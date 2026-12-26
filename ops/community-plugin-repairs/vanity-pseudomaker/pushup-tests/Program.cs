using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Freelancer604.Wardrobe;
using KK_Plugins;

namespace UnityEngine
{
    public class Object
    {
        public static bool operator ==(Object a, Object b) => ReferenceEquals(a, b);
        public static bool operator !=(Object a, Object b) => !(a == b);
        public override bool Equals(object o) => ReferenceEquals(this, o);
        public override int GetHashCode() => base.GetHashCode();
    }
    public class Component : Object
    {
        public object Attached;
        public Component GetComponent(Type type) => type.IsInstanceOfType(Attached) ? (Component)Attached : null;
    }
    public class MonoBehaviour : Component { }
}
public class ChaControl : UnityEngine.MonoBehaviour { }
namespace BepInEx
{
    public class BaseUnityPlugin : UnityEngine.MonoBehaviour { }
    public class BepInPlugin
    {
        public Version Version { get; set; }
    }
    public class PluginInfo
    {
        public BaseUnityPlugin Instance { get; set; }
        public BepInPlugin Metadata { get; set; }
    }
}
namespace BepInEx.Bootstrap
{
    public static class Chainloader
    {
        public static Dictionary<string, BepInEx.PluginInfo> PluginInfos { get; } = new();
    }
}
namespace KK_Plugins
{
    public class Pushup : BepInEx.BaseUnityPlugin
    {
        public class BodyData
        {
            public float Size { get; set; }
            public float VerticalPosition { get; set; }
            public float HorizontalAngle { get; set; }
            public float HorizontalPosition { get; set; }
            public float VerticalAngle { get; set; }
            public float Depth { get; set; }
            public float Roundness { get; set; }
            public float AreolaDepth { get; set; }
            public float NippleWidth { get; set; }
            public float NippleDepth { get; set; }
            public float Softness { get; set; }
            public float Weight { get; set; }
        }
        public class ClothData : BodyData
        {
            public ClothData(BodyData source) { }
            public float Firmness { get; set; }
            public float Lift { get; set; }
            public float PushTogether { get; set; }
            public float Squeeze { get; set; }
            public float CenterNipples { get; set; }
            public bool EnablePushup { get; set; }
            public bool FlattenNipples { get; set; }
            public bool UseAdvanced { get; set; }
        }
        public class PushupController : UnityEngine.Component
        {
            public BodyData BaseData = new();
            private Dictionary<int, ClothData> BraDataDictionary = new();
            private Dictionary<int, ClothData> TopDataDictionary = new();
            public ClothData CurrentBraData { get; set; } = new(null);
            public ClothData CurrentTopData { get; set; } = new(null);
            public int CurrentCoordinateIndex => 0;
            public ClothData GetBraData(int index) => CurrentBraData;
            public ClothData GetTopData(int index) => CurrentTopData;
            public int Calls;
            public bool LoadingArgument, CoroutineArgument;
            public float ValueAtRecalculate;
            public void RecalculateBody(bool loading = true, bool coroutine = false)
            {
                Calls++;
                LoadingArgument = loading;
                CoroutineArgument = coroutine;
                ValueAtRecalculate = BaseData.AreolaDepth;
            }
        }
    }
}
namespace Freelancer604.Wardrobe
{
    public static class KoiPushupCompatibility
    {
        private static readonly string[] BodyNames = { "Size", "VerticalPosition", "HorizontalAngle", "HorizontalPosition", "VerticalAngle", "Depth", "Roundness", "AreolaDepth", "NippleWidth", "NippleDepth", "Softness", "Weight" };
        private static readonly string[] ClothNames = { "Firmness", "Lift", "PushTogether", "Squeeze", "CenterNipples", "EnablePushup", "FlattenNipples", "UseAdvanced" };
        // Populated and used by the extracted bridge CIL.
#pragma warning disable CS0169
        private static bool recalcWarningShown;
#pragma warning restore CS0169
        private static bool Supported(out BepInEx.PluginInfo plugin) => throw new Exception("not extracted");
        private static Type ControllerType(ChaControl character) => throw new Exception("not extracted");
        private static object Controller(ChaControl character) => throw new Exception("not extracted");
        private static object Member(object value, string name) => throw new Exception("not extracted");
        private static void SetMember(object value, string name, object next) => throw new Exception("not extracted");
        public static bool TryReadBodyShape(ChaControl character, int index, out float value) => throw new Exception("not extracted");
        public static bool TryWriteBodyShape(ChaControl character, int index, float value) => throw new Exception("not extracted");
        public static void Recalculate(ChaControl character) => throw new Exception("not extracted");
    }
}
public static class ProbeEnv
{
    public static string Hash = "5ef927a965f5088f357c4003153fee94f4f3c1b103e11270a6a235332a0b3bb5";
    public static int HashReads;
    public static bool HashError;
    public static string ReadHash() { HashReads++; if (HashError) throw new IOException("synthetic unreadable assembly"); return Hash; }
}
public static class Program
{
    public static int Main(string[] args)
    {
        var checks = new List<object>();
        void Check(bool pass, string name) { checks.Add(new { name, passed = pass }); if (!pass) throw new Exception(name); }
        string mode = args[0], scenario = args[1];
        bool current = scenario == "current", legacy = scenario == "legacy";
        bool legacyVariant = scenario is "legacy-revision" or "legacy-four-part";
        bool wanted = legacy || legacyVariant || (mode == "candidate" && current);
        var controller = new Pushup.PushupController();
        var character = new ChaControl { Attached = controller };
        var metadata = new BepInEx.BepInPlugin { Version = new Version(legacy ? "1.4.0" : scenario == "legacy-revision" ? "1.4.0.1" : scenario == "legacy-four-part" ? "1.4.0.0" : scenario == "future" ? "1.5.3" : scenario == "metadata-revision" ? "1.5.2.1" : "1.5.2") };
        var plugin = new BepInEx.PluginInfo { Instance = new Pushup(), Metadata = metadata };
        BepInEx.Bootstrap.Chainloader.PluginInfos[scenario == "wrong-guid" ? "other.plugin" : "com.deathweasel.bepinex.pushup"] = plugin;
        if (scenario == "unknown-hash") ProbeEnv.Hash = new string('0', 64);
        if (scenario == "hash-error") ProbeEnv.HashError = true;
        if (scenario == "null-plugin") plugin.Instance = null;
        if (scenario == "null-metadata") plugin.Metadata = null;
        if (scenario == "null-version") metadata.Version = null;
        if (scenario == "missing-component") character.Attached = null;
        var names = new[] { "Size", "VerticalPosition", "HorizontalAngle", "HorizontalPosition", "VerticalAngle", "Depth", "Roundness", "AreolaDepth", "NippleWidth", "NippleDepth" };
        Check(KoiPushupCompatibility.TryReadBodyShape(character, 11, out _) == wanted, "original rejects 1.5.2; candidate accepts only reviewed identity and interface; legacy preserved");
        for (int index = 4; index <= 13; index++)
        {
            float expected = (index + 1) / 32f;
            int calls = controller.Calls;
            Check(KoiPushupCompatibility.TryWriteBodyShape(character, index, expected) == wanted, "write result at index " + index);
            float stored = (float)typeof(Pushup.BodyData).GetProperty(names[index - 4]).GetValue(controller.BaseData);
            Check(stored == (wanted ? expected : 0f), "writes only mapped BaseData property at index " + index);
            Check(controller.Calls == calls + (wanted ? 1 : 0), "exactly one recalculate on accepted write; zero on refusal " + index);
            Check(KoiPushupCompatibility.TryReadBodyShape(character, index, out float read) == wanted && read == (wanted ? expected : 0f), "base round trip " + index);
        }
        if (wanted)
        {
            Check(controller.LoadingArgument && !controller.CoroutineArgument, "original RecalculateBody(true,false) arguments");
            Check(controller.ValueAtRecalculate == 12 / 32f, "write occurs before recalculate");
        }
        int beforeInvalid = controller.Calls;
        foreach (int index in new[] { -1, 3, 14, 99 })
            Check(!KoiPushupCompatibility.TryWriteBodyShape(character, index, 9f) && !KoiPushupCompatibility.TryReadBodyShape(character, index, out _), "unsupported index refused " + index);
        Check(!KoiPushupCompatibility.TryWriteBodyShape(null, 11, 9f), "absent character refused");
        Check(controller.Calls == beforeInvalid, "invalid calls do not recalculate");
        Check(controller.CurrentBraData.AreolaDepth == 0f && controller.CurrentTopData.AreolaDepth == 0f, "base edits do not overwrite advanced clothing");
        if (mode == "candidate" && current) Check(ProbeEnv.HashReads == 1, "reviewed hash cached per loaded assembly");
        if (mode == "candidate" && scenario is "unknown-hash" or "hash-error") Check(ProbeEnv.HashReads == 1, "rejected identity cached and cannot leak IO exception");
        if (legacy || legacyVariant || mode == "control") Check(ProbeEnv.HashReads == 0, "original and all three legacy versions do not invoke new identity check");
        var identity = typeof(Program).Assembly.GetType("Codex.VanityCompatibility.PushupIdentity");
        if (identity != null)
        {
            var actualHash = (string)identity.GetMethod("ReadHash", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { typeof(Program).Assembly });
            Check(actualHash == Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(Program).Assembly.Location))).ToLowerInvariant(), "actual unmodified hash function hashes supplied assembly bytes");
        }
        var report = new { mode, scenario, passed = true, checks = checks.Count, hashReads = ProbeEnv.HashReads, results = checks, scope = "Extracted bridge and candidate guard CIL; synthetic Unity/BepInEx/Pushup interface and identity-hash boundary. No live Unity, clothing geometry or saved-content test." };
        File.WriteAllText(args[2], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(new { mode, scenario, checks = checks.Count, passed = true }));
        return 0;
    }
}

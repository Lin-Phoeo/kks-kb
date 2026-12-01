using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;

// Compile-time API shapes and an owner-scoped call spy, not a patching engine.
namespace BepInEx
{
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class BepInPlugin : Attribute
    {
        public BepInPlugin(string guid, string name, string version) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class BepInDependency : Attribute
    {
        public enum DependencyFlags { HardDependency = 1 }
        public BepInDependency(string guid, DependencyFlags flags) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class BepInIncompatibility : Attribute
    {
        public BepInIncompatibility(string guid) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class BepInProcess : Attribute
    {
        public BepInProcess(string name) { }
    }

    public class BaseUnityPlugin
    {
        public Logging.ManualLogSource Logger { get; } = new Logging.ManualLogSource();
    }

    public sealed class PluginInfo
    {
        public string Location { get; set; }
        public object Instance { get; set; }
    }
}

namespace BepInEx.Logging
{
    public sealed class ManualLogSource
    {
        public void LogInfo(object value) { }
    }
}

namespace BepInEx.Bootstrap
{
    public static class Chainloader
    {
        public static readonly Dictionary<string, BepInEx.PluginInfo> PluginInfos =
            new Dictionary<string, BepInEx.PluginInfo>();
    }
}

namespace UnityEngine
{
    public sealed class GameObject
    {
        public bool activeSelf { get; set; }
        public bool activeInHierarchy { get; set; }
        public CanvasGroup Group { get; set; }

        public T GetComponent<T>() where T : class
        {
            return Group as T;
        }
    }

    public sealed class CanvasGroup
    {
        public float alpha { get; set; }
        public bool interactable { get; set; }
        public bool blocksRaycasts { get; set; }
    }
}

namespace HarmonyLib
{
    public enum ExceptionBlockType { BeginExceptionBlock, EndExceptionBlock }

    public struct ExceptionBlock
    {
        public ExceptionBlockType blockType;
        public Type catchType;

        public ExceptionBlock(ExceptionBlockType blockType, Type catchType = null)
        {
            this.blockType = blockType;
            this.catchType = catchType;
        }
    }

    public sealed class CodeInstruction
    {
        public OpCode opcode;
        public object operand;
        public List<Label> labels = new List<Label>();
        public List<ExceptionBlock> blocks = new List<ExceptionBlock>();

        public CodeInstruction(OpCode opcode, object operand = null)
        {
            this.opcode = opcode;
            this.operand = operand;
        }
    }

    public static class AccessTools
    {
        public static MethodInfo Method(Type type, string name)
        {
            return type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Static | BindingFlags.Instance);
        }
    }

    public sealed class HarmonyMethod
    {
        public readonly MethodInfo method;

        public HarmonyMethod(Type type, string name)
        {
            method = AccessTools.Method(type, name);
        }
    }

    public sealed class PatchRegistration
    {
        public string Owner;
        public MethodInfo Original;
    }

    public sealed class Harmony
    {
        public static readonly List<string> UnpatchRequests = new List<string>();
        public static readonly List<PatchRegistration> Registrations = new List<PatchRegistration>();
        public string Id { get; private set; }

        public Harmony(string id) { Id = id; }

        public void Patch(MethodInfo original, HarmonyMethod transpiler)
        {
            Registrations.Add(new PatchRegistration { Owner = Id, Original = original });
        }

        public void UnpatchSelf()
        {
            UnpatchRequests.Add(Id);
            Registrations.RemoveAll(registration => registration.Owner == Id);
        }

        public static void ResetSpy()
        {
            UnpatchRequests.Clear();
            Registrations.Clear();
        }
    }
}

// Self-authored dependency substitutes. Production bodies are injected from the supplied DLL.
using UnityEngine;

namespace UnityEngine
{
    public class Object
    {
        public bool Destroyed;
        public static int EqualityCalls;
        public static bool operator ==(Object a, Object b)
        {
            EqualityCalls++;
            bool aNull = ReferenceEquals(a, null), bNull = ReferenceEquals(b, null);
            if (aNull && bNull) return true;
            if (aNull) return b.Destroyed;
            if (bNull) return a.Destroyed;
            return ReferenceEquals(a, b);
        }
        public static bool operator !=(Object a, Object b) => !(a == b);
        public override bool Equals(object obj) => ReferenceEquals(this, obj);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }
    public class Transform : Object { }
    public struct Vector3 { public float x, y, z; public Vector3(float x, float y = 0, float z = 0) { this.x = x; this.y = y; this.z = z; } }
    public class MonoBehaviour : Object
    {
        public int ApplyCalls, InitCalls, NativeUpdates;
        public Transform ParticleParent = new();
        public Vector3 Position, TransformPosition;
        public bool ThrowApply;
        public void ApplyBoundary()
        {
            ApplyCalls++;
            if (ThrowApply) throw new InvalidOperationException("sentinel apply failure");
            if (ParticleParent == null) throw new InvalidOperationException("destroyed particle parent");
        }
    }
}
public class DynamicBoneCollider : MonoBehaviour { }
public class DynamicBone : MonoBehaviour
{
    public Transform m_Root = new();
    public float m_Weight = 1;
    public Vector3 m_Force, m_Gravity;
    public class Particle { }
    public List<Particle> m_Particles = new() { new() };
    public List<DynamicBoneCollider> m_Colliders = new();
    public void ApplyParticlesToTransforms() => ApplyBoundary();
    public void UpdateDynamicBones(float t) => throw new InvalidOperationException("native CIL not extracted");
}
public class DynamicBone_Ver01 : MonoBehaviour
{
    public Transform m_Root = new();
    public float m_Weight = 1;
    public Vector3 m_Force, m_Gravity;
    public class Particle { }
    public List<Particle> m_Particles = new() { new() };
    public List<DynamicBoneCollider> m_Colliders = new();
    public void ApplyParticlesToTransforms() => ApplyBoundary();
    public void UpdateDynamicBones(float t) => throw new InvalidOperationException("native CIL not extracted");
}
public class DynamicBone_Ver02 : MonoBehaviour
{
    public Transform Root = new();
    public float Weight = 1;
    public Vector3 Force, Gravity;
    public class Particle { }
    public List<Particle> Particles = new() { new() };
    public List<DynamicBoneCollider> Colliders = new();
    public void InitTransforms() => InitCalls++;
    public void ApplyParticlesToTransforms() => ApplyBoundary();
    public void UpdateDynamicBones(float t) => throw new InvalidOperationException("native CIL not extracted");
}
namespace BepInEx.Configuration
{
    public class ConfigEntry<T> { public T Value { get; set; } }
}
namespace Performancer
{
    public static class Performancer
    {
        public static BepInEx.Configuration.ConfigEntry<bool> OptimiseGuideObjectLate { get; } = new() { Value = true };
        public static BepInEx.Configuration.ConfigEntry<bool> OptimiseDynamicBones { get; } = new() { Value = true };
        public static Dictionary<DynamicBoneCollider, Dictionary<string, object>> dicColliderVals = new();
    }
    public static class Extensions
    {
        public static int Reads;
        public static bool NullPosition;
        public static Vector3[] GetDBPos(MonoBehaviour instance, bool posOnly = false)
        {
            Reads++;
            if (NullPosition) return null;
            return new[] { instance.Position, instance.TransformPosition };
        }
        public static bool IsSame(Vector3 a, Vector3 b, float tolerance = 0.000001f) => Math.Abs(a.x - b.x) < tolerance && Math.Abs(a.y - b.y) < tolerance && Math.Abs(a.z - b.z) < tolerance;
    }
    public class HookPatch
    {
        public static class ConditionalHooks
        {
            public static bool Video, DBDE, KKPE;
            public static bool IsVideoExportRecording() => Video;
            public static bool IsThisDBDE(MonoBehaviour instance) => DBDE;
            public static bool IsThisKKPE(MonoBehaviour instance) => KKPE;
        }
        public static class Hooks
        {
            public static Dictionary<MonoBehaviour, Dictionary<string, object>> dicDynBoneVals = new();
            public static Dictionary<MonoBehaviour, int> dicDynBonesToUpdate = new();
            public static bool DynamicBonesBeforeLateUpdate(MonoBehaviour instance) => throw new InvalidOperationException("prefix CIL not extracted");
            public static void DynamicBonesAfterUpdate(MonoBehaviour instance) => throw new InvalidOperationException("postfix CIL not extracted");
            public class Closure
            {
                public static Closure Instance = new();
                public static Func<DynamicBoneCollider, bool> Fn0, Fn1, Fn2;
                public bool Predicate0(DynamicBoneCollider collider) => throw new InvalidOperationException("predicate CIL not extracted");
                public bool Predicate1(DynamicBoneCollider collider) => throw new InvalidOperationException("predicate CIL not extracted");
                public bool Predicate2(DynamicBoneCollider collider) => throw new InvalidOperationException("predicate CIL not extracted");
            }
        }
    }
}
public static class FixtureRuntime
{
    public static void NativeReached(MonoBehaviour bone) => bone.NativeUpdates++;
    // Keep framework references in the template for the existing Cecil clone mapper.
    public static bool FrameworkAnchor(IEnumerable<DynamicBoneCollider> list) => list.Any(x => x.Destroyed);
}

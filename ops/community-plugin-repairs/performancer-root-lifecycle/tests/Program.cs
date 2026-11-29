using System.Text.Json;
using UnityEngine;
using Hooks = Performancer.HookPatch.Hooks;
using Conditional = Performancer.HookPatch.ConditionalHooks;
using Settings = Performancer.Performancer;
using Extensions = Performancer.Extensions;

internal static class Program
{
    static readonly List<object> Results = new();
    static int Failures;
    static void Assert(bool condition, string why) { if (!condition) throw new InvalidOperationException(why); }
    static void Check(string name, Action action, bool regression = false)
    {
        Reset();
        try { action(); Results.Add(new { name, passed = true, regression, error = (string)null }); }
        catch (Exception ex) { Failures++; Results.Add(new { name, passed = false, regression, error = ex.GetType().Name + ": " + ex.Message }); }
    }
    static void Reset()
    {
        Hooks.dicDynBoneVals.Clear(); Hooks.dicDynBonesToUpdate.Clear(); Settings.dicColliderVals.Clear();
        Settings.OptimiseDynamicBones.Value = true; Settings.OptimiseGuideObjectLate.Value = true;
        Conditional.Video = Conditional.DBDE = Conditional.KKPE = false;
        Extensions.Reads = 0; Extensions.NullPosition = false; UnityEngine.Object.EqualityCalls = 0;
    }
    static MonoBehaviour Create(int v) => v switch { 0 => new DynamicBone(), 1 => new DynamicBone_Ver01(), _ => new DynamicBone_Ver02() };
    static void Root(MonoBehaviour b, Transform value) { switch (b) { case DynamicBone x: x.m_Root = value; break; case DynamicBone_Ver01 x: x.m_Root = value; break; case DynamicBone_Ver02 x: x.Root = value; break; } }
    static void Weight(MonoBehaviour b, float value) { switch (b) { case DynamicBone x: x.m_Weight = value; break; case DynamicBone_Ver01 x: x.m_Weight = value; break; case DynamicBone_Ver02 x: x.Weight = value; break; } }
    static void Force(MonoBehaviour b, Vector3 value) { switch (b) { case DynamicBone x: x.m_Force = value; break; case DynamicBone_Ver01 x: x.m_Force = value; break; case DynamicBone_Ver02 x: x.Force = value; break; } }
    static void Empty(MonoBehaviour b) { switch (b) { case DynamicBone x: x.m_Particles.Clear(); break; case DynamicBone_Ver01 x: x.m_Particles.Clear(); break; case DynamicBone_Ver02 x: x.Particles.Clear(); break; } }
    static List<DynamicBoneCollider> Colliders(MonoBehaviour b) => b switch { DynamicBone x => x.m_Colliders, DynamicBone_Ver01 x => x.m_Colliders, DynamicBone_Ver02 x => x.Colliders, _ => throw new ArgumentException() };
    static void Native(MonoBehaviour b) { switch (b) { case DynamicBone x: x.UpdateDynamicBones(.016f); break; case DynamicBone_Ver01 x: x.UpdateDynamicBones(.016f); break; case DynamicBone_Ver02 x: x.UpdateDynamicBones(.016f); break; } }
    static Dictionary<string, object> Cache(MonoBehaviour b, int updates = 0)
    {
        var result = new Dictionary<string, object> { ["pos"] = b.Position, ["tfPos"] = b.TransformPosition, ["force"] = new Vector3(), ["gravity"] = new Vector3(), ["weight"] = 1f };
        Hooks.dicDynBoneVals[b] = result; Hooks.dicDynBonesToUpdate[b] = updates; return result;
    }
    static void Idle(MonoBehaviour b, int variant)
    {
        Assert(!Hooks.DynamicBonesBeforeLateUpdate(b), "idle optimisation must skip native");
        Assert(b.ApplyCalls == 1 && b.InitCalls == (variant == 2 ? 1 : 0), "original apply/init path");
    }
    static int Main(string[] args)
    {
        for (int variant = 0; variant < 3; variant++)
        {
            int v = variant; string tag = new[] { "DynamicBone", "Ver01", "Ver02" }[v];
            foreach (bool fake in new[] { false, true })
            {
                string kind = fake ? "unity-fake-null" : "true-null";
                Transform Invalid() => fake ? new Transform { Destroyed = true } : null;
                Check(tag + "/" + kind + "/prefix-warm-destroyed-parent", () => {
                    var b = Create(v); Root(b, Invalid()); b.ParticleParent.Destroyed = true; var cache = Cache(b); var snapshot = cache.ToArray();
                    Assert(Hooks.DynamicBonesBeforeLateUpdate(b), "must return native control");
                    Assert(b.ApplyCalls == 0 && b.InitCalls == 0 && Extensions.Reads == 0 && cache.SequenceEqual(snapshot) && Hooks.dicDynBonesToUpdate[b] == 0, "must bypass all optimised/cache work");
                    Native(b); Assert(b.NativeUpdates == 0, "native root guard must stop simulation");
                }, true);
                Check(tag + "/" + kind + "/prefix-before-start-no-cache", () => {
                    var b = Create(v); Root(b, Invalid());
                    Assert(Hooks.DynamicBonesBeforeLateUpdate(b) && Hooks.dicDynBoneVals.Count == 0 && Extensions.Reads == 0, "invalid root before Start must not access cache");
                }, true);
                Check(tag + "/" + kind + "/postfix-preserves-cache", () => {
                    var b = Create(v); Root(b, Invalid()); var cache = Cache(b, 5); var snapshot = cache.ToArray();
                    Hooks.DynamicBonesAfterUpdate(b);
                    Assert(Hooks.dicDynBonesToUpdate[b] == 5 && cache.SequenceEqual(snapshot) && Extensions.Reads == 0, "invalid postfix must leave cache/countdown untouched");
                }, true);
                Check(tag + "/" + kind + "/postfix-before-start", () => {
                    var b = Create(v); Root(b, Invalid()); Hooks.dicDynBonesToUpdate[b] = 5;
                    Hooks.DynamicBonesAfterUpdate(b);
                    Assert(Extensions.Reads == 0 && Hooks.dicDynBoneVals.Count == 0 && Hooks.dicDynBonesToUpdate[b] == 5, "cold invalid postfix");
                }, true);
                Check(tag + "/" + kind + "/native-root-gate", () => {
                    var root = Invalid(); var b = Create(v); Root(b, root);
                    Assert(ReferenceEquals(root, null) == !fake, "fake null must retain CLR reference");
                    Native(b); Assert(b.NativeUpdates == 0, "actual native guard slice");
                });
                Check(tag + "/" + kind + "/restore-root-resumes-optimisation", () => {
                    var b = Create(v); Root(b, Invalid());
                    Assert(Hooks.DynamicBonesBeforeLateUpdate(b), "late-start fallback");
                    Hooks.DynamicBonesAfterUpdate(b); Root(b, new Transform()); Cache(b); Idle(b, v);
                }, true);
            }
            Check(tag + "/valid-idle", () => { var b = Create(v); Cache(b); Idle(b, v); });
            Check(tag + "/valid-native", () => { var b = Create(v); Native(b); Assert(b.NativeUpdates == 1, "valid native body reached"); });
            Check(tag + "/valid-countdown", () => { var b = Create(v); Cache(b, 5); Assert(Hooks.DynamicBonesBeforeLateUpdate(b) && b.ApplyCalls == 0, "countdown native"); Native(b); Hooks.DynamicBonesAfterUpdate(b); Assert(Hooks.dicDynBonesToUpdate[b] == 4 && b.NativeUpdates == 1, "countdown decremented"); });
            Check(tag + "/postfix-motion-refresh", () => { var b = Create(v); Cache(b, 3); b.Position = new Vector3(4); Hooks.DynamicBonesAfterUpdate(b); Assert(Hooks.dicDynBonesToUpdate[b] == 9, "movement refresh"); });
            Check(tag + "/zero-weight", () => { var b = Create(v); Cache(b); Weight(b, 0); Assert(Hooks.DynamicBonesBeforeLateUpdate(b) && b.ApplyCalls == 0, "zero weight branch"); });
            Check(tag + "/empty-particles", () => { var b = Create(v); Cache(b); Empty(b); Assert(!Hooks.DynamicBonesBeforeLateUpdate(b) && b.ApplyCalls == 0 && b.InitCalls == 0, "empty particle branch"); });
            Check(tag + "/DBDE", () => { var b = Create(v); Cache(b); Conditional.DBDE = true; Assert(Hooks.DynamicBonesBeforeLateUpdate(b) && Hooks.dicDynBonesToUpdate[b] == 9, "DBDE refresh"); });
            Check(tag + "/KKPE", () => { var b = Create(v); Cache(b); Conditional.KKPE = true; Assert(Hooks.DynamicBonesBeforeLateUpdate(b) && Hooks.dicDynBonesToUpdate[b] == 9, "KKPE refresh"); });
            Check(tag + "/collider-moved", () => { var b = Create(v); Cache(b); var c = new DynamicBoneCollider(); Colliders(b).Add(c); Settings.dicColliderVals[c] = new() { ["moved"] = true }; Assert(Hooks.DynamicBonesBeforeLateUpdate(b) && Hooks.dicDynBonesToUpdate[b] == 9, "actual predicate refresh"); });
            Check(tag + "/collider-still", () => { var b = Create(v); Cache(b); var c = new DynamicBoneCollider(); Colliders(b).Add(c); Settings.dicColliderVals[c] = new() { ["moved"] = false }; Idle(b, v); });
            Check(tag + "/force-changed", () => { var b = Create(v); Cache(b); Force(b, new Vector3(7)); Assert(Hooks.DynamicBonesBeforeLateUpdate(b) && Hooks.dicDynBonesToUpdate[b] == 9, "force refresh"); });
            Check(tag + "/transform-changed", () => { var b = Create(v); Cache(b); b.TransformPosition = new Vector3(7); Assert(Hooks.DynamicBonesBeforeLateUpdate(b) && Hooks.dicDynBonesToUpdate[b] == 9, "transform refresh"); });
            Check(tag + "/null-position", () => { var b = Create(v); Cache(b); Extensions.NullPosition = true; Idle(b, v); });
            foreach (string bypass in new[] { "dynamic-off", "guide-off", "video-export" })
            Check(tag + "/" + bypass, () => {
                var b = Create(v);
                if (bypass == "dynamic-off") Settings.OptimiseDynamicBones.Value = false;
                if (bypass == "guide-off") Settings.OptimiseGuideObjectLate.Value = false;
                if (bypass == "video-export") Conditional.Video = true;
                Assert(Hooks.DynamicBonesBeforeLateUpdate(b), "bypass true"); Hooks.DynamicBonesAfterUpdate(b); Assert(Extensions.Reads == 0 && b.ApplyCalls == 0, "original bypass preserved");
            });
            Check(tag + "/valid-missing-cache-still-throws", () => {
                var b = Create(v); bool threw = false; try { Hooks.DynamicBonesBeforeLateUpdate(b); } catch (KeyNotFoundException) { threw = true; }
                Assert(threw, "do not hide unrelated cache errors");
            });
            Check(tag + "/valid-apply-error-not-swallowed", () => {
                var b = Create(v); Cache(b); b.ThrowApply = true; bool threw = false;
                try { Hooks.DynamicBonesBeforeLateUpdate(b); } catch (InvalidOperationException e) when (e.Message == "sentinel apply failure") { threw = true; }
                Assert(threw, "do not swallow apply errors");
            });
            Check(tag + "/invalid-gate-constant-work", () => {
                var b = Create(v); Root(b, new Transform { Destroyed = true }); Cache(b);
                for (int i = 0; i < 1000; i++) { Assert(Hooks.DynamicBonesBeforeLateUpdate(b), "invalid root fallback"); Hooks.DynamicBonesAfterUpdate(b); }
                Assert(UnityEngine.Object.EqualityCalls == 2000 && Extensions.Reads == 0 && b.ApplyCalls == 0, "one root comparison per hook invocation");
            }, true);
            Check(tag + "/valid-destroy-restore-cycle", () => {
                var b = Create(v); Cache(b); Idle(b, v); b.ApplyCalls = 0; b.InitCalls = 0;
                Root(b, new Transform { Destroyed = true }); Assert(Hooks.DynamicBonesBeforeLateUpdate(b), "destroyed frame fallback"); Hooks.DynamicBonesAfterUpdate(b);
                Assert(b.ApplyCalls == 0, "no stale application"); Root(b, new Transform()); Idle(b, v);
            }, true);
        }
        Check("unrelated/normal-path", () => { var b = new MonoBehaviour(); Cache(b); Assert(!Hooks.DynamicBonesBeforeLateUpdate(b), "unrelated original prefix result"); Hooks.DynamicBonesAfterUpdate(b); Assert(Extensions.Reads == 2 && b.ApplyCalls == 0, "unrelated original work"); });
        Check("unrelated/missing-cache", () => { bool threw = false; try { Hooks.DynamicBonesBeforeLateUpdate(new MonoBehaviour()); } catch (KeyNotFoundException) { threw = true; } Assert(threw, "no blanket MonoBehaviour fallback"); });
        Check("null-instance/original-error", () => { bool threw = false; try { Hooks.DynamicBonesBeforeLateUpdate(null); } catch (ArgumentNullException) { threw = true; } Assert(threw, "root guard must not change null instance handling"); });
        Check("unity-equality/self-test", () => { var destroyed = new Transform { Destroyed = true }; Assert(!ReferenceEquals(destroyed, null) && destroyed == null && new Transform() != null, "Unity substitute contract"); });
        var report = new { checks = Results.Count, failures = Failures, results = Results };
        File.WriteAllText(args[0], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"Checks: {Results.Count}; failures: {Failures}"); return Failures == 0 ? 0 : 1;
    }
}

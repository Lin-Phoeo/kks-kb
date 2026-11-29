using System.Text.Json;

var checks = new List<object>();
var passed = 0; var failed = 0;
void Check(string name, bool success)
{
    checks.Add(new { name, passed = success });
    if (success) passed++; else failed++;
}
bool ThrowsNull(Func<float> call)
{
    try { call(); return false; } catch (NullReferenceException) { return true; }
}
var readers = new Kokyu.ProbeReaders();
var first = new Kokyu.KokyuCharaController { SpeedValue = .5f, MagnitudeValue = 1.25f, RotationValue = 1.75f };
var second = new Kokyu.KokyuCharaController { SpeedValue = .75f, MagnitudeValue = 1.5f, RotationValue = .25f };
Studio.OCIChar Wrap(Kokyu.KokyuCharaController value) => new() { Character = new ChaControl { Controller = value } };
var one = Wrap(first); var two = Wrap(second);
void Values(string label, Studio.OCIChar character, float speed, float magnitude, float rotation)
{
    Check(label + " speed reads its field", readers.Speed(character) == speed);
    Check(label + " magnitude reads its field", readers.Magnitude(character) == magnitude);
    Check(label + " rotation reads its field", readers.Rotation(character) == rotation);
}
Values("first distinct values", one, .5f, 1.25f, 1.75f);
Check("three independent properties read once", first.SpeedReads == 1 && first.MagnitudeReads == 1 && first.RotationReads == 1);
Check("reader does not mutate first state", first.SpeedValue == .5f && first.MagnitudeValue == 1.25f && first.RotationValue == 1.75f);
Values("switch selected object", two, .75f, 1.5f, .25f);
Check("second independent properties read once", second.SpeedReads == 1 && second.MagnitudeReads == 1 && second.RotationReads == 1);
Check("switch does not rewrite first", first.SpeedValue == .5f && first.MagnitudeValue == 1.25f && first.RotationValue == 1.75f);
first.SpeedValue = 1.125f; first.MagnitudeValue = .875f; first.RotationValue = 1.625f;
Values("refresh same object", one, 1.125f, .875f, 1.625f);
first.RotationValue = .375f;
Check("rotation change cannot replace speed", readers.Speed(one) == 1.125f);
Check("rotation change cannot replace magnitude", readers.Magnitude(one) == .875f);
Check("rotation control follows rotation", readers.Rotation(one) == .375f);
Check("null selected object behavior preserved", ThrowsNull(() => readers.Speed(null)));
Check("missing character behavior preserved", ThrowsNull(() => readers.Magnitude(new Studio.OCIChar())));
Check("missing controller behavior preserved", ThrowsNull(() => readers.Rotation(Wrap(null))));
Check("every valid read traverses selected character", one.Character.Lookups == 9 && two.Character.Lookups == 3);
var result = new { passed, failed, checks, actualCilMethods = 3,
    scope = "Actual five-instruction getter bodies, synthetic selected-character/Unity-component/controller collaborators; no original assembly execution or game interaction." };
if (args.Length != 1 || File.Exists(args[0])) throw new ArgumentException("New result path required.");
File.WriteAllText(args[0], JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(new { passed, failed }));
return failed == 0 ? 0 : 1;

namespace UnityEngine
{
    public class Component
    {
        public object Controller;
        public int Lookups;
        public T GetComponent<T>() { Lookups++; return (T)Controller; }
    }
}
public class ChaControl : UnityEngine.Component { }
namespace Studio { public class OCIChar { public ChaControl Character; } }
namespace KKAPI.Studio
{
    public static class StudioObjectExtensions
    {
        public static ChaControl GetChaControl(global::Studio.OCIChar value) => value.Character;
    }
}
namespace Kokyu
{
    public class KokyuCharaController
    {
        public float SpeedValue, MagnitudeValue, RotationValue;
        public int SpeedReads, MagnitudeReads, RotationReads;
        public float BreathSpeed { get { SpeedReads++; return SpeedValue; } }
        public float BreathMagnitude { get { MagnitudeReads++; return MagnitudeValue; } }
        public float BreathRotation { get { RotationReads++; return RotationValue; } }
    }
    public class ProbeReaders
    {
        public float Speed(global::Studio.OCIChar character) => throw new NotSupportedException("Extract actual CIL first.");
        public float Magnitude(global::Studio.OCIChar character) => throw new NotSupportedException("Extract actual CIL first.");
        public float Rotation(global::Studio.OCIChar character) => throw new NotSupportedException("Extract actual CIL first.");
    }
}

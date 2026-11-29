using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace Codex.VanityCompatibility
{
    internal static class PushupIdentity
    {
        private static readonly Dictionary<Assembly, bool> Reviewed = new Dictionary<Assembly, bool>();

        internal static bool SupportsReviewed(Version version, Assembly assembly)
        {
            if (version == null || version.ToString() != "1.5.2" || assembly == null) return false;
            lock (Reviewed)
            {
                bool accepted;
                if (Reviewed.TryGetValue(assembly, out accepted)) return accepted;
                try
                {
                    var name = assembly.GetName();
                    accepted = name.Name == "KKS_Pushup" && name.Version.ToString() == "1.5.2.0"
                        && HashForIdentity(assembly) == "5ef927a965f5088f357c4003153fee94f4f3c1b103e11270a6a235332a0b3bb5"
                        && HasContract(assembly);
                }
                catch (Exception)
                {
                    accepted = false;
                }
                Reviewed.Add(assembly, accepted);
                return accepted;
            }
        }

        internal static bool HasContract(Assembly assembly)
        {
            Type body = assembly.GetType("KK_Plugins.Pushup+BodyData", false);
            Type cloth = assembly.GetType("KK_Plugins.Pushup+ClothData", false);
            Type controller = assembly.GetType("KK_Plugins.Pushup+PushupController", false);
            if (body == null || cloth == null || controller == null || cloth.BaseType != body) return false;
            foreach (string name in new[] { "Size", "VerticalPosition", "HorizontalAngle", "HorizontalPosition", "VerticalAngle", "Depth", "Roundness", "AreolaDepth", "NippleWidth", "NippleDepth", "Softness", "Weight" })
                if (!Property(body, name, typeof(float), true)) return false;
            foreach (string name in new[] { "Firmness", "Lift", "PushTogether", "Squeeze", "CenterNipples" })
                if (!Property(cloth, name, typeof(float), true)) return false;
            foreach (string name in new[] { "EnablePushup", "FlattenNipples", "UseAdvanced" })
                if (!Property(cloth, name, typeof(bool), true)) return false;
            FieldInfo baseData = controller.GetField("BaseData", BindingFlags.Instance | BindingFlags.Public);
            if (baseData == null || baseData.FieldType != body || baseData.IsInitOnly) return false;
            if (!Property(controller, "CurrentBraData", cloth, true) || !Property(controller, "CurrentTopData", cloth, true)
                || !Property(controller, "CurrentCoordinateIndex", typeof(int), false)) return false;
            if (cloth.GetConstructor(new[] { body }) == null) return false;
            foreach (string name in new[] { "BraDataDictionary", "TopDataDictionary" })
            {
                FieldInfo field = controller.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                if (field == null || !field.IsPrivate || field.FieldType != typeof(Dictionary<,>).MakeGenericType(typeof(int), cloth)) return false;
            }
            foreach (string name in new[] { "GetBraData", "GetTopData" })
            {
                MethodInfo method = controller.GetMethod(name, BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(int) }, null);
                if (method == null || method.ReturnType != cloth || method.IsGenericMethod) return false;
            }
            MethodInfo recalculate = controller.GetMethod("RecalculateBody", BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(bool), typeof(bool) }, null);
            return recalculate != null && recalculate.ReturnType == typeof(void) && !recalculate.IsGenericMethod;
        }

        private static bool Property(Type owner, string name, Type type, bool writable)
        {
            PropertyInfo property = owner.GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            return property != null && property.PropertyType == type && property.GetIndexParameters().Length == 0
                && property.GetGetMethod() != null && (!writable || property.GetSetMethod() != null);
        }

        private static string HashForIdentity(Assembly assembly) { return ReadHash(assembly); }

        private static string ReadHash(Assembly assembly)
        {
            using (var stream = File.OpenRead(assembly.Location))
            using (var algorithm = SHA256.Create())
                return BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
    }
}

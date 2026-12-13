using System;
using UnityEngine;

namespace Smt.Presets
{
    internal static class TxValues
    {
        internal static readonly Edit Queue = new Edit { Kind = ValueKind.Queue, Name = "RenderQueue" };

        internal static bool MatchesActual(object actual, object expected)
        {
            if (actual is Color a && expected is Color b)
                return Near(a.r, b.r) && Near(a.g, b.g) && Near(a.b, b.b) && Near(a.a, b.a);
            return Equals(actual, expected);
        }

        // Unity's linear-color SetColor/GetColor round trip can move a component by a few ULPs.
        private static bool Near(float a, float b) => !float.IsNaN(a) && !float.IsInfinity(a) &&
            !float.IsNaN(b) && !float.IsInfinity(b) && Math.Abs(a - b) <= .000001f * Math.Max(1f, Math.Max(Math.Abs(a), Math.Abs(b)));

        internal static string Describe(object value) => value is Color color
            ? color.ToString("G9") : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);

        internal static object Read(Material material, Edit edit)
        {
            string key = "_" + edit.Name;
            if (edit.Kind != ValueKind.Queue && edit.Kind != ValueKind.Keyword && !material.HasProperty(key))
                throw new InvalidOperationException($"{material.name} 缺少属性 {key}。");
            switch (edit.Kind)
            {
                case ValueKind.Float: return material.GetFloat(key);
                case ValueKind.Color: return material.GetColor(key);
                case ValueKind.Vector: return material.GetVector(key);
                case ValueKind.Texture: return material.GetTexture(key);
                case ValueKind.Offset: return material.GetTextureOffset(key);
                case ValueKind.Scale: return material.GetTextureScale(key);
                case ValueKind.Keyword: return material.IsKeywordEnabled(key);
                case ValueKind.Queue: return material.renderQueue;
                default: throw new InvalidOperationException("无法读取该属性类型。");
            }
        }

        internal static object Evaluate(Edit edit, object current)
        {
            var v = edit.Values;
            switch (edit.Kind)
            {
                case ValueKind.Float:
                    var result = edit.Evaluate((float)current);
                    if (float.IsNaN(result) || float.IsInfinity(result)) throw new InvalidOperationException($"{edit.Name} 计算结果溢出。");
                    return result;
                case ValueKind.Color: return new Color(v[0], v[1], v[2], v[3]);
                case ValueKind.Vector: return new Vector4(v[0], v[1], v[2], v[3]);
                case ValueKind.Offset:
                case ValueKind.Scale: return new Vector2(v[0], v[1]);
                case ValueKind.Keyword: return v[0] == 1;
                case ValueKind.Queue: return (int)v[0];
                default: throw new InvalidOperationException("无法计算该属性类型。");
            }
        }

        // 单项撤销只改被选择的字段。Shader 切换另存整个材质以覆盖 ME 自动写入的 XML 默认值。
        internal static void Restore(Material material, Edit edit, object value)
        {
            string key = "_" + edit.Name;
            switch (edit.Kind)
            {
                case ValueKind.Float: material.SetFloat(key, (float)value); break;
                case ValueKind.Color: material.SetColor(key, (Color)value); break;
                case ValueKind.Vector: material.SetVector(key, (Vector4)value); break;
                case ValueKind.Texture: material.SetTexture(key, (Texture)value); break;
                case ValueKind.Offset: material.SetTextureOffset(key, (Vector2)value); break;
                case ValueKind.Scale: material.SetTextureScale(key, (Vector2)value); break;
                case ValueKind.Keyword:
                    if ((bool)value) material.EnableKeyword(key);
                    else material.DisableKeyword(key);
                    break;
                case ValueKind.Queue: material.renderQueue = (int)value; break;
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MaterialEditorAPI;
using UnityEngine;
using UnityEngine.Rendering;
using ME = MaterialEditorAPI.MaterialEditorPluginBase;

namespace Smt.Presets
{
    internal static class TxValidation
    {
        internal static Dictionary<string, Target> Current() => Targets.Scan(true).ToDictionary(t => t.Key);

        internal static Target Match(Target expected, Dictionary<string, Target> current, string shader)
        {
            if (expected == null || string.IsNullOrEmpty(expected.Key) || expected.Root == null || expected.Surfaces.Count == 0)
                throw new InvalidOperationException("材质目标已失效，请重新选择。");
            if (expected.Blocked) throw new InvalidOperationException(expected.Name + " " + expected.Conflict);
            if (!current.TryGetValue(expected.Key, out var live) || live.Root != expected.Root || live.Character != expected.Character ||
                live.Kind != expected.Kind || live.Id != expected.Id || live.Coordinate != expected.Coordinate || live.Slot != expected.Slot ||
                live.Name != expected.Name || live.Shader != shader || live.Surfaces.Count != expected.Surfaces.Count)
                throw new InvalidOperationException($"{expected.Name} 的对象、穿搭或着色器已变化，请重新扫描。");
            if (live.Blocked) throw new InvalidOperationException(live.Name + " " + live.Conflict);
            var slots = live.Surfaces.ToDictionary(s => (s.Renderer, s.Index), s => s.Material);
            foreach (var s in expected.Surfaces)
            {
                if (s?.Renderer == null || s.Material == null || !slots.TryGetValue((s.Renderer, s.Index), out var material) ||
                    material != s.Material || material.shader == null || material.shader != live.First.shader || material.shader.name != shader)
                    throw new InvalidOperationException($"{live.Name} 的材质实例已变动或同名组跨着色器。");
                slots.Remove((s.Renderer, s.Index));
            }
            return live;
        }

        internal static Target Check(Change change, Dictionary<string, Target> current = null)
        {
            var target = change?.Target;
            if (target == null || !Targets.IsCurrent(target)) throw new InvalidOperationException("选区、穿搭或材质已变化，请重新扫描。");
            if (target.Blocked) throw new InvalidOperationException(target.Name + " " + target.Conflict);
            if (current != null) target = Match(target, current, target.Shader);
            if (target.Surfaces.Any(s => s.Material.shader != target.First.shader))
                throw new InvalidOperationException($"{target.Name} 的同名材质跨着色器。");
            bool swap = !string.IsNullOrEmpty(change.NewShader) && change.NewShader != target.Shader;
            var shader = target.First.shader;
            if (swap)
            {
                if (!ME.LoadedShaders.TryGetValue(change.NewShader, out var data) || data?.Shader == null || data.Shader.name != change.NewShader)
                    throw new InvalidOperationException($"ME 未加载着色器「{change.NewShader}」。");
                shader = data.Shader;
            }
            if (change.Edits == null || (change.Edits.Count == 0 && string.IsNullOrEmpty(change.NewShader)))
                throw new InvalidOperationException($"{target.Name} 需要指定着色器或选择属性。");
            var names = new HashSet<(ValueKind, string)>();
            foreach (var edit in change.Edits)
            {
                CheckInput(edit);
                if (!names.Add((edit.Kind, edit.Name))) throw new InvalidOperationException($"{edit.Name} 重复设置了 {edit.Kind}。");
                if (!Supports(shader, edit)) throw new InvalidOperationException($"{shader.name} 缺少 {edit.Kind} 属性「{edit.Name}」或类型不符。");
                // 新着色器独有属性在切换后才能读取。原着色器已有的项目先检查一次，避免被 XML 默认值掩盖。
                if (!swap || Supports(target.First.shader, edit)) Uniform(target, edit);
            }
            if (swap && (change.KeepQueue || target.Surfaces.Count > 1)) Uniform(target, TxValues.Queue);
            return target;
        }

        internal static void Bind(Target target)
        {
            foreach (var surface in target.Surfaces)
            {
                var slots = surface.Renderer.sharedMaterials;
                var material = slots[surface.Index];
                if (material == null || material.shader != surface.Material.shader ||
                    material.name.Replace("(Instance)", "").Replace(" Instance", "").Trim() != target.Name)
                    throw new InvalidOperationException($"{target.Name} 的材质槽已变化。");
                surface.Material = material;
            }
        }

        internal static object Uniform(Target target, Edit edit)
        {
            var value = TxValues.Read(target.First, edit);
            foreach (var surface in target.Surfaces)
                if (surface.Material != target.First && !TxValues.MatchesActual(value, TxValues.Read(surface.Material, edit)))
                    throw new InvalidOperationException($"{target.Name} 的同名材质在 {edit.Name} 上取值不同，无法合并写入。");
            return value;
        }

        private static bool Supports(Shader shader, Edit edit)
        {
            if (edit.Kind == ValueKind.Queue) return true;
            if (edit.Kind == ValueKind.Keyword)
            {
                if (ME.XMLShaderProperties.TryGetValue(shader.name, out var props) && props.TryGetValue(edit.Name, out var entry))
                    return entry.Type == MaterialAPI.ShaderPropertyType.Keyword;
                return ME.XMLShaderProperties.TryGetValue("default", out props) && props.TryGetValue(edit.Name, out entry) &&
                       entry.Type == MaterialAPI.ShaderPropertyType.Keyword;
            }
            int index = shader.FindPropertyIndex("_" + edit.Name);
            if (index < 0) return false;
            var type = shader.GetPropertyType(index);
            switch (edit.Kind)
            {
                case ValueKind.Float: return type == ShaderPropertyType.Float || type == ShaderPropertyType.Range;
                case ValueKind.Color: return type == ShaderPropertyType.Color;
                case ValueKind.Vector: return type == ShaderPropertyType.Vector;
                default: return type == ShaderPropertyType.Texture && shader.GetPropertyTextureDimension(index) == TextureDimension.Tex2D;
            }
        }

        private static void CheckInput(Edit edit)
        {
            if (edit == null || string.IsNullOrWhiteSpace(edit.Name) || edit.Name != edit.Name.Trim() || edit.Name.Any(char.IsControl) ||
                !Enum.IsDefined(typeof(ValueKind), edit.Kind) || !Enum.IsDefined(typeof(Mode), edit.Op))
                throw new InvalidOperationException("属性名、类型或操作无效。");
            if (edit.Kind != ValueKind.Float && edit.Op != Mode.Set) throw new InvalidOperationException("仅浮点属性支持加法和乘法。");
            if (edit.Kind == ValueKind.Texture)
            {
                var file = edit.File;
                if (string.IsNullOrWhiteSpace(file) || file.Trim() != file || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    Path.IsPathRooted(file) || file.Contains("/") || file.Contains("\\") || file.Contains(":") ||
                    !new[] { ".png", ".jpg", ".jpeg" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"{edit.Name} 需要预设目录内的 PNG 或 JPG 文件名。");
                return;
            }
            int count = edit.Kind == ValueKind.Color || edit.Kind == ValueKind.Vector ? 4 :
                edit.Kind == ValueKind.Offset || edit.Kind == ValueKind.Scale ? 2 : 1;
            if (edit.Values == null || edit.Values.Length != count || edit.Values.Any(x => float.IsInfinity(x) || float.IsNaN(x)))
                throw new InvalidOperationException($"{edit.Name} 需要 {count} 个有限数值。");
            float value = edit.Values[0];
            if (edit.Kind == ValueKind.Keyword && value != 0 && value != 1) throw new InvalidOperationException("关键词只接受 0 或 1。");
            if (edit.Kind == ValueKind.Queue && (edit.Name != "RenderQueue" || value != (int)value || value < -1 || value > 5000))
                throw new InvalidOperationException("RenderQueue 需要 -1 到 5000 的整数。");
        }

        internal static byte[] ReadImage(string directory, string file)
        {
            var path = Path.Combine(directory, file);
            if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException($"请将贴图文件「{file}」放入预设目录，不能使用链接。");
            var bytes = File.ReadAllBytes(path);
            if (Path.GetExtension(file).Equals(".png", StringComparison.OrdinalIgnoreCase))
            {
                if (!bytes.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
                    throw new InvalidOperationException($"{file} 的 PNG 文件头无效。");
                for (int p = 8; p <= bytes.Length - 12; )
                {
                    int size = (bytes[p] << 24) | (bytes[p + 1] << 16) | (bytes[p + 2] << 8) | bytes[p + 3];
                    if (size < 0 || size > bytes.Length - p - 12) throw new InvalidOperationException($"{file} 的 PNG 数据损坏。");
                    if (bytes[p + 4] == 'a' && bytes[p + 5] == 'c' && bytes[p + 6] == 'T' && bytes[p + 7] == 'L')
                        throw new InvalidOperationException($"{file} 是动画贴图，请使用静态 PNG。");
                    p += 12 + size;
                }
            }
            else if (bytes.Length < 3 || bytes[0] != 255 || bytes[1] != 216 || bytes[2] != 255)
                throw new InvalidOperationException($"{file} 的 JPG 文件头无效。");
            var probe = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!probe.LoadImage(bytes, true)) throw new InvalidOperationException($"无法解码贴图「{file}」。");
                return bytes;
            }
            finally { UnityEngine.Object.Destroy(probe); }
        }

        internal static byte[] TextureData(Edit edit, string directory)
        {
            if (edit.TextureData == null || !string.Equals(edit.TextureDataFile, edit.File, StringComparison.Ordinal))
            {
                edit.TextureData = ReadImage(directory, edit.File);
                edit.TextureDataFile = edit.File;
            }
            return edit.TextureData;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using MaterialEditorAPI;
using UnityEngine;
using UnityEngine.Rendering;
using ME = MaterialEditorAPI.MaterialEditorPluginBase;

namespace Smt.Presets
{
    public sealed partial class Plugin
    {
        static readonly string[] Quick = { "Glossiness", "Smoothness", "Metallic", "ShadowIntensity", "ShadowReceiveControl", "ShadowDarkControl", "ShadowCookieControl", "Opacity", "Thickness", "BaseMapAlpha", "Anisotropy", "Cutoff", "BaseColor", "Color", "MainTex", "BaseMap", "BumpScale", "OcclusionStrength", "SpecularPower", "RenderQueue" };
        static string Num(float n) => n.ToString("0.####", CultureInfo.InvariantCulture);
        static bool Parse(string s, out float n) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && !float.IsInfinity(n) && !float.IsNaN(n);
        sealed class PropertyRow
        {
            public Edit Draft;
            public string Label, Original, Description, Default, Current;
            public string[] Fields;
            public float Min = 0, Max = 1;
            public bool Selected, Invalid;
            public int Rank;
            public float Low, High;
            public void Fill(Edit edit, bool check)
            {
                Selected = check; Draft = edit.Copy(); Invalid = false;
                Fields = Draft.Values?.Select(v => Draft.Kind == ValueKind.Color
                    ? v.ToString("0.#####", CultureInfo.InvariantCulture)
                    : v.ToString("R", CultureInfo.InvariantCulture)).ToArray();
            }
            public string Result()
            {
                if (Invalid) return "请检查数字";
                if (Draft.Kind != ValueKind.Float || !Selected) return Current;
                float a = Draft.Evaluate(Low), b = Draft.Evaluate(High);
                return a == b ? Num(a) : Num(Mathf.Min(a,b)) + " ~ " + Num(Mathf.Max(a,b));
            }
        }
        readonly List<PropertyRow> rows = new List<PropertyRow>();
        static readonly Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Glossiness"]="光滑度", ["Metallic"]="金属度", ["OcclusionStrength"]="遮蔽强度", ["BumpScale"]="法线强度",
            ["ShadowIntensity"]="阴影强度", ["ShadowReceiveControl"]="阴影接收", ["ShadowDarkControl"]="阴影背光",
            ["ShadowCookieControl"]="阴影 Cookie", ["Cutoff"]="裁切阈值", ["Opacity"]="不透明度", ["Emission_Strength"]="自发光强度",
            ["BaseColor"]="基础颜色", ["Color"]="颜色", ["MainTex"]="主贴图", ["BaseMap"]="底图", ["RenderQueue"]="渲染队列",
            ["Anisotropy"]="各向异性", ["Thickness"]="厚度", ["BaseMapAlpha"]="底图透明度", ["Smoothness"]="光滑度",
            ["BumpMapPower"]="法线强度", ["Use_Thread_Map"]="启用织纹", ["Thread_Normal_Strength"]="织纹法线",
            ["Thread_AO_Strength"]="织纹遮蔽", ["Thread_Smoothness_Strength"]="织纹光滑度", ["FuzzStrength"]="绒毛强度",
            ["Blend_Power"]="叠色强度", ["Ambient_Occlusion_Min"]="遮蔽下限", ["Ambient_Occlusion_Max"]="遮蔽上限",
            ["Back_Color"]="背面颜色", ["Frabic_Color"]="织物颜色", ["Specular_Color"]="高光颜色", ["KKSMainTexture"]="使用原主贴图",
            ["FuzzMapUVScale"]="绒毛缩放", ["Cull"]="剔除模式", ["ZWrite"]="写入深度", ["SpecularPower"]="高光强度",
            ["MetallicGlossMap"]="金属光滑图", ["BumpMap"]="法线贴图", ["EmissionColor"]="自发光颜色", ["EmissionMap"]="自发光贴图",
            ["AlphaMask"]="裁切遮罩", ["MaskMap"]="遮罩贴图", ["OcclusionMap"]="遮蔽贴图", ["DetailMask"]="细节遮罩"
        };
        static Edit Draft(string name, ValueKind kind, object value)
        {
            var edit = new Edit { Name = name, Kind = kind, Op = Mode.Set };
            switch (value)
            {
                case float f: edit.Values = new[] { f }; break;
                case int n: edit.Values = new[] { (float)n }; break;
                case bool b: edit.Values = new[] { b ? 1f : 0f }; break;
                case Color c: edit.Values = new[] { c.r, c.g, c.b, c.a }; break;
                case Vector4 v: edit.Values = new[] { v.x, v.y, v.z, v.w }; break;
                case Vector2 uv: edit.Values = new[] { uv.x, uv.y }; break;
                default: edit.File = ""; break;
            }
            return edit;
        }
        void BuildRows()
        {
            rows.Clear();
            if (!sample) return;
            var shader = sample.shader;
            ME.XMLShaderProperties.TryGetValue(shader.name, out var props);
            var originals = new List<Material> { sample };
            try
            {
                foreach (var m in picked.SelectMany(t => t.Surfaces).Select(s => s.Material).Distinct().Where(m => m != first.First))
                {
                    if (shaderOverride == null) originals.Add(m);
                    else
                    {
                        var copy = new Material(m) { hideFlags = HideFlags.HideAndDontSave };
                        originals.Add(copy); Preview.Switch(copy, shaderOverride, keepQueue);
                    }
                }
                void Add(string name, ValueKind kind, int index = -1)
                {
                    var keyEdit = new Edit { Name = name, Kind = kind };
                    var raw = originals.Select(m => TxValues.Read(m, keyEdit)).ToArray();
                    var edit = Draft(name, kind, raw[0]);
                    int rank = Array.IndexOf(Quick, name);
                    var suffix = kind == ValueKind.Offset ? " · 偏移" : kind == ValueKind.Scale ? " · 缩放" : "";
                    var label = Labels.TryGetValue(name, out var translated) ? translated : name;
                    var row = new PropertyRow { Label = label + suffix, Description = name + suffix,
                        Rank = rank >= 0 && suffix.Length == 0 ? rank : 1000 };
                    row.Fill(edit, false);
                    if (kind == ValueKind.Float)
                    {
                        row.Low = raw.Cast<float>().Min(); row.High = raw.Cast<float>().Max();
                        row.Current = row.Low == row.High ? Num(row.Low) : Num(row.Low) + " ~ " + Num(row.High);
                        if (index >= 0 && shader.GetPropertyType(index) == ShaderPropertyType.Range)
                        {
                            var range = shader.GetPropertyRangeLimits(index); row.Min = range.x; row.Max = range.y;
                        }
                        else { row.Min = Mathf.Min(0, row.Low); row.Max = Mathf.Max(1, row.High); }
                    }
                    else if (raw.Any(v => !TxValues.MatchesActual(v, raw[0]))) row.Current = "多值";
                    else if (kind == ValueKind.Texture) row.Current = raw[0] is Texture tex && tex ? tex.name : "无贴图";
                    else if (kind == ValueKind.Keyword) row.Current = (bool)raw[0] ? "开" : "关";
                    else if (kind == ValueKind.Color) row.Current = "#" + ColorUtility.ToHtmlStringRGBA((Color)raw[0]);
                    else row.Current = string.Join(", ", edit.Values.Select(Num));
                    row.Original = row.Current;
                    if (props != null && props.TryGetValue(name, out var meta))
                    {
                        row.Default = meta.DefaultValue;
                        if (meta.MinValue.HasValue && meta.MaxValue.HasValue && meta.MaxValue > meta.MinValue)
                        { row.Min = meta.MinValue.Value; row.Max = meta.MaxValue.Value; }
                    }
                    if (row.Max <= row.Min) row.Max = row.Min + 1;
                    rows.Add(row);
                }
                for (int i = 0; i < shader.GetPropertyCount(); i++)
                {
                    var property = shader.GetPropertyName(i);
                    if (property.Length < 2 || property[0] != '_') continue;
                    var name = property.Substring(1);
                    switch (shader.GetPropertyType(i))
                    {
                        case ShaderPropertyType.Float: case ShaderPropertyType.Range: Add(name, ValueKind.Float, i); break;
                        case ShaderPropertyType.Color: Add(name, ValueKind.Color); break;
                        case ShaderPropertyType.Vector: Add(name, ValueKind.Vector); break;
                        case ShaderPropertyType.Texture:
                            if (shader.GetPropertyTextureDimension(i) != TextureDimension.Tex2D) break;
                            Add(name, ValueKind.Texture); Add(name, ValueKind.Offset); Add(name, ValueKind.Scale); break;
                    }
                }
                if (props != null) foreach (var p in props.Values.Where(p => p.Type == MaterialAPI.ShaderPropertyType.Keyword)) Add(p.Name, ValueKind.Keyword);
                Add("RenderQueue", ValueKind.Queue);
                rows.Sort((a,b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : string.CompareOrdinal(a.Description,b.Description));
            }
            finally { if (shaderOverride != null) foreach (var m in originals.Skip(1)) Destroy(m); }
        }
        void UpdateBaselines()
        {
            var edits = Edits();
            if (sample) Destroy(sample);
            sample = new Material(first.First) { hideFlags = HideFlags.HideAndDontSave };
            Preview.Switch(sample, shaderOverride, keepQueue);
            BuildRows();
            foreach (var edit in edits) FindRow(edit)?.Fill(edit, true);
        }
        List<Edit> Edits()
        {
            var invalid = rows.FirstOrDefault(r => r.Selected && r.Invalid);
            if (invalid != null) throw new InvalidOperationException("请检查「" + invalid.Label + "」的输入。");
            return rows.Where(r => r.Selected).Select(r => r.Draft.Copy()).ToList();
        }
        PropertyRow FindRow(Edit e) => rows.FirstOrDefault(r => r.Draft.Kind == e.Kind && r.Draft.Name == e.Name);
        void ApplyRecipe(Recipe recipe)
        {
            if (first == null) return;
            if (recipe.Shader.Length != 0 && recipe.Shader != shaderName)
            {
                proposed = recipe;
                return;
            }
            var missing = recipe.Edits.Where(e => FindRow(e) == null).ToList();
            if (missing.Count > 0 && recipe.Category != "阴影")
                throw new InvalidOperationException("当前材质缺少匹配属性  " + string.Join("、", missing.Select(e => e.Name)));
            if (missing.Count == recipe.Edits.Count) throw new InvalidOperationException("当前着色器不支持这组参数");
            if (!addMode && recipe.Category != "阴影")
            {
                foreach (var r in rows) r.Selected = false;
                if (recipe.Category != "袜子") density = "";
            }
            int overlaps = 0;
            foreach (var e in recipe.Edits)
            {
                var r = FindRow(e);
                if (r == null) continue;
                if (r.Selected) overlaps++;
                r.Fill(e, true);
            }
            if (stock.Contains(recipe) && shaderName.StartsWith("Az/", StringComparison.Ordinal) && recipe.Category != "阴影" && shadows)
                ApplyShadows(true);
            if (recipe.Category == "袜子" && density.Length != 0) AddDensity(density);
            chosen = recipe.Name; proposed = null;
            propQuery = ""; rightScroll = Vector2.zero;
            Changed();
            if (overlaps > 0) info = "已更新 " + overlaps + " 个重复参数";
            if (missing.Count > 0) info = "跳过 " + missing.Count + " 个当前着色器没有的参数";
        }
        void ApplyShadows(bool enabled)
        {
            foreach (var e in stock.Single(r => r.Category == "阴影").Edits) FindRow(e)?.Fill(e, enabled);
            Changed();
        }
        void AddDensity(string level)
        {
            var texture = rows.Single(r => r.Draft.Name == "BaseMap" && r.Draft.Kind == ValueKind.Texture);
            var route = rows.Single(r => r.Draft.Name == "KKSMainTexture" && r.Draft.Kind == ValueKind.Float);
            if (level.Length != 0)
            {
                var file = "BaseMap-" + DensityKey(level) + "-Seamless.png";
                if (!File.Exists(Path.Combine(folder, file))) throw new InvalidOperationException("缺少袜子底图  " + file);
                texture.Draft.File = file; route.Fill(Draft("KKSMainTexture", ValueKind.Float, 0f), true);
            }
            density = level;
            texture.Selected = route.Selected = level.Length != 0;
            Changed();
        }
        static string DensityKey(string level) => level == "薄" ? "Sheer" : level == "浓" ? "Dense" : "Balanced";
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using MaterialEditorAPI;
using UnityEngine;
using Object = UnityEngine.Object;
using ME = MaterialEditorAPI.MaterialEditorPluginBase;

namespace Smt.Presets
{
    public sealed class Preview : IDisposable
    {
        readonly string directory;
        readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
        readonly Dictionary<string, Texture> maps = new Dictionary<string, Texture>();
        readonly List<Surface> bound = new List<Surface>();
        public bool Active => bound.Count > 0;
        public Preview(string directory) { this.directory = directory; }

        // Only restore the slots we still own. An outfit change can replace a renderer during a drag.
        void Detach()
        {
            foreach (var group in bound.GroupBy(s => s.Renderer))
            {
                if (!group.Key) continue;
                var slots = group.Key.sharedMaterials;
                bool dirty = false;
                foreach (var s in group)
                    if (s.Index < slots.Length && copies.TryGetValue(s.Material, out var clone) && slots[s.Index] == clone)
                    {
                        slots[s.Index] = s.Material;
                        dirty = true;
                    }
                if (dirty) group.Key.sharedMaterials = slots;
            }
            bound.Clear();
        }

        public void Clear()
        {
            Detach();
            foreach (var copy in copies.Values) if (copy) Object.Destroy(copy);
            foreach (var map in maps.Values.Distinct()) if (map) Object.Destroy(map);
            copies.Clear();
            maps.Clear();
        }
        public void Dispose() => Clear();

        internal static void Switch(Material copy, string name, bool keepQueue)
        {
            if (string.IsNullOrEmpty(name) || copy.shader.name == name) return;
            var shader = ME.LoadedShaders[name];
            int queue = copy.renderQueue;
            copy.shader = shader.Shader;
            copy.renderQueue = keepQueue ? queue : shader.RenderQueue ?? -1;
            if (!ME.XMLShaderProperties.TryGetValue(name, out var properties)) return;
            foreach (var p in properties.Values)
            {
                if (string.IsNullOrEmpty(p.DefaultValue)) continue;
                string key = "_" + p.Name;
                if (p.Type == MaterialAPI.ShaderPropertyType.Keyword && bool.TryParse(p.DefaultValue, out var enabled))
                {
                    if (enabled) copy.EnableKeyword(key); else copy.DisableKeyword(key);
                }
                if (!copy.HasProperty(key)) continue;
                if (p.Type == MaterialAPI.ShaderPropertyType.Float && float.TryParse(p.DefaultValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                    copy.SetFloat(key, value);
                if (p.Type == MaterialAPI.ShaderPropertyType.Color || p.Type == MaterialAPI.ShaderPropertyType.Vector)
                {
                    var parts = p.DefaultValue.Trim('(', ')').Split(',');
                    var v = new Vector4(0, 0, 0, 1);
                    int i = 0;
                    foreach (var part in parts)
                        if (i < 4 && float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) v[i++] = f;
                    if (i >= 3)
                    {
                        if (p.Type == MaterialAPI.ShaderPropertyType.Color) copy.SetColor(key, v);
                        else copy.SetVector(key, v);
                    }
                }
            }
        }

        Texture ReadTexture(Edit edit)
        {
            var bytes = TxValidation.TextureData(edit, directory);
            string key;
            using (var sha = SHA256.Create())
                key = edit.File + ":" + Convert.ToBase64String(sha.ComputeHash(bytes)) + ":" + edit.Name;
            if (maps.TryGetValue(key, out var map)) return map;
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave };
            if (!source.LoadImage(bytes, true)) { Object.Destroy(source); throw new InvalidDataException("贴图无法解码。 " + edit.File); }
            Texture converted = source;
            if (ME.Instance != null) ME.Instance.ConvertNormalMap(ref converted, edit.Name);
            maps.Add(key, converted);
            if (converted != source) Object.Destroy(source);
            return converted;
        }

        public void Show(List<Change> changes)
        {
            Detach();
            try
            {
                var used = new HashSet<Material>();
                var touched = new List<Surface>();
                var groups = new HashSet<string>();
                foreach (var change in changes)
                {
                    Transactions.Validate(change);
                    if (!groups.Add(change.Target.Key)) throw new InvalidOperationException("请合并同一材质的修改。");
                    foreach (var slot in change.Target.Surfaces)
                    {
                        touched.Add(slot);
                        var m = slot.Material;
                        if (!used.Add(m)) continue;
                        if (!copies.TryGetValue(m, out var copy))
                            copies[m] = copy = new Material(m) { name = m.name, hideFlags = HideFlags.HideAndDontSave };
                        else
                        {
                            if (copy.shader != m.shader) copy.shader = m.shader;
                            copy.CopyPropertiesFromMaterial(m);
                        }
                        Switch(copy, change.NewShader, change.KeepQueue);
                        foreach (var edit in change.Edits)
                        {
                            var value = edit.Kind == ValueKind.Texture ? ReadTexture(edit) : TxValues.Evaluate(edit, TxValues.Read(copy, edit));
                            TxValues.Restore(copy, edit, value);
                        }
                    }
                }
                foreach (var group in touched.GroupBy(s => s.Renderer))
                {
                    var slots = group.Key.sharedMaterials;
                    foreach (var s in group) { slots[s.Index] = copies[s.Material]; bound.Add(s); }
                    group.Key.sharedMaterials = slots;
                }
            }
            catch { Clear(); throw; }
        }
    }
}

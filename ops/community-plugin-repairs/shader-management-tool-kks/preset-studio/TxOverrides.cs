using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using KK_Plugins;

namespace Smt.Presets
{
    // ME 5.0 的 Remove 会丢掉 Original，Vector 的 Get 还可能迁移 Color。
    // 仅快照相应保存键的原始行，保留对象身份，避免整表回写覆盖其它编辑。
    internal sealed class TxOverrides : IDisposable
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private readonly object controller;
        private readonly Dictionary<string, Rows> tables = new Dictionary<string, Rows>();
        private readonly Dictionary<string, TextureContainer> retained = new Dictionary<string, TextureContainer>();
        private Dictionary<int, TextureContainer> textures;

        internal TxOverrides(object controller) => this.controller = controller;

        internal void Capture(Change plan)
        {
            var keys = new Dictionary<string, HashSet<string>>();
            void Include(string table, string name)
            {
                if (!keys.TryGetValue(table, out var names)) keys[table] = names = new HashSet<string>();
                names.Add(name);
            }
            if (!string.IsNullOrEmpty(plan.NewShader)) Include("MaterialShaderList", null);
            foreach (var e in plan.Edits)
            {
                switch (e.Kind)
                {
                    case ValueKind.Queue: Include("MaterialShaderList", null); break;
                    case ValueKind.Texture:
                    case ValueKind.Offset:
                    case ValueKind.Scale: Include("MaterialTexturePropertyList", e.Name); break;
                    case ValueKind.Color:
                        Include("MaterialColorPropertyList", e.Name);
                        Include("MaterialVectorPropertyList", e.Name);
                        break;
                    case ValueKind.Vector:
                        Include("MaterialVectorPropertyList", e.Name);
                        Include("MaterialColorPropertyList", e.Name);
                        break;
                    default: Include("Material" + e.Kind + "PropertyList", e.Name); break;
                }
            }
            foreach (var pair in keys)
                tables.Add(pair.Key, new Rows((IList)Field(pair.Key), plan.Target, pair.Value));
            if (!tables.TryGetValue("MaterialTexturePropertyList", out var textureRows)) return;
            textures = (Dictionary<int, TextureContainer>)Field("TextureDictionary");
            var replacedTextures = new HashSet<string>(plan.Edits.Where(e => e.Kind == ValueKind.Texture).Select(e => e.Name));
            foreach (var row in textureRows.Saved)
            {
                var name = (string)row.Get("Property");
                if (replacedTextures.Contains(name) && row.Get("TexAnimationDef") != null)
                    throw new InvalidOperationException($"{name} 已有动画贴图，无法安全替换并撤销。");
                if (!(row.Get("TexID") is int id)) continue;
                if (!textures.TryGetValue(id, out var container)) throw new InvalidOperationException($"{name} 的 ME 原贴图数据缺失。");
                // 保存场景时 ME 会清理闲置纹理。持有同一份数据的引用，防止原贴图在撤销前销毁。
                retained.Add(name, new TextureContainer(container.Data));
            }
        }

        private object Field(string name) => controller.GetType().GetField(name, Private)?.GetValue(controller)
            ?? throw new InvalidOperationException($"无法访问 ME 5.0 的 {name}，请检查插件版本。");

        internal void VerifyTexture(string name, byte[] bytes)
        {
            var row = tables["MaterialTexturePropertyList"].Live().SingleOrDefault(r => (string)r.Get("Property") == name);
            if (!(row?.Get("TexID") is int id) || !textures.TryGetValue(id, out var texture) || !texture.Data.SequenceEqual(bytes))
                throw new InvalidOperationException($"{name} 的 ME 贴图数据读回不符。");
        }

        internal void RebaseOriginal(Edit edit, object value)
        {
            string table, field = "ValueOriginal";
            switch (edit.Kind)
            {
                case ValueKind.Float: table = "MaterialFloatPropertyList"; value = ((float)value).ToString(CultureInfo.InvariantCulture); break;
                case ValueKind.Color: table = "MaterialColorPropertyList"; break;
                case ValueKind.Vector: table = "MaterialVectorPropertyList"; break;
                case ValueKind.Keyword: table = "MaterialKeywordPropertyList"; break;
                case ValueKind.Queue: table = "MaterialShaderList"; field = "RenderQueueOriginal"; break;
                case ValueKind.Offset: table = "MaterialTexturePropertyList"; field = "OffsetOriginal"; break;
                case ValueKind.Scale: table = "MaterialTexturePropertyList"; field = "ScaleOriginal"; break;
                default: return;
            }
            if (tables.TryGetValue(table, out var rows)) rows.RebaseOriginal(edit.Name, field, value);
        }

        internal void Verify()
        {
            foreach (var rows in tables.Values) rows.Verify();
            foreach (var pair in retained) VerifyTexture(pair.Key, pair.Value.Data);
        }

        internal void Restore()
        {
            foreach (var table in tables)
            {
                if (table.Key == "MaterialTexturePropertyList")
                {
                    foreach (var row in table.Value.Saved)
                    {
                        if (!(row.Get("TexID") is int id)) continue;
                        var bytes = retained[(string)row.Get("Property")].Data;
                        if (textures.TryGetValue(id, out var held) && held.Data.SequenceEqual(bytes)) continue;
                        // ID 可能已被回收或复用，由原控制器按内容去重分配。
                        var allocate = controller.GetType().GetMethod("SetAndGetTextureID", Private)
                            ?? throw new InvalidOperationException("ME 缺少贴图恢复接口。");
                        row.Set("TexID", (int)allocate.Invoke(controller, new object[] { bytes }));
                    }
                }
                table.Value.Restore();
            }
            Verify();
        }

        public void Dispose()
        {
            foreach (var lease in retained.Values) lease.Dispose();
            retained.Clear();
        }

        private sealed class Rows
        {
            private readonly IList list;
            private readonly Func<object, bool> matches;
            private readonly HashSet<string> names;
            private readonly FieldInfo property;
            internal readonly List<Row> Saved;

            internal Rows(IList list, Target target, HashSet<string> names)
            {
                this.list = list;
                this.names = new HashSet<string>(names);
                var type = list.GetType().GetGenericArguments()[0];
                FieldInfo Required(string name) => type.GetField(name) ?? throw new InvalidOperationException($"ME 缺少字段 {type.Name}.{name}。");
                var material = Required("MaterialName");
                property = this.names.Contains(null) ? null : Required("Property");
                var owner = Required(target.IsItem ? "ID" : "Slot");
                var kind = target.IsItem ? null : Required("ObjectType");
                var coordinate = target.IsItem ? null : Required("CoordinateIndex");
                matches = row => (int)owner.GetValue(row) == (target.IsItem ? target.Id : target.Slot) &&
                    (string)material.GetValue(row) == target.Name && (property == null || this.names.Contains((string)property.GetValue(row))) &&
                    (target.IsItem || (Equals(kind.GetValue(row), target.Kind) && (int)coordinate.GetValue(row) == target.Coordinate));
                Saved = Live().ToList();
                if (Saved.GroupBy(row => property?.GetValue(row.Instance)).Any(g => g.Count() > 1))
                    throw new InvalidOperationException($"{target.Name} 已有重复的 ME 记录 {type.Name}。");
            }

            internal IEnumerable<Row> Live()
            {
                for (int i = 0; i < list.Count; i++)
                    if (matches(list[i])) yield return new Row(list[i], i);
            }

            internal void Restore()
            {
                for (int i = list.Count - 1; i >= 0; i--)
                    if (matches(list[i])) list.RemoveAt(i);
                foreach (var row in Saved)
                {
                    row.Restore();
                    list.Insert(Math.Min(row.Index, list.Count), row.Instance);
                }
            }

            internal void RebaseOriginal(string name, string fieldName, object value)
            {
                IEnumerable<Row> matching;
                if (property == null)
                {
                    if (fieldName != "RenderQueueOriginal") return;
                    matching = Live().Where(row => row.Get("RenderQueue") != null);
                }
                else
                {
                    if (!names.Contains(name)) return;
                    matching = Live().Where(row => (string)property.GetValue(row.Instance) == name);
                }
                foreach (var row in matching)
                {
                    var field = row.Instance.GetType().GetField(fieldName)
                        ?? throw new InvalidOperationException($"ME 缺少字段 {row.Instance.GetType().Name}.{fieldName}。");
                    field.SetValue(row.Instance, value);
                }
            }

            internal void Verify()
            {
                var live = Live().ToList();
                if (live.Count != Saved.Count || Saved.Any(row => !live.Any(row.SameValues)))
                    throw new InvalidOperationException("ME 覆盖记录已变化。");
            }
        }

        private sealed class Row
        {
            internal readonly object Instance;
            internal readonly int Index;
            private readonly Dictionary<FieldInfo, object> fields;

            internal Row(object instance, int index)
            {
                Instance = instance;
                Index = index;
                fields = instance.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance)
                    .ToDictionary(f => f, f => f.GetValue(instance));
            }

            internal object Get(string name) => fields[Instance.GetType().GetField(name)];
            internal void Set(string name, object value) => fields[Instance.GetType().GetField(name)] = value;
            internal bool SameValues(Row other) => fields.All(p => Equals(p.Value, other.fields[p.Key]));
            internal void Restore()
            {
                foreach (var pair in fields) pair.Key.SetValue(Instance, pair.Value);
            }
        }
    }
}

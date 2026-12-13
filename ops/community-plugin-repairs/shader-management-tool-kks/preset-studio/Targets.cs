using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using KKAPI.Maker;
using KK_Plugins.MaterialEditor;
using MaterialEditorAPI;
using Studio;
using UnityEngine;
using ObjectType = KK_Plugins.MaterialEditor.MaterialEditorCharaController.ObjectType;
using Scene = Studio.Studio;

namespace Smt.Presets
{
    public static class Targets
    {
        private static readonly string[] Clothes = { "上衣", "下装", "胸罩", "内裤", "手套", "连裤袜", "短袜", "室内鞋", "室外鞋" };
        private static readonly string[] Hair = { "后发", "前发", "侧发", "附加发" };

        // 同一个 ME 键可以同时出现在全场景和选区快照中。只有后者受当前选择约束。
        private static readonly ConditionalWeakTable<Target, ObjectCtrlInfo> SelectedOwners = new ConditionalWeakTable<Target, ObjectCtrlInfo>();

        private static HashSet<ObjectCtrlInfo> Selected(Scene studio)
        {
            var selected = new HashSet<ObjectCtrlInfo>();
            if (studio.treeNodeCtrl == null || studio.dicInfo == null) return selected;
            foreach (var node in studio.treeNodeCtrl.selectNodes)
                if (node != null && studio.dicInfo.TryGetValue(node, out var owner) && (owner is OCIChar || owner is OCIItem))
                    selected.Add(owner);
            return selected;
        }

        private static GameObject OwnerRoot(ObjectCtrlInfo owner)
        {
            if (owner is OCIItem item) return item.objectItem;
            if (owner is OCIChar person && person.charInfo != null) return person.charInfo.gameObject;
            return null;
        }

        private static IEnumerable<(ObjectType Kind, int Slot, int Coordinate, GameObject Root)> Parts(ObjectCtrlInfo owner)
        {
            if (owner is OCIItem item)
            {
                if (item.objectItem != null) yield return (ObjectType.Unknown, 0, 0, item.objectItem);
                yield break;
            }
            if (!(owner is OCIChar person) || person.charInfo == null) yield break;
            var cha = person.charInfo;
            yield return (ObjectType.Character, 0, 0, cha.gameObject);
            var hair = cha.objHair;
            for (int i = 0; i < (hair?.Length ?? 0); i++)
                if (hair[i] != null) yield return (ObjectType.Hair, i, 0, hair[i]);

            if (cha.chaFile == null || cha.fileStatus == null) yield break;
            int coordinate = cha.fileStatus.coordinateType;
            var clothes = cha.objClothes;
            for (int i = 0; i < (clothes?.Length ?? 0); i++)
                if (clothes[i] != null) yield return (ObjectType.Clothing, i, coordinate, clothes[i]);

            // 重载时 ME 通过 KKAPI 解析饰品组件，列表中的包装对象可能并非写入根。
            if (cha.cusAcsCmp == null) yield break;
            var accessories = AccessoriesApi.GetAccessoryObjects(cha);
            for (int i = 0; i < (accessories?.Length ?? 0); i++)
            {
                var root = AccessoriesApi.GetAccessoryObject(cha, i);
                if (root != null) yield return (ObjectType.Accessory, i, coordinate, root);
            }
        }

        private static string PartName(ObjectType kind, int slot)
        {
            switch (kind)
            {
                case ObjectType.Character: return "身体";
                case ObjectType.Hair: return slot < Hair.Length ? Hair[slot] : $"头发 {slot + 1}";
                case ObjectType.Clothing: return slot < Clothes.Length ? Clothes[slot] : $"服装 {slot + 1}";
                case ObjectType.Accessory: return $"饰品 {slot + 1}";
                default: return "物件";
            }
        }

        private static string MaterialName(Material material) =>
            material.name.Replace("(Instance)", "").Replace(" Instance", "").Trim();

        private static string GroupKey(int id, ObjectType kind, int slot, int coordinate, string name) =>
            FormattableString.Invariant($"{id}:{(int)kind}:{slot}:{coordinate}:{name}");

        public static List<Target> Scan(bool all)
        {
            var targets = new List<Target>();
            var studio = Scene.Instance;
            if (studio == null || studio.dicObjectCtrl == null) return targets;
            var selected = all ? null : Selected(studio);
            if (selected?.Count == 0) return targets;

            var owners = new Dictionary<Transform, ObjectCtrlInfo>();
            foreach (var owner in studio.dicObjectCtrl.Values)
            {
                var root = OwnerRoot(owner);
                if (root != null) owners[root.transform] = owner;
            }

            // 选区外只登记材质引用。相同材质重复出现在同一 ME 组内是合法的。
            var references = new Dictionary<Material, Target>();
            var seen = new HashSet<Renderer>();
            var materials = new List<Material>();
            foreach (var entry in studio.dicObjectCtrl.OrderBy(e => e.Key))
            {
                var owner = entry.Value;
                if (owner?.objectInfo == null || MEStudio.GetObjectID(owner) != entry.Key) continue;
                bool include = all || selected.Contains(owner);
                foreach (var part in Parts(owner))
                {
                    var groups = include ? new Dictionary<string, Target>(StringComparer.Ordinal) : null;
                    HashSet<string> foreignNames = null;
                    bool projector = include && part.Root.GetComponent<Projector>() != null;
                    seen.Clear();
                    // 由现装 ME 钩子决定身体、ItemComponent 和隐藏子级的实际写入范围。
                    foreach (var renderer in MaterialAPI.GetRendererList(part.Root))
                    {
                        if (renderer == null || !seen.Add(renderer)) continue;
                        renderer.GetSharedMaterials(materials);
                        if (include && IsForeign(renderer, owner, owners))
                        {
                            foreignNames ??= new HashSet<string>(StringComparer.Ordinal);
                            foreach (var material in materials)
                                if (material != null) foreignNames.Add(MaterialName(material));
                            continue;
                        }

                        bool hidden = include && (!renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                            (owner.treeNodeObject != null && !owner.treeNodeObject.visible));
                        for (int index = 0; index < materials.Count; index++)
                        {
                            var material = materials[index];
                            if (material == null) continue;
                            Target target = null;
                            if (include)
                            {
                                string name = MaterialName(material);
                                string shader = material.shader != null ? material.shader.name : "";
                                if (!groups.TryGetValue(name, out target))
                                {
                                    target = new Target
                                    {
                                        Key = GroupKey(entry.Key, part.Kind, part.Slot, part.Coordinate, name),
                                        Id = entry.Key, Kind = part.Kind, Slot = part.Slot, Coordinate = part.Coordinate,
                                        Owner = owner.treeNodeObject != null ? owner.treeNodeObject.textName : part.Root.name,
                                        Part = PartName(part.Kind, part.Slot), Root = part.Root, Character = (owner as OCIChar)?.charInfo,
                                        Name = name, Shader = shader
                                    };
                                    if (projector) target.Conflict = "根对象的投影器会被一并修改";
                                    else if (name.Length == 0) target.Conflict = "材质名为空";
                                    else if (shader.Length == 0) target.Conflict = "缺少着色器";
                                    groups.Add(name, target);
                                    targets.Add(target);
                                    if (!all) SelectedOwners.Add(target, owner);
                                }
                                if (shader != target.Shader) target.Conflict ??= "同名材质使用不同着色器";
                                target.Surfaces.Add(new Surface { Renderer = renderer, Index = index, Material = material, Hidden = hidden });
                            }
                            if (!references.TryGetValue(material, out var first)) references.Add(material, target);
                            else if (first != target)
                            {
                                const string shared = "材质实例与其他目标共享";
                                if (first != null) first.Conflict ??= shared;
                                if (target != null) target.Conflict ??= shared;
                            }
                        }
                    }
                    if (foreignNames != null)
                        foreach (string name in foreignNames)
                            if (groups.TryGetValue(name, out var target)) target.Conflict ??= "同名材质涉及其他场景对象";
                }
            }
            return targets;
        }

        private static bool IsForeign(Renderer renderer, ObjectCtrlInfo owner, Dictionary<Transform, ObjectCtrlInfo> owners)
        {
            for (var node = renderer.transform; node != null; node = node.parent)
                if (owners.TryGetValue(node, out var nearest)) return nearest != owner;
            return false;
        }

        public static string Suggest(Target t)
        {
            switch (t.Shader)
            {
                case "QY/Pantyhose KKS": return "袜子";
                case "Az/StandardClothCutout": return "衣料";
                case "Az/StandardHair": return "头发";
                case "Az/StandardItemCutout": return "金属";
                default: return t.Shader.StartsWith("Az/", StringComparison.Ordinal) ? "阴影" : "我的";
            }
        }

        public static bool IsCurrent(Target target)
        {
            var studio = Scene.Instance;
            if (target == null || target.Root == null || studio == null || studio.dicObjectCtrl == null ||
                !studio.dicObjectCtrl.TryGetValue(target.Id, out var owner) ||
                (SelectedOwners.TryGetValue(target, out var selected) && (owner != selected || !Selected(studio).Contains(owner))) ||
                !Parts(owner).Any(p => p.Root == target.Root && p.Kind == target.Kind && p.Slot == target.Slot && p.Coordinate == target.Coordinate))
                return false;
            var materials = new List<Material>();
            foreach (var s in target.Surfaces)
            {
                if (s.Renderer == null || s.Material == null || s.Material.shader == null ||
                    s.Material.shader.name != target.Shader || MaterialName(s.Material) != target.Name) return false;
                s.Renderer.GetSharedMaterials(materials);
                if (s.Index >= materials.Count || materials[s.Index] != s.Material) return false;
            }
            return target.Surfaces.Count != 0;
        }

        public static string SelectionKey()
        {
            var studio = Scene.Instance;
            if (studio == null || studio.dicObjectCtrl == null) return "";
            var selected = Selected(studio);
            var key = new StringBuilder().Append(studio.GetInstanceID());
            foreach (var entry in studio.dicObjectCtrl.OrderBy(e => e.Key))
            {
                var owner = entry.Value;
                if (!(owner is OCIChar) && !(owner is OCIItem)) continue;
                key.Append(selected.Contains(owner) ? '+' : '|').Append(entry.Key);
                if (owner is OCIChar person && person.charInfo != null)
                {
                    var cha = person.charInfo;
                    key.Append(':').Append(cha.GetInstanceID()).Append(':').Append(cha.chaFile?.status?.coordinateType ?? -1);
                    key.Append(':').Append(cha.objHead != null ? cha.objHead.GetInstanceID() : 0);
                    key.Append(':').Append(cha.objBody != null ? cha.objBody.GetInstanceID() : 0);
                }
                foreach (var part in Parts(owner))
                    key.Append('/').Append((int)part.Kind).Append(':').Append(part.Slot).Append(':').Append(part.Root.GetInstanceID());
            }
            return key.ToString();
        }
    }
}

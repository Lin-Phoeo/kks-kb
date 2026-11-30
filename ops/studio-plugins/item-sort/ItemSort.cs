using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using Studio;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KksItemBrowser
{
    public enum NameOrder { A到Z, Z到A, 游戏原顺序 }

    [BepInProcess("CharaStudio.exe")]
    [BepInPlugin("local.kks.studio.item-browser-sort", "Studio 物件排序", "1.0.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static ConfigEntry<NameOrder> Order;
        internal static ConfigEntry<bool> PinBasics;
        private void Awake()
        {
            Order = Config.Bind("物件列表", "名称顺序", NameOrder.A到Z, "按显示名称自然排序。游戏原顺序同时取消置顶。");
            PinBasics = Config.Bind("物件列表", "常用基础分类置顶", true, "依次显示基本形、底座、家具、摆件和小物。");
            var patch = new Harmony("local.kks.studio.item-browser-sort");
            patch.Patch(AccessTools.Method(typeof(ItemGroupList), "InitList"), postfix: Hook("Groups"));
            patch.Patch(AccessTools.Method(typeof(ItemCategoryList), "InitList"), postfix: Hook("Rows"));
            patch.Patch(AccessTools.Method(typeof(ItemList), "InitList"), postfix: Hook("Rows"));
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(AccessTools.Method(typeof(Plugin), name)) { priority = Priority.Last };
        }

        private static void Groups(Transform ___transformRoot, Dictionary<int, Image> ___dicNode)
        {
            Attach(___transformRoot, ___dicNode);
        }

        private static void Rows(Transform ___transformRoot) { Attach(___transformRoot, null); }

        private static void Attach(Transform root, Dictionary<int, Image> groups)
        {
            var view = root.GetComponent<SortedListView>() ?? root.gameObject.AddComponent<SortedListView>();
            view.Bind(groups);
        }
    }

    public sealed class SortedListView : MonoBehaviour
    {
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int StrCmpLogicalW(string left, string right);
        private static readonly int[] BasicIds = { 0, 1, 2, 3, 5 };

        private sealed class Row
        {
            internal Transform Node;
            internal int Original, Pin;
            internal Text Text;
            internal TMP_Text Tmp;
            internal string Key;
            internal string Label;
            internal SortedListView View;
            internal Graphic Graphic { get { return Text != null ? (Graphic)Text : Tmp; } }
            internal void ReadLabel()
            {
                string value = Text != null ? Text.text : Tmp.text;
                if (value == Label) return;
                Label = value;
                string name = (value ?? "").Trim();
                int i = 0;
                while (i < name.Length && !char.IsLetterOrDigit(name[i])) i++;
                Key = i > 0 && i < name.Length ? name.Substring(i) : name;
                View.sortDirty = true;
            }
        }

        private Dictionary<Transform, Row> rows = new Dictionary<Transform, Row>();
        private Dictionary<int, Image> groups;
        private bool layoutDirty, sortDirty, arranging;
        private int rebuildFrame;

        internal void Bind(Dictionary<int, Image> value) { groups = value; Invalidate(); }
        private void Invalidate()
        {
            // ItemList destroys its old children at the end of this frame.
            if (!arranging) { layoutDirty = true; rebuildFrame = Time.frameCount + 1; }
        }
        private void OnTransformChildrenChanged() { Invalidate(); }
        private void OnEnable()
        {
            Plugin.Order.SettingChanged += SettingsChanged;
            Plugin.PinBasics.SettingChanged += SettingsChanged;
            Invalidate();
        }
        private void OnDisable()
        {
            Plugin.Order.SettingChanged -= SettingsChanged;
            Plugin.PinBasics.SettingChanged -= SettingsChanged;
        }
        private void OnDestroy() { foreach (var r in rows.Values) Unbind(r); }
        private void SettingsChanged(object sender, EventArgs args) { sortDirty = true; }
        private static void Unbind(Row row)
        {
            if (row.Graphic != null) row.Graphic.UnregisterDirtyVerticesCallback(row.ReadLabel);
        }
        private void LateUpdate()
        {
            if (layoutDirty)
            {
                if (Time.frameCount < rebuildFrame) return;
                layoutDirty = false;
                RefreshRows();
            }
            if (sortDirty)
            {
                sortDirty = false;
                arranging = true;
                try { Arrange(); } finally { arranging = false; }
            }
        }

        private void RefreshRows()
        {
            var current = new Dictionary<Transform, Row>();
            for (int i = 0; i < transform.childCount; ++i)
            {
                Transform node = transform.GetChild(i);
                Row row;
                if (!rows.TryGetValue(node, out row))
                {
                    if (!node.GetComponent<ListNode>() && !node.GetComponent<StudioNode>()) continue;
                    row = new Row { Node = node, Original = i, View = this,
                        Text = node.GetComponentInChildren<Text>(true), Tmp = node.GetComponentInChildren<TMP_Text>(true) };
                    if (row.Text && row.Tmp && !row.Text.isActiveAndEnabled && row.Tmp.isActiveAndEnabled) row.Text = null;
                    if (row.Graphic == null) continue;
                    row.Graphic.RegisterDirtyVerticesCallback(row.ReadLabel);
                }
                row.ReadLabel();
                row.Pin = BasicIds.Length;
                current.Add(node, row);
            }
            foreach (var row in rows.Values) if (!current.ContainsKey(row.Node)) Unbind(row);
            if (groups != null)
                for (int i = 0; i < BasicIds.Length; ++i)
                {
                    Image image;
                    Row row;
                    if (groups.TryGetValue(BasicIds[i], out image) && image && current.TryGetValue(image.transform, out row)) row.Pin = i;
                }
            rows = current;
            sortDirty = true;
        }

        private static int Compare(Row left, Row right)
        {
            if (Plugin.Order.Value != NameOrder.游戏原顺序)
            {
                int rank = Plugin.PinBasics.Value ? left.Pin.CompareTo(right.Pin) : 0;
                if (rank != 0) return rank;
                int name = Plugin.Order.Value == NameOrder.A到Z
                    ? StrCmpLogicalW(left.Key, right.Key) : StrCmpLogicalW(right.Key, left.Key);
                if (name != 0) return name;
            }
            return left.Original.CompareTo(right.Original);
        }

        private void Arrange()
        {
            var ordered = new List<Row>(rows.Values);
            ordered.Sort(Compare);
            var target = new Transform[transform.childCount];
            int next = 0;
            for (int i = 0; i < target.Length; ++i)
            {
                Transform child = transform.GetChild(i);
                target[i] = rows.ContainsKey(child) ? ordered[next++].Node : child;
            }
            for (int i = 0; i < target.Length; ++i)
                if (target[i].GetSiblingIndex() != i) target[i].SetSiblingIndex(i);
        }
    }
}

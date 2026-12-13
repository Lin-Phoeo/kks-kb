using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Smt.Presets
{
    public sealed partial class Plugin
    {
        const int Width = 984, Height = 628;
        Rect window = new Rect(36, 44, Width, Height);
        Font face;
        GUIStyle normal, heading, small, button, field, numericField, right;
        static readonly Color Ink = Hex(0x12171f), Panel = Hex(0x1b222c), Tile = Hex(0x252f3d), Line = Hex(0x324051),
            Text = Hex(0xecf2fb), Dim = Hex(0xa6b8cd), Mint = Hex(0x7de4c6), Active = Hex(0x23443f), Warn = Hex(0xffc373);
        static readonly string[] Categories = { "衣料", "金属", "头发", "袜子", "阴影", "我的" };
        static readonly string[] Modes = { "设为", "加减", "乘以" };
        bool addMode, shadows = true, lookSave;
        bool invalid => rows.Any(r => r.Selected && r.Invalid);
        Recipe proposed;
        string hovered, summary = "", focusAfter;
        static Color Hex(int hex) => new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);
        void Styles()
        {
            if (normal != null) return;
            face = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Arial" }, 15);
            GUIStyle Style(int size, TextAnchor anchor, bool bold = false) => new GUIStyle
            {
                font = face, fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                alignment = anchor, clipping = TextClipping.Clip, richText = false, wordWrap = false,
                normal = { textColor = Color.white }
            };
            normal = Style(14, TextAnchor.MiddleLeft);
            heading = Style(17, TextAnchor.MiddleLeft, true);
            small = Style(12, TextAnchor.MiddleLeft);
            right = Style(13, TextAnchor.MiddleRight);
            button = Style(14, TextAnchor.MiddleCenter, true);
            field = Style(14, TextAnchor.MiddleLeft);
            field.padding = new RectOffset(7, 5, 0, 0);
            field.focused.textColor = field.active.textColor = field.hover.textColor = Color.white;
            numericField = new GUIStyle(field) { fontSize = 13, padding = new RectOffset(3, 3, 0, 0) };
        }
        static Rect R(float x, float y, float width, float height = 30) => new Rect(x, y, width, height);
        static void Fill(Rect r, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            Color old = GUI.color; GUI.color = color;
            GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = old;
        }
        void Label(Rect r, string text, Color color, GUIStyle style = null)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text)) return;
            var old = GUI.color; GUI.color = color;
            GUI.Label(r, text, style ?? normal); GUI.color = old;
        }
        bool Button(Rect r, string text, bool on = false, bool enable = true, bool main = false, string hint = null)
        {
            bool over = r.Contains(Event.current.mousePosition);
            if (over && hint != null) hovered = hint;
            Fill(r, !enable ? Panel : main ? Mint : on ? Active : over ? Line : Tile);
            Label(r, text, !enable ? Dim * .65f : main ? Ink : on ? Mint : Text, button);
            if (!enable || !GUI.Button(r, GUIContent.none, GUIStyle.none)) return false;
            GUI.FocusControl(null);
            return true;
        }
        bool Check(Rect r, bool active, string text = "", bool enable = true)
        {
            bool over = r.Contains(Event.current.mousePosition);
            var box = R(r.x, r.center.y - 8, 16, 16);
            Fill(box, active ? Mint : over ? Dim : Line);
            if (active) Label(box, "✓", Ink, button);
            else Fill(R(box.x+1,box.y+1,14,14), Ink);
            Label(R(r.x+23,r.y,r.width-23,r.height), text, enable ? active ? Mint : Text : Dim);
            return enable && GUI.Button(r,GUIContent.none,GUIStyle.none);
        }
        string InputBox(Rect r, string text, string id, string placeholder = "", bool bad = false, GUIStyle style = null)
        {
            GUI.SetNextControlName(id);
            bool focused = GUI.GetNameOfFocusedControl() == id;
            Fill(r, bad ? Warn : focused ? Mint : Line);
            Fill(R(r.x+1,r.y+1,r.width-2,r.height-2), Ink);
            string value = GUI.TextField(r, text ?? "", 256, style ?? field);
            if (!focused && value.Length == 0) Label(R(r.x+7,r.y,r.width-9,r.height),placeholder,Dim,small);
            return value;
        }
        void OnGUI()
        {
            if (!visible) return;
            Styles();
            var previous = GUI.matrix;
            var oldColor = GUI.color;
            var depth = GUI.depth;
            try
            {
                hovered = null;
                float scale = Mathf.Min(1f, (Screen.width-12f)/Width, (Screen.height-12f)/Height);
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale,scale,1)); GUI.color = Color.white; GUI.depth = -110;
                window.width = collapsed ? 456 : Width; window.height = collapsed ? 48 : Height;
                window.x = Mathf.Clamp(window.x, 4, Screen.width / scale - window.width - 4);
                window.y = Mathf.Clamp(window.y, 4, Screen.height / scale - window.height - 4);
                if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
                {
                    if (shaderPicker || saveBox || lookBox || proposed != null) Dismiss();
                    else if (plan.Count > 0 || invalid) CancelEdits();
                    else Close();
                    Event.current.Use(); return;
                }
                window = GUI.Window(781013,window,DrawWindow,"",GUIStyle.none);
                if (window.Contains(Event.current.mousePosition)) Input.ResetInputAxes();
            }
            finally { GUI.matrix = previous; GUI.color = oldColor; GUI.depth = depth; }
        }
        void DrawWindow(int id)
        {
            Fill(R(0,0,window.width,window.height),Ink);
            Fill(R(0,0,window.width,2),Mint);
            Label(R(18,8,85,32),"材质预设",Text,heading);
            Label(R(112,8,161,32), compare ? "原始效果" : preview.Active ? "预览中  ·  未应用" : "Shader Management",preview.Active || compare ? Mint : Dim,small);
            float end = window.width;
            if (Button(R(end-129,10,67,27), collapsed ? "展开" : "收起")) collapsed = !collapsed;
            if (Button(R(end-55,10,40,27),"×", hint:"关闭并取消未应用的预览")) { Close(); return; }
            try
            {
                if (!collapsed)
                {
                    if (Button(R(652,10,95,27),"我的搭配",lookBox)) { Dismiss(); lookBox = true; LoadLibrary(); }
                    if (Button(R(755,10,92,27),"预设目录",hint:"导入和导出 · 放入或复制 JSON、搭配和贴图后点刷新"))
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
                    Scope(); DrawTargets();
                    Fill(R(294,102,674,440), Panel);
                    if (shaderPicker || lookBox || saveBox || proposed != null) DrawShelf();
                    else if (first != null) { DrawRecipes(); DrawRows(); }
                    else Label(R(346,244,558,70), targets.Count == 0 ? "在工作区选择角色或物件，或切到全场景" : "从左侧选择一组可编辑的材质", Dim,heading);
                    Footer();
                }
                else DrawCompare(R(267,9,55,28));
                if (focusAfter != null) { GUI.FocusControl(focusAfter); focusAfter = null; }
            }
            catch (Exception e) when (!(e is ExitGUIException)) { Problem(e); }
            GUI.DragWindow(R(0,0,collapsed ? 265 : 640,44));
        }
        void Scope()
        {
            Fill(R(16,48,952,44),Panel);
            if (Button(R(23,55,88),"当前所选",!all && !pinned)) { all = pinned = false; Rescan(false); }
            if (Button(R(117,55,66),"锁定",pinned,targets.Count>0,hint:"锁定这些对象，改变工作区选择仍可调节"))
            { all = false; pinned = !pinned; Rescan(pinned); }
            if (Button(R(189,55,86),"全场景",all)) { all = true; pinned = false; Rescan(false); }
            Label(R(306,55,65),shaderOverride == null ? "着色器" : "将换为",Dim,small);
            Label(R(363,55,337),shaderName ?? "未选择材质",shaderOverride != null ? Mint : Text);
            if (shaderOverride != null && Check(R(692,55,104),keepQueue,"保留队列")) { keepQueue = !keepQueue; Changed(); }
            if (Button(R(804,55,91),"更换…",shaderPicker,first != null)) { Dismiss(); shaderPicker = true; shaderQuery = ""; focusAfter = "shader"; }
            if (Button(R(901,55,60),"刷新",hint:"取消预览并重新读取材质与预设")) { Rescan(true); LoadLibrary(); }
        }
        static bool Contains(string text, string term) => string.IsNullOrEmpty(term) || (text ?? "").IndexOf(term,StringComparison.OrdinalIgnoreCase) >= 0;
        void DrawTargets()
        {
            Fill(R(16,102,268,440),Panel);
            Label(R(29,110,148),"目标材质",Text,heading);
            Label(R(160,110,108),$"{picked.Count} / {targets.Count} 组",Dim,right);
            var filter = InputBox(R(28,147,208),query,"filter","搜索部位、材质、着色器");
            if (Button(R(241,147,31),"×")) filter = "";
            if (filter != query) { query = filter; leftScroll = Vector2.zero; }
            var list = targets.Where(t => Contains(t.Part,query) || Contains(t.Owner,query) || Contains(t.Name,query) || Contains(t.Shader,query) || Contains(Targets.Suggest(t),query)).ToArray();
            leftScroll = GUI.BeginScrollView(R(24,187,253,305),leftScroll,R(0,0,231,list.Length*58));
            try
            {
                for (int i = 0; i < list.Length; i++)
                {
                    int y = i*58;
                    if (y + 58 < leftScroll.y || y > leftScroll.y + 305) continue;
                    var t = list[i]; bool active = picked.Contains(t);
                    var r = R(0,y,230,55);
                    bool over = r.Contains(Event.current.mousePosition);
                    if (active || over) Fill(r,active ? Active : Tile);
                    if (over) hovered = t.Blocked ? t.Conflict : t.Name + "  ·  " + t.Shader + "  ·  " + t.Surfaces.Count + " 槽";
                    if (Check(R(7,y,24,55),active,enable:!t.Blocked)) Pick(t,true);
                    var stagedHere = staged.Any(c => c.Target.Key == t.Key);
                    Label(R(32,y+2,195,25),(stagedHere ? "搭配 · " : "")+t.Part+"  /  "+t.Owner,active || stagedHere ? Mint : Text);
                    string suffix = t.Hidden > 0 ? "隐藏 " + t.Hidden : t.Surfaces.Count > 1 ? t.Surfaces.Count+" 槽" : "";
                    Label(R(32,y+26,suffix.Length>0 ? 137 : 194,24),t.Conflict ?? t.Name,t.Blocked ? Warn : Dim,small);
                    Label(R(171,y+26,53,24),suffix,Warn,small);
                    if (GUI.Button(R(31,y,198,55),GUIContent.none,GUIStyle.none)) Pick(t,Event.current.control);
                }
            }
            finally { GUI.EndScrollView(); }
            if (list.Length == 0) Label(R(33,224,228),targets.Count == 0 ? "工作区尚未选中对象" : "没有符合条件的材质", Dim);
            if (Button(R(28,501,151),"选同着色器",enable:first!=null,hint:"选择筛选结果中相同着色器的可编辑材质组"))
            {
                var matches = list.Where(t => !t.Blocked && t.Shader == first.Shader).ToList();
                if (matches.Count != 0) { preview.Clear(); picked.Clear(); picked.AddRange(matches); UpdateBaselines(); Changed(); }
            }
            if (Button(R(185,501,86),"清空选择")) { picked.Clear(); ResetEdits(); }
        }
    }
}

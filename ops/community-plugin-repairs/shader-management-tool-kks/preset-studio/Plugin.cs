using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using MaterialEditorAPI;
using UnityEngine;
using ME = MaterialEditorAPI.MaterialEditorPluginBase;

namespace Smt.Presets
{
    [BepInPlugin(Id, "SMT 材质预设", "1.0.0")]
    [BepInDependency("com.deathweasel.bepinex.materialeditor", "5.0")]
    [BepInDependency(SmtId)]
    [BepInProcess("CharaStudio.exe")]
    public sealed partial class Plugin : BaseUnityPlugin
    {
        const string Id = "kks.smt.presetstudio", SmtId = "org.bepinex.plugins.ShaderManagementTool";
        public static Plugin Instance { get; private set; }
        ConfigEntry<KeyboardShortcut> shortcut;
        Harmony hooks;
        IDisposable selection;
        string folder, key, info = "", error = "";
        float refreshAt;
        bool visible, pending, compare, all, pinned, collapsed, follow = true;
        Preview preview;
        Transactions history;
        List<Target> targets = new List<Target>();
        readonly List<Target> picked = new List<Target>();
        readonly List<Change> staged = new List<Change>();
        readonly List<Recipe> stock = Library.Builtins();
        List<Recipe> personal = new List<Recipe>();
        List<Change> plan = new List<Change>();
        string[] shaders, looks;
        string category, shaderOverride, chosen, density, saveName = "", query = "", propQuery = "", shaderQuery = "";
        int shelf;
        bool advanced, keepQueue = true, shaderPicker, saveBox, lookBox;
        Vector2 leftScroll, rightScroll, menuScroll;
        Target first => picked.FirstOrDefault();
        string shaderName => shaderOverride ?? first?.Shader;
        Material sample;
        Material lastMaterial;
        readonly Dictionary<string, Texture2D> thumbs = new Dictionary<string, Texture2D>();

        void Awake()
        {
            Instance = this;
            folder = Path.Combine(Paths.GameRootPath, "UserData", "ShaderManagementTool", "Presets");
            shortcut = Config.Bind("快捷键", "材质预设", new KeyboardShortcut(KeyCode.P, KeyCode.LeftControl, KeyCode.LeftShift));
            preview = new Preview(folder);
            history = new Transactions(folder);
            selection = MaterialEditorExtensionApi.RegisterSelectionHandler(Selected);
            hooks = new Harmony(Id);
            var method = AccessTools.Method(Chainloader.PluginInfos[SmtId].Instance.GetType(), "mainwindow");
            if (method != null) hooks.Patch(method, prefix: new HarmonyMethod(typeof(Plugin), nameof(Menu)));
        }

        static bool Menu(object __instance)
        {
            if (!GUILayout.Button("材质预设   Ctrl + Shift + P")) return true;
            var access = Traverse.Create(__instance);
            access.Field("mainwin").SetValue(false);
            access.Field("switchstate").SetValue(false);
            var screen = access.Field("myGO").GetValue<GameObject>();
            if (screen) Destroy(screen);
            Instance.Open();
            return false;
        }

        void Selected(MaterialEditorSelectionEventArgs args)
        {
            if (args.SelectionType != MaterialEditorSelectionType.Material || args.Action == MaterialEditorSelectionAction.Deselected) return;
            lastMaterial = args.Context?.Material;
            if (visible && follow && !pinned && !preview.Active && !pending && staged.Count == 0 && lastMaterial)
            {
                var next = targets.FirstOrDefault(t => !t.Blocked && t.Surfaces.Any(s => s.Material == lastMaterial));
                if (next != null && next != first) Pick(next, false);
            }
        }

        void LoadLibrary()
        {
            personal = Library.Load(folder, out var warning);
            looks = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.look").OrderByDescending(File.GetLastWriteTimeUtc).ToArray() : Array.Empty<string>();
            if (!string.IsNullOrEmpty(warning)) { error = warning.Split('\n')[0]; Logger.LogWarning(warning); }
        }

        public void Open()
        {
            if (visible) { collapsed = false; return; }
            visible = true;
            try
            {
                shaders = ME.LoadedShaders.Where(p => p.Value?.Shader != null && p.Key == p.Value.Shader.name)
                    .Select(p => p.Key).OrderBy(p => p).ToArray();
                Rescan(false);
                LoadLibrary();
            }
            catch (Exception e) { Problem(e); }
        }

        public void Close()
        {
            visible = false;
            pending = compare = pinned = all = false;
            preview?.Clear();
            if (sample) Destroy(sample);
            sample = null;
            targets.Clear(); picked.Clear(); staged.Clear(); plan.Clear(); rows.Clear();
            Dismiss();
            query = "";
        }
        void OnDisable() => Close();
        void OnDestroy()
        {
            Close();
            history?.Dispose(); selection?.Dispose(); hooks?.UnpatchSelf();
            foreach (var texture in thumbs.Values) if (texture) Destroy(texture);
            if (Instance == this) Instance = null;
        }
        void Problem(Exception e)
        {
            preview.Clear(); pending = false;
            error = e.Message;
            if (!(e is InvalidOperationException) && !(e is InvalidDataException)) Logger.LogWarning(e);
        }
        void Update()
        {
            if (shortcut.Value.IsDown()) { if (visible) Close(); else Open(); }
            if (!visible) return;
            try
            {
                if (Time.unscaledTime >= refreshAt)
                {
                    refreshAt = Time.unscaledTime + .35f;
                    var now = Targets.SelectionKey();
                    if (key != now && (!(all || pinned) || now.Replace('+', '|') != key?.Replace('+', '|')))
                    {
                        pinned = false;
                        Rescan(false); info = "选区或穿搭已变化，已刷新材质";
                    }
                }
                if (compare && !Input.GetMouseButton(0)) { compare = false; pending = true; }
                if (pending && !compare) RefreshPreview();
            }
            catch (Exception e) { Problem(e); }
        }
        void Rescan(bool keep)
        {
            preview.Clear(); staged.Clear();
            var ids = keep ? picked.Select(t => t.Key).ToArray() : Array.Empty<string>();
            key = Targets.SelectionKey();
            targets = Targets.Scan(all || pinned).Where(t => !pinned || targets.Any(old => old.Id == t.Id))
                .OrderBy(t => t.Blocked).ThenBy(t => t.Hidden == t.Surfaces.Count)
                .ThenByDescending(t => t.Surfaces.Any(s => s.Material == lastMaterial))
                .ThenByDescending(t => stock.Any(r => r.Shader == t.Shader)).ThenBy(t => t.Id).ToList();
            picked.Clear();
            picked.AddRange(targets.Where(t => ids.Contains(t.Key) && !t.Blocked));
            if (picked.Count == 0 && targets.FirstOrDefault(t => !t.Blocked) is Target next) picked.Add(next);
            if (!keep) { query = ""; leftScroll = Vector2.zero; }
            ResetEdits();
        }
        void Pick(Target target, bool multi)
        {
            if (target.Blocked) { error = target.Conflict; return; }
            preview.Clear();
            bool sameShader = first != null && target.Shader == first.Shader;
            if (multi && !sameShader && first != null) { error = "跨着色器请先加入搭配，再选下一组。"; return; }
            if (multi && picked.Contains(target)) picked.Remove(target);
            else { if (!multi) picked.Clear(); picked.Add(target); }
            if (sameShader && multi && picked.Count > 0) { UpdateBaselines(); Changed(); }
            else ResetEdits();
        }
        void Changed()
        {
            info = error = ""; pending = true;
        }
        void ResetEdits(string swap = null)
        {
            preview.Clear(); plan.Clear();
            shaderOverride = swap == first?.Shader ? null : swap;
            keepQueue = true;
            Dismiss();
            advanced = false;
            chosen = density = propQuery = shaderQuery = "";
            shelf = 0;
            rightScroll = menuScroll = Vector2.zero;
            if (sample) Destroy(sample);
            sample = null; rows.Clear();
            if (first != null)
            {
                sample = new Material(first.First) { hideFlags = HideFlags.HideAndDontSave };
                Preview.Switch(sample, shaderOverride, keepQueue);
                category = Targets.Suggest(new Target { Shader = shaderName });
                BuildRows();
            }
            else category = "衣料";
            Changed();
        }
        void RefreshPreview()
        {
            pending = false;
            plan = new List<Change>(staged);
            var edits = Edits();
            if (edits.Count != 0 || shaderOverride != null)
                foreach (var t in picked)
                {
                    plan.RemoveAll(c => c.Target.Key == t.Key);
                    plan.Add(new Change { Target = t, NewShader = shaderOverride, KeepQueue = keepQueue, Edits = edits });
                }
            if (plan.Count == 0) preview.Clear();
            else preview.Show(plan);
        }
        void ApplyPlan(bool undo)
        {
            if (!undo && pending) RefreshPreview();
            preview.Clear();
            string result = undo ? history.Undo() : history.Apply(plan);
            Rescan(true); info = result;
        }
    }
}

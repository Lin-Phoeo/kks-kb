using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MaterialEditorAPI;
using UnityEngine;

namespace Smt.Presets
{
    public sealed class Transactions : IDisposable
    {
        private readonly string directory;
        private List<TxSnapshot> undo;
        public bool CanUndo => undo != null;

        public Transactions(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory)) throw new InvalidOperationException("请指定预设目录。");
            try { this.directory = Path.GetFullPath(directory); }
            catch (Exception ex) { throw new InvalidOperationException("预设目录无效。", ex); }
        }

        public static void Validate(Change change)
        {
            try
            {
                TxValidation.Check(change);
            }
            catch (Exception ex) { throw new InvalidOperationException("无法预览。" + ex.Message, ex); }
        }

        public string Apply(List<Change> changes)
        {
            var before = new List<TxSnapshot>();
            int started = 0;
            try
            {
                if (changes == null || changes.Count == 0) throw new InvalidOperationException("请选择材质和修改项。");
                var current = TxValidation.Current();
                var groups = new HashSet<string>();
                var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                var plans = new List<Change>();
                foreach (var change in changes)
                {
                    var target = TxValidation.Check(change, current);
                    if (!groups.Add(target.Key)) throw new InvalidOperationException($"{target.Name} 重复选中了同一材质组。");
                    var plan = new Change
                    {
                        Target = target, KeepQueue = change.KeepQueue,
                        NewShader = change.NewShader == target.Shader ? null : change.NewShader,
                        Edits = change.Edits.Select(edit => edit.Copy()).ToList()
                    };
                    foreach (var edit in plan.Edits.Where(e => e.Kind == ValueKind.Texture))
                        if (!files.ContainsKey(edit.File)) files.Add(edit.File, TxValidation.ReadImage(directory, edit.File));
                    if (!string.IsNullOrEmpty(plan.NewShader) || plan.Edits.Count != 0) plans.Add(plan);
                }
                if (plans.Count == 0) return "着色器相同，无需修改。";

                // ME 对物件、衣服等使用 renderer.materials。让它先实例化，再按原槽取回真正的写入对象。
                var bound = new HashSet<Renderer>();
                foreach (var plan in plans)
                    foreach (var surface in plan.Target.Surfaces)
                        if (bound.Add(surface.Renderer)) MaterialAPI.GetMaterials(plan.Target.Root, surface.Renderer).ToArray();
                foreach (var plan in plans)
                {
                    TxValidation.Bind(plan.Target);
                    before.Add(TxSnapshot.Capture(plan));
                }
                foreach (var snapshot in before)
                {
                    started++;
                    snapshot.Apply(files);
                }
                var result = $"已应用 {before.Count} 组材质，共 {plans.Sum(p => p.Target.Surfaces.Count)} 个槽位。";
                Release(undo);
                undo = before;
                return result;
            }
            catch (Exception ex)
            {
                var failure = Rollback("应用", ex, before, started);
                Release(before);
                throw failure;
            }
        }

        public string Undo()
        {
            if (!CanUndo) throw new InvalidOperationException("没有可撤销的修改。");
            var after = new List<TxSnapshot>();
            int started = 0;
            try
            {
                var current = TxValidation.Current();
                foreach (var snapshot in undo)
                {
                    snapshot.CheckUndo(current);
                    after.Add(TxSnapshot.Capture(snapshot.Plan));
                }
                foreach (var snapshot in undo)
                {
                    started++;
                    snapshot.Restore();
                }
                var result = $"已撤销 {undo.Count} 组材质，恢复了原有 ME 覆盖。";
                Dispose();
                return result;
            }
            catch (Exception ex) { throw Rollback("撤销", ex, after, started); }
            finally { Release(after); }
        }

        private static InvalidOperationException Rollback(string action, Exception error, List<TxSnapshot> backups, int started)
        {
            var failures = new List<string>();
            for (int i = started - 1; i >= 0; i--)
            {
                try { backups[i].Restore(); }
                catch (Exception ex) { failures.Add(backups[i].Plan.Target.Name + " " + ex.Message); }
            }
            string result = failures.Count > 0 ? "部分回滚失败，请检查「" + string.Join("、", failures) + "」。"
                : started > 0 ? "已回滚本次修改。" : "";
            return new InvalidOperationException(action + "失败。" + error.Message + result, error);
        }

        private static void Release(List<TxSnapshot> snapshots)
        {
            if (snapshots != null) foreach (var snapshot in snapshots) snapshot.Dispose();
        }

        public void Dispose()
        {
            Release(undo);
            undo = null;
        }
    }
}

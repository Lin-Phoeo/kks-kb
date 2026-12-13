using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using MaterialEditorAPI;
using UnityEngine;

namespace Smt.Presets
{
    internal sealed class TxSnapshot : IDisposable
    {
        internal readonly Change Plan;
        private readonly TxEditor editor;
        private readonly TxOverrides before;
        private TxOverrides after;
        private readonly List<SlotState> slots = new List<SlotState>();
        private readonly Dictionary<Edit, object> written = new Dictionary<Edit, object>();
        private Target Target => Plan.Target;
        private bool Swap => !string.IsNullOrEmpty(Plan.NewShader);

        private TxSnapshot(Change plan)
        {
            Plan = plan;
            editor = new TxEditor(Target);
            before = new TxOverrides(editor.Controller);
        }

        internal static TxSnapshot Capture(Change plan)
        {
            var snapshot = new TxSnapshot(plan);
            try
            {
                snapshot.before.Capture(plan);
                foreach (var material in plan.Target.Surfaces.Select(s => s.Material).Distinct())
                    snapshot.slots.Add(new SlotState(material, plan.Edits, snapshot.Swap));
                return snapshot;
            }
            catch
            {
                snapshot.Dispose();
                throw;
            }
        }

        internal void Apply(Dictionary<string, byte[]> files)
        {
            int queue = Target.First.renderQueue;
            if (Swap) editor.ChangeShader(Plan.NewShader);
            foreach (var edit in Plan.Edits)
            {
                var current = TxValidation.Uniform(Target, edit);
                object value = edit.Kind == ValueKind.Texture ? files[edit.File] : TxValues.Evaluate(edit, current);
                Write(edit, current, value);
            }
            if (Swap && Plan.Edits.All(e => e.Kind != ValueKind.Queue))
            {
                // ME 会为眼部保留原队列及其覆盖。关闭保留时以新着色器的 XML 或默认队列为准。
                int requested = Plan.KeepQueue ? queue : MaterialEditorPluginBase.LoadedShaders[Plan.NewShader].RenderQueue ?? -1;
                int effective = requested == -1 ? Target.First.shader.renderQueue : requested;
                if (Plan.KeepQueue || editor.Read(TxValues.Queue, false) != null || Target.First.renderQueue != effective)
                    Write(TxValues.Queue, Target.First.renderQueue, requested);
                else written.Add(TxValues.Queue, effective);
            }

            CheckValues();
            after = new TxOverrides(editor.Controller);
            after.Capture(Plan);
            foreach (var slot in slots) slot.MarkApplied();
        }

        private void Write(Edit edit, object current, object requested)
        {
            bool texture = edit.Kind == ValueKind.Texture;
            object original = texture ? null : editor.Read(edit, true);
            if (Swap && !texture)
            {
                object baseline = edit.Kind == ValueKind.Queue
                    ? MaterialEditorPluginBase.LoadedShaders[Plan.NewShader].RenderQueue ?? Target.First.shader.renderQueue
                    : current;
                before.RebaseOriginal(edit, baseline);
                original = editor.Read(edit, true);
            }
            editor.ClearOppositeValueKind(edit);
            editor.Set(edit, requested);
            object saved = editor.Read(edit, false);
            object expected = requested;
            if (texture)
            {
                before.VerifyTexture(edit.Name, (byte[])requested);
                var image = (Texture)saved;
                if (image == null) throw new InvalidOperationException($"{Target.Name} 的 {edit.Name} 未写入 ME 贴图。");
                // ME 保存原图，在材质上使用转换后的法线图。
                if (image != Target.First.GetTexture("_" + edit.Name))
                    MaterialEditorPluginBase.Instance.ConvertNormalMap(ref image, edit.Name);
                expected = image;
            }
            else
            {
                // ME 的浮点存档是 InvariantCulture 字符串，精度可能小于 Unity 的实值。
                object stored = requested is float f ? float.Parse(f.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) : requested;
                bool reset = saved == null && (Equals(original, stored) ||
                    (original == null && (edit.Kind == ValueKind.Vector || edit.Kind == ValueKind.Queue) && Equals(current, stored)));
                if (!reset && !Equals(saved, stored))
                    throw new InvalidOperationException($"{Target.Name} 的 {edit.Name} 与 ME 读回值不符。");
                if (edit.Kind == ValueKind.Queue && (int)requested == -1) expected = Target.First.shader.renderQueue;
            }
            written.Add(edit, expected);
        }

        private void CheckValues()
        {
            foreach (var s in Target.Surfaces)
            {
                if (s.Renderer == null || s.Renderer.sharedMaterials[s.Index] != s.Material || s.Material == null ||
                    s.Material.shader == null || s.Material.shader.name != (Swap ? Plan.NewShader : Target.Shader))
                    throw new InvalidOperationException($"{Target.Name} 的着色器或材质槽已变化。");
                foreach (var pair in written)
                {
                    var actual = TxValues.Read(s.Material, pair.Key);
                    if (!TxValues.MatchesActual(actual, pair.Value))
                        throw new InvalidOperationException($"{Target.Name} 的 {pair.Key.Name} 与应用值不符。目标 {TxValues.Describe(pair.Value)}，读回 {TxValues.Describe(actual)}。");
                }
            }
        }

        internal void CheckUndo(Dictionary<string, Target> current)
        {
            TxValidation.Match(Target, current, Swap ? Plan.NewShader : Target.Shader);
            if (!ReferenceEquals(new TxEditor(Target).Controller, editor.Controller))
                throw new InvalidOperationException($"{Target.Name} 的 ME 控制器已更换。");
            CheckValues();
            after.Verify();
            foreach (var slot in slots) slot.CheckUndo();
        }

        internal void Restore()
        {
            var errors = new List<Exception>();
            try { before.Restore(); }
            catch (Exception ex) { errors.Add(ex); }
            foreach (var slot in slots)
            {
                try { slot.Restore(); }
                catch (Exception ex) { errors.Add(ex); }
            }
            if (errors.Count != 0) throw new AggregateException($"{Target.Name} 恢复失败。", errors);
        }

        public void Dispose()
        {
            foreach (var slot in slots) slot.Dispose();
            before.Dispose();
            after?.Dispose();
        }

        private sealed class SlotState : IDisposable
        {
            // renderQueue 读出的是生效值。原来跟随 Shader 默认值的材质要恢复为 -1。
            private static readonly PropertyInfo RawQueue = typeof(Material).GetProperty("rawRenderQueue",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            private readonly Material material, copy;
            private readonly Dictionary<Edit, object> values;
            private readonly int? rawQueue;
            private int appliedCrc;

            internal SlotState(Material material, List<Edit> edits, bool swap)
            {
                this.material = material;
                if (swap || edits.Any(e => e.Kind == ValueKind.Queue))
                    rawQueue = (int?)RawQueue?.GetValue(material) ?? material.renderQueue;
                if (swap) copy = new Material(material) { hideFlags = HideFlags.HideAndDontSave };
                else values = edits.ToDictionary(e => e, e => TxValues.Read(material, e));
            }

            internal void MarkApplied()
            {
                if (copy != null) appliedCrc = material.ComputeCRC();
            }

            internal void CheckUndo()
            {
                if (copy != null && material.ComputeCRC() != appliedCrc)
                    throw new InvalidOperationException($"{material.name} 在换着色器后又有修改，请检查材质。");
            }

            internal void Restore()
            {
                if (material == null) throw new InvalidOperationException("材质已销毁。");
                if (copy != null)
                {
                    material.shader = copy.shader;
                    material.CopyPropertiesFromMaterial(copy);
                    material.shaderKeywords = copy.shaderKeywords;
                }
                else foreach (var pair in values) TxValues.Restore(material, pair.Key, pair.Value);
                if (rawQueue.HasValue) material.renderQueue = rawQueue.Value;
                if (copy != null ? material.shader != copy.shader || material.renderQueue != copy.renderQueue || material.ComputeCRC() != copy.ComputeCRC()
                    : values.Any(p => !TxValues.MatchesActual(TxValues.Read(material, p.Key), p.Value)))
                    throw new InvalidOperationException($"{material.name} 的材质恢复读回不符。");
            }

            public void Dispose()
            {
                if (copy != null) UnityEngine.Object.Destroy(copy);
            }
        }
    }
}

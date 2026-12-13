using System;
using KK_Plugins.MaterialEditor;
using MaterialEditorAPI;
using UnityEngine;

namespace Smt.Presets
{
    // 一个控制器和一个 ME 保存键对应一组槽。角色的部位索引和场景物件的 ID 不能混用。
    internal sealed class TxEditor
    {
        private readonly Target target;
        private readonly SceneController scene;
        private readonly MaterialEditorCharaController character;
        internal object Controller => target.IsItem ? (object)scene : character;

        internal TxEditor(Target target)
        {
            this.target = target;
            if (target.IsItem) scene = MEStudio.GetSceneController();
            else character = MaterialEditorPlugin.GetCharaController(target.Character);
            if (target.IsItem ? scene == null : character == null)
                throw new InvalidOperationException($"{target.Name} 的 ME 控制器尚未就绪。");
        }

        internal void ChangeShader(string shader)
        {
            var t = target;
            var m = t.First;
            string original = t.IsItem ? scene.GetMaterialShaderOriginal(t.Id, m)
                : character.GetMaterialShaderOriginal(t.Slot, t.Kind, m, t.Root);
            if (t.IsItem) scene.SetMaterialShader(t.Id, m, shader);
            else character.SetMaterialShader(t.Slot, t.Kind, m, shader, t.Root);
            string saved = t.IsItem ? scene.GetMaterialShader(t.Id, m)
                : character.GetMaterialShader(t.Slot, t.Kind, m, t.Root);
            if (saved != shader && !(saved == null && original == shader))
                throw new InvalidOperationException($"{t.Name} 的 ME 着色器记录与「{shader}」不符。");
            var loaded = MaterialEditorPluginBase.LoadedShaders[shader].Shader;
            foreach (var surface in t.Surfaces)
                if (surface.Material.shader != loaded || surface.Material.shader.name != shader)
                    throw new InvalidOperationException($"{t.Name} 有材质槽未切换至「{shader}」。");
        }

        internal void Set(Edit edit, object value)
        {
            var t = target;
            var m = t.First;
            string name = edit.Name;
            if (t.IsItem)
            {
                switch (edit.Kind)
                {
                    case ValueKind.Float: scene.SetMaterialFloatProperty(t.Id, m, name, (float)value); break;
                    case ValueKind.Color: scene.SetMaterialColorProperty(t.Id, m, name, (Color)value); break;
                    case ValueKind.Vector: scene.SetMaterialVectorProperty(t.Id, m, name, (Vector4)value); break;
                    case ValueKind.Keyword: scene.SetMaterialKeywordProperty(t.Id, m, name, (bool)value); break;
                    case ValueKind.Queue: scene.SetMaterialShaderRenderQueue(t.Id, m, (int)value); break;
                    case ValueKind.Texture: scene.SetMaterialTexture(t.Id, m, name, (byte[])value); break;
                    case ValueKind.Offset: scene.SetMaterialTextureOffset(t.Id, m, name, (Vector2)value); break;
                    case ValueKind.Scale: scene.SetMaterialTextureScale(t.Id, m, name, (Vector2)value); break;
                }
            }
            else
            {
                switch (edit.Kind)
                {
                    case ValueKind.Float: character.SetMaterialFloatProperty(t.Slot, t.Kind, m, name, (float)value, t.Root); break;
                    case ValueKind.Color: character.SetMaterialColorProperty(t.Slot, t.Kind, m, name, (Color)value, t.Root); break;
                    case ValueKind.Vector: character.SetMaterialVectorProperty(t.Slot, t.Kind, m, name, (Vector4)value, t.Root); break;
                    case ValueKind.Keyword: character.SetMaterialKeywordProperty(t.Slot, t.Kind, m, name, (bool)value, t.Root); break;
                    case ValueKind.Queue: character.SetMaterialShaderRenderQueue(t.Slot, t.Kind, m, (int)value, t.Root); break;
                    case ValueKind.Texture: character.SetMaterialTexture(t.Slot, t.Kind, m, name, (byte[])value, t.Root); break;
                    case ValueKind.Offset: character.SetMaterialTextureOffset(t.Slot, t.Kind, m, name, (Vector2)value, t.Root); break;
                    case ValueKind.Scale: character.SetMaterialTextureScale(t.Slot, t.Kind, m, name, (Vector2)value, t.Root); break;
                }
            }
        }

        internal void ClearOppositeValueKind(Edit edit)
        {
            if (edit.Kind != ValueKind.Color && edit.Kind != ValueKind.Vector) return;
            var t = target;
            var m = t.First;
            if (t.IsItem)
            {
                if (edit.Kind == ValueKind.Color) scene.RemoveMaterialVectorProperty(t.Id, m, edit.Name, false);
                else scene.RemoveMaterialColorProperty(t.Id, m, edit.Name, false);
            }
            else if (edit.Kind == ValueKind.Color)
                character.RemoveMaterialVectorProperty(t.Slot, t.Kind, m, edit.Name, t.Root, false);
            else
                character.RemoveMaterialColorProperty(t.Slot, t.Kind, m, edit.Name, t.Root, false);
        }

        // 设回 Original 时 ME 会移除覆盖。调用者须在写入前读 Original，之后才可判断 null 是否正确。
        internal object Read(Edit edit, bool original)
        {
            var t = target;
            var m = t.First;
            var n = edit.Name;
            if (t.IsItem)
            {
                switch (edit.Kind)
                {
                    case ValueKind.Float: return original ? scene.GetMaterialFloatPropertyValueOriginal(t.Id, m, n) : scene.GetMaterialFloatPropertyValue(t.Id, m, n);
                    case ValueKind.Color: return original ? scene.GetMaterialColorPropertyValueOriginal(t.Id, m, n) : scene.GetMaterialColorPropertyValue(t.Id, m, n);
                    case ValueKind.Vector: return original ? scene.GetMaterialVectorPropertyValueOriginal(t.Id, m, n) : scene.GetMaterialVectorPropertyValue(t.Id, m, n);
                    case ValueKind.Keyword: return original ? scene.GetMaterialKeywordPropertyValueOriginal(t.Id, m, n) : scene.GetMaterialKeywordPropertyValue(t.Id, m, n);
                    case ValueKind.Queue: return original ? scene.GetMaterialShaderRenderQueueOriginal(t.Id, m) : scene.GetMaterialShaderRenderQueue(t.Id, m);
                    case ValueKind.Texture: return scene.GetMaterialTexture(t.Id, m, n);
                    case ValueKind.Offset: return original ? scene.GetMaterialTextureOffsetOriginal(t.Id, m, n) : scene.GetMaterialTextureOffset(t.Id, m, n);
                    case ValueKind.Scale: return original ? scene.GetMaterialTextureScaleOriginal(t.Id, m, n) : scene.GetMaterialTextureScale(t.Id, m, n);
                }
            }
            var c = character;
            int slot = t.Slot;
            var type = t.Kind;
            var root = t.Root;
            switch (edit.Kind)
            {
                case ValueKind.Float: return original ? c.GetMaterialFloatPropertyValueOriginal(slot, type, m, n, root) : c.GetMaterialFloatPropertyValue(slot, type, m, n, root);
                case ValueKind.Color: return original ? c.GetMaterialColorPropertyValueOriginal(slot, type, m, n, root) : c.GetMaterialColorPropertyValue(slot, type, m, n, root);
                case ValueKind.Vector: return original ? c.GetMaterialVectorPropertyValueOriginal(slot, type, m, n, root) : c.GetMaterialVectorPropertyValue(slot, type, m, n, root);
                case ValueKind.Keyword: return original ? c.GetMaterialKeywordPropertyValueOriginal(slot, type, m, n, root) : c.GetMaterialKeywordPropertyValue(slot, type, m, n, root);
                case ValueKind.Queue: return original ? c.GetMaterialShaderRenderQueueOriginal(slot, type, m, root) : c.GetMaterialShaderRenderQueue(slot, type, m, root);
                case ValueKind.Texture: return c.GetMaterialTexture(slot, type, m, n, root);
                case ValueKind.Offset: return original ? c.GetMaterialTextureOffsetOriginal(slot, type, m, n, root) : c.GetMaterialTextureOffset(slot, type, m, n, root);
                case ValueKind.Scale: return original ? c.GetMaterialTextureScaleOriginal(slot, type, m, n, root) : c.GetMaterialTextureScale(slot, type, m, n, root);
                default: throw new InvalidOperationException("ME 无法读取该属性类型。");
            }
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using Studio;
using UnityEngine;

[BepInPlugin("codex.shader-management-tool.runtime-harness", "Codex Shader Management Tool Runtime Harness", "1.0.0")]
[BepInProcess("CharaStudio.exe")]
public sealed class RuntimeHarness : BaseUnityPlugin
{
    private const string PluginGuid = "org.bepinex.plugins.ShaderManagementTool";
    private static readonly BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private static readonly BindingFlags StaticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    private string _requestPath;
    private string _resultPath;
    private string _runtime;
    private bool _ran;

    private void Awake()
    {
        _runtime = Environment.GetEnvironmentVariable("KKS_SMT_ACCEPTANCE_DIR");
        if (string.IsNullOrWhiteSpace(_runtime)) { enabled = false; return; }
        _runtime = Path.GetFullPath(_runtime);
        _requestPath = Path.Combine(_runtime, "request.txt");
        _resultPath = Path.Combine(_runtime, "result.json");
        if (!File.Exists(_requestPath) || File.Exists(_resultPath)) { enabled = false; return; }
        Application.runInBackground = true;
        Logger.LogInfo("SMT acceptance armed for this process.");
    }

    private void Update()
    {
        if (_ran || !File.Exists(_requestPath)) return;
        if (Studio.Studio.Instance == null || Studio.Studio.Instance.dicObjectCtrl == null || !Chainloader.PluginInfos.ContainsKey(PluginGuid)) return;
        _ran = true;
        var report = new Dictionary<string, object>
        {
            ["schemaVersion"] = 1,
            ["scope"] = "explicitly armed Studio session; temporary default character; scene/card not saved; preset restored",
            ["sceneOrCardSaved"] = false,
            ["processId"] = System.Diagnostics.Process.GetCurrentProcess().Id,
            ["startedUtc"] = DateTime.UtcNow.ToString("o"),
            ["status"] = "running"
        };
        object smt = null;
        Type smtType = null;
        object copyData = null;
        Material testMaterial = null;
        Shader oldShader = null;
        Color oldColor = default(Color);
        string floatProperty = null;
        float oldFloat = 0f;
        int oldQueue = 0;
        byte[] originalPreset = null;
        bool presetWasWritten = false;
        bool materialCaptured = false;
        string stage = "validate-request-and-baselines";
        FieldInfo selectedStateField = null;
        object selectedStateBefore = null;
        TreeNodeObject[] originalSelection = null;
        var presetPath = Path.Combine(Paths.GameRootPath, "BepInEx", "plugins", "ShaderManagementTool.sav");
        var baselinePath = Path.Combine(_runtime, "preset-before.bin");
        try
        {
            var request = File.ReadAllLines(_requestPath);
            if (request.Length < 2) throw new InvalidDataException("Probe request must contain candidate and preset hashes.");
            var expectedCandidate = request[0].Trim().TrimStart('\uFEFF');
            var expectedPreset = request[1].Trim().TrimStart('\uFEFF');
            var candidatePath = Path.Combine(Paths.GameRootPath, "BepInEx", "plugins", "KKS_ShaderManagementTool.dll");
            var candidateHash = Hash(File.ReadAllBytes(candidatePath));
            originalPreset = File.ReadAllBytes(presetPath);
            var baseline = File.ReadAllBytes(baselinePath);
            if (!candidateHash.Equals(expectedCandidate, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Candidate SHA does not match request.");
            if (!Hash(originalPreset).Equals(expectedPreset, StringComparison.OrdinalIgnoreCase) || !originalPreset.SequenceEqual(baseline))
                throw new InvalidOperationException("Sandbox preset differs from its immutable baseline.");
            report["candidateSha256"] = candidateHash;

            stage = "resolve-plugin-and-jit";
            var plugin = Chainloader.PluginInfos[PluginGuid];
            smt = plugin.Instance;
            smtType = smt.GetType();
            report["loadedAssemblyPath"] = smtType.Assembly.Location;
            report["loadedModuleMvid"] = smtType.Module.ModuleVersionId.ToString();
            if (!string.Equals(Hash(File.ReadAllBytes(smtType.Assembly.Location)), expectedCandidate, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Loaded plugin assembly is not the requested candidate.");
            report["pluginVersion"] = plugin.Metadata.Version.ToString();
            report["pluginLoadedType"] = smtType.FullName;
            var jitMethods = new[] { "batchs", "itembatch", "loadw", "delw", "deletePreset", "setProperty", "readfile", "itemshaderchange", "selectParts", "HasPreset", "HasPresetIndex", "RestorePresetData" };
            foreach (var jitName in jitMethods) RuntimeHelpers.PrepareMethod(smtType.GetMethod(jitName, InstanceFlags).MethodHandle);
            report["selectPartsJit"] = "pass";
            report["jitMethods"] = jitMethods;

            stage = "initialize-presets";
            Invoke(smtType, smt, "init2");
            var saveData = Field(smtType, smt, "saveData");
            var presets = (IDictionary)Field(saveData.GetType(), saveData, "saveDic");
            var initialCount = presets.Count;
            report["baselinePresetCount"] = initialCount;
            var copyType = FindType("MaterialEditorAPI.CopyContainer");
            var editorBase = FindType("MaterialEditorAPI.MaterialEditorPluginBase");
            var clipboardField = editorBase.GetField("CopyData", StaticFlags);
            copyData = clipboardField.GetValue(null);
            ClearClipboard(copyData);
            const string indexSentinel = "SMT-r29-index-sentinel";
            presets[indexSentinel] = smtType.GetMethod("translation", InstanceFlags).Invoke(smt, new[] { copyData });
            var bounds = smtType.GetMethod("HasPresetIndex", InstanceFlags);
            var index = initialCount;
            report["presetIndexBounds"] = new Dictionary<string, bool>
            {
                ["validLastIndex"] = (bool)bounds.Invoke(smt, new object[] { index }),
                ["pastEnd"] = (bool)bounds.Invoke(smt, new object[] { presets.Count }),
                ["negative"] = (bool)bounds.Invoke(smt, new object[] { -1 })
            };
            presets.Remove(indexSentinel);

            stage = "add-temporary-character";
            if (Studio.Studio.Instance.dicObjectCtrl.Values.OfType<OCIChar>().Any() || Studio.Studio.Instance.dicObjectCtrl.Values.OfType<OCIItem>().Any())
                throw new InvalidOperationException("Acceptance requires a fresh Studio session without existing user characters or items.");
            originalSelection = Studio.Studio.Instance.treeNodeCtrl.selectNodes;
            var card = Path.Combine(Paths.GameRootPath, "DefaultData", "chara", "female", "純真無垢.png");
            var beforeKeys = new HashSet<int>(Studio.Studio.Instance.dicObjectCtrl.Keys);
            var added = AddObjectFemale.Add(card);
            if (added == null) throw new InvalidOperationException("Temporary default character was not added.");
            OCIChar target = null;
            foreach (var entry in Studio.Studio.Instance.dicObjectCtrl)
                if (!beforeKeys.Contains(entry.Key) && entry.Value is OCIChar character) { target = character; break; }
            if (target == null) throw new InvalidOperationException("Temporary OCIChar was not found.");

            stage = "select-temporary-material";
            Renderer renderer = null;
            foreach (var candidateRenderer in target.charInfo.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in candidateRenderer.sharedMaterials)
                {
                    if (material == null || !material.HasProperty("_Color")) continue;
                    var found = new[] { "Glossiness", "Metallic", "BumpScale", "Cutoff", "OcclusionStrength", "ShadowIntensity" }
                        .FirstOrDefault(propertyName => material.HasProperty("_" + propertyName));
                    if (found == null) continue;
                    renderer = candidateRenderer;
                    testMaterial = material;
                    floatProperty = found;
                    break;
                }
                if (testMaterial != null) break;
            }
            if (testMaterial == null) throw new InvalidOperationException("Temporary character has no material with _Color and a supported float property.");
            oldShader = testMaterial.shader;
            oldColor = testMaterial.GetColor("_Color");
            oldFloat = testMaterial.GetFloat("_" + floatProperty);
            oldQueue = testMaterial.renderQueue;
            materialCaptured = true;
            report["targetMaterial"] = new Dictionary<string, object>
            {
                ["renderer"] = renderer.name,
                ["material"] = testMaterial.name,
                ["shader"] = oldShader.name,
                ["floatProperty"] = floatProperty,
                ["beforeFloat"] = oldFloat,
                ["beforeColor"] = new[] { oldColor.r, oldColor.g, oldColor.b, oldColor.a }
            };

            stage = "serialize-synthetic-preset";
            ClearClipboard(copyData);
            var colorList = (IList)Field(copyType, copyData, "MaterialColorPropertyList");
            var floatList = (IList)Field(copyType, copyData, "MaterialFloatPropertyList");
            var shaderList = (IList)Field(copyType, copyData, "MaterialShaderList");
            var textureList = (IList)Field(copyType, copyData, "MaterialTexturePropertyList");
            var sampleColor = new Color(0.17f, 0.31f, 0.47f, 0.83f);
            var sampleFloat = oldFloat + 0.1375f;
            colorList.Add(Create(copyType.GetNestedType("MaterialColorProperty"), "Color", sampleColor));
            floatList.Add(Create(copyType.GetNestedType("MaterialFloatProperty"), floatProperty, sampleFloat));
            shaderList.Add(Create(copyType.GetNestedType("MaterialShader"), oldShader.name, null));
            textureList.Add(Create(copyType.GetNestedType("MaterialTextureProperty"), "MainTex", null));

            const string name = "SMT-acceptance-temporary";
            var translated = smtType.GetMethod("translation", InstanceFlags).Invoke(smt, new[] { copyData });
            presets[name] = translated;
            presetWasWritten = true;
            Invoke(smtType, smt, "writefile");
            Invoke(smtType, smt, "init2");
            saveData = Field(smtType, smt, "saveData");
            presets = (IDictionary)Field(saveData.GetType(), saveData, "saveDic");
            var saved = presets[name];
            report["serializedPreset"] = new Dictionary<string, object>
            {
                ["count"] = presets.Count,
                ["present"] = presets.Contains(name),
                ["properties"] = Counts(saved)
            };

            colorList = (IList)Field(copyType, copyData, "MaterialColorPropertyList");
            colorList.Add(Create(copyType.GetNestedType("MaterialColorProperty"), "StaleSentinel", sampleColor));
            smtType.GetMethod("setProperty", InstanceFlags).Invoke(smt, new object[] { name, true, true, false, false });
            report["colorShaderSelection"] = Counts(copyData);
            smtType.GetMethod("setProperty", InstanceFlags).Invoke(smt, new object[] { name, false, false, true, true });
            report["floatTextureSelection"] = Counts(copyData);
            smtType.GetMethod("setProperty", InstanceFlags).Invoke(smt, new object[] { name, false, false, false, false });
            report["emptySelection"] = Counts(copyData);

            stage = "all-property-selections";
            var combinations = new List<object>();
            var combinationsPassed = true;
            for (var mask = 0; mask < 16; mask++)
            {
                bool colorFlag = (mask & 1) != 0, shaderFlag = (mask & 2) != 0, floatFlag = (mask & 4) != 0, textureFlag = (mask & 8) != 0;
                smtType.GetMethod("setProperty", InstanceFlags).Invoke(smt, new object[] { name, colorFlag, shaderFlag, floatFlag, textureFlag });
                var actual = Counts(copyData);
                var passed = EqualCounts(actual, colorFlag ? 1 : 0, floatFlag ? 1 : 0, shaderFlag ? 1 : 0, textureFlag ? 1 : 0);
                combinationsPassed &= passed;
                combinations.Add(new Dictionary<string, object> { ["mask"] = mask, ["passed"] = passed, ["actual"] = actual });
            }
            report["allPropertySelections"] = combinations;
            smtType.GetMethod("setProperty", InstanceFlags).Invoke(smt, new object[] { "missing-preset", true, true, true, true });
            report["missingPresetCleared"] = EqualCounts(Counts(copyData), 0, 0, 0, 0);

            stage = "apply-material";
            smtType.GetMethod("setProperty", InstanceFlags).Invoke(smt, new object[] { name, true, true, true, false });
            var controllerType = FindType("KK_Plugins.MaterialEditor.MaterialEditorPlugin");
            var getController = controllerType.GetMethod("GetCharaController", StaticFlags);
            var controller = getController.Invoke(null, new object[] { target.charInfo });
            if (controller == null) throw new InvalidOperationException("Material Editor character controller was not found.");
            var objectType = FindType("KK_Plugins.MaterialEditor.MaterialEditorCharaController+ObjectType");
            var characterEnum = Enum.Parse(objectType, "Character");
            var paste = controller.GetType().GetMethod("MaterialPasteEdits", InstanceFlags);
            paste.Invoke(controller, new object[] { 0, characterEnum, testMaterial, renderer.gameObject, true });
            var actualColor = testMaterial.GetColor("_Color");
            var actualFloat = testMaterial.GetFloat("_" + floatProperty);
            var colorMatched = Math.Abs(actualColor.r - sampleColor.r) < 0.001f && Math.Abs(actualColor.g - sampleColor.g) < 0.001f
                && Math.Abs(actualColor.b - sampleColor.b) < 0.001f && Math.Abs(actualColor.a - sampleColor.a) < 0.001f;
            var floatMatched = Math.Abs(actualFloat - sampleFloat) < 0.001f;
            report["materialApplied"] = new Dictionary<string, object>
            {
                ["colorMatched"] = colorMatched,
                ["floatMatched"] = floatMatched,
                ["shaderUnchanged"] = testMaterial.shader == oldShader,
                ["actualFloat"] = actualFloat,
                ["expectedFloat"] = sampleFloat
            };

            stage = "mixed-selection-multiple-materials";
            var itemFlow = RunItemFlow(smt, smtType, copyData, target);
            report["itemBatchFlow"] = itemFlow;

            stage = "corrupt-preset-recovery";
            var dataBeforeCorruption = Field(smtType, smt, "saveData");
            var dictionaryBeforeCorruption = Field(dataBeforeCorruption.GetType(), dataBeforeCorruption, "saveDic");
            var countBeforeCorruption = ((IDictionary)dictionaryBeforeCorruption).Count;
            var sentinel = Encoding.ASCII.GetBytes("SMT-CORRUPT-PRESET-R31-ONLY");
            File.WriteAllBytes(presetPath, sentinel);
            Invoke(smtType, smt, "readfile");
            var dataAfterCorruption = Field(smtType, smt, "saveData");
            var dictionaryAfterCorruption = Field(dataAfterCorruption.GetType(), dataAfterCorruption, "saveDic");
            report["corruptPresetRecovery"] = new Dictionary<string, object>
            {
                ["sentinelPreserved"] = File.ReadAllBytes(presetPath).SequenceEqual(sentinel),
                ["saveDataReferenceRestored"] = ReferenceEquals(dataBeforeCorruption, dataAfterCorruption),
                ["dictionaryReferenceRestored"] = ReferenceEquals(dictionaryBeforeCorruption, dictionaryAfterCorruption),
                ["presetCountRestored"] = ((IDictionary)dictionaryAfterCorruption).Count == countBeforeCorruption
            };

            stage = "empty-item-selection";
            var studioApi = FindType("KKAPI.Studio.StudioAPI");
            var selectedObjects = (IEnumerable)studioApi.GetMethod("GetSelectedObjects", StaticFlags).Invoke(null, null);
            var selectedCount = selectedObjects.Cast<object>().Count();
            if (selectedCount != 0)
            {
                var clearSelection = Studio.Studio.Instance.treeNodeCtrl.GetType().GetMethod("SelectSingle", InstanceFlags);
                if (clearSelection == null) throw new MissingMethodException("Studio.TreeNodeCtrl", "SelectSingle");
                clearSelection.Invoke(Studio.Studio.Instance.treeNodeCtrl, new object[] { null, true, false });
                selectedObjects = (IEnumerable)studioApi.GetMethod("GetSelectedObjects", StaticFlags).Invoke(null, null);
                selectedCount = selectedObjects.Cast<object>().Count();
            }
            if (selectedCount != 0) throw new InvalidOperationException("Could not establish an empty Studio selection in the isolated scene.");
            selectedStateField = smtType.GetField("selected", InstanceFlags);
            if (selectedStateField == null) throw new MissingFieldException(smtType.FullName, "selected");
            selectedStateBefore = selectedStateField.GetValue(smt);
            selectedStateField.SetValue(smt, true);
            Invoke(smtType, smt, "itemshaderchange");
            selectedStateField.SetValue(smt, selectedStateBefore);
            report["emptyItemSelection"] = new Dictionary<string, object> { ["status"] = "pass", ["selectedObjects"] = 0, ["noException"] = true };

            var indexResult = (Dictionary<string, bool>)report["presetIndexBounds"];
            var indexOk = indexResult["validLastIndex"] && !indexResult["pastEnd"] && !indexResult["negative"];
            var colorShaderOk = EqualCounts(report["colorShaderSelection"], 1, 0, 1, 0);
            var floatTextureOk = EqualCounts(report["floatTextureSelection"], 0, 1, 0, 1);
            var emptyOk = EqualCounts(report["emptySelection"], 0, 0, 0, 0);
            var savedOk = EqualCounts(((Dictionary<string, object>)report["serializedPreset"])["properties"], 1, 1, 1, 1);
            var corruption = (Dictionary<string, object>)report["corruptPresetRecovery"];
            var corruptOk = (bool)corruption["sentinelPreserved"] && (bool)corruption["saveDataReferenceRestored"]
                && (bool)corruption["dictionaryReferenceRestored"] && (bool)corruption["presetCountRestored"];
            var emptyItemResult = (Dictionary<string, object>)report["emptyItemSelection"];
            var emptyItemOk = Equals(emptyItemResult["status"], "pass");
            report["status"] = indexOk && colorShaderOk && floatTextureOk && emptyOk && savedOk && colorMatched && floatMatched && combinationsPassed && (bool)report["missingPresetCleared"]
                && corruptOk && emptyItemOk && (bool)itemFlow["passed"] && testMaterial.shader == oldShader ? "pass" : "fail";
        }
        catch (Exception ex)
        {
            report["status"] = "error";
            report["stage"] = stage;
            report["error"] = ex.ToString();
        }
        finally
        {
            if (selectedStateField != null && smt != null)
            {
                try { selectedStateField.SetValue(smt, selectedStateBefore); }
                catch (Exception ex) { report["selectionRestoreError"] = ex.ToString(); }
            }
            if (originalSelection != null)
            {
                try { Studio.Studio.Instance.treeNodeCtrl.selectNodes = originalSelection; report["selectionRestored"] = true; }
                catch (Exception ex) { report["selectionRestored"] = false; report["selectionRestoreError"] = ex.ToString(); }
            }
            if (materialCaptured && testMaterial != null)
            {
                try
                {
                    testMaterial.shader = oldShader;
                    testMaterial.SetColor("_Color", oldColor);
                    testMaterial.SetFloat("_" + floatProperty, oldFloat);
                    testMaterial.renderQueue = oldQueue;
                    report["temporaryMaterialRestored"] = testMaterial.shader == oldShader
                        && Math.Abs(testMaterial.GetFloat("_" + floatProperty) - oldFloat) < 0.00001f && testMaterial.renderQueue == oldQueue
                        && testMaterial.GetColor("_Color") == oldColor;
                }
                catch (Exception ex) { report["temporaryMaterialRestored"] = false; report["materialRestoreError"] = ex.ToString(); }
            }
            if (copyData != null)
            {
                try { ClearClipboard(copyData); report["materialClipboardCleared"] = true; }
                catch (Exception ex) { report["materialClipboardCleared"] = false; report["clipboardRestoreError"] = ex.ToString(); }
            }
            if (presetWasWritten && originalPreset != null)
            {
                try
                {
                    File.WriteAllBytes(presetPath, originalPreset);
                    report["presetRestored"] = File.ReadAllBytes(presetPath).SequenceEqual(originalPreset);
                    report["presetRestoredSha256"] = Hash(File.ReadAllBytes(presetPath));
                    if (smt != null)
                    {
                        Invoke(smtType, smt, "init2");
                        var data = Field(smtType, smt, "saveData");
                        report["baselineReloaded"] = ((IDictionary)Field(data.GetType(), data, "saveDic")).Count == Convert.ToInt32(report["baselinePresetCount"]);
                    }
                }
                catch (Exception ex) { report["presetRestored"] = false; report["baselineReloaded"] = false; report["restoreError"] = ex.ToString(); }
            }
            foreach (var recovery in new[] { "temporaryMaterialRestored", "presetRestored", "baselineReloaded", "selectionRestored", "materialClipboardCleared" })
                if (report.ContainsKey(recovery) && Equals(report[recovery], false)) report["status"] = "recovery-failed";
            report["finishedUtc"] = DateTime.UtcNow.ToString("o");
            try { File.WriteAllText(_resultPath, ToJson(report)); }
            catch (Exception ex) { Logger.LogError("Could not write probe report: " + ex); }
            Application.Quit();
        }
    }

    private static Dictionary<string, object> RunItemFlow(object plugin, Type pluginType, object clipboard, OCIChar character)
    {
        var choice = (from itemGroup in Studio.Info.Instance.dicItemLoadInfo
                      where itemGroup.Key == 0
                      from category in itemGroup.Value
                      from entry in category.Value
                      orderby category.Key, entry.Key
                      select new { Group = itemGroup.Key, Category = category.Key, Id = entry.Key, Name = entry.Value.name }).First();
        var item = AddObjectItem.Add(choice.Group, choice.Category, choice.Id);
        if (item == null) throw new InvalidOperationException("Native item creation failed.");
        var folder = AddObjectFolder.Add();
        var editorBase = FindType("MaterialEditorAPI.MaterialEditorPluginBase");
        var shaders = (IDictionary)editorBase.GetField("LoadedShaders", StaticFlags).GetValue(null);
        var sourceShader = Shader.Find("Standard");
        var targetShader = shaders.Contains("Koikano/main_clothes_item")
            ? (Shader)Field(shaders["Koikano/main_clothes_item"], "Shader") : null;
        if (sourceShader == null || targetShader == null || !shaders.Contains("Standard"))
            throw new InvalidOperationException("Standard and Koikano/main_clothes_item shader providers must be loaded.");
        var renderer = item.objectItem.GetComponentsInChildren<Renderer>(true).First(r => r.sharedMaterials.Any(m => m != null));
        var first = new Material(sourceShader) { name = "SMT_Acceptance_First", renderQueue = 2451 };
        var second = new Material(sourceShader) { name = "SMT_Acceptance_Second", renderQueue = 2452 };
        first.SetColor("_Color", Color.red);
        second.SetColor("_Color", Color.blue);
        renderer.sharedMaterials = new[] { first, null, second };
        var inactiveItem = AddObjectItem.Add(choice.Group, choice.Category, choice.Id);
        var inactiveRenderer = inactiveItem.objectItem.GetComponentsInChildren<Renderer>(true).First(r => r.sharedMaterials.Any(m => m != null));
        inactiveRenderer.sharedMaterial = new Material(sourceShader) { name = "SMT_Acceptance_Inactive", renderQueue = 2453 };
        inactiveItem.objectItem.SetActive(false);

        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        texture.SetPixels(Enumerable.Repeat(new Color(0.2f, 0.6f, 0.8f, 1f), 4).ToArray());
        texture.Apply();
        var png = ImageConversion.EncodeToPNG(texture);
        ClearClipboard(clipboard);
        var copyType = clipboard.GetType();
        var color = new Color(0.27f, 0.49f, 0.71f, 1f);
        ((IList)Field(copyType, clipboard, "MaterialColorPropertyList")).Add(Create(copyType.GetNestedType("MaterialColorProperty"), "Color", color));
        ((IList)Field(copyType, clipboard, "MaterialShaderList")).Add(Create(copyType.GetNestedType("MaterialShader"), targetShader.name, null));
        ((IList)Field(copyType, clipboard, "MaterialTexturePropertyList")).Add(Create(copyType.GetNestedType("MaterialTextureProperty"), "MainTex", png));
        var saveData = Field(pluginType, plugin, "saveData");
        var presets = (IDictionary)Field(saveData.GetType(), saveData, "saveDic");
        const string name = "SMT-acceptance-item-preset";
        presets[name] = pluginType.GetMethod("translation", InstanceFlags).Invoke(plugin, new[] { clipboard });
        Invoke(pluginType, plugin, "writefile");
        Invoke(pluginType, plugin, "init2");
        pluginType.GetMethod("setProperty", InstanceFlags).Invoke(plugin, new object[] { name, true, true, false, true });
        pluginType.GetField("selected", InstanceFlags).SetValue(plugin, true);
        pluginType.GetField("usePreseti", InstanceFlags).SetValue(plugin, true);
        pluginType.GetField("excluderenQ", InstanceFlags).SetValue(plugin, true);
        Studio.Studio.Instance.treeNodeCtrl.selectNodes = new[] { item.treeNodeObject, inactiveItem.treeNodeObject, folder.treeNodeObject, character.treeNodeObject };
        var scene = FindType("KK_Plugins.MaterialEditor.MEStudio").GetMethod("GetSceneController", StaticFlags).Invoke(null, null);
        var sceneObject = (GameObject)scene.GetType().GetMethod("GetObjectByID", StaticFlags).Invoke(null, new object[] { item.objectInfo.dicKey });
        var api = FindType("MaterialEditorAPI.MaterialAPI");
        var matchedBefore = ((IEnumerable)api.GetMethod("GetObjectMaterials", StaticFlags).Invoke(null,
            new object[] { item.objectItem, "SMT_Acceptance_First" })).Cast<Material>().ToArray();
        var diagnostic = new Dictionary<string, object> { ["itemId"] = item.objectInfo.dicKey,
            ["sceneObjectSame"] = sceneObject == item.objectItem, ["matchingMaterialsBefore"] = matchedBefore.Length,
            ["beforeNames"] = renderer.sharedMaterials.Select(m => m == null ? "null" : m.name).ToArray(),
            ["beforeInstanceIds"] = renderer.sharedMaterials.Select(m => m == null ? 0 : m.GetInstanceID()).ToArray(),
            ["materialEditorAssembly"] = scene.GetType().Assembly.Location };
        var texPayload = (IList)Field(copyType, clipboard, "MaterialTexturePropertyList");
        diagnostic["clipboardTextureCount"] = texPayload.Count;
        diagnostic["clipboardTextureBytes"] = texPayload.Count == 0 ? 0 : ((byte[])Field(texPayload[0], "Data"))?.Length ?? 0;
        diagnostic["generatedPngBytes"] = png.Length;
        var definitions = (IDictionary)editorBase.GetField("XMLShaderProperties", StaticFlags).GetValue(null);
        var properties = definitions[targetShader.name] as IDictionary;
        diagnostic["texturePropertyType"] = properties != null && properties.Contains("MainTex") ? Field(properties["MainTex"], "Type").ToString() : "not-defined";
        Invoke(pluginType, plugin, "itemshaderchange");

        diagnostic["afterNames"] = renderer.sharedMaterials.Select(m => m == null ? "null" : m.name).ToArray();
        diagnostic["afterInstanceIds"] = renderer.sharedMaterials.Select(m => m == null ? 0 : m.GetInstanceID()).ToArray();
        var materials = new[] { renderer.sharedMaterials[0], renderer.sharedMaterials[2], inactiveRenderer.sharedMaterial };
        var checks = new List<object>();
        var passed = true;
        for (var i = 0; i < materials.Length; i++)
        {
            var material = materials[i];
            var actual = material.GetColor("_Color");
            var rawTexture = material.GetTexture("_MainTex");
            var tex = rawTexture;
            var textureMatched = false;
            float[] sampledPixel = null;
            if (tex != null)
            {
                var prior = RenderTexture.active;
                var rt = RenderTexture.GetTemporary(2, 2, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                var readback = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                try
                {
                    Graphics.Blit(tex, rt); RenderTexture.active = rt;
                    readback.ReadPixels(new Rect(0, 0, 2, 2), 0, 0); readback.Apply();
                    var pixels = readback.GetPixels();
                    sampledPixel = new[] { pixels[0].r, pixels[0].g, pixels[0].b, pixels[0].a };
                    textureMatched = pixels.All(p => p.b > p.g && p.g > p.r && p.a > 0.99f)
                        && pixels.All(p => Math.Abs(p.r - pixels[0].r) < 0.01f && Math.Abs(p.b - pixels[0].b) < 0.01f);
                }
                finally { RenderTexture.active = prior; RenderTexture.ReleaseTemporary(rt); UnityEngine.Object.Destroy(readback); }
            }
            var savedShader = scene.GetType().GetMethod("GetMaterialShader", InstanceFlags).Invoke(scene, new object[] { i == 2 ? inactiveItem.objectInfo.dicKey : item.objectInfo.dicKey, material });
            var savedQueue = scene.GetType().GetMethod("GetMaterialShaderRenderQueue", InstanceFlags).Invoke(scene, new object[] { i == 2 ? inactiveItem.objectInfo.dicKey : item.objectInfo.dicKey, material });
            var colorMatches = Math.Abs(actual.r - color.r) < 0.001f && Math.Abs(actual.g - color.g) < 0.001f && Math.Abs(actual.b - color.b) < 0.001f;
            var matches = material.shader.name == targetShader.name && colorMatches && textureMatched
                && material.renderQueue == 2451 + i && Equals(savedShader, targetShader.name) && Equals(savedQueue, 2451 + i);
            checks.Add(new Dictionary<string, object> { ["slot"] = i, ["passed"] = matches, ["shader"] = material.shader.name,
                ["colorMatched"] = colorMatches, ["renderQueue"] = material.renderQueue, ["texturePixelsMatched"] = textureMatched,
                ["materialEditorShaderRecord"] = savedShader, ["materialEditorQueueRecord"] = savedQueue, ["textureSize"] = tex == null ? null : new[] { tex.width, tex.height },
                ["textureSample"] = sampledPixel, ["textureType"] = rawTexture == null ? "null" : rawTexture.GetType().FullName,
                ["mainTexPropertyPresent"] = material.HasProperty("_MainTex") });
            passed &= matches;
        }
        pluginType.GetField("usePreseti", InstanceFlags).SetValue(plugin, false);
        pluginType.GetField("srcshader", InstanceFlags).SetValue(plugin, sourceShader);
        Invoke(pluginType, plugin, "itemshaderchange");
        var defaultRestore = materials.All(m => m.shader.name == sourceShader.name);
        UnityEngine.Object.Destroy(texture);
        return new Dictionary<string, object> { ["passed"] = passed && defaultRestore, ["nativeItem"] = choice.Name,
            ["selectedTypes"] = new[] { "item", "folder", "character" }, ["materials"] = checks,
            ["nullInputSlotDidNotThrow"] = true, ["nullSlotRemainsEmpty"] = renderer.sharedMaterials[1] == null, ["defaultShaderRestore"] = defaultRestore,
            ["diagnostic"] = diagnostic };
    }

    private static object Create(Type type, params object[] supplied)
    {
        foreach (var constructor in type.GetConstructors(InstanceFlags).OrderBy(c => c.GetParameters().Length))
        {
            var parameters = constructor.GetParameters();
            if (supplied.Length > parameters.Length) continue;
            var values = new object[parameters.Length];
            var compatible = true;
            for (var i = 0; i < supplied.Length; i++)
            {
                if (supplied[i] == null && parameters[i].ParameterType.IsValueType && Nullable.GetUnderlyingType(parameters[i].ParameterType) == null) { compatible = false; break; }
                values[i] = supplied[i];
            }
            for (var i = supplied.Length; i < parameters.Length; i++)
            {
                if (parameters[i].IsOptional) values[i] = parameters[i].DefaultValue;
                else if (parameters[i].ParameterType.IsValueType) values[i] = Activator.CreateInstance(parameters[i].ParameterType);
                else values[i] = null;
            }
            if (compatible) return constructor.Invoke(values);
        }
        throw new MissingMethodException("No compatible constructor for " + type.FullName);
    }

    private static Dictionary<string, int> Counts(object value)
    {
        var type = value.GetType();
        return new Dictionary<string, int>
        {
            ["color"] = ((ICollection)Field(type, value, "MaterialColorPropertyList")).Count,
            ["float"] = ((ICollection)Field(type, value, "MaterialFloatPropertyList")).Count,
            ["shader"] = ((ICollection)Field(type, value, "MaterialShaderList")).Count,
            ["texture"] = ((ICollection)Field(type, value, "MaterialTexturePropertyList")).Count
        };
    }

    private static bool EqualCounts(object value, int color, int floating, int shader, int texture)
    {
        var counts = value as Dictionary<string, int>;
        return counts != null && counts["color"] == color && counts["float"] == floating && counts["shader"] == shader && counts["texture"] == texture;
    }

    private static void ClearClipboard(object clipboard)
    {
        clipboard.GetType().GetMethod("ClearAll", InstanceFlags).Invoke(clipboard, null);
    }

    private static Type FindType(string name)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType(name, false);
            if (type != null) return type;
        }
        throw new TypeLoadException(name);
    }

    private static object Field(Type type, object instance, string name)
    {
        var field = type.GetField(name, InstanceFlags);
        if (field == null) throw new MissingFieldException(type.FullName, name);
        return field.GetValue(instance);
    }

    private static object Field(object instance, string name) => Field(instance.GetType(), instance, name);

    private static void Invoke(Type type, object instance, string method)
    {
        var target = type.GetMethod(method, InstanceFlags);
        if (target == null) throw new MissingMethodException(type.FullName, method);
        target.Invoke(instance, null);
    }

    private static string Hash(byte[] bytes)
    {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
    }

    private static string ToJson(object value)
    {
        if (value == null) return "null";
        if (value is string text) return "\"" + Escape(text) + "\"";
        if (value is bool boolean) return boolean ? "true" : "false";
        if (value is IDictionary dictionary)
        {
            var entries = new List<string>();
            foreach (DictionaryEntry entry in dictionary)
                entries.Add("\"" + Escape(Convert.ToString(entry.Key, CultureInfo.InvariantCulture)) + "\":" + ToJson(entry.Value));
            return "{" + string.Join(",", entries) + "}";
        }
        if (value is IEnumerable sequence)
        {
            var entries = new List<string>();
            foreach (var item in sequence) entries.Add(ToJson(item));
            return "[" + string.Join(",", entries) + "]";
        }
        if (value is IFormattable formattable) return formattable.ToString(null, CultureInfo.InvariantCulture);
        return "\"" + Escape(Convert.ToString(value, CultureInfo.InvariantCulture)) + "\"";
    }

    private static string Escape(string value)
    {
        var builder = new StringBuilder(value.Length + 8);
        foreach (var character in value)
        {
            switch (character)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (character < 0x20) builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    else builder.Append(character);
                    break;
            }
        }
        return builder.ToString();
    }
}

using System;
using System.Collections;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using BepInEx;
using BepInEx.Bootstrap;
using KksCaptionDemo;
using Studio;
using UnityEngine;

[BepInProcess("CharaStudio")]
[BepInPlugin("local.kks.workspacecaption", "KKS workspace caption sample", "1.0.0")]
[BepInDependency("iDeathHD.UnityHotReload", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class WorkspaceCaption : BaseUnityPlugin
{
    private const string ToolId = "iDeathHD.UnityHotReload";
    private enum Step { Off, Cold, B, C, NoSymbols }
    private Step step;
    private Caption caption;
    private OCIFolder folder;

    private IEnumerator Start()
    {
        while (!Singleton<Studio.Studio>.IsInstance() || Singleton<Studio.Studio>.Instance.treeNodeCtrl == null ||
               Singleton<Studio.Studio>.Instance.cameraCtrl == null)
            yield return null;
        yield return new WaitForSecondsRealtime(1f);
        if (Singleton<Studio.Studio>.Instance.dicObjectCtrl.Count != 0)
        {
            Logger.LogWarning("Open an empty test Studio on startup to run the caption sample.");
            yield break;
        }

        using (var original = File.OpenRead(typeof(Caption).Assembly.Location))
            CheckHash(original, BuildHashes.A);
        var first = Step.Cold;
        if (Chainloader.PluginInfos.ContainsKey(ToolId))
        {
            var tool = Chainloader.PluginInfos[ToolId];
            if (tool.Instance == null || tool.Metadata.Version.ToString() != "1.0.1")
                throw new InvalidDataException("The caption sample requires UnityHotReload 1.0.1.");
            using (var release = File.OpenRead(tool.Location))
                CheckHash(release, BuildHashes.Release);
            first = Step.B;
        }

        caption = new Caption();
        folder = AddObjectFolder.Add();
        Show("Studio A / 41");
        step = first;
    }

    private void Show(string expected)
    {
        folder.name = caption.Next();
        string actual = folder.treeNodeObject.textName;
        if (actual != expected)
            throw new InvalidOperationException("Expected " + expected + ", workspace reads " + actual);
        Logger.LogInfo(actual);
    }

    private void Update()
    {
        if (step == Step.Off || !Input.GetKeyUp(KeyCode.F2)) return;
        OnF2Released();
    }

    private void OnF2Released()
    {
        if (!Singleton<Studio.Studio>.IsInstance() || folder.treeNodeObject == null ||
            !Singleton<Studio.Studio>.Instance.dicObjectCtrl.TryGetValue(folder.objectInfo.dicKey, out var current) ||
            !ReferenceEquals(current, folder))
        {
            step = Step.Off;
            return;
        }
        try
        {
            switch (step)
            {
                case Step.Cold:
                    step = Step.Off;
                    Show("Studio A / 42");
                    break;
                case Step.B:
                    ReloadSample("B", BuildHashes.B, BuildHashes.BPdb);
                    Show("Studio B / 42");
                    step = Step.C;
                    break;
                case Step.C:
                    ReloadSample("C", BuildHashes.C, BuildHashes.CPdb);
                    Show("Studio C / 43");
                    step = Step.NoSymbols;
                    break;
                case Step.NoSymbols:
                    CheckMissingSymbols();
                    break;
            }
        }
        catch (Exception e)
        {
            Logger.LogError(e.GetType().FullName + ": " + e.Message);
        }
    }

    private void CheckMissingSymbols()
    {
        try
        {
            ReloadSample("NoSymbols", BuildHashes.NoSymbols, null);
        }
        catch (Exception e) when (e.GetType().FullName == "Mono.Cecil.Cil.SymbolsNotFoundException")
        {
            Logger.LogInfo(e.GetType().FullName);
            Show("Studio C / 44");
            return;
        }
        throw new InvalidOperationException("The build without symbols unexpectedly loaded.");
    }

    // Keep the optional tool reference out of the cold path's JIT compilation.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void ReloadSample(string revision, string dllHash, string pdbHash)
    {
        string dll = Path.Combine(Paths.GameRootPath, "KksWorkspaceCaption", revision, "KKS.CaptionDemo.dll");
        string pdb = Path.ChangeExtension(dll, ".pdb");
        if (pdbHash == null && (File.Exists(pdb) || File.Exists(dll + ".mdb")))
            throw new InvalidDataException("NoSymbols must contain just its DLL.");
        using (var image = File.OpenRead(dll))
        using (var symbols = pdbHash == null ? null : File.OpenRead(pdb))
        {
            CheckHash(image, dllHash);
            if (symbols != null) CheckHash(symbols, pdbHash);
            // FileShare.Read keeps the verified inputs in place during the path-based API call.
            step = Step.Off;
            UnityHotReloadNS.UnityHotReload.LoadNewAssemblyVersion(typeof(Caption).Assembly, dll);
        }
    }

    private static void CheckHash(Stream file, string expected)
    {
        using (var sha = SHA256.Create())
        {
            string actual = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("File differs from this sample build. Restore its original files.");
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using FireDrill.Platform.Mobile.Input;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARCore;
using UnityEngine.XR.Management;

namespace FireDrill.Platform.Mobile.Display.Editor
{
    /// <summary>Builds the wearable display check APK (com.firedrill.mobile.wearabletest → Builds/Mobile/WearableTest.apk):
    /// lens composite, UI texture, gaze choices, volume-key abort, lens calibration. Same pattern as BuildFloorProbe:
    /// ARCore loader, IL2CPP/ARM64, landscape and the built-in renderer are applied for the build only and always restored.
    /// Unity -batchmode -quit -projectPath unity -buildTarget Android
    ///   -executeMethod FireDrill.Platform.Mobile.Display.Editor.BuildWearableTest.Run</summary>
    public static class BuildWearableTest
    {
        public const string Output = "Builds/Mobile/WearableTest.apk";
        private const string Streaming = "Assets/StreamingAssets";
        private static readonly string[] ConfigFiles = { MobileConfigFiles.LensFile, MobileConfigFiles.InputFile, "runtime.json" };
        private static readonly string[] SettingsFiles =
        {
            "ProjectSettings/GraphicsSettings.asset", "ProjectSettings/QualitySettings.asset",
            "ProjectSettings/ProjectSettings.asset", "ProjectSettings/EditorBuildSettings.asset",
        };

        public static void Run()
        {
            const BuildTarget target = BuildTarget.Android;
            const BuildTargetGroup group = BuildTargetGroup.Android;
            var platform = NamedBuildTarget.Android;
            var id = PlayerSettings.GetApplicationIdentifier(platform);
            var oldProductName = PlayerSettings.productName; // launcher label, restored below
            var backend = PlayerSettings.GetScriptingBackend(platform);
            var arch = PlayerSettings.Android.targetArchitectures;
            var minSdk = PlayerSettings.Android.minSdkVersion;
            var orientation = PlayerSettings.defaultInterfaceOrientation;
            var apis = PlayerSettings.GetGraphicsAPIs(target);
            var autoApis = PlayerSettings.GetUseDefaultGraphicsAPIs(target);
            var graphics = GraphicsSettings.defaultRenderPipeline;
            var quality = QualitySettings.GetQualityLevel();
            var pipelines = new RenderPipelineAsset[QualitySettings.names.Length];
            for (int i = 0; i < pipelines.Length; i++) pipelines[i] = QualitySettings.GetRenderPipelineAssetAt(i);
            var key = XRGeneralSettings.k_SettingsKey;
            EditorBuildSettings.TryGetConfigObject(key, out XRGeneralSettingsPerBuildTarget oldXr);
            var folder = "Assets/WearableTestBuild_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            bool hadStreaming = Directory.Exists(Streaming);
            var copied = new List<string>();
            // BuildPlayer writes the temporary settings into these files and the in-memory restore below does not
            // reach the disk in batch mode: keep the bytes and put them back at the end.
            var settingsFiles = new Dictionary<string, byte[]>();
            foreach (var f in SettingsFiles) if (File.Exists(f)) settingsFiles[f] = File.ReadAllBytes(f);
            try
            {
                var xr = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(xr, folder + "/XR.asset");
                EditorBuildSettings.AddConfigObject(key, xr, true);
                xr.CreateDefaultManagerSettingsForBuildTarget(group);
                var loader = ScriptableObject.CreateInstance<ARCoreLoader>();
                AssetDatabase.CreateAsset(loader, folder + "/Loader.asset");
                if (!xr.ManagerSettingsForBuildTarget(group).TryAddLoader(loader))
                    throw new InvalidOperationException("ARCore loader assignment failed.");
                EditorUtility.SetDirty(xr.ManagerSettingsForBuildTarget(group));
                AssetDatabase.SaveAssets();
                GraphicsSettings.defaultRenderPipeline = null;
                for (int i = 0; i < pipelines.Length; i++)
                {
                    QualitySettings.SetQualityLevel(i, false);
                    QualitySettings.renderPipeline = null;
                }
                PlayerSettings.SetApplicationIdentifier(platform, "com.firedrill.mobile.wearabletest");
                PlayerSettings.productName = "착용실험"; // distinct launcher label per test app
                PlayerSettings.SetScriptingBackend(platform, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
                PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
                PlayerSettings.SetGraphicsAPIs(target, new[] { GraphicsDeviceType.OpenGLES3 });

                var configDir = Path.Combine(Streaming, "FireDrill", "Config");
                Directory.CreateDirectory(configDir);
                foreach (var f in ConfigFiles)
                {
                    var dst = Path.Combine(configDir, f);
                    File.Copy(Path.Combine("Assets/FireDrill/Config", f), dst, true);
                    copied.Add(dst);
                }
                AssetDatabase.Refresh();

                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                if (!EditorApplication.ExecuteMenuItem("GameObject/XR/AR Session") ||
                    !EditorApplication.ExecuteMenuItem("GameObject/XR/XR Origin (Mobile AR)"))
                    throw new InvalidOperationException("AR scene setup failed.");
                var origin = UnityEngine.Object.FindFirstObjectByType<XROrigin>();
                var test = new GameObject("Wearable test").AddComponent<WearableTestScene>();
                test.view = origin.Camera;
                test.runtimeJson = File.ReadAllText("Assets/FireDrill/Config/runtime.json");
                var scenePath = folder + "/Wearable.unity";
                EditorSceneManager.SaveScene(scene, scenePath);
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { scenePath }, target = target, locationPathName = Output,
                    options = BuildOptions.Development,
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException("Wearable test build failed: " + report.summary.result);
                Debug.Log("[WearableTest] built " + report.summary.outputPath);
            }
            finally
            {
                if (oldXr) EditorBuildSettings.AddConfigObject(key, oldXr, true);
                else EditorBuildSettings.RemoveConfigObject(key);
                GraphicsSettings.defaultRenderPipeline = graphics;
                for (int i = 0; i < pipelines.Length; i++)
                {
                    QualitySettings.SetQualityLevel(i, false);
                    QualitySettings.renderPipeline = pipelines[i];
                }
                QualitySettings.SetQualityLevel(quality, false);
                PlayerSettings.SetApplicationIdentifier(platform, id);
                PlayerSettings.productName = oldProductName;
                PlayerSettings.SetScriptingBackend(platform, backend);
                PlayerSettings.Android.targetArchitectures = arch;
                PlayerSettings.Android.minSdkVersion = minSdk;
                PlayerSettings.SetGraphicsAPIs(target, apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, autoApis);
                PlayerSettings.defaultInterfaceOrientation = orientation;
                if (hadStreaming) foreach (var f in copied) AssetDatabase.DeleteAsset(f.Replace('\\', '/'));
                else AssetDatabase.DeleteAsset(Streaming);
                AssetDatabase.DeleteAsset(folder);
                AssetDatabase.SaveAssets();
                foreach (var kv in settingsFiles) File.WriteAllBytes(kv.Key, kv.Value);
            }
        }
    }
}

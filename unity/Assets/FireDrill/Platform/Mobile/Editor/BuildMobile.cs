using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Instructor;
using FireDrill.Runtime;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.ARCore;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Management;

namespace FireDrill.Platform.Mobile.Editor
{
    /// <summary>The phone training app (모바일 STACK 9장):
    /// Unity -batchmode -quit -projectPath unity -buildTarget Android -executeMethod FireDrill.Platform.Mobile.Editor.Build.Mobile
    /// → unity/Builds/Mobile/FireDrill.apk (com.firedrill.mobile; the alignment probe is com.firedrill.mobile.floorprobe).
    /// Applies the ARCore loader, a copy of the URP renderer with the AR background feature, IL2CPP/ARM64,
    /// landscape and app_config.platform = "mobile" for this build only, and restores everything on success or failure.
    /// Scene 0 is a start menu made here (MobileLauncher: training or instructor floor registration), scene 1 Bootstrap.</summary>
    public static class Build
    {
        public const string ApplicationId = "com.firedrill.mobile";
        public const string OutputPath = "Builds/Mobile/FireDrill.apk";
        private const string ScenePath = "Assets/FireDrill/Scenes/Bootstrap.unity";
        private const string ConfigDir = "Assets/FireDrill/Config";
        private const string StreamingRoot = "Assets/StreamingAssets";
        private const string StreamingConfig = StreamingRoot + "/FireDrill/Config";

        public static void Mobile()
        {
            const BuildTarget target = BuildTarget.Android;
            const BuildTargetGroup group = BuildTargetGroup.Android;
            var platform = NamedBuildTarget.Android;
            if (!File.Exists(ScenePath)) throw new BuildFailedException("missing " + ScenePath + " (run ProjectSetup first)");
            if (!(GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset baseUrp))
                throw new BuildFailedException("the project has no URP asset (run ProjectSetup first)");

            // ---- remember everything this build touches -------------------------
            var id = PlayerSettings.GetApplicationIdentifier(platform);
            var oldProductName = PlayerSettings.productName; // launcher label, restored below
            var backend = PlayerSettings.GetScriptingBackend(platform);
            var arch = PlayerSettings.Android.targetArchitectures;
            var minSdk = PlayerSettings.Android.minSdkVersion;
            var stripEngine = PlayerSettings.stripEngineCode;
            var orientation = PlayerSettings.defaultInterfaceOrientation;
            var apis = PlayerSettings.GetGraphicsAPIs(target);
            var autoApis = PlayerSettings.GetUseDefaultGraphicsAPIs(target);
            // Asset paths, not object references: BuildPlayer unloads assets nothing references during the build
            // (the PC URP asset is unreferenced then), which turns a kept reference into null on restore.
            var graphics = AssetDatabase.GetAssetPath(GraphicsSettings.defaultRenderPipeline);
            var quality = QualitySettings.GetQualityLevel();
            var pipelines = new string[QualitySettings.names.Length];
            for (int i = 0; i < pipelines.Length; i++) pipelines[i] = AssetDatabase.GetAssetPath(QualitySettings.GetRenderPipelineAssetAt(i));
            var key = XRGeneralSettings.k_SettingsKey;
            EditorBuildSettings.TryGetConfigObject(key, out XRGeneralSettingsPerBuildTarget oldXrObject);
            var oldXr = oldXrObject ? AssetDatabase.GetAssetPath(oldXrObject) : null;
            bool hadStreaming = Directory.Exists(StreamingRoot);
            var folder = "Assets/MobileBuild_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            BuildReport report = null;
            try
            {
                SetupXr(folder, group, key);
                var urp = SetupRenderer(folder, baseUrp);
                GraphicsSettings.defaultRenderPipeline = urp;
                for (int i = 0; i < pipelines.Length; i++)
                {
                    QualitySettings.SetQualityLevel(i, false);
                    QualitySettings.renderPipeline = urp;
                }
                QualitySettings.SetQualityLevel(quality, false);
                PlayerSettings.SetApplicationIdentifier(platform, ApplicationId);
                PlayerSettings.productName = "화재훈련"; // distinct launcher label per test app
                PlayerSettings.SetScriptingBackend(platform, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
                // The scene is built at run time (SceneBuilder, NpcAgent primitives), so engine stripping cannot see
                // which native classes are used and removed CapsuleCollider (11/29 S26 crash in Bootstrap.Awake).
                PlayerSettings.stripEngineCode = false;
                PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
                PlayerSettings.SetGraphicsAPIs(target, new[] { GraphicsDeviceType.OpenGLES3 });
                PackConfig();
                AssetDatabase.Refresh();
                var launcher = CreateLauncherScene(folder);

                report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { launcher, ScenePath }, target = target, locationPathName = OutputPath, options = BuildOptions.None,
                });
                Debug.Log($"[FireDrill] mobile build {report.summary.result} → {report.summary.outputPath} " +
                          $"({report.summary.totalSize / (1024 * 1024)} MB, {report.summary.totalErrors} errors)");
            }
            finally
            {
                var xrBack = string.IsNullOrEmpty(oldXr) ? null : AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(oldXr);
                if (xrBack) EditorBuildSettings.AddConfigObject(key, xrBack, true);
                else EditorBuildSettings.RemoveConfigObject(key);
                GraphicsSettings.defaultRenderPipeline = LoadPipeline(graphics);
                for (int i = 0; i < pipelines.Length; i++)
                {
                    QualitySettings.SetQualityLevel(i, false);
                    QualitySettings.renderPipeline = LoadPipeline(pipelines[i]);
                }
                QualitySettings.SetQualityLevel(quality, false);
                PlayerSettings.SetApplicationIdentifier(platform, id);
                PlayerSettings.productName = oldProductName;
                PlayerSettings.SetScriptingBackend(platform, backend);
                PlayerSettings.Android.targetArchitectures = arch;
                PlayerSettings.Android.minSdkVersion = minSdk;
                PlayerSettings.stripEngineCode = stripEngine;
                PlayerSettings.SetGraphicsAPIs(target, apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, autoApis);
                PlayerSettings.defaultInterfaceOrientation = orientation;
                AssetDatabase.DeleteAsset(hadStreaming ? StreamingRoot + "/FireDrill" : StreamingRoot);
                AssetDatabase.DeleteAsset(folder);
                AssetDatabase.SaveAssets();
            }
            if (AssetDatabase.GetAssetPath(GraphicsSettings.defaultRenderPipeline) != graphics)
                throw new BuildFailedException("render pipeline not restored to " + graphics);
            if (report == null || report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("mobile build failed: " + (report?.summary.result.ToString() ?? "no report"));
        }

        /// <summary>The start menu scene (index <see cref="MobileLauncher.MenuScene"/>): one object with MobileLauncher.
        /// Bootstrap.unity follows at <see cref="MobileLauncher.TrainingScene"/>.</summary>
        private static string CreateLauncherScene(string folder)
        {
            if (MobileLauncher.MenuScene != 0 || MobileLauncher.TrainingScene != 1)
                throw new BuildFailedException("MobileLauncher scene indices must be menu 0, training 1");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Mobile launcher").AddComponent<MobileLauncher>();
            var path = folder + "/Launcher.unity";
            if (!EditorSceneManager.SaveScene(scene, path)) throw new BuildFailedException("could not save " + path);
            return path;
        }

        private static RenderPipelineAsset LoadPipeline(string path) =>
            string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(path);

        private static void SetupXr(string folder, BuildTargetGroup group, string key)
        {
            var xr = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(xr, folder + "/XR.asset");
            EditorBuildSettings.AddConfigObject(key, xr, true);
            xr.CreateDefaultManagerSettingsForBuildTarget(group);
            var loader = ScriptableObject.CreateInstance<ARCoreLoader>();
            AssetDatabase.CreateAsset(loader, folder + "/Loader.asset");
            var manager = xr.ManagerSettingsForBuildTarget(group);
            if (!manager.TryAddLoader(loader)) throw new BuildFailedException("ARCore loader assignment failed");
            if (manager.activeLoaders.Count != 1 || !(manager.activeLoaders[0] is ARCoreLoader))
                throw new BuildFailedException("Android XR loaders must be exactly [ARCoreLoader]");
            var general = xr.SettingsForBuildTarget(group);
            if (general != null) general.InitManagerOnStart = true;
            EditorUtility.SetDirty(manager);
            AssetDatabase.SaveAssets();
        }

        /// <summary>Copies of the project's URP asset and renderer, the renderer with ARBackgroundRendererFeature.
        /// The committed PC assets are not modified.</summary>
        private static UniversalRenderPipelineAsset SetupRenderer(string folder, UniversalRenderPipelineAsset baseUrp)
        {
            var baseRenderer = new SerializedObject(baseUrp).FindProperty("m_RendererDataList").GetArrayElementAtIndex(0)
                .objectReferenceValue as ScriptableRendererData;
            if (baseRenderer == null) throw new BuildFailedException("URP asset has no renderer");
            var rendererPath = folder + "/Renderer.asset";
            var urpPath = folder + "/URP.asset";
            if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(baseRenderer), rendererPath) ||
                !AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(baseUrp), urpPath))
                throw new BuildFailedException("could not copy the URP assets");
            var renderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererPath);
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(urpPath);

            if (!renderer.rendererFeatures.OfType<ARBackgroundRendererFeature>().Any())
            {
                var feature = ScriptableObject.CreateInstance<ARBackgroundRendererFeature>();
                feature.name = nameof(ARBackgroundRendererFeature);
                AssetDatabase.AddObjectToAsset(feature, renderer);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);
                var so = new SerializedObject(renderer);
                var features = so.FindProperty("m_RendererFeatures");
                features.arraySize++;
                features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
                var map = so.FindProperty("m_RendererFeatureMap");
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(renderer);
            }
            var urpSo = new SerializedObject(urp);
            var list = urpSo.FindProperty("m_RendererDataList");
            list.arraySize = 1;
            list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
            urpSo.FindProperty("m_DefaultRendererIndex").intValue = 0;
            urpSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(urp);
            AssetDatabase.SaveAssets();
            if (!renderer.rendererFeatures.OfType<ARBackgroundRendererFeature>().Any())
                throw new BuildFailedException("AR background renderer feature missing");
            return urp;
        }

        /// <summary>Config/*.json into StreamingAssets with app_config.platform = "mobile" and offline (the phone
        /// has no laptop server yet), plus the index PackedConfig reads on Android.</summary>
        private static void PackConfig()
        {
            Directory.CreateDirectory(StreamingConfig);
            var names = new List<string>();
            foreach (var f in Directory.GetFiles(ConfigDir, "*.json"))
            {
                var name = Path.GetFileName(f);
                var text = File.ReadAllText(f);
                if (name == "app_config.json")
                {
                    var app = FireDrillJson.Deserialize<AppConfig>(text);
                    app.Platform = "mobile";
                    app.Offline = true;
                    app.SkipCalibration = false;
                    text = FireDrillJson.Serialize(app, indented: true);
                }
                File.WriteAllText(Path.Combine(StreamingConfig, name), text);
                names.Add(name);
            }
            if (!names.Contains(MobileRuntimeConfig.FileName))
                throw new BuildFailedException("missing Config/" + MobileRuntimeConfig.FileName);
            File.WriteAllText(Path.Combine(StreamingConfig, PackedConfig.IndexFile), string.Join("\n", names) + "\n");
        }
    }
}

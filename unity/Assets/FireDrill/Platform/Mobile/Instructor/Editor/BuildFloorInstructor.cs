using System;
using System.IO;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARCore;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Management;

namespace FireDrill.Platform.Mobile.Instructor.Editor
{
    /// <summary>
    /// Builds the instructor floor registration APK (Builds/Mobile/FloorInstructor.apk, com.firedrill.mobile.instructor).
    /// Same temporary player/XR settings as BuildFloorProbe, restored on success and failure. Run through the Unity Hub
    /// package environment (docs/mobile/STACK.md 9):
    ///   -batchmode -quit -projectPath unity -buildTarget Android -executeMethod FireDrill.Platform.Mobile.Instructor.Editor.BuildFloorInstructor.Run
    /// Optional: -scenario Assets/FireDrill/Config/scenario.json makes Save also check that scenario's references.
    /// </summary>
    public static class BuildFloorInstructor
    {
        const string ProbeConfig = "Assets/FireDrill/Config/mobile_probe.json";
        const string EditorConfig = "Assets/FireDrill/Config/mobile_instructor.json";

        /// <summary>Settings from both config files; throws when a value is missing so no number is guessed.</summary>
        public static InstructorSettings LoadSettings()
        {
            var settings = new InstructorSettings();
            JsonUtility.FromJsonOverwrite(File.ReadAllText(ProbeConfig), settings);
            JsonUtility.FromJsonOverwrite(File.ReadAllText(EditorConfig), settings);
            var problem = settings.Problem();
            if (problem != null) throw new BuildFailedException(problem);
            return settings;
        }

        static string ScenarioArgument()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-scenario");
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        public static void Run()
        {
            var settings = LoadSettings();
            const BuildTarget target = BuildTarget.Android;
            const BuildTargetGroup group = BuildTargetGroup.Android;
            var platform = NamedBuildTarget.Android;
            var id = PlayerSettings.GetApplicationIdentifier(platform);
            var product = PlayerSettings.productName;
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
            var folder = "Assets/FloorInstructorBuild_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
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
                PlayerSettings.SetApplicationIdentifier(platform, "com.firedrill.mobile.instructor");
                PlayerSettings.productName = "FireDrill Floor Instructor";
                PlayerSettings.SetScriptingBackend(platform, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
                PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
                PlayerSettings.SetGraphicsAPIs(target, new[] { GraphicsDeviceType.OpenGLES3 });

                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                if (!EditorApplication.ExecuteMenuItem("GameObject/XR/AR Session") ||
                    !EditorApplication.ExecuteMenuItem("GameObject/XR/XR Origin (Mobile AR)"))
                    throw new InvalidOperationException("AR scene setup failed.");
                var origin = UnityEngine.Object.FindFirstObjectByType<XROrigin>();
                var editor = new GameObject("Floor map editor").AddComponent<FloorMapEditor>();
                editor.planes = origin.gameObject.AddComponent<ARPlaneManager>();
                editor.rays = origin.gameObject.AddComponent<ARRaycastManager>();
                editor.view = origin.Camera;
                editor.settings = settings;
                var scenarioPath = ScenarioArgument();
                if (scenarioPath != null)
                {
                    editor.scenarioJson = AssetDatabase.LoadAssetAtPath<TextAsset>(scenarioPath)
                                          ?? throw new BuildFailedException("scenario not found: " + scenarioPath);
                }
                var scenePath = folder + "/Instructor.unity";
                EditorSceneManager.SaveScene(scene, scenePath);
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { scenePath }, target = target, locationPathName = "Builds/Mobile/FloorInstructor.apk"
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException("Floor instructor build failed: " + report.summary.result);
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
                PlayerSettings.productName = product;
                PlayerSettings.SetScriptingBackend(platform, backend);
                PlayerSettings.Android.targetArchitectures = arch;
                PlayerSettings.Android.minSdkVersion = minSdk;
                PlayerSettings.SetGraphicsAPIs(target, apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(target, autoApis);
                PlayerSettings.defaultInterfaceOrientation = orientation;
                AssetDatabase.DeleteAsset(folder);
                AssetDatabase.SaveAssets();
            }
        }
    }
}

using System;
using System.IO;
using FireDrill.Runtime;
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

namespace FireDrill.Platform.Mobile.Editor
{
    public static class BuildHandProbe
    {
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
            for (int i = 0; i < pipelines.Length; i++)
                pipelines[i] = QualitySettings.GetRenderPipelineAssetAt(i);
            var key = XRGeneralSettings.k_SettingsKey;
            EditorBuildSettings.TryGetConfigObject(key, out XRGeneralSettingsPerBuildTarget oldXr);
            var folder = "Assets/HandProbeBuild_" + Guid.NewGuid().ToString("N");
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
                PlayerSettings.SetApplicationIdentifier(platform, "com.firedrill.mobile.handprobe");
                PlayerSettings.productName = "손인식실험"; // distinct launcher label per test app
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
                var probe = origin.Camera.gameObject.AddComponent<HandProbe>();
                probe.probeMode = true;
                probe.building = new GameObject("BuildingView").AddComponent<BuildingView>().transform;
                probe.config = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/FireDrill/Config/hand_probe.json");
                origin.Camera.gameObject.AddComponent<AROcclusionManager>();
                var scenePath = folder + "/Hands.unity";
                EditorSceneManager.SaveScene(scene, scenePath);
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = new[] {scenePath}, target = target, locationPathName = "Builds/Mobile/HandProbe.apk"
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException("Hand probe build failed: " + report.summary.result);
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
                AssetDatabase.DeleteAsset(folder);
                AssetDatabase.SaveAssets();
            }
        }
    }
}

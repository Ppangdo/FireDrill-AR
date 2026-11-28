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
    public static class BuildFloorProbe
    {
        [Serializable] private class Config
        {
            public float minBaseline, distanceTolerance, minimumDoorHeight, minAnchorToDoor, handleMinHeight, handleMaxHeight;
        }

        // Regression for the S26 screenshots: both ends of each edge must land on
        // the projected camera pixels even when the phone rolls and the UI scales.
        private static void CheckOutlineProjection()
        {
            var go = new GameObject("Projection check");
            try
            {
                var camera = go.AddComponent<Camera>();
                camera.pixelRect = new Rect(0, 0, 2340, 1080);
                var corners = new[] {new Vector3(-0.25f, -0.6f, 2), new Vector3(0.25f, -0.6f, 2),
                    new Vector3(0.25f, 0.62f, 2), new Vector3(-0.25f, 0.62f, 2)};
                float maxError = 0;
                foreach (float roll in new[] {0f, 37f, 90f, -90f, 180f})
                foreach (float scale in new[] {1f, 2.7f})
                {
                    go.transform.rotation = Quaternion.Euler(0, 0, roll);
                    for (int i = 0; i < corners.Length; i++)
                    {
                        Vector2 a = camera.WorldToScreenPoint(corners[i]);
                        Vector2 b = camera.WorldToScreenPoint(corners[(i + 1) % corners.Length]);
                        a.y = camera.pixelHeight - a.y;
                        b.y = camera.pixelHeight - b.y;
                        var matrix = FloorProbe.EdgeToScreen(Matrix4x4.Scale(new Vector3(scale, scale, 1)), a / scale, b / scale);
                        maxError = Mathf.Max(maxError, Vector2.Distance(a, matrix.MultiplyPoint3x4(Vector3.zero)),
                            Vector2.Distance(b, matrix.MultiplyPoint3x4(Vector3.right)));
                    }
                }
                if (float.IsNaN(maxError) || float.IsInfinity(maxError) || maxError > 0.01f)
                    throw new BuildFailedException($"Door outline endpoint error {maxError} pixels");
                Debug.Log($"[FloorProbe] Projection check: 80 endpoints, max error {maxError:F6} pixels");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        public static void Run()
        {
            CheckOutlineProjection();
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
            var folder = "Assets/FloorProbeBuild_" + Guid.NewGuid().ToString("N");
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
                PlayerSettings.SetApplicationIdentifier(platform, "com.firedrill.mobile.floorprobe");
                PlayerSettings.productName = "정렬실험"; // distinct launcher label per test app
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
                var planes = origin.gameObject.AddComponent<ARPlaneManager>();
                var probe = new GameObject("Floor probe").AddComponent<FloorProbe>();
                probe.planes = planes;
                probe.rays = origin.gameObject.AddComponent<ARRaycastManager>();
                probe.view = origin.Camera;
                probe.building = new GameObject("Registered floor").AddComponent<BuildingView>();
                var config = JsonUtility.FromJson<Config>(File.ReadAllText("Assets/FireDrill/Config/mobile_probe.json"));
                probe.minimumDoorHeight = config.minimumDoorHeight;
                probe.minBaseline = config.minBaseline;
                probe.distanceTolerance = config.distanceTolerance;
                probe.minAnchorToDoor = config.minAnchorToDoor;
                probe.handleMinHeight = config.handleMinHeight;
                probe.handleMaxHeight = config.handleMaxHeight;
                if (config.minAnchorToDoor <= 0 || config.handleMaxHeight <= config.handleMinHeight)
                    throw new BuildFailedException("mobile_probe.json: minAnchorToDoor or handle height range is missing.");
                var scenePath = folder + "/Floor.unity";
                EditorSceneManager.SaveScene(scene, scenePath);
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = new[] {scenePath}, target = target, locationPathName = "Builds/Mobile/FloorProbe.apk"
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException("Floor probe build failed: " + report.summary.result);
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

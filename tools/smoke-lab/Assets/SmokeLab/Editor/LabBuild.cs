using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SmokeLab
{
    public static class LabBuild
    {
        const string Root = "Assets/SmokeLab/", TeamMap = "../../unity/Assets/FireDrill/Config/zone_graph.json";

        [MenuItem("SmokeLab/Make scene and build")]
        public static void Run()
        {
            System.IO.File.Copy(TeamMap, Root + "zone_graph.json", true);
            AssetDatabase.ImportAsset(Root + "zone_graph.json", ImportAssetOptions.ForceSynchronousImport);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var cam = Camera.main; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.75f, 0.82f, 0.88f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.55f);
            var app = new GameObject("SmokeLab").AddComponent<LabApp>();
            app.shaders = new SimShaders
            {
                transport = Compute(Root + "Shaders/FluxTransport"), source = Compute(Root + "Shaders/ApplySource"),
            };
            app.fireData = AssetDatabase.LoadAssetAtPath<TextAsset>(Root + "chair_fire.txt");
            app.map = AssetDatabase.LoadAssetAtPath<TextAsset>(Root + "zone_graph.json");
            app.editorMap = AssetDatabase.LoadAssetAtPath<TextAsset>(Root + "example_editor_map.json");
            app.wall = Mat("Wall", "Standard", new Color(0.93f, 0.92f, 0.88f));
            app.floor = Mat("Floor", "Standard", new Color(0.72f, 0.68f, 0.6f));
            app.door = Mat("Door", "Standard", new Color(0.5f, 0.3f, 0.15f));
            app.fire = Mat("Fire", "Unlit/Color", new Color(1f, 0.4f, 0.05f));
            app.smoke = Mat("Smoke", "SmokeLab/RoomSmoke", null);
            EditorSceneManager.SaveScene(scene, Root + "SmokeLab.unity");

            PlayerSettings.productName = "SmokeLab";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280; PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true; PlayerSettings.runInBackground = true;
            var report = BuildPipeline.BuildPlayer(new[] { Root + "SmokeLab.unity" },
                "Build/SmokeLab.exe", BuildTarget.StandaloneWindows64, BuildOptions.None);
            Debug.Log("SMOKELAB BUILD " + report.summary.result);
            if (Application.isBatchMode) EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
        }

        static ComputeShader Compute(string path)
        {
            var c = AssetDatabase.LoadAssetAtPath<ComputeShader>(path + ".compute");
            if (c == null) throw new System.IO.FileNotFoundException(path);
            return c;
        }

        static Material Mat(string name, string shader, Color? color)
        {
            string path = Root + name + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, path); }
            if (color is Color c) m.color = c;
            return m;
        }
    }
}

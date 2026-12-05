using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// 램프 오브젝트 이름으로 종류를 나눠 Point Light를 자식으로 붙인다. 다시 실행하면 기존 것을 지우고 새로 만든다.
public static class LampLightTool
{
    const string ScenePath = "Assets/Scenes/InGameScene.unity";
    const string LightName = "Lamp_PointLight";
    static readonly Color Warm = new Color(1f, 0.85f, 0.63f);

    struct Preset { public float range, intensity; public bool shadows, below; }

    static Preset? Classify(string name)
    {
        if (name.StartsWith("Chandelier")) return new Preset { range = 12f, intensity = 6f, shadows = true, below = true };
        if (name.StartsWith("Wall_Lamp") || name.StartsWith("Wall_Light")) return new Preset { range = 5f, intensity = 2f };
        if (name == "Lamp" || name.StartsWith("Lamp_") || name == "Table_Lamp" || name.StartsWith("Storage_Light"))
            return new Preset { range = 6f, intensity = 3f };
        return null;
    }

    [MenuItem("Tools/Lighting/Add Lamp Lights")]
    static void Add()
    {
        var scene = SceneManager.GetSceneByPath(ScenePath);
        bool opened = !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        try
        {
            var all = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToList();
            foreach (var old in all.Where(t => t != null && t.name == LightName).ToList())
                Object.DestroyImmediate(old.gameObject);

            int n = 0;
            foreach (var lamp in all.Where(t => t != null && t.name != LightName))
            {
                var p = Classify(lamp.name);
                if (p == null) continue;
                var rs = lamp.GetComponentsInChildren<Renderer>(true);
                if (rs.Length == 0) continue;
                var b = rs.Select(r => r.bounds).Aggregate((a, c) => { a.Encapsulate(c); return a; });

                var go = new GameObject(LightName);
                go.transform.SetParent(lamp, false);
                go.transform.position = p.Value.below ? new Vector3(b.center.x, b.min.y - 0.1f, b.center.z) : b.center;
                go.transform.rotation = Quaternion.identity;

                var light = go.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = Warm;
                // 거실 샹들리에처럼 큰 건 크기에 비례해 범위를 넓힌다.
                light.range = p.Value.range * Mathf.Max(1f, b.size.x / 1.5f);
                light.intensity = p.Value.intensity;
                light.shadows = p.Value.shadows ? LightShadows.Soft : LightShadows.None;
                light.lightmapBakeType = LightmapBakeType.Realtime;
                n++;
            }
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[LampLight] added {n} lights");
        }
        finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
    }

    // 램프 외의 빛(환경광·하늘·해)을 밤 분위기로 낮춘다.
    [MenuItem("Tools/Lighting/Apply Night Mood")]
    static void NightMood()
    {
        var scene = SceneManager.GetSceneByPath(ScenePath);
        bool opened = !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        var prevActive = SceneManager.GetActiveScene();
        try
        {
            // RenderSettings는 활성 씬 기준이라 대상 씬을 활성화해야 한다.
            SceneManager.SetActiveScene(scene);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.06f, 0.065f, 0.09f);
            RenderSettings.ambientEquatorColor = new Color(0.035f, 0.035f, 0.045f);
            RenderSettings.ambientGroundColor = new Color(0.012f, 0.012f, 0.015f);
            RenderSettings.reflectionIntensity = 0.25f;
            RenderSettings.skybox = null;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogColor = new Color(0.02f, 0.022f, 0.03f);
            RenderSettings.fogDensity = 0.015f;

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.TryGetComponent(out Light sun) && sun.type == LightType.Directional)
                {
                    sun.intensity = 0.15f;
                    sun.color = new Color(0.55f, 0.65f, 0.85f);
                    RenderSettings.sun = sun;
                }
                if (root.TryGetComponent(out Camera cam))
                {
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = RenderSettings.fogColor;
                }
            }
            DynamicGI.UpdateEnvironment();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[LampLight] night mood applied");
        }
        finally
        {
            if (prevActive.IsValid() && prevActive != scene) SceneManager.SetActiveScene(prevActive);
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
    }

    [MenuItem("Tools/Lighting/Render Preview Shots")]
    static void Preview()
    {
        var scene = SceneManager.GetSceneByPath(ScenePath);
        bool opened = !scene.isLoaded;
        if (opened) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        try
        {
            var shots = new (string name, Vector3 pos, Vector3 look)[]
            {
                ("living", new Vector3(-20f, 1.5f, -14f), new Vector3(-11.9f, 0f, -22.8f)),
                ("grandma", new Vector3(-26f, 0.5f, -22f), new Vector3(-31f, -1f, -20f)),
                ("bedroom2f", new Vector3(-12f, 5f, -1f), new Vector3(-8f, 4f, -6f)),
                ("dress2f", new Vector3(-24f, 5f, -16f), new Vector3(-28f, 4f, -22f)),
            };
            var prevActive = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(scene);
            DynamicGI.UpdateEnvironment();
            var camGo = new GameObject("PreviewCam");
            SceneManager.MoveGameObjectToScene(camGo, scene);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 70f;
            var main = scene.GetRootGameObjects().Select(g => g.GetComponent<Camera>()).FirstOrDefault(c => c != null);
            if (main != null) { cam.clearFlags = main.clearFlags; cam.backgroundColor = main.backgroundColor; }
            var rt = new RenderTexture(960, 540, 24);
            cam.targetTexture = rt;
            Directory.CreateDirectory("Temp/LightPreview");
            foreach (var s in shots)
            {
                camGo.transform.position = s.pos;
                camGo.transform.LookAt(s.look);
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                File.WriteAllBytes($"Temp/LightPreview/{s.name}.png", tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(camGo);
            if (prevActive.IsValid() && prevActive != scene) SceneManager.SetActiveScene(prevActive);
            Debug.Log("[LampLight] preview saved");
        }
        finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
    }
}

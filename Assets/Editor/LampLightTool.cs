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
            var camGo = new GameObject("PreviewCam");
            SceneManager.MoveGameObjectToScene(camGo, scene);
            var cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = 70f;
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
            Debug.Log("[LampLight] preview saved");
        }
        finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
    }
}

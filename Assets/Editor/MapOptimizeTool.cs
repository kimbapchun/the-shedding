using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

public static class MapOptimizeTool
{
    const string ScenePath = "Assets/Scenes/InGameScene.unity";
    const float MinOccluderSize = 2f;
    const string BakedRoot = "Assets/BakedData";
    static readonly string[] MovingNames = { "Door", "Drawer" };

    static readonly (string name, Vector3 pos, Vector3 look)[] Shots =
    {
        ("living", new Vector3(-20f, 1.5f, -14f), new Vector3(-11.9f, 0f, -22.8f)),
        ("grandma", new Vector3(-26f, 0.5f, -22f), new Vector3(-31f, -1f, -20f)),
        ("bedroom2f", new Vector3(-12f, 5f, -1f), new Vector3(-8f, 4f, -6f)),
        ("dress2f", new Vector3(-24f, 5f, -16f), new Vector3(-28f, 4f, -22f)),
    };

    static bool OpenGameScene(out Scene scene)
    {
        scene = SceneManager.GetSceneByPath(ScenePath);
        if (scene.isLoaded && SceneManager.sceneCount == 1) return true;
        if (Enumerable.Range(0, SceneManager.sceneCount).Any(i => SceneManager.GetSceneAt(i).isDirty))
        {
            Debug.LogError("[Optimize] 저장 안 된 씬이 있어 중단. 저장 후 다시 실행");
            return false;
        }
        scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        return true;
    }

    [MenuItem("Tools/Optimize/Benchmark Shots")]
    static void Benchmark()
    {
        if (!OpenGameScene(out var scene)) return;
        var camGo = new GameObject("BenchCam");
        var cam = camGo.AddComponent<Camera>();
        cam.fieldOfView = 70f;
        cam.useOcclusionCulling = true;
        var main = Object.FindAnyObjectByType<Camera>();
        var rt = new RenderTexture(1280, 720, 24);
        cam.targetTexture = rt;
        var tex = new Texture2D(1, 1, TextureFormat.RGB24, false);
        try
        {
            foreach (var s in Shots)
            {
                camGo.transform.position = s.pos;
                camGo.transform.LookAt(s.look);
                for (int i = 0; i < 3; i++) RenderSync(cam, rt, tex);
                var sw = Stopwatch.StartNew();
                const int n = 15;
                for (int i = 0; i < n; i++) RenderSync(cam, rt, tex);
                Debug.Log($"[Optimize] bench {s.name}: {sw.Elapsed.TotalMilliseconds / n:F1} ms/frame");
            }
        }
        finally
        {
            RenderTexture.active = null;
            cam.targetTexture = null;
            Object.DestroyImmediate(rt);
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(camGo);
        }
    }

    static void RenderSync(Camera cam, RenderTexture rt, Texture2D tex)
    {
        cam.Render();
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, 1, 1), 0, 0); // GPU 완료까지 기다리게 한다
    }

    [MenuItem("Tools/Optimize/Apply Shadows + Occlusion")]
    static void Apply()
    {
        if (!OpenGameScene(out var scene)) return;

        // GPU Resident Drawer는 빌드에서 BRG 셰이더 변형이 필요하다 (Keep All).
        var graphics = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
        graphics.FindProperty("m_BrgStripping").intValue = 2;
        graphics.ApplyModifiedPropertiesWithoutUndo();
        AssetDatabase.SaveAssets();

        int shadowsOff = 0;
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
        {
            if (l.type == LightType.Directional || l.shadows == LightShadows.None) continue;
            l.shadows = LightShadows.None;
            shadowsOff++;
        }

        int occluders = 0, occludees = 0, skipped = 0;
        var house = scene.GetRootGameObjects().First(g => g.name == "House");
        foreach (var r in house.GetComponentsInChildren<Renderer>(true))
        {
            if (IsMoving(r.transform))
            {
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, GameObjectUtility.GetStaticEditorFlags(r.gameObject)
                    & ~(StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic));
                skipped++;
                continue;
            }
            var flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject) | StaticEditorFlags.OccludeeStatic;
            occludees++;
            var size = r.bounds.size;
            if (Mathf.Max(size.x, size.y, size.z) >= MinOccluderSize)
            {
                flags |= StaticEditorFlags.OccluderStatic;
                occluders++;
            }
            GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags);
        }

        StaticOcclusionCulling.smallestOccluder = 1.5f;
        StaticOcclusionCulling.smallestHole = 0.25f;
        StaticOcclusionCulling.backfaceThreshold = 100f;
        var sw = Stopwatch.StartNew();
        bool baked = StaticOcclusionCulling.Compute();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log($"[Optimize] shadowsOff={shadowsOff} occluders={occluders} occludees={occludees} skippedMoving={skipped} bake={(baked ? "ok" : "FAILED")} in {sw.Elapsed.TotalSeconds:F0}s");
        MoveBakedData(scene);
    }

    // Unity는 베이크 결과를 씬 옆 같은 이름 폴더에 만든다. 씬 폴더에는 씬만 두려고 BakedData로 옮긴다.
    // MoveAsset은 GUID를 유지하므로 씬의 참조는 끊기지 않는다.
    [MenuItem("Tools/Optimize/Move Baked Data")]
    static void MoveBakedDataMenu() => MoveBakedData(SceneManager.GetSceneByPath(ScenePath));

    static void MoveBakedData(Scene scene)
    {
        string srcFolder = Path.ChangeExtension(scene.path, null);
        string dstFolder = $"{BakedRoot}/{scene.name}";
        if (!AssetDatabase.IsValidFolder(srcFolder)) return;

        if (!AssetDatabase.IsValidFolder(BakedRoot)) AssetDatabase.CreateFolder("Assets", "BakedData");
        if (!AssetDatabase.IsValidFolder(dstFolder)) AssetDatabase.CreateFolder(BakedRoot, scene.name);

        foreach (var guid in AssetDatabase.FindAssets("", new[] { srcFolder }))
        {
            string src = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetDatabase.IsValidFolder(src)) continue;
            string dst = $"{dstFolder}/{Path.GetFileName(src)}";
            if (src == dst) continue;
            if (AssetDatabase.LoadMainAssetAtPath(dst) != null) AssetDatabase.DeleteAsset(dst);
            string err = AssetDatabase.MoveAsset(src, dst);
            Debug.Log(string.IsNullOrEmpty(err) ? $"[Optimize] moved {src} -> {dst}" : $"[Optimize] move failed {src}: {err}");
        }
        if (AssetDatabase.FindAssets("", new[] { srcFolder }).Length == 0) AssetDatabase.DeleteAsset(srcFolder);
        AssetDatabase.SaveAssets();
    }

    static bool IsMoving(Transform t)
    {
        for (var p = t; p != null; p = p.parent)
        {
            if (MovingNames.Any(n => p.name.Contains(n))) return true;
            if (p.GetComponent<Rigidbody>() != null || p.GetComponent<Animator>() != null) return true;
            if (p.GetComponent<TheShedding.Characters.IInteractable>() != null) return true;
        }
        return false;
    }
}

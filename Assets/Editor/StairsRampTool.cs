using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class StairsRampTool
{
    const string StairsName = "Wood_Stairs";
    const string RampName = "Stairs_Ramp";
    const string MaterialPath = "Assets/Physics/ZeroFriction.physicMaterial";
    const string CharacterPrefabFolder = "Assets/Prefabs/Characters";
    const float RampThickness = 0.2f;
    const float EdgeProbe = 0.3f;

    [MenuItem("Tools/Stairs/Setup Ramp + Zero Friction")]
    static void Setup()
    {
        CreateRamps();
        ApplyZeroFriction();
    }

    [MenuItem("Tools/Stairs/Create Ramp")]
    static void CreateRamps()
    {
        var scene = EditorSceneManager.GetActiveScene();
        foreach (var old in scene.GetRootGameObjects().Where(g => g.name.StartsWith(RampName)).ToArray())
            Undo.DestroyObjectImmediate(old);

        var stairs = scene.GetRootGameObjects()
            .SelectMany(r => r.GetComponentsInChildren<Transform>(true))
            .Where(t => t.name == StairsName).ToList();
        if (stairs.Count == 0) { Debug.LogError($"[StairsRamp] '{StairsName}' not found in {scene.name}"); return; }

        for (int i = 0; i < stairs.Count; i++)
            CreateRamp(stairs[i], stairs.Count == 1 ? RampName : $"{RampName}_{i}");

        EditorSceneManager.MarkSceneDirty(scene);
    }

    static void CreateRamp(Transform stairs, string rampName)
    {
        var steps = stairs.GetComponentsInChildren<MeshFilter>(true)
            .Where(f => f.sharedMesh != null && !f.name.ToLower().Contains("rail")).ToList();
        var verts = new List<Vector3>();
        foreach (var f in steps)
            verts.AddRange(f.sharedMesh.vertices.Select(v => f.transform.TransformPoint(v)));
        if (verts.Count == 0) { Debug.LogError($"[StairsRamp] no mesh under {stairs.name}"); return; }

        // y ≈ a·x + b·z 회귀로 오르는 방향을 구한다 (계단이 어느 방향으로 돌아가 있어도 동작).
        Vector3 mean = verts.Aggregate(Vector3.zero, (s, v) => s + v) / verts.Count;
        float sxx = 0, szz = 0, sxz = 0, sxy = 0, szy = 0, syy = 0;
        foreach (var v in verts)
        {
            var d = v - mean;
            sxx += d.x * d.x; szz += d.z * d.z; sxz += d.x * d.z;
            sxy += d.x * d.y; szy += d.z * d.y; syy += d.y * d.y;
        }
        float det = sxx * szz - sxz * sxz;
        float a = (sxy * szz - szy * sxz) / det;
        float b = (szy * sxx - sxy * sxz) / det;
        float r2 = (a * sxy + b * szy) / Mathf.Max(syy, 1e-6f);

        Vector3 up = new Vector3(a, 0, b).normalized;
        Vector3 side = Vector3.Cross(Vector3.up, up);

        float uMin = verts.Min(v => Vector3.Dot(v, up)), uMax = verts.Max(v => Vector3.Dot(v, up));
        float sMin = verts.Min(v => Vector3.Dot(v, side)), sMax = verts.Max(v => Vector3.Dot(v, side));
        float yMin = verts.Min(v => v.y), yMax = verts.Max(v => v.y);
        float sMid = (sMin + sMax) * 0.5f;

        foreach (var f in steps)
            foreach (var c in f.GetComponents<Collider>())
            {
                Undo.RecordObject(c, "Disable Stair Collider");
                c.enabled = false;
            }
        Physics.SyncTransforms();

        // 계단 메시 끝이 아니라 실제 바닥 높이에 경사로 양 끝을 맞춘다.
        float height = yMax - yMin;
        float bottomY = FloorHeight(up * (uMin - EdgeProbe) + side * sMid, yMin + height * 0.3f, height, yMin);
        float topY = FloorHeight(up * (uMax + EdgeProbe) + side * sMid, yMax + 0.5f, height, yMax);

        Vector3 start = up * uMin + side * sMid + Vector3.up * bottomY;
        Vector3 end = up * uMax + side * sMid + Vector3.up * topY;
        Quaternion rot = Quaternion.LookRotation(end - start, Vector3.up);

        var ramp = new GameObject(rampName);
        Undo.RegisterCreatedObjectUndo(ramp, "Create Stairs Ramp");
        ramp.transform.SetPositionAndRotation((start + end) * 0.5f - rot * Vector3.up * (RampThickness * 0.5f), rot);
        var box = ramp.AddComponent<BoxCollider>();
        box.size = new Vector3(sMax - sMin, RampThickness, (end - start).magnitude);

        float angle = Vector3.Angle(end - start, up);
        Debug.Log($"[StairsRamp] {rampName} angle={angle:F1}° bottom={bottomY:F2} top={topY:F2} (mesh {yMin:F2}~{yMax:F2}) length={uMax - uMin:F2} width={sMax - sMin:F2} fit={r2:F2}", ramp);
        if (r2 < 0.8f) Debug.LogWarning($"[StairsRamp] {stairs.name}이 일자 계단이 아닐 수 있음 (fit={r2:F2}). 경사로 위치 확인 필요", ramp);
    }

    static float FloorHeight(Vector3 horizontal, float fromY, float maxDistance, float fallback)
    {
        var origin = new Vector3(horizontal.x, fromY, horizontal.z);
        if (Physics.Raycast(origin, Vector3.down, out var hit, maxDistance, ~0, QueryTriggerInteraction.Ignore))
            return hit.point.y;
        Debug.LogWarning($"[StairsRamp] 바닥을 못 찾음 at {origin}, 메시 높이 {fallback:F2} 사용");
        return fallback;
    }

    [MenuItem("Tools/Stairs/Apply Zero Friction To Characters")]
    static void ApplyZeroFriction()
    {
        var mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(MaterialPath);
        if (mat == null)
        {
            if (!AssetDatabase.IsValidFolder("Assets/Physics")) AssetDatabase.CreateFolder("Assets", "Physics");
            mat = new PhysicsMaterial("ZeroFriction")
            {
                dynamicFriction = 0, staticFriction = 0, bounciness = 0,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum,
            };
            AssetDatabase.CreateAsset(mat, MaterialPath);
        }

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { CharacterPrefabFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var root = PrefabUtility.LoadPrefabContents(path);
            var capsules = root.GetComponentsInChildren<CapsuleCollider>(true).Where(c => !c.isTrigger).ToArray();
            foreach (var c in capsules) c.sharedMaterial = mat;
            if (capsules.Length > 0) PrefabUtility.SaveAsPrefabAsset(root, path);
            PrefabUtility.UnloadPrefabContents(root);
            Debug.Log($"[StairsRamp] {path}: {capsules.Length} capsule(s) → ZeroFriction");
        }
        AssetDatabase.SaveAssets();
    }
}

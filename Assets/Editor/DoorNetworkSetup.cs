using TheShedding.Interactables;
using TheShedding.Network;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>이슈 #59: 씬에 배치된 문(IOpenable)에 NetworkObject와 DoorNetworkAdapter를 붙이고 씬을 저장한다.</summary>
public static class DoorNetworkSetup
{
    private static readonly string[] ScenePaths =
    {
        "Assets/Scenes/InGameScene.unity",
        "Assets/Scenes/SecondFloorScene.unity",
    };

    [MenuItem("The Shedding/Configure Door Network")]
    public static void Configure()
    {
        if (EditorApplication.isPlaying)
        {
            Debug.LogWarning("[DoorNetworkSetup] 플레이 모드에서는 실행할 수 없습니다.");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        var setup = EditorSceneManager.GetSceneManagerSetup();
        try
        {
            foreach (string path in ScenePaths)
            {
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int added = 0;
                foreach (var root in scene.GetRootGameObjects())
                {
                    foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        if (mb is not IOpenable) continue;
                        var go = mb.gameObject;
                        if (go.GetComponent<NetworkObject>() == null) { Undo.AddComponent<NetworkObject>(go); added++; }
                        if (go.GetComponent<DoorNetworkAdapter>() == null) Undo.AddComponent<DoorNetworkAdapter>(go);
                    }
                }
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Debug.Log($"[DoorNetworkSetup] {path}: NetworkObject {added}개 추가");
            }
        }
        finally
        {
            if (setup.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(setup);
        }
    }
}

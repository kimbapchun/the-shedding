using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TheShedding.Interactables;
using TheShedding.Network;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TheShedding.Tests
{
    public class DoorSceneSetupTests
    {
        private static IEnumerable<string> BuildScenes()
            => EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path);

        [TestCaseSource(nameof(BuildScenes))]
        public void Every_door_has_network_components(string scenePath)
        {
            WithDoors(scenePath, doors =>
            {
                var missing = doors
                    .Where(d => d.GetComponent<NetworkObject>() == null || d.GetComponent<DoorNetworkAdapter>() == null)
                    .Select(d => d.name)
                    .ToList();
                Assert.IsEmpty(missing,
                    $"{scenePath}: The Shedding/Configure Door Network 메뉴를 실행하세요. 누락: {string.Join(", ", missing)}");

                var hashes = doors.Select(d => d.GetComponent<NetworkObject>().PrefabIdHash).ToList();
                CollectionAssert.DoesNotContain(hashes, 0u, $"{scenePath}: GlobalObjectIdHash가 비어 있는 문이 있습니다.");
                CollectionAssert.AllItemsAreUnique(hashes, $"{scenePath}: GlobalObjectIdHash가 겹치는 문이 있습니다.");
            });
        }

        [Test]
        public void Build_scenes_contain_doors()
        {
            int count = 0;
            foreach (string path in BuildScenes())
                WithDoors(path, doors => count += doors.Count);
            Assert.Greater(count, 0, "빌드 씬에서 문을 하나도 찾지 못했습니다.");
        }

        // 에디터에 이미 열려 있는 씬은 닫지 않는다.
        private static void WithDoors(string scenePath, Action<List<GameObject>> check)
        {
            var loaded = SceneManager.GetSceneByPath(scenePath);
            bool wasOpen = loaded.IsValid() && loaded.isLoaded;
            var scene = wasOpen ? loaded : EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            try
            {
                var doors = scene.GetRootGameObjects()
                    .SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true))
                    .Where(mb => mb is IOpenable)
                    .Select(mb => mb.gameObject)
                    .Distinct()
                    .ToList();
                check(doors);
            }
            finally
            {
                if (!wasOpen) EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}

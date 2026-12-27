using TheShedding.Characters;
using UnityEngine;

namespace TheShedding.Interactables
{
    /// <summary>
    /// 오프라인·에디터 테스트용 IItemSpawner 구현.
    /// 씬 로드 완료 시 자기 씬의 ItemPickup들에 자신을 주입한다.
    /// 네트워크 환경에서는 NetworkItemSpawner가 대신 붙는다.
    /// </summary>
    public class LocalItemSpawner : MonoBehaviour, IItemSpawner
    {
        [SerializeField] private ItemPickup[] itemPrefabs = System.Array.Empty<ItemPickup>();
        private readonly System.Collections.Generic.Dictionary<int, ItemPickup> templates = new();

        private void Start()
        {
            foreach (var prefab in itemPrefabs)
                if (prefab != null && prefab.ItemId > 0) templates.TryAdd(prefab.ItemId, prefab);
            foreach (var root in gameObject.scene.GetRootGameObjects())
                foreach (var pickup in root.GetComponentsInChildren<ItemPickup>(true))
                {
                    pickup.Spawner = this;
                    if (pickup.ItemId > 0) templates.TryAdd(pickup.ItemId, pickup);
                }
        }

        public void NotifyPickedUp(ItemPickup pickup, BaseCharacterController collector)
        {
            if (pickup != null)
                pickup.gameObject.SetActive(false);
        }

        public void Spawn(int itemId, Vector3 position)
        {
            if (!templates.TryGetValue(itemId, out var template) || template == null)
            {
                Debug.LogWarning($"[LocalItemSpawner] 아이템 {itemId} 프리팹 또는 씬 원본이 없습니다.", this);
                return;
            }
            var pickup = Instantiate(template, position, Quaternion.identity);
            if (pickup.gameObject.scene != gameObject.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(pickup.gameObject, gameObject.scene);
            pickup.Spawner = this;
            pickup.gameObject.SetActive(true);
        }
    }
}

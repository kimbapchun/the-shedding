using TheShedding.Characters;
using TheShedding.GameManagement;
using TheShedding.InventorySystem;
using UnityEngine;

namespace TheShedding.UI
{
    /// <summary>
    /// 오프라인/에디터 테스트용 HUD 바인더. 씬에 로컬 캐릭터 하나가 미리 배치된 상태를 전제한다.
    /// 네트워크 환경에서는 이 컴포넌트 대신 Network 어댑터가 OnNetworkSpawn에서 <see cref="HUDRoot.Bind"/>를 호출한다.
    /// </summary>
    public class LocalHUDBinder : MonoBehaviour
    {
        [SerializeField] private HUDRoot hudRoot;
        [SerializeField] private BaseCharacterController character;
        [SerializeField] private Inventory inventory;
        [SerializeField] private GameManager gameManager;

        private void Start()
        {
            if (hudRoot == null) return;
            hudRoot.Bind(character, inventory, gameManager);
        }

        private void OnDestroy()
        {
            if (hudRoot != null) hudRoot.Unbind();
        }
    }
}

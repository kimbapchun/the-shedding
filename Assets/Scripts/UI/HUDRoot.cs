using TheShedding.Characters;
using TheShedding.GameManagement;
using TheShedding.InventorySystem;
using UnityEngine;

namespace TheShedding.UI
{
    /// <summary>
    /// 씬 Canvas의 루트. 소유 캐릭터가 결정되면 외부에서 <see cref="Bind"/>를 호출해
    /// 각 HUD 컴포넌트에 참조를 주입한다. HUD 쪽에서 캐릭터를 찾아다니지 않는다.
    ///
    /// 네트워크 환경에서는 씬의 네트워크 HUD 바인더가 로컬 플레이어를 전달한다.
    /// 로컬/오프라인 테스트에서는 <see cref="LocalHUDBinder"/>가 호출한다.
    /// </summary>
    public class HUDRoot : MonoBehaviour
    {
        [SerializeField] private HUD.InventoryHUD inventoryHUD;
        [SerializeField] private HUD.SkillCooldownHUD skillCooldownHUD;
        [SerializeField] private HUD.MissionHUD missionHUD;
        [SerializeField] private HUD.ProfilePortraitHUD profilePortraitHUD;

        public void Bind(BaseCharacterController character, Inventory inventory, GameManager gameManager)
        {
            if (inventoryHUD != null)
            {
                inventoryHUD.gameObject.SetActive(inventory != null);
                inventoryHUD.Bind(inventory);
            }
            if (skillCooldownHUD != null)
            {
                skillCooldownHUD.gameObject.SetActive(character != null);
                skillCooldownHUD.Bind(character);
            }
            if (profilePortraitHUD != null)
            {
                profilePortraitHUD.gameObject.SetActive(character != null);
                profilePortraitHUD.Bind(character);
            }
            if (missionHUD != null)
            {
                missionHUD.ShowRole(character != null ? character.Role : Role.Unassigned);
                missionHUD.Bind(gameManager);
            }
        }

        public void Unbind()
        {
            if (inventoryHUD != null)       inventoryHUD.Unbind();
            if (skillCooldownHUD != null)   skillCooldownHUD.Unbind();
            if (profilePortraitHUD != null) profilePortraitHUD.Unbind();
            if (missionHUD != null)         missionHUD.Unbind();
        }
    }
}

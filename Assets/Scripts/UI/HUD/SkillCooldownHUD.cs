using TheShedding.Characters;
using UnityEngine;

namespace TheShedding.UI.HUD
{
    /// <summary>
    /// 스킬·공격 쿨타임 HUD. endTime 방식(<c>Time.time &lt; endTime</c>) 상태를 매 프레임 폴링해 채움을 그린다.
    ///
    /// 바인딩 포인트:
    ///  - FamilyController의 attackCooldownEndTime / skillCooldownEndTime
    ///  - RobberController의 쿨타임 (추후 공개 API 필요 시 Controller에서 노출)
    /// 현재 FamilyController의 쿨타임 필드는 protected이므로, 공개 getter(IReadOnlyCooldown 등)를 추가한 뒤
    /// 여기서 참조하도록 결선한다. 이벤트 기반이 아니라 폴링 — Update에서 remaining = endTime - Time.time.
    /// </summary>
    public class SkillCooldownHUD : MonoBehaviour
    {
        private BaseCharacterController boundCharacter;

        public void Bind(BaseCharacterController character)
        {
            boundCharacter = character;
            // TODO: 캐릭터 타입에 따라 노출 가능한 쿨타임 소스를 결선
        }

        public void Unbind()
        {
            boundCharacter = null;
        }

        private void Update()
        {
            if (boundCharacter == null) return;
            // TODO: remainingAttack = attackCooldownEndTime - Time.time
            // TODO: remainingSkill  = skillCooldownEndTime  - Time.time
            // TODO: 각 Image.fillAmount = Mathf.Clamp01(remaining / duration)
        }
    }
}

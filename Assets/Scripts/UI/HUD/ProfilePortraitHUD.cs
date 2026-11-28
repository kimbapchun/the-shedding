using TheShedding.Characters;
using UnityEngine;

namespace TheShedding.UI.HUD
{
    /// <summary>
    /// 프로필 초상화 HUD. 역할 초상화 + 생명 세그먼트 + 상태이상 아이콘을 표시한다.
    ///
    /// 바인딩 포인트:
    ///  - BaseCharacterController.OnLifeChanged(int)
    ///  - BaseCharacterController.OnStatusChanged(StatusEffect)
    ///  - BaseCharacterController.OnDied()
    /// 역할(Role) 자체는 캐릭터 타입(Family/Robber/각 sealed 서브타입)으로 판별하거나,
    /// GameManager.GetRole(playerId)로 해석한다 — 바인딩 전략은 결선 시 결정.
    /// </summary>
    public class ProfilePortraitHUD : MonoBehaviour
    {
        private BaseCharacterController boundCharacter;

        public void Bind(BaseCharacterController character)
        {
            Unbind();
            boundCharacter = character;
            if (boundCharacter == null) return;

            boundCharacter.OnLifeChanged += HandleLifeChanged;
            boundCharacter.OnStatusChanged += HandleStatusChanged;
            boundCharacter.OnDied += HandleDied;

            // TODO: 초기 스냅샷 (CurrentLifeSegments / CurrentStatusEffect) 반영 + 역할 초상화 설정
        }

        public void Unbind()
        {
            if (boundCharacter == null) return;
            boundCharacter.OnLifeChanged -= HandleLifeChanged;
            boundCharacter.OnStatusChanged -= HandleStatusChanged;
            boundCharacter.OnDied -= HandleDied;
            boundCharacter = null;
        }

        private void HandleLifeChanged(int life) { /* TODO */ }
        private void HandleStatusChanged(StatusEffect status) { /* TODO */ }
        private void HandleDied() { /* TODO */ }
    }
}

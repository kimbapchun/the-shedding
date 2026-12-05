using System;
using TheShedding.Characters;
using TheShedding.GameManagement;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheShedding.UI.HUD
{
    /// <summary>
    /// 스킬/공격 쿨타임 HUD. 매 프레임 (endTime - Time.time)을 폴링한다.
    /// 아래 레이어(skillIcon)는 항상 캐릭터의 스킬 아이콘을 보여주고, 위 레이어(cooldownOverlay)가
    /// Filled Horizontal로 쿨다운 진행도를 덮어 가린다. fillAmount가 0이 되면 아이콘만 남는다.
    /// FamilyController는 Attack/Skill 둘 다, RobberController는 Skill만 지원.
    /// </summary>
    public class SkillCooldownHUD : MonoBehaviour
    {
        public enum CooldownSource { Attack, Skill }

        [Header("Source")]
        [SerializeField] private CooldownSource source = CooldownSource.Skill;

        [Header("Targets")]
        [Tooltip("아래 레이어. 캐릭터 Role에 맞는 스킬 아이콘이 매핑되면 자동 교체된다.")]
        [SerializeField] private Image skillIcon;
        [Tooltip("위 레이어. Image Type=Filled, Fill Method=Horizontal, Fill Origin=Left 권장.")]
        [SerializeField] private Image cooldownOverlay;
        [SerializeField] private TMP_Text remainingText;

        [Header("Skill Icons by Role")]
        [Tooltip("매핑 없는 Role은 skillIcon의 프리팹 기본값을 유지한다.")]
        [SerializeField] private RoleSkillIcon[] skillIcons;

        [Header("Remaining Text")]
        [Tooltip("0: 소수점 없음(1,2,3...), 1: 소수점 1자리(1.5, 0.3...)")]
        [SerializeField, Min(0)] private int remainingDecimals = 1;
        [Tooltip("남은 쿨타임이 이 값 미만이면 remainingText를 비운다.")]
        [SerializeField, Min(0f)] private float hideRemainingBelow = 0.05f;

        private BaseCharacterController boundCharacter;

        public void Bind(BaseCharacterController character)
        {
            boundCharacter = character;
            if (boundCharacter != null) ApplySkillIcon(boundCharacter.Role);
            Render();
        }

        public void Unbind()
        {
            boundCharacter = null;
            if (cooldownOverlay != null) cooldownOverlay.fillAmount = 0f;
            if (remainingText != null) remainingText.text = string.Empty;
        }

        private void Update()
        {
            if (boundCharacter == null) return;
            Render();
        }

        private void Render()
        {
            if (cooldownOverlay == null) return;

            if (!TryGetCooldown(out float endTime, out float duration) || duration <= 0f)
            {
                cooldownOverlay.fillAmount = 0f;
                if (remainingText != null) remainingText.text = string.Empty;
                return;
            }

            float remaining = Mathf.Max(0f, endTime - Time.time);
            cooldownOverlay.fillAmount = Mathf.Clamp01(remaining / duration);

            if (remainingText == null) return;
            remainingText.text = remaining < hideRemainingBelow
                ? string.Empty
                : remaining.ToString("F" + remainingDecimals);
        }

        private void ApplySkillIcon(Role role)
        {
            if (skillIcon == null || skillIcons == null) return;
            foreach (var entry in skillIcons)
            {
                if (entry.role == role)
                {
                    skillIcon.sprite = entry.sprite;
                    return;
                }
            }
            // 매핑 없으면 프리팹 기본값 유지 (아이콘 PNG가 아직 안 준비된 Role도 자연스럽게 대응).
        }

        private bool TryGetCooldown(out float endTime, out float duration)
        {
            if (boundCharacter is FamilyController family)
            {
                if (source == CooldownSource.Attack)
                {
                    endTime = family.AttackCooldownEndTime;
                    duration = family.AttackCooldownDuration;
                }
                else
                {
                    endTime = family.SkillCooldownEndTime;
                    duration = family.SkillCooldownDuration;
                }
                return true;
            }

            // Robber는 Attack 쿨타임이 없다. Skill(플래시라이트 토글)만 지원.
            if (source == CooldownSource.Skill && boundCharacter is RobberController robber)
            {
                endTime = robber.SkillCooldownEndTime;
                duration = robber.SkillCooldownDuration;
                return true;
            }

            endTime = 0f;
            duration = 0f;
            return false;
        }

        [Serializable]
        private struct RoleSkillIcon
        {
            public Role role;
            public Sprite sprite;
        }
    }
}

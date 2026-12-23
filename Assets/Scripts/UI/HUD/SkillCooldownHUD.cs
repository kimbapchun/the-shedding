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

        // 양자화된 마지막 표시값. 같으면 TMP 세팅 자체를 생략해 GC를 피한다.
        private int lastRemainingQuantum = int.MinValue;
        // remainingDecimals로부터 유도되는 캐시 — Awake/OnValidate에서 갱신.
        private string remainingTmpFormat = "{0:1}";
        private float remainingQuantumScale = 10f;

        private void Awake()
        {
            BuildRemainingFormat();
            if (remainingText != null || (cooldownOverlay == null && skillIcon == null)) return;
            var anchor = cooldownOverlay != null ? cooldownOverlay : skillIcon;
            var label = new GameObject("Remaining", typeof(RectTransform), typeof(TextMeshProUGUI));
            label.transform.SetParent(anchor.transform, false);
            remainingText = label.GetComponent<TextMeshProUGUI>();
            remainingText.raycastTarget = false;
            remainingText.alignment = TextAlignmentOptions.Center;
            remainingText.enableAutoSizing = true;
            remainingText.fontSizeMin = 8;
            remainingText.fontSizeMax = 24;
            var rect = remainingText.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

#if UNITY_EDITOR
        private void OnValidate() => BuildRemainingFormat();
#endif

        private void BuildRemainingFormat()
        {
            int decimals = Mathf.Max(0, remainingDecimals);
            remainingTmpFormat = decimals <= 0 ? "{0}" : "{0:" + decimals + "}";
            remainingQuantumScale = decimals <= 0 ? 1f : Mathf.Pow(10f, decimals);
        }

        public void Bind(BaseCharacterController character)
        {
            boundCharacter = character;
            if (boundCharacter != null) ApplySkillIcon(boundCharacter.Role);
            lastRemainingQuantum = int.MinValue;
            Render();
        }

        public void Unbind()
        {
            boundCharacter = null;
            if (cooldownOverlay != null) cooldownOverlay.fillAmount = 0f;
            if (remainingText != null) remainingText.text = string.Empty;
            lastRemainingQuantum = int.MinValue;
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
                ClearRemainingText();
                return;
            }

            float remaining = Mathf.Max(0f, endTime - Time.time);
            cooldownOverlay.fillAmount = Mathf.Clamp01(remaining / duration);

            if (remainingText == null) return;

            if (remaining < hideRemainingBelow)
            {
                ClearRemainingText();
                return;
            }

            // 소수 자리에 맞춰 양자화. 같은 틱이면 TMP 호출 생략.
            int quantum = Mathf.FloorToInt(remaining * remainingQuantumScale);
            if (quantum == lastRemainingQuantum) return;
            lastRemainingQuantum = quantum;
            remainingText.SetText(remainingTmpFormat, remaining);
        }

        private void ClearRemainingText()
        {
            if (remainingText == null) return;
            if (lastRemainingQuantum == int.MinValue) return;
            remainingText.text = string.Empty;
            lastRemainingQuantum = int.MinValue;
        }

        private void ApplySkillIcon(Role role)
        {
            if (skillIcon == null) return;
            int glyph = source == CooldownSource.Attack ? 11 : role switch
            {
                Role.Mother => 4, Role.Baby => 6, Role.Dog => 7, Role.Father => 8,
                Role.Robber => 10, _ => -1
            };
            if (glyph >= 0) skillIcon.sprite = HudGlyphs.Get(glyph);
            if (skillIcons == null) return;
            foreach (var entry in skillIcons)
            {
                if (entry.role == role && entry.sprite != null)
                {
                    skillIcon.sprite = entry.sprite;
                    return;
                }
            }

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

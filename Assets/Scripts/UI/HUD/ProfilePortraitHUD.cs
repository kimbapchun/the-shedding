using TMPro;
using System;
using TheShedding.Characters;
using TheShedding.GameManagement;
using UnityEngine;
using UnityEngine.UI;

namespace TheShedding.UI.HUD
{
    /// <summary>
    /// 프로필 초상화 HUD. 역할 초상화 + 체력바(Left/Center/Right 조각).
    /// 체력바 조각 수는 캐릭터의 MaxLifeSegments에 맞춰 Left/Right는 항상, Center는 (Max-2)개 활성화한다.
    /// </summary>
    public class ProfilePortraitHUD : MonoBehaviour
    {
        [Tooltip("역할 이름. 프리팹의 RoleLabel을 연결한다. 글꼴·위치는 프리팹에서 조정한다.")]
        [SerializeField] private TMP_Text roleLabel;

        private void RenderRole(Role role)
        {
            if (roleLabel == null) return;
            roleLabel.text = role.ToString();
            roleLabel.gameObject.SetActive(role != Role.Unassigned);
        }

        [Header("Portrait")]
        [SerializeField] private Image portrait;
        [SerializeField] private RolePortrait[] rolePortraits;

        [Header("Health Bar — Segments")]
        [SerializeField] private Image leftSegment;
        [SerializeField] private Image rightSegment;
        [SerializeField] private Image[] centerSegments;

        [Header("Health Bar — Sprites")]
        [SerializeField] private Sprite leftFull;
        [SerializeField] private Sprite leftEmpty;
        [SerializeField] private Sprite centerFull;
        [SerializeField] private Sprite centerEmpty;
        [SerializeField] private Sprite rightFull;
        [SerializeField] private Sprite rightEmpty;

        [Header("Death")]
        [SerializeField] private Color deadPortraitTint = new Color(0.4f, 0.4f, 0.4f, 1f);

        private BaseCharacterController boundCharacter;
        private Color livingPortraitTint = Color.white;

        public void Bind(BaseCharacterController character)
        {
            Unbind();
            boundCharacter = character;
            if (boundCharacter == null) return;

            boundCharacter.OnLifeChanged += HandleLifeChanged;
            boundCharacter.OnDied += HandleDied;

            ApplyPortrait(boundCharacter.Role);
            RenderHealth(boundCharacter.CurrentLifeSegments, boundCharacter.MaxLifeSegments);
            if (boundCharacter.CurrentLifeSegments <= 0) HandleDied();
        }

        public void Unbind()
        {
            RenderRole(Role.Unassigned);
            if (boundCharacter == null) return;
            boundCharacter.OnLifeChanged -= HandleLifeChanged;
            boundCharacter.OnDied -= HandleDied;
            boundCharacter = null;
        }

        private void HandleLifeChanged(int life)
        {
            if (boundCharacter == null) return;
            RenderHealth(life, boundCharacter.MaxLifeSegments);
        }

        private void HandleDied()
        {
            if (portrait != null) portrait.color = deadPortraitTint;
        }

        private void ApplyPortrait(Role role)
        {
            RenderRole(role);
            if (portrait == null) return;
            portrait.color = livingPortraitTint;
            portrait.enabled = false;
            if (role == Role.Robber)
            {
                portrait.sprite = HudGlyphs.Get(5);
                portrait.enabled = true;
            }
            if (rolePortraits == null) return;
            foreach (var entry in rolePortraits)
            {
                if (entry.role == role && entry.sprite != null)
                {
                    portrait.sprite = entry.sprite;
                    portrait.enabled = entry.sprite != null;
                    return;
                }
            }
        }

        private void RenderHealth(int current, int max)
        {
            // Left: max >= 1이면 항상 활성, current >= 1이면 Full.
            if (leftSegment != null)
            {
                bool active = max >= 1;
                leftSegment.gameObject.SetActive(active);
                if (active) leftSegment.sprite = current >= 1 ? leftFull : leftEmpty;
            }

            // Right: max >= 2이면 활성, current >= max이면 Full.
            if (rightSegment != null)
            {
                bool active = max >= 2;
                rightSegment.gameObject.SetActive(active);
                if (active) rightSegment.sprite = current >= max ? rightFull : rightEmpty;
            }

            // Center: 필요 수(=max-2)만큼 활성, 왼쪽부터 index 1, 2, ... (current > 1 + i이면 Full).
            int centerCount = Mathf.Max(0, max - 2);
            if (centerSegments == null) return;
            for (int i = 0; i < centerSegments.Length; i++)
            {
                var img = centerSegments[i];
                if (img == null) continue;
                if (i < centerCount)
                {
                    img.gameObject.SetActive(true);
                    img.sprite = current > 1 + i ? centerFull : centerEmpty;
                }
                else
                {
                    img.gameObject.SetActive(false);
                }
            }
        }

        [Serializable]
        private struct RolePortrait
        {
            public Role role;
            public Sprite sprite;
        }
    }
}

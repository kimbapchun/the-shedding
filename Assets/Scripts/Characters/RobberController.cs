using UnityEngine;

namespace TheShedding.Characters
{
    public abstract class RobberController : BaseCharacterController
    {
        [Header("KnockedDown Recovery")]
        [SerializeField] private float struggleGaugeMax = 100f;

        [Header("Skill")]
        [SerializeField] protected float skillCooldownDuration = 3f;

        private float struggleGauge;
        protected float skillCooldownEndTime;

        protected bool IsSkillReady => Time.time >= skillCooldownEndTime;

        public float SkillCooldownEndTime => skillCooldownEndTime;
        public float SkillCooldownDuration => skillCooldownDuration;

        public void SynchronizeSkillCooldown(float remaining)
            => skillCooldownEndTime = Time.time + Mathf.Max(0f, remaining);

        protected virtual void StartSkillCooldown()
        {
            skillCooldownEndTime = Time.time + skillCooldownDuration;
        }

        // ── 이동 (KnockedDown 중 차단) ────────────────────────────────────

        public override void Move(Vector2 input, bool sprintPressed)
        {
            if (CurrentStatusEffect == StatusEffect.KnockedDown)
            {
                StopMovement();
                return;
            }
            base.Move(input, sprintPressed);
        }

        // ── Unity 생명주기 ────────────────────────────────────────────────

        protected override void Update()
        {
            if (CurrentStatusEffect == StatusEffect.KnockedDown)
                return;

            base.Update();
        }

        protected override bool CanAct() =>
            base.CanAct() && CurrentStatusEffect != StatusEffect.KnockedDown;

        // ── 버둥거림 게이지 ───────────────────────────────────────────────

        public void AddStruggleProgress(float amount)
        {
            if (CurrentStatusEffect != StatusEffect.KnockedDown) return;

            struggleGauge += amount;
            if (struggleGauge >= struggleGaugeMax)
            {
                struggleGauge = 0f;
                ApplyStatusEffect(StatusEffect.None, 0f);
            }
        }

        // ── 아이템 회복 ───────────────────────────────────────────────────

        public virtual void Recover(int amount)
        {
            if (CurrentStatusEffect == StatusEffect.KnockedDown) return;
            ApplyHeal(amount);
            ApplyStatusEffect(StatusEffect.None, 0f);
        }
    }
}

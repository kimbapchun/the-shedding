using System.Collections.Generic;
using TheShedding.GameManagement;
using UnityEngine;

namespace TheShedding.Characters
{
    public sealed class DogController : FamilyController
    {
        public override Role Role => Role.Dog;

        [Header("Bite Attack")]
        [SerializeField] private float biteRange = 0.9f;
        [SerializeField] private LayerMask attackTargetLayer;
        [SerializeField] private float limpAndBleedDuration = 10f;

        [Header("Bark")]
        [SerializeField] private float barkRadius = 8f;

        private static readonly Collider[] AttackBuffer = new Collider[8];

        protected override void Awake()
        {
            moveSpeed = 6f;
            BodyScale = 1;
            maxLifeSegments = 2;
            attackCooldownDuration = 0.8f;
            skillCooldownDuration = 5f;
            base.Awake();
        }

        // KnockedDown 강도는 즉사, 일반 강도는 LimpAndBleed 부여
        private readonly HashSet<BaseCharacterController> attackTargets = new();

        protected override bool TryAttack()
        {
            attackTargets.Clear();
            int count = Physics.OverlapSphereNonAlloc(
                transform.position, biteRange, AttackBuffer, attackTargetLayer);

            bool hit = false;
            for (int i = 0; i < count; i++)
            {
                var col = AttackBuffer[i];
                if (col.gameObject == gameObject) continue;
                var target = col.GetComponentInParent<RobberController>();
                if (target == null || !target.IsAlive() || !attackTargets.Add(target)) continue;

                if (target.CurrentStatusEffect == StatusEffect.KnockedDown)
                    target.TakeDamage(target.CurrentLifeSegments);
                else
                    target.TakeStatusEffect(StatusEffect.LimpAndBleed, limpAndBleedDuration);

                hit = true;
            }
            return hit;
        }

        protected override bool UseSkill()
        {
            // TODO: SoundDetectionSystem.RevealNearbyNoise(transform.position, barkRadius)
            return false;
        }

        protected override void OnDrawGizmosSelected()
        {
            base.OnDrawGizmosSelected();
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(transform.position, biteRange);
            Gizmos.color = new Color(1f, 0.5f, 0f, 0.3f);
            Gizmos.DrawWireSphere(transform.position, barkRadius);
        }
    }
}

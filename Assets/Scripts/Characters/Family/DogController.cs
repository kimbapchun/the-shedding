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

        private readonly Dictionary<RobberController, Vector3> previousPositions = new();
        private readonly Dictionary<RobberController, float> heard = new();
        private readonly List<Vector3> marks = new();
        private float nextSample, visibleUntil;
        public event System.Action<Vector3[]> OnBarked;

        private readonly List<RobberController> goneRobbers = new();

        /// <summary>켜져 있으면 스스로 소음을 샘플링하고 표시한다. 끄면 SampleNoise 호출과 OnBarked 처리를 외부가 맡는다.</summary>
        public bool HandlesNoiseItself { get; set; } = true;

        public void SampleNoise()
        {
            if (!IsAlive())
            {
                previousPositions.Clear();
                heard.Clear();
                return;
            }
            if (Time.time < nextSample) return;
            nextSample = Time.time + 0.2f;
            ForgetDestroyedRobbers();
            foreach (var robber in FindObjectsByType<RobberController>(FindObjectsSortMode.None))
            {
                var point = robber.transform.position;
                if (previousPositions.TryGetValue(robber, out var last)
                    && (point - last).sqrMagnitude > 0.01f && !robber.IsSitting && !robber.IsLying)
                    heard[robber] = Time.time;
                previousPositions[robber] = point;
            }
        }

        private void ForgetDestroyedRobbers()
        {
            goneRobbers.Clear();
            foreach (var robber in previousPositions.Keys)
                if (robber == null) goneRobbers.Add(robber);
            foreach (var robber in goneRobbers)
            {
                previousPositions.Remove(robber);
                heard.Remove(robber);
            }
            goneRobbers.Clear();
        }

        private void LateUpdate()
        {
            if (HandlesNoiseItself) SampleNoise();
        }

        protected override bool UseSkill()
        {
            var points = new List<Vector3>();
            foreach (var entry in heard)
            {
                var target = entry.Key;
                if (target == null || !target.IsAlive() || target.IsSitting || target.IsLying
                    || Time.time - entry.Value > 0.6f) continue;
                var point = previousPositions[target];
                if ((point - transform.position).sqrMagnitude <= barkRadius * barkRadius) points.Add(point);
            }
            var heardPoints = points.ToArray();
            OnBarked?.Invoke(heardPoints);
            if (HandlesNoiseItself) ShowNoise(heardPoints);
            return true;
        }

        public void ShowNoise(Vector3[] points)
        {
            marks.Clear();
            marks.AddRange(points);
            visibleUntil = Time.time + 2f;
        }

        private void OnGUI()
        {
            if (Time.time >= visibleUntil || !IsAlive() || Camera.main == null) return;
            if (marks.Count == 0) GUI.Box(new Rect(Screen.width / 2f - 75, 96, 150, 28), "No noise nearby");
            foreach (var point in marks)
            {
                var p = Camera.main.WorldToScreenPoint(point + Vector3.up);
                if (p.z > 0f) GUI.Box(new Rect(p.x - 32, Screen.height - p.y - 14, 64, 28), "Noise!");
            }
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

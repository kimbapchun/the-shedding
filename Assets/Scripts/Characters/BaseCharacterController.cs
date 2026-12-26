using System;
using TheShedding.GameManagement;
using TheShedding.InventorySystem;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TheShedding.Characters
{
    [RequireComponent(typeof(Rigidbody))]
    public abstract class BaseCharacterController : MonoBehaviour
    {
        // ── 인스펙터 설정 ────────────────────────────────────────────────

        [Header("Movement")]
        [SerializeField] protected float moveSpeed = 5f;
        [SerializeField] private float runSpeedMultiplier = 1.5f;
        [SerializeField] private float turnSpeed = 10f;
        [SerializeField] private float sittingSpeedMultiplier = 0.6f;
        [SerializeField] private float lyingSpeedMultiplier = 0.4f;
        [SerializeField] public int BodyScale = 2;

        [Header("Trap")]
        [SerializeField] private float trapSlowMultiplier = 0.5f;
        public bool CanPassNarrowPath => BodyScale <= 2;

        [Header("Life")]
        [SerializeField] protected int maxLifeSegments = 3;

        [Header("Interact")]
        [Tooltip("플레이어와 상호작용 대상 사이의 최대 거리. 로컬 조준 선택과 서버 재검증 모두 이 값을 쓴다.")]
        [SerializeField] protected float interactRadius = 4f;
        [Tooltip("조준 Raycast 최대 거리. 카메라 원점이 플레이어 뒤쪽이라 interactRadius보다 넉넉해야 한다.")]
        [SerializeField] protected float interactRaycastDistance = 10f;
        [Tooltip("조준 Raycast가 실패했을 때 반경 안 Interactable 중 조준 벡터와 이 각도(도) 이내인 것 중 가장 가까운 각도를 선택한다. 너무 크면 촘촘한 캐비닛 문에서 옆 문이 잘못 잡힌다.")]
        [SerializeField, Range(0f, 90f)] protected float interactFallbackAngle = 15f;
        [SerializeField] protected LayerMask interactableLayer;
        [Tooltip("조준 Raycast와 가려짐 체크 LineCast가 '가로막힘'으로 취급할 레이어. Interactable + 벽/가구(Default) 포함 권장. Player·Ignore Raycast는 제외.")]
        [SerializeField] protected LayerMask interactBlockerMask = (1 << 0) | (1 << 7);

        // ── 런타임 상태 ──────────────────────────────────────────────────

        public abstract Role Role { get; }
        public int MaxLifeSegments => maxLifeSegments;

        public bool NetworkSimulation { get; set; }
        public bool IsActionAllowed => CanAct();
        public float StatusEffectEndTime => statusEffectEndTime;
        public float TrapSlowEndTime => trapSlowEndTime;

        // 비소유 컨트롤러가 꺼져 있어도 네트워크 서버가 직접 호출한다.
        public void TickStatusEffects()
        {
            if (CurrentStatusEffect != StatusEffect.None && CurrentStatusEffect != StatusEffect.KnockedDown
                && Time.time >= statusEffectEndTime)
                ApplyStatusEffect(StatusEffect.None, 0f);
        }

        public void ApplyReplicatedState(int life, StatusEffect status, float statusRemaining, float slowRemaining,
            bool sitting = false, bool lying = false)
        {
            if (CurrentLifeSegments != life)
            {
                bool died = CurrentLifeSegments > 0 && life <= 0;
                CurrentLifeSegments = life;
                OnLifeChanged?.Invoke(life);
                if (died)
                {
                    OnDied?.Invoke();
                    OnDeath();
                }
            }
            CurrentStatusEffect = status;
            statusEffectEndTime = Time.time + Mathf.Max(0f, statusRemaining);
            trapSlowEndTime = Time.time + Mathf.Max(0f, slowRemaining);
            OnStatusChanged?.Invoke(status);
            OnStatusEffectApplied(status);
            IsSitting = sitting;
            IsLying = lying;
            if (animator != null)
            {
                animator.SetBool(HashIsSitting, sitting);
                animator.SetBool(HashIsLying, lying);
            }
            if (!CanAct()) StopMovement();
        }

        public int CurrentLifeSegments { get; protected set; }
        public StatusEffect CurrentStatusEffect { get; protected set; }
        protected float statusEffectEndTime;
        private float trapSlowEndTime;
        public bool IsTrapped => Time.time < trapSlowEndTime;
        public bool IsSitting { get; protected set; }
        public bool IsLying { get; protected set; }
        private bool wasJumping;

        // ── 이벤트 ───────────────────────────────────────────────────────

        public event Action<int> OnLifeChanged;
        public event Action<StatusEffect> OnStatusChanged;
        public event Action OnDied;

        // ── 컴포넌트 레퍼런스 ────────────────────────────────────────────

        protected Rigidbody rb;
        protected Animator animator;
        private Camera cam;
        private Collider bodyCollider;

        // ── 상수 ─────────────────────────────────────────────────────────

        private const float BleedSpeedMultiplier = 0.5f;
        private const float SlopeCheckExtraRatio = 0.7f;
        private const float MinSlopeAngle = 2f;
        private const float MaxSlopeAngle = 60f;
        private const float CeilingSkin = 0.02f;

        // ── 애니메이터 파라미터 해시 ──────────────────────────────────────

        protected static readonly int HashIsWalking   = Animator.StringToHash("isWalking");
        protected static readonly int HashIsSprinting = Animator.StringToHash("isSprinting");
        protected static readonly int HashIsLimping   = Animator.StringToHash("isLimping");
        protected static readonly int HashIsSitting   = Animator.StringToHash("isSitting");
        protected static readonly int HashIsLying     = Animator.StringToHash("isLying");
        protected static readonly int HashIsJumping   = Animator.StringToHash("isJumping");
        protected static readonly int HashIsDead      = Animator.StringToHash("isDead");

        private static readonly int JumpStateHash = Animator.StringToHash("Jump");

        // ── 물리 버퍼 (NonAlloc) ─────────────────────────────────────────
        private static readonly RaycastHit[] GroundHitBuffer = new RaycastHit[8];
        // 반경 4m 안에 캐비닛 문 60+개 + 일반 Interactable이 들어올 수 있어 넉넉히 64. 넘치면 조준한 문이 누락될 수 있다.
        private static readonly Collider[] InteractBuffer = new Collider[64];
        // 조준 Raycast 경로상 겹칠 Collider 수를 커버하는 넉넉한 크기.
        private static readonly RaycastHit[] InteractRayBuffer = new RaycastHit[32];

        // ── Unity 생명주기 ────────────────────────────────────────────────

        protected virtual void Awake()
        {
            rb = GetComponent<Rigidbody>();
            animator = GetComponent<Animator>();
            cam = Camera.main;
            bodyCollider = GetComponent<CapsuleCollider>();

            rb.constraints = RigidbodyConstraints.FreezeRotation;

            if (animator != null)
                animator.applyRootMotion = true;

            CurrentLifeSegments = maxLifeSegments;
        }

        protected virtual void OnEnable() { }
        protected virtual void OnDisable() { }

        private void OnAnimatorMove()
        {
            bool isJumping = animator.GetCurrentAnimatorStateInfo(0).shortNameHash == JumpStateHash;

            // Jump 중에는 애니메이션 Y를 그대로 따라가야 하므로 중력을 꺼둔다.
            // 켜두면 linearVelocity.y가 계속 누적되어 착지 순간 급락한다.
            if (isJumping != wasJumping)
            {
                rb.useGravity = !isJumping;
                if (isJumping)
                {
                    Vector3 v = rb.linearVelocity;
                    v.y = 0f;
                    rb.linearVelocity = v;
                }
            }
            wasJumping = isJumping;

            if (isJumping)
            {
                float dy = animator.deltaPosition.y;
                // MovePosition은 충돌을 무시하므로 얇은 천장을 뚫지 않게 미리 막는다.
                if (dy > 0f && rb.SweepTest(Vector3.up, out RaycastHit ceiling, dy + CeilingSkin, QueryTriggerInteraction.Ignore))
                    dy = Mathf.Max(0f, ceiling.distance - CeilingSkin);

                Vector3 pos = rb.position;
                pos.y += dy;
                rb.MovePosition(pos);
            }
        }

        protected virtual void Update()
        {
            if (!NetworkSimulation) TickStatusEffects();
#if UNITY_EDITOR
            if (NetworkSimulation || Keyboard.current == null) return;
            if (Keyboard.current.pKey.isPressed)
                ApplyStatusEffect(StatusEffect.Limp, 0.5f);
            if (Keyboard.current.oKey.wasPressedThisFrame)
                TakeDamage(CurrentLifeSegments);
#endif
        }

        // ── 이동 ─────────────────────────────────────────────────────────

        protected void StopMovement()
        {
            if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
            if (animator != null)
            {
                animator.SetBool(HashIsWalking,   false);
                animator.SetBool(HashIsSprinting, false);
                animator.SetBool(HashIsLimping,   false);
            }
        }

        public virtual void Move(Vector2 input, bool sprintPressed)
        {
            if (!CanAct()) { StopMovement(); return; }
            bool isMoving    = input != Vector2.zero;
            bool isLimping   = CurrentStatusEffect == StatusEffect.Limp || CurrentStatusEffect == StatusEffect.LimpAndBleed;
            bool isSprinting = isMoving && !isLimping && !IsSitting && !IsLying && sprintPressed;

            float multiplier = GetSpeedMultiplier();
            if (isSprinting) multiplier *= runSpeedMultiplier;

            Vector3 moveDir  = GetMoveDirection(input);
            Vector3 velocity = moveDir * moveSpeed * multiplier;
            if (!wasJumping && TryGetGroundNormal(out Vector3 groundNormal))
            {
                float angle = Vector3.Angle(groundNormal, Vector3.up);
                if (angle >= MinSlopeAngle && angle <= MaxSlopeAngle)
                {
                    // 경사면을 따라 이동하고 중력을 상쇄해 멈춰 있을 때 미끄러지지 않게 한다.
                    velocity = Vector3.ProjectOnPlane(velocity, groundNormal);
                    rb.AddForce(-Physics.gravity, ForceMode.Acceleration);
                }
                else
                {
                    // 경사로 끝에서 평지로 넘어갈 때 남은 상승 속도로 튀어 오르지 않게 한다.
                    velocity.y = Mathf.Min(rb.linearVelocity.y, 0f);
                }
            }
            else
            {
                velocity.y = rb.linearVelocity.y;
            }
            rb.linearVelocity = velocity;

            if (animator != null)
            {
                animator.SetBool(HashIsSprinting, isSprinting);
                animator.SetBool(HashIsWalking,   isMoving && !isLimping && !isSprinting);
                animator.SetBool(HashIsLimping,   isMoving && isLimping);
            }

            if (isMoving)
            {
                Quaternion toRotation = Quaternion.LookRotation(moveDir, Vector3.up);
                transform.rotation = Quaternion.Lerp(transform.rotation, toRotation, turnSpeed * Time.deltaTime);
            }
        }

        private bool TryGetGroundNormal(out Vector3 normal)
        {
            normal = Vector3.up;
            if (bodyCollider == null) return false;

            Bounds b = bodyCollider.bounds;
            int mask = ~LayerMask.GetMask("Player", "Interactable");
            int count = Physics.RaycastNonAlloc(b.center, Vector3.down, GroundHitBuffer,
                b.extents.y * (1f + SlopeCheckExtraRatio), mask, QueryTriggerInteraction.Ignore);

            float closest = float.MaxValue;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = GroundHitBuffer[i];
                // 캐릭터 캡슐(자신·타인) 노멀 무시
                if (hit.collider.attachedRigidbody != null) continue;
                if (hit.distance >= closest) continue;
                closest = hit.distance;
                normal = hit.normal;
                found = true;
            }
            return found;
        }

        private Vector3 GetMoveDirection(Vector2 input)
        {
            if (cam == null)
                return new Vector3(input.x, 0f, input.y);

            Vector3 forward = cam.transform.forward;
            Vector3 right   = cam.transform.right;
            forward.y = 0f;
            right.y   = 0f;
            forward.Normalize();
            right.Normalize();

            return forward * input.y + right * input.x;
        }

        protected virtual float GetSpeedMultiplier()
        {
            if (IsLying)   return lyingSpeedMultiplier;
            if (IsSitting) return sittingSpeedMultiplier;
            if (IsTrapped) return trapSlowMultiplier;
            return CurrentStatusEffect switch
            {
                StatusEffect.LimpAndBleed => BleedSpeedMultiplier,
                _ => 1f
            };
        }

        public void ApplyTrapSlow(float duration)
        {
            trapSlowEndTime = Time.time + duration;
        }

        // ── 상호작용 ──────────────────────────────────────────────────────

        /// <summary>
        /// 카메라 조준 Raycast로 가장 앞에 있는 Interactable을 선택한다. 거리/CanInteract 체크까지
        /// 통과한 대상만 반환한다. 서버는 이 결과를 다시 호출하지 않고, <see cref="TryInteractWith"/>로
        /// 거리만 재검증한다. 카메라가 없거나 행동 불가 상태면 null.
        /// </summary>
        public IInteractable FindInteractTarget()
        {
            if (!CanAct() || cam == null) return null;

            Vector3 origin = cam.transform.position;
            Vector3 forward = cam.transform.forward;
            Vector3 playerPos = transform.position;
            Vector3 playerFwd = transform.forward;

            // 1차: 조준 Raycast. 3인칭 카메라가 캐릭터 뒤쪽에 있으면 Ray가 캐릭터 등 뒤의 콜라이더부터
            // 지나가므로 RaycastNonAlloc으로 전체 hit을 받아 "캐릭터 앞쪽" + "벽보다 가까운 Interactable"만
            // 선택한다. 열린 문(isTrigger)은 Interactable로 유효하지만 blocker(벽)로는 보지 않는다.
            int rayCount = Physics.RaycastNonAlloc(origin, forward, InteractRayBuffer,
                interactRaycastDistance, interactBlockerMask, QueryTriggerInteraction.Collide);
            if (rayCount == InteractRayBuffer.Length)
                Debug.LogWarning($"[Interact] Raycast 버퍼({InteractRayBuffer.Length}) 가득 참 — 더 먼 Interactable이 누락됐을 수 있음. 버퍼 크기 증가 검토.");
            IInteractable bestHit = null;
            float bestHitDist = float.MaxValue;
            float wallDist = float.MaxValue;
            for (int i = 0; i < rayCount; i++)
            {
                var hit = InteractRayBuffer[i];
                if (Vector3.Dot(hit.point - playerPos, playerFwd) < 0f) continue; // 캐릭터 등 뒤
                if (hit.collider.TryGetComponent<IInteractable>(out var t)
                    && IsWithinInteractRange(t) && t.CanInteract(this))
                {
                    if (hit.distance < bestHitDist) { bestHitDist = hit.distance; bestHit = t; }
                }
                else if (!hit.collider.isTrigger)
                {
                    if (hit.distance < wallDist) wallDist = hit.distance;
                }
            }
            if (bestHit != null && bestHitDist <= wallDist) return bestHit;

            // 2차 fallback: 열린 문·회전한 콜라이더 때문에 Raycast가 비끗한 경우.
            // interactRadius 안 Interactable 중 pivot이 조준 벡터와 interactFallbackAngle 이내인 것 중
            // 각도가 가장 작은 것을 선택. pivot은 회전해도 안 움직이므로 열린 문도 원래 자리에서 선택 가능.
            // LineCast로 벽 가려짐도 체크.
            int count = Physics.OverlapSphereNonAlloc(
                transform.position, interactRadius, InteractBuffer, interactableLayer);
            if (count == InteractBuffer.Length)
                Debug.LogWarning($"[Interact] OverlapSphere 버퍼({InteractBuffer.Length}) 가득 참 — 조준한 대상이 누락됐을 수 있음. 버퍼 크기 증가 검토.");
            IInteractable best = null;
            float bestAngle = interactFallbackAngle;
            Vector3 sightOrigin = GetSightOrigin();
            for (int i = 0; i < count; i++)
            {
                var col = InteractBuffer[i];
                if (!col.TryGetComponent<IInteractable>(out var candidate)) continue;
                if (!candidate.CanInteract(this)) continue;
                if (IsOccluded(sightOrigin, col.transform)) continue;
                var pivot = col.transform.position;
                var dir = (pivot - origin).normalized;
                var angle = Vector3.Angle(forward, dir);
                if (angle < bestAngle)
                {
                    bestAngle = angle;
                    best = candidate;
                }
            }
            return best;
        }

        /// <summary>
        /// 지정된 Interactable에 대해 행동 가능·거리·CanInteract를 체크하고 Interact를 호출한다.
        /// 서버 재검증과 오프라인 로컬 실행에 공통으로 쓴다. 조준 선택은 <see cref="FindInteractTarget"/>.
        /// </summary>
        public void TryInteractWith(IInteractable target)
        {
            if (!CanAct() || target == null) return;
            if (!IsWithinInteractRange(target)) return;
            if (target is Component comp && IsOccluded(GetSightOrigin(), comp.transform)) return;
            if (!target.CanInteract(this)) return;
            target.Interact(this);
        }

        private Vector3 GetSightOrigin()
        {
            // 캐릭터 가슴 높이에서 쏘는 게 자연스럽다. bodyCollider.bounds.center는 world 좌표.
            return bodyCollider != null ? bodyCollider.bounds.center : transform.position + Vector3.up;
        }

        /// <summary>
        /// from → target 사이에 blocker가 있는지 LineCast로 확인. hit된 collider가 target 또는 그 자식이면
        /// 가려짐으로 보지 않는다(target 콜라이더 자체에 맞은 경우). 열린 문의 isTrigger는 Ignore로 통과.
        /// 캐비닛 문처럼 pivot(경첩)이 몸통 안쪽에 있는 경우를 피하려고 target의 Collider.bounds.center를 겨눈다.
        /// Collider가 없으면 Transform.position으로 폴백.
        /// </summary>
        private bool IsOccluded(Vector3 from, Transform target)
        {
            Vector3 to = target.TryGetComponent<Collider>(out var targetCol)
                ? targetCol.bounds.center
                : target.position;
            if (!Physics.Linecast(from, to, out var hit,
                    interactBlockerMask, QueryTriggerInteraction.Ignore))
                return false;
            return hit.collider.transform != target
                   && !hit.collider.transform.IsChildOf(target);
        }

        private bool IsWithinInteractRange(IInteractable target)
        {
            // Transform.position(pivot)까지의 거리는 큰 문·서랍에서 쉽게 interactRadius를 넘긴다.
            // 콜라이더 표면에서 가장 가까운 점 기준으로 재야 OverlapSphere와 비슷한 관용도가 나온다.
            if (target is not Component comp) return false;
            if (comp.TryGetComponent<Collider>(out var col))
            {
                var closest = col.ClosestPoint(transform.position);
                return Vector3.Distance(transform.position, closest) <= interactRadius;
            }
            return Vector3.Distance(transform.position, comp.transform.position) <= interactRadius;
        }

        // ── 상태이상 ──────────────────────────────────────────────────────

        public void TakeStatusEffect(StatusEffect type, float duration)
        {
            ApplyStatusEffect(type, duration);
        }

        protected void ApplyStatusEffect(StatusEffect type, float duration)
        {
            if (CurrentStatusEffect == StatusEffect.KnockedDown && type != StatusEffect.None)
                return;

            CurrentStatusEffect = type;
            statusEffectEndTime = Time.time + duration;
            OnStatusChanged?.Invoke(type);
            OnStatusEffectApplied(type);
        }

        protected virtual void OnStatusEffectApplied(StatusEffect type)
        {
            if (type != StatusEffect.KnockedDown) return;

            IsSitting = false;
            IsLying   = false;
            if (animator != null)
            {
                animator.SetBool(HashIsSitting, false);
                animator.SetBool(HashIsLying,   false);
            }
        }

        // ── 데미지 / 생사 ─────────────────────────────────────────────────

        // 방어력 등 추가 시 override
        protected virtual int CalculateDamage(int rawAmount) => rawAmount;

        protected virtual void ApplyDamage(int amount)
        {
            if (!IsAlive()) return;
            CurrentLifeSegments = Mathf.Max(0, CurrentLifeSegments - amount);
            OnLifeChanged?.Invoke(CurrentLifeSegments);
            OnDamageTaken(amount);
            if (!IsAlive())
            {
                OnDied?.Invoke();
                OnDeath();
            }
        }

        public virtual void ApplyHeal(int amount)
        {
            if (!IsAlive()) return;
            CurrentLifeSegments = Mathf.Min(CurrentLifeSegments + amount, maxLifeSegments);
            OnLifeChanged?.Invoke(CurrentLifeSegments);
            OnHealTaken(amount);
        }

        public void TakeDamage(int rawAmount)
        {
            ApplyDamage(CalculateDamage(rawAmount));
        }

        public void SetCamera(Camera camera) { cam = camera; }

        public bool IsAlive() => CurrentLifeSegments > 0;
        protected virtual bool CanAct() => IsAlive()
            && (GameManager.Instance == null || !GameManager.Instance.RoundFinished);

        protected virtual void OnDamageTaken(int amount) { }
        protected virtual void OnHealTaken(int amount) { }
        protected virtual void OnDeath()
        {
            StopMovement();
            if (animator != null) animator.SetBool(HashIsDead, true);
        }

        // ── 앉기 / 눕기 ───────────────────────────────────────────────────

        public virtual void SetSittingState(bool sitting)
        {
            if (!CanAct()) return;

            IsSitting = sitting;
            if (sitting)
            {
                IsLying = false;
                if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
                if (animator != null) animator.SetBool(HashIsLying, false);
            }

            if (animator != null)
                animator.SetBool(HashIsSitting, sitting);
        }

        public virtual void SetLyingState(bool lying)
        {
            if (!CanAct()) return;

            IsLying = lying;
            if (lying)
            {
                IsSitting = false;
                if (!rb.isKinematic) rb.linearVelocity = Vector3.zero;
                if (animator != null) animator.SetBool(HashIsSitting, false);
            }

            if (animator != null)
                animator.SetBool(HashIsLying, lying);
        }

        // ── 입력 진입점 (PlayerInputReader → 서브클래스 override) ─────────

        public virtual void OnAttackInput() { }
        public virtual void OnSkillInput() { }
        public virtual void OnJumpInput()
        {
            if (!CanAct()) return;
            animator?.SetTrigger(HashIsJumping);
        }
        // 인벤 있는 캐릭터는 자동으로 슬롯 순회. 다른 동작 필요하면 서브클래스가 override.
        public virtual void OnPreviousItem()
        {
            if (this is IInventoryOwner owner) owner.Inventory?.SelectPrevious();
        }

        public virtual void OnNextItem()
        {
            if (this is IInventoryOwner owner) owner.Inventory?.SelectNext();
        }

        // ── 에디터 Gizmo ──────────────────────────────────────────────────

        protected virtual void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.yellow;
            Gizmos.DrawWireSphere(transform.position, interactRadius);
        }
    }
}

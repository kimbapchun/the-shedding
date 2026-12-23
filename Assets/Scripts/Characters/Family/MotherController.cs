using System.Collections.Generic;
using System;
using TheShedding.GameManagement;
using TheShedding.InventorySystem;
using TheShedding.Items;
using UnityEngine;

namespace TheShedding.Characters
{
    [RequireComponent(typeof(Inventory))]
    public sealed class MotherController : FamilyController, IInventoryOwner
    {
        public override Role Role => Role.Mother;

        [Header("Mother Attack")]
        [SerializeField] private float attackRange = 1.0f;
        [SerializeField] private LayerMask attackTargetLayer;
        [SerializeField] private int attackDamage = 1;

        [Header("Trap")]
        [SerializeField] private float trapPlacementOffset = 1.5f;

        [Header("Inventory")]
        [SerializeField] private ItemDatabase itemDatabase;

        public Inventory Inventory { get; private set; }
        public event Action<TrapType, Vector3> OnTrapPlaced;
        public event Action<float> OnTrapCooldownStarted;
        public Func<TrapItem, Vector3, bool> TrapPlacement { get; set; }

        // 네트워크 계층은 서버의 남은 시간을 로컬 시간축으로 변환해 전달한다.
        public void SynchronizeTrapCooldown(float remainingSeconds)
        {
            skillCooldownEndTime = Time.time + Mathf.Max(0f, remainingSeconds);
            UpdateTrapPreview();
        }

        // 선택이 바뀔 때만 갱신되는 캐시. Update에서 매 프레임 database 조회를 피한다.
        private TrapItem selectedTrap;
        private GameObject trapPreviewInstance;
        private readonly List<Material> previewMaterials = new();

        private static readonly Collider[] AttackBuffer = new Collider[8];

        protected override void Awake()
        {
            moveSpeed = 4f;
            BodyScale = 4;
            maxLifeSegments = 3;
            attackCooldownDuration = 1f;
            skillCooldownDuration = 5f;
            Inventory = GetComponent<Inventory>();
            base.Awake();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            if (Inventory == null) return;
            Inventory.OnSelectedItemChanged += HandleSelectionChanged;
            HandleSelectionChanged(Inventory.SelectedItemId);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            if (Inventory != null)
                Inventory.OnSelectedItemChanged -= HandleSelectionChanged;
            DestroyPreview();
            selectedTrap = null;
        }

        protected override void Update()
        {
            base.Update();
            UpdateTrapPreview();
        }

        // ── 함정 설치 위치 ────────────────────────────────────────────────

        private Vector3 GetPlacementPosition()
            => transform.position + transform.forward * trapPlacementOffset;

        // ── 프리뷰 ────────────────────────────────────────────────────────

        private void HandleSelectionChanged(int id)
        {
            var next = itemDatabase != null ? itemDatabase.Get(id) as TrapItem : null;
            if (selectedTrap == next) return;
            selectedTrap = next;

            DestroyPreview();
            if (selectedTrap != null && selectedTrap.previewPrefab != null)
                CreatePreview(selectedTrap.previewPrefab);
        }

        private void UpdateTrapPreview()
        {
            if (trapPreviewInstance == null) return;

            bool show = CanAct() && selectedTrap != null && IsSkillReady;
            trapPreviewInstance.SetActive(show);
            if (show)
                trapPreviewInstance.transform.position = GetPlacementPosition();
        }

        private void CreatePreview(GameObject prefab)
        {
            trapPreviewInstance = Instantiate(prefab);
            trapPreviewInstance.SetActive(false);
            foreach (var col in trapPreviewInstance.GetComponentsInChildren<Collider>(true))
                col.enabled = false;
            foreach (var mesh in trapPreviewInstance.GetComponentsInChildren<Renderer>(true))
            {
                mesh.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                foreach (var mat in mesh.materials)
                {
                    if (mat == null) continue;
                    previewMaterials.Add(mat);
                    if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
                    if (mat.HasProperty("_Mode")) mat.SetFloat("_Mode", 2f);
                    mat.SetOverrideTag("RenderType", "Transparent");
                    mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    mat.SetInt("_ZWrite", 0);
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    mat.EnableKeyword("_ALPHABLEND_ON");
                    mat.DisableKeyword("_ALPHATEST_ON");
                    mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                    string property = mat.HasProperty("_BaseColor") ? "_BaseColor" : "_Color";
                    if (!mat.HasProperty(property)) continue;
                    var tint = mat.GetColor(property);
                    tint.a = 0.4f;
                    mat.SetColor(property, tint);
                }
            }
        }

        private void DestroyPreview()
        {
            if (trapPreviewInstance == null) return;
            foreach (var mat in previewMaterials) Destroy(mat);
            previewMaterials.Clear();
            Destroy(trapPreviewInstance);
            trapPreviewInstance = null;
        }

        // ── 기본 공격 (좌클릭): 칼 공격 ──────────────────────────────────

        private readonly HashSet<BaseCharacterController> attackTargets = new();

        protected override bool TryAttack()
        {
            attackTargets.Clear();
            int count = Physics.OverlapSphereNonAlloc(
                transform.position, attackRange, AttackBuffer, attackTargetLayer);

            bool hit = false;
            for (int i = 0; i < count; i++)
            {
                var target = AttackBuffer[i].GetComponentInParent<RobberController>();
                if (target != null && target.IsAlive() && attackTargets.Add(target))
                {
                    target.TakeDamage(attackDamage);
                    hit = true;
                }
            }
            return hit;
        }

        // ── 우클릭 스킬: 함정 설치 ───────────────────────────────────────

        protected override bool UseSkill() => ConsumeAndPlaceTrap(Inventory.SelectedItemId);

        protected override void StartSkillCooldown()
        {
            base.StartSkillCooldown();
            UpdateTrapPreview();
            OnTrapCooldownStarted?.Invoke(skillCooldownDuration);
        }

        /// <summary>선택 슬롯을 변경하지 않고 요청한 함정을 검증·소모한다. 서버 중계 진입점.</summary>
        public bool TryPlaceTrap(int trapId)
        {
            if (!CanAct() || !IsSkillReady) return false;
            if (!ConsumeAndPlaceTrap(trapId)) return false;
            StartSkillCooldown();
            return true;
        }

        private bool ConsumeAndPlaceTrap(int trapId)
        {
            // 캐시(selectedTrap)는 컴포넌트가 꺼져 있으면 비므로 직접 조회한다.
            // RemoveItem 이후 선택이 바뀌어도 이 지역 변수는 유지된다.
            var trap = itemDatabase != null ? itemDatabase.Get(trapId) as TrapItem : null;
            if (trap == null) return false;
            if (!Inventory.Contains(trap.id)) return false;
            if (TrapPlacement != null && !TrapPlacement(trap, GetPlacementPosition())) return false;
            if (!Inventory.RemoveItem(trap.id)) return false;

            OnTrapPlaced?.Invoke(trap.trapType, GetPlacementPosition());
            return true;
        }

        protected override void OnDrawGizmosSelected()
        {
            base.OnDrawGizmosSelected();
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(transform.position, attackRange);
            Gizmos.color = new Color(0f, 1f, 0f, 0.5f);
            Gizmos.DrawWireSphere(GetPlacementPosition(), 0.3f);
        }
    }
}

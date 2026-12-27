using System;
using TheShedding.Characters;
using UnityEngine;

namespace TheShedding.Interactables
{
    /// <summary>
    /// 상호작용으로 열고 닫는 문. Animator 단일 상태의 Motion Time으로 연결된 float 파라미터
    /// (<see cref="openProgressParameter"/>, 0=닫힘·1=열림)를 <see cref="Mathf.MoveTowards"/>로
    /// 보간해 재생 위치를 직접 구동한다. 전환 duration/exit time에 의존하지 않아 중간 상태에서
    /// 반대 방향으로 뒤집어도 팝 없이 이어진다.
    /// 캐비닛처럼 여러 Door가 같은 Animator를 Layer로 공유하는 경우 <see cref="externalAnimator"/>에
    /// 참조를 지정하고 <see cref="openProgressParameter"/>를 문별로 다른 이름(openProgress_N)으로 둔다.
    /// 열림/닫힘 상태는 네트워크 공유 값이므로 어댑터(NetworkBehaviour)가 <see cref="OnToggled"/>를
    /// 구독해 NetworkVariable로 복제하고, 원격 변경 시 <see cref="SetOpen"/>을 다시 호출한다.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class Door : MonoBehaviour, IInteractable, IOpenable
    {
        [Header("Animator")]
        [Tooltip("비워두면 같은 GameObject의 Animator를 사용. 캐비닛처럼 여러 문이 공유 Animator의 Layer로 구동될 때만 외부 참조를 지정한다.")]
        [SerializeField] private Animator externalAnimator;
        [Tooltip("AnimatorController 단일 상태의 Motion Time으로 연결된 float 파라미터. 0=닫힘, 1=열림. 공유 Animator 쓰는 문은 openProgress_N처럼 문별로 다른 이름.")]
        [SerializeField] private string openProgressParameter = "openProgress";
        [Tooltip("닫힘 ↔ 열림 전환에 걸리는 시간(초).")]
        [SerializeField] private float openDuration = 0.4f;

        public bool IsOpen { get; private set; }

        /// <summary>
        /// 입력(<see cref="Interact"/>)으로 토글된 시점에만 발행. <see cref="SetOpen"/>은 조용한
        /// 상태 적용이므로 어댑터의 NetworkVariable 콜백에서 호출돼도 이벤트가 재발행되지 않는다.
        /// 어댑터는 이 이벤트를 구독해 NetworkVariable에 기록한다.
        /// </summary>
        public event Action<bool> OnToggled;

        private Animator animator;
        private Collider col;
        private int openProgressHash;
        private float currentProgress;

        private void Awake()
        {
            animator = externalAnimator != null ? externalAnimator : GetComponent<Animator>();
            if (animator == null)
            {
                Debug.LogError($"[Door] '{name}'에 Animator가 없고 externalAnimator도 비어 있습니다. Update에서 NRE가 터지므로 컴포넌트를 비활성화합니다.", this);
                enabled = false;
            }
            col = GetComponent<Collider>();
            openProgressHash = Animator.StringToHash(openProgressParameter);

            // TryInteract의 OverlapSphere가 Interactable 레이어로만 검색한다.
            int interactableLayer = LayerMask.NameToLayer("Interactable");
            if (interactableLayer < 0)
                Debug.LogWarning($"[Door] 'Interactable' 레이어가 정의되지 않았습니다.", this);
            else if (gameObject.layer != interactableLayer)
                Debug.LogWarning($"[Door] '{name}'가 Interactable 레이어가 아닙니다. 상호작용 감지 안 됨.", this);
        }

        private void Update()
        {
            float target = IsOpen ? 1f : 0f;
            if (currentProgress == target) return;
            float step = Time.deltaTime / Mathf.Max(0.0001f, openDuration);
            currentProgress = Mathf.MoveTowards(currentProgress, target, step);
            animator.SetFloat(openProgressHash, currentProgress);
        }

        // ── IInteractable ─────────────────────────────────────────────────

        public bool CanInteract(BaseCharacterController interactor) => true;

        public void Interact(BaseCharacterController interactor)
        {
            SetOpen(!IsOpen);
            OnToggled?.Invoke(IsOpen);
        }

        public string GetInteractPrompt(BaseCharacterController interactor)
            => IsOpen ? "문 닫기" : "문 열기";

        // ── 상태 적용 ─────────────────────────────────────────────────────

        /// <summary>
        /// 상태를 적용한다. 이벤트는 발행하지 않는 조용한 setter — 입력 경로(<see cref="Interact"/>)와
        /// 어댑터의 NetworkVariable 콜백에서 공통으로 사용한다.
        /// 콜라이더는 열림 중에는 isTrigger=true로 바뀌어 통과 가능하지만, 닫기 상호작용은 여전히 감지된다.
        /// </summary>
        public void SetOpen(bool open)
        {
            if (IsOpen == open) return;
            IsOpen = open;
            col.isTrigger = open;
        }
    }
}

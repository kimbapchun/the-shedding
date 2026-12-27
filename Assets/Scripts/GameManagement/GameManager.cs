using System;
using System.Collections.Generic;
using TheShedding.Items;
using UnityEngine;

namespace TheShedding.GameManagement
{
    public enum RoundEndReason : byte { None, Timeout, RobbersEliminated, FamilyEliminated, TheftGoal }

    /// <summary>
    /// 라운드 상태, 역할 배정, 승패 판정의 책임자. 순수 게임 로직이며 네트워크를 모른다.
    /// 플레이어는 추상 식별자(string playerId)로 다루고, 네트워크 변환(ulong clientId 매핑,
    /// NetworkVariable, ServerRpc 등)은 별도 네트워크 어댑터가 담당한다 (local.md D-4).
    /// 어댑터는 이 클래스의 메서드를 호출하고 이벤트를 구독해 양방향 중계한다.
    /// </summary>
    public sealed class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        [Header("Round")]
        [Tooltip("임시값. 기획 확정 후 조정.")]
        [SerializeField] private float roundDurationSeconds = 300f;

        [Header("Victory")]
        [Tooltip("강도가 보유해야 하는 countsAsStolen 아이템 수. 임시값.")]
        [SerializeField] private int stolenCountGoal = 5;

        [Tooltip("아이템 id → ItemData 조회. countsAsStolen 판별에 필요.")]
        [SerializeField] private ItemDatabase itemDatabase;

        [Header("Role Capacity")]
        [Tooltip("강도 1명당 플레이어 수. 공식: ceil(playerCount / playersPerRobber), 최소 1. " +
                 "기본값 4: 1~4명=1강도, 5~8명=2강도.")]
        [SerializeField, Min(1)] private int playersPerRobber = 4;

        [Header("Disconnect")]
        [Tooltip("라운드 중 접속이 끊긴 플레이어가 재접속할 수 있는 유예 시간(초). " +
                 "이 시간이 지나면 자동 사망 처리된다. 기획 임시값 60초.")]
        [SerializeField, Min(0f)] private float reconnectGraceSeconds = 60f;

        // ── 네트워크 미러 모드 ─────────────────────────────────────────────

        /// <summary>
        /// true면 이 인스턴스는 다른 쪽(보통 서버) 상태를 미러링한다.
        /// <see cref="Update"/>가 꺼지고, 상태 변경은 <c>Apply*</c> 메서드로만 받는다.
        /// 네트워크 어댑터가 OnNetworkSpawn에서 클라이언트 쪽 인스턴스에만 true로 세팅한다.
        /// false면 기존대로 이 인스턴스가 자체 권위(로컬/서버)로 돌아간다.
        /// </summary>
        public bool IsMirror { get; set; }

        /// <summary>현재 등록된 플레이어 수에 따른 필수 강도 인원 (올림, 최소 1).</summary>
        public int RequiredRobbers =>
            Mathf.Max(1, Mathf.CeilToInt(registeredPlayerIds.Count / (float)playersPerRobber));

        // ── 상태 (외부 읽기 전용) ─────────────────────────────────────────

        public RoundEndReason EndReason { get; private set; }

        public GameState State { get; private set; } = GameState.Waiting;

        /// <summary>
        /// 라운드 종료 시각. 인스턴스의 로컬 <see cref="UnityEngine.Time.time"/> 기준이므로
        /// 서버와 클라는 서로 다른 값을 들고 있다 (local.md B-3).
        /// 미러 측은 어댑터가 서버→클라 시간 변환을 거쳐 <see cref="ApplyRoundEndTime"/>로 넘긴다.
        /// </summary>
        public float RoundEndTime { get; private set; }

        public bool RoundFinished => State == GameState.FamilyWin || State == GameState.RobberWin;

        public int StolenCount { get; private set; }

        public int StolenCountGoal => stolenCountGoal;

        public bool CountsAsStolen(int itemId)
        {
            var item = itemDatabase != null ? itemDatabase.Get(itemId) : null;
            return item != null && item.countsAsStolen;
        }

        public IReadOnlyCollection<string> RegisteredPlayerIds => registeredPlayerIds;

        // ── 이벤트 (어댑터가 구독해 NetworkVariable에 반영) ──────────────

        public event Action<GameState> OnStateChanged;
        public event Action<float> OnRoundEndTimeChanged;
        public event Action<int> OnStolenCountChanged;

        /// <summary>해당 플레이어가 역할을 새로 쥐었다. (playerId, role)</summary>
        public event Action<string, Role> OnRoleAssigned;

        /// <summary>해당 플레이어가 역할을 놓았다(변경·해제·언레지스터). (playerId, previousRole)</summary>
        public event Action<string, Role> OnRoleUnassigned;

        /// <summary>라운드 중 플레이어 접속이 끊김. 유예 시간 내 재접하지 않으면 사망 처리된다.
        /// (playerId, Time.time 기준 데드라인) — 어댑터가 다른 클라에 전파해 카운트다운 UI를 띄운다.</summary>
        public event Action<string, float> OnPlayerDisconnected;

        /// <summary>유예 시간 내 재접속 성공. (playerId)</summary>
        public event Action<string> OnPlayerReconnected;

        /// <summary>유예 만료로 사망 처리됨. (playerId) — 승패 상태 전이보다 먼저 발행된다.</summary>
        public event Action<string> OnPlayerDisconnectExpired;

        // ── 내부 상태 ─────────────────────────────────────────────────────

        /// <summary>플레이어 → 역할. 역방향 매핑이 자연스러워 다중 강도도 그대로 지원된다.</summary>
        private readonly Dictionary<string, Role> rolesByPlayer = new();
        private readonly HashSet<string> registeredPlayerIds = new();
        private readonly HashSet<string> deadRobbers = new();
        private readonly HashSet<string> deadFamily = new();

        /// <summary>playerId → Time.time 기준 복귀 데드라인. InProgress에서만 채워진다.</summary>
        private readonly Dictionary<string, float> disconnectDeadlines = new();

        /// <summary>Update에서 Dictionary 수정을 피하기 위한 재사용 버퍼.</summary>
        private readonly List<string> expiredBuffer = new();

        // ── Unity 생명주기 ────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            // 미러 모드에서는 어댑터가 NetworkVariable 변화를 Apply*로 밀어넣는다.
            // 타이머·재접속 만료 처리는 권위 인스턴스(서버)에서만 돌아야 양쪽이 어긋나지 않는다.
            if (IsMirror) return;

            if (State != GameState.InProgress) return;

            // 재접속 유예 만료 처리 — 승패 상태로 전이할 수 있으니 라운드 타임아웃 체크보다 먼저.
            ProcessDisconnectTimeouts();
            if (State != GameState.InProgress) return;

            if (Time.time >= RoundEndTime)
                SetState(GameState.FamilyWin, RoundEndReason.Timeout);
        }

        // ── 플레이어 등록 (어댑터가 접속/퇴장 시 호출) ────────────────────

        public void RegisterPlayer(string playerId)
        {
            if (RejectIfMirror(nameof(RegisterPlayer))) return;
            if (string.IsNullOrEmpty(playerId)) return;
            registeredPlayerIds.Add(playerId);
        }

        /// <summary>
        /// 완전 이탈(명시적 퇴장). 라운드 중 소켓 끊김은 <see cref="MarkDisconnected"/>를 쓸 것.
        /// 라운드 중 호출되면 승패 산정이 틀어지지 않도록 dead/유예 집합을 함께 정리하고 재평가한다.
        /// </summary>
        public void UnregisterPlayer(string playerId)
        {
            if (RejectIfMirror(nameof(UnregisterPlayer))) return;
            if (string.IsNullOrEmpty(playerId)) return;

            registeredPlayerIds.Remove(playerId);
            disconnectDeadlines.Remove(playerId);
            deadRobbers.Remove(playerId);
            deadFamily.Remove(playerId);
            ClearRoleOf(playerId);

            if (State == GameState.InProgress) CheckVictory();
        }

        // ── 접속 끊김 / 재접속 (어댑터가 소켓 이벤트에서 호출) ────────────

        /// <summary>
        /// 라운드 중이면 <see cref="reconnectGraceSeconds"/> 유예 타이머를 건다. 만료 시 자동 사망.
        /// 라운드 외 상태에서는 즉시 완전 이탈 처리. 이미 사망한 플레이어는 노옵.
        /// 어댑터는 상태를 알 필요 없이 소켓 끊김 시점에 호출만 하면 된다.
        /// </summary>
        public void MarkDisconnected(string playerId)
        {
            if (RejectIfMirror(nameof(MarkDisconnected))) return;
            if (string.IsNullOrEmpty(playerId)) return;
            if (!registeredPlayerIds.Contains(playerId)) return;

            if (State != GameState.InProgress)
            {
                UnregisterPlayer(playerId);
                return;
            }

            // 이미 사망한 플레이어의 끊김은 승패에 영향 없음.
            if (deadRobbers.Contains(playerId) || deadFamily.Contains(playerId)) return;

            // 같은 사람이 두 번 끊길 수 없지만 어댑터 중복 호출 가드.
            if (disconnectDeadlines.ContainsKey(playerId)) return;

            float deadline = Time.time + reconnectGraceSeconds;
            disconnectDeadlines[playerId] = deadline;
            OnPlayerDisconnected?.Invoke(playerId, deadline);
        }

        /// <summary>
        /// 유예 중이던 플레이어가 돌아왔다. 데드라인을 넘겼으면 먼저 만료 처리한다.
        /// </summary>
        public void MarkReconnected(string playerId)
        {
            if (RejectIfMirror(nameof(MarkReconnected))) return;
            if (string.IsNullOrEmpty(playerId)) return;
            if (!disconnectDeadlines.TryGetValue(playerId, out var deadline)) return;
            if (Time.time >= deadline)
            {
                ProcessDisconnectTimeouts();
                return;
            }
            disconnectDeadlines.Remove(playerId);
            OnPlayerReconnected?.Invoke(playerId);
        }

        public bool CanSpawnInRound(string playerId)
            => State == GameState.InProgress
               && GetRole(playerId) != Role.Unassigned
               && !deadRobbers.Contains(playerId)
               && !deadFamily.Contains(playerId)
               && (!disconnectDeadlines.TryGetValue(playerId, out var deadline) || Time.time < deadline);

        private void ProcessDisconnectTimeouts()
        {
            if (disconnectDeadlines.Count == 0) return;

            float now = Time.time;
            expiredBuffer.Clear();
            foreach (var kv in disconnectDeadlines)
                if (now >= kv.Value) expiredBuffer.Add(kv.Key);

            if (expiredBuffer.Count == 0) return;

            foreach (var pid in expiredBuffer)
            {
                disconnectDeadlines.Remove(pid);
                var role = GetRole(pid);
                if (role == Role.Unassigned) continue; // 역할 없으면 승패에 영향 없음.
                if (role == Role.Robber) deadRobbers.Add(pid);
                else                     deadFamily.Add(pid);
                OnPlayerDisconnectExpired?.Invoke(pid);
            }
            expiredBuffer.Clear();
            CheckVictory();
        }

        // ── 역할 선택 ─────────────────────────────────────────────────────

        public bool TrySelectRole(string playerId, Role role)
        {
            if (RejectIfMirror(nameof(TrySelectRole))) return false;
            if (State != GameState.Waiting) return false;
            if (string.IsNullOrEmpty(playerId)) return false;
            if (role == Role.Unassigned) return false;
            if (!registeredPlayerIds.Contains(playerId)) return false;

            // 같은 역할을 다시 눌렀으면 그대로 통과.
            if (rolesByPlayer.TryGetValue(playerId, out var current) && current == role)
                return true;

            // 해당 역할 캐퍼시티가 꽉 찼으면 거절. (내가 그 역할을 쥔 경우는 위에서 통과했으므로 여기 안 옴)
            if (CountByRole(role) >= GetCapacity(role))
                return false;

            ClearRoleOf(playerId);
            rolesByPlayer[playerId] = role;
            OnRoleAssigned?.Invoke(playerId, role);
            return true;
        }

        public Role GetRole(string playerId)
            => rolesByPlayer.TryGetValue(playerId, out var r) ? r : Role.Unassigned;

        /// <summary>해당 역할을 쥔 플레이어들을 열거한다. 다중 강도 지원을 위해 복수형.</summary>
        public IEnumerable<string> GetOwners(Role role)
        {
            foreach (var kv in rolesByPlayer)
                if (kv.Value == role) yield return kv.Key;
        }

        public int CountByRole(Role role)
        {
            int c = 0;
            foreach (var r in rolesByPlayer.Values)
                if (r == role) c++;
            return c;
        }

        public bool AreAllPlayersReady()
        {
            if (registeredPlayerIds.Count == 0) return false;
            // 한 번의 iterate로 "전원 역할 쥠" + "강도 수 == RequiredRobbers"를 함께 확인한다.
            int robbers = 0;
            foreach (var pid in registeredPlayerIds)
            {
                if (!rolesByPlayer.TryGetValue(pid, out var role)) return false;
                if (role == Role.Robber) robbers++;
            }
            return robbers == RequiredRobbers;
        }

        private int GetCapacity(Role role) => role == Role.Robber ? RequiredRobbers : 1;

        private void ClearRoleOf(string playerId)
        {
            if (!rolesByPlayer.TryGetValue(playerId, out var current)) return;
            rolesByPlayer.Remove(playerId);
            OnRoleUnassigned?.Invoke(playerId, current);
        }

        // ── 라운드 흐름 (어댑터가 씬 로딩 완료에 맞춰 호출) ───────────────

        /// <summary>라운드 시작. 성공 시 <c>true</c>. State가 Waiting이 아니거나 ready가 아니면 <c>false</c>.</summary>
        public bool BeginRound()
        {
            if (RejectIfMirror(nameof(BeginRound))) return false;
            if (State != GameState.Waiting) return false;
            if (!AreAllPlayersReady()) return false;

            deadRobbers.Clear();
            deadFamily.Clear();
            disconnectDeadlines.Clear();
            SetStolenCount(0);
            SetRoundEndTime(Time.time + roundDurationSeconds);
            SetState(GameState.InProgress);
            return true;
        }

        public void ResetForNewRound()
        {
            if (RejectIfMirror(nameof(ResetForNewRound))) return;
            SetState(GameState.Waiting);
            SetRoundEndTime(0f);
            SetStolenCount(0);
            deadRobbers.Clear();
            deadFamily.Clear();
            disconnectDeadlines.Clear();

            // Dictionary 순회 중 변경을 피하기 위해 스냅샷을 뜨고 비운다.
            if (rolesByPlayer.Count == 0) return;
            var snapshot = new List<KeyValuePair<string, Role>>(rolesByPlayer);
            rolesByPlayer.Clear();
            foreach (var kv in snapshot)
                OnRoleUnassigned?.Invoke(kv.Key, kv.Value);
        }

        // ── 집계 (어댑터가 호출) ──────────────────────────────────────────

        public void ReportPlayerDied(string playerId)
        {
            if (RejectIfMirror(nameof(ReportPlayerDied))) return;
            if (State != GameState.InProgress) return;
            var role = GetRole(playerId);
            if (role == Role.Unassigned) return;

            if (role == Role.Robber) deadRobbers.Add(playerId);
            else                     deadFamily.Add(playerId);

            CheckVictory();
        }

        public void ReportItemCountChanged(string playerId, int itemId, int delta)
        {
            if (RejectIfMirror(nameof(ReportItemCountChanged))) return;
            if (State != GameState.InProgress) return;
            if (GetRole(playerId) != Role.Robber) return;

            if (itemDatabase == null)
            {
                Debug.LogWarning("[GameManager] itemDatabase 미할당 — Stolen 집계 안 됨", this);
                return;
            }

            var data = itemDatabase.Get(itemId);
            if (data == null)
            {
                Debug.LogWarning($"[GameManager] itemId={itemId}가 ItemDatabase에 없음", this);
                return;
            }
            if (!data.countsAsStolen) return; // 일반 아이템은 정상 흐름 (조용히 무시)

            // 아기가 훔쳐가면 강도 Inventory에서 Remove가 발생해 음수 delta로 자동 감산된다.
            int next = StolenCount + delta;
            if (next < 0)
            {
                // 집계 체인이 어긋났다는 신호(중복 감산·순서 역전 등). 0으로 클램프하되 디버깅 흔적을 남긴다.
                Debug.LogWarning(
                    $"[GameManager] StolenCount가 음수로 떨어짐 — 이벤트 순서 꼬임 의심 " +
                    $"(현재 {StolenCount}, delta {delta}, playerId={playerId}, itemId={itemId}). 0으로 클램프.",
                    this);
                next = 0;
            }
            SetStolenCount(next);
            CheckVictory();
        }

        private void CheckVictory()
        {
            if (State != GameState.InProgress) return;

            // 강도 전원 사망 → 가족승. 강도 0명일 때 자동 가족승이 되지 않도록 >0 가드.
            int robberCount = CountByRole(Role.Robber);
            if (robberCount > 0 && deadRobbers.Count >= robberCount)
            {
                SetState(GameState.FamilyWin, RoundEndReason.RobbersEliminated);
                return;
            }

            // 가족 전원 사망 → 강도승. 가족 0명일 때 자동 강도승이 되지 않도록 >0 가드.
            int familyCount = CountFamily();
            if (familyCount > 0 && deadFamily.Count >= familyCount)
            {
                SetState(GameState.RobberWin, RoundEndReason.FamilyEliminated);
                return;
            }

            if (StolenCount >= stolenCountGoal)
            {
                SetState(GameState.RobberWin, RoundEndReason.TheftGoal);
            }
        }

        private int CountFamily()
        {
            // Role.Robber 외의 모든 할당된 역할이 가족. Unassigned는 rolesByPlayer에 없음.
            int count = 0;
            foreach (var r in rolesByPlayer.Values)
                if (r != Role.Robber) count++;
            return count;
        }

        // ── 네트워크 미러 Apply 경로 (어댑터가 클라이언트 쪽에서 호출) ────
        // 서버가 이미 권위 판정을 내리고 발행한 상태 변화를 "그대로 재생"만 한다.
        // Waiting/InProgress 조건이나 캐퍼시티 체크를 다시 하지 않는다 — 서버가 했으니까.
        // 미러가 아닌 모드(IsMirror=false)에서는 조용히 노옵.
        //
        // 등록 명단은 GameManager가 전용 이벤트를 발행하지 않으므로 어댑터가 접속 콜백
        // (OnClientConnectedCallback 등)에서 ApplyPlayerRegistered를 직접 호출한다.
        // 이를 미러에 복제하지 않으면 RequiredRobbers·AreAllPlayersReady가 클라에서 틀어진다.

        public void ApplyPlayerRegistered(string playerId)
        {
            if (!IsMirror) return;
            if (string.IsNullOrEmpty(playerId)) return;
            registeredPlayerIds.Add(playerId);
        }

        public void ApplyPlayerUnregistered(string playerId)
        {
            if (!IsMirror) return;
            if (string.IsNullOrEmpty(playerId)) return;
            // 역할·사망·재접속 집합은 다른 Apply*로 각자 복제된다. 여기서는 명단만 건드린다.
            registeredPlayerIds.Remove(playerId);
        }

        public void ApplyState(GameState value) => ApplyState(value, RoundEndReason.None);

        public void ApplyState(GameState value, RoundEndReason reason)
        {
            if (!IsMirror) return;
            SetState(value, reason);
        }

        /// <summary>
        /// 어댑터는 서버의 <see cref="RoundEndTime"/>을 그대로 넘기면 안 된다.
        /// 수신 측에서 남은 시간을 계산하고 로컬 <see cref="UnityEngine.Time.time"/>에 더한 값을 적용한다.
        /// </summary>
        public void ApplyRoundEndTime(float value)
        {
            if (!IsMirror) return;
            SetRoundEndTime(value);
        }

        public void ApplyStolenCount(int value)
        {
            if (!IsMirror) return;
            SetStolenCount(value);
        }

        public void ApplyRoleAssigned(string playerId, Role role)
        {
            if (!IsMirror) return;
            if (string.IsNullOrEmpty(playerId)) return;
            if (role == Role.Unassigned) return;
            // 같은 값 재Apply는 노옵 — 다른 Set*/ApplyRoleUnassigned와 일관.
            // 늦게 접속한 클라가 초기 상태 전체를 재생받을 때 중복 이벤트를 막는다.
            if (rolesByPlayer.TryGetValue(playerId, out var current) && current == role) return;
            // 서버는 역할 교체 시 Unassigned → Assigned 두 이벤트를 각각 발행하므로
            // 미러 측도 두 번의 Apply 호출을 받는다. 여기서는 Assigned만 재생.
            rolesByPlayer[playerId] = role;
            OnRoleAssigned?.Invoke(playerId, role);
        }

        public void ApplyRoleUnassigned(string playerId, Role previousRole)
        {
            if (!IsMirror) return;
            if (string.IsNullOrEmpty(playerId)) return;
            if (!rolesByPlayer.Remove(playerId)) return;
            OnRoleUnassigned?.Invoke(playerId, previousRole);
        }

        /// <summary>
        /// 미러 모드에서 변경 API가 호출되면 조용히 거부한다. 서버 권위와 로컬 상태가 어긋나지 않게
        /// 반대 방향(Apply*)과 대칭적으로 막는다. 에디터·개발 빌드에서는 호출자를 디버깅할 수 있게
        /// 경고 로그를 남긴다.
        /// </summary>
        private bool RejectIfMirror(string apiName)
        {
            if (!IsMirror) return false;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.LogWarning(
                $"[GameManager] 미러 모드에서 {apiName}이 호출됐습니다. " +
                "변경 API는 서버 권위 인스턴스에서만 호출돼야 합니다. 호출을 무시합니다.", this);
#endif
            return true;
        }

        // ── 상태 변경 통로 (이벤트 발행 일원화) ────────────────────────────

        private void SetState(GameState next, RoundEndReason reason = RoundEndReason.None)
        {
            if (State == next) return;
            EndReason = reason;
            State = next;
            OnStateChanged?.Invoke(next);
        }

        private void SetRoundEndTime(float value)
        {
            if (Mathf.Approximately(RoundEndTime, value)) return;
            RoundEndTime = value;
            OnRoundEndTimeChanged?.Invoke(value);
        }

        private void SetStolenCount(int value)
        {
            if (StolenCount == value) return;
            StolenCount = value;
            OnStolenCountChanged?.Invoke(value);
        }
    }
}

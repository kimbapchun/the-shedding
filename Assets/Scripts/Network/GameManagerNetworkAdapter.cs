using System.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using TheShedding.GameManagement;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace TheShedding.Network
{
    [RequireComponent(typeof(GameManager))]
    public sealed class GameManagerNetworkAdapter : NetworkBehaviour
    {
        [SerializeField, Min(0f)] private float returnToLobbyDelaySeconds = 10f;

        private static readonly Role[] FamilyRoles = { Role.Mother, Role.Baby, Role.Father, Role.Dog };

        internal bool BeginRound(string[] playerIds, ICollection<Role> availableRoles)
        {
            if (!IsServer || game.State != GameState.Waiting) return false;
            // 빈 자리에 강도를 먼저 배정한다. 선택 인원이 바뀐 경우에만 기존 역할을 조정한다.
            if (availableRoles.Contains(Role.Robber))
            {
                foreach (var id in playerIds.OrderBy(id => game.GetRole(id) != Role.Unassigned))
                {
                    if (game.CountByRole(Role.Robber) >= game.RequiredRobbers) break;
                    game.TrySelectRole(id, Role.Robber);
                }
            }

            foreach (var id in playerIds)
            {
                var current = game.GetRole(id);
                if (current == Role.Robber && game.CountByRole(Role.Robber) <= game.RequiredRobbers) continue;
                if (current != Role.Robber && availableRoles.Contains(current)) continue;
                foreach (var role in FamilyRoles)
                    if (availableRoles.Contains(role) && game.TrySelectRole(id, role)) break;
            }
            return playerIds.All(id => availableRoles.Contains(game.GetRole(id))) && game.BeginRound();
        }

        private struct Player : INetworkSerializable, IEquatable<Player>
        {
            public FixedString64Bytes Id;
            public Role Role;
            public double ReconnectUntil;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Id);
                serializer.SerializeValue(ref Role);
                serializer.SerializeValue(ref ReconnectUntil);
            }

            public bool Equals(Player other) => Id.Equals(other.Id) && Role == other.Role && ReconnectUntil == other.ReconnectUntil;
        }

        private struct Round : INetworkSerializable, IEquatable<Round>
        {
            public GameState State;
            public RoundEndReason EndReason;
            public double EndsAt;
            public int StolenCount;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref State);
                serializer.SerializeValue(ref EndReason);
                serializer.SerializeValue(ref EndsAt);
                serializer.SerializeValue(ref StolenCount);
            }

            public bool Equals(Round other) => State == other.State && EndReason == other.EndReason
                && EndsAt == other.EndsAt && StolenCount == other.StolenCount;
        }

        private const float DeadlineTolerance = 0.25f;
        private const float DeadlineSyncInterval = 0.5f;
        private Coroutine deadlineSync;

        private readonly NetworkVariable<Round> round = new();
        private NetworkList<Player> players;
        // 승인 핸들러가 끊김 콜백에서 먼저 매핑을 지워도 게임 명단을 갱신할 수 있다.
        private readonly Dictionary<ulong, string> connectedPlayers = new();
        private GameManager game;
        private ConnectionApprovalHandler approval;

        private void Awake()
        {
            game = GetComponent<GameManager>();
            players = new NetworkList<Player>();
        }

        public override void OnNetworkSpawn()
        {
            game.IsMirror = !IsServer;
            RosterVersion++;
            players.OnListChanged += MarkRosterChanged;
            if (!IsServer)
            {
                players.OnListChanged += ApplyPlayerChange;
                round.OnValueChanged += ApplyRoundChange;
                foreach (var player in players) ApplyPlayer(player);
                ApplyRound(round.Value, applyDeadline: true);
                return;
            }

            approval = NetworkManager.GetComponent<ConnectionApprovalHandler>();
            NetworkManager.OnClientConnectedCallback += HandleConnected;
            NetworkManager.OnClientDisconnectCallback += HandleDisconnected;
            game.OnRoleAssigned += PublishRole;
            game.OnPlayerDisconnected += PublishDisconnect;
            game.OnPlayerReconnected += ClearDisconnect;
            game.OnPlayerDisconnectExpired += ClearDisconnect;
            game.OnRoleUnassigned += PublishRoleRemoved;
            game.OnStateChanged += PublishState;
            game.OnRoundEndTimeChanged += PublishDeadline;
            game.OnStolenCountChanged += PublishStolenCount;

            foreach (ulong clientId in NetworkManager.ConnectedClientsIds) HandleConnected(clientId);
        }

        public override void OnNetworkDespawn()
        {
            StopAllCoroutines();
            deadlineSync = null;
            players.OnListChanged -= MarkRosterChanged;
            if (IsServer)
            {
                NetworkManager.OnClientConnectedCallback -= HandleConnected;
                NetworkManager.OnClientDisconnectCallback -= HandleDisconnected;
                game.OnRoleAssigned -= PublishRole;
                game.OnPlayerDisconnected -= PublishDisconnect;
                game.OnPlayerReconnected -= ClearDisconnect;
                game.OnPlayerDisconnectExpired -= ClearDisconnect;
                game.OnRoleUnassigned -= PublishRoleRemoved;
                game.OnStateChanged -= PublishState;
                game.OnRoundEndTimeChanged -= PublishDeadline;
                game.OnStolenCountChanged -= PublishStolenCount;
                connectedPlayers.Clear();
            }
            else
            {
                players.OnListChanged -= ApplyPlayerChange;
                round.OnValueChanged -= ApplyRoundChange;
            }
        }

        public void RequestRole(Role role)
        {
            if (IsSpawned && IsClient) SelectRoleRpc(role);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void SelectRoleRpc(Role role, RpcParams rpcParams = default)
        {
            if (!Enum.IsDefined(typeof(Role), role)) return;
            if (connectedPlayers.TryGetValue(rpcParams.Receive.SenderClientId, out var playerId))
            {
                bool accepted = game.TrySelectRole(playerId, role);
                RoleResultRpc(accepted, RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
            }
        }

        public float RoleRejectedUntil { get; private set; }

        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void RoleResultRpc(bool accepted, RpcParams target = default)
        {
            RoleRejectedUntil = accepted ? 0f : Time.unscaledTime + 3f;
        }

        private void PublishDisconnect(string id, float deadline)
        {
            int index = FindPlayer(new FixedString64Bytes(id));
            if (index < 0) return;
            var entry = players[index];
            entry.ReconnectUntil = deadline <= 0f ? 0d : NetworkManager.ServerTime.Time + deadline - Time.time;
            players[index] = entry;
        }

        private void ClearDisconnect(string id) => PublishDisconnect(id, 0f);

        // 명단은 서버 등록 순서라 모든 화면에서 같은 플레이어가 같은 번호를 갖는다.
        public int PlayerCount => players.Count;
        public string PlayerIdAt(int index) => players[index].Id.ToString();

        /// <summary>명단이나 역할이 바뀔 때마다 증가한다. UI가 문자열을 다시 만들 시점을 판단하는 데 쓴다.</summary>
        public int RosterVersion { get; private set; }

        private void MarkRosterChanged(NetworkListEvent<Player> _) => RosterVersion++;

        public int ReconnectSecondsAt(int index)
        {
            if (players[index].ReconnectUntil <= 0d) return 0;
            return Mathf.Max(0, Mathf.CeilToInt((float)(players[index].ReconnectUntil - NetworkManager.ServerTime.Time)));
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        public void LeaveRoundRpc(RpcParams context = default)
        {
            ulong sender = context.Receive.SenderClientId;
            if (sender == NetworkManager.ServerClientId || !connectedPlayers.TryGetValue(sender, out var id)) return;
            if (game.State == GameState.InProgress) game.ReportPlayerDied(id);
            NetworkManager.DisconnectClient(sender);
        }

        private void HandleConnected(ulong clientId)
        {
            if (approval == null || !approval.TryGetPlayerId(clientId, out var playerId)) return;
            if (!connectedPlayers.TryAdd(clientId, playerId)) return;

            if (game.State == GameState.Waiting) Register(playerId);
            else game.MarkReconnected(playerId);
        }

        private void HandleDisconnected(ulong clientId)
        {
            if (NetworkManager.ShutdownInProgress || !connectedPlayers.Remove(clientId, out var playerId)) return;
            if (game.State == GameState.InProgress) game.MarkDisconnected(playerId);
            else if (game.State == GameState.Waiting) RemoveFromRoster(playerId);
        }

        internal void ResetInLobby()
        {
            if (!IsServer) return;
            StopAllCoroutines();
            NetworkCharacterState.ClearSaved(game);
            game.ResetForNewRound();
            for (int i = 0; i < players.Count; i++)
                if (players[i].ReconnectUntil != 0) ClearDisconnect(players[i].Id.ToString());
            for (int i = players.Count - 1; i >= 0; i--)
            {
                var playerId = players[i].Id.ToString();
                if (!connectedPlayers.ContainsValue(playerId)) RemoveFromRoster(playerId);
            }
            foreach (var playerId in connectedPlayers.Values) Register(playerId);
        }

        private void Register(string playerId)
        {
            var id = new FixedString64Bytes(playerId);
            if (FindPlayer(id) >= 0) return;
            game.RegisterPlayer(playerId);
            players.Add(new Player { Id = id });
        }

        private void RemoveFromRoster(string playerId)
        {
            int index = FindPlayer(new FixedString64Bytes(playerId));
            if (index < 0) return;
            game.UnregisterPlayer(playerId);
            players.RemoveAt(index);
        }

        private int FindPlayer(FixedString64Bytes id)
        {
            for (int i = 0; i < players.Count; i++)
                if (players[i].Id.Equals(id)) return i;
            return -1;
        }

        private void PublishRole(string playerId, Role role)
        {
            int index = FindPlayer(new FixedString64Bytes(playerId));
            if (index < 0) return;
            var player = players[index];
            player.Role = role;
            players[index] = player;
        }

        private void PublishRoleRemoved(string playerId, Role _) => PublishRole(playerId, Role.Unassigned);

        private void ApplyPlayerChange(NetworkListEvent<Player> change)
        {
            switch (change.Type)
            {
                case NetworkListEvent<Player>.EventType.Add:
                case NetworkListEvent<Player>.EventType.Value:
                    ApplyPlayer(change.Value);
                    break;
                case NetworkListEvent<Player>.EventType.RemoveAt:
                    var id = change.Value.Id.ToString();
                    game.ApplyRoleUnassigned(id, game.GetRole(id));
                    game.ApplyPlayerUnregistered(id);
                    break;
            }
        }

        private void ApplyPlayer(Player player)
        {
            var id = player.Id.ToString();
            game.ApplyPlayerRegistered(id);
            var currentRole = game.GetRole(id);
            if (currentRole == player.Role) return;
            game.ApplyRoleUnassigned(id, currentRole);
            game.ApplyRoleAssigned(id, player.Role);
        }

        private void PublishState(GameState value)
        {
            var snapshot = round.Value;
            snapshot.State = value;
            snapshot.EndReason = game.EndReason;
            round.Value = snapshot;
            if (value == GameState.FamilyWin || value == GameState.RobberWin)
                StartCoroutine(ReturnAfterResult());
        }

        private IEnumerator ReturnAfterResult()
        {
            var loader = NetworkManager.GetComponent<NetworkSceneLoader>();
            if (loader == null) yield break;
            yield return new WaitForSecondsRealtime(returnToLobbyDelaySeconds);
            if (IsSpawned && IsServer && !NetworkManager.ShutdownInProgress && loader != null
                && game.RoundFinished)
                loader.LoadLobbyScene();
        }

        private void PublishDeadline(float value)
        {
            var snapshot = round.Value;
            snapshot.EndsAt = value == 0f ? 0d : NetworkManager.ServerTime.Time + value - Time.time;
            round.Value = snapshot;
        }

        private void PublishStolenCount(int value)
        {
            var snapshot = round.Value;
            snapshot.StolenCount = value;
            round.Value = snapshot;
        }

        private void ApplyRoundChange(Round previous, Round current)
            => ApplyRound(current, applyDeadline: previous.EndsAt != current.EndsAt);

        private float ToLocalEnd(double endsAt)
            => endsAt == 0d ? 0f : Time.time + (float)(endsAt - NetworkManager.ServerTime.Time);

        // 접속 직후에는 서버 시간이 아직 맞지 않고, 긴 프레임 끊김 뒤에도 로컬 시간이 밀린다.
        // 라운드 중에만 일정 간격으로 종료 시각을 바로잡는다.
        private IEnumerator SyncDeadline()
        {
            var interval = new WaitForSecondsRealtime(DeadlineSyncInterval);
            for (var current = round.Value; NeedsDeadlineSync(current); current = round.Value)
            {
                float localEnd = ToLocalEnd(current.EndsAt);
                if (Mathf.Abs(localEnd - game.RoundEndTime) > DeadlineTolerance) game.ApplyRoundEndTime(localEnd);
                yield return interval;
            }
            deadlineSync = null;
        }

        private static bool NeedsDeadlineSync(in Round value)
            => value.State == GameState.InProgress && value.EndsAt != 0d;

        private void ApplyRound(Round current, bool applyDeadline)
        {
            if (applyDeadline)
            {
                game.ApplyRoundEndTime(ToLocalEnd(current.EndsAt));
            }
            game.ApplyStolenCount(current.StolenCount);
            game.ApplyState(current.State, current.EndReason);
            if (deadlineSync == null && NeedsDeadlineSync(current)) deadlineSync = StartCoroutine(SyncDeadline());
        }
    }
}

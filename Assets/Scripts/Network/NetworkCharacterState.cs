using System;
using TheShedding.Characters;
using TheShedding.GameManagement;
using TheShedding.InventorySystem;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace TheShedding.Network
{
    /// <summary>체력과 상태이상·쿨타임의 종료 시각을 서버에서 복제한다. 늦은 접속도 현재 상태를 받는다.</summary>
    [RequireComponent(typeof(BaseCharacterController))]
    public class NetworkCharacterState : NetworkBehaviour
    {
        public struct State : INetworkSerializable, IEquatable<State>
        {
            public int Life;
            public StatusEffect Status;
            public double StatusEnd, StunEnd, SlowEnd, AttackEnd, SkillEnd;
            public bool Sitting, Lying;
            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Life);
                serializer.SerializeValue(ref Status);
                serializer.SerializeValue(ref StatusEnd);
                serializer.SerializeValue(ref StunEnd);
                serializer.SerializeValue(ref SlowEnd);
                serializer.SerializeValue(ref AttackEnd);
                serializer.SerializeValue(ref SkillEnd);
                serializer.SerializeValue(ref Sitting);
                serializer.SerializeValue(ref Lying);
            }
            public bool Equals(State other) => Life == other.Life && Status == other.Status
                && StatusEnd == other.StatusEnd && StunEnd == other.StunEnd && SlowEnd == other.SlowEnd
                && AttackEnd == other.AttackEnd && SkillEnd == other.SkillEnd
                && Sitting == other.Sitting && Lying == other.Lying;
        }

        private readonly NetworkVariable<State> state = new();
        private BaseCharacterController character;
        private FamilyController family;
        private RobberController robber;
        private bool usesTrapCooldown;
        private ConnectionApprovalHandler approval;
        private GameManager game;
        private string playerId;
        private Inventory inventory;
        private float lastStatusEnd, lastStunEnd, lastSlowEnd, lastAttackEnd, lastSkillEnd;

        // 세션 및 라운드 수명 안에서만 보관한다. 만료 시각은 서버 시간 기준이다.
        private sealed class ResumeData
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public State Snapshot;
            public System.Collections.Generic.List<int> Items;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameManager,
            System.Collections.Generic.Dictionary<string, ResumeData>> saved = new();

        internal static void ClearSaved(GameManager manager) => saved.Remove(manager);

        private void SaveForReconnect()
        {
            if (game == null || NetworkManager.ShutdownInProgress || string.IsNullOrEmpty(playerId)
                || !game.CanSpawnInRound(playerId) || !character.IsAlive()) return;
            var snapshot = state.Value;
            snapshot.Life = character.CurrentLifeSegments;
            snapshot.Status = character.CurrentStatusEffect;
            snapshot.Sitting = character.IsSitting;
            snapshot.Lying = character.IsLying;
            snapshot.StatusEnd = Deadline(character.StatusEffectEndTime);
            snapshot.SlowEnd = Deadline(character.TrapSlowEndTime);
            snapshot.StunEnd = Deadline(family != null ? family.FlashlightStunEndTime : 0f);
            snapshot.AttackEnd = Deadline(family != null ? family.AttackCooldownEndTime : 0f);
            snapshot.SkillEnd = Deadline(family != null ? family.SkillCooldownEndTime : robber?.SkillCooldownEndTime ?? 0f);
            saved.GetOrCreateValue(game)[playerId] = new ResumeData
            {
                Position = transform.position, Rotation = transform.rotation, Snapshot = snapshot,
                Items = inventory == null ? null : new System.Collections.Generic.List<int>(inventory.ItemIds)
            };
        }

        private double Deadline(float end) => NetworkManager.ServerTime.Time + Mathf.Max(0f, end - Time.time);

        internal void RestoreBeforeSpawn(GameManager manager, string id, double now)
        {
            if (!manager.CanSpawnInRound(id) || !saved.TryGetValue(manager, out var cache)
                || !cache.Remove(id, out var data)) return;
            transform.SetPositionAndRotation(data.Position, data.Rotation);
            var previous = data.Snapshot;
            float Left(double end) => (float)Math.Max(0d, end - now);
            var status = previous.StatusEnd <= now && previous.Status != StatusEffect.KnockedDown
                ? StatusEffect.None : previous.Status;
            character.ApplyReplicatedState(previous.Life, status, Left(previous.StatusEnd),
                Left(previous.SlowEnd), previous.Sitting, previous.Lying);
            if (family != null)
            {
                family.SynchronizeFlashlightStun(Left(previous.StunEnd));
                family.SynchronizeAttackCooldown(Left(previous.AttackEnd));
                family.SynchronizeSkillCooldown(Left(previous.SkillEnd));
            }
            if (robber != null) robber.SynchronizeSkillCooldown(Left(previous.SkillEnd));
            // NetworkInventory와 도난 집계가 초기 목록을 한 번만 읽도록 스폰 전에 복원한다.
            if (data.Items != null && TryGetComponent<Inventory>(out var bag)) bag.SetItems(data.Items);
        }

        private void Awake()
        {
            character = GetComponent<BaseCharacterController>();
            family = character as FamilyController;
            robber = character as RobberController;
            usesTrapCooldown = character.Role == Role.Mother;
            var manager = Unity.Netcode.NetworkManager.Singleton;
            if (manager != null) approval = manager.GetComponent<ConnectionApprovalHandler>();
        }

        public override void OnNetworkSpawn()
        {
            character.NetworkSimulation = true;
            var dog = character as DogController;
            if (dog != null) dog.HandlesNoiseItself = false;
            if (IsServer)
            {
                if (dog != null) dog.OnBarked += SendNoise;
                BindGameEvents();
                Publish(true);
                if (family != null) family.OnAttackStarted += HandleAttack;
            }
            else
            {
                state.OnValueChanged += HandleChanged;
                Apply(state.Value);
            }
        }

        public override void OnNetworkDespawn()
        {
            var dog = character as DogController;
            if (dog != null) dog.HandlesNoiseItself = true;
            if (IsServer)
            {
                if (dog != null) dog.OnBarked -= SendNoise;
                SaveForReconnect();
                UnbindGameEvents();
            }
            state.OnValueChanged -= HandleChanged;
            if (family != null) family.OnAttackStarted -= HandleAttack;
            character.NetworkSimulation = false;
        }

        private void BindGameEvents()
        {
            game = GameManager.Instance;
            if (game == null || !NetworkObject.IsPlayerObject) return;
            if (approval == null || approval.gameObject != NetworkManager.gameObject)
                approval = NetworkManager.GetComponent<ConnectionApprovalHandler>();
            if (approval == null || !approval.TryGetPlayerId(OwnerClientId, out playerId)) return;

            character.OnDied += ReportDeath;
            inventory = GetComponent<Inventory>();
            if (inventory == null) return;
            inventory.OnItemAdded += ReportItemAdded;
            inventory.OnItemRemoved += ReportItemRemoved;
            foreach (int id in inventory.ItemIds) game.ReportItemCountChanged(playerId, id, 1);
        }

        private void UnbindGameEvents()
        {
            character.OnDied -= ReportDeath;
            if (inventory == null) return;
            inventory.OnItemAdded -= ReportItemAdded;
            inventory.OnItemRemoved -= ReportItemRemoved;
            // 소유자가 나가면 NGO가 캐릭터와 인벤토리를 제거한다.
            if (game != null && !NetworkManager.ShutdownInProgress)
                foreach (int id in inventory.ItemIds) game.ReportItemCountChanged(playerId, id, -1);
            inventory = null;
        }

        private void ReportDeath()
        {
            if (game != null) game.ReportPlayerDied(playerId);
        }

        private void ReportItemAdded(int id, int _) => game.ReportItemCountChanged(playerId, id, 1);
        private void ReportItemRemoved(int id, int _) => game.ReportItemCountChanged(playerId, id, -1);

        private void SendNoise(Vector3[] points) => ShowNoiseRpc(points);

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        private void ShowNoiseRpc(Vector3[] points)
        {
            if (character is DogController dog) dog.ShowNoise(points);
        }

        private void LateUpdate()
        {
            if (!IsSpawned || !IsServer) return;
            if (character is DogController dog && game != null && game.State == GameState.InProgress) dog.SampleNoise();
            character.TickStatusEffects();
            Publish(false);
        }

        private void Publish(bool force)
        {
            var next = state.Value;
            next.Life = character.CurrentLifeSegments;
            next.Status = character.CurrentStatusEffect;
            next.Sitting = character.IsSitting;
            next.Lying = character.IsLying;
            UpdateEnd(character.StatusEffectEndTime, ref lastStatusEnd, ref next.StatusEnd, force);
            UpdateEnd(character.TrapSlowEndTime, ref lastSlowEnd, ref next.SlowEnd, force);
            UpdateEnd(family != null ? family.FlashlightStunEndTime : 0f,
                ref lastStunEnd, ref next.StunEnd, force);
            if (family != null)
                UpdateEnd(family.AttackCooldownEndTime, ref lastAttackEnd, ref next.AttackEnd, force);

            // 엄마의 함정 쿨타임은 MotherNetworkAdapter의 기존 경로로 복제된다.
            if (!usesTrapCooldown)
            {
                float skillEnd = family != null ? family.SkillCooldownEndTime : robber?.SkillCooldownEndTime ?? 0f;
                UpdateEnd(skillEnd, ref lastSkillEnd, ref next.SkillEnd, force);
            }
            state.Value = next;
        }

        private void UpdateEnd(float localEnd, ref float previous, ref double serverEnd, bool force)
        {
            if (!force && localEnd == previous) return;
            previous = localEnd;
            serverEnd = localEnd <= Time.time ? 0d : NetworkManager.ServerTime.Time + localEnd - Time.time;
        }

        private void HandleChanged(State previous, State current) => Apply(current);
        private void HandleAttack() => GetComponent<NetworkAnimator>()?.SetTrigger("isAttacking");
        private float Remaining(double end) => (float)Math.Max(0d, end - NetworkManager.ServerTime.Time);
        private void Apply(State current)
        {
            character.ApplyReplicatedState(current.Life, current.Status,
                Remaining(current.StatusEnd), Remaining(current.SlowEnd), current.Sitting, current.Lying);
            if (family != null)
            {
                family.SynchronizeFlashlightStun(Remaining(current.StunEnd));
                family.SynchronizeAttackCooldown(Remaining(current.AttackEnd));
                if (!usesTrapCooldown) family.SynchronizeSkillCooldown(Remaining(current.SkillEnd));
            }
            if (robber != null) robber.SynchronizeSkillCooldown(Remaining(current.SkillEnd));
        }
    }
}

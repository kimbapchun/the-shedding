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
            if (IsServer)
            {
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
            if (IsServer) UnbindGameEvents();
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

        private void LateUpdate()
        {
            if (!IsSpawned || !IsServer) return;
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

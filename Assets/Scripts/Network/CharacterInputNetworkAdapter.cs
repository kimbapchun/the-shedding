using Unity.Netcode;
using UnityEngine;
using TheShedding.Characters;
using TheShedding.InventorySystem;

namespace TheShedding.Network
{
    /// <summary>
    /// 원격 클라이언트 소유자의 상호작용·스킬 입력을 서버로 보내 서버에서 실행한다.
    /// 호스트도 같은 요청 경로를 사용한다.
    /// </summary>
    [RequireComponent(typeof(PlayerInputReader), typeof(BaseCharacterController))]
    public class CharacterInputNetworkAdapter : NetworkBehaviour, ICharacterCommands
    {
        protected BaseCharacterController Controller { get; private set; }
        private PlayerInputReader inputReader;

        protected virtual void Awake()
        {
            Controller = GetComponent<BaseCharacterController>();
            inputReader = GetComponent<PlayerInputReader>();
        }

        public override void OnNetworkSpawn()
        {
            if (IsOwner)
                inputReader.Commands = this;
        }

        public override void OnNetworkDespawn()
        {
            if (ReferenceEquals(inputReader.Commands, this))
                inputReader.Commands = null;
        }

        public void Interact(IInteractable target)
        {
            // 클라에서 조준으로 고른 Interactable을 NetworkObjectId로 압축해 서버로 보낸다.
            // 서버는 ID로 다시 찾아 Controller.TryInteractWith에 넘겨 거리만 재검증한다.
            if (target is not Component comp) return;
            if (!comp.TryGetComponent<NetworkObject>(out var no) || !no.IsSpawned) return;
            InteractRpc(no.NetworkObjectId);
        }

        public virtual void Skill() => SkillRpc();
        public void Attack() => AttackRpc();
        public void UseHealItem() => HealRpc();
        public void SetSitting(bool sitting) => SetSittingRpc(sitting);
        public void SetLying(bool lying) => SetLyingRpc(lying);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SetSittingRpc(bool sitting) => Controller.SetSittingState(sitting);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SetLyingRpc(bool lying) => Controller.SetLyingState(lying);
        public void DropItem()
        {
            if (Controller is IInventoryOwner owner) DropRpc(owner.Inventory.SelectedItemId);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SkillRpc() => Controller.OnSkillInput();

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void AttackRpc() => Controller.OnAttackInput();

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void HealRpc()
        {
            if (Controller is RobberCharacterController robber) robber.UseHealItem();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void DropRpc(int itemId)
        {
            if (!Controller.IsActionAllowed || Controller is not IInventoryOwner owner) return;
            var spawner = NetworkItemSpawner.Instance;
            if (spawner != null) spawner.TryDrop(owner.Inventory, itemId,
                transform.position + transform.forward * 1.5f);
        }

        // 위치는 소유자 권위라 서버가 보는 위치로 다시 판정한다. 대상 선택은 클라가 했고
        // 서버는 받은 NetworkObjectId로 Interactable을 찾아 거리만 재검증한다.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void InteractRpc(ulong targetNetworkObjectId)
        {
            var spawned = NetworkManager.SpawnManager?.SpawnedObjects;
            if (spawned == null) return;
            if (!spawned.TryGetValue(targetNetworkObjectId, out var no) || no == null) return;
            if (!no.TryGetComponent<IInteractable>(out var target)) return;
            Controller.TryInteractWith(target);
        }
    }
}

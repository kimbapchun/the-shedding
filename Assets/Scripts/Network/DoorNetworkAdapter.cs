using Unity.Netcode;
using UnityEngine;
using TheShedding.Interactables;

namespace TheShedding.Network
{
    public class DoorNetworkAdapter : NetworkBehaviour
    {
        private readonly NetworkVariable<bool> isOpen = new();
        private IOpenable door;

        private void Awake()
        {
            door = GetComponent<IOpenable>();
            if (door == null)
                Debug.LogError($"[DoorNetworkAdapter] '{name}'에 IOpenable(Door/SlidingDoor)이 없습니다.", this);
        }

        public override void OnNetworkSpawn()
        {
            if (door == null) return;

            if (IsServer)
            {
                isOpen.Value = door.IsOpen;
                door.OnToggled += HandleToggled;
            }
            else
            {
                door.SetOpen(isOpen.Value);
                isOpen.OnValueChanged += HandleValueChanged;
            }
        }

        public override void OnNetworkDespawn()
        {
            if (door == null) return;

            if (IsServer)
                door.OnToggled -= HandleToggled;
            else
                isOpen.OnValueChanged -= HandleValueChanged;
        }

        private void HandleToggled(bool open) => isOpen.Value = open;

        private void HandleValueChanged(bool _, bool open) => door.SetOpen(open);
    }
}

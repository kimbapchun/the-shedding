using TheShedding.Characters;
using TheShedding.GameManagement;
using TheShedding.InventorySystem;
using TheShedding.UI;
using Unity.Netcode;
using UnityEngine;

namespace TheShedding.Network
{
    [RequireComponent(typeof(HUDRoot))]
    public sealed class NetworkHUDBinder : MonoBehaviour
    {
        private HUDRoot hud;
        private NetworkObject boundPlayer;
        private GameManager boundGame;

        private void Awake() => hud = GetComponent<HUDRoot>();

        private void OnEnable() => hud.Bind(null, null, null);

        private void LateUpdate()
        {
            // 씬 HUD와 플레이어 오브젝트는 서로 다른 시점에 생성될 수 있다.
            var network = NetworkManager.Singleton;
            var game = network != null && network.IsListening ? GameManager.Instance : null;
            var player = network != null && network.IsConnectedClient
                ? network.LocalClient?.PlayerObject : null;
            if (player == null || !player.IsSpawned) player = null;

            if (ReferenceEquals(boundPlayer, player) && ReferenceEquals(boundGame, game)) return;
            boundPlayer = player;
            boundGame = game;
            var character = player != null ? player.GetComponent<BaseCharacterController>() : null;
            var inventory = player != null ? player.GetComponent<Inventory>() : null;
            hud.Bind(character, inventory, game);
        }

        private void OnDisable()
        {
            hud.Unbind();
            boundPlayer = null;
            boundGame = null;
        }
    }
}

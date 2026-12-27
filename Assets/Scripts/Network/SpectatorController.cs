using TheShedding.Characters;
using TheShedding.GameManagement;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TheShedding.Network
{
    /// <summary>사망한 로컬 플레이어의 카메라를 살아 있는 다른 플레이어에게 붙인다. Tab으로 전환한다.</summary>
    public class SpectatorController : MonoBehaviour
    {
        private const float RetryInterval = 0.5f;

        private BaseCharacterController watching;
        private ThirdPersonCamera sceneCamera;
        private float nextCheck;

        public bool IsSpectating { get; private set; }

        private void Update()
        {
            var game = GameManager.Instance;
            var network = NetworkManager.Singleton;
            if (game == null || game.State != GameState.InProgress || network == null || !network.IsConnectedClient)
            {
                watching = null;
                IsSpectating = false;
                return;
            }

            var local = network.LocalClient?.PlayerObject;
            IsSpectating = local == null || !local.TryGetComponent<BaseCharacterController>(out var me) || !me.IsAlive();
            if (!IsSpectating)
            {
                watching = null;
                return;
            }

            bool cycle = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
            if (!cycle && (Time.unscaledTime < nextCheck || (watching != null && watching.IsAlive()))) return;
            nextCheck = Time.unscaledTime + RetryInterval;

            // 이 오브젝트는 씬보다 오래 살아 Awake에서 캐싱할 수 없다. 씬이 바뀌어 파괴됐을 때만 다시 찾는다.
            if (sceneCamera == null) sceneCamera = FindAnyObjectByType<ThirdPersonCamera>();
            if (sceneCamera != null) WatchNext(network);
        }

        private void WatchNext(NetworkManager network)
        {
            // NGO가 스폰·디스폰에 맞춰 관리하는 목록이라 씬을 훑지 않아도 된다.
            var players = network.SpawnManager.PlayerObjects;
            int start = -1;
            for (int i = 0; i < players.Count; i++)
            {
                if (watching == null || players[i] == null || players[i].gameObject != watching.gameObject) continue;
                start = i;
                break;
            }

            for (int i = 1; i <= players.Count; i++)
            {
                var player = players[(start + i) % players.Count];
                if (player == null || !player.IsSpawned
                    || !player.TryGetComponent<BaseCharacterController>(out var target) || !target.IsAlive()
                    || !player.TryGetComponent<PlayerInput>(out var input) || input.actions == null) continue;
                sceneCamera.SetTarget(target, input);
                watching = target;
                return;
            }
        }
    }
}

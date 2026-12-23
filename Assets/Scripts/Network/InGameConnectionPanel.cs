using TheShedding.GameManagement;
using TheShedding.Characters;
using Unity.Netcode;
using UnityEngine.InputSystem;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace TheShedding.Network
{
    /// <summary>
    /// 게임 중에도 연결을 끊을 수 있게 해주는 UI.
    ///
    /// 로비 UI는 Bootstrap 씬과 함께 사라지므로 게임 씬에서는 나갈 방법이 없어진다.
    /// NetworkManager의 자식으로 두어 씬 전환에도 살아남게 한다.
    /// 게임 씬 파일을 건드리지 않아 맵 작업과 병합 충돌이 나지 않는 이점도 있다.
    /// </summary>
    public class InGameConnectionPanel : MonoBehaviour
    {
        [Tooltip("게임 중에만 보여줄 패널. 이 컴포넌트가 붙은 오브젝트가 아니라 자식이어야 한다.")]
        [SerializeField] private GameObject panel;

        [SerializeField] private Button leaveButton;

        [Tooltip("재접속 중임을 알리는 텍스트. 없어도 동작한다.")]
        [SerializeField] private TMP_Text statusText;

        private ConnectionManager m_Connection;

        private void Start()
        {
            m_Connection = ConnectionManager.Instance;

            if (m_Connection == null)
            {
                Debug.LogError("[InGameConnectionPanel] ConnectionManager를 찾지 못했습니다. " +
                               "NetworkManager 오브젝트에 붙어 있는지 확인하세요.");
                enabled = false;
                return;
            }

            leaveButton.onClick.AddListener(Leave);
            m_Connection.OnStateChanged += HandleStateChanged;

            // 연결 상태는 그대로인 채 씬만 바뀌는 경우(로비 → 게임)가 있다.
            SceneManager.activeSceneChanged += HandleActiveSceneChanged;

            Refresh();
        }

        private void OnDestroy()
        {
            SceneManager.activeSceneChanged -= HandleActiveSceneChanged;

            if (m_Connection == null)
            {
                return;
            }

            leaveButton.onClick.RemoveListener(Leave);
            m_Connection.OnStateChanged -= HandleStateChanged;
        }

        private void HandleStateChanged(ConnectionState state)
        {
            Refresh();
        }

        private void HandleActiveSceneChanged(Scene previous, Scene next)
        {
            Refresh();
        }

        /// <summary>로비에는 이미 연결 끊기 버튼이 있으므로 게임 씬에서만 보여준다.</summary>
        private void Leave()
        {
            var game = GameManager.Instance;
            if (!m_Connection.IsHost && m_Connection.State == ConnectionState.Connected && game != null
                && game.State == GameState.InProgress && game.TryGetComponent<GameManagerNetworkAdapter>(out var adapter)
                && adapter.IsSpawned)
            {
                adapter.LeaveRoundRpc();
                StartCoroutine(LeaveFallback());
                return;
            }
            m_Connection.Disconnect();
        }

        private System.Collections.IEnumerator LeaveFallback()
        {
            yield return new WaitForSecondsRealtime(2f);
            if (m_Connection != null && m_Connection.State != ConnectionState.Disconnected) m_Connection.Disconnect();
        }

        private BaseCharacterController watching;
        private float nextCheck;
        private bool spectating;

        private void Update()
        {
            var game = GameManager.Instance;
            var network = NetworkManager.Singleton;
            if (game == null || game.State != GameState.InProgress || network == null || !network.IsConnectedClient)
            {
                watching = null;
                spectating = false;
                return;
            }
            var local = network.LocalClient?.PlayerObject;
            spectating = local == null || !local.TryGetComponent<BaseCharacterController>(out var me) || !me.IsAlive();
            if (!spectating) { watching = null; return; }
            bool cycle = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
            if (!cycle && (Time.unscaledTime < nextCheck || (watching != null && watching.IsAlive()))) return;
            nextCheck = Time.unscaledTime + 0.5f;
            var camera = FindAnyObjectByType<ThirdPersonCamera>();
            if (camera == null) return;
            var targets = FindObjectsByType<BaseCharacterController>(FindObjectsSortMode.InstanceID);
            int start = System.Array.IndexOf(targets, watching);
            for (int i = 1; i <= targets.Length; i++)
            {
                var target = targets[(start + i) % targets.Length];
                if (!target.IsAlive() || !target.TryGetComponent<NetworkObject>(out var obj) || !obj.IsSpawned
                    || !obj.IsPlayerObject || !target.TryGetComponent<PlayerInput>(out var input) || input.actions == null) continue;
                camera.SetTarget(target, input);
                watching = target;
                break;
            }
        }

        private void OnGUI()
        {
            var game = GameManager.Instance;
            if (game == null || game.State != GameState.InProgress || m_Connection == null
                || !game.TryGetComponent<GameManagerNetworkAdapter>(out var adapter) || !adapter.IsSpawned) return;
            var role = game.GetRole(m_Connection.LocalPlayerId);
            string goal = role == Role.Robber ? "Steal the target items" : "Protect the items until time runs out";
            GUILayout.BeginArea(new Rect((Screen.width - 360) * 0.5f, Screen.height - 155, 360, 150));
            GUILayout.Box(spectating ? "Spectating  /  Tab: next player" : role + "  /  " + goal);
            int number = 0;
            foreach (string id in game.RegisteredPlayerIds)
            {
                number++;
                int seconds = adapter.ReconnectSeconds(id);
                if (seconds > 0) GUILayout.Box($"Player {number} disconnected  /  {seconds}s remaining");
            }
            GUILayout.EndArea();
        }

        private void Refresh()
        {
            var loader = NetworkSceneLoader.Instance;
            var inLobby = loader != null &&
                          SceneManager.GetActiveScene().name == loader.LobbySceneName;

            var state = m_Connection.State;
            var reconnecting = state == ConnectionState.Reconnecting;
            var connected = state == ConnectionState.Connected || reconnecting;
            panel.SetActive(!inLobby && connected);

            if (statusText != null)
            {
                // 재접속 중에는 패널이 그대로라 화면이 멈춘 것처럼 보인다.
                statusText.text = reconnecting ? "재접속 시도 중..." : string.Empty;
            }
        }
    }
}

using System.Collections;
using TheShedding.GameManagement;
using UnityEngine;

namespace TheShedding.Network
{
    /// <summary>나가기 처리. 라운드 중인 클라이언트는 재접속 유예 없이 나가도록 서버에 먼저 알린다.</summary>
    public class RoundLeaveHandler : MonoBehaviour
    {
        private const float FallbackSeconds = 2f;

        public void Leave()
        {
            var connection = ConnectionManager.Instance;
            if (connection == null) return;

            var game = GameManager.Instance;
            if (!connection.IsHost && connection.State == ConnectionState.Connected && game != null
                && game.State == GameState.InProgress && game.TryGetComponent<GameManagerNetworkAdapter>(out var adapter)
                && adapter.IsSpawned)
            {
                adapter.LeaveRoundRpc();
                StartCoroutine(DisconnectIfNoResponse(connection));
                return;
            }
            connection.Disconnect();
        }

        private static IEnumerator DisconnectIfNoResponse(ConnectionManager connection)
        {
            yield return new WaitForSecondsRealtime(FallbackSeconds);
            if (connection != null && connection.State != ConnectionState.Disconnected) connection.Disconnect();
        }
    }
}

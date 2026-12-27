using System.Collections.Generic;
using TheShedding.GameManagement;
using UnityEngine;

#warning RoundStatusOverlay는 임시 OnGUI UI입니다. 정식 HUD(uGUI)로 교체한 뒤 삭제하세요.

namespace TheShedding.Network
{
    /// <summary>임시 UI. 미션 목표와 끊긴 플레이어의 남은 재접속 시간을 보여준다.</summary>
    [RequireComponent(typeof(SpectatorController))]
    public class RoundStatusOverlay : MonoBehaviour
    {
        private const float Width = 360f, LineHeight = 24f, LineGap = 4f, BottomOffset = 155f;

        // 문자열은 값이 바뀔 때만 만든다. OnGUI는 매 프레임 여러 번 불린다.
        private readonly List<int> seconds = new();
        private readonly List<string> lines = new();
        private SpectatorController spectator;
        private string header;
        private Role headerRole;
        private bool headerSpectating, visible;

        private void Awake()
        {
            spectator = GetComponent<SpectatorController>();
            useGUILayout = false;
        }

        private void Update()
        {
            var game = GameManager.Instance;
            var connection = ConnectionManager.Instance;
            visible = false;
            if (game == null || game.State != GameState.InProgress || connection == null
                || !game.TryGetComponent<GameManagerNetworkAdapter>(out var adapter) || !adapter.IsSpawned) return;
            visible = true;

            UpdateHeader(game.GetRole(connection.LocalPlayerId), spectator.IsSpectating);
            UpdateReconnects(adapter);
        }

        private void UpdateHeader(Role role, bool spectating)
        {
            if (header != null && role == headerRole && spectating == headerSpectating) return;
            headerRole = role;
            headerSpectating = spectating;
            string goal = role == Role.Robber ? "Steal the target items" : "Protect the items until time runs out";
            header = spectating ? "Spectating  /  Tab: next player" : $"{role}  /  {goal}";
        }

        private void UpdateReconnects(GameManagerNetworkAdapter adapter)
        {
            int count = adapter.PlayerCount;
            while (seconds.Count < count)
            {
                seconds.Add(0);
                lines.Add(null);
            }
            while (seconds.Count > count)
            {
                seconds.RemoveAt(seconds.Count - 1);
                lines.RemoveAt(lines.Count - 1);
            }
            for (int i = 0; i < count; i++)
            {
                int left = adapter.ReconnectSecondsAt(i);
                if (left == seconds[i]) continue;
                seconds[i] = left;
                lines[i] = left > 0 ? $"Player {i + 1} disconnected  /  {left}s remaining" : null;
            }
        }

        private void OnGUI()
        {
            if (!visible) return;
            var rect = new Rect((Screen.width - Width) * 0.5f, Screen.height - BottomOffset, Width, LineHeight);
            GUI.Box(rect, header);
            foreach (string line in lines)
            {
                if (line == null) continue;
                rect.y += LineHeight + LineGap;
                GUI.Box(rect, line);
            }
        }
    }
}

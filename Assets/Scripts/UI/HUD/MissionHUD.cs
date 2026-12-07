using TheShedding.GameManagement;
using TMPro;
using UnityEngine;

namespace TheShedding.UI.HUD
{
    /// <summary>
    /// 미션 HUD. 라운드 남은 시간(mm:ss)과 훔친 아이템 카운트("N / M")를 표시한다.
    /// 승패/대기 상태에서는 타이머 자리에 상태 텍스트를 띄운다.
    /// </summary>
    public class MissionHUD : MonoBehaviour
    {
        [Header("Text Targets")]
        [SerializeField] private TMP_Text timerText;
        [SerializeField] private TMP_Text stolenCountText;

        [Header("Formats")]
        [SerializeField] private string timerFormat = "{0:00}:{1:00}";
        [SerializeField] private string stolenCountFormat = "{0} / {1}";

        [Header("State Labels")]
        [SerializeField] private string waitingLabel = "--:--";
        [SerializeField] private string familyWinLabel = "Family Win";
        [SerializeField] private string robberWinLabel = "Robber Win";

        private GameManager boundGameManager;

        // 1초 단위로 양자화된 마지막 표시값. 같으면 TMP 세팅 자체를 생략해 GC를 피한다.
        private int lastMinutes = -1;
        private int lastSeconds = -1;

        public void Bind(GameManager gameManager)
        {
            Unbind();
            boundGameManager = gameManager;
            if (boundGameManager == null) return;

            boundGameManager.OnStateChanged += HandleStateChanged;
            boundGameManager.OnRoundEndTimeChanged += HandleRoundEndTimeChanged;
            boundGameManager.OnStolenCountChanged += HandleStolenCountChanged;

            RenderTimer();
            RenderStolenCount(boundGameManager.StolenCount);
        }

        public void Unbind()
        {
            if (boundGameManager == null) return;
            boundGameManager.OnStateChanged -= HandleStateChanged;
            boundGameManager.OnRoundEndTimeChanged -= HandleRoundEndTimeChanged;
            boundGameManager.OnStolenCountChanged -= HandleStolenCountChanged;
            boundGameManager = null;
        }

        private void Update()
        {
            if (boundGameManager == null) return;
            if (boundGameManager.State != GameState.InProgress) return;
            RenderTimer();
        }

        private void HandleStateChanged(GameState state) => RenderTimer();
        private void HandleRoundEndTimeChanged(float endTime) => RenderTimer();
        private void HandleStolenCountChanged(int count) => RenderStolenCount(count);

        private void RenderTimer()
        {
            if (timerText == null || boundGameManager == null) return;

            switch (boundGameManager.State)
            {
                case GameState.Waiting:
                    SetTimerLabel(waitingLabel);
                    return;
                case GameState.FamilyWin:
                    SetTimerLabel(familyWinLabel);
                    return;
                case GameState.RobberWin:
                    SetTimerLabel(robberWinLabel);
                    return;
            }

            float remaining = Mathf.Max(0f, boundGameManager.RoundEndTime - Time.time);
            int minutes = Mathf.FloorToInt(remaining / 60f);
            int seconds = Mathf.FloorToInt(remaining % 60f);

            if (minutes == lastMinutes && seconds == lastSeconds) return;
            lastMinutes = minutes;
            lastSeconds = seconds;
            // TMP SetText는 내부 char 버퍼로 포맷하므로 string.Format과 달리 할당이 없다.
            timerText.SetText(timerFormat, minutes, seconds);
        }

        private void SetTimerLabel(string label)
        {
            // 라벨은 상태 전이 때만 바뀌므로 문자열 비교로 중복 세팅만 피한다.
            if (timerText.text != label) timerText.text = label;
            lastMinutes = -1;
            lastSeconds = -1;
        }

        private void RenderStolenCount(int count)
        {
            if (stolenCountText == null || boundGameManager == null) return;
            stolenCountText.SetText(stolenCountFormat, count, boundGameManager.StolenCountGoal);
        }
    }
}

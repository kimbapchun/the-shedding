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
                    timerText.text = waitingLabel;
                    return;
                case GameState.FamilyWin:
                    timerText.text = familyWinLabel;
                    return;
                case GameState.RobberWin:
                    timerText.text = robberWinLabel;
                    return;
            }

            float remaining = Mathf.Max(0f, boundGameManager.RoundEndTime - Time.time);
            int minutes = Mathf.FloorToInt(remaining / 60f);
            int seconds = Mathf.FloorToInt(remaining % 60f);
            timerText.text = string.Format(timerFormat, minutes, seconds);
        }

        private void RenderStolenCount(int count)
        {
            if (stolenCountText == null || boundGameManager == null) return;
            stolenCountText.text = string.Format(stolenCountFormat, count, boundGameManager.StolenCountGoal);
        }
    }
}

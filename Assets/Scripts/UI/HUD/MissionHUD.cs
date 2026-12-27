using TheShedding.GameManagement;
using TMPro;
using UnityEngine.UI;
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
        private TMP_Text resultLabel;

        private TMP_Text CreateLabel(string title, Vector2 anchor, Vector2 offset, Vector2 size, int fontSize)
        {
            var panel = new GameObject(title, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)panel.transform;
            rect.SetParent(GetComponentInParent<Canvas>().transform, false);
            rect.anchorMin = rect.anchorMax = anchor;
            rect.anchoredPosition = offset;
            rect.sizeDelta = size;
            var background = panel.GetComponent<Image>();
            background.raycastTarget = false;
            background.color = new Color(0.04f, 0.06f, 0.09f, 0.86f);
            var text = new GameObject("Label", typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            text.rectTransform.SetParent(rect, false);
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.sizeDelta = Vector2.zero;
            text.font = timerText.font;
            text.fontSize = fontSize;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            return text;
        }

        private void RenderResult()
        {
            bool finished = boundGameManager != null && boundGameManager.RoundFinished;
            if (finished && resultLabel == null)
                resultLabel = CreateLabel("Round result", Vector2.one * 0.5f,
                    Vector2.zero, new Vector2(560f, 160f), 42);
            if (resultLabel == null) return;
            resultLabel.transform.parent.gameObject.SetActive(finished);
            if (!finished) return;
            var winner = boundGameManager.State == GameState.FamilyWin ? familyWinLabel : robberWinLabel;
            string reason = boundGameManager.EndReason switch
            {
                RoundEndReason.Timeout => "Time ran out",
                RoundEndReason.RobbersEliminated => "All robbers eliminated",
                RoundEndReason.FamilyEliminated => "All family members eliminated",
                RoundEndReason.TheftGoal => "Theft goal reached",
                _ => string.Empty
            };
            if (reason.Length > 0)
                winner += "\n<size=26>" + reason + "</size>";
            resultLabel.text = winner + "\n<size=22>Returning to lobby...</size>";
        }

        // 1초 단위로 양자화된 마지막 표시값. 같으면 TMP 세팅 자체를 생략해 GC를 피한다.
        private int lastMinutes = -1;
        private int lastSeconds = -1;

        public void Bind(GameManager gameManager)
        {
            Unbind();
            lastMinutes = -1;
            lastSeconds = -1;
            boundGameManager = gameManager;
            RenderResult();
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

        private void HandleStateChanged(GameState state)
        {
            RenderResult();
            RenderTimer();
        }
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

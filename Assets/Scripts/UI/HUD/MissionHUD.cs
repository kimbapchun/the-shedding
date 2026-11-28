using TheShedding.GameManagement;
using UnityEngine;

namespace TheShedding.UI.HUD
{
    /// <summary>
    /// 미션 HUD. 남은 라운드 시간과 훔친 아이템 카운트를 표시한다.
    ///
    /// 바인딩 포인트:
    ///  - GameManager.OnStateChanged(GameState)
    ///  - GameManager.OnRoundEndTimeChanged(float)
    ///  - GameManager.OnStolenCountChanged(int)
    /// 남은 시간은 매 프레임 (RoundEndTime - Time.time)을 폴링한다.
    /// </summary>
    public class MissionHUD : MonoBehaviour
    {
        private GameManager boundGameManager;

        public void Bind(GameManager gameManager)
        {
            Unbind();
            boundGameManager = gameManager;
            if (boundGameManager == null) return;

            boundGameManager.OnStateChanged += HandleStateChanged;
            boundGameManager.OnRoundEndTimeChanged += HandleRoundEndTimeChanged;
            boundGameManager.OnStolenCountChanged += HandleStolenCountChanged;

            // TODO: 초기 스냅샷 (state/stolenCount/roundEndTime) 반영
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
            // TODO: remaining = boundGameManager.RoundEndTime - Time.time; 타이머 텍스트 갱신
        }

        private void HandleStateChanged(GameState state) { /* TODO */ }
        private void HandleRoundEndTimeChanged(float endTime) { /* TODO */ }
        private void HandleStolenCountChanged(int count) { /* TODO */ }
    }
}

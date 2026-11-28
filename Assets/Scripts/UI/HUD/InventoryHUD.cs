using TheShedding.InventorySystem;
using UnityEngine;

namespace TheShedding.UI.HUD
{
    /// <summary>
    /// 인벤토리 슬롯 표시 HUD. Inventory의 이벤트에만 반응하여 렌더하고, 상태는 들고 있지 않는다.
    ///
    /// 바인딩 포인트:
    ///  - Inventory.OnItemAdded(id, index)
    ///  - Inventory.OnItemRemoved(id, index)
    ///  - Inventory.OnSelectedItemChanged(id)
    /// 아이콘 조회는 ItemDatabase를 사용한다.
    /// </summary>
    public class InventoryHUD : MonoBehaviour
    {
        private Inventory boundInventory;

        public void Bind(Inventory inventory)
        {
            Unbind();
            boundInventory = inventory;
            if (boundInventory == null) return;

            boundInventory.OnItemAdded += HandleItemAdded;
            boundInventory.OnItemRemoved += HandleItemRemoved;
            boundInventory.OnSelectedItemChanged += HandleSelectionChanged;

            // TODO: 초기 스냅샷으로 슬롯 재구성
        }

        public void Unbind()
        {
            if (boundInventory == null) return;
            boundInventory.OnItemAdded -= HandleItemAdded;
            boundInventory.OnItemRemoved -= HandleItemRemoved;
            boundInventory.OnSelectedItemChanged -= HandleSelectionChanged;
            boundInventory = null;
        }

        private void HandleItemAdded(int id, int index) { /* TODO */ }
        private void HandleItemRemoved(int id, int index) { /* TODO */ }
        private void HandleSelectionChanged(int id) { /* TODO */ }
    }
}

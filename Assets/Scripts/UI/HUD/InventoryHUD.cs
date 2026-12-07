using System;
using TheShedding.InventorySystem;
using TheShedding.Items;
using UnityEngine;
using UnityEngine.UI;

namespace TheShedding.UI.HUD
{
    /// <summary>
    /// 인벤토리 슬롯 표시 HUD. 슬롯 Icon 교체 + 선택 Bg Sprite 토글.
    /// Capacity를 초과하는 슬롯은 SetActive(false)로 숨겨 Horizontal Layout Group이 자동 재배치한다.
    /// </summary>
    public class InventoryHUD : MonoBehaviour
    {
        [Header("Database")]
        [SerializeField] private ItemDatabase itemDatabase;

        [Header("Slots")]
        [Tooltip("Hierarchy 순서대로. Inventory.Capacity를 초과하는 슬롯은 자동으로 숨긴다.")]
        [SerializeField] private SlotView[] slots;

        [Header("Selection Background")]
        [Tooltip("선택되지 않은 슬롯의 Bg Sprite (예: Inventory_Bg_01).")]
        [SerializeField] private Sprite unselectedBgSprite;
        [Tooltip("선택된 슬롯의 Bg Sprite (예: Inventory_Bg_02).")]
        [SerializeField] private Sprite selectedBgSprite;

        private Inventory boundInventory;

        public void Bind(Inventory inventory)
        {
            Unbind();
            boundInventory = inventory;
            if (boundInventory == null) return;

            boundInventory.OnItemAdded += HandleItemAdded;
            boundInventory.OnItemRemoved += HandleItemRemoved;
            boundInventory.OnSelectedItemChanged += HandleSelectionChanged;

            RefreshSlots();
        }

        public void Unbind()
        {
            if (boundInventory != null)
            {
                boundInventory.OnItemAdded -= HandleItemAdded;
                boundInventory.OnItemRemoved -= HandleItemRemoved;
                boundInventory.OnSelectedItemChanged -= HandleSelectionChanged;
                boundInventory = null;
            }
            ClearAllSlots();
        }

        private void HandleItemAdded(int id, int index) => RefreshSlots();
        private void HandleItemRemoved(int id, int index) => RefreshSlots();
        private void HandleSelectionChanged(int id) => RefreshSelection();

        private void RefreshSlots()
        {
            if (boundInventory == null || slots == null) return;
            int capacity = boundInventory.Capacity;
            int count = boundInventory.Count;

            for (int i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];

                bool active = i < capacity;
                if (slot.root != null) slot.root.SetActive(active);
                if (!active) continue;

                if (i < count)
                {
                    int id = boundInventory.ItemIds[i];
                    var data = itemDatabase != null ? itemDatabase.Get(id) : null;
                    SetIcon(slot, data != null ? data.icon : null);
                }
                else
                {
                    SetIcon(slot, null);
                }
            }
            RefreshSelection();
        }

        private void RefreshSelection()
        {
            if (boundInventory == null || slots == null) return;
            int selectedIndex = boundInventory.SelectedIndex;
            for (int i = 0; i < slots.Length; i++)
            {
                var bg = slots[i].bg;
                if (bg == null) continue;
                bg.sprite = (i == selectedIndex) ? selectedBgSprite : unselectedBgSprite;
            }
        }

        private void SetIcon(SlotView slot, Sprite sprite)
        {
            if (slot.icon == null) return;
            slot.icon.sprite = sprite;
            slot.icon.enabled = sprite != null;
        }

        private void ClearAllSlots()
        {
            if (slots == null) return;
            for (int i = 0; i < slots.Length; i++)
            {
                SetIcon(slots[i], null);
                if (slots[i].bg != null) slots[i].bg.sprite = unselectedBgSprite;
            }
        }

        [Serializable]
        private struct SlotView
        {
            public GameObject root;
            public Image icon;
            public Image bg;
        }
    }
}

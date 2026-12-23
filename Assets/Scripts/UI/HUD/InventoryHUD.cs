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
                    SetIcon(slot, data != null && data.icon != null ? data.icon :
                        id >= 1 && id <= 5 ? HudGlyphs.Get(id - 1) : null);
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

    // 지정 스프라이트가 없는 테스트 빌드 전용 16x9 픽셀 아이콘.
    internal static class HudGlyphs
    {
        private static readonly string[] Rows = {
            "066090099009600600006006900990090660",
            "0180018001801ff81ff80180018001800000",
            "018003c007e00ff01ff83ffc0db00db00db0",
            "3ffc666643c23ffc1ff80ff007e003c00180",
            "40024002524a2a54142808101ff83ffc0000",
            "03c00ff01ff83ffc7ffe60067ffe399c1ff8",
            "03c006600c300c300c300c30066003c00180",
            "018009901998399c19980990018001800000",
            "000003c006600c3018180c30066003c00000",
            "2004100808100ff01ff83ffc399c399c1ff8",
            "008001c003e007f00ff81ffc018001800180",
            "018003c007e003c00180018003c007e00ff0",
        };
        private static readonly Sprite[] Cache = new Sprite[Rows.Length];

        public static Sprite Get(int index)
        {
            if (index < 0 || index >= Rows.Length) return null;
            if (Cache[index] != null) return Cache[index];
            var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var pixels = new Color[256];
            var color = Color.HSVToRGB((0.54f + 0.137f * index) % 1f, 0.54f, 1f);
            for (int y = 0; y < 9; y++)
            {
                int bits = Convert.ToInt32(Rows[index].Substring(y * 4, 4), 16);
                for (int x = 0; x < 16; x++)
                    if ((bits & (1 << x)) != 0) pixels[(12 - y) * 16 + x] = color;
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            Cache[index] = Sprite.Create(tex, new Rect(0, 0, 16, 16), Vector2.one * 0.5f, 16f, 0, SpriteMeshType.FullRect);
            return Cache[index];
        }
    }
}

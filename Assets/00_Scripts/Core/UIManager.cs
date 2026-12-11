using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class UIManager : MonoBehaviour
{
    [SerializeField] Slider expSlider;

    [Space]
    [SerializeField] LevelManagerSO levelManager;

    [Space]
    [SerializeField] PlayerInventory playerInventory;
    [SerializeField] Transform itemIconRoot;
    [SerializeField] Image itemIconPrefab;

    private readonly List<Image> _itemIcons = new();

    private void Start()
    {
        levelManager.expUpEvent.AddListener(UpdateExpUI);
        playerInventory.OnInventoryChanged += UpdateItemUI;
        UpdateExpUI();
        UpdateItemUI();
    }

    private void OnDestroy()
    {
        if (playerInventory != null)
            playerInventory.OnInventoryChanged -= UpdateItemUI;
        levelManager.expUpEvent.RemoveListener(UpdateExpUI);
    }

    public void UpdateExpUI()
    {
        expSlider.maxValue = levelManager.requireEXP;
        expSlider.value = levelManager.nowEXP;
    }

    /// <summary>보유 아이템 목록 순서대로 아이콘 슬롯을 갱신. 부족한 슬롯은 생성하고 남는 슬롯은 비활성화</summary>
    public void UpdateItemUI()
    {
        var items = playerInventory.Items;
        while (_itemIcons.Count < items.Count)
            _itemIcons.Add(Instantiate(itemIconPrefab, itemIconRoot));

        for (int i = 0; i < _itemIcons.Count; i++)
        {
            bool active = i < items.Count;
            _itemIcons[i].gameObject.SetActive(active);
            if (active)
                _itemIcons[i].sprite = items[i].Icon;
        }
    }
}

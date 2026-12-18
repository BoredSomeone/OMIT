using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 레벨업 선택 카드 1장. 아이템 정보 표시와 Animator 연출(Back, Flip, Front, Highlight, Discard)을 담당한다.
/// 위치 이동은 LevelUpCardPresenter가 처리하고, 이 클래스는 카드 모습의 변화만 다룬다.
/// Animator는 Update Mode가 Unscaled Time이어야 일시정지 중에도 재생된다.
/// </summary>
public class LevelUpCardView : MonoBehaviour
{
    private const string BackState = "Back";
    private const string FrontState = "Front";
    private const string HighlightState = "Highlight";
    private const string DiscardState = "Discard";

    private static readonly int FlipTrigger = Animator.StringToHash("Flip");
    private static readonly int HighlightTrigger = Animator.StringToHash("Highlight");
    private static readonly int DiscardTrigger = Animator.StringToHash("Discard");

    [SerializeField] private Animator animator;
    [SerializeField] private Button button;
    [SerializeField] private Image iconImage;
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private TMP_Text descriptionText;

    /// <summary>이 카드가 보여주는 아이템 프리팹</summary>
    public ItemBase Item { get; private set; }

    public RectTransform Rect => (RectTransform)transform;
    public Button Button => button;

    /// <summary>카드가 클릭(제출)되었을 때 호출</summary>
    public event Action<LevelUpCardView> Clicked;

    private void Awake()
    {
        button.onClick.AddListener(OnButtonClicked);
    }

    private void OnDestroy()
    {
        if (button != null)
            button.onClick.RemoveListener(OnButtonClicked);
    }

    /// <summary>카드에 아이템 정보를 채우고 뒷면 상태로 초기화한다</summary>
    public void Bind(ItemBase item, LocalizedDataSO localizedData)
    {
        Item = item;
        gameObject.SetActive(true);
        SetInteractable(false);

        iconImage.sprite = item.Icon;
        iconImage.enabled = item.Icon != null;

        var font = localizedData.GetFont(FontType.Body);
        if (font != null)
        {
            nameText.font = font;
            descriptionText.font = font;
        }
        nameText.text = localizedData.GetText(item.NameKey);
        descriptionText.text = item.EffectScript();

        animator.ResetTrigger(FlipTrigger);
        animator.ResetTrigger(HighlightTrigger);
        animator.ResetTrigger(DiscardTrigger);
        animator.Play(BackState, 0, 0f);
        animator.Update(0f);
    }

    /// <summary>카드를 숨기고 아이템 연결을 해제한다</summary>
    public void Hide()
    {
        Item = null;
        SetInteractable(false);
        gameObject.SetActive(false);
    }

    /// <summary>카드 버튼의 입력 가능 여부를 설정한다</summary>
    public void SetInteractable(bool interactable)
    {
        button.interactable = interactable;
    }

    /// <summary>뒷면에서 앞면으로 뒤집는다. 앞면 상태가 될 때까지 대기</summary>
    public UniTask FlipAsync(CancellationToken ct)
    {
        return PlayAsync(FlipTrigger, FrontState, false, ct);
    }

    /// <summary>선택 후보로 강조한다. 강조 모션이 끝날 때까지 대기</summary>
    public UniTask HighlightAsync(CancellationToken ct)
    {
        return PlayAsync(HighlightTrigger, HighlightState, true, ct);
    }

    /// <summary>탈락 연출(사라짐)을 재생한다. 연출이 끝날 때까지 대기</summary>
    public UniTask DiscardAsync(CancellationToken ct)
    {
        return PlayAsync(DiscardTrigger, DiscardState, true, ct);
    }

    /// <summary>트리거를 발동하고 목표 상태에 도달(필요하면 재생 완료)할 때까지 대기한다</summary>
    private async UniTask PlayAsync(int trigger, string stateName, bool waitFinish, CancellationToken ct)
    {
        animator.SetTrigger(trigger);
        await UniTask.WaitUntil(() => IsInState(stateName, waitFinish), cancellationToken: ct);
    }

    /// <summary>Animator가 해당 상태에 있는지(waitFinish면 재생 완료까지) 확인</summary>
    private bool IsInState(string stateName, bool finished)
    {
        var info = animator.GetCurrentAnimatorStateInfo(0);
        return info.IsName(stateName) && (!finished || info.normalizedTime >= 1f);
    }

    /// <summary>버튼 클릭을 외부로 전달</summary>
    private void OnButtonClicked()
    {
        Clicked?.Invoke(this);
    }
}

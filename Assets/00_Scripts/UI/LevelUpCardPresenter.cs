using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;

public class LevelUpCardPresenter : MonoBehaviour
{
    [Header("Reference")]
    [SerializeField] private LevelUpSelectionSO selection;
    [SerializeField] private PlayerInventory inventory;
    [SerializeField] private LocalizedDataSO localizedData;
    [SerializeField] private LevelUpCardView cardPrefab;

    [Header("Count")]
    [SerializeField] private int candidateCount = 5;
    [SerializeField] private int choiceCount = 3;

    [Header("Layout")]
    [SerializeField] private Vector2 deckPosition = new(0f, 0f);
    [SerializeField] private float candidateSpacing = 110f;
    [SerializeField] private float choiceSpacing = 150f;
    [SerializeField] private float rowY = 0f;

    [Header("Timing (sec, unscaled)")]
    [SerializeField] private float dealInterval = 0.06f;
    [SerializeField] private float dealDuration = 0.25f;
    [SerializeField] private float flipInterval = 0.08f;
    [SerializeField] private float holdAfterFlip = 0.4f;
    [SerializeField] private float moveDuration = 0.35f;

    private readonly List<LevelUpCardView> _cards = new();
    private CancellationTokenSource _cts;
    private bool _chosen;

    /// <summary>카드 선택이 끝났을 때. 스킵은 포함되지 않음</summary>
    public event Action ItemChosen;

    private void OnDisable()
    {
        CancelRunning();
    }

    private void OnDestroy()
    {
        CancelRunning();
        foreach (var card in _cards)
            if (card != null)
                card.Clicked -= OnCardClicked;
    }

    /// <summary>카드 연출을 처음부터 시작한다. 진행 중인 연출은 취소하고 카드를 모두 정리한다</summary>
    public void Present()
    {
        if (!isActiveAndEnabled)
            return;

        CancelRunning();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
        RunAsync(_cts.Token).Forget();
    }

    /// <summary>진행 중인 연출을 취소</summary>
    private void CancelRunning()
    {
        if (_cts == null)
            return;

        _cts.Cancel();
        _cts.Dispose();
        _cts = null;
    }

    /// <summary>후보 뽑기 → 펼치기 → 뒤집기 → 3장 선택 → 선택지로 이동 → 입력 활성화 순으로 진행</summary>
    private async UniTaskVoid RunAsync(CancellationToken ct)
    {
        try
        {
            _chosen = false;
            foreach (var card in _cards)
                card.Hide();

            var ownedIds = inventory.IsSingleHoldable().Select(i => i.Id).ToList();
            List<ItemBase> candidates = selection.PickItems(candidateCount, null, ownedIds);
            if (candidates.Count == 0)
                return; //선택지 없음. 스킵 버튼만 사용 가능

            var cards = PrepareCards(candidates);
            Vector2[] fanSlots = MakeSlots(cards.Count, candidateSpacing);

            await UniTask.WhenAll(cards.Select((c, i) => DealAsync(c, fanSlots[i], i, ct)));
            await UniTask.WhenAll(cards.Select((c, i) => FlipDelayedAsync(c, i, ct)));
            await UniTask.Delay(TimeSpan.FromSeconds(holdAfterFlip), DelayType.UnscaledDeltaTime, cancellationToken: ct);

            var chosenCards = PickRandomCards(cards, choiceCount);
            var droppedCards = cards.Except(chosenCards).ToList();
            await UniTask.WhenAll(
                chosenCards.Select(c => c.HighlightAsync(ct))
                    .Concat(droppedCards.Select(c => c.DiscardAsync(ct))));
            foreach (var card in droppedCards)
                card.Hide();

            Vector2[] choiceSlots = MakeSlots(chosenCards.Count, choiceSpacing);
            await UniTask.WhenAll(chosenCards.Select((c, i) => MoveAsync(c.Rect, choiceSlots[i], moveDuration, ct)));

            foreach (var card in chosenCards)
                card.SetInteractable(true);
            if (EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(chosenCards[0].Button.gameObject);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>후보 수만큼 카드를 준비(부족하면 생성)하고 덱 위치에 뒷면으로 놓는다</summary>
    private List<LevelUpCardView> PrepareCards(List<ItemBase> items)
    {
        while (_cards.Count < items.Count)
        {
            var card = Instantiate(cardPrefab, transform);
            card.Clicked += OnCardClicked;
            _cards.Add(card);
        }

        var used = new List<LevelUpCardView>();
        for (int i = 0; i < items.Count; i++)
        {
            _cards[i].Bind(items[i], localizedData);
            _cards[i].Rect.anchoredPosition = deckPosition;
            used.Add(_cards[i]);
        }
        return used;
    }

    /// <summary>덱 위치에서 펼침 슬롯으로 순서대로(index * dealInterval 지연) 이동</summary>
    private async UniTask DealAsync(LevelUpCardView card, Vector2 to, int index, CancellationToken ct)
    {
        await UniTask.Delay(TimeSpan.FromSeconds(index * dealInterval), DelayType.UnscaledDeltaTime, cancellationToken: ct);
        await MoveAsync(card.Rect, to, dealDuration, ct);
    }

    /// <summary>index * flipInterval 만큼 기다린 뒤 카드를 뒤집는다 (촤라락 연출)</summary>
    private async UniTask FlipDelayedAsync(LevelUpCardView card, int index, CancellationToken ct)
    {
        await UniTask.Delay(TimeSpan.FromSeconds(index * flipInterval), DelayType.UnscaledDeltaTime, cancellationToken: ct);
        await card.FlipAsync(ct);
    }

    /// <summary>카드 중 count장을 무작위로 골라 원래 순서대로 반환. count 이하면 전부 반환</summary>
    private static List<LevelUpCardView> PickRandomCards(List<LevelUpCardView> cards, int count)
    {
        if (cards.Count <= count)
            return new List<LevelUpCardView>(cards);

        return cards
            .Select((card, index) => (card, index))
            .OrderBy(_ => UnityEngine.Random.value)
            .Take(count)
            .OrderBy(x => x.index)
            .Select(x => x.card)
            .ToList();
    }

    /// <summary>n개의 카드를 가운데 정렬한 슬롯 위치 배열 생성</summary>
    private Vector2[] MakeSlots(int n, float spacing)
    {
        var slots = new Vector2[n];
        for (int i = 0; i < n; i++)
            slots[i] = new Vector2((i - (n - 1) * 0.5f) * spacing, rowY);
        return slots;
    }

    /// <summary>RectTransform을 ease-out으로 이동 (unscaled time)</summary>
    private static async UniTask MoveAsync(RectTransform rect, Vector2 to, float duration, CancellationToken ct)
    {
        Vector2 from = rect.anchoredPosition;
        for (float t = 0f; t < duration; t += Time.unscaledDeltaTime)
        {
            float k = 1f - Mathf.Pow(1f - t / duration, 3f);
            rect.anchoredPosition = Vector2.LerpUnclamped(from, to, k);
            await UniTask.Yield(ct);
        }
        rect.anchoredPosition = to;
    }

    /// <summary>카드 클릭 시 아이템을 인벤토리에 추가하고 선택 완료를 알린다</summary>
    private void OnCardClicked(LevelUpCardView card)
    {
        if (_chosen || card.Item == null)
            return;

        _chosen = true;
        foreach (var c in _cards)
            c.SetInteractable(false);

        inventory.AddItem(card.Item);
        ItemChosen?.Invoke();
    }
}

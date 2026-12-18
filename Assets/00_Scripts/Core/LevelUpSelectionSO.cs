using System.Collections.Generic;
using System.Linq;
using UnityEngine;

[CreateAssetMenu(fileName = "LevelUpSelection", menuName = "Scriptable Objects/LevelUpSelection")]
public class LevelUpSelectionSO : ScriptableObject
{
    [SerializeField] List<ItemBase> commonItemPool = new();
    [SerializeField] List<ItemBase> rareItemPool = new();
    [SerializeField] List<ItemBase> ExcludeItemPool = new();

    [SerializeField] float CommonRatio;
    [SerializeField] float RareRatio;
    float TotalRatio => CommonRatio + RareRatio;

    private void OnEnable()
    {
        commonItemPool = new HashSet<ItemBase>(commonItemPool).ToList();
        rareItemPool = new HashSet<ItemBase>(rareItemPool).ToList();
    }

    /// <summary>
    /// 뽑을 수 있는 아이템을 반환합니다
    /// </summary>
    /// <param name="exPool">제외할 아이템</param>
    /// <returns></returns>
    public ItemBase PickItem(List<ItemBase> exPool = null)
    {
        float p = Random.Range(0, TotalRatio);
        ItemBase result = null;
        exPool = exPool == null ? new List<ItemBase>(ExcludeItemPool) : exPool.Concat(ExcludeItemPool).ToList();

        if (p <= CommonRatio)
            result = PickItem(commonItemPool, exPool);
        else
        {
            result = PickItem(rareItemPool, exPool);
            if (result == null)
                result = PickItem(commonItemPool, exPool);
        }

        return result;
    }

    /// <summary>
    /// 받은 리스트에서 뽑을 수 있는 아이템을 반환합니다
    /// </summary>
    /// <param name="pool">뽑을 아이템</param>
    /// <param name="exPool">제외할 아이템</param>
    /// <returns></returns>
    public ItemBase PickItem(List<ItemBase> pool, List<ItemBase> exPool = null)
    {
        exPool ??= new();
        pool = pool.Except(exPool).ToList();

        if (pool.Count > 0)
            return pool[Random.Range(0, pool.Count)];
        else
            return null;
    }

    /// <summary>
    /// 중복 없이 최대 count개의 아이템을 뽑습니다. 뽑을 수 있는 아이템이 부족하면 가능한 만큼만 반환합니다
    /// </summary>
    /// <param name="count">뽑을 개수</param>
    /// <param name="exPool">제외할 아이템</param>
    /// <param name="excludeIds">제외할 아이템 id (이미 보유한 단일 보유 아이템 등)</param>
    /// <returns>뽑힌 아이템 목록 (0개일 수 있음)</returns>
    public List<ItemBase> PickItems(int count, List<ItemBase> exPool = null, ICollection<string> excludeIds = null)
    {
        var excluded = exPool != null ? new List<ItemBase>(exPool) : new List<ItemBase>();
        if (excludeIds != null)
            excluded.AddRange(commonItemPool.Concat(rareItemPool).Where(i => i != null && excludeIds.Contains(i.Id)));

        var result = new List<ItemBase>();
        for (int i = 0; i < count; i++)
        {
            ItemBase picked = PickItem(new List<ItemBase>(excluded));
            if (picked == null)
                break;

            result.Add(picked);
            excluded.Add(picked);
        }
        return result;
    }

    public ItemBase PickRareItem(List<ItemBase> exPool = null)
    {
        return PickItem(rareItemPool, exPool);
    }
    public ItemBase PickCommonItem(List<ItemBase> exPool = null)
    {
        return PickItem(commonItemPool, exPool);
    }
}

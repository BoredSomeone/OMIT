using UnityEngine;
using UnityEngine.Pool;
public class PlayerBullet : MonoBehaviour
{
    private const int SweepBufferSize = 16;

    private IObjectPool<PlayerBullet> pool;
    private float speed;
    private UpgradeDataSO upgradeDataSO;
    private bool isReleased;
    private Collider2D bulletCollider;
    private ContactFilter2D sweepFilter;
    private readonly RaycastHit2D[] sweepHits = new RaycastHit2D[SweepBufferSize];
    [SerializeField] private float duration = 30;
    [SerializeField] private float remainTime;

    private void Awake()
    {
        if (!TryGetComponent(out bulletCollider))
            Debug.LogError($"{name}: 총알 프리팹에 Collider2D가 필요합니다.");

        sweepFilter = ContactFilter2D.noFilter;
        sweepFilter.useTriggers = true;
    }

    public void Shoot(Vector2 target, float bulletSpeed, UpgradeDataSO upgradeData, IObjectPool<PlayerBullet> pool)
    {
        this.pool = pool;
        this.upgradeDataSO = upgradeData;
        isReleased = false;

        Vector2 dir = target - (Vector2)transform.position;
        transform.rotation = Quaternion.FromToRotation(Vector3.up, dir);
        speed = bulletSpeed;
        remainTime = duration;

        // 풀에서 꺼낸 직후 콜라이더가 이전 위치에 남아 있지 않도록 동기화
        Physics2D.SyncTransforms();
    }

    void Release()
    {
        if (isReleased)
            return;

        isReleased = true;
        pool.Release(this);
    }

    private void FixedUpdate()
    {
        if (isReleased)
            return;

        if (!SweepMove())
            return;

        remainTime -= Time.fixedDeltaTime;

        if (remainTime <= 0)
            Release();
    }

    /// <summary>
    /// 이번 프레임 이동 경로를 콜라이더 모양으로 쓸어(Cast) 가장 가까운 Wall/IHitable에 명중 처리하고,
    /// 명중하지 않았다면 끝까지 이동한다. 속도가 빨라도 적을 건너뛰지 않게 하기 위함.
    /// </summary>
    /// <returns>총알이 아직 살아있으면 true, 명중으로 해제되었으면 false</returns>
    private bool SweepMove()
    {
        float distance = speed * Time.fixedDeltaTime;
        if (distance <= 0f)
            return true;

        Vector2 dir = transform.up;

        if (bulletCollider != null)
        {
            int count = bulletCollider.Cast(dir, sweepFilter, sweepHits, distance);

            int best = -1;
            float bestDist = float.MaxValue;
            for (int i = 0; i < count; ++i)
            {
                var hitCol = sweepHits[i].collider;
                if (hitCol == null || !IsHitTarget(hitCol, out _))
                    continue;

                if (sweepHits[i].distance < bestDist)
                {
                    bestDist = sweepHits[i].distance;
                    best = i;
                }
            }

            if (best >= 0)
            {
                transform.position += (Vector3)(dir * bestDist);
                HandleHit(sweepHits[best].collider);
                return !isReleased;
            }
        }

        transform.position += (Vector3)(dir * distance);
        return true;
    }

    /// <summary>충돌 대상이 Wall이거나 IHitable인지 판별한다.</summary>
    private static bool IsHitTarget(Collider2D col, out IHitable hitable)
    {
        hitable = null;
        return col.transform.CompareTag("Wall") || col.transform.TryGetComponent(out hitable);
    }

    /// <summary>충돌 대상에 따라 피해를 주거나 벽에 막히고, 총알을 풀로 반환한다.</summary>
    private void HandleHit(Collider2D collision)
    {
        if (isReleased)
            return;

        if (collision.transform.CompareTag("Wall"))
        {
            Release();
        }
        else if (collision.transform.TryGetComponent<IHitable>(out var hitable))
        {
            hitable.Hit(Mathf.CeilToInt(upgradeDataSO.GetCached(UpgradeDataSO.StatType.AttackDamage)));
            Release();
        }
    }

    private void OnTriggerEnter2D(Collider2D collision)
    {
        if (collision == null)
            return;

        HandleHit(collision);
    }
}

using Cysharp.Threading.Tasks;
using System;
using System.Collections;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;
public class EnemyBase : MonoBehaviour, IHitable, IEnemyStats
{
    [SerializeField] private Collider2D _myCol;
    [SerializeField] private Slider hpBar;
    [SerializeField] private float hpScale = 1;
    [SerializeField] private int _maxHP = 1;
    [SerializeField] private int _nowHP = 0;
    [SerializeField] protected EnemyExpTableSO enemyExpTable;
    [SerializeField] protected Transform player;

    [SerializeField] private float moveSpeedBase = 1;
    [SerializeField] private float moveSpeedRatio = 1;

    [SerializeField] Vector2 TargetOffset;
    [SerializeField] protected int exp;

    protected LevelManagerSO levelManager;
    private EnemySpawner _spawner;
    private CancellationTokenSource _spawnCts;
    private bool _isReplica;
    private bool _physicsDisabledForReplica;
    private bool _isDead;

    /// <summary>스폰할 때마다 새로 발급되는 동기화용 번호. 비활성 상태면 0</summary>
    public int NetId { get; private set; }

    /// <summary>피해를 입었을 때 (적, 피해량)</summary>
    public event Action<EnemyBase, int> Damaged;
    /// <summary>비활성화되어 사라지기 직전. 위치와 NetId가 아직 유효하다</summary>
    public event Action<EnemyBase> Despawned;

    public float getMoveSpeed => moveSpeedBase * moveSpeedRatio;

    public int maxHP => _maxHP;
    public int nowHP => _nowHP;

    public Collider2D getCollider => _myCol;
    public Vector2 GetTargetPoint => (Vector2)transform.position + TargetOffset;

    protected CancellationToken spawnToken => _spawnCts.Token;

    private Vector3 farPosition = Vector3.one * 50000;

    protected virtual void InitExp()
    {
        exp = enemyExpTable.GetEXP(typeof(EnemyBase));
    }

    public void MoveSpeedRatioChange(float speedRatio)
    {
        moveSpeedRatio += speedRatio;
        if (moveSpeedRatio <= 0.1f)
            moveSpeedRatio = 0.1f;
    }

    /// <summary>
    /// 풀에서 꺼내져 스폰될 때 스포너가 호출합니다. 위치 세팅과 스탯/상태 초기화, 스폰 시점 취소 토큰 갱신을 모두 담당합니다.
    /// </summary>
    public virtual void InitEnemy(EnemySpawner spawner, Transform player, Vector2 position, LevelManagerSO levelManager)
    {
        transform.position = position;

        _spawner = spawner;
        this.player = player;
        this.levelManager = levelManager;

        _isDead = false;
        _isReplica = false;
        SetPhysicsForReplica(false);
        RenewSpawnToken();

        _maxHP = Mathf.FloorToInt(levelManager.baseHP * hpScale);
        _nowHP = _maxHP;
        InitExp();

        CacheCollider();

        if (_myCol == null || _myCol.attachedRigidbody == null)
            Debug.LogError($"{name}: Collider2D 또는 Rigidbody2D가 없습니다.");

        RefreshHPBar();
        OnStart();
    }

    /// <summary>
    /// 동기화용 번호를 지정합니다. 스포너가 스폰할 때마다 호출합니다.
    /// </summary>
    public void SetNetId(int netId) => NetId = netId;

    /// <summary>
    /// Master가 보여주기만 하는 복제본으로 초기화합니다. 받은 위치와 HP만 설정하고,
    /// AI(OnStart)는 시작하지 않으며 물리를 끕니다.
    /// </summary>
    public void InitReplica(EnemySpawner spawner, int netId, Vector2 position, float rotation, int hp, int maxHp)
    {
        _isReplica = true;
        _spawner = spawner;
        NetId = netId;

        RenewSpawnToken();
        CacheCollider();
        SetPhysicsForReplica(true);

        transform.SetPositionAndRotation(position, Quaternion.Euler(0f, 0f, rotation));
        ApplyReplicaHP(hp, maxHp);
    }

    /// <summary>
    /// 받은 HP를 그대로 덮어씁니다. 복제본에서만 사용합니다.
    /// </summary>
    public void ApplyReplicaHP(int hp, int maxHp)
    {
        _maxHP = maxHp;
        _nowHP = hp;
        RefreshHPBar();
    }

    /// <summary>
    /// 스폰 시점의 취소 토큰을 새로 만듭니다.
    /// </summary>
    private void RenewSpawnToken()
    {
        _spawnCts?.Cancel();
        _spawnCts?.Dispose();
        _spawnCts = new CancellationTokenSource();
    }

    /// <summary>
    /// Collider가 지정되어 있지 않으면 같은 오브젝트에서 찾습니다.
    /// </summary>
    private void CacheCollider()
    {
        if (_myCol == null)
            _myCol = GetComponent<Collider2D>();
    }

    /// <summary>
    /// 복제본은 받은 위치로만 움직이도록 물리를 끄고, 풀에서 다시 일반 적으로 쓰일 때는 되돌립니다.
    /// </summary>
    private void SetPhysicsForReplica(bool replica)
    {
        CacheCollider();
        if (_myCol == null || _myCol.attachedRigidbody == null) return;

        Rigidbody2D body = _myCol.attachedRigidbody;
        if (replica && body.simulated)
        {
            body.simulated = false;
            _physicsDisabledForReplica = true;
        }
        else if (!replica && _physicsDisabledForReplica)
        {
            body.simulated = true;
            _physicsDisabledForReplica = false;
        }
    }

    /// <summary>
    /// HP 바를 현재 HP에 맞춥니다.
    /// </summary>
    private void RefreshHPBar()
    {
        if (!hpBar) return;

        hpBar.minValue = 0;
        hpBar.maxValue = _maxHP;
        hpBar.value = _nowHP;
    }

    protected virtual void OnStart()
    {

    }

    protected virtual void OnDisable()
    {
        // 위치를 옮기기 전에 보고해야 마지막 위치가 유지된다
        if (NetId != 0)
        {
            Despawned?.Invoke(this);
            NetId = 0;
        }
        transform.position = farPosition;
        _spawnCts?.Cancel();
    }

    public void Hit(int damage)
    {
        if(_isDead) return;

        if (_isReplica)
            return;

        _nowHP -= damage;
        if (hpBar)
            hpBar.value = _nowHP;
        Damaged?.Invoke(this, damage);
        if (_nowHP <= 0)
            Dead();
    }

    private void Dead()
    {
        _isDead = true;

        if (_spawner != null)
            _spawner.ReleaseObject(GetType(), gameObject);
        else
            Destroy(gameObject);

        levelManager.AddEXP(exp);
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.green;
        Gizmos.DrawSphere(GetTargetPoint, 0.1f);
    }
#endif
}
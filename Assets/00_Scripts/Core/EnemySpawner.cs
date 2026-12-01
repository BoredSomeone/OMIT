using Cysharp.Threading.Tasks;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityEngine.Pool;

public class EnemySpawner : MonoBehaviour
{
    struct SpawnRect
    {
        public float left, right, top, bot;
        public float width => right - left;
        public float height => top - bot;
        public float Scale => Mathf.Max(0, width) * Mathf.Max(0, height);
    }

    private Dictionary<System.Type, IObjectPool<GameObject>> _poolDict = new();
    private Dictionary<System.Type, GameObject> _poolPrefab = new();
    private Dictionary<System.Type, GameObject> _enemyPrefabsByType = new();
    private string _currentBossKey;
    private int _lastNetId;

    [SerializeField] private LevelManagerSO levelManager;
    [SerializeField] private Vector2 mapSize;
    [SerializeField] private Vector2 aroundPlayer;
    [SerializeField] private Transform player;
    [SerializeField] private GameObjectSyncManager syncManager;

    private List<SpawnRect> rects = new();

    private Vector3 farPosition = Vector3.one * 50000;

    /// <summary>적 프리팹 로드가 끝나 스폰할 수 있는 상태인지</summary>
    public bool IsReady => _enemyPrefabsByType.Count > 0;

    /// <summary>Master(구경)면 스스로 스폰하지 않고 받은 상태대로만 만든다</summary>
    private bool IsReplicaMode => syncManager != null && syncManager.IsReplicaMode;

    private async void Start()
    {
        await AddressableManager.Instance.RegisterAsset(AddressableLabels.NormalEnemy);
        RebuildEnemyPrefabCache();

        var cancelToken = this.GetCancellationTokenOnDestroy();
        Spawner(cancelToken).Forget();

        levelManager.spawnBossEvent.AddListener(SpawnBoss);
        levelManager.spawnInfoUpdateEvent.AddListener(RegisterEnemy);

        RegisterEnemy();
    }
    private void OnDestroy()
    {
        levelManager.spawnBossEvent.RemoveListener(SpawnBoss);
        levelManager.spawnInfoUpdateEvent.RemoveListener(RegisterEnemy);
    }

    /// <summary>AddressableManager에 로드된 프리팹들을 EnemyBase 타입 기준으로 캐싱합니다.</summary>
    private void RebuildEnemyPrefabCache()
    {
        _enemyPrefabsByType.Clear();
        foreach (var prefab in AddressableManager.Instance.Prefabs.Values)
        {
            EnemyBase enemyBase = prefab.GetComponent<EnemyBase>();
            if (enemyBase != null)
                _enemyPrefabsByType[enemyBase.GetType()] = prefab;
        }
    }

    private async UniTaskVoid Spawner(CancellationToken token)
    {
        while (true)
        {
            try
            {
                await UniTask.Delay(Mathf.FloorToInt(levelManager.enemySpawnDelay * 1000), cancellationToken: token);
                for (int i = 0; !IsReplicaMode && i < levelManager.numEnemySpawn; ++i)
                {
                    Spawn(levelManager.spawnInfo.SpawnTarget, SpawnablePoint());
                }
            }
            catch (System.Exception e) when (e is not System.OperationCanceledException)
            {
                if (levelManager.spawnInfo.SpawnTarget is null)
                    Debug.LogError($"{levelManager.level}에 유효한 EnemyWeights가 없습니다.");
                Debug.LogError(e.ToString());
            }
            await UniTask.WaitForEndOfFrame(cancellationToken: token);
        }
    }

    /// <summary>현재 레벨의 EnemyWeights에 맞춰 풀 등록용 프리팹 목록을 다시 구성합니다.</summary>
    public void RegisterEnemy()
    {
        ResetPool();
        foreach (var ew in levelManager.spawnInfo.EnemyWeights)
        {
            System.Type type = ew.targetType;
            if (type == null) continue;

            if (_enemyPrefabsByType.TryGetValue(type, out var prefab))
                RegisterPrefab(type, prefab);
            else
                Debug.LogError($"{type.Name}: AddressableManager에서 로드된 프리팹을 찾을 수 없습니다.");
        }
    }

    /// <summary>
    /// 풀링 대상 타입에 사용할 프리팹을 등록합니다.
    /// </summary>
    public void RegisterPrefab(System.Type type, GameObject prefab)
    {
        _poolPrefab[type] = prefab;
    }

    public void ResetPool()
    {
        _poolPrefab = new();
    }

    /// <summary>
    /// type에 해당하는 오브젝트를 풀에서 꺼냅니다.
    /// </summary>
    public GameObject GetFromPool(System.Type type)
    {
        return GetOrCreatePool(type).Get();
    }

    /// <summary>
    /// type에 해당하는 적을 풀에서 꺼내 position 위치에 스폰합니다.
    /// </summary>
    public GameObject Spawn(System.Type type, Vector2 position)
    {
        GameObject obj = GetFromPool(type);

        if (obj.TryGetComponent<EnemyBase>(out var enemy))
        {
            enemy.SetNetId(++_lastNetId);
            enemy.InitEnemy(this, player, position, levelManager);
            if (syncManager != null)
                syncManager.Register(enemy);
        }

        return obj;
    }

    /// <summary>
    /// 종류 ID(클래스 이름)에 해당하는 적을 풀에서 꺼내 복제본으로 초기화합니다.
    /// 현재 레벨의 등록 목록과 상관없이 로드된 전체 프리팹에서 찾으며, 찾지 못하면 null을 반환합니다.
    /// </summary>
    public EnemyBase SpawnReplica(string typeId, int netId, Vector2 position, float rotation, int hp, int maxHp)
    {
        foreach (var pair in _enemyPrefabsByType)
        {
            if (pair.Key.Name != typeId) continue;

            // RegisterEnemy가 목록을 비울 수 있으므로 꺼내기 직전에 등록한다
            RegisterPrefab(pair.Key, pair.Value);
            GameObject obj = GetFromPool(pair.Key);
            EnemyBase enemy = obj.GetComponent<EnemyBase>();
            enemy.InitReplica(this, netId, position, rotation, hp, maxHp);
            return enemy;
        }

        Debug.LogWarning($"{typeId}: 복제할 적 프리팹을 찾을 수 없습니다.");
        return null;
    }

    /// <summary>
    /// 활성화된 적을 풀에 반환합니다. 이미 비활성화된 적은 무시합니다.
    /// </summary>
    public void Release(EnemyBase enemy)
    {
        if (enemy == null || !enemy.gameObject.activeSelf) return;

        ReleaseObject(enemy.GetType(), enemy.gameObject);
    }

    public void ReleaseObject(System.Type type, GameObject obj)
    {
        GetOrCreatePool(type).Release(obj);
    }

    private IObjectPool<GameObject> GetOrCreatePool(System.Type type)
    {
        if (!_poolDict.TryGetValue(type, out var pool))
        {
            pool = InitPool(type);
            _poolDict.Add(type, pool);
        }
        return pool;
    }

    /// <summary>
    /// type에 해당하는 오브젝트 풀을 생성합니다.
    /// </summary>
    ObjectPool<GameObject> InitPool(System.Type type)
    {
        return new ObjectPool<GameObject>(
                createFunc: () => Instantiate(_poolPrefab[type], farPosition, Quaternion.identity),
                actionOnGet: obj => obj.SetActive(true),
                actionOnRelease: obj => obj.SetActive(false),
                actionOnDestroy: obj => Destroy(obj),
                defaultCapacity: 20,
                maxSize: 300
                );
    }

    /// <summary>
    /// 플레이어 주변에서 떨어져서 적을 스폰합니다
    /// </summary>
    /// <returns></returns>
    public Vector2 SpawnablePoint()
    {
        Vector2 center = player.position;
        SpawnRect mapRect = new SpawnRect
        {
            left = -mapSize.x / 2,
            right = mapSize.x / 2,
            top = mapSize.y / 2,
            bot = -mapSize.y / 2
        };

        SpawnRect playerRect = new SpawnRect
        {
            left = center.x - aroundPlayer.x / 2,
            right = center.x + aroundPlayer.x / 2,
            top = center.y + aroundPlayer.y / 2,
            bot = center.y - aroundPlayer.y / 2
        };
        rects.Clear();
        rects.Add(new SpawnRect
        {
            left = mapRect.left,
            right = mapRect.right,
            top = mapRect.top,
            bot = Mathf.Min(playerRect.top, mapRect.top)
        }); //플레이어 기준 위

        rects.Add(new SpawnRect
        {
            left = mapRect.left,
            right = Mathf.Max(playerRect.left, mapRect.left),
            top = Mathf.Min(playerRect.top, mapRect.top),
            bot = Mathf.Max(playerRect.bot, mapRect.bot)
        }); //플레이어 기준 왼쪽

        rects.Add(new SpawnRect
        {
            left = Mathf.Min(playerRect.right, mapRect.right),
            right = mapRect.right,
            top = Mathf.Min(playerRect.top, mapRect.top),
            bot = Mathf.Max(playerRect.bot, mapRect.bot)
        }); //플레이어 기준 오른쪽

        rects.Add(new SpawnRect
        {
            left = mapRect.left,
            right = mapRect.right,
            top = Mathf.Max(playerRect.bot, mapRect.bot),
            bot = mapRect.bot
        }); //플레이어 기준 아래

        SpawnRect chosen = default;
        bool found = false;
        float runningTotal = 0;
        for(int i = 0; i < rects.Count; ++i)
        {
            runningTotal += rects[i].Scale;
            if (Random.Range(0f, runningTotal) < rects[i].Scale)
            {
                chosen = rects[i];
                found = true;
            }
        }
        if (!found)
            return new Vector2(Random.Range(mapRect.left, mapRect.right), Random.Range(mapRect.bot, mapRect.top));

        return new Vector2(Random.Range(chosen.left, chosen.right), Random.Range(chosen.bot, chosen.top));
    }

    /// <summary>보스 키에 해당하는 프리팹을 로드해 스폰하고, 이전 보스 에셋은 해제합니다.</summary>
    public async void SpawnBoss(string bossKey)
    {
        // 보스는 아직 동기화 대상이 아니며, Master에서는 스스로 스폰하지 않는다
        if (IsReplicaMode)
            return;

        if (string.IsNullOrEmpty(bossKey))
        {
            Debug.Log($"{levelManager.level}에 Boss Object가 없어요");
            return;
        }

        if (!string.IsNullOrEmpty(_currentBossKey) && _currentBossKey != bossKey)
            AddressableManager.Instance.ReleaseKey(_currentBossKey);

        await AddressableManager.Instance.RegisterAssetByKey(bossKey);
        _currentBossKey = bossKey;

        GameObject bossObject = AddressableManager.Instance.GetPrefab(bossKey);
        if (bossObject == null)
        {
            Debug.LogError($"{bossKey}: 보스 프리팹을 로드하지 못했습니다.");
            return;
        }

        Vector2 pos = SpawnablePoint();
        Instantiate(bossObject, pos, Quaternion.identity);
        Debug.Log("Boss is coming!!!");
    }
}

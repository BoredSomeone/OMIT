using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// 적 상태를 동기화합니다. Player는 상태를 모아 전송하고, Master는 받은 상태로 복제본을 만들고 갱신합니다.
/// 전송 형식(본문은 리틀엔디안, BinaryWriter 형식)은 net_probe_gui.py와 맞춰야 합니다.
///   종류 목록  = [byte 개수][string ID]*
///   객체 레코드 = [int netId][byte 종류 번호][float x][float y][float rotZ][int hp][int maxHp]
///   ObjectFull   = 종류 목록, [ushort 개수][객체 레코드]*
///   ObjectEvents = 종류 목록, [ushort 개수]([byte 이벤트 종류][이벤트 내용])*
///                  생성: 객체 레코드 / 피해: [int netId][int damage][int hp] / 삭제: [int netId]
///   ObjectMove   = [ushort 개수]([int netId][float x][float y][float rotZ])*
/// </summary>
public class GameObjectSyncManager : MonoBehaviour
{
    private enum EventType : byte
    {
        Spawn = 1,
        Damage = 2,
        Despawn = 3,
    }

    private struct ObjectRecord
    {
        public int netId;
        public string typeId;
        public Vector2 position;
        public float rotation;
        public int hp;
        public int maxHp;
    }

    private struct SyncEvent
    {
        public EventType type;
        public ObjectRecord record;
        public int damage;
    }

    private class Replica
    {
        public EnemyBase enemy;
        public string typeId;
        public Vector2 targetPosition;
        public float targetRotation;
    }

    [SerializeField] private NetworkManagerSO netManager;
    [SerializeField] private EnemySpawner spawner;

    [Tooltip("이벤트와 이동을 보내는 초당 횟수")]
    [SerializeField, Range(1f, 30f)] private float sendRate = 10f;
    [Tooltip("전체 상태를 보내는 간격(초)")]
    [SerializeField, Min(0.1f)] private float fullInterval = 1f;
    [Tooltip("복제본이 받은 위치를 따라가는 속도. 클수록 빨리 붙습니다")]
    [SerializeField, Min(1f)] private float interpolationSharpness = 15f;
    [Tooltip("받은 위치와 이 거리 이상 떨어지면 보간하지 않고 바로 옮깁니다")]
    [SerializeField, Min(0f)] private float snapDistance = 5f;

    // Player: 이 클라이언트가 스폰한 적
    private readonly Dictionary<int, EnemyBase> localEnemies = new();
    // Master: 받은 상태로 만든 복제본
    private readonly Dictionary<int, Replica> replicas = new();

    private readonly List<SyncEvent> pendingEvents = new();
    private readonly List<string> typeTable = new();
    private readonly List<int> removeBuffer = new();
    private readonly HashSet<int> seenBuffer = new();

    private float tickTimer;
    private float fullTimer;
    private bool wasSending;

    /// <summary>true면 이 클라이언트는 Master이며, 스스로 적을 만들지 않고 받은 상태만 보여준다</summary>
    public bool IsReplicaMode
    {
        get
        {
            RoomSettingManagerSO room = netManager != null ? netManager.RoomSetting : null;
            return room != null && !room.SinglePlay && room.Role == RoomSettingManagerSO.ClientRole.Master;
        }
    }

    private bool IsConnected => netManager != null && netManager.status == NetworkManagerSO.NetStatus.Connected;

    private bool IsSending => IsConnected && !IsReplicaMode
        && netManager.RoomSetting != null && !netManager.RoomSetting.SinglePlay;

    /// <summary>
    /// 객체 동기화 스냅샷 수신을 구독합니다.
    /// </summary>
    private void OnEnable()
    {
        netManager.SubscribeSnapshot(NetSnapshotKey.ObjectFull, OnFullReceived);
        netManager.SubscribeSnapshot(NetSnapshotKey.ObjectEvents, OnEventsReceived);
        netManager.SubscribeSnapshot(NetSnapshotKey.ObjectMove, OnMoveReceived);
    }

    /// <summary>
    /// 객체 동기화 스냅샷 구독을 해제합니다.
    /// </summary>
    private void OnDisable()
    {
        netManager.UnsubscribeSnapshot(NetSnapshotKey.ObjectFull, OnFullReceived);
        netManager.UnsubscribeSnapshot(NetSnapshotKey.ObjectEvents, OnEventsReceived);
        netManager.UnsubscribeSnapshot(NetSnapshotKey.ObjectMove, OnMoveReceived);
    }

    /// <summary>
    /// 등록해 둔 적의 보고 이벤트 구독을 해제합니다.
    /// </summary>
    private void OnDestroy()
    {
        foreach (EnemyBase enemy in localEnemies.Values)
        {
            if (enemy == null) continue;
            enemy.Damaged -= OnEnemyDamaged;
            enemy.Despawned -= OnEnemyDespawned;
        }
        localEnemies.Clear();
    }

    /// <summary>
    /// Master면 복제본을 보간하고, Player면 주기에 맞춰 이벤트, 전체 상태, 이동 정보를 전송합니다.
    /// </summary>
    private void Update()
    {
        if (IsReplicaMode)
        {
            wasSending = false;
            pendingEvents.Clear();

            if (IsConnected) InterpolateReplicas();
            else ClearReplicas();
            return;
        }

        if (!IsSending)
        {
            wasSending = false;
            pendingEvents.Clear();
            return;
        }

        // 연결 직후에는 전체 상태를 바로 보낸다. 이전에 쌓인 이벤트는 전체 상태에 포함되므로 버린다.
        if (!wasSending)
        {
            wasSending = true;
            pendingEvents.Clear();
            tickTimer = 0f;
            fullTimer = 0f;
            SendFull();
            return;
        }

        // 일시정지(timeScale 0) 중에도 동기화가 유지되도록 unscaled 시간을 사용한다
        tickTimer += Time.unscaledDeltaTime;
        fullTimer += Time.unscaledDeltaTime;

        float tickInterval = 1f / sendRate;
        if (tickTimer < tickInterval)
            return;
        tickTimer %= tickInterval;

        SendEvents();

        if (fullTimer >= fullInterval)
        {
            fullTimer = 0f;
            SendFull();
        }

        SendMove();
    }

    #region Player

    /// <summary>
    /// 스포너가 적을 스폰하고 초기화한 직후 호출합니다. 적의 피해/삭제 보고를 구독하고 생성 이벤트를 기록합니다.
    /// </summary>
    public void Register(EnemyBase enemy)
    {
        localEnemies[enemy.NetId] = enemy;
        enemy.Damaged += OnEnemyDamaged;
        enemy.Despawned += OnEnemyDespawned;

        if (IsSending)
            pendingEvents.Add(new SyncEvent { type = EventType.Spawn, record = ToRecord(enemy) });
    }

    /// <summary>
    /// 적이 피해를 입었다는 보고를 이벤트로 기록합니다.
    /// </summary>
    private void OnEnemyDamaged(EnemyBase enemy, int damage)
    {
        if (!IsSending) return;

        pendingEvents.Add(new SyncEvent { type = EventType.Damage, record = ToRecord(enemy), damage = damage });
    }

    /// <summary>
    /// 적이 비활성화된다는 보고를 받아 목록에서 빼고 삭제 이벤트를 기록합니다.
    /// </summary>
    private void OnEnemyDespawned(EnemyBase enemy)
    {
        enemy.Damaged -= OnEnemyDamaged;
        enemy.Despawned -= OnEnemyDespawned;
        localEnemies.Remove(enemy.NetId);

        if (IsSending)
            pendingEvents.Add(new SyncEvent { type = EventType.Despawn, record = new ObjectRecord { netId = enemy.NetId } });
    }

    /// <summary>
    /// 적의 현재 상태를 전송용 레코드로 복사합니다. 적이 풀로 돌아간 뒤에도 값이 바뀌지 않도록 호출 시점의 값을 담습니다.
    /// </summary>
    private static ObjectRecord ToRecord(EnemyBase enemy)
    {
        Transform target = enemy.transform;
        return new ObjectRecord
        {
            netId = enemy.NetId,
            typeId = enemy.GetType().Name,
            position = target.position,
            rotation = target.eulerAngles.z,
            hp = enemy.nowHP,
            maxHp = enemy.maxHP,
        };
    }

    /// <summary>
    /// 이번 틱까지 쌓인 생성/피해/삭제 이벤트를 발생 순서대로 한 프레임에 담아 Reliable로 보냅니다.
    /// </summary>
    private void SendEvents()
    {
        if (pendingEvents.Count == 0) return;

        typeTable.Clear();
        foreach (SyncEvent e in pendingEvents)
            if (e.type == EventType.Spawn) AddType(e.record.typeId);

        int count = Mathf.Min(pendingEvents.Count, ushort.MaxValue);

        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream, Encoding.UTF8);
        WriteTypeTable(writer);
        writer.Write((ushort)count);

        for (int i = 0; i < count; ++i)
        {
            SyncEvent e = pendingEvents[i];
            writer.Write((byte)e.type);
            switch (e.type)
            {
                case EventType.Spawn:
                    WriteRecord(writer, e.record);
                    break;
                case EventType.Damage:
                    writer.Write(e.record.netId);
                    writer.Write(e.damage);
                    writer.Write(e.record.hp);
                    break;
                case EventType.Despawn:
                    writer.Write(e.record.netId);
                    break;
            }
        }

        pendingEvents.RemoveRange(0, count);
        netManager.SendSnapshot(NetSnapshotKey.ObjectEvents, stream.ToArray(), NetChannel.Reliable);
    }

    /// <summary>
    /// 활성화된 모든 적의 전체 상태를 Reliable로 보냅니다.
    /// </summary>
    private void SendFull()
    {
        typeTable.Clear();
        foreach (EnemyBase enemy in localEnemies.Values)
            AddType(enemy.GetType().Name);

        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream, Encoding.UTF8);
        WriteTypeTable(writer);
        writer.Write((ushort)localEnemies.Count);

        foreach (EnemyBase enemy in localEnemies.Values)
            WriteRecord(writer, ToRecord(enemy));

        netManager.SendSnapshot(NetSnapshotKey.ObjectFull, stream.ToArray(), NetChannel.Reliable);
    }

    /// <summary>
    /// 활성화된 모든 적의 위치와 회전을 Latest로 보냅니다. 밀린 이전 이동 정보는 버려집니다.
    /// Latest 대기 칸은 키와 관계없이 하나이므로, 다른 스냅샷은 Latest로 보내지 않아야 합니다.
    /// </summary>
    private void SendMove()
    {
        if (localEnemies.Count == 0) return;

        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream, Encoding.UTF8);
        writer.Write((ushort)localEnemies.Count);

        foreach (var pair in localEnemies)
        {
            Transform target = pair.Value.transform;
            Vector3 position = target.position;
            writer.Write(pair.Key);
            writer.Write(position.x);
            writer.Write(position.y);
            writer.Write(target.eulerAngles.z);
        }

        netManager.SendSnapshot(NetSnapshotKey.ObjectMove, stream.ToArray(), NetChannel.Latest);
    }

    /// <summary>
    /// 이번에 보낼 종류 목록에 ID를 중복 없이 추가합니다.
    /// </summary>
    private void AddType(string typeId)
    {
        if (!typeTable.Contains(typeId))
            typeTable.Add(typeId);
    }

    /// <summary>
    /// 종류 목록을 기록합니다.
    /// </summary>
    private void WriteTypeTable(BinaryWriter writer)
    {
        writer.Write((byte)typeTable.Count);
        foreach (string typeId in typeTable)
            writer.Write(typeId);
    }

    /// <summary>
    /// 객체 레코드 하나를 기록합니다. 종류는 현재 종류 목록의 번호로 기록합니다.
    /// </summary>
    private void WriteRecord(BinaryWriter writer, in ObjectRecord record)
    {
        writer.Write(record.netId);
        writer.Write((byte)typeTable.IndexOf(record.typeId));
        writer.Write(record.position.x);
        writer.Write(record.position.y);
        writer.Write(record.rotation);
        writer.Write(record.hp);
        writer.Write(record.maxHp);
    }

    #endregion

    #region Master

    /// <summary>
    /// 전체 상태를 적용합니다. 없는 적은 만들고, 있는 적은 덮어쓰며, 목록에 없는 적은 풀에 반환합니다.
    /// </summary>
    private void OnFullReceived(ArraySegment<byte> data)
    {
        if (!CanApply()) return;

        ReleaseLocalEnemies();

        using BinaryReader reader = CreateReader(data);
        string[] types = ReadTypeTable(reader);
        int count = reader.ReadUInt16();

        seenBuffer.Clear();
        for (int i = 0; i < count; ++i)
        {
            ObjectRecord record = ReadRecord(reader, types);
            seenBuffer.Add(record.netId);
            CreateOrOverwrite(record);
        }

        removeBuffer.Clear();
        foreach (int netId in replicas.Keys)
            if (!seenBuffer.Contains(netId)) removeBuffer.Add(netId);

        foreach (int netId in removeBuffer)
            RemoveReplica(netId);
    }

    /// <summary>
    /// 생성/피해/삭제 이벤트를 받은 순서대로 적용합니다. 모르는 netId의 피해와 삭제는 무시합니다.
    /// </summary>
    private void OnEventsReceived(ArraySegment<byte> data)
    {
        if (!CanApply()) return;

        using BinaryReader reader = CreateReader(data);
        string[] types = ReadTypeTable(reader);
        int count = reader.ReadUInt16();

        for (int i = 0; i < count; ++i)
        {
            EventType type = (EventType)reader.ReadByte();
            switch (type)
            {
                case EventType.Spawn:
                    CreateOrOverwrite(ReadRecord(reader, types));
                    break;
                case EventType.Damage:
                {
                    int netId = reader.ReadInt32();
                    reader.ReadInt32(); // damage: 피해 연출이 생기면 사용
                    int hp = reader.ReadInt32();
                    if (replicas.TryGetValue(netId, out Replica replica) && replica.enemy != null)
                        replica.enemy.ApplyReplicaHP(hp, replica.enemy.maxHP);
                    break;
                }
                case EventType.Despawn:
                    RemoveReplica(reader.ReadInt32());
                    break;
                default:
                    throw new InvalidDataException($"알 수 없는 동기화 이벤트: {type}");
            }
        }
    }

    /// <summary>
    /// 이동 정보를 보간 목표로 설정합니다. 모르는 netId는 무시하여 삭제된 적이 다시 생기지 않게 합니다.
    /// </summary>
    private void OnMoveReceived(ArraySegment<byte> data)
    {
        if (!CanApply()) return;

        using BinaryReader reader = CreateReader(data);
        int count = reader.ReadUInt16();

        for (int i = 0; i < count; ++i)
        {
            int netId = reader.ReadInt32();
            Vector2 position = new(reader.ReadSingle(), reader.ReadSingle());
            float rotation = reader.ReadSingle();

            if (!replicas.TryGetValue(netId, out Replica replica)) continue;
            replica.targetPosition = position;
            replica.targetRotation = rotation;
        }
    }

    /// <summary>
    /// 받은 상태를 적용할 수 있는지 확인합니다. Master이고 스포너가 프리팹 로드를 마쳤을 때만 적용합니다.
    /// 로드 전에 받은 상태는 버려도 다음 전체 상태에서 맞춰집니다.
    /// </summary>
    private bool CanApply() => IsReplicaMode && spawner != null && spawner.IsReady;

    /// <summary>
    /// 복제 모드가 되기 전에 이 클라이언트가 스스로 스폰한 적을 모두 풀에 반환합니다.
    /// </summary>
    private void ReleaseLocalEnemies()
    {
        if (localEnemies.Count == 0) return;

        // 반환하면 Despawned 보고로 목록이 바뀌므로 복사해서 순회한다
        List<EnemyBase> enemies = new(localEnemies.Values);
        foreach (EnemyBase enemy in enemies)
            spawner.Release(enemy);
        localEnemies.Clear();
    }

    /// <summary>
    /// 레코드에 해당하는 복제본이 없으면 만들고, 있으면 값을 덮어씁니다. 같은 netId의 종류가 다르면 다시 만듭니다.
    /// </summary>
    private void CreateOrOverwrite(in ObjectRecord record)
    {
        if (replicas.TryGetValue(record.netId, out Replica replica))
        {
            if (replica.enemy != null && replica.typeId == record.typeId)
            {
                replica.targetPosition = record.position;
                replica.targetRotation = record.rotation;
                replica.enemy.ApplyReplicaHP(record.hp, record.maxHp);
                return;
            }
            RemoveReplica(record.netId);
        }

        EnemyBase enemy = spawner.SpawnReplica(record.typeId, record.netId, record.position, record.rotation, record.hp, record.maxHp);
        if (enemy == null) return;

        replicas[record.netId] = new Replica
        {
            enemy = enemy,
            typeId = record.typeId,
            targetPosition = record.position,
            targetRotation = record.rotation,
        };
    }

    /// <summary>
    /// 복제본을 목록에서 빼고 풀에 반환합니다. 없는 netId면 무시합니다.
    /// </summary>
    private void RemoveReplica(int netId)
    {
        if (!replicas.TryGetValue(netId, out Replica replica)) return;

        replicas.Remove(netId);
        if (replica.enemy != null)
            spawner.Release(replica.enemy);
    }

    /// <summary>
    /// 모든 복제본을 풀에 반환합니다. 연결이 끊기면 화면에 멈춘 적이 남지 않도록 호출합니다.
    /// </summary>
    private void ClearReplicas()
    {
        if (replicas.Count == 0) return;

        foreach (Replica replica in replicas.Values)
            if (replica.enemy != null)
                spawner.Release(replica.enemy);
        replicas.Clear();
    }

    /// <summary>
    /// 복제본을 받은 위치와 회전으로 부드럽게 옮깁니다. 너무 멀면 바로 옮깁니다.
    /// </summary>
    private void InterpolateReplicas()
    {
        float t = 1f - Mathf.Exp(-interpolationSharpness * Time.unscaledDeltaTime);

        foreach (Replica replica in replicas.Values)
        {
            if (replica.enemy == null) continue;

            Transform target = replica.enemy.transform;
            Vector2 current = target.position;
            Vector2 next = (replica.targetPosition - current).sqrMagnitude > snapDistance * snapDistance
                ? replica.targetPosition
                : Vector2.Lerp(current, replica.targetPosition, t);

            target.position = new Vector3(next.x, next.y, target.position.z);
            target.rotation = Quaternion.Euler(0f, 0f, Mathf.LerpAngle(target.eulerAngles.z, replica.targetRotation, t));
        }
    }

    /// <summary>
    /// 수신 버퍼 구간을 읽는 BinaryReader를 만듭니다. 버퍼는 수신 콜백 안에서만 유효합니다.
    /// </summary>
    private static BinaryReader CreateReader(ArraySegment<byte> data)
        => new(new MemoryStream(data.Array, data.Offset, data.Count, false), Encoding.UTF8);

    /// <summary>
    /// 종류 목록을 읽습니다.
    /// </summary>
    private static string[] ReadTypeTable(BinaryReader reader)
    {
        string[] types = new string[reader.ReadByte()];
        for (int i = 0; i < types.Length; ++i)
            types[i] = reader.ReadString();
        return types;
    }

    /// <summary>
    /// 객체 레코드 하나를 읽고, 종류 번호를 ID로 바꿉니다.
    /// </summary>
    private static ObjectRecord ReadRecord(BinaryReader reader, string[] types)
    {
        ObjectRecord record = new();
        record.netId = reader.ReadInt32();
        record.typeId = types[reader.ReadByte()];
        record.position = new Vector2(reader.ReadSingle(), reader.ReadSingle());
        record.rotation = reader.ReadSingle();
        record.hp = reader.ReadInt32();
        record.maxHp = reader.ReadInt32();
        return record;
    }

    #endregion
}

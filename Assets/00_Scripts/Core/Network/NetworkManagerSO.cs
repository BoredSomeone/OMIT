using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

[CreateAssetMenu(fileName = "NetworkManagerSO", menuName = "Scriptable Objects/NetworkManagerSO")]
public class NetworkManagerSO : ScriptableObject
{
    public enum NetStatus
    {
        Disconnected,
        Connecting,
        Connected,
    }

    [Serializable]
    public struct NetKeyPair
    {
        public NetEventKey key;
        public string message;
    }

    [SerializeField] private RoomSettingManagerSO roomSetting;

    /// <summary>역할(Master/Player)과 싱글플레이 여부를 가진 방 설정</summary>
    public RoomSettingManagerSO RoomSetting => roomSetting;

    public string address { get; private set; }
    public NetStatus status { get; private set; } = NetStatus.Disconnected;

    public void SetAddress(string address) => this.address = address;
    public void SetStatus(NetStatus status) => this.status = status;

    private readonly Dictionary<NetEventKey, Action<string>> netEvent = new();
    private readonly Dictionary<NetSnapshotKey, Action<ArraySegment<byte>>> snapshotEvent = new();
    private Func<string, UniTask> sender;
    private Func<byte[], NetChannel, UniTask> binarySender;

    private void OnEnable()
    {
        status = NetStatus.Disconnected;
        netEvent.Clear();
        snapshotEvent.Clear();
        sender = null;
        binarySender = null;
    }

    /// <summary>
    /// 지정한 키의 수신 이벤트를 구독합니다. 같은 키에 여러 핸들러를 등록할 수 있습니다.
    /// </summary>
    public void Subscribe(NetEventKey key, Action<string> handler)
    {
        netEvent.TryGetValue(key, out Action<string> current);
        netEvent[key] = current + handler;
    }

    /// <summary>
    /// 지정한 키의 수신 이벤트 구독을 해제합니다.
    /// </summary>
    public void Unsubscribe(NetEventKey key, Action<string> handler)
    {
        if (!netEvent.TryGetValue(key, out Action<string> current)) return;

        current -= handler;
        if (current == null) netEvent.Remove(key);
        else netEvent[key] = current;
    }

    /// <summary>
    /// 지정한 키의 이진 스냅샷 수신을 구독합니다. 핸들러에 전달되는 버퍼는 콜백 안에서만 유효하므로,
    /// 보관해야 하면 복사해서 사용해야 합니다.
    /// </summary>
    public void SubscribeSnapshot(NetSnapshotKey key, Action<ArraySegment<byte>> handler)
    {
        snapshotEvent.TryGetValue(key, out Action<ArraySegment<byte>> current);
        snapshotEvent[key] = current + handler;
    }

    /// <summary>
    /// 지정한 키의 이진 스냅샷 수신 구독을 해제합니다.
    /// </summary>
    public void UnsubscribeSnapshot(NetSnapshotKey key, Action<ArraySegment<byte>> handler)
    {
        if (!snapshotEvent.TryGetValue(key, out Action<ArraySegment<byte>> current)) return;

        current -= handler;
        if (current == null) snapshotEvent.Remove(key);
        else snapshotEvent[key] = current;
    }

    /// <summary>
    /// NetworkClient가 연결 성공 시 호출하여 텍스트 송신 함수와 이진 송신 함수를 등록합니다.
    /// </summary>
    public void Bind(Func<string, UniTask> sender, Func<byte[], NetChannel, UniTask> binarySender)
    {
        this.sender = sender;
        this.binarySender = binarySender;
    }

    /// <summary>
    /// NetworkClient가 연결 종료 시 호출하여 송신 함수를 모두 해제합니다.
    /// </summary>
    public void Unbind()
    {
        sender = null;
        binarySender = null;
    }

    /// <summary>
    /// 수신한 JSON을 NetKeyPair로 파싱하여 해당 키의 구독자에게 전달합니다.
    /// 파싱 실패, 구독자 없음, 핸들러 예외를 각각 구분하여 로그를 남깁니다.
    /// </summary>
    public void InvokeNetEvent(string json)
    {
        NetKeyPair pair;
        try
        {
            pair = JsonUtility.FromJson<NetKeyPair>(json);
        }
        catch (Exception e)
        {
            Debug.LogError($"잘못된 데이터 수신:\n----------------------\n{json}\n{e}");
            return;
        }

        if (!netEvent.TryGetValue(pair.key, out Action<string> handler))
        {
            Debug.LogWarning($"구독자가 없는 네트워크 이벤트: {pair.key}");
            return;
        }

        try
        {
            handler.Invoke(pair.message);
        }
        catch (Exception e)
        {
            Debug.LogError($"네트워크 이벤트 핸들러 예외 ({pair.key}):\n{e}");
        }
    }

    /// <summary>
    /// 키와 메시지를 JSON으로 만들어 상대 클라이언트로 송신합니다.
    /// 싱글플레이면 조용히 무시하고, 연결되어 있지 않으면 경고만 남기고 무시합니다.
    /// </summary>
    public void SendNetEvent(NetEventKey key, string message)
    {
        if (roomSetting != null && roomSetting.SinglePlay)
            return;

        if (sender == null || status != NetStatus.Connected)
        {
            Debug.LogWarning($"연결되지 않아 송신하지 못했습니다: {key}");
            return;
        }

        NetKeyPair pair = new();
        pair.key = key;
        pair.message = message;
        string json = JsonUtility.ToJson(pair);

        sender(json).Forget();
    }

    /// <summary>
    /// 수신한 이진 프레임의 첫 바이트를 스냅샷 키로 읽고, 나머지 데이터를 해당 키의 구독자에게 전달합니다.
    /// 구독자가 없는 것은 정상(상대 쪽 뷰가 아직 없을 때 등)이라 로그를 남기지 않고, 핸들러 예외만 로그로 남깁니다.
    /// </summary>
    public void InvokeSnapshot(ArraySegment<byte> frame)
    {
        if (frame.Count < 1)
        {
            Debug.LogWarning("빈 스냅샷을 수신했습니다.");
            return;
        }

        NetSnapshotKey key = (NetSnapshotKey)frame.Array[frame.Offset];
        if (!snapshotEvent.TryGetValue(key, out Action<ArraySegment<byte>> handler))
            return;

        ArraySegment<byte> data = new(frame.Array, frame.Offset + 1, frame.Count - 1);
        try
        {
            handler.Invoke(data);
        }
        catch (Exception e)
        {
            Debug.LogError($"스냅샷 핸들러 예외 ({key}):\n{e}");
        }
    }

    /// <summary>
    /// 키와 이진 데이터를 상대 클라이언트로 송신합니다. 기본은 최신 우선(Latest)이라 밀린 이전 스냅샷은 버려집니다.
    /// 자주 호출될 수 있으므로 싱글플레이이거나 연결되어 있지 않으면 로그 없이 무시합니다.
    /// </summary>
    public void SendSnapshot(NetSnapshotKey key, byte[] data, NetChannel channel = NetChannel.Latest)
    {
        if (roomSetting != null && roomSetting.SinglePlay)
            return;

        if (binarySender == null || status != NetStatus.Connected)
            return;

        int length = data == null ? 0 : data.Length;
        byte[] payload = new byte[1 + length];
        payload[0] = (byte)key;
        if (length > 0)
            Buffer.BlockCopy(data, 0, payload, 1, length);

        binarySender(payload, channel).Forget();
    }
}

public enum NetEventKey
{
    None,
    Test
}

/// <summary>이진 스냅샷의 종류. 이진 프레임 본문의 첫 바이트로 전송되므로 새 키는 반드시 맨 끝에 추가한다</summary>
public enum NetSnapshotKey : byte
{
    None,
    Test,
    ObjectFull,
    ObjectEvents,
    ObjectMove
}

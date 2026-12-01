using Cysharp.Threading.Tasks;
using System;
using System.Threading;

/// <summary>
/// 송신 채널. Reliable은 순서와 도착을 보장해야 하는 이벤트용, Latest는 최신 값만 의미 있는 스냅샷용.
/// 채널을 구분하지 않는 전송 구현은 둘 다 같은 경로로 처리해도 된다.
/// </summary>
public enum NetChannel
{
    Reliable,
    Latest,
}

/// <summary>
/// 두 클라이언트 간 메시지 전송 계층. TCP, Steam 등 구현을 교체할 수 있도록 NetworkClient와 분리한다.
/// 모든 콜백은 메인 스레드에서 호출되는 것을 전제로 한다.
/// </summary>
public interface INetworkTransport
{
    /// <summary>연결 상태가 바뀔 때 호출된다. Host가 상대를 기다리는 동안은 Connecting이다.</summary>
    event Action<NetworkManagerSO.NetStatus> StatusChanged;

    /// <summary>텍스트 메시지 하나를 완전히 수신했을 때 호출된다.</summary>
    event Action<string> MessageReceived;

    /// <summary>
    /// 이진 메시지 하나를 완전히 수신했을 때 호출된다. 전달된 버퍼는 콜백 안에서만 유효하다고 가정하고,
    /// 보관해야 하면 복사해서 쓴다.
    /// </summary>
    event Action<ArraySegment<byte>> BinaryReceived;

    /// <summary>
    /// 상대의 접속을 기다렸다가 연결이 끝날 때까지 유지한다. 연결 수명이 끝나면(상대 종료, 취소, 오류) 반환한다.
    /// </summary>
    UniTask HostAsync(int port, CancellationToken token);

    /// <summary>
    /// 지정한 호스트에 접속하여 연결이 끝날 때까지 유지한다. 연결 수명이 끝나면(상대 종료, 취소, 오류) 반환한다.
    /// </summary>
    UniTask ConnectAsync(string host, int port, CancellationToken token);

    /// <summary>
    /// 텍스트 메시지를 송신한다. 연결되어 있지 않으면 경고만 남기고 무시한다.
    /// </summary>
    UniTask SendAsync(string message, NetChannel channel = NetChannel.Reliable);

    /// <summary>
    /// 이진 메시지를 송신한다. Latest 채널은 아직 보내지 못한 이전 데이터를 버리고 최신 것만 보낼 수 있다.
    /// 연결되어 있지 않으면 경고만 남기고 무시한다.
    /// </summary>
    UniTask SendBinaryAsync(byte[] data, NetChannel channel = NetChannel.Reliable);
}

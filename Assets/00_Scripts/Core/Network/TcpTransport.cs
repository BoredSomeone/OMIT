using Cysharp.Threading.Tasks;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

/// <summary>
/// TcpListener/TcpClient 기반 전송 구현. 프레임은 [1바이트 종류 + 3바이트 본문 길이(합쳐서 빅엔디안 4바이트)][본문]으로 구성하며,
/// 종류 0은 UTF-8 텍스트, 1은 이진 데이터이다. 1:1 연결만 지원하며, 상대가 들어오면 listener를 닫아 추가 접속을 받지 않는다.
/// </summary>
public class TcpTransport : INetworkTransport
{
    private const int HeaderSize = 4;

    /// <summary>본문 최대 크기. 헤더에서 길이가 3바이트(최대 0xFFFFFF = 16,777,215)이므로 이 값을 그 이상으로 올리면 안 된다</summary>
    private const int MaxMessageBytes = 1024 * 1024;
    private const uint LengthMask = 0x00FFFFFF;

    private const byte FrameTypeText = 0;
    private const byte FrameTypeBinary = 1;

    public event Action<NetworkManagerSO.NetStatus> StatusChanged;
    public event Action<string> MessageReceived;
    public event Action<ArraySegment<byte>> BinaryReceived;

    private readonly SemaphoreSlim sendLock = new(1, 1);
    private NetworkStream stream;

    private byte[] pendingLatest;
    private int latestPumpRunning;

    /// <summary>
    /// 지정한 포트에서 상대 하나의 접속을 기다린 뒤, 연결이 끝날 때까지 수신 루프를 유지한다.
    /// </summary>
    public async UniTask HostAsync(int port, CancellationToken token)
    {
        TcpListener listener = new(IPAddress.Any, port);
        SetStatus(NetworkManagerSO.NetStatus.Connecting);

        try
        {
            listener.Start();

            TcpClient client;
            using (token.Register(listener.Stop))
            {
                try
                {
                    client = await listener.AcceptTcpClientAsync();
                }
                catch (Exception) when (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
            }

            listener.Stop();
            await RunPeerAsync(client, token);
        }
        finally
        {
            listener.Stop();
            SetStatus(NetworkManagerSO.NetStatus.Disconnected);
        }
    }

    /// <summary>
    /// 지정한 호스트와 포트에 접속한 뒤, 연결이 끝날 때까지 수신 루프를 유지한다.
    /// </summary>
    public async UniTask ConnectAsync(string host, int port, CancellationToken token)
    {
        TcpClient client = new();
        SetStatus(NetworkManagerSO.NetStatus.Connecting);

        try
        {
            using (token.Register(client.Close))
            {
                try
                {
                    await client.ConnectAsync(host, port);
                }
                catch (Exception) when (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
            }

            await RunPeerAsync(client, token);
        }
        finally
        {
            client.Close();
            SetStatus(NetworkManagerSO.NetStatus.Disconnected);
        }
    }

    /// <summary>
    /// 문자열을 텍스트 프레임으로 송신한다. 연결되어 있지 않으면 경고만 남기고 무시한다.
    /// 이 구현은 텍스트 송신에서 channel을 구분하지 않는다.
    /// </summary>
    public async UniTask SendAsync(string message, NetChannel channel = NetChannel.Reliable)
    {
        if (stream == null)
        {
            Debug.LogWarning("연결되지 않아 송신하지 못했습니다.");
            return;
        }

        await WriteFrameAsync(FrameTypeText, Encoding.UTF8.GetBytes(message));
    }

    /// <summary>
    /// 이진 데이터를 이진 프레임으로 송신한다. Latest 채널이면 송신 중에 들어온 이전 데이터는 버리고 최신 것만 보낸다.
    /// 연결되어 있지 않으면 경고만 남기고 무시한다.
    /// </summary>
    public async UniTask SendBinaryAsync(byte[] data, NetChannel channel = NetChannel.Reliable)
    {
        if (data == null)
            return;

        if (stream == null)
        {
            Debug.LogWarning("연결되지 않아 송신하지 못했습니다.");
            return;
        }

        if (channel == NetChannel.Latest)
            await SendLatestAsync(data);
        else
            await WriteFrameAsync(FrameTypeBinary, data);
    }

    /// <summary>
    /// 최신 우선 송신. 대기 슬롯에 최신 데이터를 덮어쓰고, 송신 루프가 돌고 있지 않을 때만 루프를 시작한다.
    /// 루프가 이미 돌고 있으면 그 루프가 슬롯의 최신 데이터를 이어서 보내므로 바로 반환한다.
    /// </summary>
    private async UniTask SendLatestAsync(byte[] data)
    {
        Interlocked.Exchange(ref pendingLatest, data);
        if (Interlocked.CompareExchange(ref latestPumpRunning, 1, 0) != 0)
            return;

        try
        {
            while (true)
            {
                byte[] next = Interlocked.Exchange(ref pendingLatest, null);
                if (next == null)
                {
                    Volatile.Write(ref latestPumpRunning, 0);

                    // 실행 플래그를 내리는 사이에 새 데이터가 들어왔다면 다시 루프를 잡아 이어서 보낸다
                    if (Volatile.Read(ref pendingLatest) == null
                        || Interlocked.CompareExchange(ref latestPumpRunning, 1, 0) != 0)
                        return;
                    continue;
                }

                await WriteFrameAsync(FrameTypeBinary, next);
            }
        }
        catch
        {
            Volatile.Write(ref latestPumpRunning, 0);
            throw;
        }
    }

    /// <summary>
    /// [길이][종류][본문] 프레임을 만들어 소켓에 기록한다. SemaphoreSlim으로 동시 송신을 직렬화하며,
    /// 연결이 없거나 크기 제한을 넘으면 기록하지 않는다.
    /// </summary>
    private async UniTask WriteFrameAsync(byte type, byte[] payload)
    {
        NetworkStream target = stream;
        if (target == null)
            return;

        if (payload.Length > MaxMessageBytes)
        {
            Debug.LogError($"메시지가 너무 커서 송신하지 못했습니다: {payload.Length} bytes");
            return;
        }

        byte[] frame = new byte[HeaderSize + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(frame, ((uint)type << 24) | (uint)payload.Length);
        Buffer.BlockCopy(payload, 0, frame, HeaderSize, payload.Length);

        await sendLock.WaitAsync();
        try
        {
            await target.WriteAsync(frame, 0, frame.Length);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or SocketException)
        {
            Debug.LogWarning("[NETWORK SEND ERROR]");
            Debug.LogWarning(e);
        }
        finally
        {
            sendLock.Release();
        }
    }

    /// <summary>
    /// 연결된 상대와의 수신 루프를 실행한다. 취소되면 소켓을 닫아 대기 중인 읽기를 끊고,
    /// 종료 시 스트림 참조를 해제하고 소켓을 닫는다.
    /// </summary>
    private async UniTask RunPeerAsync(TcpClient client, CancellationToken token)
    {
        client.NoDelay = true;
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);

        NetworkStream connected = client.GetStream();
        stream = connected;
        SetStatus(NetworkManagerSO.NetStatus.Connected);

        try
        {
            using (token.Register(client.Close))
            {
                try
                {
                    await ReceiveLoopAsync(connected);
                }
                catch (Exception) when (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
            }
        }
        finally
        {
            stream = null;
            client.Close();
        }
    }

    /// <summary>
    /// 헤더(길이, 종류)와 본문을 읽어 종류에 따라 MessageReceived 또는 BinaryReceived를 호출한다.
    /// 상대가 연결을 닫으면 반환하고, 길이나 종류가 잘못되면 예외를 던져 연결을 끝낸다.
    /// </summary>
    private async UniTask ReceiveLoopAsync(NetworkStream source)
    {
        byte[] header = new byte[HeaderSize];

        while (true)
        {
            if (!await ReadExactAsync(source, header, HeaderSize))
                return;

            uint packed = BinaryPrimitives.ReadUInt32BigEndian(header);
            byte type = (byte)(packed >> 24);
            int length = (int)(packed & LengthMask);
            if (length > MaxMessageBytes)
                throw new InvalidDataException($"잘못된 메시지 길이: {length}");

            byte[] body = new byte[length];
            if (!await ReadExactAsync(source, body, length))
                return;

            switch (type)
            {
                case FrameTypeText:
                    MessageReceived?.Invoke(Encoding.UTF8.GetString(body));
                    break;
                case FrameTypeBinary:
                    BinaryReceived?.Invoke(new ArraySegment<byte>(body));
                    break;
                default:
                    throw new InvalidDataException($"알 수 없는 프레임 종류: {type}");
            }
        }
    }

    /// <summary>
    /// 버퍼를 count 바이트만큼 정확히 채운다. 도중에 상대가 연결을 닫으면 false를 반환한다.
    /// </summary>
    private static async UniTask<bool> ReadExactAsync(NetworkStream source, byte[] buffer, int count)
    {
        int read = 0;
        while (read < count)
        {
            int n = await source.ReadAsync(buffer, read, count - read);
            if (n == 0)
                return false;
            read += n;
        }
        return true;
    }

    /// <summary>
    /// 상태 변경 이벤트를 발행한다.
    /// </summary>
    private void SetStatus(NetworkManagerSO.NetStatus status) => StatusChanged?.Invoke(status);
}

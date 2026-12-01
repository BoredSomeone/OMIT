using Cysharp.Threading.Tasks;
using System;
using System.Threading;
using UnityEngine;

public class NetworkClient : MonoBehaviour
{
    private const int DefaultPort = 47821;

    public static NetworkClient instance { get; private set; }

    [SerializeField] NetworkManagerSO netManager;

    private CancellationTokenSource tokenSource;

    private void Awake()
    {
        if (instance != null)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void OnDestroy()
    {
        if (instance != this) return;

        Disconnect();
        instance = null;
#if UNITY_EDITOR
        RestoreRunInBackground();
#endif
    }

#if UNITY_EDITOR
    private bool? previousRunInBackground;

    /// <summary>
    /// 방 설정의 테스트 모드가 켜져 있으면 Play 시작 시 자동으로 연결합니다.
    /// </summary>
    private void Start()
    {
        RoomSettingManagerSO room = netManager.RoomSetting;
        if (instance == this && room != null && room.IsTestMode)
            StartTestSession();
    }

    /// <summary>
    /// 방 설정의 역할과 테스트 주소로 세션을 시작합니다. 에디터 전용입니다.
    /// 확인 도구 창을 보는 동안에도 게임이 돌도록 백그라운드 실행을 켜고, 이 객체가 파괴될 때 되돌립니다.
    /// </summary>
    public void StartTestSession()
    {
        RoomSettingManagerSO room = netManager.RoomSetting;
        if (room == null)
        {
            Debug.LogError("NetworkManagerSO에 RoomSettingManagerSO가 지정되지 않았습니다.");
            return;
        }

        if (room.SinglePlay)
        {
            Debug.LogWarning("[NET TEST] singlePlay가 켜져 있어 연결하지 않습니다.");
            return;
        }

        if (netManager.status != NetworkManagerSO.NetStatus.Disconnected)
        {
            Debug.LogWarning($"[NET TEST] 이미 세션이 진행 중입니다. 먼저 끊어 주세요: {netManager.status}");
            return;
        }

        previousRunInBackground ??= Application.runInBackground;
        Application.runInBackground = true;

        netManager.SetAddress(room.TestAddress);
        Debug.Log($"[NET TEST] {room.Role}로 세션 시작: {room.TestAddress}");
        StartSession();
    }

    /// <summary>
    /// 테스트 연결에서 바꾼 백그라운드 실행 설정을 원래대로 되돌립니다.
    /// </summary>
    private void RestoreRunInBackground()
    {
        if (!previousRunInBackground.HasValue) return;

        Application.runInBackground = previousRunInBackground.Value;
        previousRunInBackground = null;
    }
#endif

    /// <summary>
    /// 방 설정의 역할에 따라 세션을 시작합니다. Master는 DefaultPort(또는 address의 포트)에서 Player의 접속을 기다리고,
    /// Player는 netManager.address의 Master에 접속합니다. 싱글플레이거나 이미 세션이 있으면 무시합니다.
    /// </summary>
    public void StartSession()
    {
        RoomSettingManagerSO room = netManager.RoomSetting;
        if (room == null)
        {
            Debug.LogError("NetworkManagerSO에 RoomSettingManagerSO가 지정되지 않았습니다.");
            return;
        }

        if (room.SinglePlay)
            return;

        if (tokenSource != null || netManager.status != NetworkManagerSO.NetStatus.Disconnected)
        {
            Debug.LogWarning($"이미 세션이 진행 중입니다: {netManager.status}");
            return;
        }

        CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(
            this.GetCancellationTokenOnDestroy(),
            Application.exitCancellationToken
            );
        tokenSource = cts;
        RunSessionAsync(new TcpTransport(), room.Role, cts).Forget();
    }

    /// <summary>
    /// 전송 계층을 NetworkManagerSO에 연결하고 역할에 맞게 Host 또는 Connect를 실행합니다.
    /// 어떤 경로로 끝나든 finally에서 연결을 해제하고 상태를 Disconnected로 되돌립니다.
    /// </summary>
    private async UniTaskVoid RunSessionAsync(INetworkTransport transport, RoomSettingManagerSO.ClientRole role, CancellationTokenSource cts)
    {
        void OnStatusChanged(NetworkManagerSO.NetStatus status)
        {
            netManager.SetStatus(status);
            if (status == NetworkManagerSO.NetStatus.Connected)
                netManager.Bind(
                    message => transport.SendAsync(message),
                    (data, channel) => transport.SendBinaryAsync(data, channel));
            else
                netManager.Unbind();
        }

        transport.StatusChanged += OnStatusChanged;
        transport.MessageReceived += netManager.InvokeNetEvent;
        transport.BinaryReceived += netManager.InvokeSnapshot;

        try
        {
            ParseEndpoint(netManager.address, out string host, out int port);

            if (role == RoomSettingManagerSO.ClientRole.Master)
                await transport.HostAsync(port, cts.Token);
            else
                await transport.ConnectAsync(host, port, cts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Debug.LogWarning("[NETWORK ERROR]");
            Debug.LogWarning(e);
        }
        finally
        {
            transport.StatusChanged -= OnStatusChanged;
            transport.MessageReceived -= netManager.InvokeNetEvent;
            transport.BinaryReceived -= netManager.InvokeSnapshot;

            netManager.Unbind();
            netManager.SetStatus(NetworkManagerSO.NetStatus.Disconnected);

            cts.Dispose();
            if (tokenSource == cts) tokenSource = null;
        }
    }

    /// <summary>
    /// "host" 또는 "host:port" 형식의 주소를 분리합니다. 포트가 없거나 잘못되면 DefaultPort를 사용합니다.
    /// </summary>
    private static void ParseEndpoint(string address, out string host, out int port)
    {
        host = address ?? string.Empty;
        port = DefaultPort;

        int colon = host.LastIndexOf(':');
        if (colon < 0) return;

        if (int.TryParse(host.Substring(colon + 1), out int parsed) && parsed > 0 && parsed <= 65535)
            port = parsed;
        host = host.Substring(0, colon);
    }

    /// <summary>
    /// 세션을 종료합니다. 취소 요청만 보내며, 소켓 해제와 상태 초기화는 RunSessionAsync의 finally에서 처리됩니다.
    /// </summary>
    public void Disconnect() => tokenSource?.Cancel();
}

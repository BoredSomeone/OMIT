using Sirenix.OdinInspector;
using UnityEngine;

[CreateAssetMenu(fileName = "RoomSettingManagerSO", menuName = "Scriptable Objects/RoomSettingManagerSO")]
public class RoomSettingManagerSO : ScriptableObject
{
    public enum ClientRole
    {
        Player,
        Master,
    }
    public enum SelectWay
    {
        Master,
        Random,
        LLM
    }
    private const string DefaultTestAddress = "127.0.0.1:47821";

// 테스트 필드는 빌드에서 읽지 않지만, 직렬화 구조가 에디터와 같아야 하므로 #if로 감싸지 않는다
#pragma warning disable 0169, 0414
    [FoldoutGroup("Net test settings")]
    [SerializeField] private bool TEST_MODE;
    [FoldoutGroup("Net test settings")]
    [SerializeField] private string testAddress = DefaultTestAddress;
#pragma warning restore 0169, 0414

    [SerializeField] private bool singlePlay;
    [SerializeField] private ClientRole role;
    [SerializeField] private SelectWay selectWay;

    //true면 네트워크 없이 혼자 플레이
    public bool SinglePlay => singlePlay;

    /// <summary>이 클라이언트의 역할. Master는 접속을 기다리고, Player는 Master에 접속한다</summary>
    public ClientRole Role => role;

    /// <summary>
    /// 이 클라이언트의 역할을 설정한다.
    /// </summary>
    public void SetRole(ClientRole role) => this.role = role;

#if UNITY_EDITOR
    /// <summary>true면 에디터에서 Play할 때 role과 testAddress로 자동 연결한다</summary>
    public bool IsTestMode => TEST_MODE;

    /// <summary>테스트 연결에 사용할 "host" 또는 "host:port" 주소. 비어 있으면 기본값(로컬)을 사용한다</summary>
    public string TestAddress => string.IsNullOrWhiteSpace(testAddress) ? DefaultTestAddress : testAddress.Trim();

    /// <summary>
    /// 에셋이 로드될 때 테스트 모드가 켜져 있으면 경고를 남긴다.
    /// </summary>
    private void OnEnable()
    {
        if (TEST_MODE)
            Debug.LogWarning("[ROOM SETTING] TEST MODE");
    }

    /// <summary>
    /// 인스펙터 버튼. 현재 role과 testAddress로 테스트 연결을 시작한다.
    /// </summary>
    [FoldoutGroup("Net test settings")]
    [Button("연결"), EnableIf("@UnityEngine.Application.isPlaying")]
    private void ConnectForTest()
    {
        if (NetworkClient.instance == null)
        {
            Debug.LogError("씬에 NetworkClient가 없습니다.");
            return;
        }

        NetworkClient.instance.StartTestSession();
    }

    /// <summary>
    /// 인스펙터 버튼. 진행 중인 세션을 종료한다.
    /// </summary>
    [FoldoutGroup("Net test settings")]
    [Button("끊기"), EnableIf("@UnityEngine.Application.isPlaying")]
    private void DisconnectForTest()
    {
        if (NetworkClient.instance != null)
            NetworkClient.instance.Disconnect();
    }
#endif
}

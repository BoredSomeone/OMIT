using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

public class PlayerController : MonoBehaviour
{
    [SerializeField] private Rigidbody2D myrb;
    [SerializeField] private InputActionAsset actionAsset;
    [SerializeField] private PlayerDefaultStatDataSO _playerControlData;
    [SerializeField] private UpgradeDataSO _upgradeData;

    [SerializeField] private float _acceleration = 1;
    [SerializeField] private float _brakeDeceleration;

    [SerializeField] private Vector2 _lookingVector;
    [SerializeField, ReadOnly] private Vector2 targetVector;

    private InputAction upAction;
    private InputAction downAction;
    private InputAction leftAction;
    private InputAction rightAction;

    private Vector2 lastInput = Vector2.zero;

    public float maxSpeed => _upgradeData.GetCached(UpgradeDataSO.StatType.MoveSpeed);
    public Vector2 lookingVector => _lookingVector;

    public UnityEvent LookingChangeEvent;

    private void Start()
    {
        _acceleration = _playerControlData.baseAcceleration;
        _brakeDeceleration = _playerControlData.baseBrakeDeceleration;

        upAction = actionAsset.FindAction("Player/Up");
        downAction = actionAsset.FindAction("Player/Down");
        leftAction = actionAsset.FindAction("Player/Left");
        rightAction = actionAsset.FindAction("Player/Right");

        upAction.performed      += OnUpPerformed;
        downAction.performed    += OnDownPerformed;
        leftAction.performed    += OnLeftPerformed;
        rightAction.performed   += OnRightPerformed;

        upAction.canceled       += OnUpCanceled;
        downAction.canceled     += OnDownCanceled;
        leftAction.canceled     += OnLeftCanceled;
        rightAction.canceled    += OnRightCanceled;
    }

    private void OnDestroy()
    {
        upAction.performed      -= OnUpPerformed;
        downAction.performed    -= OnDownPerformed;
        leftAction.performed    -= OnLeftPerformed;
        rightAction.performed   -= OnRightPerformed;

        upAction.canceled       -= OnUpCanceled;
        downAction.canceled     -= OnDownCanceled;
        leftAction.canceled     -= OnLeftCanceled;
        rightAction.canceled    -= OnRightCanceled;
    }

    private void OnUpPerformed(InputAction.CallbackContext _)    { lastInput.y = 1; UpdateInput(); }
    private void OnDownPerformed(InputAction.CallbackContext _)  { lastInput.y = -1; UpdateInput(); }
    private void OnLeftPerformed(InputAction.CallbackContext _)  { lastInput.x = -1; UpdateInput(); }
    private void OnRightPerformed(InputAction.CallbackContext _) { lastInput.x = 1; UpdateInput(); }

    private void OnUpCanceled(InputAction.CallbackContext _)     { lastInput.y = downAction.IsPressed() ? -1 : 0; UpdateInput(); }
    private void OnDownCanceled(InputAction.CallbackContext _)   { lastInput.y = upAction.IsPressed() ? 1 : 0; UpdateInput(); }
    private void OnLeftCanceled(InputAction.CallbackContext _)   { lastInput.x = rightAction.IsPressed() ? 1 : 0; UpdateInput(); }
    private void OnRightCanceled(InputAction.CallbackContext _)  { lastInput.x = leftAction.IsPressed() ? -1 : 0; UpdateInput(); }

    private void FixedUpdate()
    {
        Move();
    }

    /// <summary>
    /// PlayerDefaultStatDataSO의 가속/감속 값을 다시 불러온다.
    /// </summary>
    [Button()]
    private void UpdateForSO()
    {
        _acceleration = _playerControlData.baseAcceleration;
        _brakeDeceleration = _playerControlData.baseBrakeDeceleration;
    }

    /// <summary>
    /// 마지막 입력값을 이동 목표 방향에 반영한다.
    /// </summary>
    private void UpdateInput()
    {
        targetVector = lastInput;
    }

    /// <summary>
    /// 현재 속도를 입력 방향의 목표 속도로 서서히 변화시켜 미끄러지는 조작감을 만든다.
    /// </summary>
    private void Move()
    {
        Vector2 input = Vector2.ClampMagnitude(targetVector, 1f);
        float rate = input == Vector2.zero ? _brakeDeceleration : _acceleration;

        myrb.linearVelocity = Vector2.MoveTowards(myrb.linearVelocity, input * maxSpeed, rate * Time.fixedDeltaTime);

        if (targetVector != Vector2.zero && _lookingVector != targetVector)
        {
            _lookingVector = targetVector;
            LookingChangeEvent.Invoke();
        }
    }
}

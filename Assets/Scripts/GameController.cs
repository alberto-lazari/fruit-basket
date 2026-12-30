using System.Collections.Generic;

using UnityEngine;
using UnityEngine.InputSystem;

public class GameController : MonoBehaviour
{
    [SerializeField] private FruitThrower m_Thrower;
    [SerializeField] private UiCameraSetup m_CameraSetup;
    [SerializeField] private int m_GesturePointsNumber = 8;
    [SerializeField] private float m_CameraGestureDeadZone = 0.05f;

    // Old sampling took the last m_GesturePointsNumber FixedUpdate points.
    // At the default 50 Hz fixed timestep that is a 0.16 s window; keep the
    // same window (and force tuning) but measure it in real time so the
    // gesture no longer shrinks when the frame rate drops.
    private float GestureWindowSeconds => m_GesturePointsNumber * 0.02f;

    private struct GestureSample
    {
        public Vector2 Position;
        public float Time;
    }

    private InputActions m_InputActions;
    private List<GestureSample> m_GestureSamples = new();
    private bool m_IsDraggingFruit = false;
    private bool m_GestureActive = false;
    private bool m_UsingTouch = false;


    private void Awake()
    {
        m_InputActions = new();
        m_InputActions.Game.MoveLeft.performed += ctx => m_CameraSetup.MoveLeft();
        m_InputActions.Game.MoveRight.performed += ctx => m_CameraSetup.MoveRight();
    }

    private void Start()
    {
        if (m_Thrower == null) Debug.LogError("Thrower is not assigned");
        if (m_CameraSetup == null) Debug.LogError("Camera is not assigned");
    }

    private void Update()
    {
        if (UpdateTouchGesture())
            return;

        if (Input.GetMouseButtonDown(0))
            OnGestureBegin(MousePosition());
        else if (m_GestureActive && Input.GetMouseButton(0))
            OnGestureMove(MousePosition());
        else if (m_GestureActive && Input.GetMouseButtonUp(0))
            OnGestureEnd(MousePosition(), cancelled: false);
    }

    // Returns true while a touch gesture owns the pointer, so touch-emulated
    // mouse input is not processed a second time.
    private bool UpdateTouchGesture()
    {
        Touchscreen touchscreen = Touchscreen.current;
        if (touchscreen == null)
            return false;

        var touch = touchscreen.primaryTouch;
        UnityEngine.InputSystem.TouchPhase phase = touch.phase.ReadValue();
        Vector2 position = PointerPosition(touch.position.ReadValue());

        switch (phase)
        {
            case UnityEngine.InputSystem.TouchPhase.Began:
                m_UsingTouch = true;
                OnGestureBegin(position);
                return true;
            case UnityEngine.InputSystem.TouchPhase.Moved:
            case UnityEngine.InputSystem.TouchPhase.Stationary:
                if (!m_UsingTouch)
                    return false;
                OnGestureMove(position);
                return true;
            case UnityEngine.InputSystem.TouchPhase.Ended:
            case UnityEngine.InputSystem.TouchPhase.Canceled:
                if (!m_UsingTouch)
                    return false;
                m_UsingTouch = false;
                OnGestureEnd(position, cancelled: phase == UnityEngine.InputSystem.TouchPhase.Canceled);
                return true;
            default:
                return m_UsingTouch;
        }
    }

    private void OnEnable()
    {
        m_InputActions.Enable();
    }

    private void OnDisable()
    {
        m_InputActions.Disable();
    }

    /**
     * Return viewport pointer position, normalized over the current screen size
     */
    private static Vector2 PointerPosition(Vector2 pixelPosition)
    {
        return new Vector2(
            pixelPosition.x / Screen.width,
            pixelPosition.y / Screen.height
        );
    }

    private Vector2 MousePosition()
    {
        return PointerPosition(Input.mousePosition);
    }

    private void AddSample(Vector2 position)
    {
        m_GestureSamples.Add(new GestureSample
        {
            Position = position,
            Time = Time.unscaledTime,
        });
    }

    private void OnGestureBegin(Vector2 position)
    {
        // Perform raycast to check if the pointer is over a fruit
        Ray ray = Camera.main.ViewportPointToRay(position);
        if (Physics.Raycast(ray, out RaycastHit hit) && hit.collider.CompareTag("Fruit"))
        {
            m_IsDraggingFruit = m_Thrower.OnFruitGrab(hit.collider.gameObject, hit.point);
        }

        // Clear previous samples and begin new gesture
        m_GestureSamples.Clear();
        AddSample(position);
        m_GestureActive = true;
    }

    private void OnGestureMove(Vector2 position)
    {
        AddSample(position);
        if (m_IsDraggingFruit)
            m_Thrower.OnFruitDrag(position);
    }

    private void OnGestureEnd(Vector2 position, bool cancelled)
    {
        AddSample(position);
        m_GestureActive = false;

        Vector2 gesture = cancelled ? Vector2.zero : MeasureGesture();

        if (m_IsDraggingFruit)
        {
            m_Thrower.OnFruitRelease(gesture, position);
            m_IsDraggingFruit = false;
        }
        // Camera movement gestures
        else if (gesture.x > m_CameraGestureDeadZone) m_CameraSetup.MoveLeft();
        else if (gesture.x < -m_CameraGestureDeadZone) m_CameraSetup.MoveRight();
    }

    // Displacement over the last GestureWindowSeconds, scaled to the full
    // window so a shorter flick keeps the same force as the old sampling.
    private Vector2 MeasureGesture()
    {
        if (m_GestureSamples.Count < 2)
            return Vector2.zero;

        GestureSample last = m_GestureSamples[m_GestureSamples.Count - 1];
        float windowStart = last.Time - GestureWindowSeconds;

        GestureSample first = m_GestureSamples[0];
        for (int i = m_GestureSamples.Count - 1; i >= 0; i--)
        {
            if (m_GestureSamples[i].Time <= windowStart)
            {
                first = m_GestureSamples[i];
                break;
            }
            first = m_GestureSamples[i];
        }

        float elapsed = last.Time - first.Time;
        if (elapsed <= 0f)
            return Vector2.zero;

        // A sample older than the window only bounds the window; scale the
        // measured displacement to exactly GestureWindowSeconds either way.
        return (last.Position - first.Position) * (GestureWindowSeconds / elapsed);
    }
}

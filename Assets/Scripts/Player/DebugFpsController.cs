using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.HighDefinition;

/// <summary>A temporary desktop player, independent of headset tracking.</summary>
[RequireComponent(typeof(CharacterController))]
public sealed class DebugFpsController : MonoBehaviour
{
    [SerializeField] private Camera playerCamera;
    [SerializeField, Min(0.1f)] private float moveSpeed = 4f;
    [SerializeField, Min(1f)] private float sprintMultiplier = 1.8f;
    [SerializeField, Min(0.01f)] private float mouseSensitivity = 0.1f;
    [SerializeField, Min(0f)] private float jumpHeight = 1f;
    [SerializeField] private float gravity = -20f;

    [Header("Interaction")]
    [SerializeField, Min(0.1f), Tooltip("Arm's reach: max. distance from the player's body (feet-to-eyes axis) to the aimed point for all E/click interactions. Per-object reach values can only reduce it.")]
    private float interactionReach = 2f;
    [SerializeField, Min(0f), Tooltip("Extra distance before a held control is released when moving away.")]
    private float releaseTolerance = 0.75f;

    private CharacterController controller;
    private float verticalSpeed;
    private float pitch;
    private float yaw;
    private SurgingWaves.Radar.FpsHelmInteractor helmInteractor;

    public bool InputBlocked { get; set; } = true;
    public Camera PlayerCamera => playerCamera;
    public float InteractionReach => interactionReach;
    public float ReleaseTolerance => releaseTolerance;
    /// <summary>Ray length that can still find points within reach of the body (also below eye height).</summary>
    public float InteractionRayLength => interactionReach + (playerCamera != null ? playerCamera.transform.localPosition.y : 1.7f);

    private readonly RaycastHit[] interactionHits = new RaycastHit[32];

    /// <summary>
    /// View ray for interactions that ignores the player's own colliders (e.g. the CharacterController
    /// the camera sits in). Returns the closest other hit within the interaction ray length.
    /// </summary>
    public bool InteractionRaycast(out RaycastHit hit)
    {
        hit = default;
        if (playerCamera == null) return false;
        Transform view = playerCamera.transform;
        int count = Physics.RaycastNonAlloc(view.position, view.forward, interactionHits, InteractionRayLength,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit candidate = interactionHits[i];
            if (candidate.collider.transform.IsChildOf(transform)) continue;
            if (found && candidate.distance >= hit.distance) continue;
            hit = candidate;
            found = true;
        }
        return found;
    }

    /// <summary>
    /// Distance from a point to the player's body axis (feet to eyes), like an arm's reach.
    /// Objects on the floor and at chest height count the same.
    /// </summary>
    public float DistanceToBody(Vector3 point)
    {
        Vector3 feet = transform.position;
        Vector3 eyes = playerCamera != null ? playerCamera.transform.position : feet + Vector3.up * 1.7f;
        Vector3 axis = eyes - feet;
        float t = axis.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(point - feet, axis) / axis.sqrMagnitude) : 0f;
        return Vector3.Distance(point, feet + axis * t);
    }

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        yaw = transform.eulerAngles.y;
        if (playerCamera == null)
            playerCamera = GetComponentInChildren<Camera>(true);
        if (playerCamera == null)
        {
            Debug.LogError("Debug FPS Controller needs a child camera.", this);
            enabled = false;
            return;
        }
        helmInteractor = GetComponent<SurgingWaves.Radar.FpsHelmInteractor>();
        if (helmInteractor == null)
            helmInteractor = gameObject.AddComponent<SurgingWaves.Radar.FpsHelmInteractor>();
        if (GetComponent<SurgingWaves.Player.FpsObjectCarrier>() == null)
            gameObject.AddComponent<SurgingWaves.Player.FpsObjectCarrier>();
        // HDRP controls stereo rendering through its additional camera data.
        if (!playerCamera.TryGetComponent<HDAdditionalCameraData>(out var cameraData))
            cameraData = playerCamera.gameObject.AddComponent<HDAdditionalCameraData>();
        cameraData.xrRendering = false;
    }

    private void OnEnable()
    {
        verticalSpeed = 0f;
    }

    public void SetSpawnPose(Vector3 feetPosition, float yaw)
    {
        CharacterController character = GetComponent<CharacterController>();
        bool wasEnabled = character.enabled;
        character.enabled = false;
        transform.SetPositionAndRotation(feetPosition, Quaternion.Euler(0f, yaw, 0f));
        this.yaw = yaw;
        character.enabled = wasEnabled;
        playerCamera.transform.localRotation = Quaternion.identity;
        pitch = 0f;
        verticalSpeed = 0f;
    }

    private void Update()
    {
        // Follow the boat's position while keeping the desktop player and horizon upright.
        // Rebuild world yaw instead of accumulating local tilt under a rocking parent.
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);

        if (!Application.isFocused || Time.deltaTime <= 0f)
        {
            helmInteractor.ProcessInput(playerCamera, false);
            return;
        }

        bool acceptInput = !InputBlocked && Cursor.lockState == CursorLockMode.Locked;
        bool usingHelm = helmInteractor.ProcessInput(playerCamera, acceptInput);
        acceptInput &= !usingHelm;
        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        Vector2 move = Vector2.zero;
        bool sprint = false;

        if (acceptInput)
        {
            if (mouse != null)
            {
                // Mouse delta already represents this frame's movement.
                Vector2 delta = mouse.delta.ReadValue() * mouseSensitivity;
                yaw = Mathf.Repeat(yaw + delta.x, 360f);
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                pitch = Mathf.Clamp(pitch - delta.y, -85f, 85f);
                playerCamera.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }

            if (keyboard != null)
            {
                move.x = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
                move.y = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
                move = Vector2.ClampMagnitude(move, 1f);
                sprint = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
            }
        }

        if (controller.isGrounded && verticalSpeed < 0f)
            verticalSpeed = -2f;

        if (acceptInput && keyboard != null && keyboard.spaceKey.wasPressedThisFrame && controller.isGrounded)
            verticalSpeed = Mathf.Sqrt(jumpHeight * -2f * gravity);

        // Gravity continues while the menu is open, but movement and looking stop.
        verticalSpeed += gravity * Time.deltaTime;
        Vector3 velocity = (transform.right * move.x + transform.forward * move.y)
            * moveSpeed * (sprint ? sprintMultiplier : 1f);
        velocity.y = verticalSpeed;
        controller.Move(velocity * Time.deltaTime);
    }
}

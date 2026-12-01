using SurgingWaves.Fish;
using SurgingWaves.Fishing;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace SurgingWaves.Player
{
    /// <summary>
    /// Desktop pick-up for the debug FPS player: left click picks up / drops a light rigidbody,
    /// right click throws it. The object is held at a fixed point in front of the camera.
    /// </summary>
    [RequireComponent(typeof(DebugFpsController))]
    public sealed class FpsObjectCarrier : MonoBehaviour
    {
        [SerializeField, Tooltip("Optional fixed hold point (e.g. child of the camera). Empty: created from Hold Offset.")]
        private Transform holdPoint;
        [SerializeField, Tooltip("Camera-local position of the generated hold point.")]
        private Vector3 holdOffset = new Vector3(0f, -0.25f, 0.7f);
        [SerializeField, Min(0.1f), Tooltip("Pick-up reach; limited by DebugFpsController.interactionReach.")]
        private float reach = 2.5f;
        [SerializeField, Min(0.01f)] private float maxMass = 10f;
        [SerializeField, Tooltip("Only objects with a CatchItem or an XR Grab Interactable can be picked up.")]
        private bool onlyGrabbables = true;
        [SerializeField, Min(0f), Tooltip("Aim assist: max. distance between the aimed point and an object (fish: its whole body).")]
        private float aimRadius = 0.2f;
        [SerializeField, Min(0f)] private float throwSpeed = 5f;

        private DebugFpsController fps;
        private CharacterController character;
        private Rigidbody carried;
        private Rigidbody target;
        private Collider[] carriedColliders = new Collider[0];
        private bool wasKinematic;
        private RigidbodyInterpolation previousInterpolation;
        private Quaternion relativeRotation;
        private Vector3 lastHoldPosition;
        private Vector3 holdVelocity;

        public bool IsCarrying => carried != null;

        private void Awake()
        {
            fps = GetComponent<DebugFpsController>();
            character = GetComponent<CharacterController>();
        }

        private void Update()
        {
            // Carried object may have been destroyed (e.g. deposited by a hatch trigger).
            if (carried == null && carriedColliders.Length > 0) Forget();

            Camera view = fps.PlayerCamera;
            Mouse mouse = Mouse.current;
            bool acceptInput = view != null && mouse != null && Application.isFocused
                && !fps.InputBlocked && Cursor.lockState == CursorLockMode.Locked;
            target = null;
            if (!acceptInput) return;

            EnsureHoldPoint(view);
            if (carried != null)
            {
                if (mouse.leftButton.wasPressedThisFrame) Drop(Vector3.zero);
                else if (mouse.rightButton.wasPressedThisFrame) Drop(view.transform.forward * throwSpeed);
                return;
            }

            target = FindTarget(view);
            if (target != null && mouse.leftButton.wasPressedThisFrame) PickUp(target);
        }

        private void LateUpdate()
        {
            if (carried == null || holdPoint == null) return;
            // Kinematic while carried: follow the hold point after the camera has moved this frame.
            Vector3 position = holdPoint.position;
            if (Time.deltaTime > 0f) holdVelocity = (position - lastHoldPosition) / Time.deltaTime;
            lastHoldPosition = position;
            carried.transform.SetPositionAndRotation(position, holdPoint.rotation * relativeRotation);
        }

        private Rigidbody FindTarget(Camera view)
        {
            // Arm's reach from the body axis, so objects on the floor are reachable like chest-high ones.
            // The view ray ignores the player's own colliders (CharacterController around the camera).
            float maxReach = Mathf.Min(reach, fps.InteractionReach);
            if (!fps.InteractionRaycast(out RaycastHit hit)) return null;
            if (fps.DistanceToBody(hit.point) > maxReach) return null;
            if (IsPickable(hit.rigidbody)) return hit.rigidbody;
            if (aimRadius <= 0f) return null;

            // Aim assist around the aimed point (e.g. on the deck next to a fish). Fish only have a small head
            // collider, so their whole simulated body (head to tail) is used for the distance instead.
            Rigidbody best = null;
            float bestDistance = aimRadius;
            foreach (Collider c in Physics.OverlapSphere(hit.point, aimRadius + 0.6f, Physics.DefaultRaycastLayers,
                         QueryTriggerInteraction.Ignore))
            {
                Rigidbody body = c.attachedRigidbody;
                if (body == null || body == best || !IsPickable(body)) continue;
                float distance = AimDistance(body, c, hit.point);
                if (distance > bestDistance) continue;
                best = body;
                bestDistance = distance;
            }
            return best;
        }

        private static float AimDistance(Rigidbody body, Collider collider, Vector3 point)
        {
            if (body.TryGetComponent(out FishBodySimulation fish) && fish.PointCount > 1)
            {
                float min = float.MaxValue;
                for (int i = 1; i < fish.PointCount; i++)
                    min = Mathf.Min(min, DistanceToSegment(point, fish.GetRenderPoint(i - 1), fish.GetRenderPoint(i)));
                return min;
            }
            bool closestSupported = !(collider is MeshCollider mesh) || mesh.convex;
            Vector3 closest = closestSupported ? collider.ClosestPoint(point) : collider.bounds.ClosestPoint(point);
            return Vector3.Distance(point, closest);
        }

        private static float DistanceToSegment(Vector3 point, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 0.000001f ? Mathf.Clamp01(Vector3.Dot(point - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector3.Distance(point, a + ab * t);
        }

        private bool IsPickable(Rigidbody body)
        {
            if (body == null || body.isKinematic || body.mass > maxMass) return false;
            if (!onlyGrabbables) return true;
            return body.GetComponentInParent<CatchItem>() != null || body.GetComponentInParent<XRGrabInteractable>() != null;
        }

        private void PickUp(Rigidbody body)
        {
            carried = body;
            wasKinematic = body.isKinematic;
            previousInterpolation = body.interpolation;
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.None;
            relativeRotation = Quaternion.Inverse(holdPoint.rotation) * body.rotation;
            lastHoldPosition = holdPoint.position;
            holdVelocity = Vector3.zero;

            carriedColliders = body.GetComponentsInChildren<Collider>();
            SetIgnoreCharacter(true);
        }

        private void Drop(Vector3 extraVelocity)
        {
            if (carried == null) { Forget(); return; }
            carried.isKinematic = wasKinematic;
            carried.interpolation = previousInterpolation;
            if (!carried.isKinematic)
            {
                carried.linearVelocity = holdVelocity + extraVelocity;
                carried.angularVelocity = Vector3.zero;
            }
            SetIgnoreCharacter(false);
            Forget();
        }

        private void Forget()
        {
            carried = null;
            carriedColliders = new Collider[0];
        }

        private void SetIgnoreCharacter(bool ignore)
        {
            if (character == null) return;
            foreach (Collider c in carriedColliders)
                if (c != null) Physics.IgnoreCollision(character, c, ignore);
        }

        private void EnsureHoldPoint(Camera view)
        {
            if (holdPoint != null) return;
            holdPoint = new GameObject("FpsHoldPoint").transform;
            holdPoint.SetParent(view.transform, false);
            holdPoint.localPosition = holdOffset;
        }

        private void OnDisable() => Drop(Vector3.zero);

        private void OnGUI()
        {
            if (fps == null || fps.InputBlocked || Cursor.lockState != CursorLockMode.Locked) return;
            string text = carried != null ? "Linksklick: Ablegen | Rechtsklick: Werfen"
                : target != null ? "Linksklick: Aufheben" : null;
            if (text != null)
                GUI.Box(new Rect((Screen.width - 400f) * 0.5f, Screen.height - 130f, 400f, 30f), text);
        }
    }
}

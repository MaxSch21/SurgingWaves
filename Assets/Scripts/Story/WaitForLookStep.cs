using UnityEngine;

namespace SurgingWaves.Story
{
    /// <summary>
    /// Task: finishes once the player's camera (HMD or FPS) has looked at a target for a while.
    /// Optionally the camera must also be inside a zone collider.
    /// </summary>
    public sealed class WaitForLookStep : StoryStep
    {
        [SerializeField] private Transform target;
        [SerializeField, Range(1f, 90f), Tooltip("Maximaler Winkel zwischen Blickrichtung und Ziel.")]
        private float maxAngle = 20f;
        [SerializeField, Min(0f), Tooltip("So lange muss der Spieler ununterbrochen hinschauen.")]
        private float holdTime = 0.5f;
        [SerializeField, Min(0f), Tooltip("0 = beliebige Entfernung.")]
        private float maxDistance;
        [SerializeField, Tooltip("Optional: Die Kamera muss sich in diesem Collider befinden.")]
        private Collider playerZone;
        [SerializeField, Tooltip("Optional. Ohne Zuweisung wird Camera.main verwendet (FPS oder VR).")]
        private Camera viewCamera;

        private float lookTime;

        protected override bool IsComplete => lookTime >= holdTime;

        protected override void OnBegin()
        {
            lookTime = 0f;
            if (target == null) Debug.LogWarning($"{name}: kein Ziel zugewiesen.", this);
        }

        protected override void OnTick()
        {
            lookTime = IsLooking() ? lookTime + Time.deltaTime : 0f;
        }

        private bool IsLooking()
        {
            Camera cam = viewCamera != null && viewCamera.isActiveAndEnabled ? viewCamera : Camera.main;
            if (cam == null || target == null) return false;

            Vector3 eye = cam.transform.position;
            if (playerZone != null && (playerZone.ClosestPoint(eye) - eye).sqrMagnitude > 0.0001f) return false;

            Vector3 toTarget = target.position - eye;
            if (maxDistance > 0f && toTarget.sqrMagnitude > maxDistance * maxDistance) return false;
            return Vector3.Angle(cam.transform.forward, toTarget) <= maxAngle;
        }

        private void OnDrawGizmosSelected()
        {
            if (target == null) return;
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(target.position, 0.5f);
        }
    }
}

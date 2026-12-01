using UnityEngine;

namespace SurgingWaves
{
    /// <summary>
    /// Supplies an additional shake offset (heave, pitch, roll) for BoatWaveMotion on the same object.
    /// BoatWaveMotion remains the only writer of the hull transform. Impacts decay over time; a continuous
    /// rumble can be added, e.g. while the creature passes under the boat.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-60)] // Before BoatWaveMotion (-50) reads the offset.
    public sealed class BoatShake : MonoBehaviour
    {
        [SerializeField, Min(0f), Tooltip("Height offset in metres at strength 1.")]
        private float maxHeave = 0.25f;
        [SerializeField, Range(0f, 30f), Tooltip("Pitch in degrees at strength 1.")]
        private float maxPitch = 4f;
        [SerializeField, Range(0f, 30f), Tooltip("Roll in degrees at strength 1.")]
        private float maxRoll = 8f;
        [SerializeField, Min(0.01f), Tooltip("Shake speed in cycles per second.")]
        private float frequency = 1.5f;
        [SerializeField, Min(0.01f), Tooltip("Impact() decay time in seconds.")]
        private float impactDuration = 2.5f;
        [SerializeField, Min(0f), Tooltip("Strength used by Impact() without parameter.")]
        private float defaultImpactStrength = 1f;

        private float impactStrength;
        private float continuousStrength;
        private float seed;

        public Vector3 PositionOffset { get; private set; }
        public Quaternion RotationOffset { get; private set; } = Quaternion.identity;

        private void Awake() => seed = Random.Range(0f, 100f);

        /// <summary>Single jolt that decays over the impact duration.</summary>
        public void Impact() => Shake(defaultImpactStrength);

        /// <summary>Single jolt with the given strength (1 = configured maxima).</summary>
        public void Shake(float strength) => impactStrength = Mathf.Max(impactStrength, strength);

        /// <summary>Continuous rumble until set back to 0.</summary>
        public void SetContinuousShake(float strength) => continuousStrength = Mathf.Max(0f, strength);

        public void StopAll()
        {
            impactStrength = 0f;
            continuousStrength = 0f;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt > 0f && impactStrength > 0f)
                impactStrength = Mathf.MoveTowards(impactStrength, 0f, dt / impactDuration * Mathf.Max(1f, impactStrength));

            float strength = impactStrength + continuousStrength;
            if (strength <= 0f)
            {
                PositionOffset = Vector3.zero;
                RotationOffset = Quaternion.identity;
                return;
            }

            float t = Time.time * frequency;
            PositionOffset = Vector3.up * (Noise(t, 0f) * maxHeave * strength);
            RotationOffset = Quaternion.Euler(Noise(t, 10f) * maxPitch * strength, 0f, Noise(t, 20f) * maxRoll * strength);
        }

        private float Noise(float t, float channel) => Mathf.PerlinNoise(t, seed + channel) * 2f - 1f;

        private void OnDisable() => StopAll();
    }
}

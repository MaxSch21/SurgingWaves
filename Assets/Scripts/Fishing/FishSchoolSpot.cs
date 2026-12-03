using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace SurgingWaves.Fishing
{
    /// <summary>
    /// One visible fish school on the sea, driven by FishSchoolPresenter: irregular bursts of splashes and foam,
    /// fish swimming just below the surface and the odd jumping fish. Detail depends on the distance to the boat.
    /// Empty effect slots are filled with simple placeholders at runtime.
    /// </summary>
    public sealed class FishSchoolSpot : MonoBehaviour
    {
        [Header("Activity")]
        [SerializeField, Tooltip("Calm phase between bursts (s).")] private Vector2 quietTime = new Vector2(3f, 9f);
        [SerializeField, Tooltip("Length of a burst of activity (s).")] private Vector2 burstTime = new Vector2(1.5f, 4f);
        [SerializeField, Min(0f), Tooltip("Splash events per second during a burst.")] private float eventsPerSecond = 2.5f;
        [SerializeField, Min(0f), Tooltip("Splash events per second in calm phases.")] private float calmEventsPerSecond = 0.15f;
        [SerializeField, Min(0.01f)] private float fadeInTime = 5f;
        [SerializeField, Min(0.01f)] private float fadeOutTime = 7f;

        [Header("Distance detail")]
        [SerializeField, Min(0f), Tooltip("Beyond this only occasional big splashes are shown.")]
        private float farDistance = 60f;
        [SerializeField, Min(0f), Tooltip("Within this, fish below the surface and jumping fish are shown.")]
        private float nearDistance = 40f;

        [Header("Effects (empty: placeholders)")]
        [SerializeField, Tooltip("Droplets, emitted per splash.")] private ParticleSystem splashParticles;
        [SerializeField, Tooltip("Flat foam patches, emitted per splash.")] private ParticleSystem foamParticles;
        [SerializeField, Tooltip("Optional: native HDRP water foam over the school area (needs a Water Decal material).")]
        private WaterDecal foamDecal;
        [SerializeField, Range(0f, 1f)] private float foamDecalStrength = 0.7f;
        [SerializeField] private Color placeholderColor = new Color(0.86f, 0.9f, 0.92f, 1f);
        [SerializeField, Min(1)] private int dropletsPerSplash = 14;

        [Header("Fish (visual model only, e.g. the FBX)")]
        [SerializeField] private GameObject fishModel;
        [SerializeField, Min(0.01f)] private float fishScale = 1f;
        [SerializeField, Tooltip("Rotation so that the model's nose points along +Z.")]
        private Vector3 fishRotationOffset;
        [SerializeField, Range(0, 20)] private int swimmingFish = 6;
        [SerializeField, Tooltip("Depth below the surface (m).")] private Vector2 swimDepth = new Vector2(0.35f, 0.9f);
        [SerializeField, Min(0f)] private float swimSpeed = 1.5f;
        [SerializeField, Range(0, 5)] private int jumpingFish = 2;
        [SerializeField, Range(0f, 1f), Tooltip("Share of near splash events that are a jumping fish.")]
        private float jumpChance = 0.3f;
        [SerializeField] private Vector2 jumpHeight = new Vector2(0.4f, 1.1f);
        [SerializeField] private Vector2 jumpLength = new Vector2(1f, 2.5f);

        [Header("Sound (optional)")]
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip[] splashClips = new AudioClip[0];
        [SerializeField, Range(0f, 1f)] private float splashVolume = 0.6f;

        private struct Jump { public Transform fish; public Vector3 from, to; public float t, duration, height; }

        private readonly List<Transform> swimmers = new List<Transform>();
        private readonly List<float> swimPhase = new List<float>();
        private readonly List<Transform> jumpers = new List<Transform>();
        private readonly List<Jump> jumps = new List<Jump>();
        private static Material dropletMaterial, foamMaterial;

        private WaterSurface water;
        private float radius = 12f;
        private float presence;
        private float distance;
        private bool fadingOut;
        private bool inBurst;
        private float phaseUntil;
        private float foamLevel;
        private bool setUp;

        public Vector2 VirtualPosition { get; private set; }
        public bool Finished => fadingOut && presence <= 0f && jumps.Count == 0;

        /// <summary>Starts a new school at the given virtual (radar) position.</summary>
        public void Begin(Vector2 virtualPosition, float schoolRadius, WaterSurface waterSurface, GameObject fallbackFishModel = null)
        {
            if (fishModel == null) fishModel = fallbackFishModel;
            Setup();
            VirtualPosition = virtualPosition;
            radius = Mathf.Max(0.5f, schoolRadius);
            water = waterSurface;
            presence = 0f;
            foamLevel = 0f;
            fadingOut = false;
            inBurst = false;
            phaseUntil = Time.time + Random.Range(0f, quietTime.y);
            for (int i = 0; i < swimPhase.Count; ++i) swimPhase[i] = Random.Range(0f, 100f);
            if (foamDecal != null) foamDecal.regionSize = Vector2.one * radius * 2.4f;
        }

        /// <summary>Ends the school: optionally a last short burst, then everything fades.</summary>
        public void FadeOut(bool lastBurst = true)
        {
            if (fadingOut) return;
            fadingOut = true;
            if (!lastBurst) return;
            inBurst = true;
            phaseUntil = Time.time + 2f;
        }

        public void Tick(Vector3 worldPosition, float boatDistance, bool visible, float dt)
        {
            // The spot keeps the pivot height; effects are placed on the water surface themselves.
            transform.SetPositionAndRotation(worldPosition, Quaternion.identity);
            distance = boatDistance;
            float target = !fadingOut && visible ? 1f : 0f;
            presence = Mathf.MoveTowards(presence, target, dt / (target > presence ? fadeInTime : fadeOutTime));

            if (Time.time >= phaseUntil)
            {
                inBurst = !inBurst;
                phaseUntil = Time.time + RandomIn(inBurst ? burstTime : quietTime);
            }

            float rate = (inBurst ? eventsPerSecond : calmEventsPerSecond) * presence;
            if (distance > farDistance) rate *= 0.35f;
            if (Random.value < rate * dt) SplashEvent();

            UpdateFoamDecal(dt);
            UpdateSwimmers(dt);
            UpdateJumps(dt);
        }

        // ---------- Events ----------

        private void SplashEvent()
        {
            Vector3 point = RandomPointInSchool();
            bool near = distance <= nearDistance;
            if (near && jumpers.Count > 0 && Random.value < jumpChance && StartJump(point)) return;
            float size = distance > farDistance ? Random.Range(1.1f, 1.6f) : Random.Range(0.5f, 1.2f);
            Splash(point, size);
        }

        private void Splash(Vector3 point, float size)
        {
            point.y = WaterHeight(point);
            if (splashParticles != null)
            {
                var emit = new ParticleSystem.EmitParams { position = EmitPosition(splashParticles, point), applyShapeToPosition = false };
                int count = Mathf.Max(1, Mathf.RoundToInt(dropletsPerSplash * size));
                for (int i = 0; i < count; ++i)
                {
                    Vector2 side = Random.insideUnitCircle * 0.9f;
                    emit.velocity = new Vector3(side.x, Random.Range(1.6f, 3.2f), side.y) * size;
                    emit.startSize = Random.Range(0.06f, 0.16f) * size;
                    emit.startLifetime = Random.Range(0.5f, 0.9f);
                    splashParticles.Emit(emit, 1);
                }
            }
            if (foamParticles != null)
            {
                var emit = new ParticleSystem.EmitParams
                {
                    position = EmitPosition(foamParticles, point + Vector3.up * 0.06f),
                    applyShapeToPosition = false,
                    velocity = Vector3.zero,
                    startSize = Random.Range(0.9f, 1.8f) * size,
                    startLifetime = Random.Range(1.2f, 2f),
                    rotation = Random.Range(0f, 360f)
                };
                foamParticles.Emit(emit, 1);
            }
            foamLevel = Mathf.Min(1f, foamLevel + 0.25f * size);
            PlaySplashSound(size);
        }

        private bool StartJump(Vector3 from)
        {
            Transform fish = jumpers.Find(j => !j.gameObject.activeSelf);
            if (fish == null) return false;
            Vector2 direction = Random.insideUnitCircle.normalized;
            Vector3 to = from + new Vector3(direction.x, 0f, direction.y) * RandomIn(jumpLength);
            from.y = WaterHeight(from);
            to.y = WaterHeight(to);
            fish.gameObject.SetActive(true);
            jumps.Add(new Jump
            {
                fish = fish, from = from, to = to, t = 0f,
                height = RandomIn(jumpHeight), duration = Random.Range(0.55f, 0.85f)
            });
            Splash(from, 0.6f);
            return true;
        }

        // ---------- Continuous parts ----------

        private void UpdateFoamDecal(float dt)
        {
            float target = inBurst ? 1f : 0.35f;
            foamLevel = Mathf.MoveTowards(foamLevel, target, dt * 0.25f);
            if (foamDecal == null) return;
            foamDecal.surfaceFoamDimmer = foamLevel * presence * foamDecalStrength;
            foamDecal.deepFoamDimmer = foamDecal.surfaceFoamDimmer * 0.5f;
        }

        private void UpdateSwimmers(float dt)
        {
            bool show = distance <= nearDistance && presence > 0.01f;
            float time = Time.time;
            for (int i = 0; i < swimmers.Count; ++i)
            {
                Transform fish = swimmers[i];
                if (fish.gameObject.activeSelf != show) fish.gameObject.SetActive(show);
                if (!show) continue;
                // A loose group that wanders around the school centre; each fish circles the group.
                float phase = swimPhase[i];
                Vector3 group = new Vector3(Mathf.Sin(time * 0.05f + phase * 0.01f), 0f, Mathf.Sin(time * 0.037f + 1.3f)) * radius * 0.4f;
                float orbit = 1.2f + (i % 3) * 0.7f;
                float angle = time * swimSpeed / orbit + phase;
                Vector3 local = group + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * orbit;
                Vector3 position = transform.position + local;
                // Fading schools sink away instead of popping out of view.
                float depth = Mathf.Lerp(3f, Mathf.Lerp(swimDepth.x, swimDepth.y, (i * 0.37f) % 1f), presence);
                position.y = WaterHeight(position) - depth;
                Vector3 forward = new Vector3(-Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                fish.SetPositionAndRotation(position, Quaternion.LookRotation(forward) * Quaternion.Euler(fishRotationOffset));
            }
        }

        private void UpdateJumps(float dt)
        {
            for (int i = jumps.Count - 1; i >= 0; --i)
            {
                Jump jump = jumps[i];
                jump.t += dt / jump.duration;
                if (jump.t >= 1f)
                {
                    jump.fish.gameObject.SetActive(false);
                    jumps.RemoveAt(i);
                    Splash(jump.to, 0.7f);
                    continue;
                }
                Vector3 position = JumpPoint(jump, jump.t);
                Vector3 ahead = JumpPoint(jump, Mathf.Min(1f, jump.t + 0.02f)) - position;
                if (ahead.sqrMagnitude > 0.000001f)
                    jump.fish.SetPositionAndRotation(position, Quaternion.LookRotation(ahead) * Quaternion.Euler(fishRotationOffset));
                jumps[i] = jump;
            }
        }

        private static Vector3 JumpPoint(Jump jump, float t) =>
            Vector3.Lerp(jump.from, jump.to, t) + Vector3.up * (4f * jump.height * t * (1f - t));

        // ---------- Helpers ----------

        private Vector3 RandomPointInSchool()
        {
            // Linear radius: more activity in the middle, thinning towards the edge.
            Vector2 offset = Random.insideUnitCircle.normalized * (Random.value * radius);
            return transform.position + new Vector3(offset.x, 0f, offset.y);
        }

        private float WaterHeight(Vector3 point)
        {
            if (water == null) return point.y;
            var search = new WaterSearchParameters
            {
                targetPositionWS = point,
                startPositionWS = point,
                error = 0.02f,
                maxIterations = 6,
                includeDeformation = true
            };
            if (!water.ProjectPointOnWaterSurface(search, out WaterSearchResult result)) return point.y;
            float height = result.projectedPositionWS.y;
            return float.IsNaN(height) || float.IsInfinity(height) ? point.y : height;
        }

        private void PlaySplashSound(float size)
        {
            if (splashClips == null || splashClips.Length == 0) return;
            if (audioSource == null)
            {
                audioSource = gameObject.AddComponent<AudioSource>();
                audioSource.playOnAwake = false;
                audioSource.spatialBlend = 1f;
                audioSource.rolloffMode = AudioRolloffMode.Linear;
                audioSource.minDistance = 5f;
                audioSource.maxDistance = 90f;
            }
            AudioClip clip = splashClips[Random.Range(0, splashClips.Length)];
            if (clip == null) return;
            audioSource.pitch = Random.Range(0.85f, 1.15f);
            audioSource.PlayOneShot(clip, splashVolume * Mathf.Clamp01(size) * presence);
        }

        private static Vector3 EmitPosition(ParticleSystem particles, Vector3 worldPoint) =>
            particles.main.simulationSpace == ParticleSystemSimulationSpace.World
                ? worldPoint : particles.transform.InverseTransformPoint(worldPoint);

        private static float RandomIn(Vector2 range) => Random.Range(Mathf.Min(range.x, range.y), Mathf.Max(range.x, range.y));

        // ---------- Setup and placeholders ----------

        private void Setup()
        {
            if (setUp) return;
            setUp = true;
            if (splashParticles == null) splashParticles = CreateParticles("Splash (Placeholder)", false, ref dropletMaterial, SoftCircle(32, 1.5f));
            if (foamParticles == null) foamParticles = CreateParticles("Foam (Placeholder)", true, ref foamMaterial, FoamBlob(64));
            if (fishModel == null) return;
            for (int i = 0; i < swimmingFish; ++i)
            {
                swimmers.Add(CreateFish($"Swimming Fish {i}"));
                swimPhase.Add(Random.Range(0f, 100f));
            }
            for (int i = 0; i < jumpingFish; ++i) jumpers.Add(CreateFish($"Jumping Fish {i}"));
        }

        private Transform CreateFish(string fishName)
        {
            GameObject fish = Instantiate(fishModel, transform);
            fish.name = fishName;
            fish.transform.localScale = Vector3.one * fishScale;
            foreach (Collider c in fish.GetComponentsInChildren<Collider>()) c.enabled = false;
            fish.SetActive(false);
            return fish.transform;
        }

        private ParticleSystem CreateParticles(string objectName, bool foam, ref Material material, Texture2D texture)
        {
            var go = new GameObject(objectName);
            go.transform.SetParent(transform, false);
            var particles = go.AddComponent<ParticleSystem>();
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = particles.main;
            main.playOnAwake = false;
            main.loop = true; // keeps simulating the manually emitted particles
            main.maxParticles = foam ? 60 : 400;
            // Local space: the particles travel with the sea when the boat moves. Emit positions are local.
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.gravityModifier = foam ? 0f : 1f;
            main.startColor = placeholderColor;
            var emission = particles.emission;
            emission.enabled = false;
            var shape = particles.shape;
            shape.enabled = false;

            // HDRP/Lit ignores vertex colour, so particles shrink away instead of fading.
            var sizeOverLifetime = particles.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, foam
                ? new AnimationCurve(new Keyframe(0f, 0.5f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0f))
                : new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.25f)));

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = foam ? ParticleSystemRenderMode.HorizontalBillboard : ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (material == null) material = CreatePlaceholderMaterial(texture, foam);
            if (material != null) renderer.sharedMaterial = material;
            particles.Play();
            return particles;
        }

        private Material CreatePlaceholderMaterial(Texture2D texture, bool foam)
        {
            Shader shader = Shader.Find("HDRP/Lit");
            if (shader == null)
            {
                Debug.LogWarning($"{name}: HDRP/Lit not found, placeholder particles have no material.", this);
                return null;
            }
            var material = new Material(shader) { name = foam ? "FishSchool Foam (Placeholder)" : "FishSchool Droplet (Placeholder)" };
            material.SetColor("_BaseColor", placeholderColor);
            material.SetTexture("_BaseColorMap", texture);
            material.SetFloat("_Smoothness", foam ? 0.3f : 0.75f);
            HDMaterial.SetSurfaceType(material, true);
            HDMaterial.ValidateMaterial(material);
            return material;
        }

        private static Texture2D SoftCircle(int size, float hardness)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; ++y)
            for (int x = 0; x < size; ++x)
            {
                float r = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude / (size * 0.5f);
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Pow(Mathf.Clamp01(1f - r), hardness)));
            }
            texture.Apply();
            return texture;
        }

        private static Texture2D FoamBlob(int size)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; ++y)
            for (int x = 0; x < size; ++x)
            {
                float r = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude / (size * 0.5f);
                float noise = Mathf.PerlinNoise(x * 0.18f, y * 0.18f) * 0.6f + Mathf.PerlinNoise(x * 0.5f + 7f, y * 0.5f) * 0.4f;
                float alpha = Mathf.Clamp01((noise - 0.35f) * 2.2f) * Mathf.SmoothStep(1f, 0f, r);
                texture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha * 0.85f));
            }
            texture.Apply();
            return texture;
        }
    }
}

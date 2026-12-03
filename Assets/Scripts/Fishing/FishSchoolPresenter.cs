using System.Collections.Generic;
using SurgingWaves.Radar;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace SurgingWaves.Fishing
{
    /// <summary>
    /// Shows the radar fish schools in the real sea: one FishSchoolSpot per fish contact, placed where the
    /// contact lies on the moved/turned water. Relocated contacts fade out at the old place and in at the new one.
    /// </summary>
    public sealed class FishSchoolPresenter : MonoBehaviour
    {
        [Header("References (empty: found in the scene)")]
        [SerializeField] private RadarContactManager contacts;
        [SerializeField] private RadarNavigation navigation;
        [SerializeField] private WaterSurface water;
        [SerializeField, Tooltip("Optional prefab with a FishSchoolSpot. Empty: spots with placeholder effects are created.")]
        private FishSchoolSpot spotPrefab;
        [SerializeField, Tooltip("Fish model (visual only, e.g. the FBX) for spots that have none of their own.")]
        private GameObject fishModel;

        [Header("Behaviour")]
        [SerializeField, Min(1f), Tooltip("Schools only exist (effects, movement, water queries) within this distance to the boat.")]
        private float activationDistance = 70f;
        [SerializeField, Min(0f), Tooltip("Extra distance before an active school is switched off again (prevents flickering at the border).")]
        private float deactivationMargin = 10f;
        [SerializeField, Min(1f), Tooltip("A contact that moves further than this in one frame was relocated.")]
        private float relocateThreshold = 15f;

        private readonly Dictionary<RadarContact, FishSchoolSpot> spots = new Dictionary<RadarContact, FishSchoolSpot>();
        private readonly List<FishSchoolSpot> fading = new List<FishSchoolSpot>();
        private readonly List<FishSchoolSpot> pool = new List<FishSchoolSpot>();

        private void Awake()
        {
            if (contacts == null) contacts = FindFirstObjectByType<RadarContactManager>();
            if (navigation == null) navigation = contacts != null && contacts.navigation != null
                ? contacts.navigation : FindFirstObjectByType<RadarNavigation>();
            if (water == null) water = FindFirstObjectByType<WaterSurface>();
        }

        private void LateUpdate()
        {
            if (contacts == null || navigation == null) return;
            float dt = Time.deltaTime;
            float radius = contacts.settings != null ? contacts.settings.fishSchoolRadius : 12f;

            foreach (RadarContact contact in contacts.Contacts)
            {
                if (contact.Type != RadarContactType.Fish) continue;
                spots.TryGetValue(contact, out FishSchoolSpot spot);
                // Distance in virtual space equals the horizontal distance to the boat in the scene.
                float distance = Vector2.Distance(navigation.Position, contact.Position);
                bool relocated = spot != null &&
                    (spot.VirtualPosition - contact.Position).sqrMagnitude > relocateThreshold * relocateThreshold;
                bool outOfRange = spot != null && distance > activationDistance + deactivationMargin;
                if (spot != null && (!contact.Active || relocated || outOfRange))
                {
                    // Relocated after a catch: short last burst. Left behind or gone: just fade.
                    spot.FadeOut(relocated && distance <= activationDistance);
                    fading.Add(spot);
                    spots.Remove(contact);
                    spot = null;
                }
                if (spot == null && contact.Active && distance <= activationDistance)
                {
                    spot = GetSpot();
                    spot.Begin(contact.Position, radius, water, fishModel);
                    spots.Add(contact, spot);
                }
                if (spot != null) Present(spot, dt);
            }

            for (int i = fading.Count - 1; i >= 0; --i)
            {
                FishSchoolSpot spot = fading[i];
                Present(spot, dt);
                if (!spot.Finished) continue;
                spot.gameObject.SetActive(false);
                fading.RemoveAt(i);
                pool.Add(spot);
            }
        }

        private void Present(FishSchoolSpot spot, float dt)
        {
            Vector3 world = navigation.VirtualToWorld(spot.VirtualPosition);
            Vector3 offset = world - navigation.Pivot;
            offset.y = 0f;
            float distance = offset.magnitude;
            spot.Tick(world, distance, true, dt);
        }

        private FishSchoolSpot GetSpot()
        {
            FishSchoolSpot spot;
            if (pool.Count > 0)
            {
                spot = pool[pool.Count - 1];
                pool.RemoveAt(pool.Count - 1);
            }
            else if (spotPrefab != null) spot = Instantiate(spotPrefab, transform);
            else
            {
                var go = new GameObject("FishSchoolSpot");
                go.transform.SetParent(transform, false);
                spot = go.AddComponent<FishSchoolSpot>();
            }
            spot.gameObject.SetActive(true);
            return spot;
        }
    }
}

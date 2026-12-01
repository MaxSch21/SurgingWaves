using SurgingWaves.Fish;
using SurgingWaves.FishCrane;
using SurgingWaves.Radar;
using SurgingWaves.Story;
using UnityEngine;
using UnityEngine.Events;

namespace SurgingWaves.Fishing
{
    /// <summary>
    /// Decides the catch when the crane hauls the net and drops it onto the deck when the net is lowered inboard.
    /// The more hauls, the fewer fish and the more trash (configured by curves).
    /// </summary>
    public sealed class FishingCatch : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private FishCraneController crane;
        [SerializeField] private RadarContactManager contacts;
        [SerializeField] private RadarNavigation navigation;
        [SerializeField, Tooltip("Optional: story counters for hauls, fish and trash.")]
        private StoryCounters counters;

        [Header("Fish school")]
        [SerializeField, Tooltip("Off: every haul catches something, regardless of the radar.")]
        private bool requireFishSchool = true;
        [SerializeField, Min(0f), Tooltip("Max. distance in metres from the boat to a fish contact.")]
        private float schoolDistance = 10f;
        [SerializeField, Min(0f), Tooltip("Boat must be slower than this (m/s) when the net is hauled.")]
        private float maxBoatSpeed = 0.5f;

        [Header("Amount per haul (X = haul number, 0 = first)")]
        [SerializeField] private AnimationCurve fishPerHaul = new AnimationCurve(new Keyframe(0f, 5f), new Keyframe(8f, 1f));
        [SerializeField] private AnimationCurve trashPerHaul = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(2f, 1f), new Keyframe(8f, 5f));
        [SerializeField, Min(1)] private int maxItems = 12;

        [Header("Prefabs")]
        [SerializeField] private GameObject[] fishPrefabs = new GameObject[0];
        [SerializeField, Tooltip("Empty: small placeholder cubes are used.")]
        private GameObject[] trashPrefabs = new GameObject[0];
        [SerializeField] private bool fishAlive = true;

        [Header("Drop on deck")]
        [SerializeField, Tooltip("Centre of the drop area, e.g. a child of the net.")]
        private Transform dropPoint;
        [SerializeField, Min(0f)] private float dropRadius = 0.4f;
        [SerializeField, Min(0f), Tooltip("Height offset between stacked layers of items.")]
        private float layerHeight = 0.15f;
        [SerializeField, Min(1)] private int itemsPerLayer = 4;
        [SerializeField, Tooltip("Optional: shown while the net carries a catch.")]
        private GameObject fullNetVisual;

        [Header("Counter names")]
        [SerializeField] private string haulsCounter = "hauls";
        [SerializeField] private string fishCaughtCounter = "fishCaught";
        [SerializeField] private string trashCaughtCounter = "trashCaught";

        [Header("Events")]
        public UnityEvent onCatchHauled = new UnityEvent();
        public UnityEvent onTrashCaught = new UnityEvent();
        public UnityEvent onEmptyHaul = new UnityEvent();
        public UnityEvent onCatchLanded = new UnityEvent();

        private int pendingFish;
        private int pendingTrash;

        public int HaulCount { get; private set; }
        public bool NetIsFull => pendingFish + pendingTrash > 0;

        private void OnEnable()
        {
            if (crane == null) return;
            crane.onNetHauled.AddListener(HandleNetHauled);
            crane.onNetOnDeck.AddListener(HandleNetOnDeck);
        }

        private void OnDisable()
        {
            if (crane == null) return;
            crane.onNetHauled.RemoveListener(HandleNetHauled);
            crane.onNetOnDeck.RemoveListener(HandleNetOnDeck);
        }

        private bool AtFishSchool()
        {
            if (!requireFishSchool) return true;
            if (contacts == null || !contacts.IsFishWithin(schoolDistance)) return false;
            return navigation == null || navigation.CurrentSpeed <= maxBoatSpeed;
        }

        private void HandleNetHauled()
        {
            if (!AtFishSchool())
            {
                pendingFish = pendingTrash = 0;
                onEmptyHaul.Invoke();
                return;
            }

            pendingTrash = Mathf.Clamp(Mathf.RoundToInt(trashPerHaul.Evaluate(HaulCount)), 0, maxItems);
            pendingFish = Mathf.Clamp(Mathf.RoundToInt(fishPerHaul.Evaluate(HaulCount)), 0, maxItems - pendingTrash);
            HaulCount++;
            if (contacts != null) contacts.ReleaseReachedFish();

            if (counters != null)
            {
                counters.Increment(haulsCounter);
                counters.Add(fishCaughtCounter, pendingFish);
                counters.Add(trashCaughtCounter, pendingTrash);
            }
            if (fullNetVisual != null) fullNetVisual.SetActive(NetIsFull);

            onCatchHauled.Invoke();
            if (pendingTrash > 0) onTrashCaught.Invoke();
        }

        private void HandleNetOnDeck()
        {
            if (!NetIsFull) return;
            int total = pendingFish + pendingTrash;
            for (int i = 0; i < total; i++)
                Spawn(i < pendingFish ? CatchType.Fish : CatchType.Trash, i);

            pendingFish = pendingTrash = 0;
            if (fullNetVisual != null) fullNetVisual.SetActive(false);
            onCatchLanded.Invoke();
        }

        private void Spawn(CatchType type, int index)
        {
            Transform origin = dropPoint != null ? dropPoint : transform;
            Vector2 disc = Random.insideUnitCircle * dropRadius;
            Vector3 position = origin.position + new Vector3(disc.x, layerHeight * (index / itemsPerLayer), disc.y);
            Quaternion rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);

            GameObject[] prefabs = type == CatchType.Fish ? fishPrefabs : trashPrefabs;
            GameObject prefab = prefabs != null && prefabs.Length > 0 ? prefabs[Random.Range(0, prefabs.Length)] : null;
            GameObject item;
            if (prefab != null) item = Instantiate(prefab, position, rotation);
            else if (type == CatchType.Trash) item = CreateTrashPlaceholder(position, rotation);
            else
            {
                Debug.LogWarning($"{name}: no fish prefab assigned.", this);
                return;
            }

            CatchItem catchItem = item.GetComponent<CatchItem>();
            if (catchItem == null) catchItem = item.AddComponent<CatchItem>();
            catchItem.Type = type;

            if (type == CatchType.Fish && item.TryGetComponent(out FishBodySimulation fish))
                fish.State = fishAlive ? FishBodySimulation.LifeState.Alive : FishBodySimulation.LifeState.Dead;
        }

        private static GameObject CreateTrashPlaceholder(Vector3 position, Quaternion rotation)
        {
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Trash (Placeholder)";
            cube.transform.SetPositionAndRotation(position, rotation);
            cube.transform.localScale = new Vector3(0.2f, 0.1f, 0.15f);
            cube.AddComponent<Rigidbody>().mass = 0.3f;
            return cube;
        }

        private void OnDrawGizmosSelected()
        {
            Transform origin = dropPoint != null ? dropPoint : transform;
            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(origin.position, dropRadius);
        }
    }
}

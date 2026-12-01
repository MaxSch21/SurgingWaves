using SurgingWaves.Fish;
using SurgingWaves.Story;
using UnityEngine;
using UnityEngine.Events;

namespace SurgingWaves.Fishing
{
    /// <summary>
    /// Trigger volume at the hold hatch. Caught fish entering it are stored and counted;
    /// trash is ignored unless accepted.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public sealed class FishHatch : MonoBehaviour
    {
        [SerializeField, Tooltip("Optional: story counters for deposited items.")]
        private StoryCounters counters;
        [SerializeField] private string fishCounter = "fishDeposited";
        [SerializeField] private bool acceptTrash;
        [SerializeField] private string trashCounter = "trashDeposited";

        public UnityEvent onFishDeposited = new UnityEvent();
        public UnityEvent onTrashDeposited = new UnityEvent();

        /// <summary>Fish currently in the hold (e.g. for the seagull to steal).</summary>
        public int StoredFish { get; private set; }

        private void Reset() => GetComponent<Collider>().isTrigger = true;

        private void OnTriggerEnter(Collider other)
        {
            CatchItem item = other.GetComponentInParent<CatchItem>();
            if (item == null)
            {
                // Fish placed directly in the scene (not spawned by FishingCatch) count as fish as well.
                FishBodySimulation fish = other.GetComponentInParent<FishBodySimulation>();
                if (fish == null) return;
                item = fish.gameObject.AddComponent<CatchItem>();
                item.Type = CatchType.Fish;
            }
            if (item.Consumed) return;
            if (item.Type == CatchType.Trash && !acceptTrash) return;

            item.Consumed = true;
            Destroy(item.gameObject);

            if (item.Type == CatchType.Fish)
            {
                StoredFish++;
                if (counters != null) counters.Increment(fishCounter);
                onFishDeposited.Invoke();
            }
            else
            {
                if (counters != null) counters.Increment(trashCounter);
                onTrashDeposited.Invoke();
            }
        }

        /// <summary>Removes one stored fish. Returns false if the hold is empty.</summary>
        public bool TakeFish()
        {
            if (StoredFish <= 0) return false;
            StoredFish--;
            return true;
        }
    }
}

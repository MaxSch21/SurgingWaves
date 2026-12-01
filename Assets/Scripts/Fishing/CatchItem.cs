using UnityEngine;

namespace SurgingWaves.Fishing
{
    public enum CatchType { Fish, Trash }

    /// <summary>Marks a caught object. Added automatically by FishingCatch if the prefab lacks it.</summary>
    public sealed class CatchItem : MonoBehaviour
    {
        [SerializeField] private CatchType type;

        public CatchType Type { get => type; set => type = value; }
        /// <summary>Set once the item has been taken by a hatch, so it is only counted once.</summary>
        public bool Consumed { get; set; }
    }
}

using UnityEngine;

namespace SurgingWaves.Story
{
    /// <summary>Task: waits until a StoryCounters value meets a condition.</summary>
    public sealed class WaitForCounterStep : StoryStep
    {
        private enum Comparison { AtLeast, AtMost, Equal }

        [SerializeField, Tooltip("Optional. Ohne Zuweisung werden die Counters des StoryDirector verwendet.")]
        private StoryCounters counters;
        [SerializeField] private string counterName = "fishDeposited";
        [SerializeField] private Comparison comparison = Comparison.AtLeast;
        [SerializeField] private int value = 3;
        [SerializeField, Tooltip("Zählt ab dem Wert beim Start des Steps, z. B. '3 weitere Fische'.")]
        private bool relativeToStepStart;

        private int startValue;

        private StoryCounters Counters => counters != null ? counters : Director != null ? Director.Counters : null;

        protected override void OnBegin()
        {
            startValue = Counters != null ? Counters.Get(counterName) : 0;
            if (Counters == null) Debug.LogWarning($"{name}: keine StoryCounters gefunden.", this);
        }

        protected override bool IsComplete
        {
            get
            {
                if (Counters == null) return false;
                int current = Counters.Get(counterName) - (relativeToStepStart ? startValue : 0);
                switch (comparison)
                {
                    case Comparison.AtMost: return current <= value;
                    case Comparison.Equal: return current == value;
                    default: return current >= value;
                }
            }
        }
    }
}

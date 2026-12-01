using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace SurgingWaves.Story
{
    /// <summary>Named integer counters for story progress, e.g. fishDeposited, trashCaught.</summary>
    public sealed class StoryCounters : MonoBehaviour
    {
        [Serializable]
        private sealed class Counter
        {
            public string name;
            public int value;
        }

        [Serializable]
        public sealed class CounterChangedEvent : UnityEvent<string, int> { }

        [SerializeField, Tooltip("Startwerte. Unbekannte Namen werden zur Laufzeit automatisch angelegt.")]
        private List<Counter> counters = new List<Counter>();
        [SerializeField, Tooltip("Debug: Zähler für das Kontextmenü 'Increment Debug Counter'.")]
        private string debugCounter = "fishDeposited";

        public CounterChangedEvent onCounterChanged = new CounterChangedEvent();

        public int Get(string counterName)
        {
            Counter counter = Find(counterName, false);
            return counter != null ? counter.value : 0;
        }

        public void Set(string counterName, int value)
        {
            Counter counter = Find(counterName, true);
            if (counter == null || counter.value == value) return;
            counter.value = value;
            onCounterChanged.Invoke(counter.name, value);
        }

        public void Add(string counterName, int amount) => Set(counterName, Get(counterName) + amount);

        // Single-argument methods so they can be called directly from UnityEvents in the Inspector.
        public void Increment(string counterName) => Add(counterName, 1);
        public void Decrement(string counterName) => Add(counterName, -1);
        public void ResetCounter(string counterName) => Set(counterName, 0);

        [ContextMenu("Increment Debug Counter")]
        private void IncrementDebugCounter() => Increment(debugCounter);

        private Counter Find(string counterName, bool create)
        {
            if (string.IsNullOrEmpty(counterName)) return null;
            foreach (Counter counter in counters)
                if (counter.name == counterName) return counter;
            if (!create) return null;
            var added = new Counter { name = counterName };
            counters.Add(added);
            return added;
        }
    }
}

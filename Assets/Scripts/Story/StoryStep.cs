using UnityEngine;
using UnityEngine.Events;

namespace SurgingWaves.Story
{
    /// <summary>Base for all story steps. Steps are run one after another by a StoryDirector.</summary>
    public abstract class StoryStep : MonoBehaviour
    {
        [SerializeField, TextArea(1, 3), Tooltip("Notiz für den Inspector, ohne Funktion.")]
        private string note;
        [SerializeField, Min(0f), Tooltip("Der Step endet frühestens nach dieser Zeit in Sekunden.")]
        private float minDuration;
        [SerializeField, Min(0f), Tooltip("Fallback: Der Step endet spätestens nach dieser Zeit. 0 = kein Timeout.")]
        private float timeout;

        public UnityEvent onBegin = new UnityEvent();
        public UnityEvent onComplete = new UnityEvent();

        private float startTime;

        public StoryDirector Director { get; private set; }
        public bool IsRunning { get; private set; }
        public float Elapsed => IsRunning ? Time.time - startTime : 0f;

        /// <summary>True when the step's own condition is fulfilled.</summary>
        protected abstract bool IsComplete { get; }

        protected virtual void OnBegin() { }
        protected virtual void OnTick() { }
        protected virtual void OnEnd(bool skipped) { }

        internal void Begin(StoryDirector director)
        {
            Director = director;
            startTime = Time.time;
            IsRunning = true;
            OnBegin();
            onBegin.Invoke();
        }

        /// <summary>Returns true when the step has finished.</summary>
        internal bool Tick()
        {
            OnTick();
            if (Elapsed < minDuration) return false;
            return IsComplete || (timeout > 0f && Elapsed >= timeout);
        }

        internal void End(bool skipped)
        {
            IsRunning = false;
            OnEnd(skipped);
            onComplete.Invoke();
        }
    }
}

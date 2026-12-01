using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace SurgingWaves.Story
{
    /// <summary>
    /// Runs the StoryStep components of its active direct children in hierarchy order.
    /// Deactivate a child to leave its step out of the sequence.
    /// </summary>
    public sealed class StoryDirector : MonoBehaviour
    {
        [SerializeField] private bool playOnStart = true;
        [SerializeField, Min(0), Tooltip("Debug: Der Ablauf beginnt bei diesem Step-Index.")]
        private int startAtStep;
        [SerializeField, Tooltip("Optional. Ohne Zuweisung werden die StoryCounters an diesem Objekt verwendet.")]
        private StoryCounters counters;
        [SerializeField, Tooltip("Nur Anzeige: aktueller Step.")]
        private string currentStep = "-";

        public UnityEvent onStoryFinished = new UnityEvent();

        private const int MaxStepsPerFrame = 32;
        private readonly List<StoryStep> steps = new List<StoryStep>();
        private int index = -1;
        private bool running;

        public StoryCounters Counters => counters != null ? counters : counters = GetComponent<StoryCounters>();
        public StoryStep CurrentStep => running && index >= 0 && index < steps.Count ? steps[index] : null;
        public int CurrentIndex => running ? index : -1;
        public bool IsRunning => running;
        /// <summary>Steps of the current run (collected on Play, or on first access before that).</summary>
        public IReadOnlyList<StoryStep> Steps
        {
            get
            {
                if (steps.Count == 0 && !running) CollectSteps();
                return steps;
            }
        }

        private void Start()
        {
            if (playOnStart) Play();
        }

        private void Update()
        {
            // Instant steps (e.g. EventStep) may finish in the same frame, so loop with a safety limit.
            for (int i = 0; i < MaxStepsPerFrame && running; i++)
            {
                StoryStep step = CurrentStep;
                if (step == null || !step.Tick()) break;
                step.End(false);
                Advance();
            }
        }

        public void Play()
        {
            StoryStep active = CurrentStep;
            if (active != null) active.End(true);
            CollectSteps();
            StartAt(startAtStep);
        }

        /// <summary>
        /// Debug: continues the story at the given step. With fastForward, the steps in between are begun and
        /// skipped one after another, so their events (e.g. seagull arrives) still happen. Jumping back cannot
        /// undo earlier events; it simply starts again at that step.
        /// </summary>
        public void JumpTo(int target, bool fastForward)
        {
            if (!Application.isPlaying) return;
            if (steps.Count == 0) CollectSteps();
            target = Mathf.Clamp(target, 0, steps.Count);
            if (fastForward && running && target > index)
            {
                while (running && index < target) SkipStep();
                return;
            }
            StoryStep active = CurrentStep;
            if (active != null) active.End(true);
            StartAt(target);
        }

        private void CollectSteps()
        {
            steps.Clear();
            foreach (Transform child in transform)
            {
                if (!child.gameObject.activeSelf) continue;
                StoryStep step = child.GetComponent<StoryStep>();
                if (step != null) steps.Add(step);
            }
        }

        private void StartAt(int stepIndex)
        {
            running = true;
            index = Mathf.Clamp(stepIndex, 0, steps.Count) - 1;
            Advance();
        }

        private void Advance()
        {
            index++;
            if (index >= steps.Count)
            {
                running = false;
                currentStep = "Fertig";
                onStoryFinished.Invoke();
                return;
            }

            StoryStep step = steps[index];
            currentStep = $"{index}: {step.name}";
            step.Begin(this);
        }

        [ContextMenu("Skip Step")]
        public void SkipStep()
        {
            StoryStep step = CurrentStep;
            if (step == null) return;
            step.End(true);
            Advance();
        }

        [ContextMenu("Restart")]
        public void Restart()
        {
            if (Application.isPlaying) Play();
        }
    }
}

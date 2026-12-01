using UnityEngine;
using UnityEngine.Playables;

namespace SurgingWaves.Story
{
    /// <summary>Happening: plays a Timeline via its PlayableDirector, optionally waiting until it ends.</summary>
    public sealed class TimelineStep : StoryStep
    {
        [SerializeField, Tooltip("PlayableDirector mit 'Play On Awake' aus.")]
        private PlayableDirector timeline;
        [SerializeField, Tooltip("Aus: Der Ablauf geht sofort weiter, während die Timeline läuft.")]
        private bool waitForEnd = true;

        protected override bool IsComplete
        {
            get
            {
                if (!waitForEnd || timeline == null) return true;
                if (timeline.state != PlayState.Playing) return true;
                // With wrap mode 'Hold' the director keeps playing at the end, so check the time as well.
                return timeline.extrapolationMode == DirectorWrapMode.Hold && timeline.time >= timeline.duration;
            }
        }

        protected override void OnBegin()
        {
            if (timeline == null)
            {
                Debug.LogWarning($"{name}: kein PlayableDirector zugewiesen.", this);
                return;
            }
            timeline.time = 0d;
            timeline.Play();
        }

        protected override void OnEnd(bool skipped)
        {
            // When skipping, jump to the final state so objects end up where the Timeline leaves them.
            if (!skipped || !waitForEnd || timeline == null || timeline.state != PlayState.Playing) return;
            timeline.time = timeline.duration;
            timeline.Evaluate();
            if (timeline.extrapolationMode != DirectorWrapMode.Hold) timeline.Stop();
        }
    }
}

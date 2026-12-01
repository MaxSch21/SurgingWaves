using UnityEngine;

namespace SurgingWaves.Story
{
    /// <summary>Task: waits a fixed time.</summary>
    public sealed class WaitForSecondsStep : StoryStep
    {
        [SerializeField, Min(0f)] private float seconds = 5f;

        protected override bool IsComplete => Elapsed >= seconds;
    }
}

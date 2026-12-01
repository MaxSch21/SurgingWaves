namespace SurgingWaves.Story
{
    /// <summary>
    /// Task: finishes when Complete() is called, e.g. from any existing UnityEvent or a Timeline signal.
    /// Signals arriving before the step begins are ignored.
    /// </summary>
    public sealed class WaitForSignalStep : StoryStep
    {
        private bool signaled;

        protected override bool IsComplete => signaled;

        protected override void OnBegin() => signaled = false;

        public void Complete()
        {
            if (IsRunning) signaled = true;
        }
    }
}

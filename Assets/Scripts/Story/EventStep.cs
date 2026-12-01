namespace SurgingWaves.Story
{
    /// <summary>Happening: invokes onBegin/onComplete and finishes immediately (or after Min Duration).</summary>
    public sealed class EventStep : StoryStep
    {
        protected override bool IsComplete => true;
    }
}

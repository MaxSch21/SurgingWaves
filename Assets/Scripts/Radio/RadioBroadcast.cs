using UnityEngine;
using UnityEngine.Events;

namespace SurgingWaves.Radio
{
    /// <summary>
    /// One special radio broadcast, set up in the Inspector. Queue() / Force() can be called from story
    /// steps or Timeline signals; onHeard fires once the clip has been played to the end.
    /// </summary>
    public sealed class RadioBroadcast : MonoBehaviour
    {
        [SerializeField] private RadioController radio;
        [SerializeField, Min(0), Tooltip("Sender-Index, 0 = erster Sender.")]
        private int station;
        [SerializeField] private AudioClip clip;
        [SerializeField, TextArea(1, 3), Tooltip("Optionaler Infotext während des Beitrags.")]
        private string info;
        [SerializeField, Min(0f), Tooltip("Rauschen vor dem automatischen Senderwechsel bei Force().")]
        private float noiseSeconds = 2f;

        public UnityEvent onHeard = new UnityEvent();

        private void OnEnable()
        {
            if (radio != null) radio.onBroadcastFinished.AddListener(HandleFinished);
        }

        private void OnDisable()
        {
            if (radio != null) radio.onBroadcastFinished.RemoveListener(HandleFinished);
        }

        /// <summary>Plays when the player tunes in to the station (or immediately if already tuned in).</summary>
        public void Queue()
        {
            if (radio != null) radio.QueueBroadcast(station, clip, info);
        }

        /// <summary>Static noise, then the radio switches to the station by itself.</summary>
        public void Force()
        {
            if (radio != null) radio.ForceBroadcast(station, clip, info, noiseSeconds);
        }

        public void Cancel()
        {
            if (radio != null) radio.CancelBroadcast(station);
        }

        private void HandleFinished(AudioClip finished)
        {
            if (finished == clip) onHeard.Invoke();
        }
    }
}

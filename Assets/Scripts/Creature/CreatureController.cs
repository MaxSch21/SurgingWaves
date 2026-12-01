using UnityEngine;
using UnityEngine.Events;

namespace SurgingWaves.Creature
{
    /// <summary>
    /// Thin wrapper for a story creature: visibility, Animator parameters and sounds, all callable
    /// from UnityEvents and Timeline signals. Movement comes from the Timeline (animate the local
    /// transform of this object below its anchor), not from this component.
    /// </summary>
    public sealed class CreatureController : MonoBehaviour
    {
        [SerializeField, Tooltip("Model/placeholder root shown and hidden by Show()/Hide().")]
        private GameObject visual;
        [SerializeField] private bool hiddenOnStart = true;
        [SerializeField, Tooltip("Optional: body animations on the model (separate from the path).")]
        private Animator animator;
        [SerializeField, Tooltip("Optional 3D source for roars and swim sounds.")]
        private AudioSource voice;
        [SerializeField, Tooltip("Optional looping 3D source, e.g. underwater rumble.")]
        private AudioSource loopSource;

        public UnityEvent onShown = new UnityEvent();
        public UnityEvent onHidden = new UnityEvent();

        public bool IsVisible => visual != null && visual.activeSelf;

        private void Awake()
        {
            if (hiddenOnStart && visual != null) visual.SetActive(false);
        }

        public void Show()
        {
            if (visual == null || visual.activeSelf) return;
            visual.SetActive(true);
            onShown.Invoke();
        }

        public void Hide()
        {
            if (visual == null || !visual.activeSelf) return;
            visual.SetActive(false);
            StopLoop();
            onHidden.Invoke();
        }

        // Animator helpers with a single string parameter for UnityEvents / Signal Receivers.
        public void SetTrigger(string parameter)
        {
            if (HasParameter(parameter, AnimatorControllerParameterType.Trigger)) animator.SetTrigger(parameter);
        }

        public void SetBoolTrue(string parameter)
        {
            if (HasParameter(parameter, AnimatorControllerParameterType.Bool)) animator.SetBool(parameter, true);
        }

        public void SetBoolFalse(string parameter)
        {
            if (HasParameter(parameter, AnimatorControllerParameterType.Bool)) animator.SetBool(parameter, false);
        }

        public void PlaySound(AudioClip clip)
        {
            if (voice != null && clip != null) voice.PlayOneShot(clip);
        }

        public void StartLoop()
        {
            if (loopSource != null && !loopSource.isPlaying) loopSource.Play();
        }

        public void StopLoop()
        {
            if (loopSource != null) loopSource.Stop();
        }

        private bool HasParameter(string parameter, AnimatorControllerParameterType type)
        {
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) return false;
            foreach (AnimatorControllerParameter p in animator.parameters)
                if (p.type == type && p.name == parameter) return true;
            return false;
        }
    }
}

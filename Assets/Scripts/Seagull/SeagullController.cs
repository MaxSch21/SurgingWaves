using SurgingWaves.Fishing;
using SurgingWaves.Story;
using UnityEngine;
using UnityEngine.Events;

namespace SurgingWaves.Seagull
{
    /// <summary>
    /// Simple seagull state machine with scripted flight (no physics, no NavMesh):
    /// circles the boat, lands on perches and watches the player, steals fish from the hatch
    /// and flees when the player comes close. Controlled by the story via Arrive/Leave/FlyTo.
    /// </summary>
    public sealed class SeagullController : MonoBehaviour
    {
        public enum State { Hidden, Arriving, Circling, Landing, Perched, Stealing, Eating, Fleeing, Leaving }

        [Header("References")]
        [SerializeField, Tooltip("Circle centre, e.g. the boat.")] private Transform boatCenter;
        [SerializeField, Tooltip("Shown/hidden with the seagull.")] private GameObject visual;
        [SerializeField, Tooltip("Arrival and leaving point far from the boat.")] private Transform spawnPoint;
        [SerializeField, Tooltip("Landing spots, e.g. railing, roof, bow. Children of the boat.")]
        private Transform[] perches = new Transform[0];
        [SerializeField] private FishHatch hatch;
        [SerializeField, Tooltip("Where the seagull lands to steal. Empty: hatch position.")] private Transform stealPoint;
        [SerializeField, Tooltip("Optional: fish visual in the beak while stealing/eating.")] private GameObject fishInBeak;
        [SerializeField, Tooltip("Optional. Empty: Camera.main (FPS or VR).")] private Camera playerCamera;
        [SerializeField, Tooltip("Optional: story counter for stolen fish.")] private StoryCounters counters;
        [SerializeField] private string stolenCounter = "fishStolen";

        [Header("Flight")]
        [SerializeField, Min(0.1f)] private float flySpeed = 6f;
        [SerializeField, Min(0.1f)] private float landingSpeed = 3f;
        [SerializeField, Min(0.1f)] private float turnSharpness = 5f;
        [SerializeField, Min(1f)] private float circleRadius = 12f;
        [SerializeField] private float circleHeight = 8f;
        [SerializeField, Min(0f)] private float bobAmplitude = 0.6f;
        [SerializeField, Min(0f), Tooltip("Landing approach from this height above the perch.")]
        private float approachHeight = 2f;

        [Header("Behaviour")]
        [SerializeField] private Vector2 circleDuration = new Vector2(10f, 25f);
        [SerializeField] private Vector2 perchDuration = new Vector2(8f, 20f);
        [SerializeField, Min(0f), Tooltip("How long the seagull sits at the hatch after stealing (player approach still scares it).")]
        private float eatDuration = 10f;
        [SerializeField, Min(0f), Tooltip("Take-off time when leaving a perch/the hatch: rises slowly before flying off.")]
        private float takeOffDuration = 0.8f;
        [SerializeField, Min(0f)] private float takeOffRiseSpeed = 1f;
        [SerializeField, Min(0f), Tooltip("Player closer than this (horizontal) scares the seagull.")]
        private float scareDistance = 2.5f;
        [SerializeField, Min(0f), Tooltip("No landing for this long after being scared.")]
        private float scaredCooldown = 12f;

        [Header("Stealing")]
        [SerializeField] private bool stealingEnabled = true;
        [SerializeField, Tooltip("Optional: only steal while the player is inside this zone (e.g. cabin exit).")]
        private Collider stealTriggerZone;
        [SerializeField, Min(0f)] private float stealCooldown = 30f;

        [Header("Animation (optional)")]
        [SerializeField] private Animator animator;
        [SerializeField] private string flyingBool = "Flying";
        [SerializeField] private string eatingBool = "Eating";

        [Header("Events")]
        public UnityEvent onArrive = new UnityEvent();
        public UnityEvent onTakeOff = new UnityEvent();
        public UnityEvent onLand = new UnityEvent();
        public UnityEvent onSteal = new UnityEvent();
        public UnityEvent onScared = new UnityEvent();
        public UnityEvent onLeave = new UnityEvent();

        private State state = State.Hidden;
        private float stateUntil;
        private float circleAngle;
        private float noLandingUntil;
        private float nextStealTime;
        private float takeOffUntil;
        private Transform perch;
        private bool approachDone;
        private bool holdPerch;
        private bool scareable = true;
        private Vector3 fleeTarget;

        public State CurrentState => state;
        public bool StealingEnabled => stealingEnabled;

        private void Awake()
        {
            SetVisible(false);
            if (fishInBeak != null) fishInBeak.SetActive(false);
        }

        // ---------- Story API ----------

        /// <summary>Appears at the spawn point and starts circling the boat.</summary>
        public void Arrive()
        {
            if (state != State.Hidden && state != State.Leaving) return;
            if (state == State.Hidden) transform.position = spawnPoint != null ? spawnPoint.position : CirclePoint(0f) + Vector3.up * 20f;
            SetVisible(true);
            holdPerch = false;
            Enter(State.Arriving);
            onArrive.Invoke();
        }

        /// <summary>Flies away to the spawn point and disappears.</summary>
        public void Leave()
        {
            if (state == State.Hidden) return;
            holdPerch = false;
            if (fishInBeak != null) fishInBeak.SetActive(false);
            TakeOff();
            Vector3 away = transform.position - Center;
            away.y = 0f;
            fleeTarget = spawnPoint != null ? spawnPoint.position
                : transform.position + (away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward) * 60f + Vector3.up * 20f;
            Enter(State.Leaving);
        }

        /// <summary>Lands on the given spot and stays there until Release() or being scared.</summary>
        public void FlyTo(Transform target)
        {
            if (target == null) return;
            if (state == State.Hidden) Arrive();
            if (state == State.Perched && perch == target) { holdPerch = true; return; }
            if (fishInBeak != null) fishInBeak.SetActive(false);
            TakeOff();
            perch = target;
            holdPerch = true;
            noLandingUntil = 0f;
            Enter(State.Landing);
        }

        /// <summary>Ends a FlyTo hold; the seagull continues its normal behaviour.</summary>
        public void Release()
        {
            holdPerch = false;
            if (state == State.Perched) stateUntil = Time.time + RandomIn(perchDuration);
        }

        public void SetStealingEnabled(bool enabled) => stealingEnabled = enabled;
        public void SetScareable(bool value) => scareable = value;

        // ---------- State machine ----------

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (Time.time < takeOffUntil)
            {
                transform.position += Vector3.up * (takeOffRiseSpeed * dt);
                return;
            }

            switch (state)
            {
                case State.Arriving:
                    if (MoveTo(CirclePoint(circleAngle), flySpeed, dt)) Enter(State.Circling);
                    break;

                case State.Circling:
                    circleAngle += flySpeed / circleRadius * dt;
                    MoveTo(CirclePoint(circleAngle), flySpeed * 1.2f, dt);
                    if (CanSteal()) Enter(State.Stealing);
                    else if (Time.time >= stateUntil && Time.time >= noLandingUntil && PickPerch()) Enter(State.Landing);
                    break;

                case State.Landing:
                    if (FlyToPerch(perch, dt)) Land(State.Perched);
                    break;

                case State.Perched:
                    FollowPerch(perch);
                    FacePlayer(dt);
                    if (TryScare()) break;
                    if (CanSteal()) { TakeOff(); Enter(State.Stealing); }
                    else if (!holdPerch && Time.time >= stateUntil) { TakeOff(); Enter(State.Circling); }
                    break;

                case State.Stealing:
                    if (TryScare()) break;
                    if (FlyToPerch(StealTransform, dt))
                    {
                        if (hatch != null && hatch.TakeFish())
                        {
                            if (fishInBeak != null) fishInBeak.SetActive(true);
                            if (counters != null) counters.Increment(stolenCounter);
                            onSteal.Invoke();
                            Land(State.Eating);
                        }
                        else Enter(State.Circling);
                        nextStealTime = Time.time + stealCooldown;
                    }
                    break;

                case State.Eating:
                    FollowPerch(StealTransform);
                    if (TryScare()) break;
                    if (Time.time >= stateUntil)
                    {
                        if (fishInBeak != null) fishInBeak.SetActive(false);
                        TakeOff();
                        Enter(State.Circling);
                    }
                    break;

                case State.Fleeing:
                    if (MoveTo(fleeTarget, flySpeed * 1.3f, dt)) Enter(State.Circling);
                    break;

                case State.Leaving:
                    if (MoveTo(fleeTarget, flySpeed, dt))
                    {
                        SetVisible(false);
                        Enter(State.Hidden);
                        onLeave.Invoke();
                    }
                    break;
            }
        }

        private void Enter(State next)
        {
            state = next;
            approachDone = false;
            if (next == State.Circling)
            {
                stateUntil = Time.time + RandomIn(circleDuration);
                circleAngle = AngleOf(transform.position);
            }
            SetAnimator(next != State.Perched && next != State.Eating && next != State.Hidden, next == State.Eating);
        }

        private void Land(State next)
        {
            Enter(next);
            stateUntil = Time.time + (next == State.Eating ? eatDuration : RandomIn(perchDuration));
            onLand.Invoke();
        }

        private void TakeOff()
        {
            if (state != State.Perched && state != State.Eating) return;
            takeOffUntil = Time.time + takeOffDuration;
            onTakeOff.Invoke();
        }

        private bool TryScare()
        {
            if (!scareable || !PlayerWithin(scareDistance)) return false;
            if (fishInBeak != null) fishInBeak.SetActive(false);
            holdPerch = false;
            TakeOff();
            noLandingUntil = Time.time + scaredCooldown;
            Vector3 center = Center;
            Vector3 away = transform.position - PlayerPosition;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = transform.forward;
            fleeTarget = center + away.normalized * circleRadius + Vector3.up * (circleHeight * 1.5f);
            Enter(State.Fleeing);
            onScared.Invoke();
            return true;
        }

        private bool CanSteal()
        {
            if (!stealingEnabled || holdPerch || hatch == null || hatch.StoredFish <= 0 || Time.time < nextStealTime) return false;
            if (stealTriggerZone == null) return true;
            Vector3 p = PlayerPosition;
            return (stealTriggerZone.ClosestPoint(p) - p).sqrMagnitude < 0.0001f;
        }

        private bool PickPerch()
        {
            if (perches == null || perches.Length == 0) return false;
            Transform candidate = perches[Random.Range(0, perches.Length)];
            if (candidate == null) return false;
            perch = candidate;
            return true;
        }

        // ---------- Movement ----------

        private bool FlyToPerch(Transform target, float dt)
        {
            if (target == null) { Enter(State.Circling); return false; }
            if (!approachDone)
            {
                approachDone = MoveTo(target.position + Vector3.up * approachHeight, flySpeed, dt);
                return false;
            }
            return MoveTo(target.position, landingSpeed, dt);
        }

        private bool MoveTo(Vector3 target, float speed, float dt)
        {
            Vector3 offset = target - transform.position;
            float distance = offset.magnitude;
            float step = speed * dt;
            if (distance <= step) { transform.position = target; return true; }
            Vector3 direction = offset / distance;
            transform.position += direction * step;
            Face(direction, dt);
            return false;
        }

        private void FollowPerch(Transform target)
        {
            if (target != null) transform.position = target.position;
        }

        private void FacePlayer(float dt)
        {
            Vector3 toPlayer = PlayerPosition - transform.position;
            toPlayer.y = 0f;
            Face(toPlayer, dt);
        }

        private void Face(Vector3 direction, float dt)
        {
            if (direction.sqrMagnitude < 0.000001f) return;
            Quaternion look = Quaternion.LookRotation(direction, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, look, 1f - Mathf.Exp(-turnSharpness * dt));
        }

        // ---------- Helpers ----------

        private Vector3 Center => boatCenter != null ? boatCenter.position : Vector3.zero;
        private Transform StealTransform => stealPoint != null ? stealPoint : hatch != null ? hatch.transform : null;

        private Vector3 CirclePoint(float angle)
        {
            float bob = Mathf.Sin(Time.time * 0.7f) * bobAmplitude;
            return Center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * circleRadius + Vector3.up * (circleHeight + bob);
        }

        private float AngleOf(Vector3 position)
        {
            Vector3 offset = position - Center;
            return Mathf.Atan2(offset.z, offset.x);
        }

        private Vector3 PlayerPosition
        {
            get
            {
                Camera cam = playerCamera != null && playerCamera.isActiveAndEnabled ? playerCamera : Camera.main;
                return cam != null ? cam.transform.position : new Vector3(0f, -10000f, 0f);
            }
        }

        private bool PlayerWithin(float distance)
        {
            Vector3 offset = PlayerPosition - transform.position;
            offset.y = 0f;
            return offset.sqrMagnitude <= distance * distance;
        }

        private static float RandomIn(Vector2 range) => Random.Range(Mathf.Min(range.x, range.y), Mathf.Max(range.x, range.y));

        private void SetVisible(bool visible)
        {
            if (visual != null) visual.SetActive(visible);
        }

        private void SetAnimator(bool flying, bool eating)
        {
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) return;
            foreach (AnimatorControllerParameter parameter in animator.parameters)
            {
                if (parameter.type != AnimatorControllerParameterType.Bool) continue;
                if (parameter.name == flyingBool) animator.SetBool(flyingBool, flying);
                else if (parameter.name == eatingBool) animator.SetBool(eatingBool, eating);
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.white;
            Vector3 previous = CirclePoint(0f);
            for (int i = 1; i <= 32; i++)
            {
                Vector3 next = CirclePoint(i / 32f * Mathf.PI * 2f);
                Gizmos.DrawLine(previous, next);
                previous = next;
            }
            Gizmos.color = Color.yellow;
            if (perches != null)
                foreach (Transform p in perches)
                    if (p != null) Gizmos.DrawWireSphere(p.position, 0.2f);
            Gizmos.color = Color.red;
            Gizmos.DrawWireSphere(transform.position, scareDistance);
        }
    }
}

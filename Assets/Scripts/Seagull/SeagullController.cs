using SurgingWaves.Fishing;
using SurgingWaves.Story;
using UnityEngine;
using UnityEngine.Events;

namespace SurgingWaves.Seagull
{
    /// <summary>
    /// Simple seagull state machine with scripted flight (no physics, no NavMesh):
    /// circles the boat, lands on perches and watches the player, opens the hatch and steals fish,
    /// and flees when the player comes close. Controlled by the story via Arrive/Leave/FlyTo.
    /// The current state is sent to an optional Animator as an int parameter (values = enum numbers).
    /// </summary>
    public sealed class SeagullController : MonoBehaviour
    {
        // Explicit numbers: the Animator transitions use these values, keep them stable.
        public enum State
        {
            Hidden = 0, Arriving = 1, Circling = 2, Approaching = 3, Landing = 4, Perched = 5,
            TakeOff = 6, ScaredTakeOff = 7, OpeningHatch = 8, Stealing = 9, Eating = 10, Fleeing = 11, Leaving = 12
        }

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
        [SerializeField, Tooltip("Optional: no stealing while the player is inside this zone. Aborts an approach to the hatch.")]
        private Collider noStealZone;
        [SerializeField, Tooltip("Optional: when an approach to the hatch is aborted, land on one of these (e.g. roof, stern). Empty: keep circling.")]
        private Transform[] noStealFallbackPerches = new Transform[0];
        [SerializeField, Min(0f)] private float stealCooldown = 30f;
        [SerializeField, Min(0f), Tooltip("Time at the hatch before grabbing a fish (open-hatch animation). 0 = skip.")]
        private float openHatchDuration = 1.5f;
        [SerializeField, Min(0f), Tooltip("Duration of the grab (steal animation) before eating starts.")]
        private float stealDuration = 1f;

        [Header("Animation (optional)")]
        [SerializeField] private Animator animator;
        [SerializeField, Tooltip("Int parameter that receives the State number.")] private string stateParameter = "State";
        [SerializeField, Tooltip("Int parameter 0..idleVariants-1, picked randomly while perched.")] private string idleParameter = "Idle";
        [SerializeField, Min(1)] private int idleVariants = 2;
        [SerializeField, Tooltip("Seconds until a new idle variant is picked while perched.")]
        private Vector2 idleSwitchInterval = new Vector2(5f, 10f);

        [Header("Events")]
        public UnityEvent onArrive = new UnityEvent();
        public UnityEvent onTakeOff = new UnityEvent();
        public UnityEvent onLand = new UnityEvent();
        public UnityEvent onOpenHatch = new UnityEvent();
        public UnityEvent onSteal = new UnityEvent();
        public UnityEvent onScared = new UnityEvent();
        public UnityEvent onLeave = new UnityEvent();

        private State state = State.Hidden;
        private State afterTakeOff = State.Circling;
        private float stateUntil;
        private float circleAngle;
        private float noLandingUntil;
        private float nextStealTime;
        private float nextIdleSwitch;
        private Transform landTarget;
        private bool landingForSteal;
        private bool holdPerch;
        private bool scareable = true;
        private Vector3 fleeTarget;

        public State CurrentState => state;
        public bool StealingEnabled => stealingEnabled;

        private void Awake()
        {
            SetVisible(false);
            ShowFish(false);
        }

        // ---------- Story API ----------

        /// <summary>Appears at the spawn point and starts circling the boat.</summary>
        public void Arrive()
        {
            bool leaving = state == State.Leaving || (IsTakingOff && afterTakeOff == State.Leaving);
            if (state != State.Hidden && !leaving) return;
            if (state == State.Hidden)
            {
                transform.position = spawnPoint != null ? spawnPoint.position : CirclePoint(0f) + Vector3.up * 20f;
                SetVisible(true);
            }
            holdPerch = false;
            Depart(State.Arriving);
            onArrive.Invoke();
        }

        /// <summary>Flies away to the spawn point and disappears.</summary>
        public void Leave()
        {
            if (state == State.Hidden) return;
            holdPerch = false;
            ShowFish(false);
            Vector3 away = transform.position - Center;
            away.y = 0f;
            fleeTarget = spawnPoint != null ? spawnPoint.position
                : transform.position + (away.sqrMagnitude > 0.01f ? away.normalized : Vector3.forward) * 60f + Vector3.up * 20f;
            Depart(State.Leaving);
        }

        /// <summary>Lands on the given spot and stays there until Release() or being scared.</summary>
        public void FlyTo(Transform target)
        {
            if (target == null) return;
            if (state == State.Hidden) Arrive();
            if (state == State.Perched && landTarget == target) { holdPerch = true; return; }
            ShowFish(false);
            holdPerch = true;
            noLandingUntil = 0f;
            FlyToLanding(target, false);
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

            switch (state)
            {
                case State.Arriving:
                    if (MoveTo(CirclePoint(circleAngle), flySpeed, dt)) Enter(State.Circling);
                    break;

                case State.Circling:
                    circleAngle += flySpeed / circleRadius * dt;
                    MoveTo(CirclePoint(circleAngle), flySpeed * 1.2f, dt);
                    if (CanSteal()) FlyToLanding(StealTransform, true);
                    else if (Time.time >= stateUntil && Time.time >= noLandingUntil && PickPerch(out Transform perch)) FlyToLanding(perch, false);
                    break;

                case State.Approaching:
                    if (landingForSteal && (TryScare() || TryAbortSteal())) break;
                    if (landTarget == null) { Enter(State.Circling); break; }
                    if (MoveTo(landTarget.position + Vector3.up * approachHeight, flySpeed, dt)) Enter(State.Landing);
                    break;

                case State.Landing:
                    if (landingForSteal && (TryScare() || TryAbortSteal())) break;
                    if (landTarget == null) { Enter(State.Circling); break; }
                    if (MoveTo(landTarget.position, landingSpeed, dt)) Touchdown();
                    break;

                case State.Perched:
                    FollowPerch(landTarget);
                    FacePlayer(dt);
                    if (TryScare()) break;
                    if (CanSteal()) FlyToLanding(StealTransform, true);
                    else if (!holdPerch && Time.time >= stateUntil) Depart(State.Circling);
                    else if (Time.time >= nextIdleSwitch) PickIdle();
                    break;

                case State.TakeOff:
                case State.ScaredTakeOff:
                    transform.position += Vector3.up * (takeOffRiseSpeed * dt);
                    if (Time.time >= stateUntil) Enter(afterTakeOff);
                    break;

                case State.OpeningHatch:
                    FollowPerch(StealTransform);
                    if (TryScare()) break;
                    if (Time.time >= stateUntil) GrabFish();
                    break;

                case State.Stealing:
                    FollowPerch(StealTransform);
                    if (TryScare()) break;
                    if (Time.time >= stateUntil) Enter(State.Eating);
                    break;

                case State.Eating:
                    FollowPerch(StealTransform);
                    if (TryScare()) break;
                    if (Time.time >= stateUntil)
                    {
                        ShowFish(false);
                        Depart(State.Circling);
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
            switch (next)
            {
                case State.Circling:
                    stateUntil = Time.time + RandomIn(circleDuration);
                    circleAngle = AngleOf(transform.position);
                    break;
                case State.Perched:
                    stateUntil = Time.time + RandomIn(perchDuration);
                    PickIdle();
                    break;
                case State.TakeOff:
                case State.ScaredTakeOff:
                    stateUntil = Time.time + takeOffDuration;
                    break;
                case State.OpeningHatch:
                    stateUntil = Time.time + openHatchDuration;
                    break;
                case State.Stealing:
                    stateUntil = Time.time + stealDuration;
                    break;
                case State.Eating:
                    stateUntil = Time.time + eatDuration;
                    break;
            }
            SetAnimatorInt(stateParameter, (int)next);
        }

        /// <summary>Switches to the next state; from the ground it takes off first.</summary>
        private void Depart(State next, bool scared = false)
        {
            if (IsTakingOff) { afterTakeOff = next; return; }
            if (!IsGrounded) { Enter(next); return; }
            afterTakeOff = next;
            Enter(scared ? State.ScaredTakeOff : State.TakeOff);
            onTakeOff.Invoke();
        }

        private void FlyToLanding(Transform target, bool forSteal)
        {
            if (target == null) return;
            landTarget = target;
            landingForSteal = forSteal;
            Depart(State.Approaching);
        }

        private void Touchdown()
        {
            if (!landingForSteal)
            {
                Enter(State.Perched);
                onLand.Invoke();
                return;
            }

            nextStealTime = Time.time + stealCooldown;
            if (hatch == null || hatch.StoredFish <= 0) { Enter(State.Circling); return; }
            Enter(State.OpeningHatch);
            onLand.Invoke();
            onOpenHatch.Invoke();
        }

        private void GrabFish()
        {
            if (hatch == null || !hatch.TakeFish()) { Depart(State.Circling); return; }
            ShowFish(true);
            if (counters != null) counters.Increment(stolenCounter);
            Enter(State.Stealing);
            onSteal.Invoke();
        }

        private bool TryScare()
        {
            if (!scareable || !PlayerWithin(scareDistance)) return false;
            ShowFish(false);
            holdPerch = false;
            noLandingUntil = Time.time + scaredCooldown;
            Vector3 away = transform.position - PlayerPosition;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = transform.forward;
            fleeTarget = Center + away.normalized * circleRadius + Vector3.up * (circleHeight * 1.5f);
            Depart(State.Fleeing, true);
            onScared.Invoke();
            return true;
        }

        private bool CanSteal()
        {
            if (!stealingEnabled || holdPerch || hatch == null || hatch.StoredFish <= 0 || Time.time < nextStealTime) return false;
            if (noStealZone != null && PlayerInside(noStealZone)) return false;
            return stealTriggerZone == null || PlayerInside(stealTriggerZone);
        }

        /// <summary>Player entered the no-steal zone during the approach: land on a fallback perch or keep circling.</summary>
        private bool TryAbortSteal()
        {
            if (noStealZone == null || !PlayerInside(noStealZone)) return false;
            Transform fallback = noStealFallbackPerches != null && noStealFallbackPerches.Length > 0
                ? noStealFallbackPerches[Random.Range(0, noStealFallbackPerches.Length)] : null;
            if (fallback != null) FlyToLanding(fallback, false);
            else Enter(State.Circling);
            return true;
        }

        private bool PickPerch(out Transform perch)
        {
            perch = null;
            if (perches == null || perches.Length == 0) return false;
            perch = perches[Random.Range(0, perches.Length)];
            return perch != null;
        }

        private bool IsTakingOff => state == State.TakeOff || state == State.ScaredTakeOff;

        private bool IsGrounded => state == State.Perched || state == State.OpeningHatch
            || state == State.Stealing || state == State.Eating;

        // ---------- Movement ----------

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

        private bool PlayerInside(Collider zone)
        {
            Vector3 p = PlayerPosition;
            return (zone.ClosestPoint(p) - p).sqrMagnitude < 0.0001f;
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

        private void ShowFish(bool show)
        {
            if (fishInBeak != null) fishInBeak.SetActive(show);
        }

        private void PickIdle()
        {
            nextIdleSwitch = Time.time + RandomIn(idleSwitchInterval);
            SetAnimatorInt(idleParameter, Random.Range(0, idleVariants));
        }

        private void SetAnimatorInt(string parameter, int value)
        {
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) return;
            foreach (AnimatorControllerParameter p in animator.parameters)
            {
                if (p.type == AnimatorControllerParameterType.Int && p.name == parameter)
                {
                    animator.SetInteger(parameter, value);
                    return;
                }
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

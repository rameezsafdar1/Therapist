using System;
using System.Collections;
using System.Collections.Concurrent;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace TherapistVR
{
    public enum SessionState
    {
        SafeSpace,
        Exposure,
        Transitioning,
    }

    /// <summary>
    /// Owns the session state machine and is the only thing allowed to change the scene.
    /// Commands may be submitted from any thread (e.g. the web relay); they are executed
    /// on the main thread in Update.
    /// </summary>
    public class SessionController : MonoBehaviour
    {
        public static SessionController Instance { get; private set; }

        [Header("Environments")]
        [SerializeField] GameObject safeSpaceRoot;
        [SerializeField] GameObject exposureRoot;
        [SerializeField] Transform safeSpaceSpawn;
        [SerializeField] Transform exposureSpawn;
        [SerializeField] XROrigin xrOrigin;

        [Header("Systems")]
        [SerializeField] ScreenFader fader;
        [SerializeField] ExposureObject exposureObject;
        [SerializeField] ExposureTimer timer;

        [Header("Transitions")]
        [SerializeField] float normalFadeSeconds = 1.5f;
        [SerializeField] float emergencyFadeSeconds = 0.25f;
        [SerializeField] float seatFadeSeconds = 0.4f;
        [Tooltip("Hide the exposure object automatically when the timer finishes.")]
        [SerializeField] bool hideObjectWhenTimerEnds = true;

        public SessionState State { get; private set; } = SessionState.SafeSpace;
        public ExposureObject ExposureObject => exposureObject;
        public ExposureTimer Timer => timer;
        public string CurrentSeatName => currentSeat != null ? currentSeat.SeatName : null;
        public string[] SeatNames => Array.ConvertAll(seats, s => s.SeatName);

        /// <summary>Raised on the main thread whenever anything observable changes.</summary>
        public event Action StateChanged;

        readonly ConcurrentQueue<SessionCommand> pending = new ConcurrentQueue<SessionCommand>();
        Coroutine transition;
        SeatPoint[] seats = Array.Empty<SeatPoint>();
        SeatPoint currentSeat;

        /// <summary>Where the patient goes in the safe space: the last seat they chose, else the default spawn.</summary>
        Transform SafeSpawn => currentSeat != null ? currentSeat.transform : safeSpaceSpawn;

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;

            seats = safeSpaceRoot.GetComponentsInChildren<SeatPoint>(true);
            currentSeat = safeSpaceSpawn != null ? safeSpaceSpawn.GetComponent<SeatPoint>() : null;
        }

        void Start()
        {
            timer.Completed += OnTimerCompleted;
            exposureObject.Changed += NotifyChanged;
            timer.Changed += NotifyChanged;

            exposureObject.Hide();
            fader.SetAlpha(1f);
            UpdateSeatMarkers();
            SetEnvironment(SessionState.SafeSpace);
            StartCoroutine(AlignOnceTracking());
        }

        /// <summary>
        /// Head pose is not valid on the first frames; wait for tracking before placing the
        /// patient at the spawn point, then fade in.
        /// </summary>
        IEnumerator AlignOnceTracking()
        {
            float timeout = Time.realtimeSinceStartup + 2f;
            while (xrOrigin != null && xrOrigin.Camera.transform.localPosition == Vector3.zero
                   && Time.realtimeSinceStartup < timeout)
                yield return null;

            // A command that arrived meanwhile (e.g. Go To Exposure) places the rig and fades in itself.
            if (State == SessionState.Transitioning) yield break;
            MoveRigTo(State == SessionState.Exposure ? exposureSpawn : SafeSpawn);
            fader.FadeTo(0f, normalFadeSeconds);
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            while (pending.TryDequeue(out var command))
                Execute(command);
        }

        /// <summary>Thread-safe. Queues a command for execution on the main thread.</summary>
        public void Submit(SessionCommand command)
        {
            if (command != null) pending.Enqueue(command);
        }

        public void Submit(CommandType type, float meters = 0f, float seconds = 0f) =>
            Submit(new SessionCommand(type, meters, seconds));

        void Execute(SessionCommand command)
        {
            if (!command.TryGetType(out var type))
            {
                SessionLog.Write($"Ignored unknown command: {command}");
                return;
            }

            // Emergency return must always win, even mid-transition.
            if (type == CommandType.EmergencyReturn)
            {
                EmergencyReturn();
                return;
            }

            if (State == SessionState.Transitioning)
            {
                SessionLog.Write($"Ignored {type} during transition");
                return;
            }

            SessionLog.Write($"Command: {command}");
            switch (type)
            {
                case CommandType.GoToExposure:
                    if (State == SessionState.SafeSpace)
                        transition = StartCoroutine(TransitionTo(SessionState.Exposure, normalFadeSeconds));
                    break;
                case CommandType.ReturnToSafeSpace:
                    if (State == SessionState.Exposure)
                        transition = StartCoroutine(TransitionTo(SessionState.SafeSpace, normalFadeSeconds));
                    break;
                case CommandType.ShowObject:
                    if (RequireExposure(type)) exposureObject.Show();
                    break;
                case CommandType.HideObject:
                    exposureObject.Hide();
                    break;
                case CommandType.SetDistance:
                    exposureObject.SetDistance(command.meters);
                    break;
                case CommandType.StartTimer:
                    if (RequireExposure(type)) timer.StartTimer(command.seconds);
                    break;
                case CommandType.StopTimer:
                    timer.StopTimer();
                    break;
                case CommandType.GoToSeat:
                    var seat = Array.Find(seats, s => string.Equals(s.SeatName, command.target, StringComparison.OrdinalIgnoreCase));
                    if (seat == null) SessionLog.Write($"Unknown seat '{command.target}'");
                    else if (State != SessionState.SafeSpace) SessionLog.Write("Ignored GoToSeat: not in safe space");
                    else if (seat != currentSeat) transition = StartCoroutine(MoveToSeat(seat));
                    break;
            }
        }

        IEnumerator MoveToSeat(SeatPoint seat)
        {
            State = SessionState.Transitioning;
            NotifyChanged();

            yield return fader.FadeTo(1f, seatFadeSeconds);
            currentSeat = seat;
            UpdateSeatMarkers();
            MoveRigTo(seat.transform);
            SessionLog.Write($"Seat: {seat.SeatName}");
            State = SessionState.SafeSpace;
            NotifyChanged();
            yield return fader.FadeTo(0f, seatFadeSeconds);

            transition = null;
        }

        void UpdateSeatMarkers()
        {
            foreach (var s in seats) s.SetOccupied(s == currentSeat);
        }

        bool RequireExposure(CommandType type)
        {
            if (State == SessionState.Exposure) return true;
            SessionLog.Write($"Ignored {type}: not in exposure environment");
            return false;
        }

        void EmergencyReturn()
        {
            SessionLog.Write("EMERGENCY RETURN");
            timer.StopTimer();
            exposureObject.Hide();
            if (State == SessionState.SafeSpace) return;

            if (transition != null) StopCoroutine(transition);
            transition = StartCoroutine(TransitionTo(SessionState.SafeSpace, emergencyFadeSeconds));
        }

        IEnumerator TransitionTo(SessionState target, float fadeSeconds)
        {
            State = SessionState.Transitioning;
            NotifyChanged();

            if (target == SessionState.SafeSpace)
            {
                timer.StopTimer();
                exposureObject.Hide();
            }

            yield return fader.FadeTo(1f, fadeSeconds);
            SetEnvironment(target);
            yield return fader.FadeTo(0f, fadeSeconds);

            transition = null;
        }

        void SetEnvironment(SessionState target)
        {
            bool exposure = target == SessionState.Exposure;
            safeSpaceRoot.SetActive(!exposure);
            exposureRoot.SetActive(exposure);

            var root = exposure ? exposureRoot : safeSpaceRoot;
            if (root.TryGetComponent(out EnvironmentSettings settings))
                settings.Apply(xrOrigin != null ? xrOrigin.Camera : Camera.main);
            MoveRigTo(exposure ? exposureSpawn : SafeSpawn);

            State = target;
            SessionLog.Write($"Environment: {target}");
            NotifyChanged();
        }

        /// <summary>
        /// Places the patient's head (not the rig centre) over the spawn point, facing its
        /// forward, so the scene is in front of them regardless of where they stand in the room.
        /// </summary>
        void MoveRigTo(Transform spawn)
        {
            if (xrOrigin == null || spawn == null) return;

            var origin = xrOrigin.transform;
            origin.position = new Vector3(origin.position.x, spawn.position.y, origin.position.z);
            xrOrigin.MatchOriginUpCameraForward(Vector3.up, Vector3.ProjectOnPlane(spawn.forward, Vector3.up));

            Vector3 head = xrOrigin.Camera.transform.position;
            xrOrigin.MoveCameraToWorldLocation(new Vector3(spawn.position.x, head.y, spawn.position.z));
        }

        void OnTimerCompleted()
        {
            SessionLog.Write("Timer completed");
            if (hideObjectWhenTimerEnds) exposureObject.Hide();
        }

        void NotifyChanged() => StateChanged?.Invoke();
    }
}

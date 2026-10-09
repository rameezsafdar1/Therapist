using System;
using UnityEngine;

namespace TherapistVR
{
    /// <summary>
    /// The exposure stimulus (a vehicle). Positioned along a lane that starts at
    /// <see cref="laneOrigin"/> (the patient's standing spot) and runs along its forward axis.
    /// </summary>
    public class ExposureObject : MonoBehaviour
    {
        [SerializeField] Transform laneOrigin;
        [SerializeField] GameObject visual;

        [Header("Distance (meters)")]
        [SerializeField] float minDistance = 3f;
        [SerializeField] float maxDistance = 100f;
        [SerializeField] float startDistance = 30f;
        [Tooltip("Meters per second when gliding to a new distance. 0 = jump instantly.")]
        [SerializeField] float moveSpeed = 8f;

        [Tooltip("Sideways offset from the patient's line of sight, e.g. to park the car in a lane.")]
        [SerializeField] float lateralOffset = 0f;
        [Tooltip("Yaw relative to the lane. 90 = side-on to the patient, 180 = facing the patient.")]
        [SerializeField] float yaw = 90f;

        public bool IsVisible => visual.activeSelf;
        float targetDistance;

        public float TargetDistance
        {
            get { EnsureInitialized(); return targetDistance; }
            private set => targetDistance = value;
        }

        public float CurrentDistance { get; private set; }
        public float MinDistance => minDistance;
        public float MaxDistance => maxDistance;

        public event Action Changed;

        bool initialized;

        // The exposure environment starts inactive, so commands may arrive before Awake.
        void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            targetDistance = CurrentDistance = Mathf.Clamp(startDistance, minDistance, maxDistance);
            ApplyPose();
        }

        void Awake() => EnsureInitialized();

        public void Show()
        {
            EnsureInitialized();
            if (IsVisible) return;
            // Appear at the requested distance rather than gliding in from a previous one.
            CurrentDistance = TargetDistance;
            ApplyPose();
            visual.SetActive(true);
            SessionLog.Write($"Object shown at {CurrentDistance:0.#} m");
            Changed?.Invoke();
        }

        public void Hide()
        {
            if (!IsVisible) return;
            visual.SetActive(false);
            SessionLog.Write("Object hidden");
            Changed?.Invoke();
        }

        public void SetDistance(float meters)
        {
            EnsureInitialized();
            TargetDistance = Mathf.Clamp(meters, minDistance, maxDistance);
            if (!IsVisible || moveSpeed <= 0f)
            {
                CurrentDistance = TargetDistance;
                ApplyPose();
            }
            SessionLog.Write($"Distance set to {TargetDistance:0.#} m");
            Changed?.Invoke();
        }

        void Update()
        {
            if (Mathf.Approximately(CurrentDistance, TargetDistance)) return;
            CurrentDistance = Mathf.MoveTowards(CurrentDistance, TargetDistance, moveSpeed * Time.deltaTime);
            ApplyPose();
        }

        void ApplyPose()
        {
            if (laneOrigin == null) return;
            Vector3 forward = Vector3.ProjectOnPlane(laneOrigin.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            Vector3 position = laneOrigin.position + forward * CurrentDistance + right * lateralOffset;
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(0f, yaw, 0f);
            transform.SetPositionAndRotation(position, rotation);
        }
    }
}

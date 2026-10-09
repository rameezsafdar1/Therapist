using UnityEngine;

namespace TherapistVR
{
    /// <summary>
    /// Engine idle loop that rises in pitch and volume while the car moves, judged from how fast its
    /// transform travels (the car is placed by <see cref="ExposureObject"/>, not driven by physics).
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class EngineSound : MonoBehaviour
    {
        [SerializeField] float idlePitch = 0.95f;
        [SerializeField] float drivePitch = 1.3f;
        [SerializeField] float idleVolume = 0.6f;
        [SerializeField] float driveVolume = 1f;
        [Tooltip("Speed (m/s) at which the drive pitch and volume are reached.")]
        [SerializeField] float driveSpeed = 8f;
        [Tooltip("How quickly the sound follows changes in speed.")]
        [SerializeField] float response = 3f;

        AudioSource source;
        Vector3 lastPosition;
        float speed;

        void Awake() => source = GetComponent<AudioSource>();

        // ExposureObject.Show() places the car before enabling it, so start from idle at the new spot.
        void OnEnable()
        {
            lastPosition = transform.position;
            speed = 0f;
            source.pitch = idlePitch;
            source.volume = idleVolume;
            if (!source.isPlaying) source.Play();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            float measured = (transform.position - lastPosition).magnitude / dt;
            lastPosition = transform.position;
            speed = Mathf.Lerp(speed, measured, 1f - Mathf.Exp(-response * dt));

            float t = Mathf.Clamp01(speed / driveSpeed);
            source.pitch = Mathf.Lerp(idlePitch, drivePitch, t);
            source.volume = Mathf.Lerp(idleVolume, driveVolume, t);
        }
    }
}

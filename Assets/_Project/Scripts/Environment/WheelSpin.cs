using UnityEngine;

namespace TherapistVR
{
    /// <summary>
    /// Rolls the wheels by however far the car moved along its forward axis, so it never slides.
    /// Each wheel's pivot must sit at its hub, with its local X axis along the axle.
    /// </summary>
    public class WheelSpin : MonoBehaviour
    {
        [SerializeField] Transform[] wheels;
        [SerializeField] float radius = 0.37f;

        Vector3 lastPosition;

        // ExposureObject.Show() places the car before enabling it, so re-sync instead of
        // spinning the wheels for the jump.
        void OnEnable() => lastPosition = transform.position;

        void LateUpdate()
        {
            float distance = Vector3.Dot(transform.position - lastPosition, transform.forward);
            lastPosition = transform.position;
            if (Mathf.Approximately(distance, 0f) || radius <= 0f) return;

            float degrees = distance / radius * Mathf.Rad2Deg;
            foreach (var wheel in wheels)
                wheel.Rotate(degrees, 0f, 0f, Space.Self);
        }
    }
}

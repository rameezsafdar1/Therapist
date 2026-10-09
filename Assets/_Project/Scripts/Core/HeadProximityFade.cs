using UnityEngine;

namespace TherapistVR
{
    /// <summary>
    /// Fades the view to black when the patient's head is where it shouldn't be: inside a wall,
    /// past one since it was last clear, or high above the floor (leaning out over the mezzanine
    /// drop or off the deck). Colliders can't stop a real person, so this is how VR apps keep
    /// people from seeing through walls or finding themselves hanging over a drop.
    /// </summary>
    public class HeadProximityFade : MonoBehaviour
    {
        [SerializeField] ScreenFader fader;
        [SerializeField] Transform head;
        [SerializeField] LayerMask obstacles;
        [Tooltip("Only active while this environment is active (the exposure scene has no walls to check).")]
        [SerializeField] GameObject activeWith;
        [SerializeField] float headRadius = 0.12f;
        [SerializeField] float maxHeightAboveFloor = 2.4f;
        [SerializeField] float fadeSpeed = 5f;

        // A jump larger than this in one frame is a rig move (seat change, environment switch), not the patient.
        const float TeleportDistance = 1f;

        Vector3 lastClear;
        bool hasClear;
        float amount;

        void LateUpdate()
        {
            if (fader == null || head == null) return;

            bool blocked = false;
            if (activeWith == null || activeWith.activeInHierarchy)
            {
                Vector3 p = head.position;
                if (hasClear && (p - lastClear).sqrMagnitude > TeleportDistance * TeleportDistance)
                    hasClear = false;

                blocked = Physics.CheckSphere(p, headRadius, obstacles, QueryTriggerInteraction.Ignore)
                          || (hasClear && Physics.Linecast(lastClear, p, obstacles, QueryTriggerInteraction.Ignore))
                          || !Physics.Raycast(p, Vector3.down, maxHeightAboveFloor, obstacles, QueryTriggerInteraction.Ignore);
                if (!blocked)
                {
                    lastClear = p;
                    hasClear = true;
                }
            }
            else
            {
                hasClear = false;
            }

            amount = Mathf.MoveTowards(amount, blocked ? 1f : 0f, fadeSpeed * Time.unscaledDeltaTime);
            fader.SetProximity(amount);
        }
    }
}

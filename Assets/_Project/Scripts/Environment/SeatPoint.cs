using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace TherapistVR
{
    /// <summary>
    /// A spot in the safe space the patient can move to, like the sit points in Horizon OS home
    /// environments: point at the glowing marker and select it to fade over. The transform is where
    /// the patient's head is placed (x/z), the floor height (y), and the direction they face.
    /// The marker is a glowing ring plus a small chair icon that floats above it facing the viewer.
    /// </summary>
    [RequireComponent(typeof(XRSimpleInteractable))]
    public class SeatPoint : MonoBehaviour
    {
        [SerializeField] string seatName;
        [SerializeField] Transform marker;
        [SerializeField] Transform icon;
        [SerializeField] Color idleColor = new Color(1f, 0.85f, 0.65f, 0.45f);
        [SerializeField] Color hoverColor = new Color(1f, 0.92f, 0.8f, 1f);

        static readonly int ColorId = Shader.PropertyToID("_Color");

        XRSimpleInteractable interactable;
        MaterialPropertyBlock block;
        Renderer[] renderers;
        Vector3 iconRest;
        bool hovered;

        public string SeatName => seatName;

        void Awake()
        {
            block = new MaterialPropertyBlock();
            renderers = marker != null ? marker.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            if (icon != null) iconRest = icon.localPosition;

            interactable = GetComponent<XRSimpleInteractable>();
            interactable.hoverEntered.AddListener(_ => hovered = true);
            interactable.hoverExited.AddListener(_ => hovered = false);
            interactable.selectEntered.AddListener(_ =>
                SessionController.Instance?.Submit(new SessionCommand(CommandType.GoToSeat, target: seatName)));
        }

        /// <summary>The seat the patient is in hides its marker.</summary>
        public void SetOccupied(bool occupied)
        {
            if (marker != null) marker.gameObject.SetActive(!occupied);
            if (occupied) hovered = false;
        }

        void Update()
        {
            if (marker == null || !marker.gameObject.activeSelf) return;

            float t = Time.time;
            var color = hovered ? hoverColor : idleColor;
            if (!hovered) color.a *= 0.8f + 0.2f * Mathf.Sin(t * 1.6f);
            block.SetColor(ColorId, color);
            foreach (var r in renderers) r.SetPropertyBlock(block);

            if (icon != null)
            {
                icon.localPosition = iconRest + Vector3.up * (0.03f * Mathf.Sin(t * 1.2f));
                var cam = Camera.main;
                if (cam != null)
                {
                    // Billboard around the vertical axis so the icon stays upright.
                    Vector3 toCamera = Vector3.ProjectOnPlane(cam.transform.position - icon.position, Vector3.up);
                    if (toCamera.sqrMagnitude > 0.0001f) icon.rotation = Quaternion.LookRotation(-toCamera, Vector3.up);
                }
                icon.localScale = Vector3.one * (hovered ? 0.26f : 0.22f);
            }
        }
    }
}

using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TherapistVR
{
    /// <summary>
    /// In-headset control panel, used for solo testing and as a fallback when the web panel
    /// is unavailable. Hidden by default so the patient doesn't see controls during a session;
    /// toggled with the left controller menu button (F4 in the editor).
    /// Should be parented to the XR Origin so it follows the patient between environments.
    /// </summary>
    public class ControlPanel : MonoBehaviour
    {
        [SerializeField] GameObject panel;
        [SerializeField] TMP_Text status;
        [SerializeField] bool startVisible;
        [SerializeField] float distanceFromHead = 0.7f;
        [SerializeField] float heightBelowEyes = 0.15f;

        InputAction toggle;
        SessionController session;

        void OnEnable()
        {
            toggle = new InputAction("TogglePanel", InputActionType.Button, "<XRController>{LeftHand}/{MenuButton}");
            toggle.AddBinding("<Keyboard>/f4"); // Tab is used by the XR Interaction Simulator
            toggle.performed += _ => SetVisible(!panel.activeSelf);
            toggle.Enable();
        }

        void OnDisable() => toggle?.Dispose();

        void Start()
        {
            session = SessionController.Instance;
            if (session != null) session.StateChanged += Refresh;
            if (FirebaseRelay.Instance != null) FirebaseRelay.Instance.StatusChanged += Refresh;
            SetVisible(startVisible);
        }

        void OnDestroy()
        {
            if (session != null) session.StateChanged -= Refresh;
            if (FirebaseRelay.Instance != null) FirebaseRelay.Instance.StatusChanged -= Refresh;
        }

        public void SetVisible(bool visible)
        {
            if (visible) PlaceInFrontOfHead();
            panel.SetActive(visible);
            Refresh();
        }

        void PlaceInFrontOfHead()
        {
            var head = Camera.main;
            if (head == null) return;

            Vector3 forward = Vector3.ProjectOnPlane(head.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.001f) forward = Vector3.ProjectOnPlane(head.transform.up, Vector3.up);
            forward.Normalize();

            Vector3 position = head.transform.position + forward * distanceFromHead + Vector3.down * heightBelowEyes;
            panel.transform.SetPositionAndRotation(position, Quaternion.LookRotation(forward, Vector3.up));
        }

        void Refresh()
        {
            if (status == null || session == null || !panel.activeSelf) return;

            string place = session.State switch
            {
                SessionState.SafeSpace => session.CurrentSeatName != null ? $"Safe space · {session.CurrentSeatName}" : "Safe space",
                SessionState.Exposure => "Exposure",
                _ => "Transitioning…",
            };

            var car = session.ExposureObject;
            string carText = car.IsVisible ? $"Car visible · {car.TargetDistance:0} m" : $"Car hidden · {car.TargetDistance:0} m";

            var timer = session.Timer;
            string timerText = timer.IsRunning ? $"Timer {Mathf.CeilToInt(timer.Remaining)} s" : "Timer off";

            status.text = $"{place}   |   {carText}   |   {timerText}";

            var relay = FirebaseRelay.Instance;
            if (relay != null && relay.Status != FirebaseRelay.ConnectionStatus.NotConfigured)
                status.text += $"\nWeb dashboard code {relay.SessionCode} · {relay.Status}";
        }
    }
}

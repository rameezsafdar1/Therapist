using UnityEngine;
using UnityEngine.InputSystem;

namespace TherapistVR
{
    /// <summary>
    /// Lets the patient trigger an emergency return themselves by holding both grip
    /// buttons. Works without the therapist or any network connection.
    /// </summary>
    public class PatientSafetyExit : MonoBehaviour
    {
        [SerializeField] float holdSeconds = 2f;

        InputAction leftGrip;
        InputAction rightGrip;
        float held;

        void OnEnable()
        {
            leftGrip = new InputAction("LeftGrip", InputActionType.Button, "<XRController>{LeftHand}/{GripButton}");
            rightGrip = new InputAction("RightGrip", InputActionType.Button, "<XRController>{RightHand}/{GripButton}");
            leftGrip.Enable();
            rightGrip.Enable();
        }

        void OnDisable()
        {
            leftGrip?.Dispose();
            rightGrip?.Dispose();
        }

        void Update()
        {
            if (leftGrip.IsPressed() && rightGrip.IsPressed())
            {
                held += Time.unscaledDeltaTime;
                if (held >= holdSeconds)
                {
                    held = float.NegativeInfinity; // fire once per hold
                    SessionLog.Write("Patient triggered safety exit");
                    SessionController.Instance?.Submit(CommandType.EmergencyReturn);
                }
            }
            else
            {
                held = 0f;
            }
        }
    }
}

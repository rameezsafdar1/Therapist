using UnityEngine;
using UnityEngine.InputSystem;

namespace TherapistVR
{
    /// <summary>
    /// Therapist shortcuts on the Quest controllers, equivalent to the F-keys in DebugKeyboardControls.
    /// Every shortcut needs the LEFT TRIGGER held as a modifier, so the patient can't fire one by accident.
    ///   Left trigger + Right A ........ go to exposure        (F1)
    ///   Left trigger + Right B ........ return to safe space  (F2)
    ///   Left trigger + Left X ......... show / hide car       (F3)
    ///   Left trigger + Left Y ......... cycle distance 5/10/30/50 m (F5–F8)
    ///   Left trigger + Right stick click .. start 30 s timer  (F9)
    ///   Left trigger + Left stick click ... stop timer
    /// Emergency return is unchanged: hold both grips for 2 s (PatientSafetyExit).
    /// Created automatically at startup; no scene setup needed.
    /// </summary>
    public class ControllerShortcuts : MonoBehaviour
    {
        static readonly float[] Distances = { 5f, 10f, 30f, 50f };

        InputAction modifier, exposure, returnSafe, toggleCar, cycleDistance, startTimer, stopTimer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (FindAnyObjectByType<SessionController>() == null) return;
            if (FindAnyObjectByType<ControllerShortcuts>() != null) return;
            new GameObject("ControllerShortcuts").AddComponent<ControllerShortcuts>();
        }

        static InputAction Button(string path) => new InputAction(type: InputActionType.Button, binding: path);

        void OnEnable()
        {
            modifier = Button("<XRController>{LeftHand}/{TriggerButton}");
            exposure = Button("<XRController>{RightHand}/{PrimaryButton}");
            returnSafe = Button("<XRController>{RightHand}/{SecondaryButton}");
            toggleCar = Button("<XRController>{LeftHand}/{PrimaryButton}");
            cycleDistance = Button("<XRController>{LeftHand}/{SecondaryButton}");
            startTimer = Button("<XRController>{RightHand}/{Primary2DAxisClick}");
            stopTimer = Button("<XRController>{LeftHand}/{Primary2DAxisClick}");

            foreach (var a in All) a.Enable();
        }

        void OnDisable()
        {
            foreach (var a in All) a?.Dispose();
        }

        InputAction[] All => new[] { modifier, exposure, returnSafe, toggleCar, cycleDistance, startTimer, stopTimer };

        void Update()
        {
            var session = SessionController.Instance;
            if (session == null || !modifier.IsPressed()) return;

            if (exposure.WasPressedThisFrame()) session.Submit(CommandType.GoToExposure);
            if (returnSafe.WasPressedThisFrame()) session.Submit(CommandType.ReturnToSafeSpace);
            if (toggleCar.WasPressedThisFrame())
                session.Submit(session.ExposureObject.IsVisible ? CommandType.HideObject : CommandType.ShowObject);
            if (cycleDistance.WasPressedThisFrame()) session.Submit(CommandType.SetDistance, NextDistance(session.ExposureObject.TargetDistance));
            if (startTimer.WasPressedThisFrame()) session.Submit(CommandType.StartTimer, seconds: 30f);
            if (stopTimer.WasPressedThisFrame()) session.Submit(CommandType.StopTimer);
        }

        static float NextDistance(float current)
        {
            foreach (var d in Distances)
                if (d > current + 0.01f) return d;
            return Distances[0];
        }
    }
}

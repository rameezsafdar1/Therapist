using UnityEngine;
using UnityEngine.InputSystem;

namespace TherapistVR
{
    /// <summary>
    /// Keyboard shortcuts for testing in the editor (or with a keyboard paired to the headset).
    /// Uses F-keys because letters and digits are taken by the XR Interaction Simulator.
    /// F1 exposure · F2 return · F3 show/hide · F5–F8 distance 5/10/30/50 m · F9/F10 timer 30/60 s · Esc emergency
    /// (F4 toggles the control panel, see ControlPanel.)
    /// </summary>
    public class DebugKeyboardControls : MonoBehaviour
    {
        void Update()
        {
            var keyboard = Keyboard.current;
            var session = SessionController.Instance;
            if (keyboard == null || session == null) return;

            if (keyboard.escapeKey.wasPressedThisFrame) session.Submit(CommandType.EmergencyReturn);
            if (keyboard.f1Key.wasPressedThisFrame) session.Submit(CommandType.GoToExposure);
            if (keyboard.f2Key.wasPressedThisFrame) session.Submit(CommandType.ReturnToSafeSpace);
            if (keyboard.f3Key.wasPressedThisFrame)
                session.Submit(session.ExposureObject.IsVisible ? CommandType.HideObject : CommandType.ShowObject);

            if (keyboard.f5Key.wasPressedThisFrame) session.Submit(CommandType.SetDistance, 5f);
            if (keyboard.f6Key.wasPressedThisFrame) session.Submit(CommandType.SetDistance, 10f);
            if (keyboard.f7Key.wasPressedThisFrame) session.Submit(CommandType.SetDistance, 30f);
            if (keyboard.f8Key.wasPressedThisFrame) session.Submit(CommandType.SetDistance, 50f);

            if (keyboard.f9Key.wasPressedThisFrame) session.Submit(CommandType.StartTimer, seconds: 30f);
            if (keyboard.f10Key.wasPressedThisFrame) session.Submit(CommandType.StartTimer, seconds: 60f);
        }
    }
}

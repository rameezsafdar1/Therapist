using System;
using UnityEngine;

namespace TherapistVR
{
    /// <summary>
    /// A single instruction for the session. Every control surface (in-headset panel,
    /// keyboard, web panel, and later the AI parser) produces these, so the scene only
    /// ever has one code path to change state.
    /// JSON shape: {"type":"SetDistance","meters":30} / {"type":"StartTimer","seconds":60} / {"type":"GoToSeat","target":"Window"}
    /// </summary>
    [Serializable]
    public class SessionCommand
    {
        public string type;
        public float meters;
        public float seconds;
        public string target;

        public SessionCommand() { }

        public SessionCommand(CommandType type, float meters = 0f, float seconds = 0f, string target = null)
        {
            this.type = type.ToString();
            this.meters = meters;
            this.seconds = seconds;
            this.target = target;
        }

        public bool TryGetType(out CommandType commandType) =>
            Enum.TryParse(type, true, out commandType);

        public static bool TryParse(string json, out SessionCommand command)
        {
            command = null;
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                command = JsonUtility.FromJson<SessionCommand>(json);
                return command != null && command.TryGetType(out _);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        public string ToJson() => JsonUtility.ToJson(this);

        public override string ToString() => ToJson();
    }

    public enum CommandType
    {
        GoToExposure,
        ReturnToSafeSpace,
        EmergencyReturn,
        ShowObject,
        HideObject,
        SetDistance,
        StartTimer,
        StopTimer,
        GoToSeat, // target = seat name, e.g. "Window"
    }
}

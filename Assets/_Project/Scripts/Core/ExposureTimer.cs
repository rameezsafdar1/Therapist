using System;
using UnityEngine;

namespace TherapistVR
{
    public class ExposureTimer : MonoBehaviour
    {
        public bool IsRunning { get; private set; }
        public float Duration { get; private set; }
        public float Remaining { get; private set; }

        /// <summary>Raised when the timer starts, stops, or its whole-second value changes.</summary>
        public event Action Changed;
        public event Action Completed;

        int lastWholeSecond = -1;

        public void StartTimer(float seconds)
        {
            if (seconds <= 0f) return;
            Duration = seconds;
            Remaining = seconds;
            IsRunning = true;
            lastWholeSecond = Mathf.CeilToInt(seconds);
            SessionLog.Write($"Timer started: {seconds:0}s");
            Changed?.Invoke();
        }

        public void StopTimer()
        {
            if (!IsRunning) return;
            IsRunning = false;
            Remaining = 0f;
            SessionLog.Write("Timer stopped");
            Changed?.Invoke();
        }

        void Update()
        {
            if (!IsRunning) return;

            Remaining -= Time.unscaledDeltaTime;
            if (Remaining <= 0f)
            {
                Remaining = 0f;
                IsRunning = false;
                Changed?.Invoke();
                Completed?.Invoke();
                return;
            }

            int whole = Mathf.CeilToInt(Remaining);
            if (whole != lastWholeSecond)
            {
                lastWholeSecond = whole;
                Changed?.Invoke();
            }
        }
    }
}

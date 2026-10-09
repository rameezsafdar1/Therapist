using System;
using System.Collections.Generic;
using UnityEngine;

namespace TherapistVR
{
    /// <summary>
    /// Timestamped record of what happened during a session. Kept in memory for now;
    /// later milestones can export it alongside SUDS ratings.
    /// </summary>
    public static class SessionLog
    {
        public readonly struct Entry
        {
            public readonly DateTime Time;
            public readonly string Message;

            public Entry(DateTime time, string message)
            {
                Time = time;
                Message = message;
            }

            public override string ToString() => $"{Time:HH:mm:ss} {Message}";
        }

        static readonly List<Entry> entries = new List<Entry>();

        public static IReadOnlyList<Entry> Entries => entries;

        public static event Action<Entry> Written;

        public static void Write(string message)
        {
            var entry = new Entry(DateTime.Now, message);
            entries.Add(entry);
            Debug.Log($"[Session] {entry}");
            Written?.Invoke(entry);
        }
    }
}

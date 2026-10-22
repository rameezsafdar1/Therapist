using System;
using System.Collections.Concurrent;
using System.Text;
using UnityEngine.Networking;

namespace TherapistVR
{
    /// <summary>
    /// Parses a Server-Sent Events response (Firebase REST streaming) as it arrives.
    /// Completed events are queued so the owner can drain them on the main thread.
    /// </summary>
    public class EventStreamHandler : DownloadHandlerScript
    {
        public readonly struct StreamEvent
        {
            public readonly string Name;
            public readonly string Data;

            public StreamEvent(string name, string data)
            {
                Name = name;
                Data = data;
            }
        }

        public readonly ConcurrentQueue<StreamEvent> Events = new ConcurrentQueue<StreamEvent>();

        /// <summary>Realtime timestamp of the last bytes received, for stall detection.</summary>
        public double LastReceived { get; private set; }

        readonly Decoder decoder = Encoding.UTF8.GetDecoder();
        readonly StringBuilder line = new StringBuilder();
        readonly StringBuilder eventData = new StringBuilder();
        char[] chars = new char[16 * 1024];
        string eventName;

        public EventStreamHandler() : base(new byte[16 * 1024])
        {
            LastReceived = UnityEngine.Time.realtimeSinceStartupAsDouble;
        }

        protected override bool ReceiveData(byte[] bytes, int length)
        {
            if (bytes == null || length <= 0) return true;
            LastReceived = UnityEngine.Time.realtimeSinceStartupAsDouble;

            int needed = decoder.GetCharCount(bytes, 0, length);
            if (chars.Length < needed) chars = new char[needed];
            int count = decoder.GetChars(bytes, 0, length, chars, 0);

            for (int i = 0; i < count; i++)
            {
                char c = chars[i];
                if (c == '\n')
                {
                    ProcessLine(line.ToString());
                    line.Clear();
                }
                else if (c != '\r')
                {
                    line.Append(c);
                }
            }
            return true;
        }

        void ProcessLine(string text)
        {
            if (text.Length == 0)
            {
                if (eventName != null) Events.Enqueue(new StreamEvent(eventName, eventData.ToString()));
                eventName = null;
                eventData.Clear();
            }
            else if (text.StartsWith("event:", StringComparison.Ordinal))
            {
                eventName = text.Substring(6).Trim();
            }
            else if (text.StartsWith("data:", StringComparison.Ordinal))
            {
                if (eventData.Length > 0) eventData.Append('\n');
                eventData.Append(text.Substring(5).TrimStart());
            }
        }
    }
}

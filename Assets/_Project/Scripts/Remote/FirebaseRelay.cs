using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace TherapistVR
{
    /// <summary>
    /// Links the session to the therapist's web dashboard through Firebase Realtime Database.
    /// The headset owns sessions/{code}: it publishes state, a heartbeat and the session log there,
    /// and streams sessions/{code}/commands, submitting each command and deleting it once handled.
    /// Uses the REST API rather than the Firebase SDK, which needs Google Play Services (absent on Quest).
    /// </summary>
    public class FirebaseRelay : MonoBehaviour
    {
        public enum ConnectionStatus { NotConfigured, Connecting, Online, Offline }

        public static FirebaseRelay Instance { get; private set; }

        [Header("Firebase project (same values as Dashboard/public/config.js)")]
        [Tooltip("e.g. https://my-project-default-rtdb.europe-west1.firebasedatabase.app")]
        [SerializeField] string databaseUrl = "";
        [SerializeField] string apiKey = "";
        [Tooltip("Local mock server for testing, e.g. http://localhost:9000. Leave empty to use Firebase.")]
        [SerializeField] string mockServer = "";

        [Header("Clinic link")]
        [Tooltip("Set one per client build (right-click this component > New clinic link). The headset announces " +
                 "itself under this ID, so the client's dashboard link finds and connects to it without a code.")]
        [SerializeField] string clinicId = "";

        [Header("Timing")]
        [SerializeField] float heartbeatSeconds = 3f;
        [Tooltip("Commands older than this are dropped, e.g. buttons pressed while the headset was asleep.")]
        [SerializeField] float staleCommandSeconds = 15f;
        [Tooltip("Firebase sends a keep-alive every 30 s; reconnect if nothing arrives for this long.")]
        [SerializeField] float streamStallSeconds = 75f;

        const string CodeKey = "relay.code";
        const string RefreshTokenKey = "relay.refreshToken";
        const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O or 1/I

        public ConnectionStatus Status { get; private set; } = ConnectionStatus.NotConfigured;
        public string SessionCode { get; private set; }

        /// <summary>Raised on the main thread when <see cref="Status"/> or <see cref="SessionCode"/> changes.</summary>
        public event Action StatusChanged;

        struct Write
        {
            public string Method, Path, Body;
        }

        readonly Queue<Write> outbox = new Queue<Write>();
        readonly HashSet<string> handledCommands = new HashSet<string>();
        SessionController session;
        UnityWebRequest stream;
        EventStreamHandler streamHandler;
        string idToken, refreshToken, uid;
        double tokenExpiresAt, nextHeartbeat;
        long serverClockOffsetMs;
        bool serverClockKnown, stateDirty, sessionReset, canWrite, forceReconnect;

        bool Configured => (!string.IsNullOrWhiteSpace(databaseUrl) && !string.IsNullOrWhiteSpace(apiKey)) || !string.IsNullOrWhiteSpace(mockServer);
        string DatabaseRoot => (string.IsNullOrWhiteSpace(mockServer) ? databaseUrl : mockServer).Trim().TrimEnd('/');
        string AuthHost => string.IsNullOrWhiteSpace(mockServer) ? "https://identitytoolkit.googleapis.com" : DatabaseRoot;
        string TokenHost => string.IsNullOrWhiteSpace(mockServer) ? "https://securetoken.googleapis.com" : DatabaseRoot;
        static double Now => Time.realtimeSinceStartupAsDouble;

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            SessionLog.Written += OnLogWritten;
        }

        void Start()
        {
            if (!Configured)
            {
                Debug.LogWarning("[Relay] Firebase is not configured; the web dashboard is unavailable.");
                return;
            }

            SessionCode = PlayerPrefs.GetString(CodeKey, "");
            if (SessionCode.Length != 6) SetCode(NewCode());
            refreshToken = PlayerPrefs.GetString(RefreshTokenKey, "");

            session = SessionController.Instance;
            if (session != null) session.StateChanged += MarkStateDirty;

            StartCoroutine(Run());
            StartCoroutine(Writer());
            StartCoroutine(StateWriter());
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            SessionLog.Written -= OnLogWritten;
            if (session != null) session.StateChanged -= MarkStateDirty;
            StopStream();
        }

        void OnApplicationPause(bool paused)
        {
            // The stream rarely survives the headset sleeping; reconnect straight away on wake.
            if (!paused) forceReconnect = true;
        }

        void Update()
        {
            if (streamHandler == null) return;
            while (streamHandler != null && streamHandler.Events.TryDequeue(out var e))
                HandleStreamEvent(e.Name, e.Data);
        }

        // ---------------------------------------------------------------- connection

        IEnumerator Run()
        {
            float retry = 1f;
            while (true)
            {
                SetStatus(ConnectionStatus.Connecting);
                canWrite = false;

                yield return SignIn();
                if (idToken != null) yield return ClaimSession();
                if (canWrite) yield return Heartbeat();

                if (!canWrite)
                {
                    SetStatus(ConnectionStatus.Offline);
                    yield return new WaitForSecondsRealtime(retry);
                    retry = Mathf.Min(retry * 2f, 30f);
                    continue;
                }

                if (!sessionReset)
                {
                    // A fresh app run starts a fresh session: drop old commands and log.
                    yield return Send("DELETE", "commands", null);
                    yield return Send("DELETE", "log", null);
                    sessionReset = true;
                }

                stateDirty = true;
                forceReconnect = false;
                StartStream();

                while (stream != null && !stream.isDone && !forceReconnect
                       && Now < tokenExpiresAt - 300 && Now - streamHandler.LastReceived < streamStallSeconds)
                    yield return null;

                bool expired = Now >= tokenExpiresAt - 300;
                if (stream != null && stream.isDone && stream.result != UnityWebRequest.Result.Success)
                    Debug.LogWarning($"[Relay] Stream closed: {stream.responseCode} {stream.error}");
                StopStream();
                canWrite = false;

                if (expired || forceReconnect)
                {
                    retry = 1f;
                    continue;
                }

                SetStatus(ConnectionStatus.Offline);
                yield return new WaitForSecondsRealtime(retry);
                retry = Mathf.Min(retry * 2f, 30f);
            }
        }

        IEnumerator SignIn()
        {
            idToken = null;

            if (!string.IsNullOrEmpty(refreshToken))
            {
                string form = "grant_type=refresh_token&refresh_token=" + UnityWebRequest.EscapeURL(refreshToken);
                using var req = Post($"{TokenHost}/v1/token?key={apiKey}", form, "application/x-www-form-urlencoded");
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success)
                {
                    var r = JObject.Parse(req.downloadHandler.text);
                    SetTokens((string)r["id_token"], (string)r["refresh_token"], (string)r["user_id"], (string)r["expires_in"]);
                    yield break;
                }
                Debug.LogWarning($"[Relay] Token refresh failed: {req.responseCode} {req.downloadHandler.text}");
                if (req.responseCode != 400) yield break; // network problem; keep the token and retry later
                refreshToken = null; // revoked or invalid; fall through to a new anonymous account
            }

            using (var req = Post($"{AuthHost}/v1/accounts:signUp?key={apiKey}", "{\"returnSecureToken\":true}", "application/json"))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"[Relay] Anonymous sign-in failed: {req.responseCode} {req.downloadHandler.text}");
                    yield break;
                }
                var r = JObject.Parse(req.downloadHandler.text);
                SetTokens((string)r["idToken"], (string)r["refreshToken"], (string)r["localId"], (string)r["expiresIn"]);
            }
        }

        void SetTokens(string id, string refresh, string user, string expiresIn)
        {
            idToken = id;
            uid = user;
            tokenExpiresAt = Now + (double.TryParse(expiresIn, out var s) ? s : 3600);
            if (refresh != refreshToken)
            {
                refreshToken = refresh;
                PlayerPrefs.SetString(RefreshTokenKey, refresh);
                PlayerPrefs.Save();
            }
        }

        /// <summary>Writes our uid as the session owner. If another headset owns the code, pick a new one.</summary>
        IEnumerator ClaimSession()
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                long status = 0;
                yield return Send("PUT", "owner", JsonConvert.ToString(uid), (code, _) => status = code);
                if (status == 200)
                {
                    canWrite = true;
                    yield break;
                }
                if (status != 401 && status != 403) yield break; // network problem, retry later

                Debug.LogWarning($"[Relay] Code {SessionCode} belongs to another headset; choosing a new one.");
                SetCode(NewCode());
            }
        }

        IEnumerator Heartbeat()
        {
            nextHeartbeat = Now + heartbeatSeconds;
            double sentAt = Now;
            long status = 0;
            string body = null;
            yield return Send("PUT", "heartbeat", "{\".sv\":\"timestamp\"}", (code, text) => { status = code; body = text; });

            // The response holds the resolved server time, which lets us age incoming commands.
            if (status == 200 && long.TryParse(body, out long serverMs))
            {
                long localMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (long)((Now - sentAt) * 500);
                serverClockOffsetMs = serverMs - localMs;
                serverClockKnown = true;
            }
            else if (status == 401 || status == 403)
            {
                forceReconnect = true;
            }

            if (status == 200 && !string.IsNullOrWhiteSpace(clinicId))
            {
                var entry = new JObject
                {
                    ["seen"] = new JObject { [".sv"] = "timestamp" },
                    ["model"] = SystemInfo.deviceModel,
                    ["place"] = session != null ? session.State.ToString() : null,
                };
                yield return Send("PUT", $"/clinics/{clinicId.Trim()}/headsets/{SessionCode}", entry.ToString(Formatting.None));
            }
        }

        void StartStream()
        {
            streamHandler = new EventStreamHandler();
            stream = new UnityWebRequest(Url("commands"), "GET") { downloadHandler = streamHandler, disposeDownloadHandlerOnDispose = true };
            stream.SetRequestHeader("Accept", "text/event-stream");
            stream.SendWebRequest();
        }

        void StopStream()
        {
            if (stream == null) return;
            stream.Abort();
            stream.Dispose();
            stream = null;
            streamHandler = null;
        }

        // ---------------------------------------------------------------- incoming commands

        void HandleStreamEvent(string name, string json)
        {
            switch (name)
            {
                case "put":
                case "patch":
                    break;
                case "keep-alive":
                    return;
                default: // "cancel" (permission lost) or "auth_revoked" (token expired)
                    Debug.LogWarning($"[Relay] Stream event '{name}': {json}");
                    forceReconnect = true;
                    return;
            }

            if (Status != ConnectionStatus.Online)
            {
                SetStatus(ConnectionStatus.Online);
                SessionLog.Write($"Web dashboard link online (code {SessionCode})");
            }

            JObject message;
            try { message = JObject.Parse(json); }
            catch (JsonException) { return; }

            string path = (string)message["path"] ?? "/";
            var data = message["data"];
            if (data == null || data.Type == JTokenType.Null) return;

            if (path == "/")
            {
                if (data is JObject children)
                    foreach (var child in children.Properties())
                        HandleCommand(child.Name, child.Value);
            }
            else
            {
                string key = path.Trim('/');
                if (!key.Contains("/")) HandleCommand(key, data);
            }
        }

        void HandleCommand(string key, JToken token)
        {
            if (!(token is JObject obj) || !handledCommands.Add(key)) return;
            outbox.Enqueue(new Write { Method = "DELETE", Path = "commands/" + key });

            if (serverClockKnown && obj["at"]?.Type == JTokenType.Integer)
            {
                long ageMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + serverClockOffsetMs - (long)obj["at"];
                if (ageMs > staleCommandSeconds * 1000)
                {
                    SessionLog.Write($"Dropped stale web command {(string)obj["type"]} ({ageMs / 1000} s old)");
                    return;
                }
            }

            var command = obj.ToObject<SessionCommand>();
            if (session != null) session.Submit(command);
        }

        // ---------------------------------------------------------------- outgoing state

        void MarkStateDirty() => stateDirty = true;

        void OnLogWritten(SessionLog.Entry entry)
        {
            if (!Configured) return;
            var body = new JObject { ["t"] = new JObject { [".sv"] = "timestamp" }, ["m"] = entry.Message };
            outbox.Enqueue(new Write { Method = "POST", Path = "log", Body = body.ToString(Formatting.None) });
        }

        /// <summary>
        /// State has its own lane so the dashboard sees a change without waiting behind log writes.
        /// One request at a time; if the state changes meanwhile, the latest is sent next.
        /// </summary>
        IEnumerator StateWriter()
        {
            while (true)
            {
                if (!canWrite || !sessionReset || !stateDirty)
                {
                    yield return null;
                    continue;
                }

                stateDirty = false;
                long status = 0;
                yield return Send("PUT", "state", StateJson(), (code, _) => status = code);
                if (status != 200)
                {
                    stateDirty = true;
                    yield return new WaitForSecondsRealtime(1f);
                }
            }
        }

        /// <summary>Sends heartbeats and queued writes one at a time, so log entries keep their order.</summary>
        IEnumerator Writer()
        {
            while (true)
            {
                if (!canWrite || !sessionReset)
                {
                    yield return null;
                    continue;
                }

                if (Now >= nextHeartbeat)
                {
                    yield return Heartbeat();
                }
                else if (outbox.Count > 0)
                {
                    var write = outbox.Peek();
                    long status = 0;
                    yield return Send(write.Method, write.Path, write.Body, (code, _) => status = code);
                    if (status == 200 || status == 400) outbox.Dequeue(); // 400 = rejected; retrying won't help
                    else yield return new WaitForSecondsRealtime(1f);
                }
                else
                {
                    yield return null;
                }
            }
        }

        string StateJson()
        {
            if (session == null) return "null";
            var car = session.ExposureObject;
            var timer = session.Timer;
            var state = new JObject
            {
                ["place"] = session.State.ToString(),
                ["seat"] = session.CurrentSeatName,
                ["seats"] = new JArray(session.SeatNames),
                ["carVisible"] = car.IsVisible,
                ["distance"] = Math.Round(car.TargetDistance, 1),
                ["minDistance"] = car.MinDistance,
                ["maxDistance"] = car.MaxDistance,
                ["timerRunning"] = timer.IsRunning,
                ["timerRemaining"] = Mathf.CeilToInt(timer.Remaining),
                ["timerDuration"] = Mathf.RoundToInt(timer.Duration),
            };
            return state.ToString(Formatting.None);
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>Paths are relative to sessions/{code}, or to the database root when they start with '/'.</summary>
        string Url(string path) => path.StartsWith("/")
            ? $"{DatabaseRoot}{path}.json?auth={idToken}"
            : $"{DatabaseRoot}/sessions/{SessionCode}/{path}.json?auth={idToken}";

        /// <summary>The dashboard link to send a client: Firebase Hosting for this project, plus the clinic ID.</summary>
        public string DashboardLink
        {
            get
            {
                if (!Uri.TryCreate(databaseUrl.Trim(), UriKind.Absolute, out var uri)) return null;
                string project = uri.Host.Split('.')[0].Replace("-default-rtdb", "");
                string clinic = clinicId.Trim();
                return clinic.Length > 0 ? $"https://{project}.web.app/?clinic={clinic}" : $"https://{project}.web.app/";
            }
        }

#if UNITY_EDITOR
        [ContextMenu("New clinic link (copies it)")]
        void NewClinicLink()
        {
            UnityEditor.Undo.RecordObject(this, "New clinic link");
            var bytes = new byte[12];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            clinicId = Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_'); // 16 URL-safe characters
            UnityEditor.EditorUtility.SetDirty(this);
            CopyDashboardLink();
        }

        [ContextMenu("Copy dashboard link")]
        void CopyDashboardLink()
        {
            GUIUtility.systemCopyBuffer = DashboardLink;
            Debug.Log($"[Relay] Dashboard link copied: {DashboardLink}");
        }
#endif

        IEnumerator Send(string method, string path, string json, Action<long, string> done = null)
        {
            using var req = new UnityWebRequest(Url(path), method) { downloadHandler = new DownloadHandlerBuffer(), timeout = 10 };
            if (json != null)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                req.SetRequestHeader("Content-Type", "application/json");
            }
            yield return req.SendWebRequest();

            if (req.result != UnityWebRequest.Result.Success)
                Debug.LogWarning($"[Relay] {method} {path} failed: {req.responseCode} {req.error} {req.downloadHandler.text}");
            done?.Invoke(req.responseCode, req.downloadHandler.text);
        }

        static UnityWebRequest Post(string url, string body, string contentType)
        {
            var req = new UnityWebRequest(url, "POST")
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = 10,
            };
            req.SetRequestHeader("Content-Type", contentType);
            return req;
        }

        void SetStatus(ConnectionStatus status)
        {
            if (Status == status) return;
            Status = status;
            StatusChanged?.Invoke();
        }

        void SetCode(string code)
        {
            SessionCode = code;
            PlayerPrefs.SetString(CodeKey, code);
            PlayerPrefs.Save();
            StatusChanged?.Invoke();
        }

        static string NewCode()
        {
            var chars = new char[6];
            for (int i = 0; i < chars.Length; i++)
                chars[i] = CodeAlphabet[UnityEngine.Random.Range(0, CodeAlphabet.Length)];
            return new string(chars);
        }
    }
}

using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using UnityEngine;
using IAVA.TTS;
using IAVA.Character;

namespace IAVA.Core
{
    /// <summary>
    /// HTTP server running inside Unity (FR-06, FR-07, FR-08).
    /// Uses .NET HttpListener — no external packages needed.
    ///
    /// Endpoints:
    ///   POST /stream    — send text for character to speak
    ///   GET  /poll      — get current agent state
    ///   POST /interrupt — stop speaking (halt or redirect mode)
    ///
    /// Runs on a background thread; all Unity API calls are
    /// marshalled back to the main thread via a queue.
    ///
    /// Attach to CharacterRig alongside AgentFSM, TTSManager,
    /// LipSyncController.
    /// </summary>
    public class AgentHTTPServer : MonoBehaviour
    {
        [Header("Server Config")]
        [SerializeField] private int port = 5000;

        [Header("Dependencies")]
        [SerializeField] private AgentFSM         fsm;
        [SerializeField] private TTSManager       ttsManager;
        [SerializeField] private LipSyncController lipSync;
        [SerializeField] private BehaviourController behaviourController;

        private HttpListener _listener;
        private Thread       _listenerThread;
        private bool         _running;

        // Thread-safe queue for actions to run on Unity main thread
        private readonly System.Collections.Generic.Queue<Action> _mainThreadQueue
            = new System.Collections.Generic.Queue<Action>();
        private readonly object _queueLock = new object();

        // Tracks current spoken/pending text for /poll
        private string _currentText  = "";
        private string _pendingText  = "";

        private void Start()
        {
            StartServer();
        }

        private void OnDestroy()
        {
            StopServer();
        }

        private void Update()
        {
            // Drain the main-thread action queue
            lock (_queueLock)
            {
                while (_mainThreadQueue.Count > 0)
                    _mainThreadQueue.Dequeue()?.Invoke();
            }
        }

        // ── Server lifecycle ─────────────────────────────────────────────────

        private void StartServer()
        {
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://localhost:{port}/");
                _listener.Start();
                _running = true;

                _listenerThread = new Thread(ListenLoop) { IsBackground = true };
                _listenerThread.Start();

                Debug.Log($"[AgentHTTPServer] Listening on http://localhost:{port}/");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AgentHTTPServer] Failed to start: {ex.Message}");
            }
        }

        private void StopServer()
        {
            _running = false;
            try { _listener?.Stop(); } catch { }
        }

        // ── Listener loop (background thread) ────────────────────────────────

        private void ListenLoop()
        {
            while (_running)
            {
                try
                {
                    HttpListenerContext ctx = _listener.GetContext();
                    ThreadPool.QueueUserWorkItem(_ => HandleRequest(ctx));
                }
                catch (HttpListenerException)
                {
                    // Normal on shutdown
                    break;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"[AgentHTTPServer] Listener error: {ex.Message}");
                }
            }
        }

        // ── Request dispatcher ────────────────────────────────────────────────

        private void HandleRequest(HttpListenerContext ctx)
        {
            string method = ctx.Request.HttpMethod.ToUpper();
            string path   = ctx.Request.Url.AbsolutePath.ToLower().TrimEnd('/');

            try
            {
                if      (method == "POST" && path == "/stream")    HandleStream(ctx);
                else if (method == "GET"  && path == "/poll")      HandlePoll(ctx);
                else if (method == "POST" && path == "/interrupt")  HandleInterrupt(ctx);
                else if (method == "GET"  && path == "/health")    SendJson(ctx, 200, "{\"status\":\"ok\"}");
                else    SendJson(ctx, 404, "{\"error\":\"Not found\"}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AgentHTTPServer] Handler error: {ex.Message}");
                SendJson(ctx, 500, $"{{\"error\":\"{ex.Message}\"}}");
            }
        }

        // ── POST /stream ──────────────────────────────────────────────────────

        private void HandleStream(HttpListenerContext ctx)
        {
            string body = ReadBody(ctx);
            string text = ExtractJsonField(body, "text");

            if (string.IsNullOrWhiteSpace(text))
            {
                SendJson(ctx, 400, "{\"error\":\"Missing 'text' field\"}");
                return;
            }

            // Validate state — only accept stream in Idle or Interrupted
            AgentState state = fsm.CurrentState;
            if (state != AgentState.Idle && state != AgentState.Interrupted)
            {
                SendJson(ctx, 409,
                    $"{{\"error\":\"Cannot stream in state {state}\"}}");
                return;
            }

            SendJson(ctx, 200, "{\"status\":\"accepted\"}");

            // Execute on main thread (Unity APIs not thread-safe)
            EnqueueMainThread(() =>
            {
                _pendingText = text;
                AgentState targetState = state == AgentState.Interrupted
                    ? AgentState.Resuming
                    : AgentState.Processing;

                fsm.TryTransitionTo(targetState);
                ttsManager.Speak(text);
                _currentText = text;
                _pendingText = "";
                fsm.TryTransitionTo(AgentState.Speaking);
            });
        }

        // ── GET /poll ─────────────────────────────────────────────────────────

        private void HandlePoll(HttpListenerContext ctx)
        {
            // Read audio position on main thread — but /poll needs to be fast
            // so we read cached values rather than blocking
            float audioPos = 0f;

            // Build response — FSM state is thread-safe to read
            string json = fsm.GetStatusJson(_currentText, _pendingText, audioPos);
            SendJson(ctx, 200, json);
        }

        // ── POST /interrupt ───────────────────────────────────────────────────

        private void HandleInterrupt(HttpListenerContext ctx)
        {
            string body = ReadBody(ctx);
            string mode = ExtractJsonField(body, "mode"); // "halt" or "redirect"
            if (string.IsNullOrEmpty(mode)) mode = "halt";

            AgentState state = fsm.CurrentState;
            if (state != AgentState.Speaking)
            {
                SendJson(ctx, 409,
                    $"{{\"error\":\"Cannot interrupt in state {state}\"}}");
                return;
            }

            SendJson(ctx, 200, $"{{\"status\":\"interrupting\",\"mode\":\"{mode}\"}}");

            // Execute five-step interrupt cascade on main thread (FR-10)
            EnqueueMainThread(() => ExecuteInterruptCascade(mode));
        }

        // ── Five-step interrupt cascade (FR-10) ──────────────────────────────

        private void ExecuteInterruptCascade(string mode)
        {
            Debug.Log($"[AgentHTTPServer] Interrupt cascade — mode: {mode}");

            // Step 1: Audio fade-out (immediate stop for now — fade needs coroutine)
            ttsManager.Stop();

            // Step 2: Animation blend-to-neutral
            lipSync.StopLipSync();

            // Step 3: Behaviour queue cancellation
            if (behaviourController != null)
                behaviourController.CancelAll();

            // Step 4: State recording (FR-16)
            fsm.RecordInterrupt(0, 0f, "");

            // Step 5: State transition
            fsm.TryTransitionTo(AgentState.Interrupted);

            if (mode == "halt")
            {
                // Halt: stay Interrupted, wait for next /stream
                fsm.TryTransitionTo(AgentState.Idle);
            }
            // Redirect: stay in Interrupted, awaiting new /stream call
        }

        // ── Utilities ─────────────────────────────────────────────────────────

        private void EnqueueMainThread(Action action)
        {
            lock (_queueLock)
                _mainThreadQueue.Enqueue(action);
        }

        private void SendJson(HttpListenerContext ctx, int statusCode, string json)
        {
            try
            {
                byte[] buffer = Encoding.UTF8.GetBytes(json);
                ctx.Response.StatusCode  = statusCode;
                ctx.Response.ContentType = "application/json";
                ctx.Response.ContentLength64 = buffer.Length;
                ctx.Response.Headers.Add("Access-Control-Allow-Origin", "*");
                ctx.Response.OutputStream.Write(buffer, 0, buffer.Length);
                ctx.Response.OutputStream.Close();
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AgentHTTPServer] SendJson error: {ex.Message}");
            }
        }

        private string ReadBody(HttpListenerContext ctx)
        {
            try
            {
                using (var reader = new StreamReader(
                    ctx.Request.InputStream, ctx.Request.ContentEncoding))
                    return reader.ReadToEnd();
            }
            catch { return ""; }
        }

        /// <summary>
        /// Minimal JSON field extractor — avoids a JSON library dependency.
        /// Finds "key":"value" or "key":value patterns.
        /// </summary>
        private string ExtractJsonField(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return "";

            string search = $"\"{key}\"";
            int keyIdx = json.IndexOf(search, StringComparison.OrdinalIgnoreCase);
            if (keyIdx < 0) return "";

            int colonIdx = json.IndexOf(':', keyIdx + search.Length);
            if (colonIdx < 0) return "";

            int valueStart = colonIdx + 1;
            while (valueStart < json.Length && json[valueStart] == ' ')
                valueStart++;

            if (valueStart >= json.Length) return "";

            if (json[valueStart] == '"')
            {
                // String value
                int end = json.IndexOf('"', valueStart + 1);
                if (end < 0) return "";
                return json.Substring(valueStart + 1, end - valueStart - 1);
            }
            else
            {
                // Non-string value (number, bool)
                int end = valueStart;
                while (end < json.Length &&
                       json[end] != ',' && json[end] != '}' && json[end] != ']')
                    end++;
                return json.Substring(valueStart, end - valueStart).Trim();
            }
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FireDrill.Core;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FireDrill.Runtime
{
    public enum ServerMode { Disabled, Connecting, Online, Offline }

    /// <summary>Device status pushed over the WebSocket every ws_status_interval_s (명세서 14.6).</summary>
    public readonly struct DeviceStatus
    {
        public readonly string RunId, State, Zone;
        public readonly float T, Fed;
        public readonly int Stage;
        /// <summary>v2 (I12), phone only: where the wearer is (align, put_on, ... end). Null on the PC.</summary>
        public readonly string Phase;
        public DeviceStatus(string runId, string state, float t, string zone, float fed, int stage, string phase = null)
        {
            RunId = runId; State = state; T = t; Zone = zone; Fed = fed; Stage = stage; Phase = phase;
        }
    }

    /// <summary>REST + WebSocket client (명세서 9장, 14.6).
    /// <list type="bullet">
    /// <item>Events go to the server in batches every upload_interval_s; (run_id, seq) makes resends harmless.</item>
    /// <item>4xx is not retried. 5xx / network errors are retried after retry_delays_s, then the client goes offline,
    /// keeps the queue and probes /health every offline_probe_s.</item>
    /// <item>WebSocket: status out, abort and ping in. While online and in a run, silence longer than ws_ping_timeout_s
    /// pauses the run (only when app_config.offline is false).</item>
    /// </list>
    /// The phone (v2) adds an outbox that survives a restart (<see cref="UseOutbox"/>), sessions on a map version, run
    /// cancelling, and the other WebSocket messages (<see cref="MessageReceived"/>, <see cref="Post"/>).
    /// All network work runs on tasks; results are applied on the main thread in <see cref="Update"/>.</summary>
    public sealed class ServerClient : IRunIdSource, IDisposable
    {
        private readonly AppConfig _app;
        private readonly RuntimeConfig.NetworkSettings _net;
        private readonly float _runCreateWaitS;
        private readonly HttpClient _http;
        private readonly ConcurrentQueue<Action> _main = new ConcurrentQueue<Action>();
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        private readonly Queue<LogEvent> _queue = new Queue<LogEvent>();
        private readonly HashSet<string> _localRuns = new HashSet<string>();     // runs the server does not know
        private readonly List<(string runId, FinishRunRequest body)> _finishes = new List<(string, FinishRunRequest)>();
        private readonly List<(string runId, string reason)> _cancels = new List<(string, string)>();
        private bool _inFlight;
        private float _uploadTimer, _probeTimer, _statusTimer;
        private int _retry;
        private float _retryWait;
        private string _sessionId;

        private ClientWebSocket _ws;
        private bool _wsConnecting;
        private float _wsRetryTimer;
        private DateTime _lastWsMessageUtc = DateTime.UtcNow;
        private readonly List<(string key, string json)> _wsOut = new List<(string, string)>(); // ClientWebSocket takes one send at a time
        private bool _wsSending;

        public ServerMode Mode { get; private set; }
        public string LastError { get; private set; }
        public string Llm { get; private set; }
        public int Uploaded { get; private set; }
        public int Pending => _queue.Count;
        public bool WsConnected => _ws != null && _ws.State == WebSocketState.Open;
        public bool Idle => _queue.Count == 0 && _finishes.Count == 0 && !_inFlight;

        /// <summary>Main thread: staff pressed abort (by = "staff" | "system").</summary>
        public event Action<AbortBy, AbortReason> AbortReceived;
        /// <summary>Main thread: true when the ping watchdog pauses the run, false when messages are back.</summary>
        public event Action<bool> WatchdogChanged;
        public Func<DeviceStatus?> StatusProvider;
        /// <summary>Main thread: a WebSocket message other than abort and ping (smoke_ready, smoke_state, object_used).</summary>
        public event Action<JObject> MessageReceived;
        /// <summary>Main thread: the WebSocket is up (again).</summary>
        public event Action WsOpened;
        /// <summary>Main thread: the server's report sentences for a run sent through the outbox.</summary>
        public event Action<string, ReportResponse> Reported;
        /// <summary>Phone: runs are kept on disk until the server has them. Null on the PC (memory only).</summary>
        public RunOutbox Outbox { get; private set; }
        public void UseOutbox(RunOutbox outbox) => Outbox = outbox;
        private bool _watchdogPaused;

        public ServerClient(AppConfig app, RuntimeConfig.NetworkSettings net, float runCreateWaitS)
        {
            _app = app;
            _net = net;
            _runCreateWaitS = runCreateWaitS;
            Mode = app.Offline ? ServerMode.Disabled : ServerMode.Connecting;
            _http = new HttpClient { BaseAddress = new Uri(app.ServerUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(net.RequestTimeoutS) };
            _http.DefaultRequestHeaders.Add("X-Device-Token", app.DeviceToken);
        }

        public bool Online => Mode == ServerMode.Online;
        /// <summary>Online and not silent on the WebSocket (network.ws_ping_timeout_s) during the run.</summary>
        public bool LinkAlive => Online && !_watchdogPaused;

        // ---- boot / session / run ------------------------------------------

        /// <summary>Boot: GET /health. <paramref name="done"/> gets true when online.</summary>
        public void CheckHealth(Action<bool> done)
        {
            if (Mode == ServerMode.Disabled) { done(false); return; }
            Send<HealthResponse>(HttpMethod.Get, "health", null, (ok, res, err) =>
            {
                Mode = ok && res.Ok ? ServerMode.Online : ServerMode.Offline;
                Llm = res?.Llm;
                if (!ok) LastError = err;
                done(Online);
            });
        }

        public void CreateSession(string participantCode, Action<bool> done)
        {
            if (!Online) { done(false); return; }
            var body = new CreateSessionRequest { BuildingId = _app.BuildingId, ParticipantCode = participantCode, DeviceId = _app.DeviceId };
            Send<CreateSessionResponse>(HttpMethod.Post, "sessions", body, (ok, res, err) =>
            {
                if (ok) _sessionId = res.SessionId.ToString();
                else GoOffline(err);
                done(ok);
            });
        }

        /// <summary>v2 (I12): a session for one student on one map version. No retry and no local fallback.</summary>
        public void CreateSession(CreateSessionRequestV2 body, Action<CreateSessionResponse, ApiFailure> done) =>
            Ask("sessions", body, done);

        /// <summary>v2 (I12): reserves the map. Fails with <see cref="ApiFailure.Busy"/> when another run holds it.</summary>
        public void CreateRun(string sessionId, string scenarioId, int attempt, Action<CreateRunResponse, ApiFailure> done) =>
            Ask($"sessions/{sessionId}/runs", new CreateRunRequest { ScenarioId = scenarioId, Attempt = attempt }, done);

        private void Ask<T>(string path, object body, Action<T, ApiFailure> done) where T : class
        {
            if (!Online) { done(null, ApiFailure.NotReached); return; }
            Send<T>(HttpMethod.Post, path, body, (ok, res, err, status) =>
            {
                if (status == 0) GoOffline(err);
                done(ok ? res : null, ok ? null : ApiFailure.From(status, err?.Substring(Math.Min(err.Length, status.ToString().Length + 1))));
            });
        }

        /// <summary>v2 (I12): gives a reserved run back before RUN_START. Sent again until the server answers.</summary>
        public void CancelRun(string runId, string reason)
        {
            _cancels.Add((runId, reason));
            Flush();
        }

        /// <summary>IRunIdSource: the server's run_id, or a local one (that run is then kept local only).</summary>
        public void CreateRun(int attempt, Action<string> done)
        {
            bool answered = false;
            void Answer(string id, bool local)
            {
                if (answered) return;
                answered = true;
                if (local) _localRuns.Add(id);
                done(id);
            }
            if (!Online || _sessionId == null) { Answer(Guid.NewGuid().ToString(), true); return; }
            var body = new CreateRunRequest { ScenarioId = _app.ScenarioId, Attempt = attempt };
            Send<CreateRunResponse>(HttpMethod.Post, $"sessions/{_sessionId}/runs", body, (ok, res, err) =>
            {
                if (ok) Answer(res.RunId.ToString(), false);
                else { GoOffline(err); Answer(Guid.NewGuid().ToString(), true); }
            });
            Later(_runCreateWaitS, () => Answer(Guid.NewGuid().ToString(), true));
        }

        // ---- events --------------------------------------------------------

        /// <summary>RunRecorder.Appended subscriber.</summary>
        public void Enqueue(LogEvent e)
        {
            if (Outbox != null) { Outbox.Append(e); return; }
            if (Mode == ServerMode.Disabled || _localRuns.Contains(e.RunId)) return;
            _queue.Enqueue(e);
        }

        /// <summary>Send queued events now (RUN_END).</summary>
        public void Flush() => _uploadTimer = _net.UploadIntervalS;

        /// <summary>POST /runs/{id}/finish once that run's events are uploaded.</summary>
        public void Finish(string runId, Outcome outcome, EvaluationResult evaluation)
        {
            var body = new FinishRunRequest { Outcome = outcome, Evaluation = evaluation };
            if (Outbox != null) { Outbox.Close(runId, body); Flush(); return; }
            if (Mode == ServerMode.Disabled || _localRuns.Contains(runId)) return;
            _finishes.Add((runId, body));
            Flush();
        }

        /// <summary>POST /runs/{id}/report (명세서 8장, 14.6). <paramref name="done"/> gets the server reply, or null
        /// when offline, the run is local, the request fails or report_timeout_s passes (the caller keeps its template).</summary>
        public void RequestReport(string runId, EvaluationResult evaluation, Action<ReportResponse, string> done)
        {
            if (!Online || _localRuns.Contains(runId)) { done(null, Online ? "local run" : "offline"); return; }
            var body = new ReportRequest { Evaluation = evaluation };
            Send<ReportResponse>(HttpMethod.Post, $"runs/{runId}/report", body,
                                 (ok, res, err, status) => done(ok ? res : null, err), _net.ReportTimeoutS);
        }

        public bool IsLocalRun(string runId) => _localRuns.Contains(runId);

        /// <summary>POST /npc/react within npc_timeout_s (명세서 8장). null when offline, failed, late or not valid
        /// (an action outside the action set fails to parse and counts as invalid).</summary>
        public void ReactNpc(NpcReactRequest request, Action<NpcReactResponse, string> done)
        {
            if (!Online) { done(null, "offline"); return; }
            Send<NpcReactResponse>(HttpMethod.Post, "npc/react", request,
                                   (ok, res, err, status) => done(ok ? res : null, err), _net.NpcTimeoutS);
        }

        // ---- main-thread pump ----------------------------------------------

        /// <summary>Call every frame with unscaled delta time.</summary>
        public void Update(float dt)
        {
            while (_main.TryDequeue(out var a)) a();
            if (Mode == ServerMode.Disabled) return;

            if (Mode == ServerMode.Offline)
            {
                _probeTimer += dt;
                if (_probeTimer >= _net.OfflineProbeS)
                {
                    _probeTimer = 0;
                    Send<HealthResponse>(HttpMethod.Get, "health", null, (ok, res, err) =>
                    {
                        if (ok && res.Ok && Mode == ServerMode.Offline) { Mode = ServerMode.Online; _retry = 0; }
                    });
                }
                return;
            }
            if (Mode != ServerMode.Online) return;

            if (_retryWait > 0) _retryWait -= dt;
            _uploadTimer += dt;
            if (!_inFlight && _retryWait <= 0 && (_uploadTimer >= _net.UploadIntervalS || _retry > 0))
            {
                _uploadTimer = 0;
                if (_cancels.Count > 0) SendCancel();
                else if (Outbox != null) SendFromOutbox();
                else if (_queue.Count > 0) UploadBatch();
                else if (_finishes.Count > 0) SendFinish();
            }
            UpdateWebSocket(dt);
        }

        private void UploadBatch()
        {
            var runId = _queue.Peek().RunId;
            var batch = _queue.TakeWhile(e => e.RunId == runId).Take(_net.UploadBatchMax).ToList();
            _inFlight = true;
            Send<PostEventsResponse>(HttpMethod.Post, $"runs/{runId}/events", new PostEventsRequest { Events = batch }, (ok, res, err, status) =>
            {
                _inFlight = false;
                if (ok || (status >= 400 && status < 500))
                {
                    if (!ok) Debug.LogError($"[FireDrill] events rejected ({status}), dropping {batch.Count}: {err}");
                    for (int i = 0; i < batch.Count; i++) _queue.Dequeue();
                    if (ok) Uploaded += batch.Count;
                    _retry = 0;
                }
                else Retry(err);
            });
        }

        private void SendCancel()
        {
            var (runId, reason) = _cancels[0];
            _inFlight = true;
            Send<OkResponse>(HttpMethod.Post, $"runs/{runId}/cancel", new CancelRunRequest { Reason = reason }, (ok, res, err, status) =>
            {
                _inFlight = false;
                if (!ok && !Final(status)) { Retry(err); return; }
                if (!ok) Debug.Log($"[FireDrill] cancel not needed any more ({err})"); // already closed by the server
                _cancels.RemoveAt(0);
                _retry = 0;
                Flush();
            });
        }

        private void SendFromOutbox()
        {
            var next = Outbox.Next(_net.UploadBatchMax);
            if (next == null) { _retry = 0; return; }
            var item = next.Value;
            string run = item.Entry.RunId;
            _inFlight = true;
            void Done(bool ok, string err, int status, int lastSeq)
            {
                _inFlight = false;
                if (!ok && !Final(status)) { Retry(err); return; }
                if (ok) Outbox.Sent(item, lastSeq);
                else
                {
                    LastError = err;
                    Debug.LogWarning($"[FireDrill] the server refused {item.Kind} of run {run}, kept on the phone: {err}");
                    Outbox.Reject(item, err);
                }
                if (ok && item.Kind == RunOutbox.Kind.Events) Uploaded += item.Batch.Count;
                _retry = 0;
                if (Outbox.Backlog) Flush();
            }
            switch (item.Kind)
            {
                case RunOutbox.Kind.Events:
                    Send<PostEventsResponse>(HttpMethod.Post, $"runs/{run}/events", new PostEventsRequest { Events = item.Batch },
                                             (ok, res, err, status) => Done(ok, err, status, res?.LastSeq ?? 0));
                    break;
                case RunOutbox.Kind.Finish:
                    Send<OkResponse>(HttpMethod.Post, $"runs/{run}/finish", item.Entry.Finish, (ok, res, err, status) => Done(ok, err, status, 0));
                    break;
                case RunOutbox.Kind.Report:
                    // Extra sentences only: asked once, a late or missing answer changes nothing about the result.
                    Send<ReportResponse>(HttpMethod.Post, $"runs/{run}/report", new ReportRequest { Evaluation = item.Entry.Finish.Evaluation },
                                         (ok, res, err, status) =>
                    {
                        if (!ok) Debug.Log("[FireDrill] no report sentences: " + err);
                        Done(true, null, 200, 0);
                        if (ok) Reported?.Invoke(run, res);
                    }, _net.ReportTimeoutS);
                    break;
            }
        }

        /// <summary>Asking again would get the same answer.</summary>
        private static bool Final(int status) => status >= 400 && status < 500 && status != 408 && status != 429;

        private void SendFinish()
        {
            var (runId, body) = _finishes[0];
            _inFlight = true;
            Send<OkResponse>(HttpMethod.Post, $"runs/{runId}/finish", body, (ok, res, err, status) =>
            {
                _inFlight = false;
                if (ok || (status >= 400 && status < 500))
                {
                    if (!ok) Debug.LogError($"[FireDrill] finish rejected ({status}): {err}");
                    _finishes.RemoveAt(0);
                    _retry = 0;
                }
                else Retry(err);
            });
        }

        private void Retry(string err)
        {
            LastError = err;
            if (_retry < _net.RetryDelaysS.Count)
            {
                _retryWait = _net.RetryDelaysS[_retry];
                _retry++;
            }
            else GoOffline(err);
        }

        private void GoOffline(string err)
        {
            if (Mode == ServerMode.Disabled) return;
            LastError = err;
            Mode = ServerMode.Offline;
            Flush(); // back online: at once
            _retry = 0;
            _retryWait = 0;
            _probeTimer = 0;
            CloseWebSocket();
            SetWatchdog(false);
            Debug.LogWarning("[FireDrill] server offline: " + err);
        }

        // ---- WebSocket -----------------------------------------------------

        private void UpdateWebSocket(float dt)
        {
            if (!WsConnected && !_wsConnecting)
            {
                _wsRetryTimer -= dt;
                if (_wsRetryTimer <= 0) { _wsRetryTimer = _net.WsReconnectS; _ = ConnectWebSocket(); }
            }
            if (WsConnected)
            {
                _statusTimer += dt;
                if (_statusTimer >= _net.WsStatusIntervalS)
                {
                    _statusTimer = 0;
                    var s = StatusProvider?.Invoke();
                    if (s.HasValue)
                    {
                        var v = s.Value;
                        var json = new JObject
                        {
                            ["type"] = "status", ["run_id"] = v.RunId, ["state"] = v.State, ["t"] = Math.Round(v.T, 2),
                            ["zone"] = v.Zone, ["fed"] = Math.Round(v.Fed, 4), ["stage"] = v.Stage,
                        };
                        if (v.Phase != null) json["phase"] = v.Phase;
                        Post("status", json.ToString(Newtonsoft.Json.Formatting.None));
                    }
                }
            }
            bool silent = (DateTime.UtcNow - _lastWsMessageUtc).TotalSeconds > _net.WsPingTimeoutS;
            bool inRun = StatusProvider?.Invoke()?.RunId != null;
            SetWatchdog(silent && inRun);
        }

        private void SetWatchdog(bool paused)
        {
            if (_watchdogPaused == paused) return;
            _watchdogPaused = paused;
            WatchdogChanged?.Invoke(paused);
        }

        private async Task ConnectWebSocket()
        {
            _wsConnecting = true;
            var ws = new ClientWebSocket();
            try
            {
                var baseUri = _http.BaseAddress;
                var scheme = baseUri.Scheme == "https" ? "wss" : "ws";
                var uri = new Uri($"{scheme}://{baseUri.Authority}/ws/device/{Uri.EscapeDataString(_app.DeviceId)}?token={Uri.EscapeDataString(_app.DeviceToken)}");
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(_net.RequestTimeoutS));
                    await ws.ConnectAsync(uri, timeout.Token);
                }
                _main.Enqueue(() =>
                {
                    _ws = ws;
                    _wsConnecting = false;
                    _lastWsMessageUtc = DateTime.UtcNow;
                    _wsOut.Clear();
                    _wsSending = false;
                    WsOpened?.Invoke();
                });
                _ = ReceiveLoop(ws);
            }
            catch (Exception e)
            {
                ws.Dispose();
                _main.Enqueue(() => { _wsConnecting = false; LastError = "ws: " + e.Message; });
            }
        }

        private async Task ReceiveLoop(ClientWebSocket ws)
        {
            var buffer = new byte[4096];
            var sb = new StringBuilder();
            try
            {
                while (ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
                {
                    var r = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), _cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    sb.Append(Encoding.UTF8.GetString(buffer, 0, r.Count));
                    if (!r.EndOfMessage) continue;
                    var text = sb.ToString();
                    sb.Clear();
                    _main.Enqueue(() => OnWsMessage(text));
                }
            }
            catch (Exception e)
            {
                _main.Enqueue(() => LastError = "ws: " + e.Message);
            }
            _main.Enqueue(() => { if (_ws == ws) { _ws = null; } ws.Dispose(); });
        }

        private void OnWsMessage(string text)
        {
            _lastWsMessageUtc = DateTime.UtcNow;
            JObject msg;
            try { msg = JObject.Parse(text); }
            catch { return; }
            var type = (string)msg["type"];
            if (type != "abort")
            {
                if (type != "ping") MessageReceived?.Invoke(msg);
                return;
            }
            var by = (string)msg["by"] == "system" ? AbortBy.System : AbortBy.Staff;
            var reason = (string)msg["reason"] == "network" ? AbortReason.Network : AbortReason.StaffRequest;
            AbortReceived?.Invoke(by, reason);
        }

        /// <summary>Send one WebSocket message now; false (and nothing kept) while the link is down. A message still waiting
        /// for the socket with the same <paramref name="key"/> is replaced: only the newest state matters. Null: never replaced.</summary>
        public bool Post(string key, string json)
        {
            if (!WsConnected) return false;
            if (key != null) _wsOut.RemoveAll(m => m.key == key);
            _wsOut.Add((key, json));
            PumpWs();
            return true;
        }

        private void PumpWs()
        {
            if (_wsSending || !WsConnected || _wsOut.Count == 0) return;
            var json = _wsOut[0].json;
            _wsOut.RemoveAt(0);
            _wsSending = true;
            _ = SendWs(_ws, json);
        }

        private async Task SendWs(ClientWebSocket ws, string json)
        {
            string error = null;
            try
            {
                await ws.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)), WebSocketMessageType.Text, true, _cts.Token);
            }
            catch (Exception e) { error = "ws send: " + e.Message; }
            _main.Enqueue(() =>
            {
                if (error != null) LastError = error;
                if (_ws != ws) return; // a newer connection has its own turn
                _wsSending = false;
                PumpWs();
            });
        }

        private void CloseWebSocket()
        {
            var ws = _ws;
            _ws = null;
            if (ws == null) return;
            try { ws.Abort(); } catch { /* already closed */ }
            ws.Dispose();
        }

        // ---- HTTP helpers --------------------------------------------------

        private void Send<T>(HttpMethod method, string path, object body, Action<bool, T, string> done) =>
            Send<T>(method, path, body, (ok, res, err, status) => done(ok, res, err));

        private void Send<T>(HttpMethod method, string path, object body, Action<bool, T, string, int> done, float timeoutS = 0f)
        {
            _ = Task.Run(async () =>
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                if (timeoutS > 0f) deadline.CancelAfter(TimeSpan.FromSeconds(timeoutS));
                bool ok = false;
                T res = default;
                string err = null;
                int status = 0;
                try
                {
                    var req = new HttpRequestMessage(method, path);
                    if (body != null) req.Content = new StringContent(FireDrillJson.Serialize(body), Encoding.UTF8, "application/json");
                    using (var resp = await _http.SendAsync(req, deadline.Token))
                    {
                        status = (int)resp.StatusCode;
                        var text = await resp.Content.ReadAsStringAsync();
                        if (resp.IsSuccessStatusCode)
                        {
                            res = FireDrillJson.Deserialize<T>(text);
                            ok = true;
                        }
                        else err = $"{status} {text}";
                    }
                }
                catch (OperationCanceledException) when (!_cts.IsCancellationRequested) { err = $"timeout after {timeoutS}s"; }
                catch (Exception e) { err = e.GetType().Name + ": " + e.Message; }
                _main.Enqueue(() => done(ok, res, err, status));
            });
        }

        private void Later(float seconds, Action action)
        {
            _ = Task.Run(async () =>
            {
                try { await Task.Delay(TimeSpan.FromSeconds(seconds), _cts.Token); }
                catch (TaskCanceledException) { return; }
                _main.Enqueue(action);
            });
        }

        public void Dispose()
        {
            _cts.Cancel();
            CloseWebSocket();
            _http.Dispose();
        }
    }
}

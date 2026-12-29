using System;
using System.Collections.Generic;
using FireDrill.Core;
using FireDrill.Runtime;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FireDrill.Platform.Mobile.Net
{
    /// <summary>Smoke values of one run, as the server passes them on from the smoke calculator (I15). The phone computes
    /// nothing: without new values the last ones stay. Main thread only.</summary>
    public sealed class ServerSmokeSource : ISmokeSource
    {
        readonly Func<string, bool> _post;
        readonly Dictionary<string, ZoneState> _zones = new Dictionary<string, ZoneState>();
        FireInput _last;

        public string RunId { get; }
        public bool Ready { get; private set; }
        public string NotReadyReason { get; private set; }
        public float? FireT { get; private set; }
        /// <summary>Realtime of the last smoke_state (s); null before the first.</summary>
        public double? LastStateAt { get; private set; }
        public event Action Received;

        /// <param name="post">Sends one message now; false while the link is down.</param>
        public ServerSmokeSource(string runId, Func<string, bool> post)
        {
            RunId = runId;
            _post = post;
        }

        public bool TryGet(string zoneId, out ZoneState state) => _zones.TryGetValue(zoneId, out state);

        public void Send(FireInput input)
        {
            _last = input ?? throw new ArgumentNullException(nameof(input));
            Resend();
        }

        /// <summary>The link is back: the calculator needs the present state at once, the missed ones never.</summary>
        internal void Resend()
        {
            if (_last == null) return;
            _post(FireDrillJson.Serialize(new
            {
                Type = "fire_input", RunId, _last.FireT, _last.Running, _last.Doors, _last.Extinguished,
            }));
        }

        internal void OnReady(JObject msg)
        {
            Ready = (bool)msg["ready"];
            NotReadyReason = Ready ? null : (string)msg["reason"];
        }

        internal void OnState(JObject msg)
        {
            var next = new Dictionary<string, ZoneState>();
            foreach (var zone in ((JObject)msg["zones"]).Properties())
                next[zone.Name] = new ZoneState((float)zone.Value["d"], (float)zone.Value["layer_y"], (float)zone.Value["temp_c"]);
            FireT = (float)msg["fire_t"];
            foreach (var zone in next) _zones[zone.Key] = zone.Value;
            LastStateAt = Time.realtimeSinceStartupAsDouble;
            Received?.Invoke();
        }
    }

    /// <summary>Hands the server's smoke messages to the source of their run. smoke_ready can come before the answer of
    /// POST /runs, so the last one of an unknown run is kept until <see cref="Open"/> asks for it.</summary>
    public sealed class SmokeLink : IDisposable
    {
        readonly ServerClient _server;
        JObject _early;
        ServerSmokeSource _source;

        public SmokeLink(ServerClient server)
        {
            _server = server;
            server.MessageReceived += OnMessage;
            server.WsOpened += Resend;
        }

        /// <summary>The source of a run just reserved; the one before it gets nothing more.</summary>
        public ServerSmokeSource Open(string runId)
        {
            _source = new ServerSmokeSource(runId, json => _server.Post("fire_input", json));
            if (_early != null && (string)_early["run_id"] == runId) _source.OnReady(_early);
            _early = null;
            return _source;
        }

        public void Close() => _source = null;

        internal void OnMessage(JObject msg)
        {
            var type = (string)msg["type"];
            if (type != "smoke_ready" && type != "smoke_state") return;
            bool mine = _source != null && (string)msg["run_id"] == _source.RunId;
            try
            {
                if (type == "smoke_ready")
                {
                    if (mine) _source.OnReady(msg);
                    else _early = msg;
                }
                else if (mine) _source.OnState(msg);
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidCastException || e is FormatException || e is NullReferenceException)
            {
                Debug.LogWarning($"[FireDrill] {type} ignored: {e.Message}");
            }
        }

        void Resend() => _source?.Resend();

        public void Dispose()
        {
            _server.MessageReceived -= OnMessage;
            _server.WsOpened -= Resend;
        }
    }
}

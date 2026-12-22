using FireDrill.Core;

namespace FireDrill.Runtime
{
    /// <summary>The two losses that can end a run (v2 L5 4.6, 4.7), measured only while a run is on.
    /// Tracking: <see cref="ISpaceProvider.Ready"/> false holds the run (TrackingHold); back within
    /// tracking.lost_grace_s it goes on, longer it ends (ABORT system, tracking_lost).
    /// Server connection: the run goes on (the trainee keeps walking in the real building); longer than
    /// network.lost_abort_s it ends (ABORT system, network).</summary>
    public sealed class RunWatchdogs
    {
        private readonly GameFlow _flow;
        private readonly ISpaceProvider _space;
        private readonly float _graceS, _lostAbortS;
        private readonly bool _watchNetwork;

        /// <summary>How long tracking / the server connection has been lost in this run (s).</summary>
        public float TrackingLostS { get; private set; }
        public float NetworkLostS { get; private set; }
        /// <summary>Told by L4 (I14 NetworkConnected).</summary>
        public bool NetworkConnected { get; set; } = true;

        /// <param name="watchNetwork">false when app_config.offline: there is no server to lose.</param>
        public RunWatchdogs(GameFlow flow, ISpaceProvider space, RuntimeConfig rt, bool watchNetwork)
        {
            _flow = flow;
            _space = space;
            _graceS = rt.Tracking.LostGraceS;
            _lostAbortS = rt.Network.LostAbortS;
            _watchNetwork = watchNetwork;
        }

        /// <summary>Every frame right after GameFlow.Tick, paused or not: the waiting time runs on while the run is held.</summary>
        public void Tick(float dt)
        {
            if (!_flow.RunActive)
            {
                TrackingLostS = NetworkLostS = 0f;
                _flow.SetPaused(PauseReason.TrackingHold, false);
                return;
            }
            if (_space.Ready)
            {
                TrackingLostS = 0f;
                _flow.SetPaused(PauseReason.TrackingHold, false);
            }
            else
            {
                _flow.SetPaused(PauseReason.TrackingHold, true);
                TrackingLostS += dt;
                if (TrackingLostS > _graceS) { _flow.Abort(AbortBy.System, AbortReason.TrackingLost); return; }
            }
            if (!_watchNetwork || NetworkConnected) { NetworkLostS = 0f; return; }
            NetworkLostS += dt;
            if (NetworkLostS > _lostAbortS) _flow.Abort(AbortBy.System, AbortReason.Network);
        }
    }
}

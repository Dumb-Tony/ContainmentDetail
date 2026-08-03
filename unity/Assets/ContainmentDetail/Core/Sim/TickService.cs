namespace ContainmentDetail.Core.Sim
{
    /// <summary>
    /// Fixed-step accumulator.
    ///
    /// Lives in Core, not Runtime, for two reasons. It is pure arithmetic with
    /// no engine dependency, and it is exactly the kind of code that hides an
    /// off-by-one — so it belongs where it can be tested headless.
    ///
    /// Deliberately not Unity's FixedUpdate: the simulation rate must be
    /// independent of the physics timestep and unaffected by Time.timeScale.
    /// The server is authoritative over its own clock.
    /// </summary>
    public sealed class TickService
    {
        readonly float _tickSeconds;
        readonly int _maxTicksPerFrame;

        float _accumulator;

        /// <summary>
        /// Ticks discarded because the backlog exceeded the cap. Non-zero means
        /// the host stalled; worth surfacing rather than swallowing.
        /// </summary>
        public int DroppedTicks { get; private set; }

        public TickService(float tickSeconds = SimConfig.TickSeconds, int maxTicksPerFrame = 5)
        {
            _tickSeconds = tickSeconds;
            _maxTicksPerFrame = maxTicksPerFrame;
        }

        /// <summary>Seconds currently banked, always less than one tick after Advance.</summary>
        public float Pending => _accumulator;

        /// <summary>
        /// Banks elapsed time and returns how many fixed steps to run now.
        ///
        /// If the host stalled — a debugger break, a long GC, a laptop sleep —
        /// the backlog is capped and the excess discarded rather than simulated
        /// in one burst, which would teleport every player.
        /// </summary>
        public int Advance(float deltaSeconds)
        {
            if (deltaSeconds > 0f) _accumulator += deltaSeconds;

            int ticks = 0;
            while (_accumulator >= _tickSeconds && ticks < _maxTicksPerFrame)
            {
                _accumulator -= _tickSeconds;
                ticks++;
            }

            if (ticks == _maxTicksPerFrame && _accumulator >= _tickSeconds)
            {
                DroppedTicks += (int)(_accumulator / _tickSeconds);
                _accumulator = 0f;
            }

            return ticks;
        }

        public void Reset()
        {
            _accumulator = 0f;
            DroppedTicks = 0;
        }
    }
}

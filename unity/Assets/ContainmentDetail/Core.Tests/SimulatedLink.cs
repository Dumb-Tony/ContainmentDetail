using System.Collections.Generic;

namespace ContainmentDetail.Core.Tests
{
    /// <summary>
    /// A deterministic one-way network link: latency, jitter, loss, reordering.
    ///
    /// Tick-driven rather than wall-clock, and seeded rather than random, so a
    /// failure is reproducible instead of "it went red on CI once". A latency
    /// test that sleeps is a flaky test; this one has no clock in it at all.
    ///
    /// Jitter genuinely reorders — two messages sent in order can arrive out of
    /// order — which is the point. Out-of-order delivery is the case that
    /// quietly breaks naive reconciliation.
    /// </summary>
    public sealed class SimulatedLink<T>
    {
        readonly struct InFlight
        {
            public readonly int ArrivalTick;
            public readonly long Sequence;
            public readonly T Payload;

            public InFlight(int arrivalTick, long sequence, T payload)
            {
                ArrivalTick = arrivalTick;
                Sequence = sequence;
                Payload = payload;
            }
        }

        readonly List<InFlight> _inFlight = new List<InFlight>();
        readonly int _latencyTicks;
        readonly int _jitterTicks;
        readonly double _dropRate;

        uint _rngState;
        long _sent;

        public SimulatedLink(int latencyTicks = 0, int jitterTicks = 0, double dropRate = 0, uint seed = 0x5eed)
        {
            _latencyTicks = latencyTicks;
            _jitterTicks = jitterTicks;
            _dropRate = dropRate;
            _rngState = seed == 0 ? 1u : seed;
        }

        public int Dropped { get; private set; }
        public int Delivered { get; private set; }
        public int InFlightCount => _inFlight.Count;

        /// <summary>xorshift32 — small, deterministic, adequate for jitter and loss.</summary>
        double NextUnit()
        {
            _rngState ^= _rngState << 13;
            _rngState ^= _rngState >> 17;
            _rngState ^= _rngState << 5;
            return _rngState / (double)uint.MaxValue;
        }

        public void Send(T payload, int nowTick)
        {
            if (_dropRate > 0 && NextUnit() < _dropRate)
            {
                Dropped++;
                return;
            }

            int jitter = 0;
            if (_jitterTicks > 0)
            {
                // Symmetric about the base latency, so mean delay stays put.
                jitter = (int)(NextUnit() * (_jitterTicks * 2 + 1)) - _jitterTicks;
            }

            int arrival = nowTick + _latencyTicks + jitter;
            if (arrival < nowTick) arrival = nowTick;

            _inFlight.Add(new InFlight(arrival, _sent++, payload));
        }

        /// <summary>
        /// Everything due by <paramref name="nowTick"/>, in arrival order.
        /// Ties break on send order so the result is fully determined.
        /// </summary>
        public List<T> Receive(int nowTick)
        {
            var due = new List<InFlight>();
            for (int i = _inFlight.Count - 1; i >= 0; i--)
            {
                if (_inFlight[i].ArrivalTick > nowTick) continue;
                due.Add(_inFlight[i]);
                _inFlight.RemoveAt(i);
            }

            due.Sort((a, b) =>
            {
                int byArrival = a.ArrivalTick.CompareTo(b.ArrivalTick);
                return byArrival != 0 ? byArrival : a.Sequence.CompareTo(b.Sequence);
            });

            var payloads = new List<T>(due.Count);
            foreach (var message in due) payloads.Add(message.Payload);
            Delivered += payloads.Count;
            return payloads;
        }
    }
}

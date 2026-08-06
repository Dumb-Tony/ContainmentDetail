using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Sim;

namespace ContainmentDetail.Core.Anomaly
{
    /// <summary>
    /// Runs one anomaly: drift movement, then trigger evaluation, once per
    /// simulation tick. Everything but <see cref="State"/> is server-private —
    /// counters, targets, the bank-contact point and the transition log are
    /// exactly the internals a hostile client must not see.
    ///
    /// The evaluation contract, tested rather than commented: triggers are
    /// evaluated in authored order; each keeps a consecutive-satisfied-tick
    /// counter; the first counter to reach its window fires; at most one
    /// transition per tick; ALL counters reset on any transition. A wildcard
    /// from-state means any state except the trigger's own target and any
    /// Contained-kind state — without that exclusion, heat-wall or
    /// gradient-lost could yank a contained anomaly back out of its case.
    /// </summary>
    public sealed class AnomalySystem
    {
        public readonly struct Transition
        {
            public readonly int Tick;
            public readonly string TriggerId;
            public readonly string FromStateId;
            public readonly string ToStateId;

            public Transition(int tick, string triggerId, string fromStateId, string toStateId)
            {
                Tick = tick;
                TriggerId = triggerId;
                FromStateId = fromStateId;
                ToStateId = toStateId;
            }
        }

        readonly AnomalyDefinition _definition;
        readonly int[] _counters;
        readonly List<Transition> _transitions = new List<Transition>();

        // Per-capability, per-victim: consecutive in-range ticks and the tick
        // the capability comes off cooldown for that victim. Arrays indexed by
        // capability, so a state that makes a capability unavailable can clear
        // exactly its own counters.
        readonly Dictionary<string, int>[] _capabilityCounters;
        readonly Dictionary<string, int>[] _capabilityReadyTick;
        readonly List<AnomalyContact> _contacts = new List<AnomalyContact>();

        Vector3 _bankContactPoint;
        Vector3 _lastRefusedCandidate;
        bool _advanceRefusedThisTick;

        public AnomalySystem(AnomalyDefinition definition, string instanceId, Vector3 spawnPosition)
        {
            _definition = definition;
            _counters = new int[definition.Triggers.Count];

            _capabilityCounters = new Dictionary<string, int>[definition.Capabilities.Count];
            _capabilityReadyTick = new Dictionary<string, int>[definition.Capabilities.Count];
            for (int i = 0; i < definition.Capabilities.Count; i++)
            {
                _capabilityCounters[i] = new Dictionary<string, int>();
                _capabilityReadyTick[i] = new Dictionary<string, int>();
            }

            var initial = definition.States[0];
            State = new AnomalyState
            {
                Id = instanceId,
                DefinitionId = definition.Id,
                Position = spawnPosition,
                StateId = initial.Id,
                Kind = initial.Kind,
            };
        }

        /// <summary>Replicable truth. Everything else in here stays server-side.</summary>
        public AnomalyState State { get; }

        /// <summary>Whether the last Step changed the position — feeds motion sensors.</summary>
        public bool MovedThisTick { get; private set; }

        /// <summary>Server-only history, for tests and the debrief.</summary>
        public IReadOnlyList<Transition> Transitions => _transitions;

        /// <summary>Contacts landed this tick, for HealthSystem. Cleared every Step.</summary>
        public IReadOnlyList<AnomalyContact> ContactsThisTick => _contacts;

        /// <summary>The validated definition. Server-side handle for the systems that apply contacts.</summary>
        public AnomalyDefinition Definition => _definition;

        public void Step(
            int tick,
            IReadOnlyList<HeatSource> heat,
            IReadOnlyList<DeployedItemState> deployed,
            IncidentPressure pressure)
        {
            _advanceRefusedThisTick = false;
            MovedThisTick = false;
            _contacts.Clear();

            Drift(heat);

            var context = new AnomalySenseContext(heat, deployed, _advanceRefusedThisTick, _bankContactPoint);
            EvaluateTriggers(tick, context, pressure);

            // Capabilities evaluate AFTER triggers, on this tick's settled
            // state: the very tick a heat-wall banks it, chill-contact
            // (available only while hunting) cannot fire. The fence rescue is
            // immediate — the latency-generous ruling, structural.
            EvaluateCapabilities(tick, heat);
        }

        /// <summary>
        /// A departed player's counters and cooldowns leave with them.
        /// Without this, a player removed and re-added under the same id
        /// would inherit a half-filled contact window — the motion-sensor
        /// ForgetPlayer lesson, applied here.
        /// </summary>
        public void ForgetPlayer(string playerId)
        {
            for (int i = 0; i < _capabilityCounters.Length; i++)
            {
                _capabilityCounters[i].Remove(playerId);
                _capabilityReadyTick[i].Remove(playerId);
            }
        }

        void EvaluateCapabilities(int tick, IReadOnlyList<HeatSource> heat)
        {
            for (int c = 0; c < _definition.Capabilities.Count; c++)
            {
                var capability = _definition.Capabilities[c];

                if (!AvailableInCurrentState(capability))
                {
                    // Consecutive means consecutive-while-available: a state
                    // change breaks every dwell.
                    if (_capabilityCounters[c].Count > 0) _capabilityCounters[c].Clear();
                    continue;
                }

                // The heat list is already sorted by id, so contact emission
                // order is deterministic. Only players can be wounded.
                for (int i = 0; i < heat.Count; i++)
                {
                    var source = heat[i];
                    if (!source.IsPlayer) continue;

                    _capabilityCounters[c].TryGetValue(source.Id, out int counter);

                    if (Movement.DistanceXZ(State.Position, source.Position) <= capability.RangeMetres)
                        counter++;
                    else
                        counter = 0;

                    _capabilityReadyTick[c].TryGetValue(source.Id, out int readyTick);
                    if (counter >= capability.WindowTicks && tick >= readyTick)
                    {
                        _contacts.Add(new AnomalyContact(source.Id, capability.Id));
                        _capabilityReadyTick[c][source.Id] = tick + capability.CooldownTicks;
                        counter = 0;
                    }

                    _capabilityCounters[c][source.Id] = counter;
                }
            }
        }

        bool AvailableInCurrentState(AnomalyCapabilityDef capability)
        {
            for (int i = 0; i < capability.AvailableInStateIds.Count; i++)
                if (capability.AvailableInStateIds[i] == State.StateId) return true;
            return false;
        }

        void Drift(IReadOnlyList<HeatSource> heat)
        {
            float speed = CurrentStateDef().SpeedMps;
            if (speed <= 0f) return;

            if (!HeatField.TryStrongest(State.Position, heat, out var target)) return;

            var toTarget = new Vector3(
                target.Position.X - State.Position.X, 0f, target.Position.Z - State.Position.Z);
            float distance = Movement.DistanceXZ(State.Position, target.Position);
            if (distance < 0.05f) return;

            float step = speed * SimConfig.TickSeconds;
            float nx = toTarget.X / distance;
            float nz = toTarget.Z / distance;

            // Per-axis, exactly Movement.ApplyMoveIntent's shape: an axis whose
            // candidate would stand in >= GradientBlockC heat is refused, so the
            // draught slides along a fence line instead of sticking to it — the
            // authored "frost edge stops dead in a straight line", mechanical.
            //
            // It does NOT consult the shared solids list: doors and walls do not
            // stop it (the crew sealed the plant room and it reached the
            // stairwell anyway). That is load-bearing — if doors trapped it, a
            // two-door pincer would replace the heat fence as the procedure.
            float nextX = Movement.Clamp(
                State.Position.X + nx * step, -SimConfig.PlayerLimit, SimConfig.PlayerLimit);
            var candidateX = new Vector3(nextX, 0f, State.Position.Z);
            if (HeatField.SampleC(candidateX, heat) >= _definition.GradientBlockC)
            {
                nextX = State.Position.X;
                _advanceRefusedThisTick = true;
                _lastRefusedCandidate = candidateX;
            }

            float nextZ = Movement.Clamp(
                State.Position.Z + nz * step, -SimConfig.PlayerLimit, SimConfig.PlayerLimit);
            var candidateZ = new Vector3(nextX, 0f, nextZ);
            if (HeatField.SampleC(candidateZ, heat) >= _definition.GradientBlockC)
            {
                nextZ = State.Position.Z;
                _advanceRefusedThisTick = true;
                _lastRefusedCandidate = candidateZ;
            }

            if (nextX != State.Position.X || nextZ != State.Position.Z)
            {
                State.Position = new Vector3(nextX, 0f, nextZ);
                MovedThisTick = true;
            }
        }

        void EvaluateTriggers(int tick, in AnomalySenseContext context, IncidentPressure pressure)
        {
            for (int i = 0; i < _definition.Triggers.Count; i++)
            {
                var trigger = _definition.Triggers[i];

                if (!Eligible(trigger))
                {
                    _counters[i] = 0;
                    continue;
                }

                if (!TriggerSenses.Evaluate(trigger.When, State, context))
                {
                    // Consecutive ticks, never cumulative — a counter that
                    // survives absence is a haunted counter.
                    _counters[i] = 0;
                    continue;
                }

                _counters[i]++;
                if (_counters[i] < trigger.WindowTicks) continue;

                Fire(tick, trigger, pressure);
                return; // at most one transition per tick
            }
        }

        bool Eligible(AnomalyTriggerDef trigger)
        {
            if (trigger.FromStateId != null) return State.StateId == trigger.FromStateId;

            // Wildcard: anywhere except the target itself and containment.
            if (State.StateId == trigger.ToStateId) return false;
            return State.Kind != AnomalyStateKind.Contained;
        }

        void Fire(int tick, AnomalyTriggerDef trigger, IncidentPressure pressure)
        {
            string from = State.StateId;
            var target = StateDef(trigger.ToStateId);

            // Banking remembers where the WALL was, not where the anomaly
            // stood: the refused candidate — the point it tried to occupy and
            // could not. Its own position necessarily samples below the block
            // threshold (that is why it may stand there), so sampling it would
            // make gradient-lost start counting the moment it banks and the
            // fence self-release on schedule. The keystone breach test caught
            // exactly that.
            //
            // Only a SAME-TICK refusal qualifies. A gradient entry always has
            // one (the sense is the refusal flag, and the consecutive counter
            // demands it on the firing tick); a non-gradient entry (enclosed-by
            // and friends) banks where it stands, because a refusal recorded
            // against some long-dead wall a thousand ticks ago is not where
            // this bank happened — the adversarial review caught a stale
            // candidate resurrecting the exact self-release bug this field
            // exists to prevent.
            if (target.Kind == AnomalyStateKind.Vulnerable)
                _bankContactPoint = _advanceRefusedThisTick
                    ? _lastRefusedCandidate
                    : State.Position;

            State.StateId = target.Id;
            State.Kind = target.Kind;

            pressure.Add(trigger.PressureDelta);
            _transitions.Add(new Transition(tick, trigger.Id, from, target.Id));

            for (int i = 0; i < _counters.Length; i++) _counters[i] = 0;

            // A refusal belongs to the life it was recorded in. Clearing on
            // every transition keeps the next state from inheriting a wall
            // that stopped mattering when this one fired.
            _lastRefusedCandidate = default;
        }

        AnomalyStateDef CurrentStateDef() => StateDef(State.StateId);

        AnomalyStateDef StateDef(string id)
        {
            for (int i = 0; i < _definition.States.Count; i++)
                if (_definition.States[i].Id == id) return _definition.States[i];
            return _definition.States[0];
        }
    }
}

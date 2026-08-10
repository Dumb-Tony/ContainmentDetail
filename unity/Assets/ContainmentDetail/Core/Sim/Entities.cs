using System.Collections.Generic;
using System.Numerics;
using ContainmentDetail.Core.Items;

namespace ContainmentDetail.Core.Sim
{
    /// <summary>A movement intent, not a position. The client never says where it is.</summary>
    public readonly struct InputCommand
    {
        /// <summary>Monotonic per player. Echoed back so prediction can reconcile.</summary>
        public readonly int Seq;
        public readonly float MoveX;
        public readonly float MoveZ;
        public readonly float Yaw;

        public InputCommand(int seq, float moveX, float moveZ, float yaw)
        {
            Seq = seq;
            MoveX = moveX;
            MoveZ = moveZ;
            Yaw = yaw;
        }
    }

    public readonly struct InteractResult
    {
        public readonly bool Ok;
        public readonly string Reason;

        public InteractResult(bool ok, string reason)
        {
            Ok = ok;
            Reason = reason;
        }
    }

    public sealed class PlayerState
    {
        public string Id;
        public string Name;
        public Vector3 Position;

        /// <summary>Radians. Facing, used to place a carried crate.</summary>
        public float Yaw;

        /// <summary>
        /// Crate this player is carrying, or null. Separate from
        /// <see cref="Inventory"/> on purpose — GDD 9.2 keeps hands distinct
        /// from carried equipment, and a crate is not something you pocket.
        /// </summary>
        public string Carrying;

        /// <summary>
        /// Downed teammate this player is dragging, or null (GDD 9.5).
        /// Hands-exclusive with <see cref="Carrying"/> — a body and a box do
        /// not share a grip. One-directional like a crate's HeldBy inverse:
        /// the dragged body carries no back-reference, so "who drags me" is a
        /// scan, and there are at most five players to scan.
        /// </summary>
        public string Dragging;

        public readonly Inventory Inventory = new Inventory();

        /// <summary>
        /// The one replicated law of motion: percentage of full speed,
        /// quantized at the source by <see cref="HealthSystem.Recompute"/> and
        /// nobody else. Both the server tick and client prediction multiply
        /// PlayerSpeed by this same byte, so no float-vs-wire divergence can
        /// exist. A stepwise constant by design — changed only by discrete
        /// server events, never ramped per tick.
        /// </summary>
        public byte MoveSpeedPct = 100;

        /// <summary>GDD 9.3 conditions. Snapshots copy the contents separately, like Inventory.</summary>
        public readonly List<ConditionState> Conditions = new List<ConditionState>();

        /// <summary>
        /// GDD 9.5. Downed refuses every verb server-side and zeroes the
        /// speed law; a teammate's kneel revives. Set only by HealthSystem.
        /// </summary>
        public PlayerLifeState LifeState = PlayerLifeState.Active;

        /// <summary>
        /// GDD 9.4, quantized for the wire like the speed law. Written only
        /// by <see cref="StressSystem"/> each tick from the accumulator.
        /// </summary>
        public byte StressPct;

        /// <summary>Server-private stress accumulator; the byte is its rounding.</summary>
        public float StressAccumulator;

        /// <summary>Treatment channel target, or null. Server-private; never replicated.</summary>
        public string TreatingTargetId;

        /// <summary>Ticks left on the treatment channel. Server-private.</summary>
        public int TreatTicksRemaining;

        /// <summary>
        /// The channel's STARTED length, so the completion record can state
        /// the kneel that actually happened — a shaken medic's 135-tick
        /// channel recorded as the constant 90 was fabricated evidence, the
        /// exact red line GDD 9.4 draws. Server-private.
        /// </summary>
        public int TreatChannelLengthTicks;

        /// <summary>
        /// Shallow for the inventory and conditions: snapshots copy their
        /// contents separately. Callers that mutate a copied player's
        /// inventory would be mutating the live one, which is why nothing
        /// does. The treatment channel fields are server-private and
        /// deliberately not carried.
        /// </summary>
        public PlayerState Copy() => new PlayerState
        {
            Id = Id,
            Name = Name,
            Position = Position,
            Yaw = Yaw,
            Carrying = Carrying,
            Dragging = Dragging,
            MoveSpeedPct = MoveSpeedPct,
            LifeState = LifeState,
            StressPct = StressPct,
        };
    }

    /// <summary>A door: an obstacle that can stop being one (GDD 14.5).</summary>
    public sealed class DoorState
    {
        public string Id;
        public bool Open;

        /// <summary>The circuit that must be live for the door to operate.</summary>
        public string CircuitId;

        public DoorState Copy() => new DoorState { Id = Id, Open = Open, CircuitId = CircuitId };
    }

    /// <summary>A power circuit with one switch somewhere in the world.</summary>
    public sealed class CircuitState
    {
        public string Id;
        public bool On;
        public Vector3 SwitchPosition;

        public CircuitState Copy() => new CircuitState
        {
            Id = Id,
            On = On,
            SwitchPosition = SwitchPosition,
        };
    }

    /// <summary>Equipment placed into the world and left there.</summary>
    public sealed class DeployedItemState
    {
        /// <summary>Unique per placement, e.g. "deployed-3".</summary>
        public string Id;

        /// <summary>Which <see cref="ItemCatalog"/> entry this is.</summary>
        public string DefinitionId;

        public Vector3 Position;

        /// <summary>Who placed it. Kept for the debrief's equipment stewardship line.</summary>
        public string DeployedBy;

        public DeployedItemState Copy() => new DeployedItemState
        {
            Id = Id,
            DefinitionId = DefinitionId,
            Position = Position,
            DeployedBy = DeployedBy,
        };
    }

    public sealed class CrateState
    {
        public string Id;
        public Vector3 Position;

        /// <summary>Player carrying this crate, or null if resting in the world.</summary>
        public string HeldBy;

        public CrateState Copy() => new CrateState
        {
            Id = Id,
            Position = Position,
            HeldBy = HeldBy,
        };
    }

    /// <summary>
    /// Full replicated state. No delta encoding and no interest management yet —
    /// both arrive when maps grow (GDD 20.4), and neither can be tuned before
    /// there is something to measure.
    /// </summary>
    public sealed class WorldSnapshot
    {
        public int Tick;
        public IReadOnlyList<PlayerState> Players;
        public IReadOnlyList<CrateState> Crates;
        public IReadOnlyList<DeployedItemState> Deployed;
        public IReadOnlyList<DoorState> Doors;
        public IReadOnlyList<CircuitState> Circuits;

        /// <summary>The anomaly's replicable truth, or null when none is loaded.</summary>
        public Anomaly.AnomalyState Anomaly;

        /// <summary>What each player is carrying, keyed by player id.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> Inventories;

        /// <summary>Each player's conditions, keyed by player id. Copies, like Inventories.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<ConditionState>> Conditions;
    }
}

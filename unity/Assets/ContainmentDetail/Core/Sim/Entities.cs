using System.Collections.Generic;
using System.Numerics;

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

        /// <summary>Crate this player is carrying, or null.</summary>
        public string Carrying;

        public PlayerState Copy() => new PlayerState
        {
            Id = Id,
            Name = Name,
            Position = Position,
            Yaw = Yaw,
            Carrying = Carrying,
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
    }
}

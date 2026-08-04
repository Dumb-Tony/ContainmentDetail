using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ContainmentDetail.Runtime.Net
{
    /// <summary>
    /// Wire types for the world snapshot.
    ///
    /// Deliberately separate from Core's own snapshot types. Core must not learn
    /// that a networking library exists, so the translation happens here, at the
    /// edge, and Core stays testable without one.
    ///
    /// Full state every snapshot, no delta encoding — the same order the browser
    /// prototype took, for the same reason: there is nothing to optimise before
    /// there is something to measure.
    /// </summary>
    public struct PlayerSnap : INetworkSerializable
    {
        public FixedString32Bytes Id;
        public Vector3 Position;
        public float Yaw;
        public FixedString32Bytes Carrying;

        /// <summary>
        /// Newest input this player's client had applied as of this snapshot.
        ///
        /// Carried per player rather than per message because a snapshot is
        /// broadcast to everyone, and an acknowledgement is meaningful only to
        /// the client it belongs to. Four bytes per player is the cost of each
        /// client being able to reconcile from a shared broadcast.
        /// </summary>
        public int AckSeq;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Id);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Yaw);
            serializer.SerializeValue(ref Carrying);
            serializer.SerializeValue(ref AckSeq);
        }
    }

    public struct CrateSnap : INetworkSerializable
    {
        public FixedString32Bytes Id;
        public Vector3 Position;
        public bool Held;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Id);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Held);
        }
    }

    public struct WorldSnapshotPayload : INetworkSerializable
    {
        public int Tick;
        public PlayerSnap[] Players;
        public CrateSnap[] Crates;

        /// <summary>
        /// Arrays of custom structs are written length-first and element-wise;
        /// NGO does not do this automatically for INetworkSerializable arrays.
        /// </summary>
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Tick);

            int playerCount = Players?.Length ?? 0;
            serializer.SerializeValue(ref playerCount);
            if (serializer.IsReader) Players = new PlayerSnap[playerCount];
            for (int i = 0; i < playerCount; i++) Players[i].NetworkSerialize(serializer);

            int crateCount = Crates?.Length ?? 0;
            serializer.SerializeValue(ref crateCount);
            if (serializer.IsReader) Crates = new CrateSnap[crateCount];
            for (int i = 0; i < crateCount; i++) Crates[i].NetworkSerialize(serializer);
        }
    }
}

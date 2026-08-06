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

        /// <summary>
        /// Item ids this player carries. Broadcast to everyone rather than
        /// targeted, because GDD 11.2 builds teamwork on knowing what the squad
        /// is carrying — "no remote observation" is a warning about the team's
        /// kit, not one player's.
        /// </summary>
        public FixedString32Bytes[] Inventory;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Id);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Yaw);
            serializer.SerializeValue(ref Carrying);
            serializer.SerializeValue(ref AckSeq);

            int itemCount = Inventory?.Length ?? 0;
            serializer.SerializeValue(ref itemCount);
            if (serializer.IsReader) Inventory = new FixedString32Bytes[itemCount];
            for (int i = 0; i < itemCount; i++) serializer.SerializeValue(ref Inventory[i]);
        }
    }

    public struct DeployedSnap : INetworkSerializable
    {
        public FixedString32Bytes Id;
        public FixedString32Bytes DefinitionId;
        public Vector3 Position;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Id);
            serializer.SerializeValue(ref DefinitionId);
            serializer.SerializeValue(ref Position);
        }
    }

    /// <summary>
    /// Door state only — geometry is static config both ends already have, so
    /// it never crosses the wire.
    /// </summary>
    public struct DoorSnap : INetworkSerializable
    {
        public FixedString32Bytes Id;
        public bool Open;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Id);
            serializer.SerializeValue(ref Open);
        }
    }

    public struct CircuitSnap : INetworkSerializable
    {
        public FixedString32Bytes Id;
        public bool On;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Id);
            serializer.SerializeValue(ref On);
        }
    }

    /// <summary>
    /// One observation as clients see it. Mirrors Core's ObservationRecord
    /// minus what must never cross the wire: there is no subject field and no
    /// authored-rule join key here, and that absence is the design — the
    /// server-only provenance sidecar holds both, and a memory-reading client
    /// finds nothing to read.
    /// </summary>
    public struct ObservationSnap : INetworkSerializable
    {
        public int Seq;
        public int Tick;
        public byte Kind;
        public byte Type;
        public byte Dimension;
        public byte Reliability;
        public byte Integrity;
        public byte Source;
        public FixedString32Bytes SourceId;
        public FixedString32Bytes ChannelId;
        public Vector3 Position;
        public int DurationTicks;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Seq);
            serializer.SerializeValue(ref Tick);
            serializer.SerializeValue(ref Kind);
            serializer.SerializeValue(ref Type);
            serializer.SerializeValue(ref Dimension);
            serializer.SerializeValue(ref Reliability);
            serializer.SerializeValue(ref Integrity);
            serializer.SerializeValue(ref Source);
            serializer.SerializeValue(ref SourceId);
            serializer.SerializeValue(ref ChannelId);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref DurationTicks);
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

    /// <summary>
    /// The anomaly as clients are allowed to know it. Present only while a
    /// thermal-imager carrier has it in range — coverage is a role someone
    /// holds, not a rendering feature — and when Present is false the position
    /// is zeroed BEFORE serialisation, so a memory-reading client watching the
    /// wire learns nothing from a snapshot it was not entitled to. State kind
    /// but never state id or definition internals: the tells say what it is
    /// doing; the investigation is working out why.
    /// </summary>
    public struct AnomalySnap : INetworkSerializable
    {
        public bool Present;
        public Vector3 Position;
        public byte StateKind;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Present);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref StateKind);
        }
    }

    public struct WorldSnapshotPayload : INetworkSerializable
    {
        public int Tick;
        public PlayerSnap[] Players;
        public CrateSnap[] Crates;
        public DeployedSnap[] Deployed;

        /// <summary>Players who have left the field, in extraction order.</summary>
        public FixedString32Bytes[] Extracted;

        public bool MissionComplete;

        /// <summary>
        /// The whole ledger, every snapshot — the full-state posture the rest
        /// of the payload already takes. Edge-triggered emission bounds the
        /// archive at hundreds of records per mission; when bandwidth is
        /// measured to matter, the ledger's SnapshotSince cursor is the
        /// pre-paid switch to deltas, with no schema change here.
        /// </summary>
        public ObservationSnap[] Observations;

        public DoorSnap[] Doors;
        public CircuitSnap[] Circuits;
        public AnomalySnap Anomaly;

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

            int deployedCount = Deployed?.Length ?? 0;
            serializer.SerializeValue(ref deployedCount);
            if (serializer.IsReader) Deployed = new DeployedSnap[deployedCount];
            for (int i = 0; i < deployedCount; i++) Deployed[i].NetworkSerialize(serializer);

            int extractedCount = Extracted?.Length ?? 0;
            serializer.SerializeValue(ref extractedCount);
            if (serializer.IsReader) Extracted = new FixedString32Bytes[extractedCount];
            for (int i = 0; i < extractedCount; i++) serializer.SerializeValue(ref Extracted[i]);

            serializer.SerializeValue(ref MissionComplete);

            int observationCount = Observations?.Length ?? 0;
            serializer.SerializeValue(ref observationCount);
            if (serializer.IsReader) Observations = new ObservationSnap[observationCount];
            for (int i = 0; i < observationCount; i++) Observations[i].NetworkSerialize(serializer);

            int doorCount = Doors?.Length ?? 0;
            serializer.SerializeValue(ref doorCount);
            if (serializer.IsReader) Doors = new DoorSnap[doorCount];
            for (int i = 0; i < doorCount; i++) Doors[i].NetworkSerialize(serializer);

            int circuitCount = Circuits?.Length ?? 0;
            serializer.SerializeValue(ref circuitCount);
            if (serializer.IsReader) Circuits = new CircuitSnap[circuitCount];
            for (int i = 0; i < circuitCount; i++) Circuits[i].NetworkSerialize(serializer);

            Anomaly.NetworkSerialize(serializer);
        }
    }
}

using System.Linq;
using ContainmentDetail.Runtime.Net;
using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ContainmentDetail.Runtime.Tests
{
    /// <summary>
    /// Serializes WorldSnapshotPayload through the real FastBuffer writer and
    /// reader, because nothing else does: in host mode BroadcastSnapshot hands
    /// ApplySnapshot the in-memory object and skips the RPC when the host is
    /// alone, so every PlayMode "replication" assertion passes without the
    /// hand-rolled NetworkSerialize ever running. The dangerous bugs in that
    /// code are asymmetries — a forgotten IsReader allocation branch, an
    /// inconsistent writer/reader path — and they ship silently unless the
    /// bytes themselves are round-tripped.
    /// </summary>
    [TestFixture]
    public class NetSnapshotRoundTripTests
    {
        static WorldSnapshotPayload RoundTrip(in WorldSnapshotPayload payload)
        {
            var writer = new FastBufferWriter(65536, Allocator.Temp);
            try
            {
                writer.WriteNetworkSerializable(payload);

                var reader = new FastBufferReader(writer, Allocator.Temp);
                try
                {
                    reader.ReadNetworkSerializable(out WorldSnapshotPayload decoded);

                    Assert.That(reader.Position, Is.EqualTo(writer.Position),
                        "trailing bytes: the reader consumed a different length than the writer produced");
                    return decoded;
                }
                finally { reader.Dispose(); }
            }
            finally { writer.Dispose(); }
        }

        [Test]
        public void AFullyPopulatedPayloadSurvivesTheWire()
        {
            var payload = new WorldSnapshotPayload
            {
                Tick = 1234,
                MissionComplete = true,
                Players = new[]
                {
                    new PlayerSnap
                    {
                        Id = "client-1",
                        Position = new Vector3(1.5f, 0f, -2.25f),
                        Yaw = 1.57f,
                        Carrying = "crate-2",
                        Dragging = "client-2",
                        StressPct = 63,
                        AckSeq = 917,
                        Inventory = new FixedString32Bytes[] { "motion-sensor", "trauma-kit" },
                        MoveSpeedPct = 70,
                        HazardProximity = 2,
                        LifeState = 1,
                        // Kind/severity/stabilized only. ConditionSnap has no
                        // SourceId field to leak — that is the wire contract.
                        Conditions = new[]
                        {
                            new ConditionSnap { Kind = 3, Severity = 2, Stabilized = false },
                            new ConditionSnap { Kind = 2, Severity = 3, Stabilized = true },
                        },
                    },
                    new PlayerSnap
                    {
                        Id = "client-2",
                        Position = new Vector3(-4f, 0f, 6f),
                        Yaw = -0.5f,
                        Carrying = "",
                        AckSeq = 3,
                        // Empty is a distinct case from null and both must decode.
                        Inventory = new FixedString32Bytes[0],
                    },
                    new PlayerSnap
                    {
                        Id = "client-3",
                        Position = Vector3.zero,
                        Yaw = 0f,
                        Carrying = "",
                        AckSeq = 0,
                        Inventory = null,
                    },
                },
                Crates = new[]
                {
                    new CrateSnap { Id = "crate-1", Position = new Vector3(3f, 0.6f, 2f), Held = true },
                },
                Deployed = new[]
                {
                    new DeployedSnap { Id = "deployed-1", DefinitionId = "motion-sensor", Position = new Vector3(0f, 0f, 1f) },
                    new DeployedSnap { Id = "deployed-2", DefinitionId = "remote-camera", Position = new Vector3(2f, 0f, -3f) },
                },
                Extracted = new FixedString32Bytes[] { "client-9" },
                Doors = new[]
                {
                    new DoorSnap { Id = "door-1", Open = true },
                },
                Circuits = new[]
                {
                    new CircuitSnap { Id = "circuit-1", On = true },
                    new CircuitSnap { Id = "circuit-2", On = false },
                },
                Observations = new[]
                {
                    new ObservationSnap
                    {
                        Seq = 1, Tick = 400, Kind = 0, Type = 4, Dimension = 1,
                        Reliability = 0, Integrity = 0, Source = 0,
                        SourceId = "deployed-1", ChannelId = "motion",
                        Position = new Vector3(0f, 0f, 1f), DurationTicks = 0,
                    },
                    new ObservationSnap
                    {
                        Seq = 2, Tick = 460, Kind = 1, Type = 4, Dimension = 1,
                        Reliability = 0, Integrity = 0, Source = 0,
                        SourceId = "deployed-1", ChannelId = "motion",
                        Position = new Vector3(0f, 0f, 1f), DurationTicks = 20,
                    },
                },
                Anomaly = new AnomalySnap
                {
                    Present = true,
                    Position = new Vector3(-9f, 0f, 9f),
                    StateKind = 2,
                },
            };

            var decoded = RoundTrip(payload);

            Assert.That(decoded.Tick, Is.EqualTo(1234));
            Assert.That(decoded.MissionComplete, Is.True);

            Assert.That(decoded.Players, Has.Length.EqualTo(3));
            Assert.That(decoded.Players[0].Id.ToString(), Is.EqualTo("client-1"));
            Assert.That(decoded.Players[0].Position, Is.EqualTo(new Vector3(1.5f, 0f, -2.25f)));
            Assert.That(decoded.Players[0].Yaw, Is.EqualTo(1.57f));
            Assert.That(decoded.Players[0].Carrying.ToString(), Is.EqualTo("crate-2"));
            Assert.That(decoded.Players[0].Dragging.ToString(), Is.EqualTo("client-2"),
                "the drag slice's one wire field must survive the hand-rolled serializer");
            Assert.That(decoded.Players[0].StressPct, Is.EqualTo(63),
                "the stress byte must survive the hand-rolled serializer");
            Assert.That(decoded.Players[1].Dragging.ToString(), Is.Empty,
                "an unset Dragging decodes as empty, the not-dragging sentinel");
            Assert.That(decoded.Players[0].AckSeq, Is.EqualTo(917));
            Assert.That(decoded.Players[0].Inventory, Has.Length.EqualTo(2));
            Assert.That(decoded.Players[0].Inventory[0].ToString(), Is.EqualTo("motion-sensor"));
            Assert.That(decoded.Players[0].Inventory[1].ToString(), Is.EqualTo("trauma-kit"));
            Assert.That(decoded.Players[1].Inventory, Is.Empty);
            Assert.That(decoded.Players[2].Inventory, Is.Empty,
                "null must decode as empty, not null-reference on the reader side");

            Assert.That(decoded.Players[0].MoveSpeedPct, Is.EqualTo((byte)70));
            Assert.That(decoded.Players[0].HazardProximity, Is.EqualTo((byte)2));
            Assert.That(decoded.Players[0].LifeState, Is.EqualTo((byte)1), "downed must replicate");
            Assert.That(decoded.Players[1].LifeState, Is.EqualTo((byte)0));
            Assert.That(decoded.Players[0].Conditions, Has.Length.EqualTo(2));
            Assert.That(decoded.Players[0].Conditions[0].Kind, Is.EqualTo((byte)3));
            Assert.That(decoded.Players[0].Conditions[0].Severity, Is.EqualTo((byte)2));
            Assert.That(decoded.Players[0].Conditions[0].Stabilized, Is.False);
            Assert.That(decoded.Players[0].Conditions[1].Stabilized, Is.True);
            Assert.That(decoded.Players[1].Conditions, Is.Empty,
                "null conditions must decode as empty");

            Assert.That(decoded.Crates, Has.Length.EqualTo(1));
            Assert.That(decoded.Crates[0].Held, Is.True);

            Assert.That(decoded.Deployed, Has.Length.EqualTo(2));
            Assert.That(decoded.Deployed[1].DefinitionId.ToString(), Is.EqualTo("remote-camera"));

            Assert.That(decoded.Extracted, Has.Length.EqualTo(1));
            Assert.That(decoded.Extracted[0].ToString(), Is.EqualTo("client-9"));

            Assert.That(decoded.Observations, Has.Length.EqualTo(2));
            Assert.That(decoded.Observations[0].Kind, Is.EqualTo((byte)0));
            Assert.That(decoded.Observations[1].DurationTicks, Is.EqualTo(20));
            Assert.That(decoded.Observations[1].SourceId.ToString(), Is.EqualTo("deployed-1"));

            Assert.That(decoded.Doors, Has.Length.EqualTo(1));
            Assert.That(decoded.Doors[0].Id.ToString(), Is.EqualTo("door-1"));
            Assert.That(decoded.Doors[0].Open, Is.True);

            Assert.That(decoded.Circuits, Has.Length.EqualTo(2));
            Assert.That(decoded.Circuits[0].On, Is.True);
            Assert.That(decoded.Circuits[1].On, Is.False);

            Assert.That(decoded.Anomaly.Present, Is.True);
            Assert.That(decoded.Anomaly.Position, Is.EqualTo(new Vector3(-9f, 0f, 9f)));
            Assert.That(decoded.Anomaly.StateKind, Is.EqualTo((byte)2));
        }

        [Test]
        public void ConditionSnapCarriesExactlyThreeFieldsAndNoProvenance()
        {
            // The wire contract as an assertion, not a comment: adding a
            // SourceId field plus its SerializeValue line would leak
            // "graybox-draught:chill-contact" to clients — the identifier
            // AnomalySnap deliberately withholds — and round-trip symmetry
            // alone would never notice.
            var fields = typeof(ConditionSnap).GetFields(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            var names = fields.Select(f => f.Name).OrderBy(n => n).ToArray();

            Assert.That(names, Is.EqualTo(new[] { "Kind", "Severity", "Stabilized" }),
                "ConditionSnap's field set is a privacy contract; a new field needs a design ruling");
        }

        [Test]
        public void AnAllNullPayloadDecodesAsEmptyEverything()
        {
            var decoded = RoundTrip(new WorldSnapshotPayload { Tick = 7 });

            Assert.That(decoded.Tick, Is.EqualTo(7));
            Assert.That(decoded.MissionComplete, Is.False);
            Assert.That(decoded.Players, Is.Empty);
            Assert.That(decoded.Crates, Is.Empty);
            Assert.That(decoded.Deployed, Is.Empty);
            Assert.That(decoded.Extracted, Is.Empty);
            Assert.That(decoded.Observations, Is.Empty);
            Assert.That(decoded.Doors, Is.Empty);
            Assert.That(decoded.Circuits, Is.Empty);

            Assert.That(decoded.Anomaly.Present, Is.False,
                "no coverage decodes as absent");
            Assert.That(decoded.Anomaly.Position, Is.EqualTo(Vector3.zero),
                "an absent anomaly must carry a zeroed position, not a leaked one");
        }
    }
}

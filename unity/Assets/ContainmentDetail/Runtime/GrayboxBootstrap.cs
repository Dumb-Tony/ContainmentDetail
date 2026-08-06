using System.IO;
using ContainmentDetail.Core.Items;
using ContainmentDetail.Core.Sim;
using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// Turns an empty scene into the playable graybox on Play: the arena
    /// shell, a single-process <see cref="WorldHost"/>, keyboard input, the
    /// authored content (equipment roster and the graybox-draught, loaded
    /// through the same refusing parsers a mission uses), a full field kit,
    /// and an IMGUI HUD that reads only what the simulation says.
    ///
    /// This is the editor's front door. The networked host is exercised by
    /// the PlayMode suite and the two-process harness; this scene exists so a
    /// person can walk the room the tests prove.
    /// </summary>
    public sealed class GrayboxBootstrap : MonoBehaviour
    {
        WorldHost _host;
        string _contentNote;

        void Awake()
        {
            // The playable scene runs the incident site, not the fixture.
            GrayboxEnvironment.BuildShell(Maps.PlantRoom);
            GrayboxEnvironment.BuildCamera(new GameObject("CameraRig"));

            // The host lives on an inactive child just long enough to be
            // told which map to seed — Awake fires on activation, and the
            // world seeds exactly once, at construction.
            var hostObject = new GameObject("WorldHost");
            hostObject.transform.SetParent(transform, false);
            hostObject.SetActive(false);
            _host = hostObject.AddComponent<WorldHost>();
            _host.MapId = Maps.PlantRoom.Id;
            hostObject.AddComponent<LocalInputSource>();
            hostObject.SetActive(true);
        }

        void Start()
        {
            // Content loads in Start, after WorldHost.Awake has built the
            // world. Editor-only pathing: the repo's content directory sits
            // two levels above Assets. A shipped build will carry content in
            // StreamingAssets; the graybox is honest about not being one.
            string contentRoot = Path.GetFullPath(
                Path.Combine(Application.dataPath, "..", "..", "content"));

            try
            {
                Content.EquipmentContent.Apply(File.ReadAllText(
                    Path.Combine(contentRoot, "equipment", "items.json")));
                _host.LoadAnomaly(File.ReadAllText(
                    Path.Combine(contentRoot, "anomalies", "graybox-draught.json")));
                _contentNote = "graybox-draught is in the plant room, NW — " +
                    "it wakes if warmth lingers within 12m, and walls are not warmth's problem";
            }
            catch (System.Exception exception)
            {
                // A refused file is a loud note, not a broken scene: the
                // world still runs, anomaly-free, exactly like a mission
                // whose content failed the gate.
                _contentNote = $"content refused: {exception.Message}";
                Debug.LogWarning($"[graybox] {_contentNote}");
            }

            // The full field kit, on top of the host's standard issue
            // (motion sensor + remote camera): eyes for the thermal gate, a
            // lure and a case for the fence-and-seal loop. GDD 9.2 slots:
            // belt 2 (compact), general 2, long 1 — exactly full.
            _host.World.GiveItem(WorldHost.LocalPlayerId, ItemCatalog.ThermalImager);
            _host.World.GiveItem(WorldHost.LocalPlayerId, ItemCatalog.ReinforcedTransitCase);
            _host.World.GiveItem(WorldHost.LocalPlayerId, ItemCatalog.FloodlightTripod);
        }

        void OnGUI()
        {
            var world = _host != null ? _host.World : null;
            if (world == null) return;

            var snapshot = world.Snapshot();
            var builder = new System.Text.StringBuilder(512);

            builder.AppendLine("CONTAINMENT DETAIL — graybox");
            builder.AppendLine("WASD move   E grab/release crate   1-6 deploy item   R retrieve");
            builder.AppendLine("T door   G switch   H treat self   X extract (in the green zone)");
            builder.AppendLine();

            var player = world.PlayerFor(WorldHost.LocalPlayerId);
            if (player == null)
            {
                builder.AppendLine(world.MissionComplete
                    ? "EXTRACTED — mission complete."
                    : "EXTRACTED.");
            }
            else
            {
                if (snapshot.Inventories.TryGetValue(WorldHost.LocalPlayerId, out var items))
                {
                    builder.AppendLine("Carried:");
                    for (int i = 0; i < items.Count; i++)
                        builder.AppendLine($"  {i + 1}. {items[i]}");
                }

                if (player.LifeState == PlayerLifeState.Downed)
                    builder.AppendLine("DOWN — a teammate must kneel beside you (solo: this run is over)");

                if (player.Carrying != null)
                    builder.AppendLine($"Hands: {player.Carrying} (carry law {SimConfig.CarrySpeedPct}%)");

                builder.AppendLine($"Speed: {player.MoveSpeedPct}%");
                foreach (var condition in player.Conditions)
                    builder.AppendLine(
                        $"  {condition.Kind} {condition.Severity}{(condition.Stabilized ? " (stabilized)" : "")}");

                if (player.TreatingTargetId != null)
                    builder.AppendLine($"Treating… {player.TreatTicksRemaining} ticks");
            }

            builder.AppendLine();
            builder.AppendLine(world.AnomalyOnThermal()
                ? "THERMAL: contact — the mass is on somebody's imager"
                : "THERMAL: no coverage");
            builder.AppendLine($"Observations: {world.Evidence.SnapshotAll().Count}");
            builder.AppendLine(_contentNote ?? string.Empty);

            GUI.Label(new Rect(12f, 10f, 560f, 460f), builder.ToString());
        }
    }
}

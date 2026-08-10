using System.Collections.Generic;
using ContainmentDetail.Core.Sim;
using UnityEngine;

namespace ContainmentDetail.Runtime
{
    /// <summary>
    /// The field tablet, graybox edition: Q raises it, Q puts it away. An
    /// evidence log, a medical readout, and a mission line — every word of
    /// it read from simulation state through <see cref="TabletFormatter"/>,
    /// nothing invented, nothing the server didn't say.
    ///
    /// Deliberately an overlay, not a pause: the world keeps ticking while
    /// you read, which is the co-op bargain — someone should be watching
    /// the corridor while someone reads the log.
    /// </summary>
    public sealed class TabletOverlay : MonoBehaviour
    {
        const int VisibleEntries = 14;

        WorldHost _host;
        string _built;
        int _builtTick = -1;
        bool _builtVisible;

        /// <summary>Whether the tablet is raised. State, so tests can see it.</summary>
        public bool Visible { get; private set; }

        public void Bind(WorldHost host) => _host = host;

        /// <summary>Raise or stow. Public so a test can drive it without faking keys.</summary>
        public void Toggle()
        {
            Visible = !Visible;
            if (!Visible) _builtVisible = false;
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Q)) Toggle();
        }

        void OnGUI()
        {
            if (!Visible || _host == null || _host.World == null) return;

            // Content can only change at the simulation tick, and IMGUI calls
            // this at least twice per frame — the string rebuilds at 30Hz at
            // most, not per event, so a long mission's ledger never becomes
            // per-frame allocation churn.
            if (_builtTick != _host.World.Tick || !_builtVisible)
            {
                _built = Build(_host.World);
                _builtTick = _host.World.Tick;
                _builtVisible = true;
            }

            float width = 520f;
            float height = 480f;
            var area = new Rect(Screen.width - width - 16f, 12f, width, height);
            GUI.Box(area, GUIContent.none);
            GUI.Label(new Rect(area.x + 12f, area.y + 8f, width - 24f, height - 16f), _built);
        }

        static string Build(WorldState world)
        {
            var builder = new System.Text.StringBuilder(1024);

            builder.AppendLine("FIELD TABLET — incident log");
            builder.AppendLine($"map: {world.Map.Id}    {TabletFormatter.Clock(world.Tick)}");
            builder.AppendLine(world.AnomalyOnThermal()
                ? "thermal: CONTACT"
                : "thermal: no coverage");
            builder.AppendLine();

            builder.AppendLine("— EVIDENCE —");
            var records = world.Evidence.SnapshotAll();
            if (records.Count == 0)
            {
                builder.AppendLine("no observations logged. deploy instruments.");
            }
            else
            {
                int first = Mathf.Max(0, records.Count - VisibleEntries);
                if (first > 0) builder.AppendLine($"… {first} earlier entries");
                for (int i = first; i < records.Count; i++)
                {
                    var record = records[i];
                    builder.AppendLine(TabletFormatter.ObservationLine(
                        record.Kind, record.Reliability, record.Tick,
                        record.SourceId, record.ChannelId, record.DurationTicks));
                }
            }

            builder.AppendLine();
            builder.AppendLine("— MEDICAL —");
            var player = world.PlayerFor(WorldHost.LocalPlayerId);
            if (player == null)
            {
                builder.AppendLine("extracted.");
            }
            else
            {
                if (player.LifeState == PlayerLifeState.Downed)
                    builder.AppendLine("DOWN — awaiting rescue");
                builder.AppendLine($"speed {player.MoveSpeedPct}%");
                builder.AppendLine(
                    $"stress {player.StressPct}% ({StressSystem.BandWord(player.StressPct)})");
                if (player.Conditions.Count == 0)
                    builder.AppendLine("no conditions");
                foreach (var condition in player.Conditions)
                    builder.AppendLine("  " + TabletFormatter.ConditionLine(
                        condition.Kind, condition.Severity, condition.Stabilized));
                if (player.TreatingTargetId != null)
                    builder.AppendLine(
                        $"treating… {TabletFormatter.Span(player.TreatTicksRemaining)} remaining");
            }

            builder.AppendLine();
            builder.AppendLine("— MISSION —");
            builder.AppendLine($"extracted: {world.Extracted.Count}");
            if (world.MissionComplete) builder.AppendLine("MISSION COMPLETE");

            return builder.ToString();
        }
    }
}

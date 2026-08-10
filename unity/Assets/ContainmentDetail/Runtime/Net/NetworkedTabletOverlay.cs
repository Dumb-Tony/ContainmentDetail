using ContainmentDetail.Core.Sim;
using UnityEngine;

namespace ContainmentDetail.Runtime.Net
{
    /// <summary>
    /// The field tablet, networked edition: the same surface, read entirely
    /// from replicated snapshots — observations, the local operative's
    /// conditions, the session — through the same
    /// <see cref="TabletFormatter"/> the single-process tablet uses. The
    /// byte-widening weld exists exactly for this component: both tablets
    /// must render an observation identically or one of them is lying.
    /// </summary>
    public sealed class NetworkedTabletOverlay : MonoBehaviour
    {
        const int VisibleEntries = 14;

        NetworkedWorldHost _host;
        string _built;
        int _builtTick = -1;

        public bool Visible { get; private set; }

        public void Bind(NetworkedWorldHost host) => _host = host;

        public void Toggle()
        {
            Visible = !Visible;
            if (!Visible)
            {
                _built = null;
                _builtTick = -1;
            }
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Q)) Toggle();
        }

        /// <summary>
        /// The exact text the raised tablet draws right now. Public so tests
        /// can pin the wire-to-formatter weld without needing OnGUI to run —
        /// batchmode does not reliably deliver GUI events.
        /// </summary>
        public string RenderText() => Build();

        void OnGUI()
        {
            if (!Visible || _host == null) return;

            // Rebuild when a new snapshot applied — or when there is no text
            // at all, which is how the tablet is honest before the FIRST
            // snapshot: LastAppliedTick starts at the same -1 the stow-time
            // sentinel uses, and without the null check the panel would draw
            // as an empty grey box until the wire delivered something.
            if (_built == null || _builtTick != _host.LastAppliedTick)
            {
                _built = Build();
                _builtTick = _host.LastAppliedTick;
            }

            float width = 520f;
            float height = 480f;
            var area = new Rect(Screen.width - width - 16f, 12f, width, height);
            GUI.Box(area, GUIContent.none);
            GUI.Label(new Rect(area.x + 12f, area.y + 8f, width - 24f, height - 16f), _built);
        }

        string Build()
        {
            var builder = new System.Text.StringBuilder(1024);

            builder.AppendLine("FIELD TABLET — incident log");
            // Before the first snapshot there is no clock worth printing —
            // a fabricated T+0:00 would be the tablet's first lie.
            builder.AppendLine(_host.LastAppliedTick < 0
                ? $"map: {_host.SessionMapId ?? "no session"}    awaiting first snapshot"
                : $"map: {_host.SessionMapId ?? "no session"}    {TabletFormatter.Clock(_host.LastAppliedTick)}");
            builder.AppendLine(_host.LastAnomaly.Present
                ? "thermal: CONTACT"
                : "thermal: no coverage");
            builder.AppendLine();

            builder.AppendLine("— EVIDENCE —");
            var records = _host.Observations;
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
                        record.SourceId.ToString(), record.ChannelId.ToString(),
                        record.DurationTicks));
                }
            }

            builder.AppendLine();
            builder.AppendLine("— MEDICAL —");
            if (_host.LocalExtracted)
            {
                // Off the field: the per-player lines below would repeat the
                // last IN-field state forever — a drag-extracted casualty's
                // would read DOWN after the rescue already succeeded.
                builder.AppendLine("EXTRACTED — recovered from the field");
            }
            else
            {
                if (_host.LocalDowned) builder.AppendLine("DOWN — awaiting rescue");
                builder.AppendLine($"speed {_host.LocalMoveSpeedPct}%");
                builder.AppendLine(
                    $"stress {_host.LocalStressPct}% ({StressSystem.BandWord(_host.LocalStressPct)})");
                if (_host.LocalConditions.Count == 0)
                    builder.AppendLine("no conditions");
                foreach (var condition in _host.LocalConditions)
                    builder.AppendLine("  " + TabletFormatter.ConditionLine(
                        (ConditionKind)condition.Kind,
                        (ConditionSeverity)condition.Severity,
                        condition.Stabilized));
            }

            builder.AppendLine();
            builder.AppendLine("— MISSION —");
            builder.AppendLine($"extracted: {_host.ExtractedPlayers.Count}");
            if (_host.MissionComplete) builder.AppendLine("MISSION COMPLETE");

            return builder.ToString();
        }
    }
}

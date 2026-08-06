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
            if (!Visible) _builtTick = -1;
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Q)) Toggle();
        }

        void OnGUI()
        {
            if (!Visible || _host == null) return;

            if (_builtTick != _host.LastAppliedTick)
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
            builder.AppendLine(
                $"map: {_host.SessionMapId ?? "no session"}    {TabletFormatter.Clock(_host.LastAppliedTick)}");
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
            if (_host.LocalDowned) builder.AppendLine("DOWN — awaiting rescue");
            builder.AppendLine($"speed {_host.LocalMoveSpeedPct}%");
            if (_host.LocalConditions.Count == 0)
                builder.AppendLine("no conditions");
            foreach (var condition in _host.LocalConditions)
                builder.AppendLine("  " + TabletFormatter.ConditionLine(
                    (ConditionKind)condition.Kind,
                    (ConditionSeverity)condition.Severity,
                    condition.Stabilized));

            builder.AppendLine();
            builder.AppendLine("— MISSION —");
            builder.AppendLine($"extracted: {_host.ExtractedPlayers.Count}");
            if (_host.MissionComplete) builder.AppendLine("MISSION COMPLETE");

            return builder.ToString();
        }
    }
}

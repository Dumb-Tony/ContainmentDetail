namespace ContainmentDetail.Core.Anomaly
{
    /// <summary>
    /// GDD 5.4's accumulator. A director INPUT, not a rage meter — which is
    /// why it is deliberately absent from WorldSnapshot: the wire cannot leak
    /// what the wire cannot even reach. Tiny today; it exists as a named
    /// service so the director reads a thing with a name rather than a loose
    /// integer someone later replicates by accident.
    /// </summary>
    public sealed class IncidentPressure
    {
        public int Value { get; private set; }

        public void Add(int delta)
        {
            Value += delta;
            if (Value < 0) Value = 0;
        }
    }
}

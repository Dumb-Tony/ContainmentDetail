using System.Collections.Generic;

namespace ContainmentDetail.Core.Items
{
    /// <summary>
    /// The items that exist.
    ///
    /// Hard-coded for now, and that is a deliberate placeholder rather than a
    /// design decision. GDD 20.6 wants content in versioned JSON validated at
    /// build and load, and the anomaly schema already works that way. Equipment
    /// should follow once there is more than a handful — a C# list is the wrong
    /// place for designers to author from, and the attribution and validation
    /// gates cannot reach it here.
    ///
    /// The subset is drawn from the vertical slice list in GDD 26.2.
    /// </summary>
    public static class ItemCatalog
    {
        public const string MotionSensor = "motion-sensor";
        public const string RemoteCamera = "remote-camera";
        public const string FloodlightTripod = "floodlight-tripod";
        public const string ThermalImager = "thermal-imager";
        public const string TraumaKit = "trauma-kit";
        public const string PortableBarrier = "portable-barrier";
        public const string ReinforcedTransitCase = "reinforced-transit-case";

        static Dictionary<string, ItemDefinition> Definitions = BuiltIns();

        /// <summary>
        /// Replaces the whole roster from parsed content — the load half of GDD
        /// 20.6's "validated at build and load". Parsing lives outside Core so
        /// Core stays free of any JSON library; by the time definitions reach
        /// here they are already validated data.
        ///
        /// Static mutable state is a deliberate, documented tradeoff: an
        /// injected catalog instance would thread through Inventory and
        /// WorldState for no behavioural gain while the process only ever hosts
        /// one roster. Revisit if two worlds with different content ever need
        /// to coexist in one process.
        /// </summary>
        public static void ReplaceAll(IEnumerable<ItemDefinition> definitions)
        {
            var next = new Dictionary<string, ItemDefinition>();
            foreach (var definition in definitions)
                next[definition.Id] = definition;

            if (next.Count == 0)
                throw new System.ArgumentException("an empty catalog would brick every inventory");

            Definitions = next;
        }

        /// <summary>Restores the compiled-in roster. Tests use this to unpollute.</summary>
        public static void ResetToBuiltIns() => Definitions = BuiltIns();

        static Dictionary<string, ItemDefinition> BuiltIns() =>
            new Dictionary<string, ItemDefinition>
            {
                [MotionSensor] = new ItemDefinition(
                    MotionSensor, "Motion sensor", ItemBulk.Compact, ItemRole.Detection, deployable: true),

                [RemoteCamera] = new ItemDefinition(
                    RemoteCamera, "Remote camera", ItemBulk.Compact, ItemRole.Detection, deployable: true),

                [FloodlightTripod] = new ItemDefinition(
                    FloodlightTripod, "Floodlight tripod", ItemBulk.Long, ItemRole.Containment,
                    deployable: true, heatOutputCelsius: 60f),

                [ThermalImager] = new ItemDefinition(
                    ThermalImager, "Thermal imager", ItemBulk.General, ItemRole.Detection),

                [TraumaKit] = new ItemDefinition(
                    TraumaKit, "Trauma kit", ItemBulk.Compact, ItemRole.Support),

                [PortableBarrier] = new ItemDefinition(
                    PortableBarrier, "Portable barrier", ItemBulk.General, ItemRole.Containment, deployable: true),

                [ReinforcedTransitCase] = new ItemDefinition(
                    ReinforcedTransitCase, "Reinforced transit case", ItemBulk.General, ItemRole.Containment, deployable: true),
            };

        public static bool TryGet(string id, out ItemDefinition definition) =>
            Definitions.TryGetValue(id ?? string.Empty, out definition);

        public static ItemDefinition Get(string id) =>
            Definitions.TryGetValue(id ?? string.Empty, out var definition) ? definition : null;

        public static IEnumerable<ItemDefinition> All => Definitions.Values;
    }
}

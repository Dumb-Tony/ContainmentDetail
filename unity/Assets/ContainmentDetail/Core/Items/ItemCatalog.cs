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

        static readonly Dictionary<string, ItemDefinition> Definitions =
            new Dictionary<string, ItemDefinition>
            {
                [MotionSensor] = new ItemDefinition(
                    MotionSensor, "Motion sensor", ItemBulk.Compact, ItemRole.Detection, deployable: true),

                [RemoteCamera] = new ItemDefinition(
                    RemoteCamera, "Remote camera", ItemBulk.Compact, ItemRole.Detection, deployable: true),

                [FloodlightTripod] = new ItemDefinition(
                    FloodlightTripod, "Floodlight tripod", ItemBulk.Long, ItemRole.Containment, deployable: true),

                [ThermalImager] = new ItemDefinition(
                    ThermalImager, "Thermal imager", ItemBulk.General, ItemRole.Detection),

                [TraumaKit] = new ItemDefinition(
                    TraumaKit, "Trauma kit", ItemBulk.Compact, ItemRole.Support),

                [PortableBarrier] = new ItemDefinition(
                    PortableBarrier, "Portable barrier", ItemBulk.General, ItemRole.Containment, deployable: true),
            };

        public static bool TryGet(string id, out ItemDefinition definition) =>
            Definitions.TryGetValue(id ?? string.Empty, out definition);

        public static ItemDefinition Get(string id) =>
            Definitions.TryGetValue(id ?? string.Empty, out var definition) ? definition : null;

        public static IEnumerable<ItemDefinition> All => Definitions.Values;
    }
}

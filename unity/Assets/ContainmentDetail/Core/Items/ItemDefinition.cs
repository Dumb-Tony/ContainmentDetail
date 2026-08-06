namespace ContainmentDetail.Core.Items
{
    /// <summary>
    /// How much space an item takes, which decides where it can be carried.
    /// GDD 9.2 splits carrying capacity by size rather than by weight.
    /// </summary>
    public enum ItemBulk
    {
        /// <summary>Belt-sized. Fits a belt slot, or a general slot at a pinch.</summary>
        Compact,

        /// <summary>Needs a general slot. Will not fit on a belt.</summary>
        General,

        /// <summary>A long tool or weapon. One slot, and only that slot.</summary>
        Long,

        /// <summary>Worn rather than carried.</summary>
        Worn,
    }

    /// <summary>
    /// What an item is for. GDD 10 groups equipment this way, and the grouping
    /// matters beyond flavour — loadout warnings are phrased in terms of it
    /// ("no remote observation", "limited medical capacity").
    /// </summary>
    public enum ItemRole
    {
        Detection,
        Containment,
        Support,
        Defensive,
    }

    /// <summary>
    /// A carryable piece of equipment.
    ///
    /// Deliberately data, not behaviour. GDD 10.1 says every item must ask a
    /// question, make an observation safer, create or hold a containment
    /// condition, restore a failed system, or protect someone — and none of
    /// those are properties of the item alone, they are properties of how the
    /// simulation uses it. So this type describes; it does not act.
    /// </summary>
    public sealed class ItemDefinition
    {
        public string Id { get; }
        public string DisplayName { get; }
        public ItemBulk Bulk { get; }
        public ItemRole Role { get; }

        /// <summary>Can be placed into the world and left there.</summary>
        public bool Deployable { get; }

        /// <summary>
        /// Core temperature this item emits when deployed; zero for cold
        /// equipment. A quantity, so it belongs to data — the heat physics
        /// (falloff, max-combining, the 40C gradient) stays in code.
        /// </summary>
        public float HeatOutputCelsius { get; }

        public ItemDefinition(
            string id,
            string displayName,
            ItemBulk bulk,
            ItemRole role,
            bool deployable = false,
            float heatOutputCelsius = 0f)
        {
            Id = id;
            DisplayName = displayName;
            Bulk = bulk;
            Role = role;
            Deployable = deployable;
            HeatOutputCelsius = heatOutputCelsius;
        }
    }
}

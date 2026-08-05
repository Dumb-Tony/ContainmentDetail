using System.Collections.Generic;

namespace ContainmentDetail.Core.Items
{
    /// <summary>
    /// What one operative is carrying, per the slot layout in GDD 9.2.
    ///
    ///   two belt slots      compact items only
    ///   two general slots   compact or general
    ///   one long-tool slot  a long tool or weapon
    ///   one worn slot       worn equipment
    ///
    /// Hands are deliberately not modelled here. GDD 9.2 keeps them separate
    /// for a mission object or a two-person carry, which is what
    /// <c>PlayerState.Carrying</c> already represents — a crate is not
    /// something you pocket.
    ///
    /// The point of the layout is pressure, not bookkeeping: "inventory
    /// pressure should create coordination, not constant menu management".
    /// Compact items falling back to general slots is what stops it becoming
    /// fiddly.
    /// </summary>
    public sealed class Inventory
    {
        public const int BeltSlots = 2;
        public const int GeneralSlots = 2;

        readonly List<string> _belt = new List<string>(BeltSlots);
        readonly List<string> _general = new List<string>(GeneralSlots);

        string _longTool;
        string _worn;

        public int Count =>
            _belt.Count + _general.Count +
            (_longTool != null ? 1 : 0) +
            (_worn != null ? 1 : 0);

        public IReadOnlyList<string> Belt => _belt;
        public IReadOnlyList<string> General => _general;
        public string LongTool => _longTool;
        public string Worn => _worn;

        public bool Contains(string itemId) =>
            _belt.Contains(itemId) || _general.Contains(itemId) ||
            _longTool == itemId || _worn == itemId;

        /// <summary>Whether the item would fit, without changing anything.</summary>
        public bool CanAdd(string itemId)
        {
            if (!ItemCatalog.TryGet(itemId, out var definition)) return false;

            switch (definition.Bulk)
            {
                case ItemBulk.Compact:
                    return _belt.Count < BeltSlots || _general.Count < GeneralSlots;
                case ItemBulk.General:
                    return _general.Count < GeneralSlots;
                case ItemBulk.Long:
                    return _longTool == null;
                case ItemBulk.Worn:
                    return _worn == null;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Adds the item if it fits. Belt is preferred for compact items so the
        /// scarcer general slots stay free for things that can only go there.
        /// </summary>
        public bool TryAdd(string itemId)
        {
            if (!ItemCatalog.TryGet(itemId, out var definition)) return false;

            switch (definition.Bulk)
            {
                case ItemBulk.Compact:
                    if (_belt.Count < BeltSlots) { _belt.Add(itemId); return true; }
                    if (_general.Count < GeneralSlots) { _general.Add(itemId); return true; }
                    return false;

                case ItemBulk.General:
                    if (_general.Count < GeneralSlots) { _general.Add(itemId); return true; }
                    return false;

                case ItemBulk.Long:
                    if (_longTool != null) return false;
                    _longTool = itemId;
                    return true;

                case ItemBulk.Worn:
                    if (_worn != null) return false;
                    _worn = itemId;
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>Removes one instance. False if it was not being carried.</summary>
        public bool Remove(string itemId)
        {
            if (_belt.Remove(itemId)) return true;
            if (_general.Remove(itemId)) return true;
            if (_longTool == itemId) { _longTool = null; return true; }
            if (_worn == itemId) { _worn = null; return true; }
            return false;
        }

        public void Clear()
        {
            _belt.Clear();
            _general.Clear();
            _longTool = null;
            _worn = null;
        }

        /// <summary>Everything carried, for snapshots and tests.</summary>
        public List<string> Snapshot()
        {
            var all = new List<string>(Count);
            all.AddRange(_belt);
            all.AddRange(_general);
            if (_longTool != null) all.Add(_longTool);
            if (_worn != null) all.Add(_worn);
            return all;
        }
    }
}

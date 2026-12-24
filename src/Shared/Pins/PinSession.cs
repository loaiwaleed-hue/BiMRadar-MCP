using System.Collections.Generic;

namespace BIMRadar.Mcp.Shared.Pins
{
    /// <summary>
    /// What the ribbon of THIS Revit session has bound. A button (slot) stands for one routine or workflow until Revit closes: once its pin is gone the slot
    /// is retired, so a keyboard shortcut or Quick Access button can never start something else. Revit-free.
    /// </summary>
    public sealed class PinSession
    {
        private readonly Dictionary<int, Pin> _bound = new Dictionary<int, Pin>();
        private readonly HashSet<int> _retired = new HashSet<int>();

        /// <summary>Slots a new pin must not get in this session.</summary>
        public ICollection<int> UsedSlots
        {
            get
            {
                var used = new HashSet<int>(_retired);
                used.UnionWith(_bound.Keys);
                return used;
            }
        }

        /// <summary>
        /// Takes the pins as the file has them now and returns the buttons to show. A slot that another session gave to a different item stays hidden until
        /// Revit is restarted.
        /// </summary>
        public List<Pin> Sync(IEnumerable<Pin> pins)
        {
            var show = new List<Pin>();
            var seen = new HashSet<int>();
            foreach (Pin p in pins)
            {
                Pin was;
                if (_retired.Contains(p.Slot)) { continue; }
                if (_bound.TryGetValue(p.Slot, out was) && was.Key != p.Key) { continue; }
                _bound[p.Slot] = p.Copy();
                seen.Add(p.Slot);
                show.Add(p.Copy());
            }
            foreach (int slot in _bound.Keys) { if (!seen.Contains(slot)) { _retired.Add(slot); } }
            return show;
        }

        /// <summary>What a click on a slot's button runs; null when that button was unpinned.</summary>
        public Pin TargetOf(int slot)
        {
            Pin p;
            return !_retired.Contains(slot) && _bound.TryGetValue(slot, out p) ? p.Copy() : null;
        }
    }
}

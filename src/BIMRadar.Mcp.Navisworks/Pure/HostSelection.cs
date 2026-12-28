namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// Tells when the user selected another clash in the host's own window. Asked on a timer: a new selection counts when
    /// it is the same twice, because the host still moves the view right after the click.
    /// </summary>
    public sealed class HostSelection
    {
        private bool _started;
        private string _known, _next;

        /// <summary>We selected this clash there ourselves, or nothing (null).</summary>
        public void Own(string id)
        {
            _started = true;
            _known = id;
            _next = null;
        }

        /// <returns>The clash to show, or null.</returns>
        public string See(string id)
        {
            if (!_started) { Own(id); return null; }
            if (id == _known) { _next = null; return null; }
            if (id != _next) { _next = id; return null; }
            Own(id);
            return id;
        }
    }
}

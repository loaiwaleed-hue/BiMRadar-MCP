namespace BIMRadar.Mcp.Navisworks.Pure
{
    /// <summary>
    /// Tells when the user selected another clash in the host's own window. Asked on a timer: a new selection counts when
    /// it is the same twice, because the host still moves the view right after the click.
    /// </summary>
    public sealed class HostSelection
    {
        private bool _started, _front;
        private string _known, _next;
        private int _again;

        /// <summary>We selected this clash there ourselves, or nothing (null).</summary>
        public void Own(string id)
        {
            _started = true;
            _known = id;
            _next = null;
            _again = 0;
        }

        /// <param name="front">The user works in the host's window. Going there makes the host show the same clash again in
        /// its own style, without a new selection.</param>
        /// <returns>The clash to show, or null.</returns>
        public string See(string id, bool front)
        {
            bool came = front && !_front;
            _front = front;
            if (!_started) { Own(id); return null; }
            if (id == _known)
            {
                _next = null;
                if (came && id != null) { _again = 2; return null; }
                return _again > 0 && --_again == 0 ? id : null;
            }
            if (id != _next) { _next = id; return null; }
            Own(id);
            return id;
        }
    }
}

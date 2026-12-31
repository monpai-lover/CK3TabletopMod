using System;

namespace CK3TabletopMod
{
    // A reservation belongs to one specific unmounted horse/rider pair. All
    // times are world seconds. Do not age the reservation while paused.
    internal struct CavalryReunion
    {
        double started, last, changed, beyond;
        float nearest;
        bool tracking, outOfRange;

        internal void Clear() { this = default(CavalryReunion); }

        internal bool Expired(double now, float squared, bool sameIsland, bool issued)
        {
            if (!issued || (sameIsland && squared <= 3.5f * 3.5f) ||
                !(squared >= 0) || float.IsInfinity(squared) || double.IsNaN(now) || double.IsInfinity(now))
            {
                Clear();
                return false;
            }
            if (!tracking || now < last)
            {
                tracking = true;
                started = changed = now;
                nearest = (float)Math.Sqrt(squared);
                outOfRange = false;
            }
            last = now;
            if (!sameIsland || squared > 40f * 40f)
            {
                if (!outOfRange) beyond = now;
                outOfRange = true;
                if (now - beyond >= 6) return true;
            }
            else
            {
                outOfRange = false;
                // Moving back and forth or jittering at a cliff is not progress.
                float threshold = nearest - .25f;
                if (threshold > 0 && squared <= threshold * threshold)
                {
                    nearest = (float)Math.Sqrt(squared);
                    changed = now;
                }
            }
            return now - changed >= 18 || now - started >= 60;
        }
    }
}

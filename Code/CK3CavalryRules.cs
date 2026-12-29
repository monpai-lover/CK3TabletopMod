using System;

namespace CK3TabletopMod
{
    // These calculations are shared by the WorldBox hooks and the headless rule tests.
    internal static class CK3CavalryRules
    {
        internal const int FrameWidth = 48, FrameHeight = 32, Columns = 8, Rows = 12;
        internal const int AutoLimit = 96, WorldLimit = 144;
        internal const float Reach = 3.5f, RunUp = 3f, Recovery = 5f;
        internal const float MountTime = 0.64f, StrikeTime = 0.40f, HurtTime = 0.36f, FallTime = 0.72f;

        // PNG rows, top to bottom. Dismount plays Mount in reverse.
        internal enum Clip
        {
            Idle, Walk, Gallop, MountedIdle, Ride, Canter, Charge,
            Strike, Recoil, Mount, Hurt, Fall
        }

        internal static int Frame(Clip clip, double seconds, bool reverse = false)
        {
            if (seconds < 0) seconds = 0;
            double frame;
            switch (clip)
            {
                case Clip.Idle:
                case Clip.MountedIdle: frame = seconds * 4; break;
                case Clip.Walk:
                case Clip.Ride: frame = seconds * 9; break;
                case Clip.Gallop:
                case Clip.Canter: frame = seconds * 14; break;
                case Clip.Charge: frame = seconds * 18; break;
                case Clip.Strike: frame = seconds * Columns / StrikeTime; break;
                case Clip.Mount: frame = seconds * Columns / MountTime; break;
                case Clip.Fall: frame = seconds * Columns / FallTime; break;
                default: frame = seconds * Columns / HurtTime; break;
            }
            int column = (int)(clip <= Clip.Charge ? frame % Columns : Math.Min(Columns - 1, frame));
            return (int)clip * Columns + (reverse ? Columns - 1 - column : column);
        }

        internal static int Allowance(int soldiers, bool steppe, bool armored)
        {
            if (soldiers < 4) return 0;
            int divisor = steppe ? (armored ? 4 : 5) : (armored ? 7 : 10);
            int limit = (steppe ? 5 : 3) + (armored ? 1 : 0);
            return Math.Min(limit, Math.Max(1, soldiers / divisor));
        }

        internal static bool Matches(long horse, long rider, long reservedHorse, long owner)
        {
            return horse > 0 && rider > 0 && horse != rider && reservedHorse == horse && owner == rider;
        }

        // Track actual, reasonably straight ground travel in tiles. Stops, sharp turns,
        // external forces and teleports cannot bank an impulse for a later attack.
        internal struct Run
        {
            internal float Distance, X, Y;
            internal double ReadyAt;
            private double lastStep;
            private float startX, startY;

            internal void Interrupt()
            {
                Distance = X = Y = 0;
            }

            internal void Travel(float dx, float dy, float dt, double now)
            {
                float squared = dx * dx + dy * dy;
                float maximum = 0.2f + dt * 24;
                if (!(dt > 0) || !(squared <= maximum * maximum) || now < ReadyAt)
                {
                    Interrupt();
                    return;
                }

                // Keep a small grace interval between AI movement and its melee check.
                if (now - lastStep > .38 + dt) Interrupt();
                if (squared < dt * dt * 4)
                {
                    if (now - lastStep > .38) Interrupt();
                    return;
                }

                float length = (float)Math.Sqrt(squared);
                float x = dx / length, y = dy / length;
                // Compare both the previous heading and the heading at the
                // start of the run. Repeated small turns must not arm a circle.
                if (X * x + Y * y < .68f || startX * x + startY * y < .68f) Interrupt();
                if (Distance == 0) { startX = x; startY = y; }
                X = x;
                Y = y;
                Distance = Math.Min(2 * RunUp, Distance + length);
                lastStep = now;
            }

            internal bool Ready(double now)
            {
                return now >= ReadyAt && Distance >= RunUp && now - lastStep <= .38;
            }

            // Only a target in the forward arc, in addition to the game's own
            // reach, faction, damage and hit checks, can receive the impulse.
            internal bool InLine(float dx, float dy, double now)
            {
                float squared = dx * dx + dy * dy;
                if (!Ready(now) || squared > Reach * Reach) return false;
                return squared < .01f || dx * X + dy * Y >= .55f * Math.Sqrt(squared);
            }

            internal void Spend(double now)
            {
                ReadyAt = now + Recovery;
                Interrupt();
            }
        }
    }
}

using System;

namespace CK3TabletopMod
{
    // These calculations are shared by the WorldBox hooks and the headless rule tests.
    internal static class CK3CavalryRules
    {
        internal const int FrameWidth = 48, FrameHeight = 32, Columns = 8, Rows = 15;
        internal const int AutoLimit = 96, WorldLimit = 144;
        internal const float Reach = 3.5f, MaxImpactReach = 3f, LowerAt = 1f, RunUp = 3f, Recovery = 5f;
        internal const float MountTime = .64f, StrikeTime = .40f, ImpactTime = .48f, HurtTime = .36f, FallTime = .72f;

        // PNG rows, top to bottom.
        internal enum Clip
        {
            Idle, Walk, Gallop, MountedIdle, Ride, Canter, Charge,
            Strike, Recoil, Mount, Hurt, Fall, Dismount, Impact, LowerLance
        }

        // Movement uses fraction of a stride, lowering uses fraction of the
        // run-up, and all other poses use elapsed simulation seconds.
        internal static int Frame(Clip clip, double progress)
        {
            if (!(progress >= 0) || double.IsInfinity(progress)) progress = 0;
            double frame;
            switch (clip)
            {
                case Clip.Idle:
                case Clip.MountedIdle: frame = progress * 4; break;
                case Clip.Walk:
                case Clip.Ride:
                case Clip.Gallop:
                case Clip.Canter:
                case Clip.Charge:
                case Clip.LowerLance: frame = progress * Columns; break;
                case Clip.Strike: frame = progress * Columns / StrikeTime; break;
                case Clip.Impact: frame = progress * Columns / ImpactTime; break;
                case Clip.Mount:
                case Clip.Dismount: frame = progress * Columns / MountTime; break;
                case Clip.Fall: frame = progress * Columns / FallTime; break;
                default: frame = progress * Columns / HurtTime; break;
            }
            int column = (int)(clip <= Clip.Charge ? frame % Columns : Math.Min(Columns - 1, frame));
            return (int)clip * Columns + column;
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

        private static float Step(float dx, float dy, float dt)
        {
            float squared = dx * dx + dy * dy;
            float maximum = .2f + dt * 24;
            if (!(dt > 0) || !(squared <= maximum * maximum) || squared < dt * dt * .0225f) return 0;
            return (float)Math.Sqrt(squared);
        }

        internal struct Stride
        {
            internal bool Right, Moving, Fast;
            internal float Phase;
            private float turn;

            internal void Advance(float dx, float dy, float dt, bool holdFacing)
            {
                float length = Step(dx, dy, dt);
                Moving = length > 0;
                if (!Moving)
                {
                    Fast = false;
                    turn = 0;
                    return;
                }
                // Preserve the foot phase across gait changes and use separate
                // enter/exit speeds to avoid flickering at terrain boundaries.
                Fast = length >= dt * (Fast ? 4.5f : 5.5f);
                Phase += length / (Fast ? 3.5f : 2.5f);
                Phase -= (int)Phase;
                // Minor sideways path corrections on a vertical route should
                // never reverse the horse or repeatedly swap the lance hand.
                if (holdFacing || (dx > 0) == Right || Math.Abs(dx) < length * .15f) turn = 0;
                else if ((turn += Math.Abs(dx)) >= .14f)
                {
                    Right = !Right;
                    turn = 0;
                }
            }

            internal void Aim(float dx)
            {
                if (Math.Abs(dx) >= .15f) Right = dx > 0;
                turn = 0;
            }
        }

        internal static float MovementScale(float preparation, double strikeAge, double impactAge)
        {
            // Let native movement and route completion continue through a hit.
            double recovery = Math.Min(strikeAge / StrikeTime, impactAge / ImpactTime);
            if (recovery < 1) return .45f + 1.1f * (float)Math.Max(0, recovery);
            return 1.55f + .4f * preparation;
        }

        // WorldBox 0.51.2 runs updateFall once per simulation tick on update_z
        // units, followed by ceil(time scale) fixed updateVelocity substeps.
        // Horizontal speed is direction * height. Account for that first drop
        // while leaving mass, global force scaling and collisions to WorldBox.
        internal static void Launch(bool updateZ, float elapsed, float fixedStep, float multiplier,
            out float direction, out float height)
        {
            float steps = Math.Max(1, (float)Math.Ceiling(multiplier));
            float drop = fixedStep > 0 && elapsed > 0 ? elapsed / (fixedStep * steps) : 1;
            const float lift = 1.05f;
            height = lift + (updateZ ? Math.Min(2, drop) : 0);
            // Aim for roughly 3.8 tiles on flat ground at standard gravity.
            direction = 10.5f / (height * Math.Max(2 * lift, height));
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
                float length = Step(dx, dy, dt);
                if (length == 0 || now < ReadyAt)
                {
                    Interrupt();
                    return;
                }
                if (now < lastStep || now - lastStep > dt + .12) Interrupt();
                float x = dx / length, y = dy / length;
                // Compare both the previous heading and the heading at the
                // start of the run. Repeated small turns must not arm a circle.
                if (X * x + Y * y < .68f || startX * x + startY * y < .68f) Interrupt();
                // A final short step towards a tile centre may be slower than
                // normal. It cannot add distance or keep extending the window.
                if (length < dt * 2)
                {
                    if (now - lastStep > .12) Interrupt();
                    return;
                }
                if (Distance == 0) { startX = x; startY = y; }
                X = x;
                Y = y;
                Distance = Math.Min(2 * RunUp, Distance + length);
                lastStep = now;
            }

            internal bool Ready(double now)
            {
                // Native melee checks can precede the next movement update.
                // A zero-distance movement update always interrupts immediately.
                return now >= ReadyAt && Distance >= RunUp && now >= lastStep && now - lastStep <= .21;
            }

            internal float Preparation
            {
                get { return Math.Max(0, Math.Min(1, (Distance - LowerAt) / (RunUp - LowerAt))); }
            }

            internal bool Forward(float dx, float dy)
            {
                float squared = dx * dx + dy * dy;
                return squared < .01f || dx * X + dy * Y >= .55f * Math.Sqrt(squared);
            }

            // Only a target in the forward arc, in addition to the game's own
            // reach, faction, damage and hit checks, can receive the impulse.
            internal bool InLine(float dx, float dy, double now)
            {
                return Ready(now) && dx * dx + dy * dy <= MaxImpactReach * MaxImpactReach && Forward(dx, dy);
            }

            internal void Spend(double now)
            {
                ReadyAt = now + Recovery;
                Interrupt();
            }
        }
    }
}

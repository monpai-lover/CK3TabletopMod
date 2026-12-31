using System;

namespace CK3TabletopMod
{
    // These calculations are shared by the WorldBox hooks and the headless rule tests.
    internal static class CK3CavalryRules
    {
        internal const int FrameWidth = 48, FrameHeight = 32, Columns = 8, Rows = 15;
        internal const int AutoLimit = 96, WorldLimit = 144;
        // One WorldBox year lasts 60 world seconds. Store absolute ticks on
        // the individual building so loading cannot shorten a production cycle.
        internal const long StudInterval = 20000;
        internal const int Stalls = 2, StudLimit = 64;
        internal const float StudReach = 35f;

        // A column rotates its quiet work among four groups. Health, enemy
        // contact, control, visible tiles and orders veto LOD before phasing.
        internal static bool Defer(long formation, long id, int frame, bool quiet)
        {
            return quiet && ((formation + id + frame) & 3L) != 0L;
        }

        internal static long NextFoal(long now)
        {
            return now <= long.MaxValue - StudInterval ? Math.Max(now, 0L) + StudInterval : long.MaxValue;
        }

        internal static bool MayFoal(long now, long due, int waiting, int herd, bool operational)
        {
            return operational && now >= due && due > 0 && now < long.MaxValue &&
                waiting >= 0 && waiting < Stalls && herd >= 0 && herd < AutoLimit;
        }

        internal static bool CanRequisition(long brand, long realm, bool sameIsland, float squared)
        {
            return realm > 0 && brand == realm && sameIsland &&
                squared >= 0 && squared <= StudReach * StudReach;
        }

        internal const float Reach = 3.5f, MaxImpactReach = 3f, LowerAt = 1f, RunUp = 3f, Recovery = 5f;
        internal const float MountTime = .64f, StrikeTime = .40f, ImpactTime = .48f, HurtTime = .36f, FallTime = .72f;
        internal const float DismountReach = 1.5f;
        internal const float ReserveReach = 15f;

        // The rider leaves the saddle after the first pose and lands on the
        // seventh. Ease the combined sprite onto the horse's resting spot.
        internal static float DismountProgress(double age)
        {
            double t = (age * Columns / MountTime - 1) / (Columns - 2);
            if (!(t > 0)) return 0;
            return t >= 1 ? 1 : (float)(t * t * (3 - 2 * t));
        }

        // The last dismount pose puts the rider behind the horse. Prefer a
        // forward step, then either flank. Exclude cells too close to separate
        // the pair or too far away when the rider is between tile centres.
        internal static float DismountScore(float dx, float dy, bool right)
        {
            float distance2 = dx * dx + dy * dy;
            if (!(distance2 >= .65f * .65f && distance2 <= DismountReach * DismountReach)) return -1;
            return 3 + (right ? dx : -dx) - Math.Abs(1 - distance2);
        }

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

        // CK3Liveries.png holds twelve blocks of mounted poses. Zero selects
        // the original teal sheet, also used by unaligned riders.
        internal const int LiveryColumns = 4, LiveryRows = 3, MountedClips = 10;
        internal const int LiveryCount = LiveryRows * LiveryColumns;
        internal const int PosesPerLivery = MountedClips * Columns;

        internal static int Livery(float r, float g, float b)
        {
            if (!(r >= 0 && r <= 1 && g >= 0 && g <= 1 && b >= 0 && b <= 1)) return 0;
            float high = Math.Max(r, Math.Max(g, b));
            float range = high - Math.Min(r, Math.Min(g, b));
            // Near-neutrals use ivory or sable. Saturated colours keep their
            // hue even for dark realms, so navy is distinguishable from black.
            if (high < .07f || range < .18f * high)
                return .299f * r + .587f * g + .114f * b >= .58f ? 11 : 12;
            float hue = (high == r ? (g - b) / range :
                high == g ? 2 + (b - r) / range : 4 + (r - g) / range) * 60;
            if (hue < 0) hue += 360;
            if (hue < 15 || hue >= 345) return 1;
            if (hue < 42) return 2;
            if (hue < 70) return 3;
            if (hue < 104) return 4;
            if (hue < 151) return 5;
            if (hue < 180) return 0;
            if (hue < 202) return 6;
            if (hue < 229) return 7;
            if (hue < 257) return 8;
            return hue < 303 ? 9 : 10;
        }

        internal static int LiveryPose(int frame)
        {
            int first = (int)Clip.MountedIdle * Columns;
            if (frame >= first && frame < (int)Clip.Hurt * Columns) return frame - first;
            if (frame >= (int)Clip.Dismount * Columns && frame < Rows * Columns)
                return frame - first - 2 * Columns;
            return -1;
        }

        internal enum Armament { Lance, Bow, OtherRanged }

        internal static Armament Weapon(bool ranged, string group, string subtype, string projectile)
        {
            if (!ranged) return Armament.Lance;
            if (group == "firearm" || group == "staff") return Armament.OtherRanged;
            return group == "bow" || subtype == "bow" || projectile == "arrow"
                ? Armament.Bow : Armament.OtherRanged;
        }

        // CK3RangedCavalry.png packs 13 six-strip bodies, six carried bow
        // strips, then draw/release pairs for the five shoulder positions.
        internal const int RangedClips = 6, RangedAcross = 4, RangedDown = 4;
        internal const int RangedPoses = RangedClips * Columns;
        internal const int RangedBodies = (LiveryCount + 1) * RangedPoses;
        internal const int RangedFrames = RangedBodies + RangedPoses + 5 * 2 * Columns;
        internal const float DrawTime = .4f, LooseTime = .32f;

        internal static int RangedPose(int frame)
        {
            if (frame < 0) return -1;
            int column = frame % Columns;
            switch ((Clip)(frame / Columns))
            {
                case Clip.MountedIdle: return column;
                case Clip.Ride: return Columns + column;
                case Clip.Canter: return 2 * Columns + column;
                case Clip.Recoil: return 3 * Columns + column;
                case Clip.Mount: return 4 * Columns + column;
                case Clip.Dismount: return 5 * Columns + column;
                default: return -1;
            }
        }

        // Top-left pixel coordinates match Frame.rider in bake_cavalry.py.
        internal static readonly byte[] ShoulderX =
        {
            23,23,23,23,23,23,23,23, 23,23,23,23,23,23,23,23, 26,26,26,26,26,26,26,26,
            22,21,19,21,21,23,23,23, 15,17,20,22,24,24,24,23, 23,25,25,23,19,16,16,14
        };
        internal static readonly byte[] ShoulderY =
        {
            10,10,10,9,9,10,10,10, 10,10,9,9,10,10,9,9, 10,11,11,12,11,11,10,10,
            10,9,8,9,9,10,10,10, 18,18,17,15,12,10,10,10, 10,10,10,12,15,17,20,18
        };

        internal static int BowOverlay(int pose, double drawAge, double looseAge)
        {
            if (pose < 0 || pose >= RangedPoses) return -1;
            bool released = looseAge >= 0 && looseAge < LooseTime;
            // Recoil and saddle changes have their own weapon poses. Holding
            // a full draw never releases an arrow without a native shot.
            if (pose >= 3 * Columns || (!released && !(drawAge >= 0))) return RangedBodies + pose;
            int y = ShoulderY[pose];
            int anchor = ShoulderX[pose] == 23 ? 10 - y : y - 8;
            double t = released ? looseAge / LooseTime : drawAge / DrawTime;
            int col = (int)Math.Min(Columns - 1, t * Columns);
            return RangedBodies + RangedPoses + (anchor * 2 + (released ? 1 : 0)) * Columns + col;
        }

        internal static int Allowance(int soldiers, bool steppe, bool armored, bool hasEdition = false)
        {
            if (soldiers < 4) return 0;
            int divisor = steppe ? (armored ? 4 : 5) : (armored ? 7 : 10);
            int limit = (steppe ? 5 : 3) + (armored ? 1 : 0);
            int ordinary = Math.Min(limit, Math.Max(1, soldiers / divisor));
            // A printed cavalry order gives the formation one additional
            // saddle after the local cap. World limits still govern spawns.
            return ordinary + (hasEdition && soldiers >= 8 ? 1 : 0);
        }

        internal static bool Matches(long horse, long rider, long reservedHorse, long owner)
        {
            return horse > 0 && rider > 0 && horse != rider && reservedHorse == horse && owner == rider;
        }

        // Prefer a free army horse over an occupied one even when the latter
        // is closer. Never consider a remote candidate or an invalid position.
        internal static bool PreferReserve(float squared, bool free, float bestSquared, bool bestFree)
        {
            if (!(squared >= 0 && squared <= ReserveReach * ReserveReach)) return false;
            return free == bestFree ? squared < bestSquared : free;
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

        // Actor.updateVelocity multiplies horizontal velocity by the initial
        // lift. Keep a fresh launch only against a weaker, non-opposing push.
        internal static bool WeakerPush(float x, float y, float lift, float nextX, float nextY, float nextLift)
        {
            return nextLift > 0 && nextLift < lift && x * nextX + y * nextY >= 0 &&
                (nextX * nextX + nextY * nextY) * nextLift * nextLift < (x * x + y * y) * lift * lift;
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

            internal bool InLineAtImpact(float dx, float dy, double now, double sampledAt, float elapsed)
            {
                // WorldBox advances the clock before testing melee, then moves
                // actors. At high speed that one tick can exceed the .21 s grace.
                // Only a full stride in the immediately preceding sample qualifies.
                if (now != sampledAt && !(now > sampledAt && elapsed > 0 &&
                    Math.Abs(now - sampledAt - elapsed) <= 1e-5)) return false;
                return InLine(dx, dy, lastStep == sampledAt ? sampledAt : now);
            }

            internal void Spend(double now)
            {
                ReadyAt = now + Recovery;
                Interrupt();
            }
        }
    }
}

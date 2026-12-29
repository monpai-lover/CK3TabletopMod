using System;
using Rules = CK3TabletopMod.CK3CavalryRules;
using Clip = CK3TabletopMod.CK3CavalryRules.Clip;

namespace CK3TabletopMod
{
    // A read-only sequence. Advancing, stepping and rewinding select from the
    // same samples. No actors or projectiles are spawned and no RNG is consumed.
    internal sealed class CK3RidingExercise
    {
        internal enum Group { Charge, Horse, Lance, Bow }

        internal struct Pose
        {
            internal Clip Body;
            internal int Column;
            internal double Draw, Loose;
            // In tiles for the full approach, collision and recovery.
            internal float Travel, Height, Flight;
            internal int Soldier, Dust;
            internal string Action;
        }

        internal sealed class Drill
        {
            internal readonly string Name;
            internal readonly int Milliseconds;
            internal readonly Pose[] Samples;

            internal Drill(string name, int milliseconds, Pose[] samples)
            {
                Name = name;
                Milliseconds = milliseconds;
                Samples = samples;
            }
        }

        // Reference times per frame in bake_cavalry.py. Live locomotion uses
        // the distance travelled, not these inspection speeds.
        private static readonly int[] Times =
            { 250, 110, 70, 250, 110, 70, 60, 50, 45, 80, 45, 90, 80, 60, 45 };

        private static Drill Strip(string name, Clip body)
        {
            Pose[] poses = new Pose[Rules.Columns];
            for (int i = 0; i < poses.Length; i++)
                poses[i] = new Pose { Body = body, Column = i, Draw = -1, Loose = -1, Action = name };
            return new Drill(name, Times[(int)body], poses);
        }

        private static Drill Shoot(string name, Clip body)
        {
            // Keep all eight arm positions in both phases visible. Continue
            // the leg cycle through a short held draw and the loose.
            Pose[] poses = new Pose[32];
            for (int i = 0; i < poses.Length; i++)
            {
                int arm = i - (LooseFrame - 12);
                bool draw = arm >= 0 && arm < 12;
                bool release = arm >= 12 && arm < 20;
                poses[i] = new Pose
                {
                    Body = body,
                    Column = i * 50 / Times[(int)body] % Rules.Columns,
                    Draw = draw ? (arm + .5) * Rules.DrawTime / Rules.Columns : -1,
                    Loose = release ? (arm - 12 + .5) * Rules.LooseTime / Rules.Columns : -1,
                    Action = release ? "松弦" : draw ? (arm < 8 ? "引弓" : "瞄准") : "持弓"
                };
            }
            return new Drill(name, 50, poses);
        }

        internal const int ImpactFrame = 85, LooseFrame = 16;
        private const int WalkFrame = 37, AccelerateFrame = 57, DismountFrame = 129;

        private static Drill Charge()
        {
            // Sample at 25 fps from the same 50 Hz, level-ground reference
            // used for tests. WorldBox owns the real flight and collisions.
            const float dt = .02f, gravity = 9.8f;
            const int mount = 15, hit = ImpactFrame * 2;
            var run = new Rules.Run();
            var stride = new Rules.Stride { Right = true };
            float travel = 0, flight = 0, altitude = 0;
            float direction, lift;
            Rules.Launch(true, dt, dt, 1f, out direction, out lift);
            float speed = lift;
            bool airborne = false;
            int landed = -1;
            var poses = new Pose[159];
            for (int tick = 0; tick < poses.Length * 2; tick++)
            {
                double time = tick * .02;
                int age = tick - hit;
                var p = new Pose { Draw = -1, Loose = -1, Soldier = 2 };
                double progress;
                if (tick < mount + 32)
                {
                    p.Body = Clip.Mount;
                    p.Action = "上马";
                    progress = Math.Max(0, tick - mount) * .02;
                }
                else if (tick < WalkFrame * 2)
                {
                    p.Body = Clip.MountedIdle;
                    p.Action = "整队";
                    progress = (tick - mount - 32) * .02;
                }
                else if (tick < hit)
                {
                    float velocity = tick < AccelerateFrame * 2 ? 1.68f : 3f * Rules.MovementScale(run.Preparation, 100, 100);
                    float dx = velocity * dt;
                    travel += dx;
                    stride.Advance(dx, 0, dt, false);
                    run.Travel(dx, 0, dt, time);
                    bool ready = run.Ready(time), lower = !ready && run.Distance >= Rules.LowerAt;
                    p.Body = ready ? Clip.Charge : lower ? Clip.LowerLance : stride.Fast ? Clip.Canter : Clip.Ride;
                    progress = lower ? run.Preparation : stride.Phase;
                    p.Action = ready ? "冲锋" : lower ? "伏枪" : "助跑";
                    if (stride.Fast) p.Dust = 44 + tick / 2 % 8;
                }
                else
                {
                    if (age == 0 && run.InLine(1.68f, 0, time))
                    {
                        airborne = true;
                        run.Spend(time);
                    }
                    else if (airborne)
                    {
                        if (altitude > 0) altitude = Math.Max(0, altitude - gravity * dt);
                        altitude += speed * gravity * dt;
                        speed -= gravity * dt * .3f;
                        flight += direction * lift * dt;
                        if (altitude <= 0)
                        {
                            altitude = 0;
                            airborne = false;
                            landed = tick;
                        }
                    }
                    p.Soldier = 3 + Math.Min(40, age / 2);
                    if (landed >= 0 && tick - landed < 16) p.Dust = 52 + (tick - landed) / 2;
                    bool dismount = tick >= DismountFrame * 2, impact = age * .02 < Rules.ImpactTime;
                    p.Body = dismount ? Clip.Dismount : impact ? Clip.Impact : Clip.MountedIdle;
                    progress = dismount ? (tick - DismountFrame * 2) * .02 :
                        impact ? age * .02 : age * .02 - Rules.ImpactTime;
                    p.Action = dismount ? "下马" : age < 4 ? "命中" : airborne ? "腾空" :
                        p.Dust > 0 ? "落地" : "回气";
                }
                if (tick % 2 != 0) continue;
                p.Column = Rules.Frame(p.Body, progress) % Rules.Columns;
                p.Travel = travel;
                p.Height = altitude;
                p.Flight = flight;
                poses[tick / 2] = p;
            }
            return new Drill("冲阵", 40, poses);
        }

        private static readonly Drill[][] Pages =
        {
            new[] { Charge() },
            new[] { Strip("驻足", Clip.Idle), Strip("慢步", Clip.Walk), Strip("飞奔", Clip.Gallop),
                    Strip("受创", Clip.Hurt), Strip("倒地", Clip.Fall) },
            new[] { Strip("上马", Clip.Mount), Strip("驻马", Clip.MountedIdle), Strip("慢行", Clip.Ride),
                    Strip("疾驰", Clip.Canter), Strip("伏枪", Clip.LowerLance), Strip("冲锋", Clip.Charge),
                    Strip("冲击", Clip.Impact), Strip("突刺", Clip.Strike), Strip("受击", Clip.Recoil),
                    Strip("下马", Clip.Dismount) },
            new[] { Shoot("奔射", Clip.Canter), Shoot("行射", Clip.Ride), Shoot("驻射", Clip.MountedIdle),
                    Strip("上马", Clip.Mount), Strip("驻马", Clip.MountedIdle), Strip("慢行", Clip.Ride),
                    Strip("疾驰", Clip.Canter), Strip("受击", Clip.Recoil), Strip("下马", Clip.Dismount) }
        };

        internal Group Tab { get; private set; }
        internal int Index { get; private set; }
        internal int Count { get { return Pages[(int)Tab].Length; } }
        internal Drill Current { get { return Pages[(int)Tab][Index]; } }
        internal int Frame { get; private set; }
        internal Pose Now { get { return Current.Samples[Frame]; } }
        internal float Target { get { return Pages[(int)Group.Charge][0].Samples[ImpactFrame].Travel + 1.68f; } }
        // Pixel coordinates in the 244 x 96 yard. Both the Unity controls
        // and the standalone sprite viewer use the same projection.
        internal const float Ground = 84;
        internal struct Placement
        {
            internal float Scale, RiderX, SoldierX, SoldierY, Shadow;
            internal float ArrowX, ArrowY;
        }

        internal Placement Place(Pose pose)
        {
            const float tile = 14;
            bool demo = Tab == Group.Charge;
            bool shooting = Tab == Group.Bow && Current.Samples.Length > Rules.Columns;
            var place = new Placement
            {
                Scale = demo ? 1 : 2.75f,
                RiderX = demo ? 34 + pose.Travel * tile : shooting ? 89 : 122,
                SoldierX = 34 + (Target + pose.Flight) * tile,
                SoldierY = Ground - 28 - tile * pose.Height,
                Shadow = Math.Max(2, 6 - pose.Height * 1.7f)
            };
            if (shooting && pose.Loose >= 0)
            {
                // Anchor the projectile at release, independent of subsequent hoof beats.
                Pose origin = Current.Samples[LooseFrame];
                int index = Rules.RangedPose((int)origin.Body * Rules.Columns + origin.Column);
                place.ArrowX = place.RiderX + (Rules.ShoulderX[index] - 20) * place.Scale + (float)pose.Loose * 285;
                place.ArrowY = Ground - (32 - Rules.ShoulderY[index]) * place.Scale;
            }
            return place;
        }

        internal int Divisor { get; private set; } = 1;
        internal bool Playing { get; private set; } = true;
        private double accrued;

        // The annual court refresh replaces the Unity objects. Keep the chosen
        // uniform, orientation and playhead only until the player leaves the yard.
        private int home;
        internal int Dye { get; private set; }
        internal bool Local { get { return Dye == home; } }
        internal bool Left { get; private set; }

        internal void UpdateHome(int color)
        {
            bool local = Local;
            home = color >= 0 && color <= Rules.LiveryCount ? color : 0;
            if (local) Dye = home;
        }

        internal void Turn() { Left = !Left; }
        internal void Uniform(int direction)
        {
            const int count = Rules.LiveryCount + 1;
            Dye = direction == 0 ? home : (Dye + count + Math.Sign(direction)) % count;
        }

        internal void Select(Group tab)
        {
            Tab = tab;
            Index = 0;
            Restart();
        }

        internal void Next(int direction)
        {
            if (direction == 0) return;
            if (Tab == Group.Charge)
            {
                // Find the first sample of a different action, including on wrap.
                string action = Now.Action;
                do Step(direction); while (Now.Action == action);
                if (direction < 0)
                    while (Frame > 0 && Current.Samples[Frame - 1].Action == Now.Action) Frame--;
                return;
            }
            Index = (Index + Count + Math.Sign(direction)) % Count;
            Restart();
        }

        internal void Restart()
        {
            accrued = Frame = 0;
            Playing = true;
        }

        internal void Toggle() { Playing = !Playing; }
        internal void Slow() { Divisor = Divisor == 4 ? 1 : Divisor * 2; }

        internal void Step(int direction)
        {
            Playing = false;
            accrued = 0;
            int length = Current.Samples.Length;
            Frame = (Frame + length + Math.Sign(direction)) % length;
        }

        internal bool Advance(double elapsed)
        {
            if (!Playing || !(elapsed > 0) || double.IsInfinity(elapsed)) return false;
            accrued += Math.Min(elapsed, .25) * 1000 / Divisor;
            int frames = (int)(accrued / Current.Milliseconds);
            if (frames == 0) return false;
            accrued -= frames * Current.Milliseconds;
            Frame = (Frame + frames) % Current.Samples.Length;
            return true;
        }
    }
}

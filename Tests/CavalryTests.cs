#if CK3_RULE_TESTS
using Rules = CK3TabletopMod.CK3CavalryRules;
using Clip = CK3TabletopMod.CK3CavalryRules.Clip;

namespace CK3TabletopMod
{
    internal static class CavalryTests
    {
        // Flat ground estimate following Actor.updateParallelChecks order.
        // Gravity 9.8, unit force multiplier 1, mass 1, no obstacles.
        private static void CheckArc(float speed, bool halfFrameRate, bool updateZ)
        {
            const float dt = .02f, gravity = 9.8f;
            float elapsed = dt * speed * (halfFrameRate ? 2 : 1);
            float direction, height;
            Rules.Launch(updateZ, elapsed, dt, speed, out direction, out height);
            float distance = 0, z = 0, peak = 0, vz = height;
            bool landed = false;
            for (int tick = 0; tick < 120 && !landed; tick++)
            {
                if (updateZ && z > 0) z = System.Math.Max(0, z - gravity * elapsed);
                for (int i = 0; i < speed; i++)
                {
                    z += vz * dt * gravity;
                    vz -= dt * gravity * .3f;
                    distance += direction * height * dt;
                    peak = System.Math.Max(peak, z);
                    if (z <= 0) { landed = true; break; }
                }
            }
            string mode = " speed=" + speed + " halfFrameRate=" + halfFrameRate + " updateZ=" + updateZ;
            Check.True(landed && distance > 3.4f && distance < 4.3f, "Landing distance" + mode);
            Check.True(peak > 1.8f && peak < 4, "Visible arc" + mode);
        }

        private static void CheckLiveries()
        {
            Check.Equal(1, Rules.Livery(1, 0, 0), "Scarlet");
            Check.Equal(1, Rules.Livery(1, 0, .12f), "Hue wraps at red");
            Check.Equal(2, Rules.Livery(.9f, .45f, .05f), "Orange");
            Check.Equal(3, Rules.Livery(1, 1, .2f), "Gold");
            Check.Equal(4, Rules.Livery(.5f, 1, 0), "Leaf");
            Check.Equal(5, Rules.Livery(0, .6f, .2f), "Emerald");
            Check.Equal(0, Rules.Livery(.1f, .65f, .53f), "The original sheet covers teal");
            Check.Equal(6, Rules.Livery(.05f, .78f, .9f), "Cyan");
            Check.Equal(7, Rules.Livery(.04f, .12f, .25f), "Dark azure");
            Check.Equal(8, Rules.Livery(0, 0, 1), "Indigo");
            Check.Equal(9, Rules.Livery(.5f, 0, 1), "Violet");
            Check.Equal(10, Rules.Livery(.9f, .1f, .5f), "Rose");
            Check.Equal(11, Rules.Livery(1, .95f, .86f), "Ivory");
            Check.Equal(12, Rules.Livery(.05f, .05f, .06f), "Sable");
            Check.Equal(12, Rules.Livery(0, 0, 0), "Black is not undefined");
            Check.Equal(0, Rules.Livery(float.NaN, 0, 0), "Unknown tint falls back safely");
            int poses = 0;
            for (int i = 0; i < Rules.Rows * Rules.Columns; i++)
            {
                var clip = (Clip)(i / Rules.Columns);
                bool ridden = clip >= Clip.MountedIdle && clip != Clip.Hurt && clip != Clip.Fall;
                Check.Equal(ridden ? poses++ : -1, Rules.LiveryPose(i), "Cloth selection at frame " + i);
            }
            Check.Equal(Rules.PosesPerLivery, poses, "Mounted blocks contain no loose horse poses");
            Check.Equal(12, Rules.LiveryCount, "Every selectable tint has a sheet block");
        }

        private static void CheckArchers()
        {
            Check.Equal(Rules.Armament.Lance, Rules.Weapon(false, "bow", null, "arrow"), "Require a ranged attack");
            Check.Equal(Rules.Armament.Bow, Rules.Weapon(true, "bow", "bow", "arrow"), "Native bow");
            Check.Equal(Rules.Armament.Bow, Rules.Weapon(true, null, "bow", "fire_arrow"), "Bow subtype");
            Check.Equal(Rules.Armament.Bow, Rules.Weapon(true, null, null, "arrow"), "Default arrow");
            Check.Equal(Rules.Armament.OtherRanged, Rules.Weapon(true, "staff", null, "arrow"), "Staff retains native art");
            Check.Equal(Rules.Armament.OtherRanged, Rules.Weapon(true, "firearm", null, "bullet"), "Keep native firearm");
            Check.Equal(Rules.Armament.OtherRanged, Rules.Weapon(true, null, null, null), "Unknown ranged asset");
            Check.Equal(-1, Rules.RangedPose(-1), "Invalid pose");
            Check.Equal(-1, Rules.BowOverlay(-1, 0, 0), "Missing overlay");
            Check.Equal(-1, Rules.BowOverlay(Rules.RangedPoses, 0, 0), "End of archer pose table");
            Check.Equal(752, Rules.RangedFrames, "Body and equipment frame count");
            var covered = new bool[Rules.RangedFrames];
            int poses = 0;
            for (int i = 0; i < Rules.Rows * Rules.Columns; i++)
            {
                Clip clip = (Clip)(i / Rules.Columns);
                bool supported = clip == Clip.MountedIdle || clip == Clip.Ride || clip == Clip.Canter ||
                    clip == Clip.Recoil || clip == Clip.Mount || clip == Clip.Dismount;
                int pose = Rules.RangedPose(i);
                Check.Equal(supported ? poses++ : -1, pose, "Ranged pose at frame " + i);
                if (pose < 0) continue;
                for (int dye = 0; dye <= Rules.LiveryCount; dye++) covered[dye * Rules.RangedPoses + pose] = true;
                int carry = Rules.BowOverlay(pose, -1, -1);
                covered[carry] = true;
                Check.Equal(Rules.RangedBodies + pose, carry, "Matching gear on the rider");
                if (pose >= 3 * Rules.Columns)
                {
                    Check.Equal(carry, Rules.BowOverlay(pose, .2, .1), "Mount, dismount and recoil take precedence");
                    continue;
                }
                int x = Rules.ShoulderX[pose], y = Rules.ShoulderY[pose];
                int anchor = x == 23 && y == 10 ? 0 : x == 23 && y == 9 ? 1 : x == 26 ? y - 8 : -1;
                Check.True(anchor >= 0 && anchor < 5, "Shoulder anchor");
                int start = Rules.RangedBodies + Rules.RangedPoses + 2 * anchor * Rules.Columns;
                bool aligned = true;
                for (int col = 0; col < Rules.Columns; col++)
                {
                    double phase = (col + .5) / Rules.Columns;
                    int draw = Rules.BowOverlay(pose, phase * Rules.DrawTime, -1);
                    int loose = Rules.BowOverlay(pose, 4, phase * Rules.LooseTime);
                    covered[draw] = covered[loose] = true;
                    aligned &= draw == start + col && loose == start + Rules.Columns + col;
                }
                Check.True(aligned, "Draw and loose both track this hoof position");
                Check.Equal(start + Rules.Columns - 1, Rules.BowOverlay(pose, 12, -1), "Hold until a real shot");
                Check.Equal(carry, Rules.BowOverlay(pose, -1, Rules.LooseTime), "Return to carry after release");
            }
            Check.Equal(Rules.RangedPoses, poses, "All ranged poses remapped");
            Check.True(System.Array.TrueForAll(covered, frame => frame), "Every packed archer sprite is reachable");
        }

        private static void CheckPrintedOrders()
        {
            Check.Equal(0, Rules.Allowance(3, true, true, true), "Printed orders never create undersized formations");
            Check.Equal(1, Rules.Allowance(7, false, false, true), "A seven-person army gets no extra horse");
            Check.Equal(2, Rules.Allowance(8, false, false, true), "The eighth soldier unlocks the printed order");
            Check.Equal(7, Rules.Allowance(int.MaxValue, true, true, true), "Order applies after the local elite limit");
            Check.Equal(96, Rules.AutoLimit, "Printed orders leave the global issue cap unchanged");
            for (int traits = 0; traits < 4; traits++)
            {
                bool steppe = (traits & 1) != 0, armored = (traits & 2) != 0;
                foreach (int size in new[] { -1, 0, 4, 7, 8, 9, 20, 100, int.MaxValue })
                {
                    int normal = Rules.Allowance(size, steppe, armored, false);
                    int printed = Rules.Allowance(size, steppe, armored, true);
                    Check.Equal(size < 8 ? 0 : 1, printed - normal, "Printed order bonus at army size " + size);
                }
            }
        }

        private static void CheckDismount()
        {
            Check.True(Rules.DismountScore(1, 0, true) > Rules.DismountScore(0, 1, true), "Right-facing horse takes a forward step");
            Check.True(Rules.DismountScore(-1, 0, false) > Rules.DismountScore(1, 0, false), "Mirror the landing when facing left");
            Check.True(Rules.DismountScore(0, -1, false) > Rules.DismountScore(1, 0, false), "Prefer the open flank over moving backwards");
            Check.True(Rules.DismountScore(-1.5f, 0, true) >= 0, "A backwards landing at the reach limit is possible");
            Check.True(Rules.DismountScore(.4f, 0, true) < 0, "Do not land directly on the rider");
            Check.True(Rules.DismountScore(1.5f, .1f, true) < 0, "An actor in mid-step cannot teleport two tiles");
            Check.True(Rules.DismountScore(float.NaN, 0, true) < 0, "Reject a missing location");
            Check.Equal(0f, Rules.DismountProgress(-1), "No sidestep before the order");
            Check.Equal(0f, Rules.DismountProgress(Rules.MountTime / 8), "Keep first dismount pose anchored");
            Check.Equal(.5f, Rules.DismountProgress(Rules.MountTime / 2), "Midpoint of dismount");
            Check.Equal(1f, Rules.DismountProgress(Rules.MountTime), "Native horse appears at the landing point");
            float previous = 0;
            for (int i = 0; i <= 32; i++)
            {
                float step = Rules.DismountProgress(Rules.MountTime * (double)i / 32);
                Check.True(step >= previous && step <= 1 && step - previous < .07f, "Continuous dismount step " + i);
                previous = step;
            }
        }

        private static void CheckImpactTiming()
        {
            Check.True(Rules.WeakerPush(2.4f, 0, 2.05f, .75f, 0, .75f), "A lighter push can mask a fresh launch");
            Check.True(Rules.WeakerPush(0, -2.4f, 2.05f, .4f, -.6f, .75f), "Oblique push while heading south");
            Check.True(!Rules.WeakerPush(2.4f, 0, 2.05f, -.75f, 0, .75f), "Preserve an opposing force");
            Check.True(!Rules.WeakerPush(2.4f, 0, 2.05f, .75f, 0, 2.1f), "Preserve stronger lift");
            Check.True(!Rules.WeakerPush(2.4f, 0, 2.05f, 3, 0, 2), "Preserve stronger horizontal motion");
            Check.True(!Rules.WeakerPush(2.4f, 0, 2.05f, 0, 0, 0), "Do not resurrect a cancelled force");
            var run = new Rules.Run();
            run.Travel(1.5f, 0, .3f, 100);
            Check.True(!run.InLineAtImpact(1, 0, 100.3, 100, .3f), "Fast ticks still require three tiles");
            run.Travel(1.5f, 0, .3f, 100.3);
            Check.True(run.InLineAtImpact(1, 0, 100.3, 100.3, .3f), "Attack in the movement tick");
            Check.True(run.InLineAtImpact(1, 0, 100.6, 100.3, .3f), "Fast AI attack before the next movement");
            Check.True(run.InLineAtImpact(1, 0, 101.1, 100.3, .8f), "Switch to a longer simulation step");
            Check.True(!run.Ready(100.6), "The AI timing exception does not extend the normal charge window");
            Check.True(!run.InLineAtImpact(1, 0, 100.9, 100.3, .3f), "No charge across a skipped fast tick");
            Check.True(!run.InLineAtImpact(1, 0, 100.34, 100.3, .02f), "No charge across a skipped normal tick");
            Check.True(!run.InLineAtImpact(1, 0, 100.2, 100.3, .1f), "Reject backwards time");
            Check.True(!run.InLineAtImpact(-1, 0, 100.6, 100.3, .3f), "No backwards contact at high speed");
            Check.True(!run.InLineAtImpact(4, 0, 100.6, 100.3, .3f), "Fast ticks do not extend weapon reach");
            var turned = run;
            turned.Travel(0, 1.5f, .3f, 100.6);
            Check.True(!turned.InLineAtImpact(0, 1, 100.9, 100.6, .3f), "A fast corner resets the approach");
            run.Travel(0, 0, .3f, 100.6);
            Check.True(!run.InLineAtImpact(1, 0, 100.9, 100.6, .3f), "A stationary tick always interrupts");
        }

        internal static void Run()
        {
            CheckLiveries();
            CheckArchers();
            CheckPrintedOrders();
            CheckDismount();
            CheckImpactTiming();
            Check.Equal(0, Rules.Allowance(3, true, true), "A tiny formation does not create mounts");
            Check.Equal(1, Rules.Allowance(4, false, false), "First ordinary squad");
            Check.Equal(2, Rules.Allowance(20, false, false), "One ordinary mount per ten");
            Check.Equal(4, Rules.Allowance(20, true, false), "Steppe riders");
            Check.Equal(5, Rules.Allowance(20, true, true), "A steppe army with the armored tradition");
            Check.Equal(3, Rules.Allowance(int.MaxValue, false, false), "Ordinary formation limit");
            Check.Equal(4, Rules.Allowance(int.MaxValue, false, true), "Armored formation limit");
            Check.Equal(6, Rules.Allowance(int.MaxValue, true, true), "Elite formation limit");
            Check.True(Rules.AutoLimit < Rules.WorldLimit, "Automatic musters leave room for player orders");

            Check.True(Rules.Matches(long.MaxValue, 42, long.MaxValue, 42), "Reciprocal 64-bit actor IDs survive saves");
            Check.True(!Rules.Matches(710, 7, 711, 7), "Two horses cannot restore the same owner");
            Check.True(!Rules.Matches(710, 8, 710, 7), "A cloned rider cannot take another rider's horse");
            Check.True(!Rules.Matches(710, 710, 710, 710), "An actor cannot mount itself");
            Check.True(!Rules.Matches(0, 7, 0, 7), "Missing save data does not create a mount");
            Check.True(Rules.PreferReserve(225, true, 1, false), "A free horse at fifteen tiles beats an occupied one");
            Check.True(!Rules.PreferReserve(1, false, 225, true), "Keep the free horse regardless of scan order");
            Check.True(Rules.PreferReserve(4, false, 9, false), "Choose the closer retired rider");
            Check.True(!Rules.PreferReserve(226, true, 1, false), "No remote handover");
            Check.True(!Rules.PreferReserve(float.NaN, true, float.PositiveInfinity, false), "Ignore invalid reserve position");

            Rules.Run run = new Rules.Run();
            run.Travel(1, 0, .2f, .2);
            run.Travel(1, 0, .2f, .4);
            Check.True(!run.Ready(.4), "Short rushes have no impulse");
            run.Travel(1, 0, .2f, .6);
            Check.True(run.InLine(2, .15f, .6), "Three real tiles of run-up arm the charge");
            Check.True(!run.InLine(-1, 0, .6), "No backwards hits");
            Check.True(!run.InLine(.1f, 1, .6), "No side hits");
            Check.True(!run.InLine(4, 0, .6), "Long-reach weapons do not launch distant targets");
            Check.True(run.InLine(0, 0, .6), "Overlapping targets use the last travel direction");
            Check.True(run.Ready(.8), "A brief AI stop allows the next attack check");
            Check.True(!run.Ready(1.1), "Stopping cannot store a charge");
            run.Travel(1, 0, .2f, 1.4);
            Check.Equal(1f, run.Distance, "Restart from a stop");
            run.Travel(0, 1, .2f, 1.6);
            Check.Equal(1f, run.Distance, "Sharp turns reset the run");
            run.Travel(0, -1, .2f, 1.8);
            Check.Equal(1f, run.Distance, "Direction reversals cannot bank distance");
            run.Travel(0, -10, .1f, 1.9);
            Check.Equal(0f, run.Distance, "Teleporting cannot charge");
            run.Travel(0, -.15f, .2f, 2.1);
            Check.Equal(0f, run.Distance, "Idle movement is too slow");
            run.Travel(0, -3, .2f, 2.3);
            Check.True(run.InLine(0, -1, 2.3), "North and south movement is independent of sprite facing");
            run.Spend(2.3);
            Check.True(!run.Ready(2.3), "One impact per charge");
            run.Travel(3, 0, .2f, 4.0);
            Check.Equal(0f, run.Distance, "No run-up while recovering");
            run.Interrupt();
            Check.True(run.ReadyAt > 7, "Dismounting preserves the cooldown");
            run.Travel(2, 2.5f, .2f, 7.6);
            Check.True(run.InLine(1, 1, 7.6), "A fresh diagonal charge works after recovery");
            run.Interrupt();
            Check.True(!run.Ready(7.6), "External force cancels momentum");
            run.Travel(1, 0, .15f, 8);
            run.Travel(.8f, .6f, .15f, 8.15);
            run.Travel(.28f, .96f, .15f, 8.30);
            Check.True(!run.Ready(8.30), "Gentle steps around a tight curve do not form a straight charge");
            run.Travel(float.NaN, 0, .15f, 8.45);
            Check.Equal(0f, run.Distance, "An invalid position cannot transfer momentum");
            run.Travel(1, 0, 0, 8.45);
            Check.Equal(0f, run.Distance, "Zero-duration updates do not add momentum");

            run = new Rules.Run();
            run.Travel(1, 0, .2f, .2);
            Check.Equal(0f, run.Preparation, "Lowering starts at one tile");
            run.Travel(1, 0, .2f, .4);
            Check.Equal(.5f, run.Preparation, "Halfway through lowering at two tiles");
            run.Travel(1, 0, .2f, .6);
            Check.Equal(1f, run.Preparation, "Lance is level after three tiles");
            run.Travel(0, 0, .02f, .62);
            Check.True(!run.Ready(.62), "One stationary simulation step cancels the charge");
            run.Travel(3, 0, .2f, .82);
            run.Travel(.02f, 0, .02f, .84);
            Check.True(run.Ready(.84), "The last short step to a tile centre preserves an armed charge");
            Check.Equal(3f, run.Distance, "Short steps cannot build momentum");
            for (int i = 1; i <= 8; i++) run.Travel(.02f, 0, .02f, .84 + i * .02);
            Check.True(!run.Ready(1), "Sustained slowdown drains momentum");
            run.Travel(3, 0, .2f, 1.2);
            run.Travel(-.02f, 0, .02f, 1.22);
            Check.True(!run.Ready(1.22), "A slow reversal still cancels a charge");
            run.Travel(3, 0, .2f, 1.42);
            run.Travel(40, 0, 0, 1.42);
            Check.True(!run.Ready(1.42), "Same-tick teleport discards an already armed charge");
            run.Travel(3, 0, .2f, 1.62);
            run.Interrupt();
            run.Travel(.25f, 0, .05f, 1.67);
            Check.Equal(.25f, run.Distance, "Re-equipping melee after an interruption requires a new approach");
            var formation = new Rules.Run[Rules.AutoLimit];
            for (int step = 1; step <= 32; step++)
                for (int i = 0; i < formation.Length; i++)
                    formation[i].Travel((i % 2 == 0 ? 1 : -1) * .096f, 0, .02f, step * .02);
            int hits = 0, recovering = 0, stillReady = 0;
            for (int i = 0; i < formation.Length; i++)
            {
                if (formation[i].InLine(1, 0, .64))
                {
                    formation[i].Spend(.64);
                    hits++;
                }
                var restored = new Rules.Run { ReadyAt = formation[i].ReadyAt };
                if (restored.ReadyAt > 1 && !restored.Ready(1)) recovering++;
                if (formation[i].InLine(-1, 0, .64)) stillReady++;
            }
            Check.Equal(formation.Length / 2, hits, "Only the front-facing half of the formation lands a hit");
            Check.Equal(hits, recovering, "Only the horses that hit restore a cooldown");
            Check.Equal(formation.Length - hits, stillReady, "One rider cannot consume another rider's run-up");
            Check.True(Rules.MovementScale(1, 1, 1) > Rules.MovementScale(0, 1, 1), "Run-up accelerates");
            Check.True(Rules.MovementScale(1, 1, 0) < 1, "An impact briefly slows the attacker");
            Check.True(Rules.MovementScale(0, .15, 1) < Rules.MovementScale(0, .35, 1), "Attack recovery is gradual");
            foreach (float speed in new[] { .5f, 1, 2, 3, 5 })
            {
                CheckArc(speed, false, true);
                CheckArc(speed, true, true);
            }
            CheckArc(1, false, false);

            var stride = new Rules.Stride { Right = true };
            stride.Advance(.5f, 0, .2f, false);
            var smallerSteps = new Rules.Stride();
            for (int i = 0; i < 4; i++) smallerSteps.Advance(.125f, 0, .04f, false);
            Check.Equal(stride.Phase, smallerSteps.Phase, "Equal walking distances give equal foot placement");
            float phase = stride.Phase;
            stride.Advance(0, 0, .02f, false);
            Check.True(!stride.Moving && stride.Phase == phase, "Stopping freezes stride phase");
            stride.Advance(4, 0, .02f, false);
            Check.True(!stride.Moving && stride.Phase == phase, "Teleporting cannot spin the gait animation");
            stride.Advance(-.01f, .65f, .1f, false);
            Check.True(stride.Right && stride.Fast, "Heading stays stable on a vertical path");
            stride.Advance(-.02f, .5f, .1f, false);
            Check.True(stride.Right && stride.Fast, "Gait hysteresis while slowing");
            stride.Advance(-.01f, .4f, .1f, false);
            Check.True(stride.Right && !stride.Fast, "Fall back to a walk");
            stride.Advance(-.1f, 0, .04f, false);
            Check.True(stride.Right, "A tiny backwards step does not reverse the sprite");
            stride.Advance(-.1f, 0, .04f, false);
            Check.True(!stride.Right, "Repeated steps deliberately reverse the sprite");
            stride.Advance(.25f, 0, .04f, true);
            Check.True(!stride.Right, "Hold the lance direction during an impact");
            stride.Aim(.5f);
            Check.True(stride.Right, "Aimed melee may turn a stationary rider");

            // Every atlas row must actually visit every column, then either
            // loop cleanly or hold its last pose, independent of render speed.
            for (int row = 0; row < Rules.Rows; row++)
            {
                Clip clip = (Clip)row;
                int seen = 0;
                for (int ms = 0; ms < 2400; ms += 5)
                {
                    int col = Rules.Frame(clip, ms / 1000.0) - row * Rules.Columns;
                    if (col < 0 || col >= Rules.Columns) { seen = -1; break; }
                    seen |= 1 << col;
                }
                Check.Equal(255, seen, "All eight distinct frame indices for " + clip);
                int last = Rules.Frame(clip, 24.0) - row * Rules.Columns;
                Check.Equal(clip <= Clip.Charge ? 0 : 7, last, "Loop or clamp " + clip);
            }
            Check.Equal(96, Rules.Frame(Clip.Dismount, 0), "Dismount has its own first pose");
            Check.Equal(103, Rules.Frame(Clip.Dismount, Rules.MountTime), "Dismount ends on foot");
            Check.Equal(95, Rules.Frame(Clip.Fall, 1), "The death pose is unchanged");
            Check.Equal(104, Rules.Frame(Clip.Impact, 0), "Impact starts upon applying the hit");
            Check.Equal(111, Rules.Frame(Clip.Impact, Rules.ImpactTime), "Impact recovery");
            Check.Equal(116, Rules.Frame(Clip.LowerLance, .5), "The half-lowered lance");
            Check.Equal(119, Rules.Frame(Clip.LowerLance, 1), "Final lowered lance pose");
            Check.Equal(0, Rules.Frame(Clip.Idle, -.1), "Clock correction stays within the atlas");
        }
    }
}
#endif

#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;
using Exercise = CK3TabletopMod.CK3RidingExercise;
using Group = CK3TabletopMod.CK3RidingExercise.Group;
using Rules = CK3TabletopMod.CK3CavalryRules;
using Clip = CK3TabletopMod.CK3CavalryRules.Clip;

namespace CK3TabletopMod
{
    internal static class ExerciseTests
    {
        internal static void Run()
        {
            Charge();
            Catalogue();
            Playback();
        }

        private static void Charge()
        {
            var yard = new Exercise();
            Check.Equal(Group.Charge, yard.Tab, "opens straight into the full charge");
            int landed = 0;
            float peak = 0, ride = 0, flight = 0;
            var actions = new List<string>();
            var poses = yard.Current.Samples;
            for (int i = 0; i < poses.Length; i++)
            {
                var p = poses[i];
                Check.True(p.Soldier >= 2 && p.Soldier <= 43 && (p.Dust == 0 || p.Dust >= 44 && p.Dust <= 59),
                    "infantry and dust fit the exercise atlas");
                Check.True(p.Travel >= ride && p.Flight >= flight && p.Height >= 0, "no backward drift");
                if (i < Exercise.ImpactFrame)
                    Check.True(p.Height == 0 && p.Flight == 0, "the target is grounded until a hit");
                if (i == Exercise.ImpactFrame)
                    Check.True(p.Body == Clip.Impact && p.Travel >= Rules.RunUp &&
                        yard.Target - p.Travel <= Rules.MaxImpactReach, "impact has an armed lance within reach");
                if (i > Exercise.ImpactFrame && landed == 0 && p.Height == 0) landed = i;
                peak = Math.Max(peak, p.Height);
                ride = p.Travel;
                flight = p.Flight;
                if (actions.Count == 0 || actions[actions.Count - 1] != p.Action) actions.Add(p.Action);
            }
            Check.Equal(19, landed - Exercise.ImpactFrame, "0.76 second flight");
            Check.True(peak > 2.12f && peak < 2.15f && Math.Abs(flight - 3.8f) < .01f,
                "level reference target follows native gravity");
            Check.True(34 + (yard.Target + flight) * 14 + 16 < 244, "landing stays inside the scene");
            Check.True(actions.Contains("伏枪") && actions.Contains("冲锋") && actions.Contains("命中") &&
                actions.Contains("落地") && actions.Contains("下马"), "the action survives sampling");
            yard.Next(0);
            for (int i = 0; i < actions.Count; i++)
            {
                Check.Equal(actions[i], yard.Now.Action, "phase jump");
                yard.Next(1);
                Check.True(!yard.Playing, "pause at the selected phase");
            }
            Check.Equal(0, yard.Frame, "phase wrap");
            for (int i = actions.Count - 1; i >= 0; i--)
            {
                yard.Next(-1);
                Check.Equal(actions[i], yard.Now.Action, "reverse phase jump");
                Check.True(yard.Frame == 0 || poses[yard.Frame - 1].Action != yard.Now.Action, "first pose of phase");
            }
        }

        private static void Catalogue()
        {
            var yard = new Exercise();
            var bodies = new HashSet<int>();
            var ranged = new HashSet<int>();
            int shots = 0;
            foreach (Group tab in new[] { Group.Horse, Group.Lance, Group.Bow })
            {
                yard.Select(tab);
                for (int k = 0; k < yard.Count; k++)
                {
                    var poses = yard.Current.Samples;
                    Check.True(yard.Frame == 0 && yard.Playing && yard.Index == k, "fresh action");
                    var draw = new HashSet<int>();
                    var loose = new HashSet<int>();
                    float previousX = 0, releaseY = 0;
                    for (int i = 0; i < poses.Length; i++)
                    {
                        var p = yard.Now;
                        var placement = yard.Place(p);
                        bool projectile = tab == Group.Bow && p.Loose >= 0;
                        Check.True(placement.Scale > 0 && placement.RiderX > 0 && placement.RiderX < 244 &&
                            placement.SoldierY > 0 && placement.SoldierY + 32 <= 96 &&
                            (placement.ArrowX > 0) == projectile, "projected sprite positions");
                        if (projectile)
                        {
                            if (previousX == 0) releaseY = placement.ArrowY;
                            Check.True(previousX < placement.ArrowX && releaseY == placement.ArrowY,
                                "arrow travels independently of the rider's gait");
                            previousX = placement.ArrowX;
                        }
                        Check.Equal(i, yard.Frame, "step every pose once");
                        Check.True(p.Column >= 0 && p.Column < Rules.Columns, "valid sheet column");
                        int frame = (int)p.Body * Rules.Columns + p.Column;
                        if (tab != Group.Bow) bodies.Add(frame);
                        else
                        {
                            int pose = Rules.RangedPose(frame);
                            int weapon = Rules.BowOverlay(pose, p.Draw, p.Loose);
                            Check.True(weapon >= Rules.RangedBodies && weapon < Rules.RangedFrames, "bow overlay");
                            ranged.Add(pose);
                            if (p.Draw >= 0) draw.Add(weapon % Rules.Columns);
                            if (p.Loose >= 0) loose.Add(weapon % Rules.Columns);
                        }
                        yard.Step(1);
                    }
                    if (draw.Count != 0)
                    {
                        shots++;
                        Check.True(draw.Count == 8 && loose.Count == 8, "all nock and release positions");
                    }
                    Check.Equal(0, yard.Frame, "step wraps");
                    yard.Next(1);
                }
                Check.Equal(0, yard.Index, "next action wraps");
                yard.Next(-1);
                Check.Equal(yard.Count - 1, yard.Index, "previous action wraps");
            }
            Check.Equal(Rules.Rows * Rules.Columns, bodies.Count, "every base frame is viewable");
            Check.Equal(Rules.RangedPoses, ranged.Count, "every ranged body is viewable");
            Check.Equal(3, shots, "standing, walking, cantering");
        }

        private static void Playback()
        {
            var yard = new Exercise();
            Check.True(!yard.Advance(double.PositiveInfinity) && !yard.Advance(-1) &&
                !yard.Advance(double.NaN) && !yard.Advance(0), "invalid UI clocks");
            Check.True(yard.Advance(.04) && yard.Frame == 1, "25 fps sequence");
            yard.Slow();
            Check.True(!yard.Advance(.04) && yard.Advance(.04) && yard.Frame == 2, "half speed");
            yard.Slow();
            Check.True(!yard.Advance(.12) && yard.Advance(.04) && yard.Frame == 3, "quarter speed");
            yard.Slow();
            yard.Toggle();
            Check.True(!yard.Advance(.25) && yard.Frame == 3, "pause");
            yard.Step(-1);
            Check.True(!yard.Playing && yard.Frame == 2, "step back");
            yard.Restart();
            Check.True(yard.Frame == 0 && yard.Playing && yard.Divisor == 1, "reset");
            Check.True(yard.Advance(300) && yard.Frame == 6, "bounded catch-up");
            yard.UpdateHome(2);
            Check.True(yard.Local && yard.Dye == 2, "opening colors");
            yard.Uniform(-1);
            yard.Turn();
            yard.UpdateHome(3);
            Check.True(!yard.Local && yard.Left && yard.Dye == 1 && yard.Frame == 6, "preserve preview across years");
            for (int i = 0; i < Rules.LiveryCount + 1; i++)
            {
                Check.Equal((i + 1) % (Rules.LiveryCount + 1), yard.Dye, "each livery once");
                yard.Uniform(1);
            }
            yard.Uniform(0);
            Check.True(yard.Local && yard.Dye == 3, "restore current realm color");
            yard.UpdateHome(-1);
            Check.True(yard.Local && yard.Dye == 0, "no color fallback");
            var other = new Exercise();
            other.Select(Group.Bow);
            Check.True(yard.Tab == Group.Charge && yard.Frame == 6, "no cross-window state");
        }
    }
}
#endif

#if CK3_YARD_TOOL
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Exercise = CK3TabletopMod.CK3RidingExercise;
using Rules = CK3TabletopMod.CK3CavalryRules;

namespace CK3TabletopMod.Tools
{
    internal static class Program
    {
        private static Stream Resource(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ??
                throw new FileNotFoundException("Missing embedded asset", name);
        }

        private static string Image(string name)
        {
            using var stream = Resource(name);
            byte[] data = new byte[stream.Length];
            stream.ReadExactly(data);
            return "data:image/png;base64," + Convert.ToBase64String(data);
        }

        private static string ExportMotion()
        {
            var yard = new Exercise();
            var drills = new List<object>();
            foreach (Exercise.Group group in Enum.GetValues<Exercise.Group>())
            {
                bool bow = group == Exercise.Group.Bow;
                yard.Select(group);
                for (int i = 0; i < yard.Count; i++)
                {
                    var tape = yard.Current;
                    var frames = new List<object>(tape.Samples.Length);
                    foreach (var pose in tape.Samples)
                    {
                        var place = yard.Place(pose);
                        int frame = (int)pose.Body * Rules.Columns + pose.Column;
                        int ranged = bow ? Rules.RangedPose(frame) : -1;
                        frames.Add(new
                        {
                            frame, paint = Rules.LiveryPose(frame), ranged,
                            item = bow ? Rules.BowOverlay(ranged, pose.Draw, pose.Loose) : -1,
                            ax = place.ArrowX, ay = place.ArrowY, zoom = place.Scale, rider = place.RiderX,
                            soldier = place.SoldierX, top = place.SoldierY, shade = place.Shadow,
                            v = pose.Travel, h = pose.Height, dx = pose.Flight,
                            u = pose.Soldier, d = pose.Dust, a = pose.Action
                        });
                    }
                    drills.Add(new { g = (int)group, n = tape.Name, t = tape.Milliseconds, frames });
                    yard.Next(1);
                }
            }
            return JsonSerializer.Serialize(new
            {
                target = yard.Target, ground = Exercise.Ground, hit = Exercise.ImpactFrame, drills
            });
        }

        private static int Main(string[] args)
        {
            if (args.Length < 1 || args.Length > 2 || !args[0].EndsWith(".html", StringComparison.OrdinalIgnoreCase) ||
                args.Length == 2 && !args[1].EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("Usage: RidingYard preview.html [motion.json]");
                return 2;
            }
            string motion = ExportMotion();
            string[] art = {
                Image("CK3Cavalry.png"), Image("CK3Liveries.png"),
                Image("CK3RangedCavalry.png"), Image("CK3Practice.png")
            };
            using var reader = new StreamReader(Resource("Viewer.html"));
            string template = reader.ReadToEnd();
            if (!template.Contains("__DATA__") || !template.Contains("__ART__"))
                throw new InvalidDataException("Missing viewer template slots.");
            File.WriteAllText(args[0], template.Replace("__DATA__", motion).Replace("__ART__", JsonSerializer.Serialize(art)));
            if (args.Length == 2) File.WriteAllText(args[1], motion);
            Console.WriteLine(Path.GetFullPath(args[0]));
            return 0;
        }
    }
}
#endif

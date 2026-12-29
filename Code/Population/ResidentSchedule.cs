using System.Diagnostics;
using UnityEngine;

namespace CK3TabletopMod
{
    // Bound the time between maintenance jobs even on a slow machine. This
    // only moves already-periodic tasks a few frames; the native world clock,
    // actor decisions, combat, inputs and all monthly work stay synchronous.
    internal static class ResidentSchedule
    {
        static int frame;
        static long started;
        static bool reserved, spatial;
        internal static readonly ResidentHeadroom Timing=new ResidentHeadroom(Stopwatch.Frequency);
        static bool measuring;

        internal static int Requested(int normal)
        {
            measuring=ResidentPacing.Active && frame==Time.frameCount && normal>=2000;
            return measuring ? Timing.Plan(normal,ResidentPacing.Deadline,Stopwatch.GetTimestamp()) : -1;
        }

        internal static void Finished(int processed)
        {
            if(measuring) Timing.Finished(processed,Stopwatch.GetTimestamp());
            measuring=false;
        }
        internal static bool Spatial { get { return spatial && frame == Time.frameCount; } }
        static double threshold = Stopwatch.Frequency * .009;
        internal static void Begin()
        {
            var w = World.world;
            frame = Time.frameCount;
            started = Stopwatch.GetTimestamp();
            spatial = w != null && w.sim_object_zones != null && w.sim_object_zones._timer <= 0;
            reserved = spatial;
        }

        // The resident queue runs after the native simulation. A spatial
        // rebuild, another maintenance task or a costly native tick can use
        // the early part of a frame. Let the next light tick help catch up.
        internal static bool Loaded
        {
            get
            {
                if (frame != Time.frameCount) return false;
                if (reserved) return true;
                // Follow the upper quarter of ordinary simulation costs. A
                // fixed cutoff can be exceeded by every single x5 tick, which
                // leaves the bounded bank full even on a spatial rebuild.
                bool heavy = Stopwatch.GetTimestamp()-started > threshold;
                threshold = System.Math.Max(Stopwatch.Frequency*.0065,
                    System.Math.Min(Stopwatch.Frequency*.020,threshold +
                        Stopwatch.Frequency * (heavy ? .00024 : -.00008)));
                return heavy;
            }
        }

        internal static bool Take(ref int deferred, int maxFrames)
        {
            if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive || frame != Time.frameCount)
                return true;
            if ((spatial && deferred <= maxFrames) || (deferred < maxFrames &&
                (reserved || Stopwatch.GetTimestamp() - started > System.Math.Max(threshold,Stopwatch.Frequency*.0095))))
            {
                deferred++;
                return false;
            }
            reserved = true;
            deferred = 0;
            return true;
        }
    }
}

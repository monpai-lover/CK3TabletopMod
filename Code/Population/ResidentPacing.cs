using System.Collections;
using System.Diagnostics;
using UnityEngine;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        internal static int PacingHz { get { return ResidentPacing.Active ? 60 : 0; } }
    }

    // Keep the desktop game's 60 Hz cap but pace at the end of rendering.
    // Unity's software limiter otherwise varies the displayed duration with
    // the cost of the next simulation tick. No player setting is persisted.
    [DefaultExecutionOrder(-28000)]
    internal sealed class ResidentPacing : MonoBehaviour
    {
        static readonly double step = Stopwatch.Frequency / 60.0;
        static ResidentTimer timer;
        static double due, ideal;
        internal static double Deadline { get { return due; } }
        static int warm;
        internal static bool Active { get; private set; }

        internal static void Release()
        {
            warm = 0;
            due = ideal = 0;
            ResidentSchedule.Timing.Reset();
            timer?.Dispose();
            timer = null;
            if (!Active) return;
            Active = false;
            if (Application.targetFrameRate == -1)
                Application.targetFrameRate = Config.fps_lock_30 ? 30 : 60;
        }

        void Update()
        {
            if (ResidentWorld.Enabled) ResidentSchedule.Begin();
            if (ResidentWorld.WaitingForDisk != 0) ResidentWorld.FinishSnapshot(false);
        }
        static void StopSaving()
        {
            try { ResidentWorld.FinishSnapshot(true); }
            finally
            {
                ResidentWorld.ReleaseWriter();
                ResidentDispatch.ReleaseReaders();
            }
        }
        void OnApplicationQuit() { StopSaving(); }
        void OnDisable()
        {
            try { StopSaving(); }
            finally { Release(); }
        }

        IEnumerator Start()
        {
            var end = new WaitForEndOfFrame();
            while (true)
            {
                yield return end;
                if (!ResidentWorld.Enabled || !TabletopConfig.Current.PopulationPacing ||
                    Config.worldLoading || Config.fps_lock_30 || Config.isMobile || CK3NativeEngine.IsActive ||
                    QualitySettings.vSyncCount != 0 || !TabletopConfig.Enabled ||
                    Application.targetFrameRate != (Active ? -1 : 60))
                {
                    Release();
                    continue;
                }

                if (!Active)
                {
                    if (++warm < 60) continue;
                    timer = new ResidentTimer();
                    Application.targetFrameRate = -1;
                    Active = true;
                    ideal = due = Stopwatch.GetTimestamp() + step;
                    continue;
                }
                ResidentSchedule.Timing.Rendered(Stopwatch.GetTimestamp());
                long now = timer.Until(due);
                due = ResidentTimer.Next(ref ideal,now,step);
            }
        }
    }
}

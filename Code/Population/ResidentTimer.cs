using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace CK3TabletopMod
{
    // A private one-shot timer. No change to the system timer resolution,
    // process priority or the player's power policy. Unsupported platforms
    // use the coarse sleep path.
    internal sealed class ResidentTimer : IDisposable
    {
        [DllImport("kernel32.dll", EntryPoint="CreateWaitableTimerExW", ExactSpelling=true)]
        static extern IntPtr Create(IntPtr attributes, IntPtr name, uint flags, uint access);

        [DllImport("kernel32.dll", ExactSpelling=true)]
        static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr completion,
            IntPtr state, bool resume);

        [DllImport("kernel32.dll", ExactSpelling=true)]
        static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll", ExactSpelling=true)]
        static extern bool CloseHandle(IntPtr handle);

        const uint HighResolution = 2, ModifyAndWait = 0x00100002;
        static readonly long guard = Stopwatch.Frequency * 6 / 10000;
        static readonly long coarse = Stopwatch.Frequency * 20 / 10000;
        static readonly double units = 10000000.0 / Stopwatch.Frequency;
        IntPtr timer;
        internal bool Precise { get { return timer != IntPtr.Zero; } }

        internal ResidentTimer()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            try { timer = Create(IntPtr.Zero,IntPtr.Zero,HighResolution,ModifyAndWait); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        // Recover up to three periods of phase error. Brief overruns from
        // simultaneous world jobs are recovered across several ticks.
        // A long stall does not cause a run of unpaced frames.
        internal static double Next(ref double ideal, double now, double step)
        {
            ideal = now-ideal > 3*step ? now+step : ideal+step;
            return Math.Max(ideal,now+step-Stopwatch.Frequency*.002);
        }

        internal long Until(double due)
        {
            long now = Stopwatch.GetTimestamp();
            if (Precise && due-now > guard*1.5)
            {
                long wait = -(long)((due-now-guard)*units);
                if (!SetWaitableTimer(timer,ref wait,0,IntPtr.Zero,IntPtr.Zero,false) ||
                    WaitForSingleObject(timer,25) != 0) Dispose();
            }
            while ((now = Stopwatch.GetTimestamp()) < due)
            {
                if (due-now > coarse) Thread.Sleep(1);
                else Thread.SpinWait(16);
            }
            return now;
        }

        public void Dispose()
        {
            if (!Precise) return;
            CloseHandle(timer);
            timer = IntPtr.Zero;
        }
    }
}

namespace CK3TabletopMod
{
    // Owner thread only. Borrowed storage belongs exclusively to the
    // snapshot until the job that called the PNG encoder has finished.
    // A complete terrain pass overwrites every cell, even transparent
    // pixels. All partial draws start from the original texture instead.
    internal sealed class ResidentPixelBuffer<T> where T : struct
    {
        T[] idle;
        internal int Reuses { get; private set; }

        internal T[] Take(int length)
        {
            var prior=idle;
            idle=null;
            if(prior==null || prior.Length!=length) return new T[length];
            Reuses++;
            return prior;
        }

        internal void Return(T[] pixels,bool complete)
        {
            idle=complete && pixels!=null && pixels.Length<=1024*1024 ? pixels : null;
        }

        internal void Clear()
        {
            idle=null;
            Reuses=0;
        }
    }
}

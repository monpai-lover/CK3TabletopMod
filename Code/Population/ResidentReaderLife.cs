namespace CK3TabletopMod
{
    // This permits sleeping readers, never a live capture. A manual
    // request, changed worker limit or cancelled first countdown doesn't
    // qualify. The owner still joins the entire pool when leaving the world.
    internal static class ResidentReaderLife
    {
        internal static bool Keep(bool eligible,bool autosaves,bool parallel,bool lowMemory,
            bool completed,bool loading,bool scenario,bool fastSave)
        {
            return eligible && autosaves && parallel && !lowMemory && completed &&
                !loading && !scenario && fastSave;
        }
    }
}

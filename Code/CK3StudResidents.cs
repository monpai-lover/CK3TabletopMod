namespace CK3TabletopMod
{
    public static partial class CK3Cavalry
    {
        static partial void ReadCensusMode(ref bool enabled)
        {
            enabled=TabletopConfig.Current.PopulationLod && (enabled || ResidentWorld.Enabled);
        }
        internal static bool HorseAlert(Actor rider)
        {
            if(Owners.Count==0 || rider?.data==null || !Owners.TryGetValue(rider.id,out var m))return false;
            return !m.SameHorse || !m.HasOwner || Alert(m.Horse) || Watched(m.Horse);
        }
    }
}

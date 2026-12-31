namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // Limit combining to consecutive plain deaths with identical origins
        // within one tile hit. A detailed death or a callback first observes
        // all earlier changes. There is nothing pending when the hit returns.
        internal struct LossPlace
        {
            internal bool Ready;
            internal long City,Realm;
            internal string CityName,FaithName,CultureName,Ethnicity,Nation,Banner;
        }

        internal struct BlastLosses
        {
            Town town;
            Identity origin;
            int count;
            internal LossPlace Place;

            // May share labels only within the current consecutive run.
            // Flush ends that run even if the next two IDs are identical.
            internal bool SamePlace(Town home,Identity who,long city)
            {
                return count>0 && home==town && who==origin && Place.Ready &&
                    Place.City==city && Place.Realm==home.Realm;
            }

            internal void Include(Town home,Identity who)
            {
                if(home!=town || who!=origin)
                {
                    Flush();
                    town=home;
                    origin=who;
                }
                count++;
            }

            internal void Flush()
            {
                int n=count;
                if(n==0)return;
                count=0;
                Change(realms,town.Realm,-n);
                Change(cultures,origin.Culture,-n);
                Change(languages,origin.Language,-n);
                Change(religions,origin.Religion,-n);
                Change(species,origin.Subspecies,-n);
                AccountBlasts(town,origin,n);
            }
        }
    }
}

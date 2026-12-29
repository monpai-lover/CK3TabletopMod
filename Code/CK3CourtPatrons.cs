using Folio = CK3TabletopMod.CK3FolioUI;
using Windows = CK3TabletopMod.CK3MetaWideWindowPatches;

namespace CK3TabletopMod
{
    internal static partial class CK3CourtDocket
    {
        private static string DestinationLabel(Office office, Destination visit)
        {
            bool has = visit.Valid(office);
            switch (office)
            {
                case Office.Printing: return has ? "看原卷" : "去刊坊";
                case Office.Translation: return has ? "看学员" : "去译馆";
                case Office.Exchange: return has ? "查路线" : "查传习";
                default: return has ? "查教区" : "查教务";
            }
        }

        // A review never pays. A missing receipt (including a pre-upgrade save)
        // opens the realm overview. Do not silently substitute a different
        // student, parish or town when a recorded recipient has gone away.
        private static void FollowGrant(Kingdom realm, Office office, Destination visit)
        {
            bool exact = visit.Valid(office);
            if (office == Office.Printing || office == Office.Translation)
            {
                Language language = exact ? World.world.languages?.get(visit.Subject) : realm.getLanguage();
                if (language == null || !language.isAlive() || language.isRekt())
                { Folio.Toast("目前没有可查阅的语言。"); return; }
                if (exact && office == Office.Printing)
                    CK3ScriptWorkshop.SelectVolume(language, (int)visit.Target);
                if (exact && office == Office.Translation)
                {
                    Actor pupil = CK3DynastySystem.TryFindLiveActor(visit.Target);
                    if (pupil == null || pupil.kingdom != realm || pupil.language != language ||
                        !CK3LanguageSchool.SelectLearner(pupil))
                    { Folio.Toast("该学员已不在本国原籍名册中。"); return; }
                }
                Windows.FromCourt(realm, language.id, office);
                Windows.OpenLanguage(language, office == Office.Printing);
                return;
            }

            City city = exact ? World.world.cities?.get(visit.Target) : null;
            if (exact && !Local(realm, city))
            { Folio.Toast("受领城邑已失守、易主或消失。"); return; }
            if (office == Office.Exchange)
            {
                Culture culture = exact ? World.world.cultures?.get(visit.Subject) : realm.getCulture();
                if (culture == null || !culture.isAlive() || culture.isRekt() || (exact && city.getCulture() != culture))
                { Folio.Toast("当地文化已变，原传习名册不可用。"); return; }
                if (exact && !CK3CultureExchange.SelectTown(culture, city))
                { Folio.Toast("受业城目前没有传习路线。"); return; }
                Windows.FromCourt(realm, culture.id, office);
                Windows.OpenCulture(culture);
            }
            else if (office == Office.Worship)
            {
                Religion faith = exact ? World.world.religions?.get(visit.Subject) : realm.getReligion();
                if (faith == null || !faith.isAlive() || faith.isRekt())
                { Folio.Toast("目前没有可查阅的教务。"); return; }
                if (exact && !CK3FaithSystem.SelectParish(faith, city))
                { Folio.Toast("原教区已无本教信徒。"); return; }
                Windows.FromCourt(realm, faith.id, office);
                Windows.OpenReligion(faith);
            }
        }
    }
}

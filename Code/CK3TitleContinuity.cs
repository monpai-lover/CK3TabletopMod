using System.Collections.Generic;

namespace CK3TabletopMod
{
    public static partial class CK3InstitutionSystem
    {
        // Run only on confirmation, while GetDeJureTitle still reads the old
        // register. The first SlowTick reads these keys before surveying control.
        private static void RebindPrimaries(CK3DeJureContinuity matches)
        {
            if (World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            foreach (Kingdom realm in World.world.kingdoms.list)
            {
                if (realm == null || !realm.isAlive() || !realm.isCiv() || realm.wild || realm.data == null) continue;
                int tier, index;
                realm.data.get("ck3_primary_tier", out tier, -1);
                realm.data.get("ck3_primary_idx", out index, -1);
                if (tier < 0 && index < 0) continue;
                DeJureTitle old = GetDeJureTitle(tier, index);
                int mapped = matches != null && old != null && old.ZoneCount > 0 && !old.Destroyed &&
                    old.HolderId == realm.id ? matches.NewIndex(tier, index) : -1;
                StoreRebuiltPrimary(realm, GetInfo(realm), tier, mapped);
            }
        }

        private static void StoreRebuiltPrimary(Kingdom realm, KingdomInstitution info, int tier, int index)
        {
            if (index < 0) tier = -1;
            realm.data.set("ck3_primary_tier", tier);
            realm.data.set("ck3_primary_idx", index);
            if (info == null) return;
            info.PrimaryTitleTier = tier;
            info.PrimaryTitleIdx = index;
            info.PrimaryTitleDisplay = string.Empty;
            info.MapLabel = info.Name + " · " + GovLabel(info.Gov);
        }

        // A new boundary can turn the old holder into a minority. After SlowTick
        // pick the first title at the highest tier actually held, preferring an
        // existing choice at that tier. Scan the register just once for all realms.
        private static void ValidateRebuiltPrimaries()
        {
            if (World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            var best = new Dictionary<long, KeyValuePair<int, int>>();
            for (int tier = TierHegemony; tier >= TierCounty; tier--)
            {
                List<DeJureTitle> titles = GetListForTier(tier);
                for (int i = 0; i < titles.Count; i++)
                {
                    DeJureTitle title = titles[i];
                    if (title.HolderId == 0L || title.ZoneCount <= 0 || title.Destroyed || !title.Named ||
                        best.ContainsKey(title.HolderId)) continue;
                    best.Add(title.HolderId, new KeyValuePair<int, int>(tier, i));
                }
            }
            foreach (Kingdom realm in World.world.kingdoms.list)
            {
                if (realm == null || !realm.isAlive() || !realm.isCiv() || realm.wild || realm.data == null) continue;
                KingdomInstitution info = GetInfo(realm);
                if (info == null) continue;
                KeyValuePair<int, int> choice;
                bool held = best.TryGetValue(realm.id, out choice);
                DeJureTitle current = GetDeJureTitle(info.PrimaryTitleTier, info.PrimaryTitleIdx);
                if (held && info.PrimaryTitleTier == choice.Key && current != null && current.Named &&
                    current.ZoneCount > 0 && current.HolderId == realm.id && !current.Destroyed) continue;
                if (!held && info.PrimaryTitleTier < 0 && info.PrimaryTitleIdx < 0) continue;

                // A provisional binding may already have changed the lineage.
                // Restore the capital's ancestry before applying its replacement.
                City capital = realm.capital ?? (realm.cities.Count > 0 ? realm.cities[0] : null);
                int duchy;
                GetCityDeJure(capital, out duchy, out info.CoreKingdom, out info.CoreEmpire, out info.CoreHegemony);
                if (held)
                    ApplyPrimaryTitleInternal(realm, info, choice.Key, choice.Value, GetDeJureTitle(choice.Key, choice.Value));
                else
                    StoreRebuiltPrimary(realm, info, -1, -1);
            }
        }
    }
}

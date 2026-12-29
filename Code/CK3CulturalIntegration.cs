using System;
using System.Collections.Generic;
using UnityEngine;
using Meta = CK3TabletopMod.CK3WanguoMetaSystem;
using Rules = CK3TabletopMod.CK3IntegrationRules;

namespace CK3TabletopMod
{
    // The city page and the yearly simulation use the same observations. Only
    // the yearly tick can commit a result or bind progress from an older save.
    internal static class CK3CulturalIntegration
    {
        private const string Percent = "ck3_eth_assim";
        private const string Source = "ck3_eth_from";
        private const string Destination = "ck3_eth_to";

        internal struct Trend
        {
            internal City Town;
            internal Kingdom Realm;
            internal Culture From, To;
            internal Language Official;
            internal int Progress, Policy;
            internal Rules.Factors Factors;
            internal bool Occupied { get { return Factors.Occupied; } }
            internal Rules.Rate Rate { get { return Town == null ? default(Rules.Rate) : Factors.Under(Policy); } }
        }

        private static bool Current(Culture culture)
        {
            return culture != null && culture.data != null && culture.id > 0 && culture.isAlive() && !culture.isRekt() &&
                World.world.cultures != null && World.world.cultures.get(culture.id) == culture;
        }

        internal static bool Resident(Actor actor, City city)
        {
            return actor != null && actor.data != null && actor.asset != null && actor.id > 0 &&
                actor.city == city && actor.kingdom == city.kingdom && actor.isAlive() && !actor.isRekt() &&
                actor.isSapient() && World.world.units.get(actor.id) == actor;
        }

        private static bool Inhabited(City city)
        {
            if (city.units == null || World.world.units == null) return false;
            for (int i = 0; i < city.units.Count; i++)
                if (Resident(city.units[i], city)) return true;
            return false;
        }

        private static int Read(City town, int saved, Culture local, Culture target)
        {
            if (saved <= 0 || local == null || target == null) return 0;
            town.data.get(Source, out long from, 0L);
            town.data.get(Destination, out long to, 0L);
            return Rules.Progress(saved, from, to, local.id, target.id);
        }

        internal static int GetProgress(City town)
        {
            if (town == null || town.data == null || !CK3CourtAuthority.Live(town.kingdom)) return 0;
            town.data.get(Percent, out int saved, 0);
            return Read(town, saved, town.getCulture(), town.kingdom.getCulture());
        }

        private static void Store(City town, Culture from, Culture to, int value)
        {
            town.data.set(Percent, value);
            town.data.set(Source, value > 0 ? from.id : 0L);
            town.data.set(Destination, value > 0 ? to.id : 0L);
        }

        internal static bool Observe(City town, out Trend trend, int? marriageYears = null)
        {
            trend = default(Trend);
            if (town == null || town.data == null || !town.isAlive() || town.isRekt() ||
                !CK3CourtAuthority.Live(town.kingdom) || World.world.cities == null ||
                World.world.cities.get(town.id) != town || !Inhabited(town)) return false;
            Culture local = town.getCulture();
            Kingdom realm = town.kingdom;
            Culture target = realm.getCulture();
            if (local == target || !Current(local) || !Current(target)) return false;
            Language official = Official(realm);
            var culture = Meta.GetCultureForExchange(target);
            var script = official != null ? Meta.GetOrCreateLanguage(official) : null;
            int policy = Meta.GetEthnicPolicy(realm);
            bool occupied = CK3WarSystem.IsCityOccupied(town);
            trend = new Trend
            {
                Town = town, Realm = realm, From = local, To = target, Official = official,
                Policy = policy, Progress = GetProgress(town),
                Factors = new Rules.Factors
                {
                    Occupied = occupied,
                    Phonetic = script != null && (script.ScriptTypeKey == "syllabary" || script.ScriptTypeKey == "abugida"),
                    Schools = culture != null && Meta.HasCultureTradition(culture, "书院兴学"),
                    Literacy = culture != null ? culture.LiteracyPct : 0,
                    SharedCircle = CK3DynastySystem.GetOrAssignCultureNamingStyle(local, realm) ==
                        CK3DynastySystem.GetOrAssignCultureNamingStyle(target, realm),
                    Capital = town.isCapitalCity(),
                    MarriageYears = marriageYears ?? CK3DecreeSystem.IntegrationYearsLeft(realm),
                    Lenient = culture != null && Meta.HasCultureTradition(culture, "羁縻怀柔")
                }
            };
            return true;
        }

        private static Language Official(Kingdom realm)
        {
            Language language = realm.getLanguage();
            return language != null && language.data != null && language.isAlive() && !language.isRekt() &&
                World.world.languages != null && World.world.languages.get(language.id) == language ? language : null;
        }

        internal static void Advance(Kingdom realm, WanguoCultureRecord record, int year)
        {
            if (World.world.cities == null || realm.cities == null || realm.cities.Count == 0) return;
            int marriageYears = CK3DecreeSystem.IntegrationYearsLeft(realm, year);
            for (int i = 0; i < realm.cities.Count; i++)
            {
                City town = realm.cities[i];
                if (town == null || town.data == null || town.kingdom != realm || !town.isAlive() || town.isRekt() ||
                    World.world.cities.get(town.id) != town) continue;
                town.data.get(Percent, out int saved, 0);
                if (town.getCulture() == realm.getCulture())
                {
                    if (saved != 0) Store(town, null, null, 0);
                    continue;
                }
                if (!Observe(town, out Trend trend, marriageYears)) continue;
                int speed = trend.Rate.Total;
                int next = Math.Min(100, trend.Progress + speed);
                if (speed == 0 || next < 100)
                {
                    if (next != 0 || saved != 0) Store(town, trend.From, trend.To, next);
                    continue;
                }
                try
                {
                    if (!Finish(trend, out int shifted, out int speakers))
                    {
                        Store(town, trend.From, trend.To, 99);
                        continue;
                    }
                    Store(town, null, null, 0);
                    string note = "「" + town.name + "」" + Meta.GetEthnicPolicyLabelZh(trend.Policy) +
                        "完成，" + trend.From.name + " → " + trend.To.name + "。当地 " + shifted + " 人改习新俗，" +
                        (speakers > 0 ? speakers + " 人改用" + trend.Official.name + "。" : "居民保留母语。");
                    CK3KingdomArchive.RecordMilestone(realm.id, "融汇", note);
                    if (record != null) Meta.AddMetaEvent(record.Events, year, "同化", note, realm.id);
                    var previous = Meta.GetCultureForExchange(trend.From);
                    if (previous != null) Meta.AddMetaEvent(previous.Events, year, "同化", note, realm.id);
                    if (CK3LordPlaySystem.GetPlayerKingdom() == realm && TabletopControlUI.Instance != null)
                        TabletopControlUI.Instance.ShowToast(note);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] Cultural integration in city " + town.id + " failed. " + ex.Message);
                }
            }
        }

        private static bool Finish(Trend trend, out int shifts, out int speakers)
        {
            shifts = speakers = 0;
            City city = trend.Town;
            var residents = new List<Actor>(city.units.Count);
            int members = 0, fluent = 0;
            foreach (Actor person in city.units)
            {
                if (!Resident(person, city)) continue;
                residents.Add(person);
                if (person.culture == trend.To) members++;
                if (person.language == trend.Official) fluent++;
            }
            if (residents.Count == 0) return false;
            // The native lists can be reordered after saving. Choose the same
            // residents in either case, beginning with existing native speakers.
            residents.Sort((a, b) =>
            {
                int speakersFirst = (b.language == trend.Official).CompareTo(a.language == trend.Official);
                return speakersFirst != 0 ? speakersFirst : a.id.CompareTo(b.id);
            });
            int changes = Rules.Needed(residents.Count, members);
            city.setCulture(trend.To);
            if (city.getCulture() != trend.To || city.kingdom != trend.Realm) return false;
            // Integration leaves individual language acquisition to the school.
            // Only the explicitly selected resettlement policy changes mother tongues.
            int switches = 0;
            if (trend.Policy == Rules.Resettle && trend.Official != null)
            {
                if (city.getLanguage() != trend.Official) city.setLanguage(trend.Official);
                if (city.getLanguage() == trend.Official)
                    switches = Rules.Needed(residents.Count, fluent);
            }
            foreach (Actor person in residents)
            {
                if (shifts >= changes && speakers >= switches) break;
                if (!Resident(person, city)) continue;
                if (shifts < changes && person.culture != trend.To)
                {
                    person.setCulture(trend.To);
                    if (person.culture == trend.To) shifts++;
                }
                if (speakers < switches && person.language != trend.Official)
                {
                    person.setLanguage(trend.Official);
                    if (person.language == trend.Official) speakers++;
                }
            }
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }
    }
}

#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;
using Orders = CK3TabletopMod.CK3DecreeSystem;

namespace UnityEngine
{
    internal static class Mathf
    {
        internal static int Min(int a, int b) => Math.Min(a, b);
        internal static int Clamp(int n, int a, int b) => Math.Clamp(n, a, b);
    }
}

namespace CK3TabletopMod
{
    // In-memory map and year for the real decree ledger. The two actor balances
    // are intentionally separate, just as they are in the 0.51.2 game.
    internal sealed class MapStats { internal SaveCustomData custom_data; }
    internal sealed class SaveCustomData
    {
        private readonly Dictionary<string, string> values = new Dictionary<string, string>();
        internal void get(string key, out string value, string fallback) =>
            value = values.TryGetValue(key, out var text) ? text : fallback;
        internal void set(string key, string value) => values[key] = value;
    }

    internal sealed class KingdomData
    {
        internal int mandate = 65;
        internal void get(string key, out int value, int fallback) => value = mandate;
        internal void set(string key, int value) => mandate = value;
    }

    internal sealed partial class World { internal MapStats map_stats = new MapStats(); }
    internal static class SmoothLoader { internal static bool loading; internal static bool isLoading() => loading; }
    internal static class Date { internal static int year; internal static int getCurrentYear() => year; }
    internal static class CK3MapReplaySystem { internal static bool IsReplaying; }

    internal static partial class CK3LordPlaySystem
    {
        internal static void ApplyVassalActionDelta(int power, int unrest, string zh, string en) { }
    }

    internal sealed class KingdomInstitution { internal int Mandate; }
    internal static class CK3InstitutionSystem
    {
        internal static string L(string zh, string en) => en;
        internal static void NotifyExternalStateChanged() { }
        internal static KingdomInstitution GetInfo(Kingdom realm) => null;
    }

    internal sealed class TabletopControlUI
    {
        internal static TabletopControlUI Instance => null;
        internal void ShowToast(string message) { }
    }

    internal sealed class WorldTile { }
    internal sealed class Subspecies { }
    internal enum UnitProfession { Warrior }
    internal sealed class Army
    {
        internal List<Actor> units = new List<Actor>();
        internal bool isAlive() => true;
    }
    internal sealed class City
    {
        internal int bread;
        internal Army army => null;
        internal bool isCapitalCity() => true;
        internal bool isAlive() => true;
        internal int getPopulationPeople() => 0;
        internal int getPopulationMaximum() => 0;
        internal WorldTile getTile() => null;
        internal void addResourcesToRandomStockpile(string resource, int amount)
        {
            if (resource == "bread") bread += amount;
        }
    }
    public sealed partial class Kingdom
    {
        internal List<City> cities = new List<City> { new City() };
        internal City capital => cities[0];
        internal int countTotalWarriors() => 0;
    }
    internal sealed partial class Actor
    {
        internal int loot = 9, experience;
        internal sealed class Species { internal string id => "human"; }
        internal Species asset => null;
        internal Subspecies subspecies => null;
        internal void addLoot(int n) => loot += n;
        internal void addExperience(int n) => experience += n;
        internal int getHealth() => 1;
        internal int getMaxHealth() => 1;
        internal void setHealth(int n) => throw new NotSupportedException();
        internal void setKingdom(Kingdom realm) => throw new NotSupportedException();
        internal void joinCity(City city) => throw new NotSupportedException();
        internal void setProfession(UnitProfession role, bool force) => throw new NotSupportedException();
        internal void setArmy(Army army) => throw new NotSupportedException();
    }
    internal static class DecreeSpawn
    {
        internal static Actor spawnNewUnit(this Registry<Actor> units, string race, WorldTile tile, bool a,
            bool b, float age, Subspecies species, bool c, bool d) => throw new NotSupportedException();
    }

    internal static class DecreeTests
    {
        private const int Marriage = Orders.DecreeIntegration;
        private const int Academy = Orders.DecreeAcademy;

        private static Actor Install(Kingdom realm, long id)
        {
            var person = new Actor { id = id, kingdom = realm };
            person.data.money = 120;
            World.world.units[id] = person;
            World.world.kingdoms[realm.id] = realm;
            return realm.king = person;
        }

        private static Kingdom Begin()
        {
            World.world = new World();
            Date.year = 721;
            var realm = new Kingdom { id = 2 };
            CK3LordPlaySystem.Player = Install(realm, 7);
            CK3LordPlaySystem.IsActive = true;
            return realm;
        }

        private static void Authority()
        {
            var home = Begin();
            var away = new Kingdom { id = 4 };
            var foreign = Install(away, 30);
            Check.True(!Orders.TryIssueDecree(away, Marriage, out _) && foreign.money == 120, "No foreign debit");
            CK3LordPlaySystem.IsActive = false;
            Check.True(Orders.TryIssueDecree(away, Marriage, out _), "A god can issue a funded decree");
            var order = Orders.GetActiveDecrees(away)[0];
            CK3LordPlaySystem.IsActive = true;
            Check.True(!Orders.TryCancelDecree(away, order, out _), "Cannot cancel foreign decree");
            Check.True(!Orders.TryCancelDecree(home, order, out _), "Cannot substitute another realm");
            var king = home.king;
            var successor = Install(home, 90);
            Check.True(!Orders.TryIssueDecree(home, Marriage, out _), "No signature before succession finishes");
            CK3LordPlaySystem.Player = successor;
            Check.True(!Orders.TryIssueDecree(home, Academy, king, out _), "Old window cannot spend for a successor");
            Check.True(king.money == 120 && successor.money == 120, "Untouched purses");
            CK3MapReplaySystem.IsReplaying = true;
            Check.True(!Orders.TryIssueDecree(home, Academy, out _), "No decrees while replaying");
            CK3MapReplaySystem.IsReplaying = false;
            CK3LordPlaySystem.IsActive = false;
            home.king = null;
            Check.True(!Orders.TryIssueDecree(home, Marriage, out _), "No unfunded regency order");
        }

        private static void Interrupted()
        {
            var realm = Begin();
            var king = realm.king;
            void Attempt(Action change)
            {
                king.after = change;
                Check.True(!Orders.TryIssueDecree(realm, Academy, out _), "Interrupted settlement");
                king.after = null;
                Check.True(king.money == 120 && king.loot == 9 && Orders.GetActiveDecrees(realm).Count == 0,
                    "No gold lost, loot changed or order recorded after interruption");
            }
            Attempt(() => Date.year++);
            Attempt(() => World.world.map_stats.custom_data = new SaveCustomData());
            Attempt(() => World.world.map_stats = new MapStats());
            Attempt(() => throw new InvalidOperationException("native effect failed"));
            Attempt(() => Install(realm, 15));
        }

        private static void Renewal()
        {
            var realm = Begin();
            Check.True(Orders.TryIssueDecree(realm, Marriage, out _), "First marriage decree");
            var first = Orders.GetActiveDecrees(realm)[0];
            Date.year++;
            Check.True(Orders.TryIssueDecree(realm, Academy, out _), "Second order on the next row");
            Check.True(!Orders.TryIssueDecree(realm, Academy, out _), "No duplicate order");
            Date.year = first.EndYear;
            Orders.YearlyTick();
            Check.True(!Orders.TryCancelDecree(realm, first, out _) && Orders.HasDecree(realm, Academy),
                "Expiry of row zero must not turn an old revoke button against row one");
            Check.True(Orders.TryIssueDecree(realm, Marriage, out _), "Renew immediately after expiry");
            Check.Equal(1, Orders.IntegrationYearsLeft(realm, Date.year), "Final interval awaits the culture step");
            Check.Equal(5, Orders.IntegrationYearsLeft(realm), "Renewal visible to next year's preview");
            Orders.FlushToMapStats();
            var stale = Orders.GetActiveDecrees(realm)[1];
            Orders.OnWorldCleared();
            Orders.FlushToMapStats();
            SmoothLoader.loading = true;
            Check.Equal(0, Orders.GetActiveDecrees(realm).Count, "No premature empty load");
            SmoothLoader.loading = false;
            Check.Equal(1, Orders.IntegrationYearsLeft(realm, Date.year), "Final interval survives reload");
            Check.True(!Orders.TryCancelDecree(realm, stale, out _), "Equal fields, different loaded object");
            var current = Orders.GetActiveDecrees(realm)[1];
            Check.True(Orders.TryCancelDecree(realm, current, out _), "Revoke only selected record");
            Check.True(Orders.TryIssueDecree(realm, Marriage, out _) && !Orders.TryCancelDecree(realm, current, out _),
                "Cannot revoke replacement with an earlier button from the same year");
            Check.True(Orders.TryCancelDecree(realm, 0, out _) && Orders.HasDecree(realm, Marriage),
                "Immediate slot API remains usable by callers");
            World.world.map_stats.custom_data = new SaveCustomData();
            Check.True(Orders.GetActiveDecrees(realm).Count == 0, "Do not bleed decrees into another save");
        }

        private static void FiveYears()
        {
            var realm = Begin();
            var king = realm.king;
            Check.True(Orders.TryIssueDecree(realm, Orders.DecreeTaxRelief, out _), "Fund tax relief");
            Check.True(Orders.TryIssueDecree(realm, Academy, out _), "Sponsor academy");
            Check.True(Orders.TryIssueDecree(realm, Marriage, out _), "Sponsor marriage");
            Check.True(!Orders.TryIssueDecree(realm, Orders.DecreeMilitary, out _), "Respect three active slots");
            Check.True(king.money == 60 && king.loot == 9, "Gold paid for three orders, no loot lost");
            int start = Date.year;
            // A slow yearly queue settles an older year while the clock has advanced.
            Date.year += 6;
            for (int elapsed = -1; elapsed <= 6; elapsed++)
            {
                int year = start + elapsed, paid = Math.Clamp(elapsed, 0, 5);
                Orders.YearlyTick(year);
                Check.Equal(60 - 8 * paid, king.money, "Five annual debits start after issue");
                Check.Equal(9, king.loot, "Loot is not spendable gold");
                Check.Equal(8 * paid, realm.capital.bread, "Grain delivered in the same interval");
                Check.Equal(15 * paid, king.experience, "Five years of scholarship");
                Check.Equal(elapsed >= 1 && elapsed <= 5 ? 6 - elapsed : 0,
                    Orders.IntegrationYearsLeft(realm, year), "Queued marriage interval");
            }
            Check.Equal(0, Orders.GetActiveDecrees(realm).Count, "All decrees ended");
        }

        internal static void Run()
        {
            Authority();
            Interrupted();
            Renewal();
            FiveYears();
            Orders.OnWorldCleared();
            CK3LordPlaySystem.IsActive = false;
            CK3LordPlaySystem.Player = null;
            World.world = null;
        }
    }
}
#endif

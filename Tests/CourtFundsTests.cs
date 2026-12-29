#if CK3_RULE_TESTS
using System;
using System.Collections.Generic;
using Funds = CK3TabletopMod.CK3CourtFunds;

// Narrow game doubles for the .NET tests. Native money effects run after
// the write and can refuse the change, re-enter the UI or throw.
namespace UnityEngine
{
    internal static class Debug
    {
        internal static int Warnings;
        internal static void LogWarning(string message) { Warnings++; }
    }
}

namespace CK3TabletopMod
{
    internal sealed class ActorData { internal int money; }
    internal sealed class Tile { internal object zone = new object(); }
    internal sealed partial class Actor
    {
        internal long id;
        internal Kingdom kingdom;
        internal ActorData data = new ActorData();
        internal Tile current_tile = new Tile();
        internal int money => data.money;
        internal bool dead, refuse;
        internal Action after;
        internal bool isAlive() => !dead;
        internal bool isRekt() => dead;
        internal void addMoney(int n) { if (!refuse) data.money = Math.Min(99999, money + n); after?.Invoke(); }
        internal void spendMoney(int n) { if (!refuse) data.money -= n; after?.Invoke(); }
    }

    public sealed partial class Kingdom
    {
        internal long id;
        internal Actor king;
        internal bool wild;
        internal KingdomData data = new KingdomData();
        internal bool isCiv() => true;
        internal bool isAlive() => true;
        internal bool isRekt() => false;
        internal bool hasKing() => king != null;
    }

    internal sealed class Registry<T> : Dictionary<long, T> where T : class
    {
        internal T get(long id) => TryGetValue(id, out var value) ? value : null;
    }

    internal sealed partial class World
    {
        internal static World world;
        internal Registry<Actor> units = new Registry<Actor>();
        internal Registry<Kingdom> kingdoms = new Registry<Kingdom>();
    }

    internal static partial class CK3LordPlaySystem
    {
        internal static bool IsActive;
        internal static Actor Player;
        internal static long PlayerActorId => Player?.id ?? -1;
        internal static Kingdom GetPlayerKingdom() => Player?.kingdom;
        internal static Actor GetPlayerRuler() => Player;
    }

    internal static class CourtFundsTests
    {
        private static Actor Person(int id, Kingdom realm, int coins)
        {
            var person = new Actor { id = id, kingdom = realm };
            person.data.money = coins;
            World.world.units.Add(id, person);
            return person;
        }

        private static Kingdom Create(int id)
        {
            var realm = new Kingdom { id = id, wild = false };
            World.world.kingdoms.Add(id, realm);
            realm.king = Person(id, realm, 100);
            return realm;
        }

        internal static void Run()
        {
            World.world = new World();
            Kingdom a = Create(1), b = Create(2);
            Actor king = a.king, duke = b.king;
            CK3LordPlaySystem.IsActive = true;
            CK3LordPlaySystem.Player = king;
            Check.True(CK3CourtAuthority.MayRule(a) && !CK3CourtAuthority.MayRule(b), "Only your ruler can sign");
            CK3LordPlaySystem.Player = new Actor { id = king.id, kingdom = a };
            Check.True(!CK3CourtAuthority.MayRule(a), "A reused numeric ID cannot sign for another ruler");
            CK3LordPlaySystem.Player = king;
            Check.True(!Funds.Transfer(king, king, 3, true), "No self payments");
            Check.True(!Funds.Transfer(king, duke, 101, true), "No overdraft");
            Check.True(!Funds.Transfer(king, duke, int.MinValue, true), "No negative payments");
            Check.True(!Funds.Transfer(king, duke, int.MaxValue, true), "No amount overflow");

            int warnings = UnityEngine.Debug.Warnings;
            Action failEffect = () => throw new InvalidOperationException("Missing money effect");
            king.after = failEffect;
            Check.True(!Funds.Transfer(king, duke, 25, true) && king.money == 100 && duke.money == 100,
                "Failed debit effect restores both purses");
            king.after = null;
            duke.after = failEffect;
            Check.True(!Funds.Transfer(king, duke, 25, true) && king.money == 100 && duke.money == 100,
                "Failed credit effect restores both purses");
            Check.Equal(warnings + 2, UnityEngine.Debug.Warnings, "Native failures are logged");
            duke.after = null;
            duke.refuse = true;
            Check.True(!Funds.Transfer(king, duke, 25, true) && king.money == 100 && duke.money == 100,
                "Rejected credit restores debit");
            duke.refuse = false;
            king.after = () => a.king = null;
            Check.True(!Funds.Transfer(king, duke, 25, true) && king.money == 100 && duke.money == 100,
                "Vacancy during debit");
            a.king = king;
            Actor incoming = Person(3, a, 7);
            var original = king.data;
            king.after = () => king.data = incoming.data;
            Check.True(!Funds.Transfer(king, duke, 25, true) && original.money == 100 && incoming.money == 7,
                "Restore original, never replacement data");
            king.data = original;
            bool reentered = false;
            king.after = () => reentered = Funds.Transfer(king, duke, 25, true);
            Check.True(Funds.Transfer(king, duke, 25, true) && !reentered && duke.money == 125 && king.money == 75,
                "Debit effect cannot trigger a second payment");
            king.after = null;
            duke.current_tile = null;
            Check.True(!Funds.Transfer(king, duke, 25, true) && king.money == 75, "No effect without a tile");
            duke.data.money = 99998;
            Check.Equal(1, Funds.AnnualPayment(a, b, 12), "Pay only available room, without effects");
            Check.True(king.money == 74 && duke.money == 99999, "No lost taxes near cap");
            Check.Equal(0, Funds.AnnualPayment(a, b, 1), "Full treasury");
            b.king = null;
            Check.Equal(0, Funds.AnnualPayment(a, b, 2), "Absent recipient");
            Check.Equal(74, king.money, "Missed payments do not destroy taxes");

            var people = new List<Actor>();
            for (int i = 0; i < 6; i++) people.Add(Person(i + 4, a, 20));
            int cases = 0;
            Func<bool> sign = () => { cases++; return true; };
            for (int i = 0; i < people.Count; i++)
            {
                people[i].after = failEffect;
                Check.True(!Funds.Settle(king, -18, sign, people, 6, 3), "Partial payroll refused at position " + i);
                Check.True(cases == 0 && king.money == 74 && people.TrueForAll(p => p.money == 20),
                    "Entire payroll restored at position " + i);
                people[i].after = null;
            }
            Check.True(!Funds.Settle(king, -6, sign, new List<Actor> { incoming, incoming }, 2, 3),
                "A duplicated beneficiary cannot be paid twice");
            Check.True(!Funds.Settle(king, -6, sign, new List<Actor> { incoming, king }, 2, 3),
                "Monarch cannot take wages out of own payment");
            people[0].dead = true;
            Check.True(!Funds.Settle(king, -18, sign, people, 6, 3), "No payroll to dead soldiers");
            people[0].dead = false;
            people[5].after = () => a.king = incoming;
            Check.True(!Funds.Settle(king, -18, sign, people, 6, 3) && !CK3CourtAuthority.MayRule(a),
                "Recheck the first signatory after the last payment");
            people[5].after = null;
            a.king = king;
            Check.True(!Funds.Settle(king, -16, () => false) && cases == 0 && king.money == 74,
                "A closed workshop cannot take sponsorship");
            king.refuse = true;
            Check.True(!Funds.Settle(king, -16, sign) && cases == 0, "No publication on a refused debit");
            king.refuse = false;
            Check.True(Funds.Settle(king, -18, sign, people, 6, 3) && cases == 1 && king.money == 56 &&
                people.TrueForAll(p => p.money == 23), "Army wages paid and signed once");
            Check.True(Funds.Settle(king, 18, sign, people, 6, -3) && cases == 2 && king.money == 74 &&
                people.TrueForAll(p => p.money == 20), "Tax collection conserved");
            Check.True(Funds.Award(incoming, 10) && incoming.money == 17, "Official award");
            CK3LordPlaySystem.IsActive = false;
            CK3LordPlaySystem.Player = null;
            World.world = null;
        }
    }
}
#endif

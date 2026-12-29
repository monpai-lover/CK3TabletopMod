using System;
using System.Collections.Generic;
using UnityEngine;
using Rules = CK3TabletopMod.CK3CavalryRules;

namespace CK3TabletopMod
{
    public static partial class CK3Cavalry
    {
        // The UI borrows existing actor and atlas references. Body and Overlay
        // share a 48x32 frame and should be drawn into the same rectangle.
        internal struct StableEntry
        {
            internal Actor Rider, Horse;
            internal Army Army;
            internal bool Mounted, Issued, Charging, Preparing, Drawing, Releasing, CanRelease;
            internal float Recovery, RunUp;
            internal Rules.Armament Weapon;
            internal Sprite Body, Overlay;
        }

        internal struct ArmyQuota
        {
            internal Army Army;
            internal int Soldiers, Assigned, Mounted;
            internal bool Steppe, Armored, HasEdition;
            internal int BaseLimit { get { return Rules.Allowance(Soldiers, Steppe, Armored); } }
            internal int Limit { get { return Rules.Allowance(Soldiers, Steppe, Armored, HasEdition); } }
            internal bool BookBonus { get { return Limit > BaseLimit; } }
        }

        // Both automatic issue and the stable report use the realm's current
        // official language, even when individual soldiers speak other ones.
        private static ArmyQuota QuotaPolicy(Kingdom realm)
        {
            KingdomInstitution government = CK3InstitutionSystem.GetInfo(realm);
            WanguoCultureRecord culture = CK3WanguoMetaSystem.GetCultureForExchange(realm.getCulture());
            return new ArmyQuota
            {
                Steppe = (government != null && government.Gov == CK3InstitutionSystem.GovNomad) ||
                    (culture != null && culture.EthosIdx == 4),
                Armored = culture != null && culture.Traditions != null &&
                    Array.IndexOf(culture.Traditions, "铁甲重骑") >= 0,
                HasEdition = CK3ScriptWorkshop.HasEdition(realm.getLanguage(), 4)
            };
        }

        // A formation can temporarily retain soldiers who have transferred.
        // Count assignments from the stable, never by walking the unit lists.
        private static readonly Dictionary<Army, int> QuotaRows = new Dictionary<Army, int>();

        internal static void ReadStable(Kingdom realm, List<StableEntry> riders, List<ArmyQuota> armies)
        {
            if (riders != null) riders.Clear();
            if (armies != null) armies.Clear();
            if ((riders == null && armies == null) || realm == null || !CurrentWorld ||
                CK3NativeEngine.IsActive || SmoothLoader.isLoading() || !realm.isAlive()) return;

            if (armies != null && realm.isCiv() && World.world.armies != null && World.world.armies.list != null)
            {
                ArmyQuota policy = default(ArmyQuota);
                foreach (Army army in World.world.armies.list)
                {
                    if (army == null || !army.isAlive() || army.units == null ||
                        army.getKingdom() != realm || QuotaRows.ContainsKey(army)) continue;
                    if (armies.Count == 0) policy = QuotaPolicy(realm);
                    policy.Army = army;
                    policy.Soldiers = army.units.Count;
                    QuotaRows.Add(army, armies.Count);
                    armies.Add(policy);
                }
            }

            double now = Now;
            foreach (Mount m in Stable)
            {
                Actor owner = m.Owner;
                if (owner == null || owner.kingdom != realm || Assignment(owner) != m) continue;
                if (riders != null) riders.Add(EntryFor(m, now));
                int index;
                if (armies == null || owner.army == null || !QuotaRows.TryGetValue(owner.army, out index)) continue;
                ArmyQuota quota = armies[index];
                quota.Assigned++;
                if (m.Riding) quota.Mounted++;
                armies[index] = quota;
            }
            QuotaRows.Clear();
        }

        // A detail panel can refresh animated poses and cooldowns in O(1).
        internal static bool TryStableEntry(Actor rider, out StableEntry entry)
        {
            entry = default(StableEntry);
            if (!CurrentWorld || CK3NativeEngine.IsActive || SmoothLoader.isLoading()) return false;
            Mount m = Assignment(rider);
            if (m == null) return false;
            entry = EntryFor(m, Now);
            return true;
        }

        private static StableEntry EntryFor(Mount m, double now)
        {
            Actor rider = m.Owner;
            Army army = rider.army;
            if (army != null && (!army.isAlive() || army.getKingdom() != rider.kingdom)) army = null;
            Rules.Armament weapon = ArmamentOf(rider);
            bool lance = m.Riding && weapon == Rules.Armament.Lance;
            bool charging = lance && m.Charging(now);
            bool withRider = (m.Riding || now - m.ChangedAt < Rules.MountTime) &&
                (weapon == Rules.Armament.Lance || rangedSheet != null);
            int pose;
            Sprite body = SpriteFor(m, withRider, now, weapon, out pose);
            bool bow = m.Riding && weapon == Rules.Armament.Bow && pose >= 0 && pose < 3 * Rules.Columns;
            return new StableEntry
            {
                Rider = rider, Horse = m.Horse, Army = army, Mounted = m.Riding, Issued = m.Issued,
                Weapon = weapon, Charging = charging, Preparing = lance && m.Pursuing && !charging,
                RunUp = lance ? m.Run.Distance : 0, Recovery = (float)Math.Max(0, m.Run.ReadyAt - now),
                Drawing = bow && m.DrawAt >= 0, Releasing = bow && now - m.LooseAt < Rules.LooseTime,
                CanRelease = !m.Riding && AtlasReady && !CK3MapReplaySystem.IsReplaying && Controls(rider.kingdom) &&
                    ReleaseRestriction(m) == null,
                Body = body, Overlay = weapon == Rules.Armament.Bow ? BowSprite(m, pose, now) : null
            };
        }

        private static string ReleaseRestriction(Mount m)
        {
            if (m.Riding) return L("请先下马。", "Dismount first.");
            if (m.Owner.has_attack_target || m.Horse.has_attack_target)
                return L("交战中无法解除牵马。", "Cannot release a horse in combat.");
            if (!Eligible(m.Owner) || !CanMeet(m, m.Owner))
                return L("请在同一片陆地上靠近战马。", "Stand near the horse on the same landmass.");
            return null;
        }

        public static bool TryRelease(Actor rider, out string message, Actor expectedHorse = null)
        {
            if (!CanOrder(rider, true, out message)) return false;
            Mount m = Assignment(rider);
            if (m == null || (expectedHorse != null && m.Horse != expectedHorse))
            {
                message = L("此人已不再牵着这匹马。", "This person is no longer leading that horse.");
                return false;
            }
            message = ReleaseRestriction(m);
            if (message != null) return false;

            // Free this slot without deleting the live animal or resetting its
            // recovery. Only a later explicit mount cancels the order on foot.
            rider.data.set(FootKey, true);
            ManualOrder(m);
            if (m.Horse.is_moving) m.Horse.stopMovement();
            // Forced dismounts and older saves may still share a single point.
            StandAside(m);
            // A paused world will not sample another step until it resumes.
            m.Position = m.Horse.current_position;
            m.Motion = new Rules.Stride { Right = m.Motion.Right };
            Unbind(m);
            message = L("已解除牵马，战马留在原地。", "Released. The horse stays here.");
            return true;
        }
    }
}

using UnityEngine;
using Rules = CK3TabletopMod.CK3CavalryRules;

namespace CK3TabletopMod
{
    public static partial class CK3Cavalry
    {
        const string FailedOwnerKey = "ck3_horse_retry_rider", RetryMsKey = "ck3_horse_retry_at_ms";
        const long RetryMs = 30000;

        static void RestoreRetry(Mount m)
        {
            m.HorseData.get(FailedOwnerKey, out m.FailedOwner, 0L);
            m.HorseData.get(RetryMsKey, out m.RetryAt, 0L);
            if (m.FailedOwner == 0 && m.RetryAt == 0) return;
            if (!m.Issued || m.FailedOwner <= 0 || m.RetryAt <= Millis || m.RetryAt - Millis > RetryMs)
                ForgetRetry(m);
        }

        static void ForgetRetry(Mount m)
        {
            if (m.FailedOwner == 0 && m.RetryAt == 0) return;
            m.FailedOwner = m.RetryAt = 0;
            if (!m.SameHorse) return;
            m.HorseData.removeLong(FailedOwnerKey);
            m.HorseData.removeLong(RetryMsKey);
        }

        static bool WrongRealm(Mount m)
        {
            var owner = m.Owner;
            // An unbranded horse in an older save has no proven allegiance.
            return m.Issued && m.Brand > 0 && owner != null &&
                (owner.kingdom == null || owner.kingdom.id != m.Brand);
        }

        static bool Picked(Actor actor)
        {
            return actor.isFavorite() || PlayerControlled(actor) || SelectedUnit.isSelected(actor) ||
                ControllableUnit.isControllingUnit(actor) || MoveCamera.isCameraFollowingUnit(actor);
        }

        static bool Busy(Actor actor)
        {
            return actor.has_attack_target || actor.attackedBy != null ||
                actor.ai?.task?.in_combat == true || actor.isUnderDamageCooldown() ||
                (actor._aggression_targets != null && actor._aggression_targets.Count != 0) ||
                actor.under_forces || actor.is_unconscious || actor.is_ai_frozen || actor.is_inside_building ||
                actor.current_tile == null || actor.current_tile.isOnFire() || Picked(actor);
        }

        static bool StockReady(Mount m, double now)
        {
            return m.Issued && m.Owner == null && m.Alive && now - m.HitAt >= Rules.HurtTime &&
                Grounded(m.Horse) && !Busy(m.Horse);
        }

        static bool CanRetry(Mount m, Actor rider)
        {
            return m.FailedOwner != rider.id || Millis >= m.RetryAt;
        }

        // Keep the horse where it is. A different nearby soldier may requisition
        // it from the same realm. A recent failed pair cannot monopolise supply.
        static void ReturnStock(Mount m)
        {
            if (!m.Issued || m.Owner == null || !m.SameHorse) return;
            if (m.Riding) SetMounted(m, false);
            if (m.Horse.is_moving && m.FollowTarget != null && m.FollowTarget == m.Horse.tile_target)
                m.Horse.stopMovement();
            m.FailedOwner = m.OwnerId;
            m.RetryAt = Millis + RetryMs;
            m.HorseData.set(FailedOwnerKey, m.FailedOwner);
            m.HorseData.set(RetryMsKey, m.RetryAt);
            Unbind(m);
        }

        static bool CancelStrandedOrder(Mount m, double now, float squared)
        {
            if (!m.Issued) return false;
            var rider = m.Owner;
            var horse = m.Horse;
            // Do not take away a manually led, selected or engaged animal. A
            // rider in transit by ship cannot call the horse across open water.
            if (!Grounded(horse) || (!Grounded(rider) && !rider.is_inside_boat) ||
                now - m.HitAt < Rules.HurtTime || Busy(rider) || Busy(horse))
            {
                m.Reunion.Clear();
                return false;
            }
            bool island = !rider.is_inside_boat && horse.current_tile.isSameIsland(rider.current_tile);
            if (!m.Reunion.Expired(now, squared, island, m.Issued)) return false;
            ReturnStock(m);
            return true;
        }
    }
}

namespace CK3TabletopMod
{
    // A kingdom can already have installed a new king before Lord Mode has
    // processed the succession. Never spend the successor's purse in that gap.
    // These are command checks. Annual effects still run for every live realm.
    internal static class CK3CourtAuthority
    {
        internal static bool Live(Kingdom realm)
        {
            return World.world != null && World.world.kingdoms != null && realm != null &&
                realm.data != null && realm.id > 0 && realm.isAlive() && !realm.isRekt() &&
                realm.isCiv() && !realm.wild && World.world.kingdoms.get(realm.id) == realm;
        }

        internal static Actor Ruler(Kingdom realm)
        {
            if (!Live(realm) || World.world.units == null || !realm.hasKing()) return null;
            Actor king = realm.king;
            return king != null && king.data != null && king.id > 0 && king.isAlive() && !king.isRekt() &&
                king.kingdom == realm && World.world.units.get(king.id) == king ? king : null;
        }

        internal static bool MayRule(Kingdom realm)
        {
            return !CK3LordPlaySystem.IsActive ? Live(realm) : CanSign(realm, Ruler(realm));
        }

        // Callers rendering a court already have the registered monarch. A
        // second lookup for the same person must not substitute a new ruler.
        internal static bool CanSign(Kingdom realm, Actor registered)
        {
            if (!CK3LordPlaySystem.IsActive) return Live(realm);
            return registered != null && CK3LordPlaySystem.GetPlayerKingdom() == realm &&
                registered.id == CK3LordPlaySystem.PlayerActorId && registered == CK3LordPlaySystem.GetPlayerRuler();
        }
    }
}

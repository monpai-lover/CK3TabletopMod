using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // Membership in ActorManager, City and Kingdom is deferred by different
        // native containers. Reconcile the short interval without changing any
        // of their physical list sizes or flushing them during enumeration.
        struct Handoff
        {
            internal Actor Actor;
            internal Town Town;
            internal long Id;
            internal bool Incoming;
        }

        static readonly List<Handoff> transfers = new List<Handoff>();
        static readonly HashSet<long> changing = new HashSet<long>();
        static readonly Dictionary<long, double> visits = new Dictionary<long, double>();
        static readonly HashSet<long> hoverVisits = new HashSet<long>();
        static readonly JsonSerializerSettings snapshot = new JsonSerializerSettings
        {
            DefaultValueHandling = DefaultValueHandling.Ignore,
            NullValueHandling = NullValueHandling.Ignore
        };

        static long hovering = -1;
        static float hoveringSince;
        static Actor lastChoice;
        static int choiceFrame;
        internal static int Admissions { get; private set; }
        internal static int Returns { get; private set; }

        static void ClearTransfers()
        {
            transfers.Clear();
            changing.Clear();
            visits.Clear();
            hoverVisits.Clear();
            lastChoice = null;
            choiceFrame = -1;
            hovering = -1;
            Admissions = Returns = 0;
        }

        static void TrackTransfer(Actor actor, Town t, bool incoming)
        {
            transfers.Add(new Handoff { Actor = actor, Town = t, Id = actor.id, Incoming = incoming });
            nextPixels = 0;
        }

        internal static void FinishTransfers()
        {
            for (int i = transfers.Count - 1; i >= 0; i--)
            {
                var f = transfers[i];
                var a = f.Actor;
                if (a.data == null || a.id != f.Id || World.world.units._container.Contains(a, false) == f.Incoming)
                    transfers.RemoveAt(i);
            }
        }

        internal static int Pending(City city = null, Kingdom realm = null)
        {
            int delta = 0;
            for (int i = 0; i < transfers.Count; i++)
            {
                var f = transfers[i];
                if (city != null && f.Town.City != city || realm != null && f.Town.Realm != realm.id) continue;
                bool present = city != null ? city.units.Contains(f.Actor) :
                    realm != null ? realm.units.Contains(f.Actor) : World.world.units._container.Contains(f.Actor,false);
                if (present != f.Incoming) delta += f.Incoming ? 1 : -1;
            }
            return delta;
        }

        internal static void BeforeSaving()
        {
            if (Enabled)
            {
                ResidentVegetation.Flush();
                // A new weapon is immediately in the owner's slots and the
                // manager's hash set. Its serialized list otherwise lags
                // until the next simulation pass. Refresh dirty lists only,
                // without advancing the world or deleting any records.
                World.world.checkSimManagerLists();
            }
            if (transfers.Count > 0) World.world.units.checkContainer();
            if (Registered == 0) return;
            // Keep positions of residents on trips if the save is later opened
            // without this mod or with the toggle disabled.
            double now = World.world.getCurWorldTime();
            if (AutoScope.request && order.Count>=8 &&
                ResidentGrid.Unmodified(typeof(WorldTile),"get_Type") &&
                ResidentGrid.Unmodified(typeof(WorldTile),"isOnFire") &&
                ResidentGrid.Unmodified(typeof(MapBox),nameof(MapBox.GetTile)) &&
                IndependentStreets() &&
                ResidentDispatch.RunCapture(order.Count,i=>SaveWalkers(order[i],now),null))
            {
                ParallelPositions++;
                return;
            }
            foreach (var t in order) SaveWalkers(t,now);
        }

        internal static int ParallelPositions { get; private set; }

        // Each task writes positions in the original street order, inside a
        // single town's private register and address chains. During an
        // unfinished relocation use the serial path, as for manual saves.
        internal static int ParallelPositionChecks { get; private set; }

        static bool IndependentStreets()
        {
            // This pass reads handles only. Do not start a single position
            // update until all towns have passed. With custom dispatch or a
            // non-parallel game we use the ordinary ordered save path.
            int conflict=0;
            if (!ResidentDispatch.RunCapture(order.Count,i=>
            {
                var town=order[i];
                var trips=town.Streets;
                for (int j=0;j<trips.Count;j++)
                {
                    var person=trips[j].Person;
                    if (person.Index>=0 && person.Home!=town)
                    {
                        System.Threading.Interlocked.Exchange(ref conflict,1);
                        break;
                    }
                }
            },null)) return false;
            ParallelPositionChecks++;
            return conflict==0;
        }

        static void SaveWalkers(Town t,double now)
        {
            foreach (var trip in t.Streets)
                if (trip.Sample(now))
                    trip.Person.PositionAt(trip.Tile);
        }

        static bool Available(Resident r)
        {
            var w = World.world;
            if (r.Index < 0 || w.units.get(r.Data.id) != null || changing.Contains(r.Data.id) ||
                (!r.Home.Unsettled && (!r.Home.City.isAlive() || r.Home.City.kingdom == null)) ||
                AssetManager.actor_library.get(r.Data.asset_id) == null) return false;
            if (r.Data.saved_items != null)
                foreach (long id in r.Data.saved_items)
                {
                    var item = w.items.get(id);
                    if (item == null || item.shouldbe_removed || item.hasCity() || item.hasActor() ||
                        !equipment.Contains(id)) return false;
                }
            return true;
        }

        static Actor AdmitOne(Resident r, WorldTile tile, Vector2 position, double until)
        {
            var w = World.world;
            var t = r.Home;
            var a = r.Data;
            a.cityID = t.Unsettled ? -1 : t.City.id;
            a.civ_kingdom_id = t.Realm;
            a.x = tile.pos.x;
            a.y = tile.pos.y;
            var actor = w.units.loadObject(a);
            if (actor == null) { r.Address(); return null; }
            Remove(r);
            BindChildren(actor);
            TrackTransfer(actor, t, true);
            actor.current_position = position;
            actor.setupRandomDecisionCooldowns();
            if (a.homeBuildingID >= 0)
            {
                var home = w.buildings.get(a.homeBuildingID);
                if (home != null && home.isUsable() && home.city == actor.city && !home.isAbandoned())
                    actor.setHomeBuilding(home);
            }
            visits[a.id] = until;
            Admissions++;
            return actor;
        }

        static Actor Admit(Resident r, WorldTile tile, Vector2 position, double duration)
        {
            if (tile == null || !Available(r)) return null;
            var w = World.world;
            Resident partner;
            people.TryGetValue(r.Data.lover, out partner);
            if (partner == r || !partner.Empty && !Available(partner)) return null;
            long id = r.Data.id;
            if (!changing.Add(id)) return null;
            if (!partner.Empty) changing.Add(partner.Data.id);
            try
            {
                double until = w.getCurWorldTime() + duration;
                var actor = AdmitOne(r,tile,position,until);
                if (actor == null) return null;
                Actor spouse = null;
                if (!partner.Empty)
                {
                    var mateTile = w.GetTile(partner.Data.x, partner.Data.y) ?? partner.Home.City?.getTile() ?? tile;
                    spouse = AdmitOne(partner,mateTile,mateTile.pos,until);
                }
                else if (r.Data.lover >= 0) spouse = w.units.get(r.Data.lover);
                if (spouse != null && spouse.isAlive() && (!spouse.hasLover() || spouse.lover == actor))
                {
                    actor.setLover(spouse);
                    spouse.setLover(actor);
                }
                return actor;
            }
            finally
            {
                changing.Remove(id);
                if (!partner.Empty) changing.Remove(partner.Data.id);
            }
        }

        internal static Actor SelectAt(Vector2 point, Actor native, bool hover)
        {
            if (!Enabled || lastDraw < Time.frameCount - 2 || !MapBox.isRenderGameplay() ||
                HidePeople() || ControllableUnit.isControllingUnit()) return native;
            if (!hover && choiceFrame == Time.frameCount && lastChoice != null && lastChoice.isAlive() &&
                (lastChoice.current_position - point).sqrMagnitude < 2.25f) return lastChoice;

            float distance = native != null ? (native.current_position - point).sqrMagnitude : 2.25f;
            Trip best = null;
            for (int i = 0; i < visible.Count; i++)
            {
                var trip = visible[i];
                if (trip.Seen != lastDraw || trip.Person.Index < 0 || trip.Person.Journey != trip) continue;
                float d = (trip.Position - point).sqrMagnitude;
                if (d < distance && d <= 2.25f) { distance = d; best = trip; }
            }
            if (best == null) { hovering = -1; return native; }
            long id = best.Person.Id;
            if (hover)
            {
                if (!PlayerConfig.optionBoolEnabled("tooltip_units")) return native;
                if (hovering != id)
                {
                    hovering = id;
                    hoveringSince = Time.unscaledTime;
                    return native;
                }
                if (Time.unscaledTime - hoveringSince < .30f || hoverVisits.Count >= 12) return native;
            }
            Actor promoted = Admit(best.Person, best.Tile, best.Position, hover ? 6 : 24);
            if (promoted == null) return native;
            if (hover) hoverVisits.Add(id);
            lastChoice = promoted;
            choiceFrame = Time.frameCount;
            hovering = -1;
            return promoted;
        }

        static bool CanRest(Actor a, double now)
        {
            if(CK3Cavalry.ProtectFromCensus(a?.data))return false;
            if (a == null || a.data == null || !a.isAlive() || a.city == null || a.batch == null ||
                a.current_tile == null || a.current_tile.zone == null || !a.city.isAlive() ||
                a.city.isInDanger() || a.current_tile.isOnFire() || a.isFighting() || a.isInAir() ||
                a.has_attack_target || a.under_forces || a.isInMagnet() || a.is_inside_boat ||
                a.isKing() || a.isCityLeader() || a.isWarrior() || a.hasClan() || a.hasPlot() || a.hasArmy() ||
                a.hasAnyStatusEffectRaw() || a.isFavorite() || a.data.custom_name ||
                a.id == CK3LordPlaySystem.PlayerActorId || a.data.kills > 0 || a.data.level >= 5 ||
                SelectedUnit.isSelected(a) || MoveCamera.isCameraFollowingUnit(a) ||
                ControllableUnit.isControllingUnit(a) || UnitSelectionEffect.last_actor == a ||
                a.id == CK3SuccessionPatches.GetDesignatedHeirId(a.kingdom) || protectedIds.Contains(a.id) ||
                !a.inventory.isEmpty() || a.is_moving || a.is_visible && !a.is_inside_building ||
                !a.city.units.Contains(a) || a.current_tile.zone.city != a.city) return false;
            double until;
            if (visits.TryGetValue(a.id, out until) && now < until) return false;
            if (a.is_inside_building && (a.inside_building == null || a.inside_building.asset.housing_slots <= 0))
                return false;
            return true;
        }

        static ActorData Snapshot(Actor actor)
        {
            actor.getName();
            actor.prepareForSave();
            if (!CanStore(actor.data) || people.ContainsKey(actor.id)) return null;
            // The original data may be cleared or recycled by Actor.Dispose.
            // Do not leave the ledger pointing into the native object pool.
            // Avoid a pack/expand pair or a full JSON round trip when the
            // game's concrete data layout can be copied exactly.
            return ResidentSection.ForLedger(actor.data) ??
                Resident.CopyForLedger(actor.data,Get(actor.city)) ??
                JsonConvert.DeserializeObject<ActorData>(JsonConvert.SerializeObject(actor.data, snapshot), snapshot);
        }

        static void Retire(Actor actor, ActorData copy, Town town)
        {
            CK3KinRegister.BeforeRetire(actor);
            Add(town, copy);
            visits.Remove(copy.id);
            hoverVisits.Remove(copy.id);
            if (actor.hasEquipment())
                foreach (ActorEquipmentSlot slot in actor.equipment) slot.takeAwayItem();
            foreach (var parent in actor.getParents()) parent.decreaseChildren();
            actor.cancelAllBeh();
            if (actor.home_building != null) actor.home_building.residents.Remove(actor.id);
            actor.clearHomeBuilding();
            if (actor.hasFamily()) actor.setFamily(null);
            if (actor.hasLanguage()) actor.setLanguage(null);
            if (actor.hasReligion()) actor.setReligion(null);
            if (actor.hasCulture()) actor.setCulture(null);
            actor.setLover(null);
            actor.setCity(null);
            TrackTransfer(actor, town, false);
            actor.setAlive(false);
            World.world.units.scheduleDestroyOnPlay(actor);
            Returns++;
        }

        static bool TryRest(Actor actor, double now)
        {
            if (!CanRest(actor, now)) return false;
            var t = Get(actor.city);
            if (t == null || actor.city.units.Count <= t.Target + 1) return false;
            Actor spouse = actor.hasLover() ? actor.lover : null;
            if (spouse != null && (spouse == actor || spouse.city != actor.city || spouse.lover != actor ||
                !CanRest(spouse, now) || actor.city.units.Count <= t.Target + 2)) return false;
            var first = Snapshot(actor);
            if (first == null) return false;
            var second = spouse == null ? null : Snapshot(spouse);
            if (spouse != null && second == null) return false;
            Retire(actor, first, t);
            if (spouse != null) Retire(spouse, second, t);
            return true;
        }
    }

    [HarmonyPatch(typeof(MapBox), "updateDirtyMetaContainersAndCleanup")]
    internal static class ResidentTransfersFinished
    {
        static void Postfix() { if (ResidentWorld.Enabled) ResidentWorld.FinishTransfers(); }
    }

    // Only intercept explicit selection/inspection and the native hover query.
    // Pathfinding, combat and other cursor readers must not create entities.
    [HarmonyPatch]
    internal static class ResidentSelection
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PlayerControl),"checkClickTouchInspectSelect");
            yield return AccessTools.Method(typeof(PlayerControl),"getActorTargetNearCursor");
            yield return AccessTools.Method(typeof(ActionLibrary),"inspectUnit");
            yield return AccessTools.Method(typeof(ActionLibrary),"inspectUnitSelectedMeta");
            yield return AccessTools.Method(typeof(PowerLibrary),"fingerFlick");
            yield return AccessTools.Method(typeof(UnitSelectionEffect),"visibleCheck");
        }

        static Actor Select(MapBox world)
        {
            return ResidentWorld.SelectAt(world.getMousePos(), world.getActorNearCursor(), false);
        }

        static Actor Hover(MapBox world)
        {
            return ResidentWorld.SelectAt(world.getMousePos(), world.getActorNearCursor(), true);
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var source = AccessTools.Method(typeof(MapBox), "getActorNearCursor");
            var dest = AccessTools.Method(typeof(ResidentSelection),
                __originalMethod.DeclaringType == typeof(UnitSelectionEffect) ? nameof(Hover) : nameof(Select));
            foreach (var op in instructions)
            {
                if (op.Calls(source)) { op.opcode = OpCodes.Call; op.operand = dest; }
                yield return op;
            }
        }
    }
}

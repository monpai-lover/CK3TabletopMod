using System;
using System.Collections.Generic;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        // Losing the last city must not spawn tens of thousands of full actors
        // in a single simulation tick. A camp has no city or political owner.
        // Individuals age, consume nutrition, take damage and may resume native
        // life, but can neither use another city's stores nor give birth there.
        const int ScoutLimit = 96;
        static readonly List<Town> camps = new List<Town>();
        static double nextScout;

        static bool UnsettledCitizen(ActorData a)
        {
            if (a.cityID != -1 || a.civ_kingdom_id != -1 || a.homeBuildingID >= 0 ||
                a.id < 0 || a.health <= 0 || a.died_time > 0 || a.subspecies < 0 ||
                string.IsNullOrEmpty(a.asset_id) || Special(a)) return false;
            var w = World.world;
            var sub = w.subspecies.get(a.subspecies);
            var asset = AssetManager.actor_library.get(a.asset_id);
            return sub != null && sub.isSapient() && asset != null && !asset.is_boat &&
                !asset.skip_save && !asset.has_override_sprite && !asset.very_high_flyer &&
                w.GetTile(a.x,a.y) != null;
        }

        static Town NewCamp()
        {
            var group = new Town { Unsettled = true, Realm = -1, Stale = true };
            order.Add(group);
            camps.Add(group);
            return group;
        }

        static void Displace(Town t)
        {
            long former=t.Realm;
            string country=former>0?World.world.kingdoms?.get(former)?.name:null;
            int year=Date.getCurrentYear();
            Change(realms,t.Realm,-t.Count);
            t.Realm = -1;
            t.Unsettled = true;
            t.City = null;
            foreach (var trip in t.Streets)
                if (trip.Person.Journey == trip) trip.Person.Journey = null;
            // A household no longer has a valid building association. The
            // other records already have an independent physical location.
            for (int i = 0; i < t.Count; i++)
            {
                var r = t.Members[i];
                if(former>0)CK3KinRegister.LeftCountry(r.Id,former,country,year);
                if (r.House >= 0)
                {
                    Change(homes,r.House,-1);
                    r.House = -1;
                    r.Address();
                    t.Housed--;
                }
                // Only complete records own their political fields.
                var a = r.Full;
                if (a != null) a.cityID = a.civ_kingdom_id = -1;
            }
            t.SampledAt = -1;
            t.Stale = true;
            t.RefreshAfter = t.NextAlarm = 0;
            t.Fields.Clear();
            camps.Add(t);
        }

        static void ReviewCamp(Town t, double now)
        {
            if (t.Count == 0 || now < t.NextAlarm || now < nextScout) return;
            nextScout = now + .2;
            t.NextAlarm = now + .5;
            var w = World.world;
            var list = w.units.getSimpleList();
            int looking = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var actor = list[i];
                if (actor.city == null && actor.isAlive() && actor.isSapient() && !actor.asset.is_boat &&
                    ++looking >= ScoutLimit) return;
            }
            if (t.Review >= t.Count) t.Review = 0;
            var person = t.Members[t.Review++];
            var tile = HomeTile(person);
            if (tile != null) Admit(person,tile,tile.pos,15);
        }

        // Short return walks around actual surviving positions. Routes may
        // not cross water, blocked tiles or an established town's boundary.
        static void CampRoutes(Town t)
        {
            int used = 0;
            for (int i = 0; i < t.LayoutSize; i++)
            {
                var p = t.Members[(int)((long)i*t.Count/t.LayoutSize)];
                var start = HomeTile(p);
                if (!Walkable(start,null)) continue;
                var seed = p.Seed;
                WorldTile mid = null, end = null;
                foreach (var step in start.neighbours)
                {
                    if (!Walkable(step,null)) continue;
                    foreach (var next in step.neighbours)
                    {
                        if (next == start || !Walkable(next,null)) continue;
                        mid = step;
                        end = next;
                        if ((seed & 1) == 0) break;
                    }
                    if (end != null && (seed & 2) == 0) break;
                }
                if (end == null) continue;
                var path = buffers[3] != null && buffers[3].Count > 0 ? buffers[3].Pop() : new WorldTile[3];
                path[0] = start;
                path[1] = mid;
                path[2] = end;
                if (used == 0)
                {
                    t.MinX = t.MaxX = start.pos.x;
                    t.MinY = t.MaxY = start.pos.y;
                }
                t.MinX = Math.Min(t.MinX,start.pos.x-2);
                t.MinY = Math.Min(t.MinY,start.pos.y-2);
                t.MaxX = Math.Max(t.MaxX,start.pos.x+2);
                t.MaxY = Math.Max(t.MaxY,start.pos.y+2);
                if (used == t.Streets.Count) t.Streets.Add(new Trip());
                t.Streets[used++].Begin(p,path,seed);
            }
        }
    }
}

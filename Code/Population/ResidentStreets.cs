using System;
using System.Collections.Generic;
using UnityEngine;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        internal sealed partial class Town
        {
            internal readonly List<Trip> Streets = new List<Trip>();
            internal int LayoutSize;
            internal int BuildingCount;
            internal float MinX, MinY, MaxX, MaxY;
            internal bool Stale, Vacancies;
            internal double RefreshAfter;
        }

        internal sealed class Trip
        {
            internal Resident Person;
            internal WorldTile[] Path;
            internal float Speed, Offset, Lateral;
            internal ResidentMotion Motion;
            internal Vector2 Position { get { return Motion.Position; } }
            internal WorldTile Tile { get { return Motion.Tile; } }
            internal bool Moving { get { return Motion.Moving; } }
            internal float Facing { get { return Motion.Facing; } }
            internal bool Away;
            internal int Seen;
            internal Outfit Look;
            internal long ColorRealm;
            internal bool Young;
            internal Sprite Frame;
            internal Stamp LastStamp;

            internal void Begin(Resident r, WorldTile[] route, uint seed)
            {
                Person = r;
                Path = route;
                Speed = 1.1f + (seed & 127) * .009f;
                Offset = ((seed >> 9) & 4095) * .071f;
                Lateral = ((int)((seed >> 21) & 63) - 32) * .008f;
                Motion = new ResidentMotion { Facing=(seed & 1)==0 ? -1 : 1 };
                Seen = -1;
                Look = null;
                Frame = null;
                LastStamp = null;
                r.Journey = this;
            }

            internal bool ClearEdge()
            {
                return ClearEdgeAt(Motion.Edge);
            }

            internal bool ClearEdgeAt(int edge)
            {
                return ClearEdgeAt(edge,Person.Home.City);
            }

            internal bool ClearEdgeAt(int edge,City c)
            {
                return Walkable(Path[edge],c) && Walkable(Path[edge + 1],c);
            }

            internal bool OnStreet()
            {
                if (ClearEdge()) return true;
                Person.Home.Stale = true;
                return false;
            }

            // A shared route is indexed by world time, not the render frame
            // number. Trips do not advance while the game is paused. Indoor
            // hours and the return leg need no per-frame off-screen objects.
            internal bool Sample(double now, bool incident = false)
            {
                return Person.Index>=0 && SampleCurrent(now,incident);
            }

            internal bool SampleCurrent(double now, bool incident)
            {
                if(!Motion.Advance(Path.Length-1,now,Speed,Offset,out float k,out bool back))return false;
                if(!incident && !OnStreet())return false;
                Motion.Place(Path,k,back,Lateral);
                return true;
            }
        }

        // Reuse scratch memory for the breadth-first tree. All destinations
        // within one city share the same four-neighbour walkable street graph.
        static readonly List<WorldTile> queue = new List<WorldTile>(2048);
        // Zero means unvisited. Parent tile IDs are offset by one, with a
        // negative value reserved for the tree root.
        static int[] parents;
        static readonly List<WorldTile> doors = new List<WorldTile>();
        static readonly List<WorldTile> left = new List<WorldTile>();
        static readonly List<WorldTile> right = new List<WorldTile>();
        static int layoutCursor;
        static int layoutSerial, routeWait;
        static Town buildingRoutes;
        static int nextTile;
        static float leftBound, rightBound, bottomBound, topBound;
        // A route is private to a trip. Reuse only buffers released after
        // retiring the old layout. Exact lengths keep movement deterministic.
        static readonly Stack<WorldTile[]>[] buffers = new Stack<WorldTile[]>[256];
        static void ClearRoutes()
        {
            Array.Clear(buffers,0,buffers.Length);
            layoutSerial = routeWait = nextTile = 0;
            buildingRoutes = null;
        }

        static void Recycle(Trip trip)
        {
            var path = trip.Path;
            var pool = buffers[path.Length];
            if (pool == null) buffers[path.Length] = pool = new Stack<WorldTile[]>();
            if (pool.Count < 256) pool.Push(path);
            trip.Path = null;
            trip.Seen = -1;
        }

        static bool Walkable(WorldTile tile, City c)
        {
            if (tile == null || tile.zone == null || tile.zone.city != c) return false;
            var type = tile.Type;
            return type != null && type.ground && !type.block && !type.liquid && !type.lava &&
                !tile.isOnFire() && (tile.building == null || !tile.building.asset.city_building);
        }

        static uint Mix(long value)
        {
            unchecked
            {
                uint n = (uint)value ^ (uint)(value >> 32);
                n ^= n >> 16;
                n *= 0x7feb352d;
                n ^= n >> 15;
                n *= 0x846ca68b;
                return n ^ (n >> 16);
            }
        }

        static int StreetLimit(int count)
        {
            return Math.Min(count, Math.Min(768, 16 + (int)(4 * Math.Sqrt(count))));
        }

        static void Branch(WorldTile start, List<WorldTile> branch)
        {
            branch.Clear();
            while (start != null && branch.Count < 128)
            {
                branch.Add(start);
                int id = parents[start.tile_id];
                start = id > 0 ? World.world.tiles_list[id - 1] : null;
            }
        }

        static WorldTile[] RentRoute(int count)
        {
            var pool = buffers[count];
            return pool != null && pool.Count != 0 ? pool.Pop() : new WorldTile[count];
        }

        // The shared breadth-first tree proves reachability but using it for
        // every pair funnels unrelated trips through the centre of town.
        // Try a shortest four-neighbour walk inside its visited cells first.
        // The two choices both make progress, so no visited set or search per
        // pedestrian is needed. Fall back to the tree if a detour is needed.
        static WorldTile[] Shortcut(WorldTile home, WorldTile goal, uint seed)
        {
            int x = home.pos.x, y = home.pos.y;
            int gx = goal.pos.x, gy = goal.pos.y;
            int length = Math.Abs(gx-x) + Math.Abs(gy-y);
            if (length < 2 || length + 1 >= buffers.Length) return null;
            int dx = gx > x ? 1 : -1, dy = gy > y ? 1 : -1;
            bool horizontal = (seed & 64) != 0;
            int turn = 2 + (int)((seed >> 14) & 7);
            var world = World.world;
            left.Clear();
            left.Add(home);
            for (int i = 0; i < length; i++)
            {
                if (i == turn)
                {
                    horizontal = !horizontal;
                    seed = Mix(seed);
                    turn += 3 + (int)(seed & 7);
                }
                if (x == gx) horizontal = false;
                else if (y == gy) horizontal = true;
                // Each candidate lies inside the two valid endpoints.
                var next = horizontal ? world.GetTileSimple(x+dx,y) : world.GetTileSimple(x,y+dy);
                if (parents[next.tile_id] == 0)
                {
                    if (x == gx || y == gy) return null;
                    horizontal = !horizontal;
                    next = horizontal ? world.GetTileSimple(x+dx,y) : world.GetTileSimple(x,y+dy);
                    if (parents[next.tile_id] == 0) return null;
                }
                left.Add(next);
                x = next.pos.x;
                y = next.pos.y;
            }
            var path = RentRoute(left.Count);
            left.CopyTo(path);
            return path;
        }

        static WorldTile[] Route(WorldTile home, WorldTile goal)
        {
            Branch(home, left);
            Branch(goal, right);
            int l = left.Count - 1, r = right.Count - 1;
            if (left[l] != right[r]) return null;
            while (l > 0 && r > 0 && left[l - 1] == right[r - 1]) { l--; r--; }
            if (l + r < 2) return null;
            var path = RentRoute(l + r + 1);
            for (int i = 0; i <= l; i++) path[i] = left[i];
            for (int i = 0; i < r; i++) path[l + 1 + i] = right[r - 1 - i];
            return path;
        }

        // Keep the exact trip across a rebuild when the same citizen still
        // lives here, their front door has not moved and every step belongs
        // to the newly computed walkable component. No path is shared.
        static bool CanContinue(Town town, Trip trip)
        {
            var r = trip.Person;
            var route = trip.Path;
            if (r.Index < 0 || r.Home != town || r.Journey != trip ||
                route == null || route.Length < 3) return false;
            if (r.House >= 0)
            {
                var house = World.world.buildings.get(r.House);
                if (house != null && house.current_tile != null && house.door_tile != null &&
                    parents[house.door_tile.tile_id] != 0 && route[0] != house.door_tile) return false;
            }
            for (int i = 0; i < route.Length; i++)
                if (parents[route[i].tile_id] == 0) return false;
            return true;
        }

        // A smaller budget should retire unseen trips before a visible one.
        // The discarded tail doubles as a pool for the new assignments.
        static int RetainTrips(Town town, bool connected)
        {
            var streets = town.Streets;
            int keep = 0;
            if (connected)
            {
                int first = streets.Count > town.LayoutSize && lastDraw >= 0 ? 0 : 1;
                for (int pass = first; pass < 2 && keep < town.LayoutSize; pass++)
                    for (int i = keep; i < streets.Count && keep < town.LayoutSize; i++)
                    {
                        var trip = streets[i];
                        if (first == 0 && (trip.Seen == lastDraw) != (pass == 0)) continue;
                        if (!CanContinue(town,trip)) continue;
                        if (i != keep) { streets[i] = streets[keep]; streets[keep] = trip; }
                        keep++;
                    }
            }
            for (int i = keep; i < streets.Count; i++)
            {
                var old = streets[i];
                if (old.Person.Journey == old) old.Person.Journey = null;
                if (old.Person.Index >= 0 && old.Person.Home == town) old.Person.Pack();
                Recycle(old);
            }
            return keep;
        }

        static void Layout(Town town, double now)
        {
            if (buildingRoutes != null) buildingRoutes.Stale = true;
            buildingRoutes = null;
            bool connected = !town.Unsettled && PrepareRoutes(town);
            PublishRoutes(town,now,connected);
        }

        static void PublishRoutes(Town town, double now, bool connected)
        {
            town.Stale = !connected && !town.Unsettled;
            town.Vacancies = false;
            town.LayoutSize = StreetLimit(town.Count);
            town.RefreshAfter = now + 8;
            town.SampledAt = -1;
            try
            {
                int kept = RetainTrips(town,connected);
                if (town.Unsettled) CampRoutes(town);
                else if (connected && kept < town.LayoutSize) FillRoutes(town,kept);
            }
            finally
            {
                // All valid paths are a dense prefix, including on early exits.
                int n = town.Streets.Count;
                while (n > 0 && town.Streets[n-1].Path == null) n--;
                if (n < town.Streets.Count) town.Streets.RemoveRange(n,town.Streets.Count-n);
            }
        }

        static bool PrepareRoutes(Town town)
        {
            return StartRoutes(town) && ExpandRoutes(town,8192) && CompleteRoutes(town);
        }

        static bool StartRoutes(Town town)
        {
            var city = town.City;
            if (town.Count == 0 || city == null || !city.isAlive() || !city.hasZones()) return false;
            var bld = city.buildings;
            WorldTile start = city.getTile();
            if (!Walkable(start, city))
            {
                start = null;
                for (int i = 0; i < bld.Count; i++)
                {
                    var b = bld[i];
                    if (b.current_tile != null && Walkable(b.door_tile, city)) { start = b.door_tile; break; }
                }
                if (start == null)
                    foreach (var z in city.zones)
                    {
                        foreach (var tile in z.tiles)
                            if (Walkable(tile, city)) { start = tile; break; }
                        if (start != null) break;
                    }
            }
            if (start == null) return false;

            if (parents == null || parents.Length != World.world.tiles_list.Length)
                parents = new int[World.world.tiles_list.Length];
            else foreach (var visited in queue) parents[visited.tile_id] = 0;
            queue.Clear();
            doors.Clear();
            queue.Add(start);
            parents[start.tile_id] = -1;
            nextTile = 0;
            leftBound = rightBound = start.pos.x;
            bottomBound = topBound = start.pos.y;
            return true;
        }

        // Keep the old routes and culling bounds active until the replacement
        // is ready. Walking and hit testing still validate the actual tiles.
        static bool ExpandRoutes(Town town, int budget)
        {
            var city = town.City;
            int stop = nextTile+budget;
            while (nextTile < queue.Count && queue.Count < 8192 && nextTile < stop)
            {
                var tile = queue[nextTile++];
                if (tile.pos.x < leftBound) leftBound = tile.pos.x;
                if (tile.pos.x > rightBound) rightBound = tile.pos.x;
                if (tile.pos.y < bottomBound) bottomBound = tile.pos.y;
                if (tile.pos.y > topBound) topBound = tile.pos.y;
                foreach (var next in tile.neighbours)
                {
                    if (next == null || parents[next.tile_id] != 0 || !Walkable(next, city)) continue;
                    parents[next.tile_id] = tile.tile_id + 1;
                    queue.Add(next);
                }
            }
            return nextTile >= queue.Count || queue.Count >= 8192;
        }

        static bool CompleteRoutes(Town town)
        {
            if (queue.Count < 3 || !Walkable(queue[0],town.City)) return false;
            var bld = town.City.buildings;
            town.BuildingCount = bld.Count;
            town.MinX = leftBound; town.MinY = bottomBound;
            town.MaxX = rightBound; town.MaxY = topBound;
            for (int i = 0; i < bld.Count; i++)
            {
                var b = bld[i];
                if (b.current_tile != null && b.door_tile != null && b.isUsable() && parents[b.door_tile.tile_id] != 0)
                    doors.Add(b.door_tile);
            }
            if (doors.Count < 3) doors.AddRange(queue);
            return true;
        }

        static void FillRoutes(Town town, int used)
        {
            int offset = (int)(Mix(town.City.id) % (uint)town.Count);
            for (int i = 0; i < town.LayoutSize && used < town.LayoutSize; i++)
            {
                // A permutation of indexes without replacement, even when a
                // settlement is small enough to put every member on a route.
                var person = town.Members[(offset + (int)((long)i * town.Count / town.LayoutSize)) % town.Count];
                if (person.Journey != null) continue;
                var seed = person.Seed;
                WorldTile home = doors[(int)(seed % (uint)doors.Count)];
                if (person.House >= 0)
                {
                    var b = World.world.buildings.get(person.House);
                    if (b != null && b.current_tile != null && b.door_tile != null && parents[b.door_tile.tile_id] != 0)
                        home = b.door_tile;
                }
                // Mix local door-to-door traffic with public spaces.
                var goals = (seed & 4) == 0 ? queue : doors;
                WorldTile goal = goals[(int)((seed >> 10) % (uint)goals.Count)];
                var path = Shortcut(home,goal,seed);
                if (path == null)
                {
                    // The last approach to a door can be blocked from one
                    // side. A reverse walk chooses the other approach first.
                    path = Shortcut(goal,home,seed ^ 0xa7154839u);
                    if (path != null) Array.Reverse(path);
                    else
                    {
                        // Only the starting door belongs to this citizen. When
                        // the random destination requires a substantial detour,
                        // try two other local stops before using the town tree.
                        // This distributes traffic instead of routing almost
                        // everyone back through the same central junction.
                        uint next = Mix(seed ^ 0x34fae721u);
                        var stop = doors[(int)(next % (uint)doors.Count)];
                        path = Shortcut(home,stop,next);
                        if (path == null)
                        {
                            next = Mix(next);
                            stop = queue[(int)(next % (uint)queue.Count)];
                            path = Shortcut(home,stop,next) ?? Route(home,goal) ??
                                Route(home,queue[(int)((seed >> 3) % (uint)queue.Count)]);
                        }
                    }
                }
                if (path == null) continue;
                if (used == town.Streets.Count) town.Streets.Add(new Trip());
                town.Streets[used++].Begin(person,path,seed);
            }
        }

        internal static void PrepareStreets()
        {
            if (!Enabled) return;
            double now = World.world.getCurWorldTime();
            // Build common variants before the first visible frame so a fast
            // pan does not dirty and re-upload the whole sprite atlas.
            outfitBudget = MaxOutfits;
            foreach (var town in order)
            {
                Layout(town, now);
                if (town.Unsettled || town.City.kingdom != null)
                    foreach (var trip in town.Streets) Dress(trip);
            }
        }

        static void MaintainStreets(double now)
        {
            if (order.Count == 0 || layoutSerial == Time.frameCount) return;
            layoutSerial = Time.frameCount;
            if (buildingRoutes != null)
            {
                var current = buildingRoutes;
                if (current.Count == 0 || current.Unsettled || current.City == null ||
                    !current.City.isAlive() || !current.City.hasZones())
                {
                    buildingRoutes = null;
                    return;
                }
                if (ResidentSchedule.Spatial || !ExpandRoutes(current,768)) return;
                if (!ResidentSchedule.Take(ref routeWait,3)) return;
                buildingRoutes = null;
                PublishRoutes(current,now,CompleteRoutes(current));
                return;
            }
            if (layoutCursor >= order.Count) layoutCursor = 0;
            var t = order[layoutCursor++];
            if (t.Unsettled)
            {
                if (t.Count > 0 && now >= t.RefreshAfter &&
                    (t.Stale || t.Vacancies || t.Streets.Count == 0 || Math.Abs(t.LayoutSize-StreetLimit(t.Count))>=3))
                {
                    if (!ResidentSchedule.Take(ref routeWait,4)) { layoutCursor--; return; }
                    Layout(t,now);
                }
                return;
            }
            if (t.City == null || !t.City.isAlive() || now < t.RefreshAfter) return;
            if (t.Stale || Math.Abs(t.BuildingCount - t.City.buildings.Count) > 3 ||
                Math.Abs(t.LayoutSize - StreetLimit(t.Count)) >= 3 || t.Streets.Count == 0)
            {
                if (!ResidentSchedule.Take(ref routeWait,4)) { layoutCursor--; return; }
                if (Registered >= 100000 && t.Count > 0 && StartRoutes(t))
                {
                    buildingRoutes = t;
                    ExpandRoutes(t,768);
                }
                else Layout(t,now);
                return;
            }
            if (!t.Vacancies || t.Count == 0) return;
            t.Vacancies = false;
            t.RefreshAfter = now + 3;
            // Replace a departed walker on a still-valid route. Rebuilding
            // all routes on every birth, death or click causes visible jumps.
            int cursor = (int)(Mix(t.City.id + (long)now) % (uint)t.Count);
            int tries = t.Count;
            foreach (var trip in t.Streets)
            {
                if (trip.Person.Index >= 0) continue;
                while (tries-- > 0)
                {
                    if (cursor >= t.Count) cursor = 0;
                    var person = t.Members[cursor++];
                    if (person.Journey != null) continue;
                    trip.Person = person;
                    person.Journey = trip;
                    t.SampledAt = -1;
                    trip.Seen = -1;
                    trip.Look = null;
                    break;
                }
            }
        }
    }
}

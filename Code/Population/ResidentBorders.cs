using System;
using System.Collections.Generic;
using HarmonyLib;

namespace CK3TabletopMod
{
    // Several loyalty checks may ask the same kingdom for its adjacency
    // graph during a tick. Reuse a city's ordered sets only if *every* input
    // city, realm and output still agrees, including changes within the tick.
    [HarmonyPatch(typeof(City),nameof(City.recalculateNeighbourCities))]
    internal static class ResidentBorders
    {
        // Keep the original ordered check if this CLR does not expose a
        // usable change stamp. A remove may leave the stamp alone on some
        // runtimes; the count still changes, and a new add must bump it.
        internal struct Stamp<T> where T:class
        {
            static readonly Func<HashSet<T>,int> Version=Resolve();
            HashSet<T> source;
            int revision,size;

            static Func<HashSet<T>,int> Resolve()
            {
                try
                {
                    const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.NonPublic |
                        System.Reflection.BindingFlags.Instance;
                    var type=typeof(HashSet<T>);
                    var field=type.GetField("_version",flags) ?? type.GetField("m_version",flags);
                    if(field==null || field.FieldType!=typeof(int))return null;
                    var set=System.Linq.Expressions.Expression.Parameter(type,"set");
                    var read=System.Linq.Expressions.Expression.Lambda<Func<HashSet<T>,int>>(
                        System.Linq.Expressions.Expression.Field(set,field),set).Compile();
                    var test=new HashSet<T>();
                    int a=read(test);
                    test.Add(null);
                    int b=read(test);
                    test.Remove(null);
                    int c=read(test);
                    test.Add(null);
                    int d=read(test);
                    test.Clear();
                    test.Add(null);
                    return a!=b && b!=d && c!=d && d!=read(test) ? read : null;
                }
                catch(Exception) { return null; }
            }

            internal static bool Available { get { return Version!=null; } }

            internal readonly bool Matches(HashSet<T> set)
            {
                return Version!=null && ReferenceEquals(source,set) && set.Count==size && Version(set)==revision;
            }

            internal void Remember(HashSet<T> set)
            {
                if(Version==null)return;
                source=set;
                size=set.Count;
                revision=Version(set);
            }

            internal bool Same(List<T> prior,HashSet<T> set)
            {
                if(set.Count!=prior.Count)return false;
                if(Matches(set))return true;
                if(!Border.Same(prior,set))return false;
                Remember(set);
                return true;
            }
        }

        sealed class Border
        {
            internal readonly ResidentDistanceOrder Distances=new ResidentDistanceOrder();
            internal City[] Neighbours = Array.Empty<City>();
            TileZone[] sites=Array.Empty<TileZone>();
            Stamp<TileZone> edgeStamp;
            Stamp<City> allStamp,localStamp;
            Stamp<Kingdom> foreignStamp;
            internal int Count = -1;
            internal Kingdom Realm;
            internal readonly List<City> All = new List<City>();
            internal readonly List<City> Local = new List<City>();
            internal readonly List<Kingdom> Foreign = new List<Kingdom>();
            internal readonly List<Kingdom> Owners = new List<Kingdom>();

            internal Perimeter.Edges Ring;
            internal static bool Same<T>(List<T> expected,HashSet<T> actual) where T:class
            {
                if (expected.Count != actual.Count) return false;
                int i=0;
                foreach (var entry in actual)
                    if (!ReferenceEquals(expected[i++],entry)) return false;
                return true;
            }

            internal bool Matches(City city)
            {
                var edges = city.neighbour_zones;
                if (Count != edges.Count || city.kingdom != Realm) return false;
                // A saved set order can only save the enumeration. Ownership
                // of every edge and city remains a live input on every call.
                if(edgeStamp.Matches(edges))
                {
                    for(int i=0;i<Count;i++)
                        if(sites[i].city!=Neighbours[i])return false;
                }
                else
                {
                    int n=0;
                    foreach(var edge in edges)
                    {
                        if(edge.city!=Neighbours[n])return false;
                        sites[n++]=edge;
                    }
                    edgeStamp.Remember(edges);
                }
                for (int i=0; i<All.Count; i++)
                    if (All[i].kingdom != Owners[i]) return false;
                return allStamp.Same(All,city.neighbours_cities) && localStamp.Same(Local,city.neighbours_cities_kingdom) &&
                    foreignStamp.Same(Foreign,city.neighbours_kingdoms);
            }

            internal void Rebuild(City city)
            {
                var edges = city.neighbour_zones;
                if (Neighbours.Length < edges.Count) Neighbours = new City[Math.Max(edges.Count,Neighbours.Length*2)];
                else if (Count > edges.Count)
                {
                    Array.Clear(Neighbours,edges.Count,Count-edges.Count);
                    Array.Clear(sites,edges.Count,Count-edges.Count);
                }
                if(sites.Length<Neighbours.Length)sites=new TileZone[Neighbours.Length];
                Count = -1;
                All.Clear();
                Local.Clear();
                Owners.Clear();
                Foreign.Clear();
                Realm = city.kingdom;
                city.neighbours_cities.Clear();
                city.neighbours_cities_kingdom.Clear();
                city.neighbours_kingdoms.Clear();
                int slot = 0;
                foreach (var edge in edges)
                {
                    var other = edge.city;
                    sites[slot]=edge;
                    Neighbours[slot++] = other;
                    if (other == null || other == city || !city.neighbours_cities.Add(other)) continue;
                    All.Add(other);
                    Owners.Add(other.kingdom);
                    if (other.kingdom == Realm)
                    {
                        if (city.neighbours_cities_kingdom.Add(other)) Local.Add(other);
                    }
                    else if (city.neighbours_kingdoms.Add(other.kingdom)) Foreign.Add(other.kingdom);
                }
                edgeStamp.Remember(edges);
                allStamp.Remember(city.neighbours_cities);
                localStamp.Remember(city.neighbours_cities_kingdom);
                foreignStamp.Remember(city.neighbours_kingdoms);
                Count = slot;
            }
        }

        static readonly Dictionary<City,Border> borders = new Dictionary<City, Border>();
        internal static int Hits { get; private set; }
        internal static int Builds { get; private set; }
        static bool? available;
        static int owner;

        internal static void Clear()
        {
            owner = Environment.CurrentManagedThreadId;
            borders.Clear();
            available = null;
            Hits = Builds = 0;
            Links.Clear();
            Perimeter.Reset();
            Distances.Reset();
        }

        internal static bool Prefix(City __instance)
        {
            if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive ||
                owner != Environment.CurrentManagedThreadId) return true;
            if (!available.HasValue)
                available = ResidentGrid.Unmodified(typeof(City),nameof(City.recalculateNeighbourCities));
            if (!available.Value) return true;
            var prior=ForCity(__instance);
            if (prior.Matches(__instance)) Hits++;
            else
            {
                prior.Rebuild(__instance);
                Builds++;
            }
            return false;
        }

        static Border ForCity(City __instance)
        {
            if (!borders.TryGetValue(__instance,out var prior))
            {
                if (borders.Count >= 16384) borders.Clear();
                borders.Add(__instance,prior = new Border());
            }
            return prior;
        }

        // The game asks for both border sets after every population/status
        // change. The ordered crossings are much cheaper to compare than
        // hashing both ends of every edge again. Read live ownership, not a
        // timer or a city revision: another mod can edit a neighbour directly.
        [HarmonyPatch(typeof(City),nameof(City.recalculateNeighbourZones))]
        internal static class Perimeter
        {
            internal sealed class Edges
            {
                struct Pair { internal TileZone From,To; }
                Pair[] pairs=Array.Empty<Pair>();
                int count=-1;
                Stamp<TileZone> inside,outside;
                readonly List<TileZone> inner=new List<TileZone>();
                readonly List<TileZone> outer=new List<TileZone>();

                internal bool Refresh(City city)
                {
                    var source=city.zones;
                    int n=0;
                    bool changed=false;
                    for(int z=0;z<source.Count;z++)
                    {
                        var here=source[z];
                        var around=here.neighbours_all;
                        for(int k=0;k<around.Length;k++)
                        {
                            var there=around[k];
                            if(there.city==city) continue;
                            if(n>=pairs.Length) Array.Resize(ref pairs,Math.Max(32,n*2));
                            ref var pair=ref pairs[n++];
                            if(pair.From==here && pair.To==there) continue;
                            pair.From=here;
                            pair.To=there;
                            changed=true;
                        }
                    }
                    if(!changed && n==count && inside.Same(inner,city.border_zones) &&
                        outside.Same(outer,city.neighbour_zones)) return true;
                    if(count>n)Array.Clear(pairs,n,count-n);
                    count=n;
                    inner.Clear();
                    outer.Clear();
                    city.border_zones.Clear();
                    city.neighbour_zones.Clear();
                    TileZone prior=null;
                    for(int i=0;i<n;i++)
                    {
                        ref var pair=ref pairs[i];
                        if(pair.From!=prior && city.border_zones.Add(pair.From)) inner.Add(pair.From);
                        prior=pair.From;
                        if(city.neighbour_zones.Add(pair.To)) outer.Add(pair.To);
                    }
                    inside.Remember(city.border_zones);
                    outside.Remember(city.neighbour_zones);
                    return false;
                }
            }

            static bool? supported;
            internal static int Hits { get; private set; }
            internal static int Changes { get; private set; }
            internal static void Reset() { supported=null; Hits=Changes=0; }
            internal static bool Prefix(City __instance)
            {
                if(!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive ||
                    owner!=Environment.CurrentManagedThreadId || __instance.zones.Count<8) return true;
                if(!supported.HasValue) supported=ResidentGrid.Unmodified(typeof(City),nameof(City.recalculateNeighbourZones));
                if(!supported.Value)return true;
                var border=ForCity(__instance);
                if(border.Ring==null)border.Ring=new Edges();
                if(border.Ring.Refresh(__instance))Hits++;
                else Changes++;
                return false;
            }
        }

        [HarmonyPatch(typeof(City),"sortZonesByDistanceToCenter")]
        internal static class Distances
        {
            static bool? eligible;
            internal static int Reused { get; private set; }

            internal static void Reset() { eligible=null; Reused=0; }
            static bool Prefix(City __instance)
            {
                if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive ||
                    owner!=Environment.CurrentManagedThreadId || __instance.zones.Count<12)
                    return true;
                if(!eligible.HasValue)
                    eligible=ResidentGrid.Unmodified(typeof(City),"sortZonesByDistanceToCenter") &&
                        ResidentGrid.Unmodified(typeof(Toolbox),nameof(Toolbox.SquaredDistVec2));
                if(!eligible.Value) return true;
                var tile=__instance.getTile();
                if(tile!=null && ForCity(__instance).Distances.Sort(__instance.zones,tile.pos.x,tile.pos.y))
                    Reused++;
                return false;
            }
        }

        // The native walk keeps all previous waves and scans them again.
        // Start with the capital's outgoing edges. Visiting the capital
        // itself counts only if there is a return path, as in the game.
        [HarmonyPatch(typeof(City),nameof(City.isConnectedToCapital))]
        internal static class Links
        {
            static readonly HashSet<City> added=new HashSet<City>();
            static readonly List<City> queue=new List<City>();
            static bool? enabled;
            internal static int Searches { get; private set; }

            internal static void Clear()
            {
                enabled=null;
                Searches=0;
                added.Clear();
                queue.Clear();
            }

            internal static bool Walk(City capital,City target)
            {
                queue.Add(capital);
                int start=0;
                try
                {
                    for(int distance=1;distance<=31 && start<queue.Count;distance++)
                    {
                        int end=queue.Count;
                        for(;start<end;start++)
                        {
                            foreach(var other in queue[start].neighbours_cities_kingdom)
                            {
                                if(other==target)return true;
                                if(distance<31 && added.Add(other))queue.Add(other);
                            }
                        }
                    }
                    return false;
                }
                finally
                {
                    added.Clear();
                    queue.Clear();
                }
            }

            internal static bool Prefix(City __instance,ref bool __result)
            {
                if (!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive ||
                    owner!=Environment.CurrentManagedThreadId || queue.Count!=0) return true;
                if(!enabled.HasValue)
                    enabled=ResidentGrid.Unmodified(typeof(City),nameof(City.isConnectedToCapital)) &&
                        ResidentGrid.Unmodified(typeof(Kingdom),nameof(Kingdom.calculateNeighbourCities)) &&
                        ResidentGrid.Unmodified(typeof(City),nameof(City.recalculateNeighbourCities));
                if(!enabled.Value)return true;
                if(!__instance.kingdom.hasCapital())
                {
                    __result=false;
                    return false;
                }
                __instance.recalculateNeighbourCities();
                if(__instance.neighbours_cities_kingdom.Contains(__instance))
                {
                    __result=true;
                    return false;
                }
                __instance.kingdom.calculateNeighbourCities();
                Searches++;
                __result=Walk(__instance.kingdom.capital,__instance);
                return false;
            }
        }

        [HarmonyPatch(typeof(City),nameof(City.Dispose))]
        internal static class Retired
        {
            static void Prefix(City __instance)
            {
                if (owner == Environment.CurrentManagedThreadId) borders.Remove(__instance);
            }
        }
    }
}

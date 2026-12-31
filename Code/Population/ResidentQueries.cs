using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    // Avoid temporary enumerators in the stock hot loops. Never expose
    // a reusable cursor from a game API. Only rewrite foreach expressions
    // that acquire, consume and dispose it inside the same method.
    internal static class ResidentQueries
    {
        static bool setup;
        internal static bool Ready { get { return setup && ResidentWorld.Enabled &&
            !Config.worldLoading && !CK3NativeEngine.IsActive; } }

        internal static bool Local(Type type,string name)
        {
            bool seen=false;
            foreach(var m in AccessTools.GetDeclaredMethods(type))
            {
                if(m.Name!=name) continue;
                seen=true;
                var patches=Harmony.GetPatchInfo(m);
                if(patches!=null)
                    foreach(string owner in patches.Owners)
                        if(owner!=Main.ModGuid) return false;
            }
            return seen;
        }

        static bool priority,food;
        internal static int Resets { get; private set; }
        internal static long Choices { get; private set; }
        internal static void Clear()
        {
            setup=priority=food=Cursors=false;
            Resets=0;
            Choices=0;
        }

        [HarmonyPatch(typeof(UtilityBasedDecisionSystem),"clearPriorityArray")]
        internal static class UsedLayers
        {
            static bool Prefix(UtilityBasedDecisionSystem __instance)
            {
                if(!priority || !Ready) return true;
                int n=ResidentDecisionBuffers.Reset(__instance._priority_array,__instance._priority_array_counters);
                if(n<0) return true;
                Resets++;
                Choices+=n;
                return false;
            }
        }

        internal static void Begin()
        {
            priority=Local(typeof(UtilityBasedDecisionSystem),"clearPriorityArray") &&
                Local(typeof(UtilityBasedDecisionSystem),"registerDecisionArrayGameplay") &&
                Local(typeof(UtilityBasedDecisionSystem),"clear") &&
                Local(typeof(UtilityBasedDecisionSystem),"useOn") &&
                Local(typeof(ArrayExtensions),"Clear");
            food=Local(typeof(CityResources),"getAvailableFoodAsset") &&
                Local(typeof(CityResources),nameof(CityResources.foodSorter));
            ResidentActorStats.Begin();
            Cursors=PlainCursors();
            ResidentUnitLoop.Setup();
            setup=Local(typeof(Kingdom),"getCities") && Local(typeof(ActorEquipment),"GetEnumerator") &&
                Local(typeof(WarManager),"hasWars") && Local(typeof(WarManager),"getWars") &&
                Local(typeof(CoreSystemManager<War,WarData>),"GetEnumerator") &&
                Local(typeof(EnemyFinderData),"addEnemyList");
        }

        sealed class Slots : IEnumerator<ActorEquipmentSlot>
        {
            [ThreadStatic] static Slots free;
            Dictionary<EquipmentType,ActorEquipmentSlot>.ValueCollection.Enumerator values;
            internal static Slots Open(ActorEquipment items)
            {
                var c=free ?? new Slots();
                free=null;
                c.values=items._dictionary.Values.GetEnumerator();
                return c;
            }
            public bool MoveNext()
            {
                while(values.MoveNext())
                    if(!values.Current.isEmpty()) return true;
                return false;
            }
            public ActorEquipmentSlot Current { get { return values.Current; } }
            object IEnumerator.Current { get { return Current; } }
            public void Reset() { throw new NotSupportedException(); }
            public void Dispose()
            {
                values.Dispose();
                values=default;
                free=this;
            }
        }

        internal static IEnumerator<ActorEquipmentSlot> Gear(ActorEquipment equipment)
        {
            if (!Ready) return equipment.GetEnumerator();
            return Slots.Open(equipment);
        }

        sealed class Neighbors : IEnumerator<City>
        {
            [ThreadStatic] static Neighbors free;
            List<City>.Enumerator cities;
            internal static Neighbors Open(List<City> values)
            {
                var c=free ?? new Neighbors();
                free=null;
                c.cities=values.GetEnumerator();
                return c;
            }
            public bool MoveNext()
            {
                while(cities.MoveNext())
                    if(!cities.Current.isRekt())return true;
                return false;
            }
            public City Current { get { return cities.Current; } }
            object IEnumerator.Current { get { return Current; } }
            public void Reset() { throw new NotSupportedException(); }
            public void Dispose()
            {
                cities.Dispose();
                cities=default;
                free=this;
            }
        }

        internal static IEnumerator<City> Cities(MetaObject<KingdomData> owner)
        {
            if (!Ready || owner.GetType()!=typeof(Kingdom) || World.world.kingdoms.hasDirtyCities())
                return owner.getCities().GetEnumerator();
            return Neighbors.Open(((Kingdom)owner).cities);
        }

        // Keep the exact HashSet iteration order and version checks of five
        // known game loops. This also retains effects, actions and decisions
        // in their original order, including exceptions thrown by their code.
        internal static bool Cursors { get; private set; }

        static bool PlainCursors()
        {
            return Local(typeof(CoreSystemManager<City,CityData>),"GetEnumerator") &&
                   Local(typeof(CoreSystemManager<Kingdom,KingdomData>),"GetEnumerator") &&
                   Local(typeof(ObjectContainer<WorldTile>),"GetEnumerator") &&
                   Local(typeof(Actor),"addSpecialEffectAugmentations") &&
                   Local(typeof(CityBehCheckFarms),"behCheckWheat") &&
                   Local(typeof(WarManager),"getEnemiesOf") &&
                   Local(typeof(CityManager),"update") && Local(typeof(KingdomManager),"update");
        }

        internal static IEnumerator<BaseAugmentationAsset> Traits(IEnumerable<BaseAugmentationAsset> entries)
        {
            if (Cursors && Ready && entries is HashSet<ActorTrait> traits &&
                traits.GetType()==typeof(HashSet<ActorTrait>)) return ResidentCursor<ActorTrait>.Open(traits);
            return entries.GetEnumerator();
        }

        internal static IEnumerator<WorldTile> Fields(ObjectContainer<WorldTile> fields)
        {
            if(Cursors && Ready) return ResidentCursor<WorldTile>.Open(fields._hashSet);
            return fields.GetEnumerator();
        }

        internal static IEnumerator<Kingdom> Realms(CoreSystemManager<Kingdom,KingdomData> manager)
        {
            if(Cursors && Ready) return ResidentCursor<Kingdom>.Open(manager._hashset);
            return manager.GetEnumerator();
        }

        internal static IEnumerator<City> Towns(CoreSystemManager<City,CityData> manager)
        {
            if(Cursors && Ready) return ResidentCursor<City>.Open(manager._hashset);
            return manager.GetEnumerator();
        }

        [HarmonyPatch]
        internal static class SetWalks
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                yield return AccessTools.DeclaredMethod(typeof(Actor),"addSpecialEffectAugmentations");
                yield return AccessTools.DeclaredMethod(typeof(CityBehCheckFarms),"behCheckWheat");
                yield return AccessTools.DeclaredMethod(typeof(WarManager),"getEnemiesOf");
                yield return AccessTools.DeclaredMethod(typeof(CityManager),"update");
                yield return AccessTools.DeclaredMethod(typeof(KingdomManager),"update");
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code=new List<CodeInstruction>(instructions);
                var dispose=AccessTools.Method(typeof(IDisposable),"Dispose");
                if(code.FindAll(op=>op.Calls(dispose)).Count!=1) return code;
                var methods=new[]{nameof(Traits),nameof(Fields),nameof(Realms),nameof(Towns)};
                foreach(string method in methods)
                {
                    var replacement=AccessTools.Method(typeof(ResidentQueries),method);
                    var original=AccessTools.Method(replacement.GetParameters()[0].ParameterType,"GetEnumerator");
                    if(original==null || original.ReturnType!=replacement.ReturnType) continue;
                    int idx=code.FindIndex(op=>op.Calls(original));
                    if(idx<0 || idx!=code.FindLastIndex(op=>op.Calls(original)))continue;
                    code[idx].opcode=OpCodes.Call;
                    code[idx].operand=replacement;
                    break;
                }
                return code;
            }
        }

        [HarmonyPatch]
        internal static class Loops
        {
            static IEnumerable<MethodBase> TargetMethods()
            {
                foreach(var name in new[]{"updateStats","recalcSpells"})
                    yield return AccessTools.DeclaredMethod(typeof(Actor),name);
                foreach(var name in new[]{"countZones","countTotalWarriors","hasCities","calculateNeighbourCities"})
                    yield return AccessTools.DeclaredMethod(typeof(Kingdom),name);
            }

            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code=new List<CodeInstruction>(instructions);
                var gear=AccessTools.Method(typeof(ActorEquipment),"GetEnumerator");
                var towns=AccessTools.Method(typeof(MetaObject<KingdomData>),"getCities");
                var open=AccessTools.Method(typeof(IEnumerable<City>),"GetEnumerator");
                for(int i=0;i<code.Count;i++)
                {
                    if(code[i].Calls(gear))
                    {
                        code[i].opcode=OpCodes.Call;
                        code[i].operand=AccessTools.Method(typeof(ResidentQueries),nameof(Gear));
                    }
                    else if(code[i].Calls(towns) && i+1<code.Count && code[i+1].Calls(open) &&
                        code[i+1].labels.Count==0 && code[i+1].blocks.Count==0)
                    {
                        code[i].opcode=OpCodes.Call;
                        code[i].operand=AccessTools.Method(typeof(ResidentQueries),nameof(Cities));
                        code[i+1].opcode=OpCodes.Nop;
                        code[i+1].operand=null;
                    }
                }
                return code;
            }
        }

        [HarmonyPatch(typeof(WarManager),"hasWars",new[]{typeof(Kingdom)})]
        internal static class HasWars
        {
            static bool Prefix(WarManager __instance,Kingdom pKingdom,ref bool __result)
            {
                if(!Ready) return true;
                __result=false;
                foreach(var war in __instance._hashset)
                    if(!war.hasEnded() && war.hasKingdom(pKingdom)) { __result=true; break; }
                return false;
            }
        }

        // AddRange takes IEnumerable<BaseSimObject>. A List<Actor> or
        // List<Building> cannot use the direct ICollection<T> copy there.
        static bool Append<T>(List<BaseSimObject> target,List<T> source) where T:BaseSimObject
        {
            if (!Ready || source==null) return true;
            int n=source.Count;
            for(int i=0;i<n;i++)target.Add(source[i]);
            return false;
        }

        [HarmonyPatch(typeof(EnemyFinderData),"addEnemyList",new[]{typeof(List<Actor>)})]
        internal static class Units
        {
            static bool Prefix(EnemyFinderData __instance,List<Actor> pList) { return Append(__instance.list,pList); }
        }

        [HarmonyPatch(typeof(EnemyFinderData),"addEnemyList",new[]{typeof(List<Building>)})]
        internal static class Structures
        {
            static bool Prefix(EnemyFinderData __instance,List<Building> pList) { return Append(__instance.list,pList); }
        }

        // Each request used to allocate a comparison delegate just before
        // sorting. Run the very same List.Sort overload and the stockpile's
        // own comparison. Keep ties and mutations visible to all callers.
        [HarmonyPatch(typeof(CityResources),"getAvailableFoodAsset")]
        internal static class FoodOrder
        {
            [ThreadStatic] static CityResources source;
            static readonly Comparison<CityStorageSlot> order=Compare;
            internal static int Count { get; private set; }
            static int Compare(CityStorageSlot x,CityStorageSlot y)
            {
                return source.foodSorter(x,y);
            }
            static void Sort(List<CityStorageSlot> list,CityResources owner)
            {
                if(!Ready || !food)
                {
                    list.Sort(owner.foodSorter);
                    return;
                }
                var prior=source;
                try
                {
                    source=owner;
                    list.Sort(order);
                    Count++;
                }
                finally { source=prior; }
            }

            [HarmonyPriority(Priority.Last)]
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var body=new List<CodeInstruction>(instructions);
                var compare=AccessTools.Method(typeof(CityResources),nameof(CityResources.foodSorter));
                var type=typeof(Comparison<CityStorageSlot>);
                var sort=AccessTools.Method(typeof(List<CityStorageSlot>),"Sort",new[]{type});
                if(compare==null || sort==null)return body;
                for(int i=2;i+2<body.Count;i++)
                {
                    if(body[i-2].opcode!=OpCodes.Ldarg_1 || body[i-1].opcode!=OpCodes.Ldarg_0 ||
                        body[i].opcode!=OpCodes.Ldftn || !Equals(body[i].operand,compare) ||
                        body[i+1].opcode!=OpCodes.Newobj || (body[i+1].operand as ConstructorInfo)?.DeclaringType!=type ||
                        !body[i+2].Calls(sort) || body[i+1].labels.Count!=0 || body[i+2].labels.Count!=0 ||
                        body[i+1].blocks.Count!=0 || body[i+2].blocks.Count!=0)continue;
                    body[i].opcode=OpCodes.Call;
                    body[i].operand=AccessTools.Method(typeof(FoodOrder),nameof(Sort));
                    body.RemoveRange(i+1,2);
                    break;
                }
                return body;
            }
        }

        // ResidentBorders.Distances owns the only city distance prefix.
        // A second sort changes the ordering of tied distances on Mono.
    }
}
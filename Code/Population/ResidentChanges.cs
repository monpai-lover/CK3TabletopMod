using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace CK3TabletopMod
{
    // Mirror the two hot, ordered manager lists on supported desktop Mono.
    // Do not touch status lifetimes, item ownership, effect callbacks, the
    // object pool or any game data between the native synchronization points.
    internal static class ResidentChanges
    {
        internal sealed class Rows<T> where T:class
        {
            internal ResidentSlotList<T> Entries;
            internal int Applied,Rebuilt;
            bool started;

            internal void Reset()
            {
                Entries=null;
                Applied=Rebuilt=0;
                started=false;
            }

            static ResidentSlotList<T> Open(Type manager,Type core,string add)
            {
                if(Type.GetType("Mono.Runtime")==null ||
                    !ResidentGrid.Unmodified(typeof(MapBox),nameof(MapBox.checkSimManagerLists)) ||
                    !ResidentGrid.Unmodified(core,"checkLists") ||
                    !ResidentGrid.Unmodified(manager,add) ||
                    !ResidentGrid.Unmodified(manager,"removeObject"))return null;
                const BindingFlags flags=BindingFlags.Instance | BindingFlags.NonPublic;
                var set=typeof(HashSet<T>);
                var m=set.GetMethod("InternalIndexOf",flags);
                var version=set.GetField("_version",flags);
                var limit=set.GetField("_lastIndex",flags);
                var order=typeof(List<T>).GetField("_version",flags);
                if(m?.ReturnType!=typeof(int) || version?.FieldType!=typeof(int) ||
                    limit?.FieldType!=typeof(int) || order?.FieldType!=typeof(int))return null;
                try
                {
                    var find=(Func<HashSet<T>,T,int>)Delegate.CreateDelegate(typeof(Func<HashSet<T>,T,int>),m);
                    var stamp=AccessTools.FieldRefAccess<HashSet<T>,int>(version);
                    var size=AccessTools.FieldRefAccess<HashSet<T>,int>(limit);
                    var listVersion=AccessTools.FieldRefAccess<List<T>,int>(order);
                    var probe=new HashSet<T>();
                    int first=stamp(probe);
                    if(!probe.Add(null) || stamp(probe)!=first+1 || size(probe)!=1 || find(probe,null)!=0 ||
                        !probe.Remove(null) || stamp(probe)!=first+2)return null;
                    return new ResidentSlotList<T>(find,s=>stamp(s),l=>listVersion(l),s=>size(s));
                }
                catch(ArgumentException){return null;}
                catch(MemberAccessException){return null;}
                catch(NotSupportedException){return null;}
            }
            internal bool Refresh(BaseSystemManager owner,List<T> list,HashSet<T> source,ref bool dirty,
                Type native,Type core,string add)
            {
                if(!started)
                {
                    started=true;
                    Entries=Open(native,core,add);
                }
                if(Entries==null)return false;
                if(Entries.TryApply(list,source))
                {
                    dirty=false;
                    Applied++;
                }
                else
                {
                    owner.checkLists();
                    // Avoid repeatedly rebuilding an index on a busy custom
                    // manager. The ordinary list is always authoritative.
                    Rebuilt++;
                    if(dirty || (Rebuilt>=8 && Applied<Rebuilt*12) || !Entries.Remember(list,source))Entries=null;
                }
                return true;
            }
        }

        internal static readonly Rows<Item> Equipment=new Rows<Item>();
        internal static readonly Rows<Status> Effects=new Rows<Status>();
        internal static void Clear(){Equipment.Reset();Effects.Reset();}

        internal static bool Refresh(BaseSystemManager manager)
        {
            if(!ResidentWorld.Enabled || Config.worldLoading || CK3NativeEngine.IsActive)return false;
            if(manager is StatusManager statuses && statuses._dirty_list && statuses.Count>=2048 &&
                statuses.GetType()==typeof(StatusManager) && statuses==World.world.statuses &&
                Effects.Refresh(statuses,statuses.list,statuses._hashset,ref statuses._dirty_list,
                    typeof(StatusManager),
                    typeof(CoreSystemManager<Status,StatusData>),nameof(StatusManager.newStatus)))
            {
                return true;
            }
            if(manager is ItemManager items && items._dirty_list && items.Count>=4096 &&
                items.GetType()==typeof(ItemManager) && items==World.world.items &&
                Equipment.Refresh(items,items.list,items._hashset,ref items._dirty_list,
                    typeof(ItemManager),
                    typeof(CoreSystemManager<Item,ItemData>),nameof(ItemManager.newItem)))
            {
                return true;
            }
            return false;
        }

        [HarmonyPatch(typeof(StatusManager),nameof(StatusManager.newStatus))]
        internal static class AppliedEffect
        {
            static void Postfix(StatusManager __instance,Status __result)
            {
                Effects.Entries?.Added(__instance._hashset,__result);
            }
        }
        [HarmonyPatch(typeof(StatusManager),nameof(StatusManager.removeObject))]
        internal static class RetiredEffect
        {
            static void Prefix(StatusManager __instance,Status pObject)
            {
                Effects.Entries?.Removing(__instance._hashset,pObject);
            }
        }
    }
}

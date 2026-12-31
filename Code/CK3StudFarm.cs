using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Rules = CK3TabletopMod.CK3CavalryRules;

namespace CK3TabletopMod
{
    // Supply is represented only by living native actors. No second inventory
    // is credited by production, remounts, army transfers or saved games.
    public static partial class CK3Cavalry
    {
        internal const string StudId = "ck3_war_stable";
        const string DueKey = "ck3_stud_due_ms", RealmKey = "ck3_stud_realm";
        const string BirthKey = "ck3_foaled_at", BrandKey = "ck3_horse_realm";
        static BuildingAsset stud;
        internal static bool IsStudAsset(BuildingAsset asset) { return stud!=null && ReferenceEquals(asset,stud); }
        static double nextStud;
        static readonly Dictionary<long,int> waiting = new Dictionary<long,int>();
        static long Millis { get { return (long)Math.Max(0, Now * 1000.0); } }

        // The registry and artwork are prepared on the Unity thread before
        // deserializing the first building. Reuse the registered asset on reload.
        internal static void RegisterStud()
        {
            var library = AssetManager.buildings;
            if (library == null) return;
            if (library.getSimple(StudId) != null) { stud = library.getSimple(StudId); return; }
            var asset = new BuildingAsset
            {
                id = StudId, type = "type_ck3_stable", building_type = BuildingType.Building_Civ,
                city_building = true, can_be_abandoned = true, only_build_tiles = true,
                fundament = new BuildingFundament(2,2,2,0), scale_base = new Vector3(.25f,.25f,.25f),
                can_be_demolished = true, burnable = true, affected_by_lava = true, affected_by_acid = true,
                can_be_damaged_by_tornado = true, destroy_on_liquid = true, priority = 20,
                has_sprites_main = true, has_sprites_ruin = true, shadow = false,
                has_ruins_graphics = true, cost = new ConstructionCost(), max_houses = 1,
                sprites_are_initiated = true, building_sprites = CK3StudArt.Yard()
            };
            asset.atlas_asset = library.getSimple("bonfire")?.atlas_asset;
            stud = library.add(asset);
            stud.base_stats["health"] = 750f;
            library._array = null;
        }

        [HarmonyPatch(typeof(BuildingManager),nameof(BuildingManager.loadFromSave))]
        private static class LoadStuds
        {
            private static void Prefix()
            {
                // Normal game startup registers it in Main.OnModLoad.
                if (stud == null) RegisterStud();
            }
        }

        private static void ClearStuds()
        {
            nextStud = 0;
            waiting.Clear();
        }

        static bool OpenGround(WorldTile tile,City city)
        {
            return Land(tile) && tile.zone != null && tile.zone.city == city && !tile.isOnFire() &&
                tile.building == null && tile.Type.can_build_on && !tile.Type.lava && !tile.Type.liquid;
        }

        static WorldTile Exit(WorldTile gate,City city)
        {
            for (int i=0;i<5;i++)
            {
                int x = (i%2==0 ? -1 : 1)*((i+1)/2);
                var t = World.world.GetTile(gate.x+x,gate.y-1);
                if (OpenGround(t,city) && t.isSameIsland(gate))return t;
            }
            return null;
        }

        static bool HasStud(City city)
        {
            foreach (var b in stud.buildings)
                if (b!=null && b.data!=null && b.asset==stud && b.isUsable() &&
                    b.current_tile?.zone?.city==city)return true;
            return false;
        }

        internal static bool CanBuildStud(WorldTile gate)
        {
            var city=gate?.zone?.city;
            if(city==null || !city.isAlive() || city.data==null || !CK3CourtAuthority.Live(city.kingdom) ||
                !Controls(city.kingdom) || !OpenGround(gate,city) || city.isGettingCaptured() ||
                CK3WarSystem.IsCityOccupied(city))return false;
            for(int x=-2;x<=2;x++)
                for(int y=0;y<=2;y++)
                {
                    var tile=World.world.GetTile(gate.x+x,gate.y+y);
                    if(!OpenGround(tile,city) || !tile.isSameIsland(gate))return false;
                }
            return Exit(gate,city)!=null;
        }

        public static bool TryBuildStud(WorldTile gate,out string message)
        {
            if(!Ready(out message))return false;
            RegisterStud();
            if(!TabletopConfig.Enabled || !TabletopConfig.EnableInstitutions || stud==null)
            {
                message=L("请开启桌面与制度系统。","Enable the tabletop and institutions.");
                return false;
            }
            message=L("请选择本国城内 5×3 格空地，南面留出马道。","Choose a clear 5x3 site in town with a southern exit.");
            if(!CanBuildStud(gate))return false;
            if(HasStud(gate.zone.city) || stud.buildings.Count>=Rules.StudLimit)
            {
                message=L("每城限一座，世界马厩名额已满时也无法新建。","One stable per city, subject to the world limit.");
                return false;
            }
            // All 15 cells must already be empty. Do not let a placement
            // overwrite trees, fields, ruins or another town's property.
            var manager=World.world.buildings;
            if(!manager.canBuildFrom(gate,stud,null))return false;
            var b=manager.addBuilding(stud,gate);
            if(b==null || b.asset!=stud || b.data==null)return false;
            Schedule(b,gate.zone.city.kingdom.id,Millis);
            message=L("马厩已建成。四个月后首匹军马出栏。","Stable ready. First horse due in four months.");
            return true;
        }

        static void Schedule(Building b,long realm,long now)
        {
            b.data.set(RealmKey,realm);
            b.data.set(DueKey,Rules.NextFoal(now));
        }

        static Kingdom Operator(Building b)
        {
            if(b==null || b.asset!=stud || b.data==null || !b.isUsable() || !b.isNormal() ||
                b.isUnderConstruction() || b.isAbandoned() || b.current_tile==null ||
                b.current_tile.building!=b)return null;
            var city=b.current_tile.zone?.city;
            if(city==null || city.data==null || !city.isAlive() || !CK3CourtAuthority.Live(city.kingdom) ||
                b.city!=city || city.kingdom!=b.kingdom)return null;
            return city.kingdom;
        }

        static bool Running(Building b)
        {
            return !b.city.isGettingCaptured() && !CK3WarSystem.IsCityOccupied(b.city) &&
                !b.current_tile.isOnFire() && Land(b.current_tile);
        }

        static int Stock(long id)
        {
            int count;
            return waiting.TryGetValue(id,out count)?count:0;
        }

        static void CountStock()
        {
            waiting.Clear();
            foreach (var m in Stable)
            {
                if (m.Stud <= 0 || !m.Issued || m.Owner != null || !m.Alive) continue;
                var yard = World.world.buildings.get(m.Stud);
                // Capturing the town does not move, rebrand or clone horses
                // already in the field. Only the operator's local stock fills stalls.
                if (yard == null || yard.asset != stud || yard.kingdom == null || yard.kingdom.id != m.Brand ||
                    yard.current_tile == null || !Land(m.Horse.current_tile) ||
                    !m.Horse.current_tile.isSameIsland(yard.current_tile) ||
                    (new Vector2(yard.current_tile.x, yard.current_tile.y) - m.Horse.current_position).sqrMagnitude > Rules.StudReach * Rules.StudReach)
                    continue;
                waiting[m.Stud] = Stock(m.Stud) + 1;
            }
        }

        static void TickStuds(double now)
        {
            if(stud==null || stud.buildings.Count==0 || now<nextStud)return;
            nextStud=now+1;
            CountStock();
            long tick=Millis;
            Building next=null;
            WorldTile exit=null;
            long oldest=long.MaxValue;
            foreach(var b in stud.buildings)
            {
                Kingdom owner=Operator(b);
                if(owner==null)continue;
                b.data.get(RealmKey,out long realm,0L);
                b.data.get(DueKey,out long due,0L);
                if(realm!=owner.id || due<=0 || due>Rules.NextFoal(tick))
                {
                    Schedule(b,owner.id,tick);
                    continue;
                }
                if(due>oldest || (due==oldest && next!=null && b.id>=next.id) ||
                    !Rules.MayFoal(tick,due,Stock(b.id),Stable.Count,Running(b)))continue;
                var tile=Exit(b.current_tile,b.city);
                if(tile==null)continue;
                next=b;exit=tile;oldest=due;
            }
            // Spawning invokes game callbacks. Never mutate an active iterator.
            if(next==null || exit==null)return;
            long site=next.id,brand=next.kingdom.id;
            Mount born=Spawn(exit, true, out _);
            if(born==null)return;
            born.Stud=site;
            born.Brand=brand;
            born.HorseData.set(BirthKey,site);
            born.HorseData.set(BrandKey,brand);
            if(next.data!=null && next.id==site && next.asset==stud)Schedule(next,brand,tick);
        }

        internal struct StudReport
        {
            internal int Buildings, Waiting, Paused, Produced, Seconds;
            internal Actor First;
        }

        internal static StudReport ReadStud(Kingdom kingdom)
        {
            var report=new StudReport{Seconds=-1};
            if(!CurrentWorld || stud==null || !CK3CourtAuthority.Live(kingdom))return report;
            CountStock();
            foreach(var b in stud.buildings)
            {
                if(Operator(b)!=kingdom)continue;
                report.Buildings++;
                if(!Running(b) || Stock(b.id)>=Rules.Stalls || Stable.Count>=Rules.AutoLimit ||
                    Exit(b.current_tile,b.city)==null)
                {report.Paused++;continue;}
                b.data.get(DueKey,out long due,0L);
                int seconds=(int)Math.Max(0L,Math.Min(20L,(due-Millis+999)/1000));
                if(report.Seconds<0 || seconds<report.Seconds)report.Seconds=seconds;
            }
            foreach(var m in Stable)
            {
                if(!m.Alive || m.Stud<=0 || m.Brand!=kingdom.id)continue;
                report.Produced++;
                if(m.Owner!=null || !m.Issued)continue;
                report.Waiting++;
                if(report.First==null)report.First=m.Horse;
            }
            return report;
        }

        // Called only after the formation has passed its existing quota check.
        // Find a compatible soldier for actual local stock, even if the first
        // eligible unit is on the other side of the map.
        static bool TryStudIssue(Army army,Kingdom kingdom,Actor first)
        {
            Actor target=null;
            Mount stock=null;
            float best=float.MaxValue;
            int count=army.units.Count;
            foreach(var m in Stable)
            {
                if (m.Stud <= 0 || m.Brand != kingdom.id || !StockReady(m, Now)) continue;
                int start=(int)(((long)armySweep*32)%count);
                for(int i=-1;i<Math.Min(count,32);i++)
                {
                    var rider=i<0?first:army.units[(start+i)%count];
                    if (rider == null || rider.current_tile == null || !CanRetry(m, rider)) continue;
                    float d=(rider.current_position-m.Horse.current_position).sqrMagnitude;
                    if(d>=best || d>Rules.StudReach*Rules.StudReach ||
                        !CanReceive(rider,army,kingdom) || rider.current_tile.isOnFire() ||
                        !Rules.CanRequisition(m.Brand,kingdom.id,rider.current_tile.isSameIsland(m.Horse.current_tile),d))continue;
                    stock=m;target=rider;best=d;
                }
            }
            if (stock == null || !army.isAlive() || army.getKingdom() != kingdom || !StockReady(stock, Now) ||
                !CanReceive(target, army, kingdom) || !CanRetry(stock, target) ||
                !Rules.CanRequisition(stock.Brand, kingdom.id, target.current_tile.isSameIsland(stock.Horse.current_tile),
                    (target.current_position - stock.Horse.current_position).sqrMagnitude)) return false;
            Bind(stock,target);
            if(CanMeet(stock,target))SetMounted(stock,true);
            else stock.FollowAt=Now;
            return true;
        }
    }
}

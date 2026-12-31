using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    internal static partial class ResidentWorld
    {
        const int MaxDrawn = ResidentCrowd.Close;
        internal static int DrawLimit { get; private set; } = MaxDrawn;
        static readonly List<Trip> visible = new List<Trip>(MaxDrawn);
        static readonly List<WorldTile> mapPoints = new List<WorldTile>();
        static readonly List<Color32> mapColors = new List<Color32>();
        static int lastDraw = -1;
        static double nextPixels, nextArrivals;
        static ResidentEntries entrySchedule;
        internal static int StaggeredViews { get; private set; }
        static Matrix4x4 arrivalView;
        static int outfitBudget;
        // Share only drawing resources. The citizen's real head, garments, ID
        // and inventory remain in ActorData for selection and serialization.
        struct LookKey : IEquatable<LookKey>
        {
            internal long Subspecies;
            internal int Color, Skin, Shade, Variant;

            public bool Equals(LookKey other)
            {
                return Subspecies == other.Subspecies && Color == other.Color &&
                    Skin == other.Skin && Shade == other.Shade && Variant == other.Variant;
            }
            public override bool Equals(object other) { return other is LookKey && Equals((LookKey)other); }
            public override int GetHashCode()
            {
                unchecked { return (((Subspecies.GetHashCode() * 397 + Color) * 61 + Skin) * 7 + Shade) * 17 + Variant; }
            }
        }
        const int MaxOutfits = 2048;
        static readonly Dictionary<LookKey,Outfit> outfits = new Dictionary<LookKey,Outfit>();

        internal sealed class Outfit
        {
            internal Sprite[] Walk, Idle;
        }

        static partial void ResetView()
        {
            visible.Clear();
            mapPoints.Clear();
            mapColors.Clear();
            outfits.Clear();
            ClearMeshes();
            queue.Clear();
            doors.Clear();
            parents = null;
            left.Clear();
            right.Clear();
            ClearRoutes();
            DrawLimit = MaxDrawn;
            nextPixels = nextArrivals = 0;
            entrySchedule=default;
            StaggeredViews=0;
            lastDraw = -1;
            Projection.Reset();
            Arrivals.Reset();
            layoutCursor = 0;
        }

        static bool HidePeople()
        {
            return CK3NativeEngine.IsActive || (TabletopConfig.Enabled && TabletopConfig.HideVanillaUnitsInCK3Mode);
        }

        // drawJustAte and spawnSlash otherwise synchronously load these on
        // the first visible meal or swing. Use the game's own sprite caches
        // at the end of loading, and never trigger a particle or game event.
        static void PrepareCommonEffects()
        {
            if (Registered < 50000 || HidePeople() || !TabletopConfig.Enabled) return;
            int icons = 0;
            foreach (var food in AssetManager.resources.list)
            {
                if (!food.food || string.IsNullOrEmpty(food.path_icon) ||
                    !food.path_icon.StartsWith("iconRes",System.StringComparison.Ordinal)) continue;
                food.getSpriteIcon();
                if (++icons >= 32) break;
            }
            var paths = new HashSet<string>();
            var items = World.world.items.list;
            for (int i = 0; i < items.Count && i < 4096 && paths.Count < 12; i++)
            {
                var asset = items[i].asset;
                if (asset == null || asset.equipment_type != EquipmentType.Weapon) continue;
                string path = asset.path_slash_animation;
                if (string.IsNullOrEmpty(path) ||
                    !path.StartsWith("effects/slashes/slash_",System.StringComparison.Ordinal) ||
                    !paths.Add(path)) continue;
                SpriteTextureLoader.getSpriteList(path,true);
            }
            if (Registered >= 100000) PrepareTownSprites();
        }

        // Only prime effects and architecture already available to this map.
        // Do not instantiate an effect, create a building, or run its AI.
        static void PrepareTownSprites()
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            int count = 0;
            void Warm(string path)
            {
                if (string.IsNullOrEmpty(path) || SpriteTextureLoader._cached_sprite_list.ContainsKey(path)) return;
                if (SpriteTextureLoader.getSpriteList(path,true) != null) count++;
            }
            void BuildingPath(string id)
            {
                if (!AssetManager.buildings.dict.TryGetValue(id,out var asset) || asset == null || asset.flora) return;
                var path = string.IsNullOrEmpty(asset.sprite_path) ? asset.main_path+asset.id : asset.sprite_path;
                if (!string.IsNullOrEmpty(path) && path.StartsWith("buildings/",StringComparison.Ordinal)) Warm(path);
            }
            foreach (string id in new[] { "projectiles/pr_torch","projectiles/arrow","fireworks1","fireworks2",
                "projectiles/cannonball","slashes/slash_swear","tile_effects/desert_effect",
                "tile_effects/waves/wave_normal","tile_effects/waves/wave_dolphin","tile_effects/waves/wave_mermaid" })
                Warm("effects/"+id);
            // Large capitals can unlock reading and banners in the same
            // tick. Load only sprite arrays, not the helpers that choose a
            // random cover, create an alliance, or roll a new coat of arms.
            Warm("alliances/backgrounds/");
            Warm("alliances/icons/");
            Warm("books/book_covers/");
            // These lists were also loaded synchronously during a dense
            // town's first disaster, animal birth and egg hatching. Only
            // populate the stock sprite cache. No effects or rolls are run.
            foreach(string path in new[] {
                "drops/drop_rage","drops/drop_curse","buildings/minerals/mineral_adamantine",
                "eggs/egg_shell_plain","eggs/egg_bubble","eggs/egg_roe",
                "actors/species/animals/crab/child","actors/species/animals/rat/child",
                "actors/species/animals/rat/heads","actors/species/animals/rat/heads_female",
                "actors/species/animals/rat/heads_male" }) Warm(path);
            var books=AssetManager.book_types?.list;
            if (books!=null)
            {
                int warmed=0;
                foreach(var book in books)
                {
                    var key=book?.path_icons;
                    if(string.IsNullOrEmpty(key) || key.Length>64 ||
                        key.IndexOf('/')!=key.Length-1 || key.Contains("..") || key.Contains("\\")) continue;
                    Warm("books/book_icons/"+key);
                    if(++warmed>=12)break;
                }
            }
            BuildingPath("training_dummy");
            BuildingPath("statue");
            BuildingPath("mine");
            BuildingPath("well");
            var styles = new HashSet<string>();
            var banners=new HashSet<string>();
            foreach (var city in World.world.cities.list)
            {
                if (city == null || !city.isAlive() || !city.hasLeader()) continue;
                var resident=city.getActorAsset();
                var banner=resident?.banner_id;
                if (!string.IsNullOrEmpty(banner) && banner.Length<=64 &&
                    !banner.Contains("/") && !banner.Contains("\\") && !banner.Contains("..") &&
                    banners.Count<6 && banners.Add(banner))
                {
                    Warm(KingdomBannerLibrary.getFullPathBackground(banner));
                    Warm(KingdomBannerLibrary.getFullPathIcon(banner));
                }
                var key = resident?.architecture_id;
                if (string.IsNullOrEmpty(key) || !styles.Add(key)) continue;
                BuildingPath("library_"+key);
                BuildingPath("house_"+key+"_2");
                BuildingPath("house_"+key+"_3");
                BuildingPath("windmill_"+key+"_1");
                BuildingPath("windmill_"+key+"_0");
                BuildingPath("hall_"+key+"_0");
                BuildingPath("hall_"+key+"_1");
                BuildingPath("watch_tower_"+key);
                BuildingPath("docks_"+key);
                if (styles.Count == 6) break;
            }
            Debug.Log("[CK3 LOD] prepared "+count+" common sprite lists in "+timer.ElapsedMilliseconds+" ms.");
        }

        static Sprite[] ColorFrames(ActorAvatarData avatar, AnimationContainerUnit animation, Sprite[] sprites)
        {
            if (sprites == null || sprites.Length == 0) return null;
            var result = new Sprite[sprites.Length];
            for (int i = 0; i < sprites.Length; i++)
                result[i] = avatar.getColoredSprite(sprites[i], animation);
            return result;
        }

        static bool Dress(Trip trip)
        {
            var r = trip.Person;
            var data = r.Full;
            ref readonly var p = ref r.Packed;
            var owner = r.Home.Unsettled ? WildKingdomsManager.neutral : r.Home.City.kingdom;
            if (owner == null) return false;
            var color = owner.getColor();
            if (color == null) return false;
            var key = new LookKey {
                Subspecies = data != null ? data.subspecies : p.Group.Subspecies,
                Color = color.index_id, Skin = data != null ? data.phenotype_index : p.Skin,
                Shade = data != null ? data.phenotype_shade : p.Shade,
                Variant = (int)(data != null ? data.sex : p.Sex) * 4 + (r.Child ? 2 : (int)(r.Seed & 1))
            };
            Outfit look;
            if (!outfits.TryGetValue(key,out look) || look.Walk[0] == null)
            {
                if (outfitBudget <= 0) return false;
                outfitBudget--;
                look = MakeOutfit(r, color, key);
                if (look == null) return false;
                if (outfits.Count >= MaxOutfits) outfits.Clear();
                outfits[key] = look;
            }
            trip.ColorRealm = r.Home.Realm;
            trip.Young = r.Child;
            trip.Look = look;
            return true;
        }

        static Outfit MakeOutfit(Resident r, ColorAsset color, LookKey key)
        {
            var data = r.Full;
            ref readonly var p = ref r.Packed;
            var asset = AssetManager.actor_library.get(data != null ? data.asset_id : p.Group.Asset);
            if (asset == null || asset.has_override_sprite) return null;
            var avatar = new ActorAvatarData
            {
                asset = asset,
                actor_id = r.Id,
                sex = data != null ? data.sex : p.Sex,
                head_id = data != null ? data.head : p.Head,
                phenotype_index = key.Skin,
                phenotype_skin_shade = key.Shade,
                is_adult = !r.Child,
                mutation_skin_asset = World.world.subspecies.get(key.Subspecies)?.mutation_skin_asset,
                kingdom_color = color
            };
            var movement = avatar.getTextureAsset();
            if (movement == null) return null;
            string clothing = null;
            if (!r.Child && movement.has_advanced_textures && avatar.mutation_skin_asset == null)
            {
                var styles = avatar.sex == ActorSex.Female ? asset.skin_citizen_female : asset.skin_citizen_male;
                if (styles != null && styles.Length > 0)
                    clothing = movement.texture_path_base + styles[(int)(r.Seed % (uint)styles.Length)];
            }
            var animation = DynamicActorSpriteCreatorUI.getContainerForUI(asset, !r.Child, movement,
                avatar.mutation_skin_asset, pTexturePath: clothing);
            if (animation == null || animation.walking == null) return null;
            var walk = ColorFrames(avatar, animation, animation.walking.frames);
            if (walk == null) return null;
            var idle = animation.idle == null ? null : ColorFrames(avatar, animation, animation.idle.frames);
            return new Outfit { Walk = walk, Idle = idle ?? walk };
        }

        static bool Pose(Trip trip, double now)
        {
            var person = trip.Person;
            if (trip.Look == null || trip.ColorRealm != person.Home.Realm || trip.Young != person.Child)
            {
                if (!Dress(trip)) return false;
            }
            ChooseFrame(trip,now);
            return AcceptFrame(trip);
        }

        // Only choose an existing managed array entry here. Testing a sprite
        // for destruction invokes Unity and must wait for the calling thread.
        static void ChooseFrame(Trip trip, double now)
        {
            var sprites = trip.Moving ? trip.Look.Walk : trip.Look.Idle;
            double clock = now * (trip.Moving ? 5 * trip.Speed : 2) + trip.Offset;
            int step = clock < int.MaxValue ? (int)clock % sprites.Length : (int)(clock % sprites.Length);
            trip.Frame = sprites[step];
        }

        static bool AcceptFrame(Trip trip)
        {
            if (trip.Frame != null) return true;
            trip.Look = null;
            return false;
        }

        static bool InView(Trip trip, double now, ref Matrix4x4 matrix)
        {
            if(!trip.Person.Follows(trip,out var town,out bool young) || !trip.SampleCurrent(now,true) ||
                !Inside(trip.Motion.Position.x,trip.Motion.Position.y,ref matrix))return false;
            if(!trip.ClearEdgeAt(trip.Motion.Edge,town.City))
            {
                town.Stale=true;
                return false;
            }
            if(trip.Look==null || trip.ColorRealm!=town.Realm || trip.Young!=young)
                return Pose(trip,now);
            ChooseFrame(trip,now);
            return AcceptFrame(trip);
        }

        static bool Project(Trip trip, double now, ref Matrix4x4 matrix)
        {
            if (!trip.Sample(now,true)) return false;
            return Inside(trip.Motion.Position.x,trip.Motion.Position.y,ref matrix);
        }

        static bool Inside(float x,float y,ref Matrix4x4 matrix)
        {
            float w = (matrix.m30 * x + matrix.m31 * y + matrix.m33) * 1.08f;
            return w > 0 && Math.Abs(matrix.m00 * x + matrix.m01 * y + matrix.m03) <= w &&
                Math.Abs(matrix.m10 * x + matrix.m11 * y + matrix.m13) <= w;
        }

        // Each retained trip has a single slot. Workers update only that
        // trip's own motion and choose an existing frame in managed memory.
        // All town writes, dressing, sprite and mesh API calls stay on the
        // caller in original order. No worker may change the outfit cache.
        static class Projection
        {
            static readonly Action<int> part = Range;
            static int lanes;
            static readonly Action owner = () => Range(lanes-1);
            internal static readonly byte[] status = new byte[MaxDrawn];
            static bool? available;
            static double clock;
            static Matrix4x4 view;

            struct Height
            {
                internal float X,Y,Value;
            }
            static readonly Height[] heights=new Height[MaxDrawn];
            static int sampled,revision;
            static ResidentSurfaceDepth terrain;

            internal static void Reset()
            {
                terrain=null;
                sampled=0;
                available=null;
            }

            internal static void Keep(int source,int target)
            {
                if(terrain==null)return;
                if(target!=source)heights[target]=heights[source];
                sampled=target+1;
            }

            internal static float Top(int slot,ResidentSurfaceDepth surface,Vector2 p)
            {
                // A hover can replace the last retained entry after clipping.
                // A newly arrived resident never inherits the old occupant's Z.
                if(slot<sampled && ReferenceEquals(terrain,surface) && surface.Revision==revision)
                {
                    ref var entry=ref heights[slot];
                    if(entry.Value>=0 && entry.X==p.x && entry.Y==p.y)return entry.Value;
                }
                return surface.Top(p.x-.66f,p.y-.15f,p.x+.66f,p.y+1.28f);
            }

            internal static bool CanRead()
            {
                if (!available.HasValue)
                    available = ResidentGrid.Unmodified(typeof(WorldTile),"get_Type") &&
                        ResidentGrid.Unmodified(typeof(WorldTile),"isOnFire");
                return available.Value;
            }

            internal static bool Run(double now, ref Matrix4x4 matrix)
            {
                sampled=0;
                terrain=null;
                if (visible.Count < 192 || !CanRead())return false;
                if(CK3Terrain3DRenderer.FastElevationActive && visible.Count>=384)
                {
                    terrain=CK3Terrain3DRenderer.SpriteSurface;
                    if(terrain!=null)revision=terrain.Revision;
                }
                view = matrix;
                clock = now;
                lanes = visible.Count>=600 ? 4 : 3;
                return ResidentDispatch.RunBlocks(lanes-1,part,owner);
            }

            static void Range(int lane)
            {
                var matrix = view;
                int start = lane*visible.Count/lanes, end = (lane+1)*visible.Count/lanes;
                for (int i=start; i<end; i++)
                {
                    var trip = visible[i];
                    var person=trip.Person;
                    if (trip.Seen!=lastDraw || !person.Follows(trip,out var town,out bool young) ||
                        !trip.SampleCurrent(clock,true) ||
                        !Inside(trip.Motion.Position.x,trip.Motion.Position.y,ref matrix)) status[i]=0;
                    else if(!trip.ClearEdgeAt(trip.Motion.Edge,town.City)) status[i]=2;
                    else if(trip.Look==null || trip.ColorRealm!=town.Realm || trip.Young!=young)
                        status[i]=1;
                    else
                    {
                        ChooseFrame(trip,clock);
                        status[i]=3;
                    }
                    if(terrain!=null && (status[i]==3 || status[i]==1))
                    {
                        var p=trip.Position;
                        heights[i]=new Height { X=p.x,Y=p.y,
                            Value=terrain.Cached(p.x-.66f,p.y-.15f,p.x+.66f,p.y+1.28f) };
                    }
                }
            }
        }

        // A full viewport can stop mid-block. Only the owner commits the
        // ordered prefix it would have sampled, including indoor departures,
        // invalid edges and turns on the way to the screen. New outfits stay
        // strictly ordered and use the same frame budget as retained people.
        static class Arrivals
        {
            const int Max=1536;
            internal static readonly Trip[] trips=new Trip[Max];
            internal static readonly ResidentMotion[] motion=new ResidentMotion[Max];
            internal static readonly byte[] state=new byte[Max];
            static readonly Action<int> part=Range;
            static readonly Action owner=()=>Range(lanes-1);
            static int count,lanes;
            static double clock;
            internal static Matrix4x4 view;

            internal static void Reset()
            {
                Array.Clear(trips,0,Max);
                Array.Clear(motion,0,Max);
                count=0;
            }

            static void Range(int lane)
            {
                var matrix=view;
                int end=count*(lane+1)/lanes;
                for(int i=count*lane/lanes;i<end;i++)
                {
                    var trip=trips[i];
                    ref var at=ref motion[i];
                    at=trip.Motion;
                    state[i]=0;
                    if(!trip.Person.Follows(trip,out var town,out bool young) ||
                        !at.Advance(trip.Path.Length-1,clock,trip.Speed,trip.Offset,out float k,out bool back))continue;
                    at.Place(trip.Path,k,back,trip.Lateral);
                    if(!Inside(at.Position.x,at.Position.y,ref matrix))continue;
                    if(!trip.ClearEdgeAt(at.Edge,town.City))state[i]=2;
                    else if(trip.Look==null || trip.ColorRealm!=town.Realm || trip.Young!=young)state[i]=1;
                    else state[i]=3;
                }
            }

            internal static void Flush(int n,double now,ref Matrix4x4 matrix)
            {
                count=n;
                clock=now;
                view=matrix;
                lanes=n>=640 ? 4 : 3;
                try
                {
                    if(n>=288 && ResidentDispatch.RunBlocks(lanes-1,part,owner))Apply(n,now);
                    else for(int i=0;i<n && visible.Count<DrawLimit;i++)
                        if(InView(trips[i],now,ref matrix))visible.Add(trips[i]);
                }
                finally
                {
                    Array.Clear(trips,0,n);
                    count=0;
                }
            }

            static void Apply(int n,double now)
            {
                for(int i=0;i<n && visible.Count<DrawLimit;i++)
                {
                    var trip=trips[i];
                    trip.Motion=motion[i];
                    if(state[i]==2)trip.Person.Home.Stale=true;
                    else if(state[i]==3)
                    {
                        // The owner chooses a frame only for the accepted
                        // prefix, so an unvisited trip keeps its old frame.
                        ChooseFrame(trip,now);
                        if(AcceptFrame(trip))visible.Add(trip);
                    }
                    else if(state[i]==1 && Pose(trip,now))visible.Add(trip);
                }
            }
        }

        internal static void Draw(QuantumSpriteAsset asset)
        {
            if (Registered == 0 || Config.worldLoading || HidePeople() ||
                !MapBox.isRenderGameplay() || PaperMapRenderer.ShouldHide2DEntitiesForPaperMap)
            {
                Drawn = 0;
                lastDraw = -1;
                visible.Clear();
                return;
            }
            int frame = Time.frameCount;
            if (lastDraw == frame) return;
            double now = World.world.getCurWorldTime();
            var c = TabletopCameraController.Instance;
            var cam = World.world.camera;
            Vector2 focus = c != null && c.IsPerspectiveActive ? c.LogicalFocusXY : (Vector2)cam.transform.position;
            float size = c != null && c.IsPerspectiveActive ? c.CurrentOrthoSize : cam.orthographicSize;
            float radius = size * (cam.aspect + 1) + 12;
            // Terrain-height displacement is small at this pre-cull. Leave a
            // border for the elevated silhouettes and the next frame's pan.
            var matrix = cam.projectionMatrix * cam.worldToCameraMatrix;
            outfitBudget = 4;
            // Retain actual on-screen trips first. Once the budget is full
            // there is no need to sample every other street under a wide lens.
            int kept = 0;
            bool shared = Projection.Run(now,ref matrix);
            for (int i = 0; i < visible.Count; i++)
            {
                var trip = visible[i];
                if (shared)
                {
                    int state = Projection.status[i];
                    if (state == 2) trip.Person.Home.Stale = true;
                    else if (state==3 ? AcceptFrame(trip) : state==1 && Pose(trip,now))
                    {
                        Projection.Keep(i,kept);
                        visible[kept++] = trip;
                    }
                }
                else if (trip.Seen == lastDraw && InView(trip,now,ref matrix))
                    visible[kept++] = trip;
            }
            DrawLimit = TabletopConfig.Enabled && Registered>=100000
                ? ResidentCrowd.Limit(size,cam.pixelHeight) : MaxDrawn;
            if(kept>DrawLimit)
            {
                // A pending hover remains eligible through a zoom. Native
                // selected people already have their own draw list.
                if(hovering>=0)
                    for(int i=DrawLimit;i<kept;i++)
                        if(visible[i].Person.Id==hovering)
                        {
                            visible[DrawLimit-1]=visible[i];
                            break;
                        }
                kept=DrawLimit;
            }
            if (kept != visible.Count) visible.RemoveRange(kept,visible.Count - kept);
            // Never stagger an active walk, a selection, or any simulation
            // step. Spread only the search for new, previously unseen walkers.
            int turn=0;
            int stride=TabletopConfig.Enabled && Registered>=100000 ?
                entrySchedule.Next(kept,DrawLimit,now,focus.x,focus.y,size,frame,out turn) : 1;
            if(stride!=1)StaggeredViews++;
            bool arrive = stride!=1 || lastDraw < 0 || now >= nextArrivals || !matrix.Equals(arrivalView) ||
                visible.Count == 0 || outfitBudget == 0;
            if (arrive && visible.Count < DrawLimit)
            {
                nextArrivals = now + .10;
                arrivalView = matrix;
            }
            int pending=0;
            int limit=arrive && DrawLimit-visible.Count>=96 && Projection.CanRead() ?
                Math.Min(1536,Math.Max(384,(DrawLimit-visible.Count)*2)) : 0;
            for (int i = 0; arrive && i < order.Count && visible.Count < DrawLimit; i++)
            {
                var t = order[i];
                if (t.MaxX < focus.x - radius || t.MinX > focus.x + radius ||
                    t.MaxY < focus.y - radius || t.MinY > focus.y + radius) continue;
                // Conservative clip-space bounds for perspective and rotated
                // cameras. Avoid sampling distant streets in the focus square.
                float bx = .5f * (t.MaxX + t.MinX), by = .5f * (t.MaxY + t.MinY);
                float ex = .5f * (t.MaxX - t.MinX) + 1, ey = .5f * (t.MaxY - t.MinY) + 1;
                float bound = (matrix.m30 * bx + matrix.m31 * by + matrix.m33 +
                    Mathf.Abs(matrix.m30) * ex + Mathf.Abs(matrix.m31) * ey) * 1.08f;
                if (bound <= 0 ||
                    Mathf.Abs(matrix.m00 * bx + matrix.m01 * by + matrix.m03) >
                        bound + Mathf.Abs(matrix.m00) * ex + Mathf.Abs(matrix.m01) * ey ||
                    Mathf.Abs(matrix.m10 * bx + matrix.m11 * by + matrix.m13) >
                        bound + Mathf.Abs(matrix.m10) * ex + Mathf.Abs(matrix.m11) * ey) continue;
                for (int k = turn; k < t.Streets.Count && visible.Count < DrawLimit; k+=stride)
                {
                    var trip = t.Streets[k];
                    if (lastDraw > 0 && trip.Seen == lastDraw) continue;
                    if(limit==0)
                    {
                        if(InView(trip,now,ref matrix))visible.Add(trip);
                        continue;
                    }
                    Arrivals.trips[pending++]=trip;
                    if(pending==limit)
                    {
                        Arrivals.Flush(pending,now,ref matrix);
                        pending=0;
                        int left=DrawLimit-visible.Count;
                        limit=left<96 ? 0 : Math.Min(1536,Math.Max(384,left*2));
                    }
                }
            }
            if(pending!=0)Arrivals.Flush(pending,now,ref matrix);
            if (outfitBudget == 0) nextArrivals = 0;
            lastDraw = frame;
            Drawn = visible.Count;
            if (BatchSprites(asset,frame)) return;
            EndDraw(true);
            // drawUnitsAvatars normally writes directly to custom 3D avatars.
            // Its WorldBox sprite pool is independent of the native unit batch,
            // and CK3's existing terrain post-pass lifts it just like that batch.
            var pool = asset.group_system;
            for (int i = 0; i < visible.Count; i++)
            {
                var trip = visible[i];
                trip.Seen = frame;
                var sprite = pool.getNext();
                float sizeXY = trip.Young ? .08f : .1f;
                var pos = new Vector3(trip.Position.x, trip.Position.y, -.04f);
                var scale = new Vector3(-trip.Facing * sizeXY, sizeXY, 1);
                sprite.set(ref pos, ref scale);
                sprite.setSprite(trip.Frame);
            }
        }

        // The native layer clears its previous positions before every upload.
        // Repaint cached points even on frames without a new sample.
        internal static void Map(UnitLayer layer)
        {
            if (Registered == 0 || Config.worldLoading || HidePeople() || MapBox.isRenderGameplay() ||
                PaperMapRenderer.ShouldHide2DEntitiesForPaperMap || layer.pixels == null || layer.prevTiles == null) return;
            double now = World.world.getCurWorldTime();
            if (now >= nextPixels)
            {
                mapPoints.Clear();
                mapColors.Clear();
                nextPixels = now + .24;
                bool clans = Zones.showClanZones(), culture = Zones.showCultureZones(), alliance = Zones.showAllianceZones();
                if (World.world.isAnyPowerSelected() && !Zones.isPowerForceMapMode()) culture = false;
                foreach (var t in order)
                {
                    var realm = t.Unsettled ? WildKingdomsManager.neutral : t.City?.kingdom;
                    if ((clans && !culture) || realm == null) continue;
                    var colors = alliance ? World.world.alliances.get(realm.data.allianceID)?.getColor() : null;
                    Color32 color = (colors ?? realm.getColor()).getColorUnit32();
                    for (int k = 0; k < t.Streets.Count; k++)
                    {
                        var trip = t.Streets[k];
                        if (!trip.Sample(now)) continue;
                        Color32 ink = color;
                        if (culture)
                        {
                            var cult = World.world.cultures.get(trip.Person.Culture);
                            if (cult == null) continue;
                            ink = cult.getColor().getColorUnit32();
                        }
                        mapPoints.Add(trip.Tile);
                        mapColors.Add(ink);
                    }
                }
            }
            for (int i = 0; i < mapPoints.Count; i++)
            {
                var tile = mapPoints[i];
                int id = tile.tile_id;
                if (layer.pixels[id].a != 0) continue;
                layer.pixels[id] = mapColors[i];
                layer.prevTiles.Add(tile);
            }
        }
    }

    [HarmonyPatch(typeof(QuantumSpriteLibrary), "drawUnitsAvatars")]
    internal static class ResidentSpriteBatch
    {
        static void Postfix(QuantumSpriteAsset pAsset) { ResidentWorld.Draw(pAsset); }
    }

    [HarmonyPatch(typeof(MapLayer), "updatePixels")]
    internal static class ResidentMapPixels
    {
        static void Prefix(MapLayer __instance)
        {
            if (ResidentWorld.Enabled && __instance is UnitLayer units) ResidentWorld.Map(units);
        }
    }
}

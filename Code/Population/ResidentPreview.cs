using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace CK3TabletopMod
{
    // The only Unity call allowed on the writer is the array PNG codec.
    // WorldBox's ImageConversionModule explicitly marks this static binding
    // thread-safe. No engine object crosses the thread boundary.
    internal sealed class ResidentPreview
    {
        internal static readonly ResidentPixelBuffer<Color32> Buffers=new ResidentPixelBuffer<Color32>();

        internal void ReleasePixels(bool complete)
        {
            if(SharedTerrain) Buffers.Return(rgba,complete);
        }

        const int Small = 32;
        readonly Color32[] rgba;
        readonly int width, height;

        ResidentPreview(Texture2D texture, Color32[] colors = null)
        {
            width = texture.width;
            height = texture.height;
            rgba = colors ?? texture.GetPixels32(0);
            if (width < 1 || height < 1 || rgba.Length != checked(width*height))
                throw new InvalidDataException("Incomplete minimap pixels");
        }

        internal bool Split { get; private set; }
        internal bool SharedTerrain { get; private set; }

        // Only the automatic capture that owns this exact SavedMap can take
        // the preview from its terrain pass. A nested save stays independent.
        [ThreadStatic] static Request current;
        sealed class Request
        {
            internal ResidentPreview Result;
            internal SavedMap Owner;
            internal bool Claimed, Recycle;
            internal ResidentHistoryStrings.Pending History;
        }

        // Nested saves and exports must always use the original full text.
        internal static ResidentHistoryStrings.Pending ClaimHistory(MapStats owner)
        {
            var pending=current?.History;
            if(pending==null)return null;
            current.History=null;
            return ResidentSection.CanQueue(owner) &&
                pending.Begin(owner,owner.custom_data.custom_data_string.dict) ? pending : null;
        }

        internal static SavedMap CaptureMap(out ResidentPreview preview,ResidentHistoryStrings.Pending history=null,bool recycle=false)
        {
            var prior=current;
            var request=current=new Request{History=history,Recycle=recycle && prior==null};
            try
            {
                var map=SaveManager.currentWorldToSavedMap();
                preview=request.Owner==map && request.Result!=null ? request.Result : Capture();
                return map;
            }
            finally { current=prior; }
        }

        internal int ParallelIcons { get; private set; }
        internal int OwnerIcons { get; private set; }

        // Only the unmodified, already-resolved palettes and plain sprite
        // tables are read by workers. Keep custom callbacks, lazy colors and
        // unknown building/kingdom types in traversal order on the owner.
        static bool PlainIcons()
        {
            return ResidentGrid.Unmodified(typeof(Building),nameof(Building.getColorForMinimap)) &&
                ResidentGrid.Unmodified(typeof(Building),nameof(Building.isAbandoned)) &&
                ResidentGrid.Unmodified(typeof(Building),nameof(Building.isRuin)) &&
                ResidentGrid.Unmodified(typeof(BuildingMapIcon),"getColor") &&
                ResidentGrid.Unmodified(typeof(Toolbox),nameof(Toolbox.areColorsEqual)) &&
                ResidentGrid.Unmodified(typeof(Kingdom),nameof(Kingdom.isCiv)) &&
                ResidentGrid.Unmodified(typeof(Kingdom),nameof(Kingdom.getColor)) &&
                ResidentGrid.Unmodified(typeof(MetaObject<KingdomData>),nameof(Kingdom.getColor));
        }

        static bool Ready(Building b)
        {
            if (b.GetType()!=typeof(Building) || b.asset==null || b.asset.has_get_map_icon_color) return false;
            var realm=b.kingdom;
            return realm!=null && realm.GetType()==typeof(Kingdom) && realm.asset!=null &&
                (!realm.asset.civ || realm._cached_color!=null);
        }

        static bool CanCopy()
        {
            var layer=World.world.world_layer;
            var texture=layer.texture;
            return ResidentWorld.Enabled && !Config.worldLoading && !CK3NativeEngine.IsActive &&
                layer.pixels != null && layer.pixels.Length == texture.width*texture.height &&
                (texture.format == TextureFormat.RGBA32 || texture.format == TextureFormat.ARGB32) &&
                DebugConfig.isOn(DebugOption.SystemRedrawMap) &&
                ResidentGrid.Unmodified(typeof(MapBox),nameof(MapBox.redrawMiniMap)) &&
                ResidentGrid.Unmodified(typeof(MapBox),"updateDirtyTile") &&
                ResidentGrid.Unmodified(typeof(MapLayer),"updatePixels");
        }

        static bool CanSplit(WorldTile[] map)
        {
            return map!=null && map.Length>=65536 && map.Length==World.world.tiles_dirty.Count &&
                map.Length==World.world.world_layer.pixels.Length &&
                ResidentGrid.Unmodified(typeof(WorldTile),nameof(WorldTile.hasBuilding)) &&
                ResidentGrid.Unmodified(typeof(WorldTile),nameof(WorldTile.getColor)) &&
                ResidentGrid.Unmodified(typeof(WorldTile),"get_Type");
        }

        // Each worker owns a disjoint stripe. Non-plain icons are replayed in
        // map order on the owner. Never touch the live dirty queue or texture.
        internal sealed class Stripe
        {
            readonly Color32[] pixels;
            readonly bool simple;
            readonly Color clear;
            internal int Drawn;
            internal readonly List<int> Custom;

            internal Stripe(Color32[] output,bool plain,int capacity)
            {
                pixels=output;
                simple=plain;
                clear=Toolbox.clear;
                Custom=new List<int>(capacity);
            }

            internal void Draw(WorldTile tile,int index)
            {
                var b=tile.building;
                if (!ReferenceEquals(b,null))
                {
                    if (simple && Ready(b))
                    {
                        Drawn++;
                        var color=b.getColorForMinimap(tile);
                        if ((Color)color!=clear)
                        {
                            pixels[index]=color;
                            return;
                        }
                    }
                    else Custom.Add(index);
                }
                pixels[index]=tile.getColor();
            }
        }

        internal sealed class Image
        {
            internal readonly Stripe[] Stripes;
            readonly Color32[] pixels;
            readonly WorldTile[] map;
            internal Image(WorldTile[] tiles,int parts,bool recycle=false)
            {
                map=tiles;
                pixels=recycle ? Buffers.Take(tiles.Length) : new Color32[tiles.Length];
                bool plain=PlainIcons();
                Stripes=new Stripe[parts];
                for (int i=0; i<parts; i++)
                    Stripes[i]=new Stripe(pixels,plain,tiles.Length/(parts*96));
            }
            internal ResidentPreview Finish(bool shared)
            {
                int owned=0,done=0;
                foreach (var stripe in Stripes)
                {
                    if (stripe==null) return null;
                    owned+=stripe.Custom.Count;
                    done+=stripe.Drawn;
                    foreach (int index in stripe.Custom)
                    {
                        var tile=map[index];
                        if (!tile.hasBuilding()) continue;
                        var color=tile.building.getColorForMinimap(tile);
                        if ((Color)color!=(Color)Toolbox.clear) pixels[index]=color;
                    }
                }
                return new ResidentPreview(World.world.world_layer.texture,pixels)
                    { Split=true, ParallelIcons=done, OwnerIcons=owned, SharedTerrain=shared };
            }
            internal void Publish(SavedMap owner)
            {
                if (current==null) return;
                current.Owner=owner;
                current.Result=Finish(true);
            }
        }

        internal static Image Share(WorldTile[] map,int parts)
        {
            if (current==null || current.Claimed || !CanCopy() || !CanSplit(map)) return null;
            current.Claimed=true;
            return new Image(map,parts,current.Recycle);
        }

        static ResidentPreview AllPixels(WorldTile[] map)
        {
            const int parts=32;
            var image=new Image(map,parts);
            Action<int> draw=i=>
            {
                int end=(i+1)*map.Length/parts;
                var stripe=image.Stripes[i];
                for(int j=i*map.Length/parts; j<end; j++)
                {
                    var tile=map[j];
                    if(tile==null || tile.data.tile_id!=j) { image.Stripes[i]=null; return; }
                    stripe.Draw(tile,j);
                }
            };
            return ResidentDispatch.RunCapture(parts,draw,null) ? image.Finish(false) : null;
        }

        internal static ResidentPreview Capture()
        {
            var w = World.world;
            var layer = w.world_layer;
            var texture = layer.texture;
            if (w.tiles_dirty.Count == 0) return new ResidentPreview(texture);
            // Only the ground pixels are part of a save thumbnail. A forced
            // map redraw would also rerasterize all pending relief chunks and
            // upload two large textures behind the tabletop. Keep every dirty
            // marker intact for a later native draw or an open save window.
            if (CanCopy())
            {
                var map = w.tiles_list;
                if (CanSplit(map))
                {
                    var full = AllPixels(map);
                    if (full != null) return full;
                }
                var colors = (Color32[])layer.pixels.Clone();
                foreach (var tile in w.tiles_dirty)
                {
                    if (tile.hasBuilding())
                    {
                        var color = tile.building.getColorForMinimap(tile);
                        if ((Color)color != (Color)Toolbox.clear)
                        {
                            colors[tile.data.tile_id] = color;
                            continue;
                        }
                    }
                    colors[tile.data.tile_id] = tile.getColor();
                }
                return new ResidentPreview(texture,colors);
            }
            w.redrawMiniMap(true);
            return new ResidentPreview(texture);
        }

        internal void Write(string directory)
        {
            var point = new Color32[Small*Small];
            float dx = (float)width/Small, dy = (float)height/Small;
            for (int y=0; y<Small; y++)
            {
                int start = (int)(dy*y)*width;
                for (int x=0; x<Small; x++) point[y*Small+x] = rgba[(int)(start+dx*x)];
            }
            WriteFile(directory,"preview.png",rgba,width,height);
            WriteFile(directory,"preview_small.png",point,Small,Small);
        }

        static void WriteFile(string dir,string file,Color32[] pixels,int w,int h)
        {
            var data = ImageConversion.EncodeArrayToPNG(pixels,GraphicsFormat.R8G8B8A8_UNorm,(uint)w,(uint)h);
            if (data == null || data.Length < 33 || data[0] != 137 || data[1] != 80 || data[2] != 78 || data[3] != 71)
                throw new InvalidDataException("PNG encoding failed");
            using (var output = new FileStream(Path.Combine(dir,file),FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                output.Write(data,0,data.Length);
                output.Flush(true);
            }
        }
    }
}

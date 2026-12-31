using UnityEngine;

namespace CK3TabletopMod
{
    public static partial class CK3NationalFlagSystem
    {
        // Combat indicators may borrow the matching flag, but must never
        // rasterize 300x200 cloth, recursive cantons or seals on a game frame.
        internal static Texture2D PaintedBattleFlag(Kingdom realm)
        {
            if(!Enabled || !LiveCache.TryGetValue(realm.id,out var cached) ||
                cached?.Tex==null || cached.RenderedDesign==null)return null;
            return cached.RenderedDesign==KinBanner.Design(ArchiveFlag(realm,null)) ? cached.Tex : null;
        }
    }

    public partial class CK3LordPlayUI
    {
        // This is a passive part of the existing occupation layer. It does not
        // create a control ID, consume mouse events, or own a progress clock.
        struct SiegeFlag
        {
            struct Layer
            {
                internal Texture2D Image;
                Rect uv;
                Color tint;
                internal bool Read(string path,Color color)
                {
                    if(string.IsNullOrEmpty(path))return false;
                    var sprite=SpriteTextureLoader.getSprite(path);
                    if(sprite==null || sprite.texture==null ||
                        sprite.packed && sprite.packingRotation!=SpritePackingRotation.None)return false;
                    var rect=sprite.textureRect;
                    var source=sprite.texture;
                    if(rect.width<=0 || rect.height<=0 || source.width<=0 || source.height<=0)return false;
                    Image=source;
                    tint=color;
                    uv=new Rect(rect.x/source.width,rect.y/source.height,rect.width/source.width,rect.height/source.height);
                    return true;
                }
                internal void Paint(Rect area)
                {
                    GUI.color=tint;
                    GUI.DrawTextureWithTexCoords(area,Image,uv,true);
                }
            }
            Kingdom owner;
            int frame,background,icon,palette;
            Texture2D flag;
            Layer cloth,seal;
            bool missing,custom;

            bool Native(Kingdom side)
            {
                string group=side.getActorAsset()?.banner_id;
                if(string.IsNullOrEmpty(group) || background<0 || icon<0)return false;
                var set=AssetManager.kingdom_banners_library?.get(group);
                if(set?.backgrounds==null || set.icons==null ||
                    set.backgrounds.Count==0 || set.icons.Count==0)return false;
                var colors=side.getColor();
                return colors!=null &&
                    cloth.Read(set.backgrounds[background<set.backgrounds.Count?background:0],colors.getColorMainSecond()) &&
                    seal.Read(set.icons[icon<set.icons.Count?icon:0],colors.getColorBanner());
            }

            internal bool Get(Kingdom side)
            {
                int now=Time.frameCount;
                var state=side.data;
                if(ReferenceEquals(owner,side) && now>=frame && now-frame<30 &&
                    background==state.banner_background_id && icon==state.banner_icon_id && palette==state.color_id &&
                    custom==CK3NationalFlagSystem.Enabled)
                {
                    if(missing)return false;
                    if(flag!=null || cloth.Image!=null && seal.Image!=null)return true;
                }
                owner=side;
                background=state.banner_background_id;
                icon=state.banner_icon_id;
                palette=state.color_id;
                frame=now;
                custom=CK3NationalFlagSystem.Enabled;
                cloth=seal=default;
                try { flag=CK3NationalFlagSystem.PaintedBattleFlag(side); }
                catch(System.Exception) { flag=null; }
                try { missing=flag==null && !Native(side); }
                catch(System.Exception) { missing=true; }
                return !missing;
            }

            internal void Paint(float x,float y)
            {
                if(flag!=null)
                {
                    GUI.color=Color.white;
                    GUI.DrawTexture(new Rect(x,y,30,20),flag);
                    return;
                }
                var rect=new Rect(x+5,y,20,20);
                cloth.Paint(rect);
                seal.Paint(rect);
            }
        }

        long _siegeCity=-1;
        SiegeFlag _siegeLeft,_siegeRight;
        GUIStyle _siegeText;
        readonly GUIContent _siegeWords=new GUIContent();
        int _siegeLabel=-1;

        bool LocateSiege(ref Rect rect,float bottom)
        {
            float y=rect.y;
            for(int k=0;k<5;k++)
            {
                rect.y=y+BattleClearance.Row(k)*27;
                if(!FreePlate(rect,bottom,out var gap))continue;
                int j=0;
                if(_clearanceFrame==Time.frameCount)
                    while(j<_clearance.Count && !_clearance[j].Overlaps(gap.x,gap.y,gap.width,gap.height))j++;
                if(_clearanceFrame!=Time.frameCount || j==_clearance.Count)return true;
            }
            return false;
        }

        void DrawSiegeCaption(CK3Warfare3DRenderer war,Camera cam,float bottom)
        {
            if(Event.current.type!=EventType.Repaint)return;
            long previous=_siegeCity;
            _siegeCity=-1;
            if(war==null || !CK3Warfare3DRenderer.OwnsCaptureZones ||
                !war.Front.Nearest(cam,previous,bottom,out var s))return;
            bool zh=CK3InstitutionSystem.L("中","En")=="中";
            float width=zh?150f:170f;
            float lift=Mathf.Clamp(s.Cell*5f,56f,115f);
            var area=new Rect(Mathf.Round(s.X-width*.5f),Mathf.Round(s.Y-lift-13f),width,26f);
            if(!LocateSiege(ref area,bottom))return;
            var realms=World.world.kingdoms;
            var attacker=CK3Warfare3DRenderer.VisibleRealm(realms?.get(s.Attacker));
            var defender=CK3Warfare3DRenderer.VisibleRealm(realms?.get(s.Defender));
            if(attacker==null || defender==null || attacker==defender)return;
            var left=_siegeLeft.Get(attacker);
            var right=_siegeRight.Get(defender);
            if(!left || !right)return;
            _siegeCity=s.City;
            bool relief=s.Phase==OccupationPhase.Relief;
            bool rival=s.Phase==OccupationPhase.Challenge;
            int percent=Mathf.Clamp(Mathf.FloorToInt(s.Progress*100f),0,99);
            int key=percent+((int)s.Phase)*100+(zh?400:0);
            if(_siegeText==null)
            {
                _siegeText=new GUIStyle(_bodyStyle){alignment=TextAnchor.MiddleCenter,
                    fontSize=13,fontStyle=FontStyle.Bold,padding=new RectOffset(),wordWrap=false,
                    clipping=TextClipping.Clip};
                _siegeText.normal.background=null;
            }
            var color=relief?new Color32(150,244,236,255):
                rival?new Color32(255,183,116,255):new Color32(255,224,149,255);
            if(_siegeLabel!=key)
            {
                string action=relief?(zh?"光复":"Relief"):rival?(zh?"争夺":"Contest"):(zh?"攻城":"Siege");
                _siegeWords.text=action+" "+percent+"%";
                _siegeText.normal.textColor=color;
                _siegeLabel=key;
            }
            var old=GUI.color;
            var pixel=Texture2D.whiteTexture;
            GUI.color=new Color32(36,28,24,248);
            GUI.DrawTexture(area,pixel);
            GUI.color=new Color32(181,147,88,255);
            GUI.DrawTexture(new Rect(area.x+1,area.y+1,width-2,24),pixel);
            GUI.color=new Color32(26,37,38,255);
            GUI.DrawTexture(new Rect(area.x+2,area.y+2,width-4,22),pixel);
            GUI.color=Color.white;
            _siegeLeft.Paint(area.x+4,area.y+3);
            _siegeRight.Paint(area.xMax-34,area.y+3);
            GUI.color=Color.white;
            _siegeText.Draw(new Rect(area.x+35,area.y,width-81,26),_siegeWords,false,false,false,false);
            // The same direction is used for attack, relief and a third claimant.
            GUI.color=color;
            float x=area.xMax-44,y=area.y+8;
            GUI.DrawTexture(new Rect(x-4,y+4,5,2),pixel);
            for(int n=0;n<3;n++)
                GUI.DrawTexture(new Rect(x+n*2,y+n*2,2,10-n*4),pixel);
            GUI.color=old;
        }
    }
}

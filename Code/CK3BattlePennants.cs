using UnityEngine;

namespace CK3TabletopMod
{
    public partial class CK3LordPlayUI
    {
        internal int VisibleStandards { get; private set; }
        CK3BattleTactics.Division _armyPreview=new CK3BattleTactics.Division();
        const int BannerW=23, BannerH=18, BannerCells=5;
        const double OrderLifetime=12;
        const int MaxStandards=MaxBadges;
        readonly long[] _battleArmies=new long[MaxStandards];
        int _standardsFrame=-1;
        long _pressedArmy=-1;

        internal bool HasVisibleStandard(long id)
        {
            if(_standardsFrame<Time.frameCount-1)return false;
            for(int i=0;i<VisibleStandards;i++)if(_battleArmies[i]==id)return true;
            return false;
        }

        internal void ClearBattlePreview()
        {
            _armyPreview=new CK3BattleTactics.Division();
            _clearanceFrame=-1;
            _clearance.Clear();
            _feetFrame=-1;
            _feetArmy=-1;
            _postFeet.Clear();
            _readArmy=_pressedArmy=_stationArmy=-1;
            _stationStatus=null;
            System.Array.Clear(_badgeTitles,0,_badgeTitles.Length);
            VisibleStandards=0;
            _standardsFrame=-1;
            _armyGlyphsReady=false;
        }
        Texture2D _formationSheet;
        GUIStyle _armyChoice, _armyChoiceOn;
        long _readArmy=-1;
        string _armyHeading,_homeName,_strength;
        int _readMelee=-1, _readBows=-1, _readCount=-1;
        bool _readChinese;

        Texture2D _stationSheet;
        long _stationArmy=-1;
        int _stationFrame=-1, _inPlace, _onOrder;
        BattleShape _lastShape;
        bool _postChinese;
        string _stationStatus;

        // A hollow gold point for infantry, an open turquoise diamond for
        // archers. The small, filled version sits below a soldier's feet.
        // Rotate eight small points once. The diamond and the two filled
        // marks stay upright. The sheet fits in less than 24 KiB.
        const int StationCells=11;
        static Texture2D MakeStationSheet()
        {
            const int size=23;
            var sheet=new Texture2D(size*StationCells,size,TextureFormat.RGBA32,false)
            {
                name="CK3 Rally Stations", filterMode=FilterMode.Point,
                wrapMode=TextureWrapMode.Clamp, hideFlags=HideFlags.HideAndDontSave
            };
            var pixels=new Color32[size*size*StationCells];
            var edge=new Color32(36,24,17,221);
            for(int cell=0;cell<StationCells;cell++)
            {
                bool ranged=cell>=9, held=cell==8 || cell==10;
                float angle=cell*45f*Mathf.Deg2Rad;
                float sin=Mathf.Sin(angle),cos=Mathf.Cos(angle);
                var fill=ranged?new Color32(102,242,221,252):new Color32(255,216,105,252);
                var glint=ranged?new Color32(199,255,243,255):new Color32(255,246,193,255);
                for(int y=-10;y<=10;y++)
                for(int x=-10;x<=10;x++)
                {
                    int ax=Mathf.Abs(x),ay=Mathf.Abs(y);
                    int d;
                    if(held)
                        d=ranged?ax+ay*2-6:Mathf.Max(ax-7,ay*2-2);
                    else if(ranged)d=Mathf.Abs(ax+ay*2-8)-2;
                    else
                    {
                        int across=Mathf.Abs(Mathf.RoundToInt(x*cos+y*sin));
                        int down=Mathf.RoundToInt(-x*sin+y*cos);
                        d=Mathf.Max(across-9,Mathf.Abs(2*down-across+5)-2);
                    }
                    if(d>2)continue;
                    var ink=d>0 ? edge : y>0 ? fill : glint;
                    pixels[(11-y)*size*StationCells+cell*size+11+x]=ink;
                }
            }
            sheet.SetPixels32(pixels);
            sheet.Apply(false,true);
            return sheet;
        }

        // Only the current player order needs screen positions. Native
        // sprites may have moved or been raised above their terrain tile.
        // Keep value types only, and never read last frame's positions.
        readonly System.Collections.Generic.Dictionary<long,Vector3> _postFeet=
            new System.Collections.Generic.Dictionary<long,Vector3>(32);
        int _feetFrame=-1;
        long _feetArmy=-1;

        void LookupFeet(Army army)
        {
            int frame=Time.frameCount;
            if(_feetFrame==frame && _feetArmy==army.id)return;
            _feetFrame=frame;
            _feetArmy=army.id;
            _postFeet.Clear();
            var units=World.world.units;
            var list=units?.visible_units;
            var data=units?.render_data;
            if(list?.array==null || data?.positions==null || data.has_normal_render==null)return;
            int n=System.Math.Min(list.count,list.array.Length);
            n=System.Math.Min(n,System.Math.Min(data.positions.Length,data.has_normal_render.Length));
            for(int i=0;i<n;i++)
            {
                var a=list.array[i];
                if(a?.army!=army || !data.has_normal_render[i] || a.data==null)continue;
                _postFeet[a.id]=data.positions[i];
            }
        }

        internal float RallyDetail(Camera cam,Army army,Actor captain,ref Vector3 foot)
        {
            if(!TabletopConfig.BattlePennants || !CK3BattleTactics.Enabled ||
               !CK3BattleTactics.Active.TryGetValue(army.id,out var d) ||
               d.Stations==null || d.Stations.Count==0 || d.Captain!=captain ||
               !d.Valid(army,captain,army.getKingdom()) ||
               !CK3BattleTactics.RallyCurrent(d,World.world.getCurWorldTime()))return 0f;
            var a=cam.WorldToScreenPoint(foot);
            if(a.z<.1f)return 0f;
            float detail=BattlePost.Detail(Vector2.Distance(a,cam.WorldToScreenPoint(foot+Vector3.right)));
            if(detail<=0f)return 0f;
            LookupFeet(army);
            if(!_postFeet.TryGetValue(captain.id,out var actual))return 0f;
            foot=Vector3.Lerp(foot,actual,detail);
            return detail;
        }

        static float RallyGround(float x,float y,bool terrain)
        {
            if(!terrain)return 0f;
            var surface=CK3Terrain3DRenderer.SpriteSurface;
            if(surface==null || !CK3Terrain3DRenderer.FastElevationActive)
                return CK3Terrain3DRenderer.Instance.SampleEntityZ(x,y);
            return TabletopStageManager.MapPlaneZ-
                surface.Top(x,y,x,y)*CK3Terrain3DRenderer.FastHeightMul;
        }

        // Render a single selected, player-owned rendezvous. The order holds
        // only successful destinations within ten tiles of its anchor. Read
        // the native task and tile again, including after a death or capture.
        void DrawRallyPosts()
        {
            _stationFrame=-1;
            long armyId=CK3LordPlaySystem.SelectedArmyId;
            if(armyId<=0 || Event.current.type!=EventType.Repaint || !TabletopConfig.BattlePennants ||
                !CK3BattleTactics.Enabled || ArmyInputBlocked() ||
                !CK3BattleTactics.Active.TryGetValue(armyId,out var d) ||
                d.Stations==null || d.Stations.Count==0 || d.Rally==null ||
                !CK3LordPlaySystem.IsPlayerArmy(d.Army) ||
                !CK3BattleTactics.RallyCurrent(d,World.world.getCurWorldTime()) ||
                d.Captain.city!=d.Army.getCity() || d.Captain.city.id!=d.RallyCity ||
                !d.Valid(d.Army,d.Army.getCaptain(),d.Army.getKingdom()))return;
            // The captain's march ends upon arrival. Followers still have
            // individual active jobs. Keep those indicators until their wait
            // ends or the player replaces the order, never through combat.
            if(CK3LordPlaySystem.TryGetArmyOrder(armyId,out var order))
            {
                if(order.TargetCityId>0 || order.TargetX!=d.Rally.x || order.TargetY!=d.Rally.y)return;
            }
            else
            {
                if(d.Captain.current_tile!=d.Rally || !CK3BattleTactics.Ground(d.Rally,d.Rally))return;
                var owner=d.Rally.zone.city?.kingdom;
                if(owner!=null && (owner.data==null || owner.isEnemy(d.Captain.kingdom)))return;
            }
            var control=TabletopCameraController.Instance;
            if(control!=null && control.IsYieldingToExternalCamera)return;
            if(PaperMapRenderer.Instance!=null && PaperMapRenderer.Instance.CurrentPaperLerp>=.55f)return;
            var cam=World.world.camera;
            if(cam==null || World.world.units==null)return;
            bool terrain=control!=null && control.IsPerspectiveActive && CK3Terrain3DRenderer.Instance!=null;
            float ax=d.Rally.x+.5f, ay=d.Rally.y+.5f;
            float az=RallyGround(ax,ay,terrain);
            var center=cam.WorldToScreenPoint(new Vector3(ax,ay,az));
            if(center.z<.1f)return;
            var next=cam.WorldToScreenPoint(new Vector3(ax+1,ay,az));
            float cell=Vector2.Distance(center,next);
            int size=BattlePost.Size(cell);
            if(size==0)return;
            float bottom=VanillaTabToggleController.GetVanillaBottomBarTopGuiY();
            int width=Screen.width,height=Screen.height;
            if(bottom<=44f || center.x< -cell*14 || center.x>width+cell*14 ||
               center.y<height-bottom-cell*14 || center.y>height+cell*14)return;
            if(_stationSheet==null)_stationSheet=MakeStationSheet();
            LookupFeet(d.Army);
            var forward=cam.WorldToScreenPoint(new Vector3(ax+d.RallyDx,ay+d.RallyDy,az));
            int point=BattlePost.Direction(forward.x-center.x,forward.y-center.y);
            int held=0,total=0;
            for(int i=0;i<d.Stations.Count;i++)
            {
                var post=d.Stations[i];
                var a=World.world.units.get(post.Unit);
                if(!CK3BattleTactics.Alive(a) || a.id!=post.Unit || a.army!=d.Army ||
                    a.kingdom!=d.Captain.kingdom || a.current_tile==null ||
                    a.has_attack_target || a.attackedBy!=null || a.isInsideSomething())continue;
                var tile=World.world.GetTile(post.X,post.Y);
                if(!CK3BattleTactics.Ground(tile,d.Rally))continue;
                var path=a.current_path;
                bool moving=a.tile_target==tile || path!=null && path.Count!=0 && path[path.Count-1]==tile;
                int status=post.Check(a.ai?.task?.id==CK3BattleTactics.RallyWait,
                    a.current_tile==tile,moving,a.tile_target!=null && a.tile_target!=tile);
                if(status<0)continue;
                total++;
                held+=status;
                if(!tile.zone.visible)continue;
                float x=post.X+.5f,y=post.Y+.5f;
                if(status!=1 || !_postFeet.TryGetValue(post.Unit,out var anchor))
                    anchor=new Vector3(x,y,RallyGround(x,y,terrain));
                var v=cam.WorldToScreenPoint(anchor);
                float left=Mathf.Round(v.x-size*.5f);
                float top=Mathf.Round(height-v.y-size*.5f+(status==1?BattlePost.Underfoot(cell):0f));
                if(v.z<.1f || top<36 || top+size>bottom || left<0 || left+size>width)continue;
                int glyph=post.Bow?9+status:status==0?point:8;
                const float unit=1f/StationCells;
                GUI.DrawTextureWithTexCoords(new Rect(left,top,size,size),_stationSheet,
                    new Rect(glyph*unit,0f,unit,1f));
            }
            if(total==0)return;
            bool zh=CK3InstitutionSystem.L("中","En")=="中";
            if(_stationArmy!=armyId || _inPlace!=held || _onOrder!=total ||
               _lastShape!=d.RallyShape || _postChinese!=zh || _stationStatus==null)
            {
                _stationArmy=armyId;
                _inPlace=held;
                _onOrder=total;
                _lastShape=d.RallyShape;
                _postChinese=zh;
                string shape=ShapeName((int)d.RallyShape,zh);
                _stationStatus=zh?$"{shape} · 到位 {held}/{total}   金近战 · 青远程":$"{shape} · {held}/{total} in position";
            }
            _stationFrame=Time.frameCount;
        }


        // A selection made on the map remains actionable even when the inbox,
        // realm goals or the list of other armies have been scrolled away.
        void DrawSelectedArmyOrders()
        {
            long id=CK3LordPlaySystem.SelectedArmyId;
            if (id<=0 || !CK3BattleTactics.Enabled) return;
            var army=World.world.armies?.get(id);
            if(!CK3LordPlaySystem.IsPlayerArmy(army) || army.id!=id ||
               army.units==null || army.units.Count==0)return;
            if(_armyChoice==null)
            {
                _armyChoice=new GUIStyle(_btnStyle){padding=new RectOffset(2,2,2,2)};
                _armyChoiceOn=new GUIStyle(_btnActiveStyle){padding=new RectOffset(2,2,2,2)};
            }

            var panel=GUILayoutUtility.GetRect(10f,95f,GUILayout.ExpandWidth(true));
            var choice=CK3BattleTactics.Preference(army,CK3LordPlaySystem.PlayerKingdomId);
            var d=CK3BattleTactics.Inspect(army,_armyPreview);
            // Don't update a live division or change its refit schedule from
            // OnGUI. A previously active army can remain idle after a transfer.
            if(d!=null && d!=_armyPreview)
                _armyPreview.Update(army,d.Captain,army.getKingdom(),World.world.getCurWorldTime());
            bool zh=CK3InstitutionSystem.L("中","En")=="中";
            string city=army.getCity().name;
            int close=d==null ? -1 : _armyPreview.Close;
            int bows=d==null ? -1 : _armyPreview.Ranged;
            if(_readArmy!=id || _readChinese!=zh || _homeName!=city || _readCount!=army.units.Count ||
               _readMelee!=close || _readBows!=bows)
            {
                _readArmy=id;
                _readChinese=zh;
                _homeName=city;
                _readCount=army.units.Count;
                _readMelee=close;
                _readBows=bows;
                var home=Shorten(city,6);
                _armyHeading=zh?$"{home}军团 · {_readCount} 人":$"{home} · {_readCount} troops";
                _strength=d==null ? (zh?"等待队长归队":"Waiting for commander") :
                    (zh?$"随队兵力   近战 {close}    远程 {bows}":$"Rank and file   {close} melee   {bows} ranged");
            }
            GUI.Box(panel,GUIContent.none,_sectionStyle);
            float left=panel.x+7,top=panel.y+3;
            GUI.Label(new Rect(left,top,panel.width-85,19),_armyHeading,_titleStyle);
            GUI.Label(new Rect(panel.xMax-76,top+2,72,17),zh?"右键下令":"Right-click",_mutedStyle);
            GUI.Label(new Rect(left,top+18,panel.width-14,17),_strength,_bodyStyle);
            bool enabled=GUI.enabled;
            try
            {
                if(ArmyInputBlocked())GUI.enabled=false;
                Choice(army,panel,choice,BattleStance.Auto,"自动","Auto");
                Choice(army,panel,choice,BattleStance.Line,"列阵","Line");
                Choice(army,panel,choice,BattleStance.Pincer,"包抄","Flank");
                Choice(army,panel,choice,BattleStance.Screen,"护射","Guard");
            }
            finally { GUI.enabled=enabled; }

            // The highlighted preference can differ from the deployed shape.
            var preview=BattleRanks.Choose(choice,close,bows,true,true);
            string state;
            if(d!=null && RecentOrder(d,World.world.getCurWorldTime()))
            {
                if(d.Shape==BattleShape.Column)state=zh?"当前 · 纵队行军":"Now · Marching in column";
                else if(d.Shape==BattleShape.Pincer)state=zh?"当前 · 中军牵制，两翼包抄":"Now · Centre holds, wings advance";
                else if(d.Shape==BattleShape.Screen)state=zh?"当前 · 前卫护射，后排齐进":"Now · Screening ranged troops";
                else state=zh?"当前 · 横阵展开":"Now · Deploying in line";
            }
            else if(d!=null && choice==BattleStance.Screen && preview==BattleShape.Line)
                state=zh?"暂无远程兵 · 展开时改用横阵":"No ranged troops · deploy in line";
            else if(d!=null && choice==BattleStance.Pincer && preview==BattleShape.Line)
                state=zh?"近战不足 7 人 · 展开时改用横阵":"Under 7 melee · deploy in line";
            else state=zh?"待命 · 下次移动时按地形布阵":"Ready · Forms on next movement";
            if(_stationArmy==army.id && _stationFrame==Time.frameCount && _stationStatus!=null)
                state=_stationStatus;
            GUI.Label(new Rect(left,top+67,panel.width-14,19),state,_mutedStyle);
        }

        static Rect OrderRect(Rect card,BattleStance order)
        {
            const float gap=3f;
            float w=Mathf.Floor((card.width-12-3*gap)*.25f);
            float x=card.x+Mathf.Floor((card.width-4*w-3*gap)*.5f);
            return new Rect(x+(int)order*(w+gap),card.y+41,w,25);
        }

        void Choice(Army army,Rect card,BattleStance current,BattleStance order,string zh,string en)
        {
            if(GUI.Button(OrderRect(card,order),CK3InstitutionSystem.L(zh,en),current==order?_armyChoiceOn:_armyChoice) &&
                order!=current && !CK3BattleTactics.Command(army,order) && TabletopControlUI.Instance!=null)
                TabletopControlUI.Instance.ShowToast(CK3InstitutionSystem.L(
                    "军团指令未能保存，已保留原设置。","Army order could not be saved. Previous settings kept."));
        }

        internal static bool RecentOrder(CK3BattleTactics.Division d,double now)
        {
            if(now<d.LastOrder || now-d.LastOrder>OrderLifetime && !CK3BattleTactics.RallyCurrent(d,now) ||
                d.Army?.data==null || !d.Army.isAlive() ||
                d.Army.getCaptain()!=d.Captain || !CK3BattleTactics.Alive(d.Captain) ||
                d.Captain.army!=d.Army || d.Captain.kingdom?.data==null ||
                d.Captain.kingdom.asset==null || !d.Captain.kingdom.isAlive() ||
                d.Army.getKingdom()!=d.Captain.kingdom ||
                !d.Valid(d.Army,d.Captain,d.Captain.kingdom))return false;
            if(d.Captain.has_attack_target || d.Captain.city?.target_attack_zone!=null ||
                CK3BattleTactics.RallyCurrent(d,now))return true;
            var bearer=d.Bearer;
            return CK3BattleTactics.Alive(bearer) && bearer.id==d.BearerId &&
                bearer.army==d.Army && bearer.kingdom==d.Captain.kingdom &&
                (bearer.city?.target_attack_zone!=null || bearer.has_attack_target);
        }

        // Pixel-standard silhouettes are tied to the most recent real order.
        // A single tiny atlas serves every realm. The last cell is the dye mask.
        static Texture2D MakeFormationSheet()
        {
            const int width=BannerW*BannerCells;
            var sheet=new Texture2D(width,BannerH,TextureFormat.RGBA32,false)
            {
                name="CK3 Formation Standards",
                wrapMode=TextureWrapMode.Clamp,
                filterMode=FilterMode.Point,
                hideFlags=HideFlags.HideAndDontSave
            };
            var art=new Color32[width*BannerH];
            var edge=new Color32(33,20,16,255);
            var brass=new Color32(182,127,52,255);
            var gold=new Color32(255,219,120,255);
            var ink=new Color32(37,31,34,246);
            var pearl=new Color32(255,237,182,255);
            var bow=new Color32(108,224,210,255);
            var white=new Color32(255,255,255,255);
            void Pixel(int cell,int x,int y,Color32 color)
            {
                art[(BannerH-1-y)*width+cell*BannerW+x]=color;
            }
            for(int c=0;c<4;c++)
            {
                for(int y=0;y<14;y++)
                for(int x=0;x<BannerW;x++)
                {
                    int d=Mathf.Min(Mathf.Min(y,13-y),Mathf.Min(x,BannerW-1-x));
                    if((x==0 || x==BannerW-1) && (y==0 || y==13))continue;
                    Pixel(c,x,y,d==0?edge:d==1?(y==1?gold:brass):ink);
                    if(d>=2 && (x<=3 || x>=BannerW-4))Pixel(4,x,y,white);
                }
                for(int j=0;j<4;j++)
                for(int x=8+j;x<=14-j;x++)
                {
                    Pixel(c,x,14+j,(x==8+j || x==14-j)?edge:gold);
                    if(x>8+j && x<14-j && j<2)Pixel(4,x,14+j,white);
                }
                void Dot(int x,int y,Color32 value)
                {
                    Pixel(c,x,y,value);
                    Pixel(c,x+1,y,value);
                    Pixel(c,x,y+1,value);
                    Pixel(c,x+1,y+1,value);
                }
                var shape=(BattleShape)c;
                if(shape==BattleShape.Column)
                {
                    for(int j=0;j<3;j++)
                    {
                        Dot(9,3+j*3,j==2?bow:pearl);
                        Dot(12,3+j*3,j==2?bow:pearl);
                    }
                }
                else
                {
                    for(int j=0;j<4;j++)
                    {
                        bool outside=j==0 || j==3;
                        int y=shape==BattleShape.Pincer && !outside ? 6 : 3;
                        Dot(6+j*3,y,pearl);
                        if(shape==BattleShape.Screen && outside)Dot(6+j*3,6,pearl);
                    }
                    Dot(9,9,bow); Dot(12,9,bow);
                    if(shape==BattleShape.Line){Dot(6,9,bow);Dot(15,9,bow);}
                }
            }
            sheet.SetPixels32(art);
            sheet.Apply(false,true);
            return sheet;
        }

        // One interactive plate per army. Its left inset holds the actual
        // formation glyph; the text and icon move together when crowded.
        const int MaxBadges=28;
        struct BadgeTitle
        {
            internal long ArmyId;
            internal string Name,Label;
            internal int Strength,Mode;
            internal bool Chinese,Ordered,Selected;
            internal float Width;
        }
        readonly BadgeTitle[] _badgeTitles=new BadgeTitle[MaxBadges*2];
        readonly long[] _activePlates=new long[MaxBadges];
        int _activePlateCount;

        bool AlreadyShown(long id)
        {
            for(int i=0;i<_activePlateCount;i++)if(_activePlates[i]==id)return true;
            return false;
        }
        readonly GUIStyle[] _orderStyle=new GUIStyle[4];
        readonly GUIContent _badgeSample=new GUIContent();

        static string ShapeName(int mode,bool zh)
        {
            switch((BattleShape)mode)
            {
                case BattleShape.Column:return zh?"纵队":"Column";
                case BattleShape.Pincer:return zh?"包抄":"Flank";
                case BattleShape.Screen:return zh?"护射":"Guard";
                default:return zh?"横阵":"Line";
            }
        }

        readonly System.Collections.Generic.List<BattleClearance> _clearance=
            new System.Collections.Generic.List<BattleClearance>(32);
        int _clearanceFrame=-1;
        long _clearanceArmy=-1;
        double _clearanceOrder;

        void ReserveRanks(Camera cam,double now,float paper)
        {
            long id=CK3LordPlaySystem.SelectedArmyId;
            if(id<=0 || paper>=.55f || !CK3BattleTactics.Active.TryGetValue(id,out var d) ||
               d.Stations==null || d.Stations.Count==0 || !CK3BattleTactics.RallyCurrent(d,now) ||
               !CK3LordPlaySystem.IsPlayerArmy(d.Army) ||
               !d.Valid(d.Army,d.Army.getCaptain(),d.Army.getKingdom()))
            {
                _clearanceFrame=-1;
                _clearance.Clear();
                return;
            }
            int frame=Time.frameCount;
            if(_clearanceFrame==frame && _clearanceArmy==id && _clearanceOrder==d.RallyAt)return;
            _clearanceFrame=frame;
            _clearanceArmy=id;
            _clearanceOrder=d.RallyAt;
            _clearance.Clear();
            var control=TabletopCameraController.Instance;
            bool terrain=control!=null && control.IsPerspectiveActive && CK3Terrain3DRenderer.Instance!=null;
            float x=d.Rally.x+.5f,y=d.Rally.y+.5f;
            var anchor=new Vector3(x,y,RallyGround(x,y,terrain));
            var center=cam.WorldToScreenPoint(anchor);
            if(center.z<.1f)return;
            float cell=Vector2.Distance(center,cam.WorldToScreenPoint(anchor+Vector3.right));
            if(BattlePost.Size(cell)==0)return;
            float edge=cell*14f;
            int w=Screen.width,h=Screen.height;
            if(center.x< -edge || center.x>w+edge || center.y< -edge || center.y>h+edge)return;
            _clearance.Add(new BattleClearance(center.x,h-center.y,cell));
            for(int i=0;i<d.Stations.Count;i++)
            {
                var p=d.Stations[i];
                x=p.X+.5f;y=p.Y+.5f;
                var pt=cam.WorldToScreenPoint(new Vector3(x,y,RallyGround(x,y,terrain)));
                if(pt.z>.1f)_clearance.Add(new BattleClearance(pt.x,h-pt.y,cell));
            }
        }

        readonly System.Collections.Generic.List<RiderClearance> _saddles =
            new System.Collections.Generic.List<RiderClearance>(8);

        bool FreePlate(Rect plate,float bottom,out Rect gap)
        {
            gap=new Rect(plate.x-1,plate.y-1,plate.width+2,plate.height+2);
            if(plate.x<2 || plate.xMax>Screen.width-2 || plate.y<43 || plate.yMax>bottom ||
                TabletopControlUI.OverlapsControlUI(plate) ||
                CK3InstitutionPanelUI.OverlapsPanelUI(plate) ||
                MapModeBridge.OverlapsQuickBar(plate) ||
                _rulerCardRect.width>1 && _rulerCardRect.Overlaps(plate) ||
                _outlinerRect.width>1 && _outlinerRect.Overlaps(plate))return false;
            for(int i=0;i<_saddles.Count;i++)
                if(_saddles[i].Overlaps(gap.x,gap.y,gap.width,gap.height))return false;
            for(int i=0;i<_armyBadgeRects.Count;i++)if(_armyBadgeRects[i].Overlaps(gap))return false;
            return true;
        }

        bool PlacePlate(ref Rect plate,float bottom,bool selected)
        {
            if(plate.width+4>Screen.width)return false;
            float x=Mathf.Round(Mathf.Clamp(plate.x,2,Screen.width-plate.width-2));
            float home=Mathf.Round(plate.y);
            plate.x=x;
            int keep=-1;
            int attempts=_clearance.Count>0?13:7;
            for(int n=0;n<attempts;n++)
            {
                plate.y=home+BattleClearance.Row(n)*24;
                if(!FreePlate(plate,bottom,out var gap))continue;
                if(keep<0)keep=n;
                int j=0;
                while(j<_clearance.Count &&
                    !_clearance[j].Overlaps(gap.x,gap.y,gap.width,gap.height))j++;
                if(j==_clearance.Count)return true;
            }
            // A deep column can occupy the entire height of the search.
            // Try the nearest open side of its projected ranks. Only the
            // selected army may displace its control this far sideways.
            if(selected && _clearance.Count>0)
            {
                for(int n=0;n<attempts;n++)
                {
                    plate.y=home+BattleClearance.Row(n)*24;
                    if(plate.y<43 || plate.yMax>bottom)continue;
                    float lo=x,hi=x+plate.width;
                    for(int j=0;j<_clearance.Count;j++)
                        _clearance[j].Extend(ref lo,ref hi,plate.y-1,plate.height+2);
                    float left=Mathf.Floor(lo-plate.width-4),right=Mathf.Ceil(hi+4);
                    for(int side=0;side<2;side++)
                    {
                        plate.x=((x-left<=right-x)==(side==0))?left:right;
                        if(Mathf.Abs(plate.x-x)>Screen.width*.24f)continue;
                        if(FreePlate(plate,bottom,out _))return true;
                    }
                }
            }
            if(keep<0)return false;
            plate.x=x;
            plate.y=home+BattleClearance.Row(keep)*24;
            return true;
        }

        GUIStyle OrderStyle(int index,GUIStyle basis)
        {
            if(_orderStyle[index]==null)
                _orderStyle[index]=new GUIStyle(basis){padding=new RectOffset(30,5,1,1)};
            return _orderStyle[index];
        }

        void PaintStandard(Rect area,CK3BattleTactics.Division d,float paper)
        {
            if(Event.current.type!=EventType.Repaint || VisibleStandards>=MaxStandards)return;
            if(_formationSheet==null)_formationSheet=MakeFormationSheet();
            var old=GUI.color;
            try
            {
                float alpha=1f-Mathf.InverseLerp(.35f,.72f,paper);
                GUI.color=new Color(1,1,1,alpha);
                const float step=1f/BannerCells;
                GUI.DrawTextureWithTexCoords(area,_formationSheet,new Rect((int)d.Shape*step,0,step,1));
                var tint=d.Captain.kingdom.getColor()?.getColorMain()??Color.white;
                tint.a=alpha;
                GUI.color=tint;
                GUI.DrawTextureWithTexCoords(area,_formationSheet,new Rect(4*step,0,step,1));
                _battleArmies[VisibleStandards++]=d.ArmyId;
            }
            finally {GUI.color=old;}
        }

        bool ArmyPlate(int index,CK3Warfare3DRenderer.VisibleArmyMarker m,float gx,float gy,float bottom,
            CK3BattleTactics.Division d,float paper)
        {
            int mode=d==null?-1:(int)d.Shape;
            int type=m.IsSelected?0:m.IsPlayerOwned?1:m.IsPlayerEnemy?2:3;
            GUIStyle st=type==0?_badgeSelStyle:type==1?_badgeOwnStyle:type==2?_badgeEnemyStyle:_badgeNeutralStyle;
            if(mode>=0)st=OrderStyle(type,st);
            bool zh=mode>=0 && CK3InstitutionSystem.L("中","En")=="中";
            ref BadgeTitle row=ref _badgeTitles[index];
            if(row.Label==null || row.ArmyId!=m.ArmyId || row.Name!=m.KingdomName || row.Strength!=m.UnitCount ||
                row.Mode!=mode || row.Ordered!=m.HasOrder || row.Chinese!=zh || row.Selected!=m.IsSelected)
            {
                row.ArmyId=m.ArmyId; row.Name=m.KingdomName; row.Strength=m.UnitCount;
                row.Mode=mode; row.Ordered=m.HasOrder; row.Chinese=zh; row.Selected=m.IsSelected;
                string prefix=mode>=0?ShapeName(mode,zh):"◆";
                row.Label=prefix+" "+m.UnitCount+" | "+Shorten(m.KingdomName,6)+(m.HasOrder?" ▸":"");
                _badgeSample.text=row.Label;
                row.Width=Mathf.Clamp(Mathf.Ceil(st.CalcSize(_badgeSample).x)+10,mode>=0?108:72,208);
            }
            if(m.Saddle.Active)m.Saddle.Adjust(ref gx,ref gy,row.Width,bottom,Screen.width);
            var rect=new Rect(gx-row.Width*.5f,gy-11,row.Width,22);
            if(!PlacePlate(ref rect,bottom,m.IsSelected))return false;
            _armyBadgeRects.Add(rect);
            // Active plates can reorder while the mouse is held. The IMGUI
            // control at this screen position must still name the same army.
            var input=Event.current;
            if(input.type==EventType.MouseDown && input.button==0 && rect.Contains(input.mousePosition))
                _pressedArmy=m.ArmyId;
            bool clicked=GUI.Button(rect,row.Label,st) && input.button==0 && _pressedArmy==m.ArmyId;
            if(d!=null)PaintStandard(new Rect(rect.x+3,rect.y+2,BannerW,BannerH),d,paper);
            return clicked;
        }

        bool _armyGlyphsReady;
        void PrepareArmyLabels()
        {
            var realms=World.world.kingdoms?.list;
            if(realms==null || realms.Count==0)return;
            _armyGlyphsReady=true;
            // Build one bounded run for IMGUI's own 11 pt fallback fonts.
            // Read only names that already exist. Accessing the live name
            // getter here could assign a name to an uninitialised realm.
            var chars=new System.Text.StringBuilder(512);
            chars.Append("◆ 0123456789 | ▸ Column Line Flank Guard");
            if(CK3InstitutionSystem.L("中","En")=="中")chars.Append(" 纵队横阵包抄护射");
            for(int i=0;i<realms.Count && chars.Length<1016;i++)
            {
                var name=realms[i]?.data?.name;
                if(string.IsNullOrEmpty(name))continue;
                chars.Append(' ').Append(name,0,Mathf.Min(6,name.Length));
            }
            _badgeSample.text=chars.ToString();
            _badgeNeutralStyle.CalcSize(_badgeSample);
            _badgeSample.text=null;
        }

        void DrawBattlePlates(CK3Warfare3DRenderer war,Camera cam,float bottom,float paper)
        {
            if(!_armyGlyphsReady)PrepareArmyLabels();
            _saddles.Clear();
            if(war!=null)for(int i=0;i<war.VisibleArmies.Count;i++)
            {
                var saddle=war.VisibleArmies[i].Saddle;
                if(saddle.Active)_saddles.Add(saddle);
            }
            if(Event.current.type==EventType.Repaint)
            {
                VisibleStandards=0;
                _standardsFrame=Time.frameCount;
            }
            var control=TabletopCameraController.Instance;
            bool tactics=TabletopConfig.BattlePennants && CK3BattleTactics.Enabled && paper<.72f &&
                CK3BattleTactics.Active.Count!=0 && (control==null || !control.IsYieldingToExternalCamera);
            double now=tactics?World.world.getCurWorldTime():0;
            _activePlateCount=0;
            // An actor returning to view may have an older transform in the
            // 3D marker list. Use the actual live captain for active orders.
            // Reserve its plate here and suppress only that army's duplicate.
            if(tactics)
            {
                ReserveRanks(cam,now,paper);
                DrawActivePlates(cam,bottom,paper,now);
            }
            else
            {
                _clearanceFrame=-1;
                _clearance.Clear();
            }
            if(war==null || war.VisibleArmies.Count==0)return;
            int count=Mathf.Min(war.VisibleArmies.Count,MaxBadges);
            for(int pass=0;pass<3;pass++)
            for(int i=0;i<count;i++)
            {
                var m=war.VisibleArmies[i];
                if((m.IsSelected?0:m.IsPlayerOwned?1:2)!=pass || AlreadyShown(m.ArmyId))continue;
                var p=m.WorldPos;
                var v=cam.WorldToScreenPoint(new Vector3(p.x,p.y,p.z-2.6f));
                float x=v.x,y=Screen.height-v.y;
                if(v.z<=.1f || x<10 || x>Screen.width-10 || (!m.Saddle.Active && (y<42 || y>bottom-12)))continue;
                if(ArmyPlate(i,m,x,y,bottom,null,paper))SelectArmyPlate(m);
            }
        }

        internal static float BannerLift(float cell,float captainY,float height)
        {
            // Three ranks plus a little air above the head of the first.
            // When panning off the north edge keep the plate below the HUD.
            float high=Mathf.Clamp(height*.24f,24f,256f);
            float room=Mathf.Clamp(captainY-55f,24f,high);
            return Mathf.Clamp(cell*3.65f+5f,24f,room);
        }

        void DrawActivePlates(Camera camera,float bottom,float paper,double now)
        {
            var control=TabletopCameraController.Instance;
            bool terrain=control!=null && control.IsPerspectiveActive && CK3Terrain3DRenderer.Instance!=null;
            long selected=CK3LordPlaySystem.SelectedArmyId;
            for(int round=selected>0?0:1;round<=1;round++)
            foreach(var d in CK3BattleTactics.Active.Values)
            {
                if((d.ArmyId==selected)!=(round==0))continue;
                if(!RecentOrder(d,now) || d.Captain.current_tile?.zone?.visible!=true ||
                    d.Captain.isInsideSomething())continue;
                var p=d.Captain.current_position;
                float z=terrain?CK3Terrain3DRenderer.Instance.SampleEntityZ(p.x,p.y):0f;
                var v=camera.WorldToScreenPoint(new Vector3(p.x,p.y,z-2.6f));
                if(v.z<.1f || v.x<10 || v.x>Screen.width-10 || v.y<0 || v.y>Screen.height)continue;
                var b=camera.WorldToScreenPoint(new Vector3(p.x+1,p.y,z-2.6f));
                if((b-v).sqrMagnitude<25)continue;
                bool own=CK3LordPlaySystem.IsPlayerArmy(d.Army);
                var player=CK3LordPlaySystem.GetPlayerKingdom();
                var m=new CK3Warfare3DRenderer.VisibleArmyMarker
                {
                    ArmyId=d.ArmyId,KingdomId=d.RealmId,UnitCount=d.Army.units.Count,
                    KingdomName=d.Captain.kingdom.name,IsPlayerOwned=own,
                    IsPlayerEnemy=player!=null && player.isEnemy(d.Captain.kingdom),
                    HasOrder=own && CK3LordPlaySystem.TryGetArmyOrder(d.ArmyId,out _),
                    IsSelected=own && selected==d.ArmyId
                };
                int before=_armyBadgeRects.Count;
                // Keep one height for all four stances. Measuring the
                // moving front rank would make the click target bob between
                // IMGUI passes. Reserve its depth in projected tile units.
                float cell=Mathf.Sqrt((b-v).sqrMagnitude);
                if(CK3Cavalry.IsMounted(d.Captain))
                {
                    var foot=camera.WorldToScreenPoint(new Vector3(p.x,p.y,z));
                    m.Saddle=RiderClearance.Project(foot.x,Screen.height-foot.y,cell,Screen.width);
                }
                float lift=BannerLift(cell,Screen.height-v.y,Screen.height);
                if(ArmyPlate(MaxBadges+_activePlateCount,m,v.x,Screen.height-v.y-lift,bottom,d,paper))SelectArmyPlate(m);
                if(_armyBadgeRects.Count>before)_activePlates[_activePlateCount++]=d.ArmyId;
                if(_activePlateCount==MaxStandards)return;
            }
        }
    }
}

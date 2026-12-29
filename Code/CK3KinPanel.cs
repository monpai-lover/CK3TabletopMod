using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Page=CK3TabletopMod.CK3WanguoTheme;

namespace CK3TabletopMod
{
    internal sealed partial class CK3KinPanel : MonoBehaviour
    {
        static readonly Color Ink=Page.ColBookInk, Dim=Page.ColBookInkMuted, Paper=Page.ColBookPaper,
            Milk=Page.ColBookPaperLight, Red=Page.ColBookBtnActiveBg, Line=Page.ColBookLine,
            Bronze=Page.ColBookLineStrong, Green=new Color32(28,78,69,255), Gold=new Color32(239,206,138,255);
        const float W=1320,H=794;
        internal static CK3KinPanel Current {get;private set;}
        internal CK3KinQuery Query {get;private set;}
        internal long Selected {get;private set;}
        internal bool Origins {get;private set;}
        internal static bool Opened {get{return Current!=null;}}
        UnitWindow window;
        long owner;
        RectTransform book,body;
        static readonly Vector2 UpperLeft=new Vector2(0,1),Middle=new Vector2(.5f,.5f);
        static string L(string zh,string en){return CK3InstitutionSystem.L(zh,en);}

        static RectTransform Area(Transform parent,string name,float x,float y,float w,float h)
        {
            var r=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
            r.SetParent(parent,false);
            r.gameObject.layer=parent.gameObject.layer;
            r.anchorMin=r.anchorMax=r.pivot=UpperLeft;
            r.sizeDelta=new Vector2(w,h);
            r.anchoredPosition=new Vector2(x,-y);
            return r;
        }
        static Image Paint(RectTransform r,Color color,bool hit=false,Sprite sprite=null,Image.Type type=Image.Type.Simple)
        {
            var img=r.gameObject.AddComponent<Image>();
            img.raycastTarget=hit;
            img.color=color;
            img.sprite=sprite;
            img.type=type;
            return img;
        }
        static RectTransform Box(Transform parent,string name,float x,float y,float w,float h,Color color,bool hit=false)
        {
            var rt=Area(parent,name,x,y,w,h);
            Paint(rt,color,hit);
            return rt;
        }
        static void Frame(Transform parent,float x,float y,float w,float h)
        {
            // The theme's double-frame sprite has an opaque centre and some
            // installations import it without nine-slice borders.
            void Edge(float inset,float weight,Color tone)
            {
                float l=x+inset,t=y+inset,dx=w-inset*2,dy=h-inset*2;
                Box(parent,"FrameTop",l,t,dx,weight,tone);
                Box(parent,"FrameBottom",l,t+dy-weight,dx,weight,tone);
                Box(parent,"FrameLeft",l,t+weight,weight,dy-weight*2,tone);
                Box(parent,"FrameRight",l+dx-weight,t+weight,weight,dy-weight*2,tone);
            }
            Edge(0,2,Bronze);
            Edge(4,1,Line);
        }
        static Text Label(Transform parent,string text,float x,float y,float w,float h,int size,Color color,
            TextAnchor align=TextAnchor.MiddleLeft,bool bold=false,bool lines=false)
        {
            var label=Area(parent,"Label",x,y,w,h).gameObject.AddComponent<Text>();
            label.raycastTarget=false;
            label.supportRichText=false;
            label.color=color;
            label.font=Page.ResolveUiFont();
            label.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            label.alignment=align;
            label.fontSize=size;
            label.resizeTextMinSize=Math.Max(8,size*2/3);
            label.resizeTextMaxSize=size;
            label.resizeTextForBestFit=!lines;
            label.horizontalOverflow=HorizontalWrapMode.Wrap;
            label.verticalOverflow=VerticalWrapMode.Truncate;
            label.text=text??string.Empty;
            return label;
        }

        static Button Tap(RectTransform rect,UnityAction click)
        {
            var b=rect.gameObject.AddComponent<Button>();
            b.targetGraphic=rect.GetComponent<Graphic>();
            b.targetGraphic.raycastTarget=true;
            var colors=b.colors;
            colors.normalColor=Color.white;
            colors.highlightedColor=colors.selectedColor=new Color(1.18f,1.13f,.9f,1);
            colors.pressedColor=new Color(.77f,.71f,.61f,1);
            colors.disabledColor=new Color(.85f,.84f,.82f,.58f);
            colors.fadeDuration=.08f;
            b.colors=colors;
            if(click!=null)b.onClick.AddListener(click); else b.interactable=false;
            return b;
        }

        static Button ButtonAt(Transform parent,string name,string text,float x,float y,float w,float h,
            UnityAction click,int style=0,int size=19)
        {
            var bg=style==1?Red:style==2?Green:style==3?Page.ColBookCoverInner:Page.ColBookBtnBg;
            var r=Box(parent,name,x,y,w,h,bg,true);
            var b=Tap(r,click);
            var border=style==0?Bronze:new Color(1,.84f,.56f,.5f);
            Box(r,"Top",2,2,w-4,1,border);
            Box(r,"Bottom",2,h-3,w-4,1,border);
            Box(r,"Left",2,3,1,h-6,border);
            Box(r,"Right",w-3,3,1,h-6,border);
            Label(r,text,5,2,w-10,h-4,size,style!=0?Milk:click==null?Dim:Ink,TextAnchor.MiddleCenter,style!=0);
            return b;
        }
        static void Remove(RectTransform r)
        {
            if(r==null)return;
            r.gameObject.SetActive(false);
            Destroy(r.gameObject);
        }

        // Unit actions are serialized in windows/unit, in a separate right
        // rail. The live buttons acquire extra Canvas objects and listeners
        // in Start. Always instantiate the clean action from that same prefab.
        const string RailPath="Tabs Right",ActionName="CK3_OpenFamily";
        const string FamilyKey="ck3_kin_family_tab",HintKey="ck3_kin_family_tip";

        // init is shared by Awake and the asynchronous window preloader.
        // create can run after UnitWindow has already shown the first actor.
        [HarmonyPatch(typeof(ScrollWindow),nameof(ScrollWindow.init))]
        internal static class CreatePersonActions
        {
            static void Postfix(ScrollWindow __instance)
            {
                if(__instance.TryGetComponent<UnitWindow>(out var unit))InstallAction(unit,false);
            }
        }

        // Two parent silhouettes join a golden child. Only the sprite changes.
        // Keep clear pixels on the edge for the prefab's shadow and hover.
        static Sprite familyIcon;
        static Sprite FamilySprite()
        {
            if(familyIcon!=null && familyIcon.texture!=null)return familyIcon;
            string[] motif={
                "..KKKK....KKKK..",
                ".KWCCCK..KWPPRK.",
                ".KCCCTK..KPPRRK.",
                ".KCTTTK..KPRRRK.",
                "..KTTK....KRRK..",
                ".KCCCCK..KPPPPK.",
                "KCTTTTBKKPRRRRVK",
                "KTTBBBBKKRRVVVVK",
                ".KKYWKKKKKKWYKK.",
                "...OYYYYYYYYO...",
                "....OOYWWYOO....",
                ".....KWYYOK.....",
                ".....KYYOOK.....",
                "......KOOK......",
                ".....KWYYYK.....",
                "....KYYYYOOK....",
                "....KOOOOODK...."
            };
            const int side=20;
            var pixels=new Color32[side*side];
            for(int y=0;y<motif.Length;y++)
            for(int x=0;x<motif[y].Length;x++)
            {
                Color32 c;
                switch(motif[y][x])
                {
                    case 'K':c=new Color32(31,24,51,255);break;
                    case 'W':c=new Color32(255,255,224,255);break;
                    case 'C':c=new Color32(131,255,245,255);break;
                    case 'T':c=new Color32(19,214,208,255);break;
                    case 'B':c=new Color32(13,123,164,255);break;
                    case 'P':c=new Color32(255,174,199,255);break;
                    case 'R':c=new Color32(255,92,132,255);break;
                    case 'V':c=new Color32(172,43,98,255);break;
                    case 'Y':c=new Color32(255,225,80,255);break;
                    case 'O':c=new Color32(249,147,41,255);break;
                    case 'D':c=new Color32(201,83,31,255);break;
                    default:continue;
                }
                pixels[(side-1-2-y)*side+2+x]=c;
            }
            var texture=new Texture2D(side,side,TextureFormat.RGBA32,false)
            {
                name="CK3_KinPortraits",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp
            };
            texture.SetPixels32(pixels);
            texture.Apply(false,true);
            familyIcon=Sprite.Create(texture,new Rect(0,0,side,side),Middle,1,0,SpriteMeshType.FullRect);
            familyIcon.name=texture.name;
            return familyIcon;
        }

        static bool Eligible(Actor actor)
        {
            return actor?.data!=null && actor.asset!=null && !actor.asset.is_boat && actor.isAlive() &&
                !actor.isRekt() && !CK3NativeEngine.IsActive && TabletopConfig.Enabled;
        }

        static void InstallAction(UnitWindow page,bool showing)
        {
            var rail=page.transform.Find(RailPath) as RectTransform;
            if(rail==null || !rail.TryGetComponent<GridLayoutGroup>(out var grid))return;
            var button=rail.Find(ActionName);
            if(button==null)
            {
                var prefab=UnityEngine.Resources.Load<ScrollWindow>("windows/unit");
                if(prefab==null)return;
                var model=prefab.transform.Find(RailPath+"/Favorites")??prefab.transform.Find(RailPath+"/Nooshpere");
                if(model==null || !model.TryGetComponent<Button>(out _) || !model.TryGetComponent<TipButton>(out _) ||
                    model.Find("Icon")?.GetComponent<Image>()==null)return;
                var sprite=FamilySprite();
                button=UnityEngine.Object.Instantiate(model,rail,false);
                button.gameObject.SetActive(false);
                button.name=ActionName;
                button.Find("Icon").GetComponent<Image>().sprite=sprite;
                var label=button.Find("Text")?.GetComponent<LocalizedText>();
                if(label!=null)label.key=FamilyKey;
                var tip=button.GetComponent<TipButton>();
                tip.textOnClick=FamilyKey;
                tip.textOnClickDescription=HintKey;
                tip.text_description_2=tip.text_override_non_steam=tip.description_override_non_steam=string.Empty;
                tip.type="tip";
                tip.showOnClick=false;
                // Replace the serialized Favorites call before ButtonSfx,
                // DragOrderElement and TipButton register their own handlers.
                var action=button.GetComponent<Button>();
                action.onClick=new Button.ButtonClickedEvent();
                action.onClick.AddListener(()=>
                {
                    if(page==null || !page.isActiveAndEnabled || !Eligible(SelectedUnit.unit))return;
                    Tooltip.hideTooltipNow();
                    Open(page);
                });
            }
            if(!showing)return;
            bool visible=Eligible(SelectedUnit.unit);
            if(visible)
            {
                LocalizedTextManager.add(FamilyKey,L("家族","Family"),true);
                LocalizedTextManager.add(HintKey,L("查看族谱、血脉来源与生平档案。","View the family tree, ancestry and life records."),true);
            }
            if(visible==button.gameObject.activeSelf)return;
            // Give the standard grid one more row. Keep the top of the rail
            // fixed, including when switching to a boat or native-only mode.
            var bottom=rail.offsetMin;
            bottom.y+=(visible?-1:1)*(grid.cellSize.y+grid.spacing.y);
            rail.offsetMin=bottom;
            button.gameObject.SetActive(visible);
            LayoutRebuilder.MarkLayoutForRebuild(rail);
        }

        [HarmonyPatch(typeof(UnitWindow),nameof(UnitWindow.showMainInfo))]
        internal static class OnPersonPage
        {
            // Handles already preloaded windows and reuses a single action.
            static void Postfix(UnitWindow __instance){InstallAction(__instance,true);}
        }

        [HarmonyPatch(typeof(UnitWindow),"OnDisable")]
        internal static class OnPersonClose
        {
            static void Prefix(UnitWindow __instance){if(Current!=null && Current.window==__instance)Current.Close();}
        }

        static void Open(UnitWindow source)
        {
            var a=SelectedUnit.unit;
            if(a==null || a.data==null || !a.isAlive() || a.isRekt())return;
            if(Current!=null)Current.Close();
            var root=new GameObject("CK3_FamilyBook",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
            root.layer=source.gameObject.layer;
            var panel=root.AddComponent<CK3KinPanel>();
            Current=panel;
            try
            {
                panel.window=source;
                panel.owner=a.id;
                var canvas=root.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder=30000;
                var sizing=root.GetComponent<CanvasScaler>();
                sizing.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                sizing.referenceResolution=new Vector2(1400,860);
                sizing.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
                var shade=Box(root.transform,"Backdrop",0,0,0,0,new Color(.045f,.05f,.051f,.7f),true);
                shade.anchorMin=Vector2.zero;
                shade.anchorMax=Vector2.one;
                Tap(shade,panel.Close).transition=Selectable.Transition.None;
                panel.book=Area(root.transform,"HouseRegister",0,0,W,H);
                panel.book.anchorMin=panel.book.anchorMax=panel.book.pivot=Middle;
                Paint(panel.book,Page.ColBookCoverInner,true);
                Frame(panel.book,4,4,W-8,H-8);
                Grain(Box(panel.book,"Paper",13,13,W-26,H-26,Paper),.74f);
                panel.Load(a.id);
            }
            catch(Exception ex)
            {
                panel.Close();
                Debug.LogError("[CK3TabletopMod] Error opening family register "+ex);
            }
        }

        internal void Close()
        {
            if(Current==this)Current=null;
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        void OnDestroy(){if(Current==this)Current=null;}
        void Update()
        {
            if(Current!=this)return;
            if(window==null || !window.isActiveAndEnabled || !ScrollWindow.isWindowActive() ||
                SelectedUnit.unit?.id!=owner || Config.worldLoading){Close();return;}
            if(Input.GetKeyDown(KeyCode.Escape)){Previous();return;}
            if(!Origins && !LifeOpen && Input.GetKeyDown(KeyCode.Home))Focus(Query.Root);
        }
        void Load(long id)
        {
            var q=new CK3KinQuery(id);
            if(!q.Tree.People.ContainsKey(id))return;
            Remember();
            Query=q;
            Selected=id;
            pageA=pageB=0;
            Show(false);
        }
        void Focus(long id)
        {
            if(id<0 || Query.Get(id)==null)return;
            if(Origins || Selected!=id)Remember();
            Selected=id;
            if(Origins){Show(false);return;}
            Recenter();
        }

        void Show(bool origins)
        {
            Remove(body);
            body=Area(book,"Contents",0,0,W,H);
            LifeOpen=false;
            Origins=origins;
            var root=Query.Get(Query.Root);
            var tree=Query.Tree;
            var seal=Area(body,"Seal",38,32,59,59);
            Paint(seal,Color.white,false,Page.SpriteBookSeal,Image.Type.Sliced);
            Label(seal,L("谱","K"),0,0,59,59,33,Milk,TextAnchor.MiddleCenter,true);
            Label(body,L("家族志","Family register"),113,28,202,41,30,Ink,TextAnchor.MiddleLeft,true);
            Label(body,root.Name+"    /    "+root.House,114,69,482,28,18,Dim);
            ButtonAt(body,"FamilyTree",L("世系族谱","Family tree"),646,40,148,47,ReturnToTree,origins?0:1,21);
            ButtonAt(body,"FamilyOrigins",L("血脉来源","Ancestry"),798,40,148,47,OpenOrigins,origins?1:0,21);
            BookControls();
            Box(body,"HeaderRule",37,107,W-74,2,Bronze);
            if(origins)ShowCharts();
            else ShowTree();
            Box(body,"FooterRule",37,H-60,W-74,1,Bronze);
            bool founder=origins && Query.Tree.People.TryGetValue(Query.Tree.Self,out var rootPerson) && rootPerson.Founder;
            string hint=founder?L("点选已知来源可回到本人。比例按游戏谱系推算。","Select a recorded origin to return to this founder. Estimates follow the in-game family tree."):
                origins?L("双亲各占一半，追至最早有记录的祖先。缺失或循环单列未知。仅为谱系推算。",
                "Each parent contributes half. Earliest recorded origins are estimates. Missing or cyclic links count as unknown."):
                L("点击人物换称谓，拖动画布，滚轮缩放。Home 回入口，全览复位。",
                  "Select a person for kinship. Drag to pan, scroll to zoom. Home returns to the root. Fit resets the view.");
            bool pages=!origins && Query.ChildPages>1;
            Label(body,hint,43,H-56,pages?675:974,35,16,Dim);
            if(pages)
            {
                void More(int delta)
                {
                    Query.ReadChildren(Query.ChildPage+delta);
                    Selected=Query.Root;
                    Show(false);
                }
                ButtonAt(body,"EarlierChildren","<",730,H-53,48,36,()=>More(-1),0,18);
                string page=L("子女 ","Children ")+(Query.ChildPage+1)+" / "+Query.ChildPages;
                Label(body,page,780,H-53,163,36,17,Ink,TextAnchor.MiddleCenter,true);
                ButtonAt(body,"LaterChildren",">",947,H-53,48,36,()=>More(1),0,18);
            }
            string status=L("直系祖先 ","Ancestors ")+(tree.People.Count-1);
            if(!origins && tree.People.Count>140)status=L("局部视图  ·  ","Section  ·  ")+status;
            if(tree.Partial || CK3KinRegister.Damaged>0)status=L("部分记录  ·  ","Partial  ·  ")+status;
            Label(body,status,1024,H-56,249,35,17,tree.Partial?Red:Green,TextAnchor.MiddleRight,true);
        }
    }
}

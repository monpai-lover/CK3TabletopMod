using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace CK3TabletopMod.Fortifications
{
    internal static partial class Citadels
    {
        const string CityAction="CK3_CityDefence";
        const string CityTitle="ck3_wall_title",CityHelp="ck3_wall_help";
        static Sprite actionIcon;
        static Sprite Icon()
        {
            if(actionIcon!=null)return actionIcon;
            var a=new PixelArt(18,18);
            a.R(1,1,16,10,Edge);a.R(2,2,14,8,Blue);a.R(2,6,14,3,Top);
            a.R(6,1,6,7,Edge);a.R(7,2,4,5,DoorHi);a.R(8,3,2,2,DarkInk);
            for(int q=2;q<15;q+=12){a.R(q,4,2,1,Sun);a.R(q,9,2,2,Stone);}
            a.R(5,9,8,5,Edge);a.R(6,10,6,3,DoorHi);
            a.R(8,10,2,3,Sun);a.R(3,12,12,2,Edge);
            a.R(4,13,10,1,0x40c4af);a.R(5,14,8,1,0x34828b);
            a.R(7,15,4,1,Sun);
            actionIcon=a.Finish(101,9);actionIcon.name=CityAction;return actionIcon;
        }
        const int DarkInk=0x3d2331;
        static void CityButtons(CityWindow page)
        {
            var c=SelectedMetas.selected_city;
            if(!Live(c) || CK3NativeEngine.IsActive || CK3MapReplaySystem.IsReplaying)return;
            RectTransform rail=page.transform.Find("Tabs Right") as RectTransform;
            if(rail==null || !rail.TryGetComponent<GridLayoutGroup>(out var grid))return;
            var button=rail.Find(CityAction);
            if(button==null)
            {
                var prefab=Resources.Load<ScrollWindow>("windows/unit");
                var source=prefab==null?null:prefab.transform.Find("Tabs Right/Favorites");
                if(source==null || source.GetComponent<Button>()==null || source.GetComponent<TipButton>()==null ||
                   source.Find("Icon")?.GetComponent<Image>()==null)return;
                button=UnityEngine.Object.Instantiate(source,rail,false);
                button.gameObject.SetActive(false);button.name=CityAction;
                button.Find("Icon").GetComponent<Image>().sprite=Icon();
                var text=button.Find("Text")?.GetComponent<LocalizedText>();
                if(text!=null)text.key=CityTitle;
                var tip=button.GetComponent<TipButton>();
                tip.textOnClick=CityTitle;tip.textOnClickDescription=CityHelp;tip.type="tip";
                tip.text_description_2=tip.text_override_non_steam=tip.description_override_non_steam=string.Empty;
                tip.showOnClick=false;
                var b=button.GetComponent<Button>();
                b.onClick=new Button.ButtonClickedEvent();
                b.onClick.AddListener(()=>
                {
                    if(page==null || !page.isActiveAndEnabled || CK3NativeEngine.IsActive || CK3MapReplaySystem.IsReplaying)return;
                    var chosen=SelectedMetas.selected_city;
                    if(!Live(chosen))return;
                    Tooltip.hideTooltipNow();
                    bool toggle=byCity.TryGetValue(chosen.id,out var garrison) && garrison.Plan.Finalized;
                    if(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))Expand(chosen);
                    else Command(chosen,true,toggle);
                    CityHint(chosen);
                });
                var inset=rail.offsetMin;inset.y-=grid.cellSize.y+grid.spacing.y;rail.offsetMin=inset;
            }
            CityHint(c);button.gameObject.SetActive(true);LayoutRebuilder.MarkLayoutForRebuild(rail);
        }
        static void CityHint(City c)
        {
            string help=L("沿城区勘测四门，使用本城的木材、石料和工人。","Survey four gates using local wood, stone and workers.");
            if(byCity.TryGetValue(c.id,out var f))
            {
                help=f.Outer==null?f.Status():L("扩城 · ","Outer · ")+f.Outer.Status();
                if(CanGrow(f))help+=L("  Shift+点击扩城","  Shift+click to expand");
                if(f.Plan.Finalized && !f.Alert)help+=f.Manual?L("  点击开门","  Click to open"):L("  点击闭门","  Click to seal");
            }
            else if(job!=null && job.City==c)help=L("勘测中","Surveying");
            LocalizedTextManager.add(CityTitle,L("城防","City walls"),true);
            LocalizedTextManager.add(CityHelp,help,true);
        }
        [HarmonyPatch(typeof(CityWindow),nameof(CityWindow.startShowingWindow))]
        internal static class CityPage
        {
            static void Postfix(CityWindow __instance){CityButtons(__instance);}
        }
    }
}

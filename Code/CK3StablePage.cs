using System;
using System.Collections.Generic;
using UnityEngine;
using Folio = CK3TabletopMod.CK3FolioUI;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;
using Entry = CK3TabletopMod.CK3Cavalry.StableEntry;
using Quota = CK3TabletopMod.CK3Cavalry.ArmyQuota;

namespace CK3TabletopMod
{
    internal static partial class CK3CourtWindow
    {
        private static long riderId;
        private static int armyPage;
        private static CK3RidingExercise practice;
        private const int PageSize = 4;

        internal static void OpenStable(Kingdom realm, long focus = 0)
        {
            if (!CK3NativeEngine.IsActive) Open(realm, Page.Stable, focus);
        }

        // The roster is a snapshot. The animated portrait alone follows a live
        // pair. Validate both ends again before opening a unit or giving orders.
        private static bool SamePair(Kingdom realm, Entry prior, long person, long mount)
        {
            Entry live;
            return CK3Cavalry.TryStableEntry(prior.Rider, out live) &&
                live.Rider.id == person && live.Rider.kingdom == realm &&
                live.Horse == prior.Horse && live.Horse.id == mount && live.Mounted == prior.Mounted;
        }

        private static void StablePage(Kingdom realm)
        {
            if (CK3NativeEngine.IsActive)
            {
                Folio.Body(content, "骑营需要世界地图中的真实人物和战马。");
                return;
            }
            int token = revision;
            Func<bool> current = () => token == revision && IsCurrent(realm) && !CK3NativeEngine.IsActive;
            Transform tabs = Native.CreateHRow(content, 2f);
            Folio.Choice(tabs, "军马名册", Folio.Culture, () =>
            {
                if (current() && practice != null) { practice = null; Render(realm, true); }
            }, practice == null);
            Folio.Choice(tabs, "校场演武", Folio.Script, () =>
            {
                if (!current() || practice != null) return;
                practice = new CK3RidingExercise();
                Render(realm, true);
            }, practice != null);
            if (practice != null)
            {
                practice.UpdateHome(CK3Cavalry.PracticeLivery(realm));
                CK3RidingYard.Place(content, practice, current);
                return;
            }

            var roster = new List<Entry>();
            var armies = new List<Quota>();
            CK3Cavalry.ReadStable(realm, roster, armies);
            int selected = 0, riding = 0, bows = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                Entry e = roster[i];
                if (e.Rider.id == riderId) selected = i;
                if (!e.Mounted) continue;
                riding++;
                if (e.Weapon == CK3CavalryRules.Armament.Bow) bows++;
            }

            var yard = Folio.Panel(content, Folio.Script,
                "骑营  ·  骑乘 " + riding + "  ·  其中弓骑 " + bows + "  ·  牵马 " + (roster.Count - riding));
            if (roster.Count > 0)
            {
                var pair = roster[selected];
                long person = riderId = pair.Rider.id;
                long horse = pair.Horse.id;
                CK3StableYard.Place(yard, pair, current);
                Func<bool> same = () => SamePair(realm, pair, person, horse);
                string unit = pair.Army != null ? Folio.Short(pair.Army.name) : "未隶属军团";
                Folio.Body(yard, unit + (pair.Issued ? "  ·  军中配马" : "  ·  自备坐骑") +
                    (pair.Mounted ? "  ·  下马后战马会跟随主人。" : "  ·  离开战斗并靠近坐骑，可解除牵马。"));
                var actions = Native.CreateHRow(yard, 2f);
                Folio.Choice(actions, "查看骑手", Folio.Language, () =>
                {
                    if (!current()) return;
                    if (same()) CK3MetaWideWindowPatches.JumpToLiveActor(pair.Rider);
                    else Render(realm, false);
                });
                ActionButton(actions, realm, pair.Mounted ? "下马" : "上马",
                    (out string message) => CK3Cavalry.TryToggle(pair.Rider, out message), valid:same);
                ActionButton(actions, realm, "解除牵马",
                    (out string message) => CK3Cavalry.TryRelease(pair.Rider, out message, pair.Horse),
                    enabled:pair.CanRelease, valid:same);

                int first = selected / PageSize * PageSize;
                var row = Native.CreateHRow(yard, 2f);
                for (int i = first; i < Math.Min(first + PageSize, roster.Count); i++)
                {
                    var member = roster[i];
                    long id = member.Rider.id, mountId = member.Horse.id;
                    Folio.Choice(row, Folio.Short(member.Rider.getName(), 7), Folio.Script, () =>
                    {
                        if (!current()) return;
                        if (SamePair(realm, member, id, mountId)) riderId = id;
                        Render(realm, false);
                    }, i == selected);
                }
                var nav = Native.CreateHRow(yard, 2f);
                long prev = first > 0 ? roster[first - PageSize].Rider.id : 0;
                long next = first + PageSize < roster.Count ? roster[first + PageSize].Rider.id : 0;
                Folio.Choice(nav, "上一队", Folio.Script, () =>
                {
                    if (current()) { riderId = prev; Render(realm, false); }
                }, enabled:prev > 0);
                Folio.Choice(nav, "刷新名册  " + (selected + 1) + " / " + roster.Count, Folio.Script, () =>
                {
                    if (current()) Render(realm, false);
                });
                Folio.Choice(nav, "下一队", Folio.Script, () =>
                {
                    if (current()) { riderId = next; Render(realm, false); }
                }, enabled:next > 0);
            }
            else
            {
                riderId = 0;
                Folio.Body(yard, "本国暂无配马人物。打开成年人物的详情，点击「领马并骑乘」。也可先用王国栏的「召唤战马」把马放在身边。");
                var buttons = Native.CreateHRow(yard, 2f);
                Actor king = audience.Ruler;
                long id = king != null ? king.id : 0;
                Folio.Choice(buttons, "查看国君", Folio.Language, () =>
                {
                    if (!current()) return;
                    if (king != null && CK3CourtAuthority.Ruler(realm) == king && king.id == id)
                        CK3MetaWideWindowPatches.JumpToLiveActor(king);
                    else Render(realm, false);
                }, enabled:king != null);
                Folio.Choice(buttons, "刷新名册", Folio.Script, () => { if (current()) Render(realm, false); });
            }
            Quotas(realm, armies, current);
            Folio.Panel(content, Folio.Court, "操练  ·  冲锋与骑射",
                "近战骑手直线追击敌军步兵，跑出一格伏枪，三格后正面命中可击飞目标。冲锋后回气五秒。弓骑沿用武器射速和射程，放箭不会击飞步兵。");
        }

        private static void Quotas(Kingdom realm, List<Quota> armies, Func<bool> current)
        {
            var language = realm.getLanguage();
            bool book = CK3ScriptWorkshop.HasEdition(language, 4);
            int pages = Math.Max(1, (armies.Count + PageSize - 1) / PageSize);
            armyPage = Math.Min(armyPage, pages - 1);
            var box = Folio.Panel(content, Folio.Culture, "军中配马  ·  " + armies.Count + " 支军团",
                "军团满四人后，自动为未交战的近战战士配马。牵马和自备坐骑也占名额，超额保留。");
            for (int i = armyPage * PageSize; i < Math.Min(armies.Count, (armyPage + 1) * PageSize); i++)
            {
                Quota q = armies[i];
                string tag = (q.Steppe ? "  ·  游牧" : "") + (q.Armored ? "  ·  铁甲重骑" : "") +
                    (q.BookBonus ? "  ·  骑战令 +1" : "");
                Folio.Body(box, Folio.Short(q.Army.name, 10) + "  " + q.Soldiers + " 人  ·  骑乘 " +
                    q.Mounted + "  ·  已配 " + q.Assigned + " / " + q.Limit + tag);
            }
            if (pages > 1)
            {
                var nav = Native.CreateHRow(box, 2f);
                Folio.Choice(nav, "上页军团", Folio.Culture, () =>
                {
                    if (current() && armyPage > 0) { armyPage--; Render(realm, false); }
                }, enabled:armyPage > 0);
                Folio.Choice(nav, (armyPage + 1) + " / " + pages, Folio.Culture, null, true, false);
                Folio.Choice(nav, "下页军团", Folio.Culture, () =>
                {
                    if (current() && armyPage + 1 < pages) { armyPage++; Render(realm, false); }
                }, enabled:armyPage + 1 < pages);
            }
            Folio.Body(box, (book ? "官语已刊《骑战令》。" : "官语刊成《骑战令》后，") +
                "满八人的军团各多一个名额。全世界自动配马最多 " + CK3CavalryRules.AutoLimit + " 匹。", Folio.Script);
            if (language != null && language.isAlive() && !language.isRekt())
                Folio.Choice(box, "查阅官语刊坊", Folio.Script, () =>
                {
                    if (!current()) return;
                    if (realm.getLanguage() == language) CK3MetaWideWindowPatches.OpenLanguage(language, true);
                    else Render(realm, false);
                });
        }
    }
}

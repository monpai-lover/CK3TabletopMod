using System;
using System.Collections.Generic;
using UnityEngine;
using Folio = CK3TabletopMod.CK3FolioUI;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;
using Lord = CK3TabletopMod.CK3LordPlaySystem;
using Fealty = CK3TabletopMod.CK3TributarySystem;

namespace CK3TabletopMod
{
    internal static partial class CK3CourtWindow
    {
        private static bool feudal;
        private static long vassalId;

        private static void ChooseAudience(Kingdom realm, bool showFeudal, long focus, int token)
        {
            if (!IsCurrent(realm) || revision != token || page != Page.Ministers) return;
            feudal = showFeudal;
            vassalId = focus;
            confirmation = null;
            result = string.Empty;
            Render(realm, true);
        }

        // A duke may be both a subject of the crown and a liege in his own
        // right. Keep both sides visible and invoice the correct treasury.
        private static bool AudiencePage(Kingdom realm)
        {
            Kingdom liege = Fealty.GetHegemon(realm);
            var vassals = Fealty.GetVassals(realm);
            if (liege == null && vassals.Count == 0) { feudal = false; return false; }
            int token = revision;
            var row = Native.CreateHRow(content, 3f);
            Folio.Choice(row, "朝议与官学", Folio.Court,
                () => ChooseAudience(realm, false, vassalId, token), !feudal);
            Folio.Choice(row, "封臣觐见", Folio.Script,
                () => ChooseAudience(realm, true, vassalId, token), feudal);
            if (!feudal) return false;
            if (liege != null) SubjectPage(realm, liege);
            if (vassals.Count != 0) LiegePage(realm, vassals, token);
            return true;
        }

        private static string Dues(Kingdom liege, Kingdom subject)
        {
            Actor from = CK3CourtAuthority.Ruler(subject);
            Actor to = CK3CourtAuthority.Ruler(liege);
            int amount = Fealty.AnnualDues(liege, subject, from?.money ?? 0, out bool rightful);
            string terms = Fealty.GetObligationLabel(Fealty.GetObligation(subject)) +
                (rightful ? "，法理加征 5%" : "");
            if (Fealty.IsWithholdingTribute(subject)) return terms + "  ·  拒贡中";
            if (from == null || to == null) return terms + "  ·  君位空悬，暂缓纳贡";
            int actual = Math.Max(0, Math.Min(99999 - to.money, amount));
            return terms + "  ·  按当前私库估算 " + actual + " 金 / 年" +
                (from.money < 5 ? "（不足 5 金免征）" : actual < amount ? "（宗主私库将满）" : "");
        }

        private sealed class Contract
        {
            private readonly Kingdom liege, subject;
            private readonly Actor ruler, vassal;
            internal readonly bool Seat, Withholding;
            internal readonly int Tax;

            internal Contract(Kingdom upper, Kingdom lower)
            {
                liege = upper;
                subject = lower;
                ruler = CK3CourtAuthority.Ruler(upper);
                vassal = CK3CourtAuthority.Ruler(lower);
                Seat = Fealty.HasCouncilSeat(lower);
                Withholding = Fealty.IsWithholdingTribute(lower);
                Tax = Fealty.GetObligation(lower);
            }

            internal bool Current()
            {
                return Fealty.CanConfer(liege, subject) &&
                    CK3CourtAuthority.Ruler(liege) == ruler && CK3CourtAuthority.Ruler(subject) == vassal &&
                    Fealty.HasCouncilSeat(subject) == Seat && Fealty.IsWithholdingTribute(subject) == Withholding &&
                    Fealty.GetObligation(subject) == Tax;
            }
        }

        private static void SubjectPage(Kingdom realm, Kingdom liege)
        {
            var box = Folio.Panel(content, Folio.Script, "入朝  ·  宗主 " + Folio.Short(liege.name));
            Actor king = audience.Ruler, recipient = CK3CourtAuthority.Ruler(liege);
            if (!Fealty.CanConfer(liege, realm)) { Folio.Body(box, "两国关系有变，暂缓觐见。"); return; }
            Folio.Body(box, Dues(liege, realm));
            if (king == null || recipient == null)
            {
                Folio.Body(box, "两国君主均在位时，方可觐见。");
                return;
            }
            var terms = new Contract(liege, realm);
            bool lord = Lord.IsActive;
            if (lord) Folio.Body(box, "威望 " + Lord.Prestige + "  ·  压力 " + Lord.Stress +
                "。朝觐恢复纳贡，威望最多增加 45，压力最多减轻 18。");
            else Folio.Body(box, "朝觐恢复纳贡并为宗主增加至多 3 天命。俯瞰时不结算领主威望。");
            var row = Native.CreateHRow(box, 2f);
            ActionButton(row, realm, "朝觐  ·  25 金",
                (out string m) => Fealty.TryPayHomageToLiege(realm, out m),
                king.money >= 25 && recipient.money <= 99974, valid:terms.Current);
            ActionButton(row, realm, terms.Seat ? "在席  ·  直辖 +1" : lord ? "求席  ·  50 威望" : "求取议席",
                (out string m) => Fealty.TryRequestCouncilSeat(realm, out m),
                !terms.Seat && (!lord || Lord.Prestige >= 50), valid:terms.Current);

            int cost = Fealty.ReductionCost(realm, liege);
            bool low = terms.Tax == Fealty.ObligationLenient;
            row = Native.CreateHRow(box, 2f);
            ActionButton(row, realm, low ? "已是最低税档" : cost > 0 ? "减税  ·  60 威望" : "商议减税",
                (out string m) => Fealty.TryNegotiateObligation(realm, true, out m), !low && (!lord || Lord.Prestige >= cost),
                valid:() => terms.Current() && cost == Fealty.ReductionCost(realm, liege));
            ActionButton(row, realm, terms.Withholding ? "恢复纳贡" : "抗税拒贡",
                (out string m) => Fealty.TryToggleWithholdTribute(realm, out m), danger:!terms.Withholding, valid:terms.Current);
            Folio.Body(box, "拒贡可能引来收回封地的战争。同年重复表态不会再改变威望、压力或天命。");

            City target = Fealty.PetitionTarget(realm, liege, out int price, out string reason);
            if (target == null) { Folio.Body(box, reason); return; }
            long id = target.id;
            string name = target.name;
            Folio.Body(box, "请封距本国都城最近的未失守旁城，宗主直辖超额时免费。" +
                (lord ? "受封另获至多 25 威望。" : ""));
            ActionButton(box, realm, "请封「" + Folio.Short(name, 10) + "」  ·  " + (price == 0 ? "免请封费" : price + " 威望"),
                (out string m) => Fealty.TryPetitionLiegeForCity(realm, out m), !lord || Lord.Prestige >= price,
                valid:() => terms.Current() && target.id == id && target.name == name &&
                    Fealty.PetitionTarget(realm, liege, out int next, out _) == target && next == price);
        }

        private static void LiegePage(Kingdom realm, List<Kingdom> vassals, int token)
        {
            vassals.Sort((a, b) => a.id.CompareTo(b.id));
            int n = vassals.Count;
            int i = Math.Max(0, vassals.FindIndex(member => member.id == vassalId));
            Kingdom subject = vassals[i];
            vassalId = subject.id;
            var box = Folio.Panel(content, Folio.Language, "接见  ·  直属封臣   " + (i + 1) + " / " + n);
            var route = Native.CreateHRow(box, 3f);
            Folio.Choice(route, "上一国", Folio.Language,
                () => ChooseAudience(realm, true, vassals[(i + n - 1) % n].id, token), enabled:n > 1);
            Folio.Choice(route, Folio.Short(subject.name, 9), Folio.Script,
                () => ChooseAudience(realm, true, subject.id, token), true);
            Folio.Choice(route, "下一国", Folio.Language,
                () => ChooseAudience(realm, true, vassals[(i + 1) % n].id, token), enabled:n > 1);
            if (!Fealty.CanConfer(realm, subject)) { Folio.Body(box, "交战或归属变动期间，暂停议约。"); return; }
            var terms = new Contract(realm, subject);
            Folio.Body(box, Dues(realm, subject));
            int calm = Fealty.CalmYears(subject);
            var ultimatum = Fealty.ActivePlayerFactionUltimatum;
            if (ultimatum != null && ultimatum.LiegeId == realm.id && ultimatum.MemberIds.Contains(subject.id))
                Folio.Body(box, "已参与派系通牒。请至「急奏」裁决，日常赐银不能撤回通牒。", Red);
            else if (calm > 0) Folio.Body(box, "安抚期尚余 " + calm + " 年，暂不加入新派系。", Folio.Culture);
            else
            {
                var faction = Fealty.EvaluateFactionsForLiege(realm).Find(f => f.MemberIds.Contains(subject.id));
                Folio.Body(box, faction == null ? "暂无所属派系。" :
                    faction.NameZh + "  ·  联合军力约为宗主的 " + Mathf.RoundToInt(100 * faction.PowerRatio) + "%");
            }

            var row = Native.CreateHRow(box, 2f);
            for (int j = Fealty.ObligationLenient; j <= Fealty.ObligationHarsh; j++)
            {
                int level = j;
                string label = Fealty.GetObligationLabel(level);
                if (level == terms.Tax) Folio.Choice(row, label, Folio.Script, null, true, false);
                else ActionButton(row, realm, label,
                    (out string m) => Fealty.TrySetObligationByLiege(realm, subject, level, out m), valid:terms.Current);
            }
            Actor ruler = CK3CourtAuthority.Ruler(subject);
            Folio.Body(box, "议席使封臣直辖上限 +1。赐银可恢复纳贡并安抚至少 4 年。");
            row = Native.CreateHRow(box, 2f);
            ActionButton(row, realm, terms.Seat ? "撤回议席" : "授予议席",
                (out string m) => Fealty.TryToggleCouncilSeatByLiege(realm, subject, out m),
                danger:terms.Seat, valid:terms.Current);
            ActionButton(row, realm, "赐银  ·  30 金",
                (out string m) => Fealty.TrySubsidizeVassal(realm, subject, 30, out m),
                audience.Ruler != null && audience.Ruler.money >= 30 && ruler != null && ruler.money <= 99969,
                valid:terms.Current);
        }
    }
}

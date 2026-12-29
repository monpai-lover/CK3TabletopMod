using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Events;
using Folio = CK3TabletopMod.CK3FolioUI;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;
using Meta = CK3TabletopMod.CK3WanguoMetaSystem;
using Trend = CK3TabletopMod.CK3CulturalIntegration.Trend;

namespace CK3TabletopMod
{
    public static partial class CK3MetaWideWindowPatches
    {
        private static long integrationSubject = -1, integrationTown = -1;
        private static bool leaving;

        private static void RenderCityIntegration(RectTransform root, ScrollWindow sw, Culture subject, UnityAction refresh)
        {
            var into = new List<Trend>();
            var away = new List<Trend>();
            var towns = World.world.cities?.list;
            for (int i = 0; towns != null && i < towns.Count; i++)
            {
                City town = towns[i];
                if (town == null || town.data == null || town.kingdom == null || town.kingdom.data == null ||
                    (town.getCulture() != subject && town.kingdom.getCulture() != subject)) continue;
                if (CK3CulturalIntegration.Observe(town, out Trend trend))
                    (trend.To == subject ? into : away).Add(trend);
            }
            if (integrationSubject != subject.id)
            {
                integrationSubject = subject.id;
                integrationTown = -1;
                leaving = into.Count == 0 && away.Count > 0;
            }

            var review = new Review(root, sw, "culture", () =>
                subject != null && subject.data != null && subject.isAlive() && !subject.isRekt() &&
                subject == SelectedMetas.selected_culture && subject.id == integrationSubject &&
                World.world.cultures?.get(subject.id) == subject, refresh);
            string label = Folio.Short(subject.name, 10);
            var intro = Folio.Panel(root, Folio.Script, "城邑融汇  ·  " + label,
                "城邑与所属王国的文化不同时，国策决定融汇速度。传习技艺可单独进行。");
            var tabs = Native.CreateHRow(intro, 4f);
            Folio.Choice(tabs, "融入本文化   " + into.Count, Folio.Culture,
                review.Check(() => true, () => { leaving = false; integrationTown = -1; refresh(); }), !leaving);
            Folio.Choice(tabs, "转向其他文化   " + away.Count, Folio.Script,
                review.Check(() => true, () => { leaving = true; integrationTown = -1; refresh(); }), leaving);

            var cases = leaving ? away : into;
            if (cases.Count == 0)
            {
                Folio.Body(intro, leaving ? "目前没有本文化城邑处在其他文化的王国治下。" :
                    "采用本文化的王国境内，目前没有其他文化的城邑。");
                Folio.Body(intro, "邻城、都城、丝路和移民仍可传播技艺。");
                return;
            }
            cases.Sort((a, b) =>
            {
                int result = (b.Rate.Total > 0).CompareTo(a.Rate.Total > 0);
                if (result == 0) result = b.Progress.CompareTo(a.Progress);
                return result != 0 ? result : a.Town.id.CompareTo(b.Town.id);
            });
            int index = cases.FindIndex(item => item.Town.id == integrationTown);
            if (index < 0) index = 0;
            Trend selected = cases[index];
            City city = selected.Town;
            Kingdom realm = selected.Realm;
            long id = integrationTown = city.id;
            bool Same()
            {
                return CK3CulturalIntegration.Observe(city, out Trend active) && active.Realm == realm &&
                    city.id == id && active.From == selected.From && active.To == selected.To &&
                    active.Policy == selected.Policy;
            }
            var nav = Native.CreateHRow(intro, 3f);
            void Move(int offset)
            {
                integrationTown = cases[(index + offset + cases.Count) % cases.Count].Town.id;
                refresh();
            }
            Folio.Choice(nav, "上一城", Folio.Culture, review.Check(Same, () => Move(-1)), false, cases.Count > 1);
            Folio.Choice(nav, Folio.Short(city.name, 8) + "  " + (index + 1) + "/" + cases.Count,
                Folio.Script, review.Check(Same, () => JumpToCity(city)));
            Folio.Choice(nav, "下一城", Folio.Culture, review.Check(Same, () => Move(1)), false, cases.Count > 1);

            string from = Folio.Short(selected.From.name, 10);
            string to = Folio.Short(selected.To.name, 10);
            int total = 0, local = 0, arrived = 0, speaking = 0;
            foreach (Actor resident in city.units)
            {
                if (!CK3CulturalIntegration.Resident(resident, city)) continue;
                total++;
                if (resident.culture == selected.From) local++;
                if (resident.culture == selected.To) arrived++;
                if (selected.Official != null && resident.language == selected.Official) speaking++;
            }
            var census = Folio.Panel(root, Folio.Culture, from + "    →    " + to,
                "全城 " + total + " 人    " + from + " " + local + " 人    " + to + " " + arrived +
                " 人    其他 " + (total - local - arrived) + " 人");
            Folio.Body(census, to + "居民占比   " + Mathf.RoundToInt(100f * arrived / total) + "%", Folio.Culture);
            Native.CreateProgressBar(census, (float)arrived / total, Folio.Culture);
            if (selected.Official != null)
                Folio.Body(census, "以" + Folio.Short(selected.Official.name) + "为母语   " + speaking + " / " + total, Folio.Language);

            var rate = selected.Rate;
            string estimate = selected.Occupied ? "城邑失守，收复后再议" :
                rate.Total == 0 ? "羁縻自治，进度保留" :
                "每年 +" + rate.Total + "    预计还需 " + rate.YearsLeft(selected.Progress) + " 年";
            Folio.Body(census, "融汇进度   " + selected.Progress + "%    " + estimate, Folio.Script);
            Native.CreateProgressBar(census, selected.Progress / 100f, Folio.Script);
            if (rate.Total > 0)
            {
                var why = new StringBuilder("国策 +").Append(rate.Basis);
                if (rate.Script > 0) why.Append("   文字 +").Append(rate.Script);
                if (rate.Academy > 0) why.Append("   书院 +").Append(rate.Academy);
                if (rate.Literacy > 0) why.Append("   识字 +").Append(rate.Literacy);
                if (rate.Affinity > 0) why.Append("   同圈 +").Append(rate.Affinity);
                if (rate.Capital > 0) why.Append("   都城 +").Append(rate.Capital);
                Folio.Body(census, why.ToString(), CK3WanguoTheme.ColMuted);
            }
            Folio.Body(census, "进度满时，当地约七成居民采用王国文化，已有成员计入。转向另一种文化时重新累计。", CK3WanguoTheme.ColMuted, 7);

            var laws = Folio.Panel(root, Folio.Court, Folio.Short(realm.name) + "  ·  " + Meta.GetEthnicPolicyLabelZh(selected.Policy),
                Meta.GetEthnicPolicyEffectZh(selected.Policy));
            if (!Meta.CanSetEthnicPolicy(realm))
            {
                Folio.Body(laws, "仅本国领主可更改此处国策。", CK3WanguoTheme.ColMuted);
                return;
            }
            Folio.Body(laws, "变更将施行于该国全部城邑。", Folio.Court, 7);
            var choices = Native.CreateHRow(laws, 3f);
            for (int j = 0; j <= 2; j++)
            {
                int policy = j;
                Folio.Choice(choices, Meta.GetEthnicPolicyLabelZh(policy), Folio.Court,
                    review.Check(() => Same() && Meta.CanSetEthnicPolicy(realm), () =>
                    {
                        Meta.SetEthnicPolicy(realm, policy, out string message);
                        Folio.Toast(message);
                        refresh();
                    }), selected.Policy == policy, selected.Policy != policy);
            }
        }
    }
}

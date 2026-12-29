using UnityEngine;
using UnityEngine.Events;

namespace CK3TabletopMod
{
    public static partial class CK3MetaWideWindowPatches
    {
        // Only retain an ID and a tab. Native windows are pooled and can come
        // back with another subject, including a new world with recycled IDs.
        private enum Page { Overview, Writing, Speech, Exchange, Integration, Worship }
        private static Page page;
        private static long subjectId = -1;
        private static long fundingCourt, fundingSubject;
        private static Page fundingSection;

        internal static void FromCourt(Kingdom realm, long subject, CK3CourtDocket.Office office)
        {
            fundingCourt = realm.id;
            fundingSubject = subject;
            fundingSection = office == CK3CourtDocket.Office.Worship ? Page.Worship :
                office == CK3CourtDocket.Office.Exchange ? Page.Exchange : Page.Speech;
        }


        private static void SelectPage(long id, Page next)
        {
            subjectId = id;
            page = next;
        }

        internal static void ClearFolios()
        {
            folioRevision++;
            fundingCourt = fundingSubject = 0;
            integrationSubject = integrationTown = -1;
            integrationRealm = 0;
            SelectPage(-1, Page.Overview);
        }

        private static void Tab(Transform row, ScrollWindow sw, long id, Page target,
            string label, Color accent, UnityAction render)
        {
            int token = folioRevision;
            CK3FolioUI.Choice(row, label, accent, () =>
            {
                if (token != folioRevision || sw == null || !sw.isActiveAndEnabled ||
                    row == null || !row.gameObject.activeInHierarchy || ScrollWindow.getCurrentWindow() != sw) return;
                bool changed = target != page;
                SelectPage(id, target);
                render();
                if (changed) sw.resetScroll();
            }, page == target);
        }

        private static Page Tabs(Transform root, ScrollWindow sw, long id, Page section, UnityAction render)
        {
            folioRevision++;
            if (!TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready) return Page.Overview;
            if (id != subjectId || (page != section && !(section == Page.Speech && page == Page.Writing) &&
                !(section == Page.Exchange && page == Page.Integration)))
                SelectPage(id, Page.Overview);
            RectTransform row = CK3DeJureNativeWindow.CreateHRow(root, 3f);
            string label = section == Page.Exchange ? "风土与传统" : section == Page.Worship ? "教义与教规" : "语言文字概览";
            Tab(row, sw, id, Page.Overview, label, CK3WanguoTheme.ColFg, render);
            if (section == Page.Speech)
            {
                Tab(row, sw, id, Page.Writing, "文字 · 刊坊", CK3FolioUI.Script, render);
                Tab(row, sw, id, Page.Speech, "语言 · 译馆", CK3FolioUI.Language, render);
            }
            else if (section == Page.Exchange)
            {
                Tab(row, sw, id, Page.Exchange, "文化传播 · 传习路线", CK3FolioUI.Culture, render);
                Tab(row, sw, id, Page.Integration, "城邑融汇", CK3FolioUI.Script, render);
            }
            else
                Tab(row, sw, id, Page.Worship, "宗教 · 教务", CK3FolioUI.Faith, render);
            if (fundingSection != section || fundingSubject != id) fundingCourt = 0;
            if (fundingCourt > 0)
            {
                Kingdom realm = World.world.kingdoms?.get(fundingCourt);
                int token = folioRevision;
                if (CK3CourtAuthority.Live(realm))
                    CK3FolioUI.Choice(row, "返回四司", CK3FolioUI.Court, () =>
                    {
                        if (token != folioRevision || sw == null || ScrollWindow.getCurrentWindow() != sw ||
                            !sw.isActiveAndEnabled || row == null || !row.gameObject.activeInHierarchy ||
                            !CK3CourtAuthority.Live(realm) || realm.id != fundingCourt) return;
                        fundingCourt = 0;
                        CK3CourtWindow.OpenPetitions(realm, true);
                    });
            }
            return page;
        }

        internal static void OpenLanguage(Language language, bool writing)
        {
            if (language == null || !language.isAlive() || language.isRekt()) return;
            SelectPage(language.id, writing ? Page.Writing : Page.Speech);
            SelectedMetas.selected_language = language;
            if (ScrollWindow.isCurrentWindow("language"))
            {
                ScrollWindow sw = ScrollWindow.getCurrentWindow();
                LanguageWindow win = sw != null ? sw.GetComponent<LanguageWindow>() : null;
                if (win != null)
                {
                    win.startShowingWindow();
                    sw.resetScroll();
                    return;
                }
            }
            ScrollWindow.showWindow("language");
        }

        // Link a policy comparison to this particular kingdom. Multiple realms
        // may share one culture, so selecting a culture alone can show the wrong
        // king's policy and potentially let a god-mode click change that realm.
        internal static void RealmPolicy(Transform header, ScrollWindow window, Kingdom realm, int policy, UnityAction redraw)
        {
            if (!CK3CourtAuthority.Live(realm)) return;
            Transform row = CK3DeJureNativeWindow.CreateHRow(header, 2f);
            var map = World.world.map_stats;
            long id = realm.id;
            bool lord = CK3LordPlaySystem.IsActive;
            Actor signer = CK3CourtAuthority.Ruler(realm);
            int year = Date.getCurrentYear();
            bool consumed = false;
            bool Here()
            {
                return !consumed && row != null && row.gameObject.activeInHierarchy && window != null &&
                    window == ScrollWindow.getCurrentWindow() && window.isActiveAndEnabled &&
                    !SmoothLoader.isLoading() && !CK3MapReplaySystem.IsReplaying && TabletopConfig.Enabled &&
                    TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready &&
                    World.world != null && ReferenceEquals(World.world.map_stats, map) &&
                    SelectedMetas.selected_kingdom == realm && CK3CourtAuthority.Live(realm) && realm.id == id;
            }
            Culture culture = realm.getCulture();
            CK3FolioUI.Choice(row, "本国城邑 · 三策对照", CK3FolioUI.Culture, () =>
            {
                if (Here()) OpenCulture(realm.getCulture(), realm);
            }, enabled: culture != null && culture.isAlive() && !culture.isRekt());
            int next = (policy + 1) % 3;
            bool authorized = CK3WanguoMetaSystem.CanSetEthnicPolicy(realm);
            string label = authorized ? "改行" + CK3WanguoMetaSystem.GetEthnicPolicyLabelZh(next) : "仅本国可改策";
            CK3FolioUI.Choice(row, label, CK3FolioUI.Court, () =>
            {
                if (!Here()) return;
                consumed = true;
                string message = "情况已变，请重新核对。";
                if (Date.getCurrentYear() == year && lord == CK3LordPlaySystem.IsActive &&
                    signer == CK3CourtAuthority.Ruler(realm) && policy == CK3WanguoMetaSystem.GetEthnicPolicy(realm))
                    CK3WanguoMetaSystem.SetEthnicPolicy(realm, next, out message);
                CK3FolioUI.Toast(message);
                redraw();
            }, enabled: authorized);
        }

        internal static void OpenCulture(Culture culture, Kingdom focus = null)
        {
            if (culture == null || !culture.isAlive() || culture.isRekt()) return;
            if (focus != null && (!CK3CourtAuthority.Live(focus) || focus.getCulture() != culture)) return;
            FocusIntegration(culture, focus);
            SelectPage(culture.id, focus == null ? Page.Exchange : Page.Integration);
            SelectedMetas.selected_culture = culture;
            if (ScrollWindow.isCurrentWindow("culture"))
            {
                ScrollWindow sw = ScrollWindow.getCurrentWindow();
                CultureWindow win = sw != null ? sw.GetComponent<CultureWindow>() : null;
                if (win != null)
                {
                    win.startShowingWindow();
                    sw.resetScroll();
                    return;
                }
            }
            ScrollWindow.showWindow("culture");
        }

        internal static void OpenReligion(Religion religion)
        {
            if (religion == null || !religion.isAlive() || religion.isRekt()) return;
            SelectPage(religion.id, Page.Worship);
            SelectedMetas.selected_religion = religion;
            if (ScrollWindow.isCurrentWindow("religion"))
            {
                ScrollWindow sw = ScrollWindow.getCurrentWindow();
                ReligionWindow win = sw != null ? sw.GetComponent<ReligionWindow>() : null;
                if (win != null)
                {
                    win.startShowingWindow();
                    sw.resetScroll();
                    return;
                }
            }
            ScrollWindow.showWindow("religion");
        }

        internal static void RealmLinks(Transform parent, Kingdom k)
        {
            if (!TabletopConfig.EnableInstitutions || !CK3InstitutionSystem.Ready || k == null || !k.isAlive()) return;
            Transform row = CK3DeJureNativeWindow.CreateHRow(parent, 2f);
            Language lang = k.getLanguage();
            Culture culture = k.getCulture();
            Religion faith = k.getReligion();
            bool hasLang = lang != null && lang.isAlive();
            CK3FolioUI.Choice(row, "文字", CK3FolioUI.Script, () => OpenLanguage(lang, true), enabled: hasLang);
            CK3FolioUI.Choice(row, "语言", CK3FolioUI.Language, () => OpenLanguage(lang, false), enabled: hasLang);
            CK3FolioUI.Choice(row, "文化", CK3FolioUI.Culture, () => OpenCulture(culture),
                enabled: culture != null && culture.isAlive());
            CK3FolioUI.Choice(row, "宗教", CK3FolioUI.Faith, () => OpenReligion(faith),
                enabled: faith != null && faith.isAlive());
            CK3FolioUI.Choice(row, CK3CourtWindow.ButtonLabel(k), CK3FolioUI.Court, () => CK3CourtWindow.Open(k));
        }

        // Annual updates refresh only the open, relevant page, never an inactive vanilla tab.
        internal static void RefreshOpenFolio()
        {
            if (page == Page.Overview || !ScrollWindow.isWindowActive()) return;
            ScrollWindow sw = ScrollWindow.getCurrentWindow();
            if (sw == null || !sw.isActiveAndEnabled || sw.transform_content == null) return;
            Transform root = sw.transform_content.Find(MetaRootName);
            if (root == null || !root.gameObject.activeInHierarchy) return;
            if (page == Page.Speech || page == Page.Writing)
            {
                Language lang = SelectedMetas.selected_language;
                LanguageWindow win = sw.GetComponent<LanguageWindow>();
                if (win != null && lang != null && lang.id == subjectId && lang.isAlive())
                    RenderLanguageWideWindow(win, sw, lang, true);
            }
            else if (page == Page.Exchange || page == Page.Integration)
            {
                Culture culture = SelectedMetas.selected_culture;
                CultureWindow win = sw.GetComponent<CultureWindow>();
                if (win != null && culture != null && culture.id == subjectId && culture.isAlive())
                    RenderCultureWideWindow(win, sw, culture, true);
            }
            else if (page == Page.Worship)
            {
                Religion faith = SelectedMetas.selected_religion;
                ReligionWindow win = sw.GetComponent<ReligionWindow>();
                if (win != null && faith != null && faith.id == subjectId && faith.isAlive())
                    RenderReligionWideWindow(win, sw, faith, true);
            }
        }
    }
}

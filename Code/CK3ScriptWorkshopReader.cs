using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Button = UnityEngine.UI.Button;
using Image = UnityEngine.UI.Image;
using Native = CK3TabletopMod.CK3DeJureNativeWindow;
using Page = CK3TabletopMod.CK3FolioUI;
using Theme = CK3TabletopMod.CK3WanguoTheme;

namespace CK3TabletopMod
{
    internal static partial class CK3ScriptWorkshop
    {
        // Notes follow the actual word groups in CK3LanguageExamples, including
        // the right-to-left reading order of the Arabic model.
        private static readonly string[][] Marginalia =
        {
            new[] { "「國」简作「国」，外围的方框都保留下来。", "「護」简作「护」，左边的言旁也简化了。", "城有土旁，池有水旁。二字在此合指城邑。" },
            new[] { "「商」下有一口，「人」只用一撇一捺。", "「運」与「送」都有走之旁，字形点出移动。", "「穀」简作「谷」。「物」左边是牛旁。" },
            new[] { "「使」从人。「者」把动作引向做事的人。", "「攜」简作「携」，手旁仍在；「來」简作「来」。", "「書」简作「书」。「信」由人旁和言构成。" },
            new[] { "「僧」左边是单人旁，右边是「曾」。", "「分」下有刀。分发的「发」原写「發」，与头发的「髮」有别。", "「食」上方像人字。「物」也出现在《行商簿》的「穀物」里。" },
            new[] { "「騎」简作「骑」，右边的「奇」在两种写法中都保留下来。", "「追」有走之旁，「趕」有走字旁，都与行走有关。", "「敵」简作「敌」，右边仍是反文旁。" },

            new[] { "句首用大写 R，末尾的 x 合写 k 与 s 两个音。", "起首的 u 是元音字母；末尾的 m 贴着 e。", "两个 d 的竖笔都向上伸，留意它与 b 的朝向。" },
            new[] { "大写 M 有两道斜笔，在中间相接。", "本词有两处 um；可把它们认作重复的字串。", "开头的 v 下尖，末尾的 t 有一道短横。" },
            new[] { "大写 N 以一斜连两竖，词中另有小写 n。", "中央两枚 t 连写，抄录时别漏掉一枚。", "a 后有两个 f。重写辅音字母有辨音作用。" },
            new[] { "先找中央的 ch。c 像开口的圆，h 有向上的长竖。", "中间的 b 有一竖，圆肚向右，与 d 的方向相反。", "数一数上方的点。三个 i 分散在词首、词中和词尾附近。" },
            new[] { "q 的竖笔落到基线下，紧随它的是 u。", "词尾的 em 也出现在《城防榜》的 urbem 里。", "中间也有 qu。和本句的 Eques 对照，找出同样的两枚字母。" },

            new[] { "末尾的软音符号不单独发音，标示前面的辅音软化。", "转写里的 shch 在原文中只占一个字母，右下带尾。", "两个圆圈都是元音字母，字形相同，重音位置会影响读音。" },
            new[] { "末尾字母右下有小尾，读作 ts。", "第四个字母上有两点，转写为 yo。", "开头形似数字 3 的字母读作 z。" },
            new[] { "开头像门框的字母读作 p，两个圆圈都是 o。", "第二个字母形似拉丁小写 p，在此读作 r。", "转写中的撇号对应软音符号，原文占一个字位。" },
            new[] { "末尾两笔交叉，看起来像拉丁字母 x，转写为 kh。", "倒数第二个字母有两点，转写为 yo。", "开头一个字母转写为 ye。末尾的字母形似 y，读作 u。" },
            new[] { "起首字母有上下两个圆肚，形似大写 B，转写为 v。", "第 3、6、9 个字母形状相同，都转写为 e。", "倒数第二个字母像直角，转写为 g。它两旁各有一个 a。" },

            new[] { "从右边起，首字母下有两点；中间的辅音由连笔串起。", "右起前两个字母是定冠词，短元音通常省写。", "最左一枚是词尾的圆形字母，上有两点。" },
            new[] { "首字母下两点，次字母上一点，点位帮助区分相近字形。", "长元音用字母写出，短元音从读法中补足。", "词中和词尾各有一枚下方单点的 b，连写形不同。" },
            new[] { "右起首字母下有两点，最左一枚下有一点。", "起首定冠词的 l 在读法中随 r 同化，写法仍保留。", "最末的圆形字母上有两点，与上一笔相连。" },
            new[] { "右起第三个字母上方有叠音符号，转写中用 zz 表示。", "左端字母下面有一点，读作 b。", "词首和词尾附近各有一条长竖。短元音没有逐个写出。" },
            new[] { "最右一枚下有两点，紧接的一枚有向上伸出的长竖。", "右起第三个字母上有一点，最左端的 s 有连续的齿形。", "左端的叠音符号写在字母上方，转写中以 ww 收尾。" },

            new[] { "汉字「王」后接假名。假名右上的两点是浊音符。", "「城」写词义，后面的假名标明它是动作的对象。", "「守」是汉字，圆转的收笔是送假名 ru。" },
            new[] { "两个汉字组成名词，再接一枚带浊音符的假名。", "「穀物」保留繁复的穀字，后接读作 o 的助词。", "末尾假名右上有两点，把 fu 变成 bu。" },
            new[] { "「使者」之后的假名标出送信人是主语。", "「手紙」两个汉字连用，整词在这里指信件。", "一枚汉字之后连写两枚假名，读作 ke、ru。" },
            new[] { "汉字「僧」后面的假名带浊点，读作 ga。", "两枚汉字之间的假名右上有两点，把 he 变成 be。", "「配」左边是酉，后面另接读作 ru 的假名。" },
            new[] { "「騎」左边的马旁保留繁体，后接「兵」与助词。", "「敵」后跟一枚假名，读作 o。", "「追」后面的一枚假名读 u，与前面的 o 相接。" },

            new[] { "从顶端向下读。相同元音接在不同字母后，连笔也随之变化。", "词尾与宾格后缀之间留有窄缝，两段仍属一词。", "沿竖脊找字母，最下的尾笔与词干略分离。" },
            new[] { "这枚长词从左列起笔，一列到底再移向右列。", "上部的齿形沿竖脊相接，末尾另起一笔的元音转写为 -a。", "转写里的 ge 连着出现两次。注意辨认重复的笔画。" },
            new[] { "左列最短。开头和末尾的字母各用其位置上的形态。", "竖脊两侧的齿与圈都是字形的一部分。", "读到右列底端，最后的元音与词干分写。" },
            new[] { "这一列较短。末尾单独写出的元音在转写里用 -a 标出。", "沿竖脊看两个圆圈。它们分别对应转写中的 o 和 u。", "留意竖脊旁并排的两个点，以及最下方单独写出的尾笔。" },
            new[] { "中间的空隙把 morin 和 cherig 分开。两词同列，合指骑兵。", "末尾单独的一小段是宾格后缀 -i，仍归入这一词组。", "转写中 ge 重复两次。沿竖脊从上往下找相邻的两处弯笔。" },

            new[] { "字母上方的横线贯通全词，两个长 a 都用右侧附标表示。", "最上方的点表示鼻音，别把它误作纸上墨渍。", "中间的辅音组成合写字；短 i 的符号写在辅音左边。" },
            new[] { "开头两个辅音合写，末字的长 i 符号沿右边上挑。", "中段是辅音合写，顶部小点表示鼻音。", "末音节读 ti，短 i 的附标在辅音左侧。" },
            new[] { "第一字下有长 u 的附标，末尾两点表示送气尾音。", "末字下面的斜笔取消固有元音，故读 m 收尾。", "最前面是独立的长元音字母，后面还有元音附标。" },
            new[] { "右端竖排两点，表示送气尾音。短 u 的附标写在合写字下方。", "横线上的一点表示鼻音。下方的 d 和 y 连成合写字。", "开头的 vi 与末尾的 ti 都把短 i 的附标写在辅音左边。" },
            new[] { "中间的 sh 和 v 合写。右端的长 i 附标向左弯过顶线。", "末尾 m 下方的短斜笔表示这里不再另读一个元音。", "开头是独立的 a，接着的 nu 把短 u 写在辅音下方。" },

            new[] { "起首的元音符号先写在左边，读时与后面的辅音合在一起。", "元音符号与辅音并排书写，两处长元音的形状相同。", "主字下方还藏着辅音的脚形，二者合成辅音丛。" },
            new[] { "辅音下接脚形，围绕主字的笔画合起来构成音节。", "上方的小记号是依附在辅音上的元音。", "下方的辅音脚形与主字构成词首的 sr。" },
            new[] { "第一枚辅音下面带着元音附标。", "首音节上方有鼻音记号；中间不逐词留空。", "辅音脚形写在主字下方，不能另当一个音节读。" },
            new[] { "第一组辅音带有 r 的脚形，在主字左下绕出一道弯。", "元音符号写在第一个辅音左边，读时却在辅音之后。", "两个长 a 都用相似的右侧附标写出。" },
            new[] { "末尾竖排的两点属于 seh 这个音节，不能当成句末标点。", "前半词的元音写在辅音左侧，后半词的长 a 写在右侧。", "中间辅音下接 r 的脚形，长 u 的元音附标也在字下方。" }
        };

        // The bookmark, current gloss and exercise are view state. Credits for
        // completing a proof live in the save, so closing a window cannot reset them.
        private static long readingLanguage = -1;
        private static string readingScript;
        private static int selectedTopic;
        private static int selectedWord;
        private static bool proofing;
        private static int wrongWord = -1;

        // Share the printing house's titles and atlas state with the school.
        internal static string TopicTitle(int topic) => Titles[topic];
        internal static bool HasInscriptions() => LoadAtlas();

        private static void ClearReader()
        {
            generation++;
            ReleaseAtlas();
            readingLanguage = -1;
            readingScript = null;
            SelectTopic(0);
        }

        internal static void SelectVolume(Language language, int number)
        {
            if (!Live(language) || number < 1 || number > ScriptEdition.Count) return;
            var record = CK3WanguoMetaSystem.GetOrCreateLanguage(language);
            if (record == null || record.LanguageId != language.id) return;
            generation++;
            readingLanguage = language.id;
            readingScript = record.ScriptName;
            SelectTopic(number - 1);
        }

        private static void SelectTopic(int topic)
        {
            selectedTopic = topic;
            selectedWord = 0;
            wrongWord = -1;
            proofing = false;
        }

        // Bind every listener to a particular rendering, including the printed
        // title and exercise it displayed. Native windows are pooled across tabs.
        private static int generation;

        private sealed class Reading
        {
            internal readonly string ReadOnly;
            internal bool CanEdit { get { return ReadOnly == null; } }
            private readonly Transform header;
            private readonly Language language;
            private readonly WanguoLanguageRecord record;
            private readonly ScriptEdition press;
            private readonly int issue, year, topic, revision, scriptVersion, namingStyle;
            private readonly long languageId, courtId, rulerId;
            private readonly Kingdom court;
            private readonly Actor ruler;
            private readonly UnityAction refresh;

            internal Reading(Transform header, Language language, WanguoLanguageRecord record,
                ScriptEdition press, UnityAction refresh)
            {
                this.header = header;
                this.language = language;
                this.record = record;
                this.press = press;
                this.refresh = refresh;
                issue = ++generation;
                languageId = language.id;
                topic = selectedTopic;
                year = Date.getCurrentYear();
                revision = press != null ? press.Revision : -1;
                scriptVersion = record.ScriptVersion;
                namingStyle = record.NamingStyle;
                ReadOnly = Restriction(language, out court, out ruler);
                courtId = court != null ? court.id : -1;
                rulerId = ruler != null ? ruler.id : -1;
            }

            private bool CanSign()
            {
                Kingdom current;
                Actor king;
                return CanEdit && year == Date.getCurrentYear() && Restriction(language, out current, out king) == null &&
                    current == court && king == ruler && (king == null || (king.id == rulerId && current.id == courtId)) &&
                    record == CK3WanguoMetaSystem.GetOrCreateLanguage(language) && record.LanguageId == languageId &&
                    record.ScriptVersion == scriptVersion && record.NamingStyle == namingStyle &&
                    press == Find(languageId) && (press == null || press.Revision == revision);
            }

            internal UnityAction Bind(UnityAction action, bool edit = false)
            {
                return () =>
                {
                    if (issue != generation || header == null || !header.gameObject.activeInHierarchy ||
                        !ScrollWindow.isCurrentWindow("language") ||
                        !Live(language) || language.id != languageId || SelectedMetas.selected_language != language ||
                        !ReferenceEquals(loadedStats, World.world.map_stats) || selectedTopic != topic) return;
                    if (record.ScriptName != readingScript || (edit && !CanSign()))
                    {
                        proofing = false;
                        wrongWord = -1;
                        Page.Toast("校样、进度或委印人已有变动，请核对后重试。");
                    }
                    else
                        action();
                    refresh();
                };
            }
        }

        internal static void Build(Transform parent, Language language, WanguoLanguageRecord rec, UnityAction refresh)
        {
            if (parent == null || refresh == null || !Live(language) || rec == null || rec.LanguageId != language.id) return;
            ScriptEdition press = Find(language.id);
            if (readingLanguage != language.id || readingScript != rec.ScriptName)
            {
                readingLanguage = language.id;
                readingScript = rec.ScriptName;
                SelectTopic(press != null && press.Active >= 0 ? press.Active : 0);
            }
            RectTransform titles = Native.CreateHRow(parent, 3f);
            Reading view = new Reading(titles, language, rec, press, refresh);
            if (!view.CanEdit || press == null || !press.CanProof(selectedTopic)) proofing = false;
            for (int i = 0; i < Titles.Length; i++)
            {
                if (i > 0 && i % 3 == 0) titles = Native.CreateHRow(parent, 3f);
                int topic = i;
                int percent = press != null ? press.Progress(topic) : 0;
                string state = percent == 100 ? "已印" : press != null && press.Active == topic
                    ? "刻印 " + percent + "%" : percent > 0 ? "暂存 " + percent + "%" : "底本";
                Page.Choice(titles, Titles[i] + "  ·  " + state, Page.Script,
                    view.Bind(() => SelectTopic(topic)), selectedTopic == i);
            }

            int style = CK3WanguoMetaSystem.ScriptStyle(rec);
            DrawCopybook(parent, rec, style, press, selectedTopic, view);
            DrawOrders(parent, language, rec, press, selectedTopic, view);
        }

        private static void DrawCopybook(Transform parent, WanguoLanguageRecord rec, int style,
            ScriptEdition press, int topic, Reading view)
        {
            int script = style == 0 && rec.ScriptName == "汉字" ? TraditionalHan : style;
            CK3LanguageExamples.Phrase phrase = CK3LanguageExamples.Get(style, topic);
            RectTransform paper = Native.CreateVCol(parent, 3f, true);
            paper.name = "ScriptCopybook";
            paper.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(10, 10, 8, 8);
            Image ground = paper.gameObject.AddComponent<Image>();
            ground.color = Theme.ColBookPaper;
            ground.raycastTarget = false;
            Frame(paper, Theme.SpriteBookPaperGrain, Image.Type.Simple);
            Frame(paper, Theme.SpriteBookDoubleFrame, Image.Type.Sliced);

            RectTransform header = Native.CreateHRow(paper, 5f);
            Theme.CreateBookSealBadge(header, proofing ? "校样" : "字帖", Theme.ColBookSealBg, Theme.ColBookSealInk, 8);
            bool hasAtlas = LoadAtlas();
            string direction = !hasAtlas ? "转写从左向右" :
                style == 3 ? "从右向左" : style == Mongolian ? "竖书，左列起" : "从左向右";
            string model = CK3LanguageExamples.Model(style).Model;
            string heading = Page.Short(rec.ScriptName, 10) + "  ·  " + model + "范本  ·  " + direction;
            PaperText(header, heading, Theme.ColBookRubric, 9).fontStyle = FontStyle.Bold;
            if (style != rec.NamingStyle)
                PaperText(paper, "这里用" + model + "范句展示借入的文字。本语语法不变，可按词义对读。", Theme.ColBookInkMuted);
            if (!hasAtlas)
                PaperText(paper, "原文字帖未载入，暂以拉丁转写对读。", Theme.ColBookRubric);

            if (!proofing)
            {
                Inscription(paper, script, topic, -1, Theme.ColBookInk, style == Mongolian ? 65f : 29f);
                PaperText(paper, "译文  ·  " + phrase.Translation, Theme.ColBookJadeInk, 9).fontStyle = FontStyle.Bold;
            }
            else
            {
                string wanted = phrase.Glosses[press.MissingWord(topic)];
                PaperText(paper, "找回错放的字版。哪一枚写着「" + wanted + "」？", Theme.ColBookRubric, 10);
            }

            Theme.CreateBookRule(paper);
            RectTransform words = Native.CreateHRow(paper, 4f);
            for (int i = 0; i < 3; i++)
            {
                int word = ScriptEdition.WordAt(hasAtlas ? style : 0, topic, i, proofing);
                WordBlock(words, press, phrase, script, topic, word, view);
            }

            if (proofing)
            {
                string tip = wrongWord >= 0 ? "这枚是「" + phrase.Glosses[wrongWord] + "」，再找找看。"
                    : "点选字版校勘。答对加 " + Math.Min(ScriptEdition.ProofPoints, 100 - press.Progress(topic)) + " 点，每册只奖励一次。";
                PaperText(paper, tip, wrongWord >= 0 ? Theme.ColBookRubric : Theme.ColBookInkBody);
            }
            else
            {
                string note = hasAtlas ? Marginalia[style * ScriptEdition.Count + topic][selectedWord]
                    : CK3LanguageExamples.Role(phrase.Order[selectedWord]) + "  ·  " + phrase.Note;
                PaperText(paper, "「" + phrase.Glosses[selectedWord] + "」  " + note, Theme.ColBookInkBody);
                if (style != rec.NamingStyle)
                {
                    int local = ScriptEdition.ParallelWord(style, rec.NamingStyle, topic, selectedWord);
                    CK3LanguageExamples.Phrase home = CK3LanguageExamples.Get(rec.NamingStyle, topic);
                    string modelName = CK3LanguageExamples.Model(rec.NamingStyle).Model;
                    RectTransform pair = Native.CreateHRow(paper, 6f);
                    PaperText(pair, "本语对读  ·  " + modelName + "范本", Theme.ColBookAzureInk);
                    if (hasAtlas)
                    {
                        RectTransform original = Native.CreateVCol(pair, 0f, true);
                        LayoutElement size = original.GetComponent<LayoutElement>();
                        size.minWidth = size.preferredWidth = 66;
                        Inscription(original, rec.NamingStyle, topic, local, Theme.ColBookInk, WordHeight(rec.NamingStyle));
                    }
                    PaperText(pair, home.Readings[local] + "  ·  " + home.Glosses[local], Theme.ColBookAzureInk);
                }
                PaperText(paper, hasAtlas ? "点字版看释义  ·  版下为简式转写" : "点选转写看释义", Theme.ColBookInkMuted, 7);
            }
        }

        // Tall Khmer vowel marks and long Latin/Cyrillic words shrink the
        // main letter forms in a fixed cell. Give them more room on the page.
        private static float WordHeight(int style)
        {
            if (style == Mongolian) return 54f;
            if (style == 7) return 24f;
            return style == 1 || style == 2 ? 22f : 18f;
        }

        private static void WordBlock(Transform row, ScriptEdition press,
            CK3LanguageExamples.Phrase phrase, int script, int topic, int word, Reading view)
        {
            bool selected = !proofing && selectedWord == word;
            RectTransform cell = Native.CreateVCol(row, 2f, true);
            cell.name = "Woodblock";
            cell.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(3, 3, 4, 4);
            LayoutElement layout = cell.GetComponent<LayoutElement>();
            layout.minWidth = layout.preferredWidth = 0f;
            Image bg = cell.gameObject.AddComponent<Image>();
            Button button = cell.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            ColorBlock colors = button.colors;
            colors.normalColor = selected ? Theme.ColBookBtnActiveBg : Theme.ColBookPaperDeep;
            colors.highlightedColor = selected ? Theme.ColBookSealBg : Theme.ColBookPaperLight;
            colors.selectedColor = colors.highlightedColor;
            colors.pressedColor = selected ? Theme.ColBookRubric : Theme.ColBookPaperCard;
            colors.fadeDuration = 0.12f;
            button.colors = colors;

            Color ink = selected ? Theme.ColBookBtnActiveFg : Theme.ColBookInk;
            Inscription(cell, script, topic, word, ink, WordHeight(script));
            if (!proofing && atlas != null) PaperText(cell, phrase.Readings[word], ink);
            button.onClick.AddListener(view.Bind(() =>
            {
                if (!proofing) selectedWord = word;
                else if (press != null && press.Proof(topic, word))
                {
                    proofing = false;
                    selectedWord = word;
                    Page.Toast("校勘无误。" + Result(SelectedMetas.selected_language, press, topic, Date.getCurrentYear()));
                }
                else wrongWord = word;
            }, proofing));
        }

        private static void DrawOrders(Transform parent, Language language, WanguoLanguageRecord rec,
            ScriptEdition press, int topic, Reading view)
        {
            int progress = press != null ? press.Progress(topic) : 0;
            bool active = press != null && press.Active == topic;
            bool printed = progress == 100;
            string title = "刊坊  ·  " + Titles[topic] + "    " + (printed ? "已发往各地" : progress + " / 100");
            RectTransform orders = Page.Panel(parent, Page.Script, title);
            if (!printed)
            {
                if (progress > 0) Native.CreateProgressBar(orders, progress / 100f, Page.Script);
                if (CK3InstitutionSystem.Ready && !CK3MapReplaySystem.IsReplaying)
                {
                    IndexEditions(false);
                    bool borrowed = CanBorrow(rec, topic);
                    int pace = Pace(language, borrowed);
                    int years = (100 - progress + pace - 1) / pace;
                    string timing = (active ? "刊刻中" : "开工后") + "每年 +" + pace + "，约需 " + years + " 年。";
                    Page.Body(orders, timing + (borrowed ? "已借同文字版，含 +6。" : "城邑与著书越多，刊刻越快。"));
                }
                if (view.CanEdit && !active && press != null && press.Active >= 0)
                    Page.Body(orders, "改刻将暂停《" + Titles[press.Active] + "》，已有进度保留。", Page.Script);

                RectTransform row = Native.CreateHRow(orders, 3f);
                if (!view.CanEdit)
                    Page.Body(row, view.ReadOnly, Theme.ColMuted);
                else if (press == null && Presses.Count >= Capacity)
                    Page.Body(row, "刊坊已满，无法开设新坊。", Theme.ColMuted);
                else if (!active)
                {
                    string order = progress > 0 ? "接续刊刻" : press != null && press.Active >= 0 ? "改刻此册" : "开版刊刻";
                    Page.Choice(row, order, Page.Script, view.Bind(() =>
                    {
                        ScriptEdition work = OpenPress(language);
                        if (work == null) Page.Toast("刊坊已满，无法开设新坊。");
                        else if (work.Begin(topic, Date.getCurrentYear())) Page.Toast("《" + Titles[topic] + "》已开版。");
                    }, true));
                }
                else if (press.CanProof(topic))
                {
                    Page.Choice(row, proofing ? "返回字帖" : "亲自校勘  + " + Math.Min(ScriptEdition.ProofPoints, 100 - progress), Page.Script, view.Bind(() =>
                    {
                        proofing = !proofing;
                        wrongWord = -1;
                    }, true), proofing);
                }
                else Page.Body(row, "此册已校勘，等待刊行。", Page.Script);
            }

            Page.Body(orders, (printed ? "现有效果" : "刊行后") + "  ·  识字率 +" +
                ScriptEdition.LiteracyPerBook + " 个百分点，学此语每年 +1 点。\n官语效果  ·  " + Benefits[topic] + "。", Page.Script);
            Page.Body(orders, "本语识字率 " + rec.LiteracyPct + "%（上限 98%） ·  已刊 " + (press != null ? press.PublishedCount : 0) +
                "/" + ScriptEdition.Count + " 册。换字保留稿件和刊本。", Theme.ColMuted);
        }

        private static Text PaperText(Transform parent, string value, Color ink, int size = 8)
        {
            Text text = Native.CreateText(parent, value, size, ink, TextAnchor.MiddleCenter);
            text.supportRichText = false;
            text.raycastTarget = false;
            Shadow shadow = text.GetComponent<Shadow>();
            if (shadow != null) shadow.enabled = false;
            return text;
        }

        private static void Frame(Transform parent, Sprite sprite, Image.Type type)
        {
            GameObject go = new GameObject("WoodcutFrame", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.GetComponent<LayoutElement>().ignoreLayout = true;
            RectTransform rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            Image frame = go.GetComponent<Image>();
            frame.sprite = sprite;
            frame.type = type;
            frame.raycastTarget = false;
        }
    }
}

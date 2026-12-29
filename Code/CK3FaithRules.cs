using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CK3TabletopMod
{
    // No Unity or game references here. The yearly census and the previews use the same rules.
    internal static partial class CK3FaithSystem
    {
        internal const int Capacity = 60, CourtGift = 12, CourtPeace = 4;
        internal const int Heal = 15, Patients = 4, Pilgrims = 3, Renown = 2, PreacherXp = 3;
        internal enum Shrine { Missing, Occupied, Empty, Shared, Home }
        internal enum Rite { Pilgrimage, Alms, Sermon }

        internal static int Treatment(int health, int maximum)
        {
            return health > 0 && health < maximum ? Math.Min(Heal, maximum - health) : 0;
        }

        internal static Shrine ShrineState(bool living, bool occupied, bool congregation, bool stateFaith)
        {
            if (!living) return Shrine.Missing;
            if (occupied) return Shrine.Occupied;
            if (!congregation) return Shrine.Empty;
            return stateFaith ? Shrine.Home : Shrine.Shared;
        }

        internal struct Customs
        {
            internal readonly int Offerings, ShrineGift, HeadGift, Tithe;
            internal readonly bool Charitable, PilgrimFaith, Inclusive, KinOnly;
            internal readonly string Teaching;
            internal readonly int Listeners, Friction;

            internal Customs(string[] doctrines, string[] rules, int tolerance, int zeal,
                int freeAdults, bool hasHead, Shrine shrine)
            {
                string text = Slot(doctrines, 2), worship = Slot(doctrines, 3), spread = Slot(rules, 6);
                Offerings = freeAdults < 1 ? 0 : freeAdults >= 100 ? 3 : freeAdults >= 20 ? 2 : 1;
                ShrineGift = shrine == Shrine.Home ? 2 : shrine == Shrine.Shared ? 1 : 0;
                HeadGift = freeAdults > 0 && hasHead ? 1 : 0;
                Tithe = freeAdults > 0 && Slot(doctrines, 6) == "什一税" ? 1 : 0;
                Teaching = text == "译经" ? text : worship == "礼乐教化" || worship == "冥想" ? worship :
                    spread == "典籍教化" ? spread : null;
                Charitable = worship == "行善济世";
                PilgrimFaith = worship == "朝圣";
                Inclusive = tolerance >= 70;
                KinOnly = spread == "唯限本族";
                Listeners = 1 + (zeal >= 70 ? 1 : 0) + (spread == "积极宣教" ? 1 : 0)
                    + (Slot(doctrines, 4) == "传教热忱" ? 1 : 0);
                Friction = tolerance <= 30 ? 2 : 0;
            }

            private static string Slot(string[] values, int index)
            {
                return values != null && values.Length > index ? values[index] : null;
            }

            internal int Income { get { return Offerings == 0 ? 0 : Offerings + ShrineGift + HeadGift + Tithe; } }
            internal int AnnualXp { get { return Teaching != null ? 4 : 2; } }
            internal int AnnualPeace { get { return Charitable ? 2 : 1; } }
            internal int PilgrimXp { get { return Teaching != null ? 9 : 6; } }
            internal int Relief { get { return Charitable ? 9 : 6; } }

            internal int UnrestAfter(Rite rite, int unrest, int converts)
            {
                if (rite == Rite.Alms) return Math.Max(0, unrest - Relief);
                if (rite == Rite.Sermon && converts > 0) return Math.Min(100, unrest + Friction);
                return unrest;
            }

            internal int Cost(Rite rite)
            {
                switch (rite)
                {
                    case Rite.Pilgrimage: return PilgrimFaith ? 12 : 16;
                    case Rite.Alms: return Charitable ? 9 : 12;
                    case Rite.Sermon: return 10;
                    default: throw new ArgumentOutOfRangeException(nameof(rite));
                }
            }

            internal bool AcceptListener(bool adult, bool sameSpecies, bool sameCulture,
                bool hasReligion, bool protectedPerson)
            {
                return adult && sameSpecies && (!KinOnly || sameCulture) && !hasReligion && !protectedPerson;
            }
        }

        // Parish disputes concern a public rite, a register, a lesson or a common
        // expense. No household, marriage, succession, sex or kinship data is edited.
        internal struct Remedy
        {
            internal readonly string Label;
            internal readonly int Incense, Unrest, Experience;

            internal Remedy(string label, int incense, int unrest, int experience)
            {
                Label = label;
                Incense = incense;
                Unrest = unrest;
                Experience = experience;
            }
        }

        internal sealed class Hearing
        {
            internal readonly string Rule, Title, Question;
            internal readonly Remedy First, Second;

            private Hearing(string rule, string title, string question, Remedy first, Remedy second)
            {
                Rule = rule;
                Title = title;
                Question = question;
                First = first;
                Second = second;
            }

            // Four possible local customs for each of the first six rule slots.
            // Use names, not array ordinals, so a reform changes the actual issue.
            private static readonly Hearing[] Cases =
            {
                new Hearing("一夫一妻", "双名礼簿", "新人愿在祈福簿上并列署名，重抄整册的费用由谁负担？",
                    new Remedy("补贴抄写", -3, -4, 1), new Remedy("按册募资", 2, 2, 1)),
                new Hearing("纳妾制", "偏房祭席", "几户人家对祭席先后争执不下，旁席已经挤到廊外。",
                    new Remedy("添设平席", -4, -5, 1), new Remedy("分时主持", 0, 1, 4)),
                new Hearing("一夫多妻", "各房祈愿", "各房都想在家祭中单独受祝，原定的时辰已经不够。",
                    new Remedy("增设祭场", -4, -4, 2), new Remedy("合办募灯", 2, 3, 2)),
                new Hearing("贵族联姻优先", "礼堂排期", "贵族婚礼占去吉日，原已候礼的平民来请另辟礼堂。",
                    new Remedy("另租礼堂", -4, -6, 1), new Remedy("劝贵族捐席", 1, 1, 2)),

                new Hearing("严禁离婚", "离居求助", "两户久已离居的教众前来求助，礼堂要怎样安排劝和？",
                    new Remedy("分户走访", -3, -4, 2), new Remedy("开堂讲和", 0, 1, 4)),
                new Hearing("教廷准许", "远途陈情", "有人递交和离陈情，往返圣座的信使尚缺盘缠。",
                    new Remedy("代付旅费", -3, -4, 1), new Remedy("合递募资", 1, 1, 2)),
                new Hearing("七出休妻", "申辩之席", "乡老争论家事陈词该先听哪一方，已有数户拒绝出席。",
                    new Remedy("各设听席", -4, -5, 2), new Remedy("当堂轮陈", 0, 2, 4)),
                new Hearing("合意和离", "旧誓归档", "双方请封存往年的誓词，保管礼簿的人却无柜可用。",
                    new Remedy("置柜封存", -2, -3, 1), new Remedy("募纸抄档", 1, 2, 3)),

                new Hearing("神职独身", "老祭司寓所", "年迈的独身祭司无人照料，教众请将空屋修成安养所。",
                    new Remedy("修缮空屋", -4, -6, 1), new Remedy("募捐轮值", 2, 2, 2)),
                new Hearing("允许娶妻", "祭舍分账", "祭司与家人共用一处炊房，公用柴薪和家用柴薪难分。",
                    new Remedy("另设公灶", -3, -4, 1), new Remedy("公开记账", 0, 1, 4)),
                new Hearing("世袭祭司", "旧印交接", "历代掌礼的家族交接祭印，仪轨副本却已散失。",
                    new Remedy("访老补录", -3, -3, 3), new Remedy("募刻新本", 2, 2, 1)),
                new Hearing("科举任官", "礼试灯烛", "礼试将近，家贫的应试者盼夜里也能入堂温习。",
                    new Remedy("添灯延时", -2, -3, 2), new Remedy("主礼开讲", 0, 1, 4)),

                new Hearing("男主外女主内", "内外两簿", "内堂和外堂各记一册，节庆物资却被两边重复领走。",
                    new Remedy("重编合册", -3, -3, 3), new Remedy("分堂核账", 0, 1, 4)),
                new Hearing("男女平等", "同堂听经", "讲席向所有人开放，听众太多，后到者只能站在雨里。",
                    new Remedy("搭棚添席", -4, -5, 1), new Remedy("分班再讲", 0, 1, 4)),
                new Hearing("女祭司尊崇", "传唱祭歌", "女祭司请将祭歌教给新学徒，现有曲谱只够一人用。",
                    new Remedy("抄谱分送", -3, -3, 3), new Remedy("募办歌会", 2, 2, 2)),
                new Hearing("严格闺训", "隔帘问学", "内堂传来的问笺越积越多，隔帘听讲的人迟迟等不到答复。",
                    new Remedy("增聘答疑", -3, -5, 1), new Remedy("主礼回笺", 0, 1, 4)),

                new Hearing("禁绝近亲", "谱牒缺页", "旧谱遭了水灾，几户人家请在下次礼典前补清世系。",
                    new Remedy("寻访补谱", -4, -5, 2), new Remedy("合募修谱", 2, 3, 1)),
                new Hearing("表亲可婚", "两支同祭", "姑舅两支争用同一张祭案，双方都携来了供品。",
                    new Remedy("另备祭案", -2, -3, 1), new Remedy("主礼轮祭", 0, 1, 4)),
                new Hearing("宗室通婚", "宗谱存本", "宗室联姻的旧谱只剩一卷，礼官担心原本来回借阅会破损。",
                    new Remedy("缮写副本", -3, -3, 3), new Remedy("请宗室募刻", 2, 2, 1)),
                new Hearing("同姓不婚", "同姓异乡", "外来教众与本地大族同姓，请查明旧籍，免得传言再起。",
                    new Remedy("遣人查籍", -4, -6, 1), new Remedy("当堂询证", 0, 2, 4)),

                new Hearing("无特别戒律", "百味公宴", "各地教众带来不同菜肴，公宴的灶位和席面该如何安排？",
                    new Remedy("增设公灶", -3, -4, 1), new Remedy("募办公宴", 2, 2, 1)),
                new Hearing("严禁酒肉", "旧供改礼", "客商按家乡礼俗送来酒肉，礼堂不能直接摆上供桌。",
                    new Remedy("备茶代礼", -2, -3, 2), new Remedy("募茶讲仪", 1, 2, 3)),
                new Hearing("素食净口", "冬日斋席", "时蔬难得，许多教众担心冬日斋会无法照常举行。",
                    new Remedy("补贴斋席", -4, -6, 1), new Remedy("合募豆谷", 2, 2, 1)),
                new Hearing("斋月禁食", "日落开席", "日落后开斋的人挤满院落，年长者要在门外等候。",
                    new Remedy("开设分席", -3, -5, 1), new Remedy("主礼分时", 0, 1, 4))
            };

            internal static Hearing Find(string rule)
            {
                foreach (Hearing issue in Cases)
                    if (issue.Rule == rule) return issue;
                return null;
            }

            internal static Hearing For(long faith, int year, string[] rules)
            {
                if (faith <= 0 || year < 0 || rules == null) return null;
                int slot = (int)((faith % 6 + year) % 6);
                if (slot >= rules.Length) return null;
                for (int i = slot * 4; i < slot * 4 + 4; i++)
                    if (Cases[i].Rule == rules[slot]) return Cases[i];
                return null;
            }
        }

        internal enum Counsel { None, Thrift, Peace, Practice, Restraint }

        // An annual reading rotates through the actual creed. Each selected
        // precedent affects one side by exactly one point, never stacking.
        internal struct Precedent
        {
            internal readonly string Doctrine, Maxim;
            internal readonly Counsel Effect;

            private Precedent(string doctrine, string maxim, Counsel effect)
            {
                Doctrine = doctrine;
                Maxim = maxim;
                Effect = effect;
            }

            internal string EffectText
            {
                get
                {
                    switch (Effect)
                    {
                        case Counsel.Thrift: return "甲少耗 1 香火";
                        case Counsel.Peace: return "甲最多再减 1 动荡";
                        case Counsel.Practice: return "乙主礼基础经验 +1";
                        case Counsel.Restraint: return "乙少增 1 动荡";
                        default: return string.Empty;
                    }
                }
            }

            internal static Precedent Read(string text)
            {
                switch (text)
                {
                    case "天命": return new Precedent(text, "民心可见天意", Counsel.Peace);
                    case "预定": return new Precedent(text, "尽心守分", Counsel.Practice);
                    case "宇宙循环": return new Precedent(text, "盛时须为来日留余", Counsel.Thrift);
                    case "神谕": return new Precedent(text, "先静听，再陈词", Counsel.Restraint);
                    case "自然之道": return new Precedent(text, "因地取材，礼从简约", Counsel.Thrift);
                    case "末日审判": return new Precedent(text, "经手之事皆须自省", Counsel.Practice);
                    case "轮回": return new Precedent(text, "善因可结善果", Counsel.Peace);
                    case "祖灵": return new Precedent(text, "请长者讲述祖训", Counsel.Restraint);
                    case "冥界": return new Precedent(text, "慎守礼仪，敬畏幽明", Counsel.Practice);
                    case "寂灭": return new Precedent(text, "舍浮华以息争端", Counsel.Thrift);
                    case "口传": return new Precedent(text, "边讲边记，薪火相传", Counsel.Practice);
                    case "唯读圣语": return new Precedent(text, "共诵同一句经文", Counsel.Restraint);
                    case "封经": return new Precedent(text, "循旧典，免重修之费", Counsel.Thrift);
                    case "祈祷": return new Precedent(text, "同声祝祷，宽慰乡人", Counsel.Peace);
                    case "斋戒": return new Precedent(text, "省宴饮，留余资", Counsel.Thrift);
                    case "圣像艺术": return new Precedent(text, "借画中故事解纷", Counsel.Restraint);
                    case "神授君权": return new Precedent(text, "奉命护持一方安宁", Counsel.Peace);
                    case "教阶制": return new Precedent(text, "循次学习掌礼之法", Counsel.Practice);
                    case "会众自治": return new Precedent(text, "乡邻相商，彼此体谅", Counsel.Restraint);
                    case "神职世袭": return new Precedent(text, "沿用家传礼具", Counsel.Thrift);
                    case "萨满": return new Precedent(text, "共听鼓声，安定人心", Counsel.Peace);
                    default: return default(Precedent);
                }
            }

            internal static Precedent For(long faith, int year, string[] doctrines)
            {
                if (faith <= 0 || year < 0 || doctrines == null) return default(Precedent);
                for (int i = 0; i < 7; i++)
                {
                    int slot = (int)((faith % 7 + year + i) % 7);
                    if (slot >= doctrines.Length) continue;
                    Precedent precedent = Read(doctrines[slot]);
                    if (precedent.Effect != Counsel.None) return precedent;
                }
                return default(Precedent);
            }
        }

        internal static string CouncilEffect(string item)
        {
            Hearing issue = Hearing.Find(item);
            if (issue != null)
                return "议案「" + issue.Title + "」  甲 " + issue.First.Label + "  乙 " + issue.Second.Label;
            Precedent advice = Precedent.Read(item);
            return advice.Effect == Counsel.None ? string.Empty : "议事援引时，" + advice.EffectText;
        }

        internal struct Verdict
        {
            internal readonly string Label;
            internal readonly int Incense, Balance, Unrest, After, Experience, Shortfall;
            internal readonly bool Available;

            internal Verdict(Hearing issue, Precedent advice, bool second, int incense, int unrest, bool learns)
            {
                Incense = incense;
                Unrest = unrest;
                Remedy remedy = second ? issue.Second : issue.First;
                Label = remedy.Label;
                int amount = incense + remedy.Incense + (!second && advice.Effect == Counsel.Thrift ? 1 : 0);
                Shortfall = Math.Max(0, -amount);
                Balance = Math.Max(0, Math.Min(Capacity, amount));
                bool calmer = advice.Effect == (second ? Counsel.Restraint : Counsel.Peace);
                After = Math.Max(0, Math.Min(100, unrest + remedy.Unrest - (calmer ? 1 : 0)));
                int bonus = second && advice.Effect == Counsel.Practice ? 1 : 0;
                Experience = learns ? remedy.Experience + bonus : 0;
                Available = Shortfall == 0 && (Balance > incense || After < unrest || Experience > 0);
            }
        }

        // A faith shares offerings and an assembly across all its cities and realms.
        internal sealed class Treasury
        {
            internal int Incense = 16, LastYear = -1, LastRite = -1, LastCouncil = -1;
            internal long HolyCity, Celebrant;
            internal Shrine State;

            internal bool Advance(int year, Customs customs, long seat, Shrine shrine, long celebrant)
            {
                if (year <= LastYear) return false;
                LastYear = year;
                State = shrine;
                HolyCity = seat;
                Celebrant = celebrant;
                // Only the current congregation is known. Never replay years of grants
                // to someone who may have arrived just before this census.
                Incense = Math.Min(Capacity, Incense + customs.Income);
                return true;
            }

            internal bool Decide(int year, Verdict verdict)
            {
                if (year < LastYear || year <= LastCouncil || !verdict.Available || Incense != verdict.Incense)
                    return false;
                LastCouncil = year;
                Incense = verdict.Balance;
                return true;
            }

            internal bool CanSpend(int year, int cost)
            {
                return year >= LastYear && year > LastRite && cost > 0 && Incense >= cost;
            }

            internal bool Spend(int year, int cost)
            {
                if (!CanSpend(year, cost)) return false;
                Incense -= cost;
                LastRite = year;
                return true;
            }
        }

        internal sealed class Ledger
        {
            internal readonly Dictionary<long, Treasury> Accounts = new Dictionary<long, Treasury>();
            internal readonly Dictionary<long, int> Patrons = new Dictionary<long, int>();

            internal Treasury Get(long id)
            {
                Treasury fund;
                if (!Accounts.TryGetValue(id, out fund)) Accounts[id] = fund = new Treasury();
                return fund;
            }

            internal bool CanDonateThisYear(long realm, int year)
            {
                int last;
                return realm > 0 && year >= 0 &&
                    (!Patrons.TryGetValue(realm, out last) || last < year);
            }

            internal bool CanGive(long realm, int year, Treasury fund, int unrest)
            {
                return CanDonateThisYear(realm, year) && year >= fund.LastYear &&
                    (fund.Incense < Capacity || unrest > 0);
            }

            internal bool Give(long realm, int year, Treasury fund, int unrest)
            {
                if (!CanGive(realm, year, fund, unrest)) return false;
                Patrons[realm] = year;
                fund.Incense = Math.Min(Capacity, fund.Incense + CourtGift);
                return true;
            }

            internal string Save()
            {
                var buffer = new StringBuilder();
                foreach (var pair in Accounts)
                {
                    Treasury f = pair.Value;
                    buffer.AppendFormat(CultureInfo.InvariantCulture, "F|{0}|{1}|{2}|{3}|{4}|{5}|{6}\n",
                        pair.Key, f.Incense, f.LastYear, f.LastRite, f.HolyCity, (int)f.State, f.Celebrant);
                    // A separate optional row preserves the original eight-column treasury.
                    if (f.LastCouncil >= 0)
                        buffer.AppendFormat(CultureInfo.InvariantCulture, "J|{0}|{1}\n", pair.Key, f.LastCouncil);
                }
                foreach (var pair in Patrons)
                    buffer.AppendFormat(CultureInfo.InvariantCulture, "G|{0}|{1}\n", pair.Key, pair.Value);
                return buffer.ToString();
            }

            internal static Ledger Read(string raw, int year)
            {
                var result = new Ledger();
                if (string.IsNullOrEmpty(raw)) return result;
                foreach (string line in raw.Split('\n'))
                {
                    string[] p = line.Split('|');
                    long id;
                    int when, status;
                    if (p.Length < 3 || !long.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out id)
                        || id <= 0) continue;
                    if (p[0] == "G" && p.Length == 3 && Number(p[2], 0, year, out when) && when == year)
                        result.Patrons[id] = when;
                    Treasury heard;
                    if (p[0] == "J" && p.Length == 3 && Number(p[2], 0, year, out when) &&
                        result.Accounts.TryGetValue(id, out heard))
                        heard.LastCouncil = Math.Max(when, heard.LastCouncil);
                    if (p[0] != "F" || p.Length != 8) continue;
                    var f = new Treasury();
                    if (!Number(p[2], 0, Capacity, out f.Incense) || !Number(p[3], -1, year, out f.LastYear)
                        || !Number(p[4], -1, year, out f.LastRite)
                        || !long.TryParse(p[5], NumberStyles.None, CultureInfo.InvariantCulture, out f.HolyCity)
                        || !Number(p[6], 0, (int)Shrine.Home, out status)
                        || !long.TryParse(p[7], NumberStyles.None, CultureInfo.InvariantCulture, out f.Celebrant)
                        || (f.HolyCity == 0) != (status == (int)Shrine.Missing)) continue;
                    f.State = (Shrine)status;
                    result.Accounts[id] = f;
                }
                return result;
            }

            private static bool Number(string value, int low, int high, out int number)
            {
                return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number)
                    && number >= low && number <= high;
            }
        }
    }
}

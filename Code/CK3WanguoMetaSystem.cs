using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    public sealed class WanguoMetaEvent
    {
        public int Year;
        public string Kind = string.Empty;
        public string SummaryZh = string.Empty;
        public long RelatedId = -1L;
    }

    public sealed class WanguoReligionRecord
    {
        public long ReligionId;
        public string Name = string.Empty;
        public int NamingStyle;
        public string RelTypeKey = "ances";
        public string RelTypeZh = string.Empty;
        public string RelTypeDescZh = string.Empty;
        public int FoundedYear;
        public long FounderActorId = -1L;
        public string FounderName = string.Empty;
        public long HolyCityId = -1L;
        public string HolyCityName = string.Empty;
        public long HeadActorId = -1L;
        public string HeadName = string.Empty;
        public string HeadTitleZh = string.Empty;
        public long SeeRealmId = -1L;
        public string SeeRealmName = string.Empty;
        public string[] Doctrines = new string[7];
        public string[] Rules = new string[7];
        public int ToleranceScore = 50;
        public int ZealScore = 50;
        public List<WanguoMetaEvent> Events = new List<WanguoMetaEvent>(8);
    }

    public sealed class WanguoLanguageRecord
    {
        public long LanguageId;
        public string Name = string.Empty;
        public int NamingStyle;
        public string FamilyZh = string.Empty;
        public string ScriptName = string.Empty;
        // A second change can restore the original name and ReformCount.
        // Earlier print orders still expire. No need to persist UI revisions.
        internal int ScriptVersion;
        public string ScriptTypeKey = "ideograph";
        public string ScriptTypeZh = string.Empty;
        public string ScriptEffectZh = string.Empty;
        public string ParentScript = string.Empty;
        public string ScriptColorHex = "D4AF37";
        public int FoundedYear;
        public long FounderActorId = -1L;
        public string FounderName = string.Empty;
        public int LiteracyPct = 35;
        public int LinguaFrancaRank = 1;
        public int ReformCount;
        public List<WanguoMetaEvent> Events = new List<WanguoMetaEvent>(8);
    }

    public sealed class WanguoCultureRecord
    {
        public long CultureId;
        public string Name = string.Empty;
        public int NamingStyle;
        public string CivSphereZh = string.Empty;
        public string CultureCircleZh = string.Empty;
        public string EthnicityName = string.Empty;
        public string EthosZh = string.Empty;
        public string GovTendencyZh = string.Empty;
        public string NamingSampleZh = string.Empty;
        public string PrimaryScriptZh = string.Empty;
        public int FoundedYear;
        public long FounderActorId = -1L;
        public string FounderName = string.Empty;
        public int AssimilationPct = 70;
        // Derived at each census. No pooled game objects are held across loads.
        internal int Residents, LocalMembers;
        internal long PrimaryLanguageId;
        public int LiteracyPct = 40;
        public int EthosIdx;
        public string[] Traditions = new string[3];
        public int HybridCount;
        public List<WanguoMetaEvent> Events = new List<WanguoMetaEvent>(8);
    }

    public sealed class KinLanguageInfo
    {
        public long LanguageId;
        public string Name = string.Empty;
        public string ScriptName = string.Empty;
        public int ComprehensionPct;
        public string RelationZh = string.Empty;
    }

    public sealed class ScriptLegendEntry
    {
        public string ScriptName = string.Empty;
        public string ScriptTypeZh = string.Empty;
        public Color32 Color;
        public int Pop;
        public float WorldShare;
    }

    /// <summary>
    /// Wanguo-Aligned Meta Systems for WorldBox Religions, Languages/Scripts &amp; Cultures.
    /// - Replaces vanilla gibberish Religion &amp; Language names via cultural 1:1 pools.
    /// - Provides full 7-slot Doctrine &amp; 7-slot Rule reform engines, 8 native script families + script reform,
    ///   cross-language mutual intelligibility (同文圈 100% / 母子文字 70% / 同语系 40%),
    ///   and rich cultural ethos/literacy/assimilation records persisted in map_stats["ck3_wanguo_meta_v1"].
    /// </summary>
    public static class CK3WanguoMetaSystem
    {
        private const string KeyMetaMapStats = "ck3_wanguo_meta_v1";
        private const string KeyKingdomEthnicPolicy = "ck3_eth_policy";
        private const string KeyCityAssimilationPct = "ck3_eth_assim";
        private const int MaxSavedEventsPerEntry = 16;

        public const int EthnicPolicyIntegrate = 0;   // 怀柔融汇（稳步同化）
        public const int EthnicPolicyAutonomy = 1;    // 羁縻自治（宽容减乱）
        public const int EthnicPolicyForceAssim = 2;  // 迁民同化（极速同化）

        private static readonly MethodInfo CitySetCultureMethod = AccessTools.Method(typeof(City), "setCulture", new Type[] { typeof(Culture) });
        private static readonly MethodInfo CitySetLanguageMethod = AccessTools.Method(typeof(City), "setLanguage", new Type[] { typeof(Language) });

        public static readonly string[] CultureEthosNamesZh =
        {
            "礼乐文治", "尚武兵家", "商贸通海", "官僚集权", "游牧骑射", "灵修教化"
        };

        public static readonly string[] CultureEthosEffectsZh =
        {
            "直辖 +1 · 同圈异文化好感 +10 · 天命低于 82 时每年 +1",
            "征兵上限 +18%",
            "贡税 +15% · 识字率 +8 点 · 擅长商路传习",
            "直辖 +1 · 城邑动荡每年 −3",
            "征兵上限 +22% · 军队可多配战马",
            "识字率 +10 点 · 城邑动荡每年 −4"
        };

        public static readonly string[] CultureTraditionOptions =
        {
            "科举取士", "府兵寓农", "丝路行商", "书院兴学", "海防船政",
            "羁縻怀柔", "世家门阀", "铁甲重骑", "水利农耕", "万国译馆"
        };

        private static readonly Dictionary<string, string> CultureTraditionEffects = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "科举取士", "直辖 +1 · 识字率 +8 点" },
            { "府兵寓农", "兵额 +15% · 动荡每年 −2" },
            { "丝路行商", "贡税 +12% · 外交好感 +4 · 擅长商路传习" },
            { "书院兴学", "识字率 +12 点 · 年同化进度 +3 点" },
            { "海防船政", "贡税 +10% · 兵额 +8%" },
            { "羁縻怀柔", "异族动荡最多 −4 · 缓和异圈隔阂" },
            { "世家门阀", "宗主与藩国间好感 +8" },
            { "铁甲重骑", "兵额 +20% · 贡税 −5% · 军队增配战马" },
            { "水利农耕", "贡税 +10% · 动荡每年 −2" },
            { "万国译馆", "跨语系通使好感 +6 · 识字率 +8 点" }
        };

        public static int StateVersion { get; private set; }

        public static readonly string[] DoctrineSlotLabelsZh =
        {
            "神意", "来世", "经典", "祭祀", "对待异教", "政教", "教会组织"
        };

        public static readonly string[] RuleSlotLabelsZh =
        {
            "婚姻", "离婚", "教士", "女性", "近亲", "饮食", "传播"
        };

        private static readonly Dictionary<long, WanguoReligionRecord> Religions = new Dictionary<long, WanguoReligionRecord>(32);
        private static readonly Dictionary<long, WanguoLanguageRecord> Languages = new Dictionary<long, WanguoLanguageRecord>(32);
        private static readonly Dictionary<long, WanguoCultureRecord> Cultures = new Dictionary<long, WanguoCultureRecord>(32);
        private static readonly HashSet<string> UsedReligionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> UsedLanguageNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static MapStats _loadedMap;
        private static bool _worldSynced;

        // =====================================================================
        // Religion Tables (5 Types, 7 Doctrine Slots, 7 Rule Slots)
        // =====================================================================

        private static readonly string[][] DoctrineOptions =
        {
            // 0 神意
            new[] { "天命", "预定", "宇宙循环", "神谕", "自然之道" },
            // 1 来世
            new[] { "末日审判", "轮回", "祖灵", "冥界", "寂灭" },
            // 2 经典
            new[] { "口传", "唯读圣语", "译经", "封经" },
            // 3 祭祀
            new[] { "祈祷", "牲祭", "斋戒", "冥想", "礼乐教化", "朝圣", "圣像艺术", "行善济世" },
            // 4 对待异教
            new[] { "圣战", "传教热忱", "护教", "宽容共存", "和平主义", "异端审判", "异教税" },
            // 5 政教
            new[] { "神授君权", "教权至上", "政教合一", "政教分离" },
            // 6 教会组织
            new[] { "教阶制", "会众自治", "神职世袭", "什一税", "武僧修会", "萨满" }
        };

        private static readonly string[][] RuleOptions =
        {
            // 0 婚姻
            new[] { "一夫一妻", "纳妾制", "一夫多妻", "贵族联姻优先" },
            // 1 离婚
            new[] { "严禁离婚", "教廷准许", "七出休妻", "合意和离" },
            // 2 教士
            new[] { "神职独身", "允许娶妻", "世袭祭司", "科举任官" },
            // 3 女性
            new[] { "男主外女主内", "男女平等", "女祭司尊崇", "严格闺训" },
            // 4 近亲
            new[] { "禁绝近亲", "表亲可婚", "宗室通婚", "同姓不婚" },
            // 5 饮食
            new[] { "无特别戒律", "严禁酒肉", "素食净口", "斋月禁食" },
            // 6 传播
            new[] { "积极宣教", "随商路远播", "唯限本族", "典籍教化" }
        };

        private static readonly Dictionary<string, string> DoctrineEffects = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // 0 神意
            { "天命", "以德配天，议事时援引君主的责任" },
            { "预定", "命数有定，议事时援引各人的本分" },
            { "宇宙循环", "岁时更替，议事时参照往复之理" },
            { "神谕", "议事时以神谕释疑" },
            { "自然之道", "顺应山川四时，为议事提供依据" },
            // 1 来世
            { "末日审判", "议事时以身后审判劝善" },
            { "轮回", "议事时以因果相报为据" },
            { "祖灵", "议事时援引祖先遗训" },
            { "冥界", "议事时顾及身后仪礼" },
            { "寂灭", "议事时以淡泊息争" },
            // 2 经典
            { "口传", "师徒口授的古训可作议事依据" },
            { "唯读圣语", "议事引经须循圣语旧本" },
            { "译经", "领祷经验 4 · 朝圣经验 9" },
            { "封经", "议事遵从定本，不改经义" },
            // 3 祭祀
            { "祈祷", "议事可请教众共祷" },
            { "牲祭", "兵额 +10%，与圣战共计一次" },
            { "斋戒", "议事以克己清修为据" },
            { "冥想", "领祷经验 4 · 朝圣经验 9" },
            { "礼乐教化", "领祷经验 4 · 朝圣经验 9" },
            { "朝圣", "朝圣耗香火 12，通常为 16" },
            { "圣像艺术", "议事援引圣像所述的典故" },
            { "行善济世", "施济耗香火 9，动荡 −9 · 岁礼安民 2" },
            // 4 对待异教
            { "圣战", "宽容 −30 · 热忱 +36 · 兵额 +10%" },
            { "传教热忱", "宽容 −12 · 热忱 +24 · 布道多一席" },
            { "护教", "宽容 −10 · 热忱 +16" },
            { "宽容共存", "宽容 +32 · 热忱 −16" },
            { "和平主义", "宽容 +28 · 热忱 −22 · 兵额 −12%" },
            { "异端审判", "宽容 −34 · 热忱 +32" },
            { "异教税", "宽容 +14 · 热忱 −4 · 贡税 +8%" },
            // 5 政教
            { "神授君权", "议事以君权受命为据" },
            { "教权至上", "宽容 −8 · 热忱 +12" },
            { "政教合一", "宽容 −8 · 热忱 +12" },
            { "政教分离", "宽容 +12 · 热忱 −8" },
            // 6 教会组织
            { "教阶制", "议事参照教阶上下之序" },
            { "会众自治", "议事听取地方会众的主张" },
            { "神职世袭", "议事援引祭司家族的旧例" },
            { "什一税", "岁献 +1 · 与异教税共计贡税 +8%" },
            { "武僧修会", "兵额 +15%" },
            { "萨满", "议事可请部族巫祝作证" }
        };

        private static readonly Dictionary<string, string> RuleEffects = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "一夫一妻", "议婚时以一对配偶共同立誓为准" },
            { "纳妾制", "婚俗案区分正室与侧室礼序" },
            { "一夫多妻", "婚俗案须顾及各房的权利" },
            { "贵族联姻优先", "议婚时优先审议世家盟约" },
            { "严禁离婚", "婚约争议以守誓为先" },
            { "教廷准许", "解约须由教会裁可" },
            { "七出休妻", "议离时按宗族礼法审理" },
            { "合意和离", "议离时听取双方意愿" },
            { "神职独身", "教职案以独身誓言为准" },
            { "允许娶妻", "议事承认教士成家" },
            { "世袭祭司", "教职案援引家传祭职" },
            { "科举任官", "议事以经学考选教士" },
            { "男主外女主内", "议礼时沿用旧有家内外分工" },
            { "男女平等", "议礼时主张男女权责相同" },
            { "女祭司尊崇", "议礼时尊女祭司掌礼" },
            { "严格闺训", "议礼时遵从内外礼防" },
            { "禁绝近亲", "议婚时核查亲属关系" },
            { "表亲可婚", "议婚时容许表亲结亲" },
            { "宗室通婚", "议婚时容许宗室间结亲" },
            { "同姓不婚", "议婚时核对姓氏谱牒" },
            { "无特别戒律", "施食可循各地饮膳习惯" },
            { "严禁酒肉", "教会供餐须避酒肉" },
            { "素食净口", "教会供餐以素食为准" },
            { "斋月禁食", "议膳时遵从斋月禁食习俗" },
            { "积极宣教", "热忱 +12 · 布道多一席" },
            { "随商路远播", "宽容 +8" },
            { "唯限本族", "只向与主礼者同文化的人布道" },
            { "典籍教化", "宽容 +6 · 领祷经验 4 · 朝圣经验 9" }
        };

        // 8 Cultural Religion Name Pools
        private static readonly string[][] ReligionNamePools =
        {
            new[] { "昊天礼教", "太一玄道", "儒宗道统", "中州天道", "紫微星教", "九鼎礼宗", "清静玄门", "仁义正宗" },
            new[] { "圣光正教", "十字公教", "至高圣约", "天启圣宗", "骑士圣道", "曙光正统", "金冕圣教", "圣杯宗" },
            new[] { "东正圣宗", "普世正教", "君堡圣光", "圣索菲亚宗", "希腊正统", "双鹰圣道", "罗斯正教", "圣像正宗" },
            new[] { "新月正信", "天房圣道", "先知正宗", "拜火圣光", "明火真教", "绿洲圣训", "星月正统", "圣泉清真" },
            new[] { "神道八百万", "天照神宗", "扶桑古道", "镇护佛宗", "苇原礼教", "出云神道", "修验山宗", "净土禅宗" },
            new[] { "长生天教", "苍狼萨满", "金帐天道", "大漠火宗", "白鹿圣灵", "穹庐巫道", "日月天宗", "草原真灵" },
            new[] { "梵天正法", "吠陀古教", "莲华佛宗", "毗湿奴正道", "湿婆圣宗", "妙法禅道", "恒河正统", "轮回圣教" },
            new[] { "上座佛宗", "白象正法", "吴哥神王教", "金塔佛道", "南海梵宗", "湄公圣道", "山海祖灵", "真腊古教" }
        };

        // 8 Cultural Language Name Pools & Families
        private static readonly string[][] LanguageNamePools =
        {
            new[] { "华夏雅言", "中州官话", "关陇古音", "吴越清音", "齐鲁雅语", "荆楚方言", "巴蜀古语", "燕赵北音" },
            new[] { "拉丁古语", "法兰克语", "莱茵日耳曼语", "不列颠语", "伊比利亚语", "伦巴第语", "诺曼古语", "高卢雅言" },
            new[] { "希腊古语", "东罗马官话", "古罗斯语", "瓦良格语", "斯拉夫雅言", "色雷斯语", "安纳托利亚语", "拜占庭语" },
            new[] { "阿拉伯古语", "波斯雅言", "叙利亚语", "呼罗珊语", "埃及古语", "河中商语", "安达卢斯语", "马格里布语" },
            new[] { "大和雅言", "平安公卿语", "关东武士语", "畿内古语", "出云古音", "筑紫海语", "陆奥边语", "东海和语" },
            new[] { "突厥古语", "蒙古草原语", "契丹语", "女真语", "鲜卑古语", "回鹘绿洲语", "钦察语", "党项西夏语" },
            new[] { "梵文雅语", "巴利古语", "泰米尔语", "摩揭陀语", "旁遮普语", "孟加拉语", "德干古语", "古吉拉特语" },
            new[] { "高棉古语", "大越雅言", "暹罗古语", "蒲甘缅语", "占婆海语", "爪哇宫廷语", "马来商语", "南诏古语" }
        };

        private static readonly string[] LanguageFamiliesZh =
        {
            "汉藏语系", "印欧·罗曼日耳曼语系", "希腊·斯拉夫语系", "闪含·波斯语系",
            "日本语系", "阿尔泰游牧语系", "印欧·达罗毗荼语系", "南亚·壮侗语系"
        };

        private sealed class NativeScriptSpec
        {
            public string Name;
            public string TypeKey;
            public string TypeZh;
            public string EffectZh;
            public string ColorHex;
            public int BaseLiteracy;
        }

        private static readonly NativeScriptSpec[] NativeScripts =
        {
            new NativeScriptSpec { Name = "汉字", TypeKey = "ideograph", TypeZh = "表意文字", EffectZh = "跨方言书面全通，典籍历千年不改，识字门槛较高", ColorHex = "C43630", BaseLiteracy = 36 },
            new NativeScriptSpec { Name = "拉丁字母", TypeKey = "alphabet", TypeZh = "字母文字", EffectZh = "拼写简明易学，识字率普及快，利于律法通商", ColorHex = "3466BC", BaseLiteracy = 46 },
            new NativeScriptSpec { Name = "希腊西里尔", TypeKey = "alphabet", TypeZh = "字母文字", EffectZh = "宫廷与东正典籍通用，易于教化北方诸邦", ColorHex = "8A42A8", BaseLiteracy = 44 },
            new NativeScriptSpec { Name = "经文字", TypeKey = "abjad", TypeZh = "辅音文字", EffectZh = "经院与绿洲商路通用，书法典雅、跨邦传信迅捷", ColorHex = "2E9A60", BaseLiteracy = 40 },
            new NativeScriptSpec { Name = "和汉假名", TypeKey = "syllabary", TypeZh = "音节文字", EffectZh = "假名表音兼承汉籍，公卿与武士阶层皆易习得", ColorHex = "D86886", BaseLiteracy = 45 },
            new NativeScriptSpec { Name = "回鹘蒙文", TypeKey = "alphabet", TypeZh = "字母文字", EffectZh = "纵书疾录，契合汗庭军令与大漠驿站公文", ColorHex = "D49E34", BaseLiteracy = 32 },
            new NativeScriptSpec { Name = "梵文天城", TypeKey = "abugida", TypeZh = "音节文字", EffectZh = "音韵严整精密，适宜经典律藏与天文历算传承", ColorHex = "E07A2A", BaseLiteracy = 38 },
            new NativeScriptSpec { Name = "高棉古文", TypeKey = "abugida", TypeZh = "音节文字", EffectZh = "碑铭瑰丽典雅，兼通中南半岛商埠与佛寺经卷", ColorHex = "2CA8A4", BaseLiteracy = 37 }
        };

        private static readonly string[] ReformedScriptNames =
        {
            "简体汉字", "新体拉丁字母", "标准西里尔文", "通俗经文字",
            "新体假名", "托忒新蒙文", "通行天城文", "国语新文"
        };

        private static readonly string[] CultureEthosPool =
        {
            "礼乐文治 · 敬天法祖",
            "骑士契约 · 城邦自治",
            "紫袍正统 · 军区戍边",
            "商路经院 · 智略尚义",
            "武家忠义 · 雅乐物哀",
            "骑射尚武 · 逐水长生",
            "法轮禅韵 · 商海象阵",
            "水乡稻作 · 山海通商"
        };

        private static readonly string[] CultureGovTendencyPool =
        {
            "天朝科举 / 郡县集权",
            "封建采邑 / 商业共和",
            "行政官僚 / 军区总督",
            "氏族宗法 / 教团苏丹",
            "幕府封建 / 公卿礼制",
            "游牧汗国 / 库里台",
            "封建王公 / 曼荼罗体系",
            "海商王权 / 曼荼罗藩镇"
        };

        private static readonly string[] CultureNamingSamplePool =
        {
            "李世民 · 司马氏 · 长安",
            "腓特烈·霍亨索伦 · 科隆",
            "阿莱克修斯·科穆宁 · 君士坦丁",
            "萨拉丁·阿尤布 · 巴格达",
            "织田信长 · 源氏 · 镰仓",
            "拔都·孛儿只斤 · 哈拉和林",
            "阿育·孔雀 · 华氏城",
            "阇耶跋摩·吴哥 · 升龙"
        };

        // =====================================================================
        // Lifecycle & Persistence
        // =====================================================================

        public static void OnWorldCleared()
        {
            Religions.Clear();
            Languages.Clear();
            Cultures.Clear();
            UsedReligionNames.Clear();
            UsedLanguageNames.Clear();
            _loadedMap = null;
            _worldSynced = false;
            StateVersion++;
        }

        public static void EnsureLoaded()
        {
            MapStats map = World.world == null ? null : World.world.map_stats;
            if (ReferenceEquals(_loadedMap, map)) return;
            OnWorldCleared();
            _loadedMap = map;
            if (map == null || map.custom_data == null) return;

            string raw;
            map.custom_data.get(KeyMetaMapStats, out raw, string.Empty);
            if (string.IsNullOrEmpty(raw)) return;

            try
            {
                foreach (string[] p in CK3MetaArchive.Rows(raw))
                {
                    string tag = p[0];
                    if (tag == "REL" && p.Length >= 20)
                    {
                        long rid = ParseLong(p[1], -1L);
                        if (rid <= 0L) continue;
                        WanguoReligionRecord r = new WanguoReligionRecord
                        {
                            ReligionId = rid,
                            Name = p[2],
                            NamingStyle = ParseInt(p[3], 0),
                            RelTypeKey = string.IsNullOrEmpty(p[4]) ? "ances" : p[4],
                            RelTypeZh = p[5],
                            RelTypeDescZh = p[6],
                            FoundedYear = ParseInt(p[7], 1),
                            FounderActorId = ParseLong(p[8], -1L),
                            FounderName = p[9],
                            HolyCityId = ParseLong(p[10], -1L),
                            HolyCityName = p[11],
                            HeadActorId = ParseLong(p[12], -1L),
                            HeadName = p[13],
                            HeadTitleZh = p[14],
                            SeeRealmId = ParseLong(p[15], -1L),
                            SeeRealmName = p[16],
                            Doctrines = SplitFixedArray(p[17], 7, DoctrineOptions),
                            Rules = SplitFixedArray(p[18], 7, RuleOptions),
                            ToleranceScore = ParseInt(p[19], 50),
                            ZealScore = p.Length >= 21 ? ParseInt(p[20], 50) : 50
                        };
                        RecalcReligionScores(r);
                        Religions[rid] = r;
                        if (!string.IsNullOrEmpty(r.Name)) UsedReligionNames.Add(r.Name);
                    }
                    else if (tag == "RE" && p.Length >= 6)
                    {
                        long rid = ParseLong(p[1], -1L);
                        WanguoReligionRecord r;
                        if (Religions.TryGetValue(rid, out r) && r != null)
                        {
                            AddMetaEvent(r.Events, ParseInt(p[2], 1), p[3], p[4], ParseLong(p[5], -1L));
                        }
                    }
                    else if (tag == "LNG" && p.Length >= 17)
                    {
                        long lid = ParseLong(p[1], -1L);
                        if (lid <= 0L) continue;
                        WanguoLanguageRecord l = new WanguoLanguageRecord
                        {
                            LanguageId = lid,
                            Name = p[2],
                            NamingStyle = ParseInt(p[3], 0),
                            FamilyZh = p[4],
                            ScriptName = p[5],
                            ScriptTypeKey = string.IsNullOrEmpty(p[6]) ? "ideograph" : p[6],
                            ScriptTypeZh = p[7],
                            ScriptEffectZh = p[8],
                            ParentScript = p[9],
                            ScriptColorHex = string.IsNullOrEmpty(p[10]) ? "D4AF37" : p[10],
                            FoundedYear = ParseInt(p[11], 1),
                            FounderActorId = ParseLong(p[12], -1L),
                            FounderName = p[13],
                            LiteracyPct = ParseInt(p[14], 35),
                            LinguaFrancaRank = ParseInt(p[15], 1),
                            ReformCount = ParseInt(p[16], 0)
                        };
                        Languages[lid] = l;
                        if (!string.IsNullOrEmpty(l.Name)) UsedLanguageNames.Add(l.Name);
                    }
                    else if (tag == "LE" && p.Length >= 6)
                    {
                        long lid = ParseLong(p[1], -1L);
                        WanguoLanguageRecord l;
                        if (Languages.TryGetValue(lid, out l) && l != null)
                        {
                            AddMetaEvent(l.Events, ParseInt(p[2], 1), p[3], p[4], ParseLong(p[5], -1L));
                        }
                    }
                    else if (tag == "CUL" && p.Length >= 16)
                    {
                        long cid = ParseLong(p[1], -1L);
                        if (cid <= 0L) continue;
                        int st = ParseInt(p[3], 0);
                        int ethIdx = p.Length >= 17 ? Mathf.Clamp(ParseInt(p[16], DefaultEthosIndexForStyle(st)), 0, CultureEthosNamesZh.Length - 1) : DefaultEthosIndexForStyle(st);
                        string[] trads = (p.Length >= 18 && !string.IsNullOrEmpty(p[17]))
                            ? ParseTraditionsArray(p[17], st)
                            : BuildDefaultTraditionsForStyle(st);
                        int hyb = p.Length >= 19 ? Math.Max(0, ParseInt(p[18], 0)) : 0;
                        WanguoCultureRecord c = new WanguoCultureRecord
                        {
                            CultureId = cid,
                            Name = p[2],
                            NamingStyle = st,
                            CivSphereZh = p[4],
                            CultureCircleZh = p[5],
                            EthnicityName = p[6],
                            EthosZh = p[7],
                            GovTendencyZh = p[8],
                            NamingSampleZh = p[9],
                            PrimaryScriptZh = p[10],
                            FoundedYear = ParseInt(p[11], 1),
                            FounderActorId = ParseLong(p[12], -1L),
                            FounderName = p[13],
                            AssimilationPct = ParseInt(p[14], 70),
                            LiteracyPct = ParseInt(p[15], 40),
                            EthosIdx = ethIdx,
                            Traditions = trads,
                            HybridCount = hyb
                        };
                        Cultures[cid] = c;
                    }
                    else if (tag == "CE" && p.Length >= 6)
                    {
                        long cid = ParseLong(p[1], -1L);
                        WanguoCultureRecord c;
                        if (Cultures.TryGetValue(cid, out c) && c != null)
                        {
                            AddMetaEvent(c.Events, ParseInt(p[2], 1), p[3], p[4], ParseLong(p[5], -1L));
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Failed loading ck3_wanguo_meta_v1: " + ex.Message);
            }
            StateVersion++;
        }

        public static void OnWorldReadySync()
        {
            if (!TabletopConfig.Enabled || World.world == null) return;
            EnsureLoaded();
            if (_loadedMap == null || _worldSynced) return;
            _worldSynced = true;

            try
            {
                // 1. Sync & migrate Religions (smoothly fix ASCII gibberish AND mismatched Huaxia names)
                if (World.world.religions != null && World.world.religions.list != null)
                {
                    List<Religion> list = World.world.religions.list;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Religion r = list[i];
                        if (r == null || !r.isAlive() || r.data == null) continue;
                        int style = ResolveStyleForReligion(r);
                        bool mismatched = !r.data.custom_name && (IsAsciiOnly(r.name) || IsMismatchedHuaxiaReligionName(r.name, style));
                        if (mismatched)
                        {
                            string nm = GenerateCulturalReligionName(style, r.id);
                            if (!string.IsNullOrEmpty(nm)) r.setName(nm, pTrack: false);
                        }
                        WanguoReligionRecord rec = GetOrCreateReligion(r);
                        if (rec != null && rec.NamingStyle != style && !r.data.custom_name)
                        {
                            string tk, tz, td, ht;
                            ResolveReligionTypeForStyle(style, r.id, out tk, out tz, out td, out ht);
                            rec.NamingStyle = style;
                            rec.Name = r.name ?? rec.Name;
                            rec.RelTypeKey = tk;
                            rec.RelTypeZh = tz;
                            rec.RelTypeDescZh = td;
                            rec.HeadTitleZh = ht;
                        }
                    }
                }

                // 2. Sync & migrate Languages (smoothly fix ASCII gibberish AND mismatched Huaxia names/scripts)
                if (World.world.languages != null && World.world.languages.list != null)
                {
                    List<Language> list = World.world.languages.list;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Language l = list[i];
                        if (l == null || !l.isAlive() || l.data == null) continue;
                        Culture sampleCult;
                        int style = ResolveStyleForLanguage(l, out sampleCult);
                        bool mismatched = !l.data.custom_name && (IsAsciiOnly(l.name) || IsMismatchedHuaxiaLanguageName(l.name, style));
                        if (mismatched)
                        {
                            string nm = GenerateCulturalLanguageName(style, sampleCult, l.id);
                            if (!string.IsNullOrEmpty(nm)) l.setName(nm, pTrack: false);
                        }
                        WanguoLanguageRecord rec = GetOrCreateLanguage(l);
                        if (rec != null && rec.NamingStyle != style && rec.ReformCount == 0 && !l.data.custom_name)
                        {
                            int s = Mathf.Clamp(style, 0, CK3DynastySystem.StyleCount - 1);
                            NativeScriptSpec spec = NativeScripts[s];
                            rec.NamingStyle = s;
                            rec.Name = l.name ?? rec.Name;
                            rec.FamilyZh = LanguageFamiliesZh[s];
                            rec.ScriptName = spec.Name;
                            rec.ScriptVersion++;
                            rec.ScriptTypeKey = spec.TypeKey;
                            rec.ScriptTypeZh = spec.TypeZh;
                            rec.ScriptEffectZh = spec.EffectZh;
                            rec.ScriptColorHex = spec.ColorHex;
                            rec.LiteracyPct = ComputeLanguageLiteracy(l, rec);
                        }
                    }
                }

                // 3. Sync Cultures
                if (World.world.cultures != null && World.world.cultures.list != null)
                {
                    List<Culture> list = World.world.cultures.list;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Culture c = list[i];
                        if (c == null || !c.isAlive() || c.data == null) continue;
                        GetOrCreateCulture(c);
                    }
                }

                RefreshLinguaFrancaRanks();
                StateVersion++;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] CK3WanguoMetaSystem.OnWorldReadySync warning: " + ex.Message);
            }
        }

        public static void YearlyTick()
        {
            if (!TabletopConfig.Enabled || World.world == null) return;
            EnsureLoaded();
            if (_loadedMap == null) return;
            if (!_worldSynced) OnWorldReadySync();

            try
            {
                int curYear = Date.getCurrentYear();

                // 1. Refresh Religions (holy city owner, religious head succession)
                if (World.world.religions != null && World.world.religions.list != null)
                {
                    List<Religion> list = World.world.religions.list;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Religion r = list[i];
                        if (r == null || !r.isAlive()) continue;
                        WanguoReligionRecord rec = GetOrCreateReligion(r);
                        if (rec == null) continue;
                        rec.Name = r.name ?? rec.Name;
                        RefreshReligionHeadAndHolyCity(r, rec, curYear, logSuccession: true);
                    }
                }

                // 2. Refresh Languages (literacy & lingua franca rank)
                if (World.world.languages != null && World.world.languages.list != null)
                {
                    List<Language> list = World.world.languages.list;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Language l = list[i];
                        if (l == null || !l.isAlive()) continue;
                        WanguoLanguageRecord rec = GetOrCreateLanguage(l);
                        if (rec == null) continue;
                        rec.Name = l.name ?? rec.Name;
                        rec.LiteracyPct = ComputeLanguageLiteracy(l, rec);
                    }
                    RefreshLinguaFrancaRanks();
                }

                // 3. Refresh Cultures (assimilation, literacy, primary script)
                if (World.world.cultures != null && World.world.cultures.list != null)
                {
                    List<Culture> list = World.world.cultures.list;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Culture c = list[i];
                        if (c == null || !c.isAlive()) continue;
                        GetOrCreateCulture(c);
                    }
                }

                // 4. Real Ethnic Assimilation & Cultural/Script Mandate Stability Tick!
                TickCityEthnicAssimilation(curYear);

                StateVersion++;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] CK3WanguoMetaSystem.YearlyTick warning: " + ex.Message);
            }
        }

        public static void FlushToMapStats()
        {
            if (_loadedMap == null || World.world == null || !ReferenceEquals(_loadedMap, World.world.map_stats)) return;
            if (_loadedMap.custom_data == null) _loadedMap.custom_data = new SaveCustomData();
            SaveCustomData cd = _loadedMap.custom_data;
            bool settled = _worldSynced && CK3InstitutionSystem.Ready && !SmoothLoader.isLoading();

            if (Religions.Count == 0 && Languages.Count == 0 && Cultures.Count == 0)
            {
                cd.set(KeyMetaMapStats, string.Empty);
                return;
            }

            try
            {
                StringBuilder sb = new StringBuilder(4096);
                sb.Append(CK3MetaArchive.Header).Append('\n');

                // 1. Religions
                foreach (long id in CK3MetaArchive.SavedIds(Religions.Keys, candidate =>
                {
                    if (!settled || World.world.religions == null) return true;
                    Religion entry = World.world.religions.get(candidate);
                    return entry != null && entry.data != null && entry.id == candidate && entry.isAlive() && !entry.isRekt();
                }))
                {
                    WanguoReligionRecord r = Religions[id];
                    if (r == null || r.ReligionId <= 0L) continue;
                    sb.Append("REL|").Append(r.ReligionId)
                      .Append('|').Append(CK3MetaArchive.Escape(r.Name))
                      .Append('|').Append(r.NamingStyle)
                      .Append('|').Append(CK3MetaArchive.Escape(r.RelTypeKey))
                      .Append('|').Append(CK3MetaArchive.Escape(r.RelTypeZh))
                      .Append('|').Append(CK3MetaArchive.Escape(r.RelTypeDescZh))
                      .Append('|').Append(r.FoundedYear)
                      .Append('|').Append(r.FounderActorId)
                      .Append('|').Append(CK3MetaArchive.Escape(r.FounderName))
                      .Append('|').Append(r.HolyCityId)
                      .Append('|').Append(CK3MetaArchive.Escape(r.HolyCityName))
                      .Append('|').Append(r.HeadActorId)
                      .Append('|').Append(CK3MetaArchive.Escape(r.HeadName))
                      .Append('|').Append(CK3MetaArchive.Escape(r.HeadTitleZh))
                      .Append('|').Append(r.SeeRealmId)
                      .Append('|').Append(CK3MetaArchive.Escape(r.SeeRealmName))
                      .Append('|').Append(JoinSubArray(r.Doctrines))
                      .Append('|').Append(JoinSubArray(r.Rules))
                      .Append('|').Append(r.ToleranceScore)
                      .Append('|').Append(r.ZealScore)
                      .Append('\n');
                    AppendEventsLines(sb, "RE", r.ReligionId, r.Events);
                }

                // 2. Languages
                foreach (long id in CK3MetaArchive.SavedIds(Languages.Keys, candidate =>
                {
                    if (!settled || World.world.languages == null) return true;
                    Language entry = World.world.languages.get(candidate);
                    return entry != null && entry.data != null && entry.id == candidate && entry.isAlive() && !entry.isRekt();
                }))
                {
                    WanguoLanguageRecord l = Languages[id];
                    if (l == null || l.LanguageId <= 0L) continue;
                    sb.Append("LNG|").Append(l.LanguageId)
                      .Append('|').Append(CK3MetaArchive.Escape(l.Name))
                      .Append('|').Append(l.NamingStyle)
                      .Append('|').Append(CK3MetaArchive.Escape(l.FamilyZh))
                      .Append('|').Append(CK3MetaArchive.Escape(l.ScriptName))
                      .Append('|').Append(CK3MetaArchive.Escape(l.ScriptTypeKey))
                      .Append('|').Append(CK3MetaArchive.Escape(l.ScriptTypeZh))
                      .Append('|').Append(CK3MetaArchive.Escape(l.ScriptEffectZh))
                      .Append('|').Append(CK3MetaArchive.Escape(l.ParentScript))
                      .Append('|').Append(CK3MetaArchive.Escape(l.ScriptColorHex))
                      .Append('|').Append(l.FoundedYear)
                      .Append('|').Append(l.FounderActorId)
                      .Append('|').Append(CK3MetaArchive.Escape(l.FounderName))
                      .Append('|').Append(l.LiteracyPct)
                      .Append('|').Append(l.LinguaFrancaRank)
                      .Append('|').Append(l.ReformCount)
                      .Append('\n');
                    AppendEventsLines(sb, "LE", l.LanguageId, l.Events);
                }

                // 3. Cultures
                foreach (long id in CK3MetaArchive.SavedIds(Cultures.Keys, candidate =>
                {
                    if (!settled || World.world.cultures == null) return true;
                    Culture entry = World.world.cultures.get(candidate);
                    return entry != null && entry.data != null && entry.id == candidate && entry.isAlive() && !entry.isRekt();
                }))
                {
                    WanguoCultureRecord c = Cultures[id];
                    if (c == null || c.CultureId <= 0L) continue;
                    sb.Append("CUL|").Append(c.CultureId)
                      .Append('|').Append(CK3MetaArchive.Escape(c.Name))
                      .Append('|').Append(c.NamingStyle)
                      .Append('|').Append(CK3MetaArchive.Escape(c.CivSphereZh))
                      .Append('|').Append(CK3MetaArchive.Escape(c.CultureCircleZh))
                      .Append('|').Append(CK3MetaArchive.Escape(c.EthnicityName))
                      .Append('|').Append(CK3MetaArchive.Escape(c.EthosZh))
                      .Append('|').Append(CK3MetaArchive.Escape(c.GovTendencyZh))
                      .Append('|').Append(CK3MetaArchive.Escape(c.NamingSampleZh))
                      .Append('|').Append(CK3MetaArchive.Escape(c.PrimaryScriptZh))
                      .Append('|').Append(c.FoundedYear)
                      .Append('|').Append(c.FounderActorId)
                      .Append('|').Append(CK3MetaArchive.Escape(c.FounderName))
                      .Append('|').Append(c.AssimilationPct)
                      .Append('|').Append(c.LiteracyPct)
                      .Append('|').Append(c.EthosIdx)
                      .Append('|').Append(JoinSubArray(c.Traditions))
                      .Append('|').Append(c.HybridCount)
                      .Append('\n');
                    AppendEventsLines(sb, "CE", c.CultureId, c.Events);
                }

                cd.set(KeyMetaMapStats, sb.ToString());
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Failed flushing ck3_wanguo_meta_v1: " + ex.Message);
            }
        }

        // =====================================================================
        // Public Query & Interactive Reform APIs (Shared Contract)
        // =====================================================================

        public static WanguoReligionRecord GetOrCreateReligion(Religion r)
        {
            if (r == null || r.data == null) return null;
            EnsureLoaded();

            WanguoReligionRecord rec;
            if (Religions.TryGetValue(r.id, out rec) && rec != null)
            {
                rec.Name = r.name ?? rec.Name;
                if (rec.Doctrines == null || rec.Doctrines.Length != 7)
                    rec.Doctrines = BuildDefaultDoctrines(rec.NamingStyle, rec.RelTypeKey, r.id);
                if (rec.Rules == null || rec.Rules.Length != 7)
                    rec.Rules = BuildDefaultRules(rec.NamingStyle, rec.RelTypeKey, r.id);
                return rec;
            }

            int style = ResolveStyleForReligion(r);
            int curYear = Date.getCurrentYear();
            int foundedYear = r.data.created_time > 0.0
                ? Math.Max(1, curYear - Math.Max(0, Date.getYearsSince(r.data.created_time)))
                : Math.Max(1, curYear);

            string typeKey, typeZh, typeDesc, headTitle;
            ResolveReligionTypeForStyle(style, r.id, out typeKey, out typeZh, out typeDesc, out headTitle);

            rec = new WanguoReligionRecord
            {
                ReligionId = r.id,
                Name = r.name ?? GenerateCulturalReligionName(style, r.id),
                NamingStyle = style,
                RelTypeKey = typeKey,
                RelTypeZh = typeZh,
                RelTypeDescZh = typeDesc,
                FoundedYear = foundedYear,
                FounderActorId = r.data.creator_id,
                FounderName = r.data.creator_name ?? string.Empty,
                HolyCityId = r.data.creator_city_id,
                HolyCityName = r.data.creator_city_name ?? string.Empty,
                HeadTitleZh = headTitle,
                SeeRealmId = r.data.creator_kingdom_id,
                SeeRealmName = r.data.creator_kingdom_name ?? string.Empty,
                Doctrines = BuildDefaultDoctrines(style, typeKey, r.id),
                Rules = BuildDefaultRules(style, typeKey, r.id)
            };
            RecalcReligionScores(rec);
            RefreshReligionHeadAndHolyCity(r, rec, curYear, logSuccession: false);

            string founderTxt = !string.IsNullOrEmpty(rec.FounderName) ? rec.FounderName : "先贤";
            string cityTxt = !string.IsNullOrEmpty(rec.HolyCityName) ? ("于圣城「" + rec.HolyCityName + "」") : string.Empty;
            AddMetaEvent(rec.Events, foundedYear, "创教",
                string.Format("{0} {1}创立【{2}】（{3}），确立七条核心教义。", founderTxt, cityTxt, rec.Name, rec.RelTypeZh),
                rec.HolyCityId);

            Religions[r.id] = rec;
            if (!string.IsNullOrEmpty(rec.Name)) UsedReligionNames.Add(rec.Name);
            return rec;
        }

        public static bool TryGetExistingLanguageStyle(Language l, out int style)
        {
            style = -1;
            if (l == null) return false;
            EnsureLoaded();
            WanguoLanguageRecord rec;
            if (Languages.TryGetValue(l.id, out rec) && rec != null && rec.NamingStyle >= 0 && rec.NamingStyle < CK3DynastySystem.StyleCount)
            {
                style = rec.NamingStyle;
                return true;
            }
            return false;
        }

        public static WanguoLanguageRecord GetOrCreateLanguage(Language l)
        {
            if (l == null || l.data == null) return null;
            EnsureLoaded();

            WanguoLanguageRecord rec;
            if (Languages.TryGetValue(l.id, out rec) && rec != null)
            {
                rec.Name = l.name ?? rec.Name;
                return rec;
            }

            Culture sampleCult;
            int style = ResolveStyleForLanguage(l, out sampleCult);
            int s = Mathf.Clamp(style, 0, CK3DynastySystem.StyleCount - 1);
            int curYear = Date.getCurrentYear();
            int foundedYear = l.data.created_time > 0.0
                ? Math.Max(1, curYear - Math.Max(0, Date.getYearsSince(l.data.created_time)))
                : Math.Max(1, curYear);

            NativeScriptSpec spec = NativeScripts[s];
            rec = new WanguoLanguageRecord
            {
                LanguageId = l.id,
                Name = l.name ?? GenerateCulturalLanguageName(s, sampleCult, l.id),
                NamingStyle = s,
                FamilyZh = LanguageFamiliesZh[s],
                ScriptName = spec.Name,
                ScriptTypeKey = spec.TypeKey,
                ScriptTypeZh = spec.TypeZh,
                ScriptEffectZh = spec.EffectZh,
                ParentScript = string.Empty,
                ScriptColorHex = spec.ColorHex,
                FoundedYear = foundedYear,
                FounderActorId = l.data.creator_id,
                FounderName = l.data.creator_name ?? string.Empty,
                LiteracyPct = spec.BaseLiteracy,
                LinguaFrancaRank = Math.Max(1, Languages.Count + 1),
                ReformCount = 0
            };
            rec.LiteracyPct = ComputeLanguageLiteracy(l, rec);

            AddMetaEvent(rec.Events, foundedYear, "立文",
                string.Format("【{0}】成形于第 {1} 年，采用{2}（{3}），归属{4}。",
                    rec.Name, foundedYear, rec.ScriptName, rec.ScriptTypeZh, rec.FamilyZh),
                l.data.creator_kingdom_id);

            Languages[l.id] = rec;
            if (!string.IsNullOrEmpty(rec.Name)) UsedLanguageNames.Add(rec.Name);
            return rec;
        }

        // YearlyTick and the culture window refresh live population statistics. Reading a
        // tradition for each city, tax or diplomatic pair must not rescan all those cities.
        internal static WanguoCultureRecord GetCultureForExchange(Culture c)
        {
            if (c == null || c.data == null) return null;
            EnsureLoaded();
            WanguoCultureRecord rec;
            return Cultures.TryGetValue(c.id, out rec) && rec != null ? rec : GetOrCreateCulture(c);
        }

        public static WanguoCultureRecord GetOrCreateCulture(Culture c)
        {
            if (c == null || c.data == null) return null;
            EnsureLoaded();

            WanguoCultureRecord rec;
            if (Cultures.TryGetValue(c.id, out rec) && rec != null)
            {
                SyncCultureRecordLive(c, rec);
                return rec;
            }

            int style = CK3DynastySystem.GetOrAssignCultureNamingStyle(c, null);
            int s = Mathf.Clamp(style, 0, CK3DynastySystem.StyleCount - 1);
            int curYear = Date.getCurrentYear();
            int foundedYear = c.data.created_time > 0.0
                ? Math.Max(1, curYear - Math.Max(0, Date.getYearsSince(c.data.created_time)))
                : Math.Max(1, curYear);

            rec = new WanguoCultureRecord
            {
                CultureId = c.id,
                Name = c.name ?? string.Empty,
                NamingStyle = s,
                CivSphereZh = CK3DynastySystem.GetNamingStyleLabelZh(s),
                CultureCircleZh = CK3DynastySystem.GetCultureCircleName(s),
                EthnicityName = CK3DynastySystem.GetOrAssignEthnicityName(c, null),
                EthosIdx = DefaultEthosIndexForStyle(s),
                EthosZh = CultureEthosPool[s],
                GovTendencyZh = CultureGovTendencyPool[s],
                NamingSampleZh = CultureNamingSamplePool[s],
                PrimaryScriptZh = NativeScripts[s].Name,
                FoundedYear = foundedYear,
                FounderActorId = c.data.creator_id,
                FounderName = c.data.creator_name ?? string.Empty,
                AssimilationPct = 75,
                LiteracyPct = NativeScripts[s].BaseLiteracy,
                Traditions = BuildDefaultTraditionsForStyle(s),
                HybridCount = 0
            };
            SyncCultureRecordLive(c, rec);

            AddMetaEvent(rec.Events, foundedYear, "肇化",
                string.Format("【{0}】兴起于第 {1} 年，属{2}，主体民族为{3}，推行{4}。",
                    rec.Name, foundedYear, rec.CultureCircleZh, rec.EthnicityName, rec.PrimaryScriptZh),
                c.data.creator_kingdom_id);

            Cultures[c.id] = rec;
            return rec;
        }

        public static string GetCultureTraditionEffectZh(string tradName)
        {
            if (string.IsNullOrEmpty(tradName)) return "传统技艺";
            string eff;
            return CultureTraditionEffects.TryGetValue(tradName, out eff) ? eff : "文化传统加持";
        }

        public static string GetCultureEthosNameZh(int ethosIdx)
        {
            return CultureEthosNamesZh[Mathf.Clamp(ethosIdx, 0, CultureEthosNamesZh.Length - 1)];
        }

        public static string GetCultureEthosEffectZh(int ethosIdx)
        {
            return CultureEthosEffectsZh[Mathf.Clamp(ethosIdx, 0, CultureEthosEffectsZh.Length - 1)];
        }

        public static string GetScriptGameplayBuffTagZh(string scriptTypeKey)
        {
            switch (scriptTypeKey)
            {
                case "ideograph": return "直辖 +1 · 书面互懂达 70 时动荡 −3 · 天命低于 82 时每年 +1";
                case "alphabet":  return "贡税 +8%";
                case "abjad":     return "贡税 +12%";
                case "syllabary":
                case "abugida":   return "年同化进度 +3 点 · 城邑动荡 −2";
                default:          return "识字率影响贡税";
            }
        }

        public static string GetReligionDerivedBuffSummaryZh(WanguoReligionRecord rec)
        {
            if (rec == null || rec.Doctrines == null) return "传统祭礼";
            List<string> tags = new List<string>(4);
            int unrest = rec.ToleranceScore >= 70 ? 1 : rec.ToleranceScore <= 30 ? 8 : 5;
            tags.Add("异教动荡 +" + unrest);
            if (HasReligionDoctrine(rec, "行善济世") || HasReligionDoctrine(rec, "和平主义"))
                tags.Add("有信仰城市动荡 −2");
            int levy = HasReligionDoctrine(rec, "武僧修会") ? 15 : 0;
            if (HasReligionDoctrine(rec, "圣战") || HasReligionDoctrine(rec, "牲祭")) levy += 10;
            if (HasReligionDoctrine(rec, "和平主义")) levy -= 12;
            if (levy != 0) tags.Add("兵额 " + levy.ToString("+#;-#;0") + "%");
            if (HasReligionDoctrine(rec, "什一税") || HasReligionDoctrine(rec, "异教税")) tags.Add("贡税 +8%");
            return string.Join(" · ", tags.ToArray());
        }

        public static string GetCultureDerivedBuffSummaryZh(WanguoCultureRecord rec)
        {
            if (rec == null) return "常规文化";
            List<string> tags = new List<string>(4);
            tags.Add(GetCultureEthosNameZh(rec.EthosIdx));
            if (rec.Traditions != null)
            {
                for (int i = 0; i < rec.Traditions.Length; i++)
                {
                    if (!string.IsNullOrEmpty(rec.Traditions[i])) tags.Add(rec.Traditions[i]);
                }
            }
            return string.Join(" · ", tags.ToArray());
        }

        public static string GetRealmCulturalBuffSummaryZh(Kingdom k)
        {
            if (k == null || !k.isAlive()) return string.Empty;
            List<string> parts = new List<string>(5);
            int cap = GetCultureCityCapBonus(k);
            if (cap != 0) parts.Add(string.Format("直辖{0:+#;-#;0}", cap));
            float tax = GetCultureScriptTaxMultiplier(k);
            int taxPct = Mathf.RoundToInt((tax - 1.0f) * 100f);
            if (taxPct != 0) parts.Add(string.Format("税{0:+#;-#;0}%", taxPct));
            float war = GetCultureReligionWarriorMultiplier(k);
            int warPct = Mathf.RoundToInt((war - 1.0f) * 100f);
            if (warPct != 0) parts.Add(string.Format("兵{0:+#;-#;0}%", warPct));
            parts.Add(GetEthnicPolicyLabelZh(GetEthnicPolicy(k)));
            return string.Join(" · ", parts.ToArray());
        }

        // =====================================================================
        // Interactive Culture Ethos / Tradition / Hybridize & Adopt-Script APIs
        // =====================================================================

        private static bool ReformReady()
        {
            return TabletopConfig.Enabled && TabletopConfig.EnableInstitutions && CK3InstitutionSystem.Ready &&
                World.world != null && World.world.map_stats != null && !SmoothLoader.isLoading() &&
                !CK3MapReplaySystem.IsReplaying;
        }

        private static bool LiveRealm(Kingdom realm)
        {
            return World.world != null && World.world.kingdoms != null && realm != null && realm.data != null &&
                realm.id > 0 && realm.isAlive() && !realm.isRekt() && realm.isCiv() && !realm.wild &&
                World.world.kingdoms.get(realm.id) == realm;
        }

        internal static bool CanSetEthnicPolicy(Kingdom realm)
        {
            return ReformReady() && LiveRealm(realm) &&
                (!CK3LordPlaySystem.IsActive || CK3LordPlaySystem.GetPlayerKingdom() == realm);
        }

        internal static bool CanReformCulture(Culture culture)
        {
            if (!ReformReady() || World.world.cultures == null || culture == null || culture.data == null ||
                culture.id <= 0 || !culture.isAlive() || culture.isRekt() ||
                World.world.cultures.get(culture.id) != culture) return false;
            if (!CK3LordPlaySystem.IsActive) return true;
            Kingdom realm = CK3LordPlaySystem.GetPlayerKingdom();
            return LiveRealm(realm) && realm.getCulture() == culture;
        }

        internal static bool CanReformReligion(Religion faith)
        {
            if (!ReformReady() || World.world.religions == null || faith == null || faith.data == null ||
                faith.id <= 0 || !faith.isAlive() || faith.isRekt() ||
                World.world.religions.get(faith.id) != faith) return false;
            if (!CK3LordPlaySystem.IsActive) return true;
            Kingdom realm = CK3LordPlaySystem.GetPlayerKingdom();
            return LiveRealm(realm) && realm.getReligion() == faith;
        }

        public static bool CycleCultureEthos(Culture c, out string msg)
        {
            return ChangeEthos(c, null, out msg);
        }

        internal static bool ChangeEthos(Culture c, string choice, out string msg)
        {
            msg = "请在本国主文化中改革理念。";
            if (!CanReformCulture(c)) return false;
            WanguoCultureRecord rec = GetOrCreateCulture(c);
            if (rec == null) return false;
            int prev = rec.EthosIdx;
            int index = choice == null ? (prev + 1) % CultureEthosNamesZh.Length : Array.IndexOf(CultureEthosNamesZh, choice);
            if (index < 0 || index == prev) { msg = "请选择新的理念。"; return false; }
            rec.EthosIdx = index;
            rec.EthosZh = GetCultureEthosNameZh(index) + " · " + CultureEthosPool[rec.NamingStyle].Split('·')[0].Trim();
            SyncCultureRecordLive(c, rec);
            msg = "核心理念由「" + GetCultureEthosNameZh(prev) + "」转向「" + GetCultureEthosNameZh(index) + "」。";
            AddMetaEvent(rec.Events, Date.getCurrentYear(), "理念革新", msg, c.data.creator_kingdom_id);
            StateVersion++;
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }

        public static bool CycleCultureTradition(Culture c, int slotIndex, out string msg)
        {
            return ChangeTradition(c, slotIndex, null, null, out msg);
        }

        internal static bool EditTradition(Culture c, int slot, string choice, out string msg)
        {
            return ChangeTradition(c, slot, choice, null, out msg);
        }

        // Only a completed local apprenticeship can pass a city here. The
        // exchange also rechecks the original town, ownership and taught skill.
        internal static bool CompleteHybridization(Culture culture, int slot, string learned, string cityName, out string msg)
        {
            msg = "本地尚未习得这项传统。";
            if (string.IsNullOrEmpty(learned)) return false;
            return ChangeTradition(culture, slot, learned, cityName ?? "本地", out msg);
        }

        public static bool TryHybridizeCulture(Culture c, out string msg)
        {
            return CK3CultureExchange.TryHybridize(c, out msg);
        }

        private static bool ChangeTradition(Culture c, int slot, string choice, string cityName, out string msg)
        {
            bool hybrid = cityName != null;
            msg = "请在本国主文化中选择传统。";
            if (slot < 0 || slot >= 3 || !CanReformCulture(c)) return false;
            if (!hybrid && CK3LordPlaySystem.IsActive)
            {
                msg = "领主可在传习路线中采纳本地学成的技艺。";
                return false;
            }
            WanguoCultureRecord rec = GetOrCreateCulture(c);
            if (rec == null) return false;
            if (hybrid && rec.HybridCount >= CK3CultureExchange.HybridLimit) { msg = "本文化已完成三次融合。"; return false; }
            string current = rec.Traditions[slot];
            if (choice == null)
            {
                int index = Array.IndexOf(CultureTraditionOptions, current);
                for (int i = 1; i <= CultureTraditionOptions.Length; i++)
                {
                    string next = CultureTraditionOptions[(index + i) % CultureTraditionOptions.Length];
                    if (!HasCultureTradition(rec, next)) { choice = next; break; }
                }
            }
            if (Array.IndexOf(CultureTraditionOptions, choice) < 0 || HasCultureTradition(rec, choice))
            {
                msg = "这项技艺无效或已经是本土传统。";
                return false;
            }
            rec.Traditions[slot] = choice;
            if (hybrid) rec.HybridCount++;
            // Recalculate from the writing system, never from an already modified literacy value.
            SyncCultureRecordLive(c, rec);
            msg = hybrid ? "采纳" + cityName + "传习的「" + choice + "」，替换「" + current + "」。" :
                "第 " + (slot + 1) + " 项传统由「" + current + "」改为「" + choice + "」。";
            AddMetaEvent(rec.Events, Date.getCurrentYear(), hybrid ? "文化融合" : "传统革新", msg,
                c.data.creator_kingdom_id);
            StateVersion++;
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }

        public static bool TryAdoptWorldLinguaFrancaScript(Language l, out string msg)
        {
            if (!CK3ScriptWorkshop.CanPublish(l)) { msg = "领主只能改革本国官语的文字。"; return false; }
            msg = string.Empty;
            if (l == null || !l.isAlive() || World.world == null || World.world.languages == null) { msg = "语言对象无效"; return false; }
            WanguoLanguageRecord self = GetOrCreateLanguage(l);
            if (self == null) return false;

            // Include the current language in the ranking. Otherwise the leading
            // language adopts the runner-up's script on every "unification".
            WanguoLanguageRecord topRec = self;
            List<Language> all = World.world.languages.list;
            if (all == null) { msg = "暂无通用文可供采用。"; return false; }
            for (int i = 0; i < all.Count; i++)
            {
                Language other = all[i];
                if (other == null || !other.isAlive() || other.id == l.id) continue;
                WanguoLanguageRecord oRec = GetOrCreateLanguage(other);
                if (oRec == null) continue;
                if (oRec.LinguaFrancaRank < topRec.LinguaFrancaRank) topRec = oRec;
            }
            if (string.Equals(topRec.ScriptName, self.ScriptName, StringComparison.Ordinal))
            {
                msg = string.Format("【{0}】已采用世界最通行文字「{1}」，无需改换书体。", self.Name, self.ScriptName);
                return false;
            }

            string oldScript = self.ScriptName;
            self.ParentScript = oldScript;
            self.ScriptName = topRec.ScriptName;
            self.ScriptVersion++;
            self.ScriptTypeKey = topRec.ScriptTypeKey;
            self.ScriptTypeZh = topRec.ScriptTypeZh;
            self.ScriptEffectZh = topRec.ScriptEffectZh;
            self.ScriptColorHex = topRec.ScriptColorHex;
            self.ReformCount = Math.Max(self.ReformCount, 1);
            self.LiteracyPct = ComputeLanguageLiteracy(l, self);

            int yr = Date.getCurrentYear();
            AddMetaEvent(self.Events, yr, "书同文",
                string.Format("改从世界第一通用文「{0}」（原「{1}」），纳入同文圈（书面互懂 100%，同文外交 +12）！",
                    self.ScriptName, oldScript),
                l.data != null ? l.data.creator_kingdom_id : -1L);
            StateVersion++;
            CK3InstitutionSystem.NotifyExternalStateChanged();
            msg = string.Format("◆ 【{0}】推行书同文：改用「{1}」，正式融入同文圈！", self.Name, self.ScriptName);
            return true;
        }

        // =====================================================================
        // 3-Tier Kingdom Ethnic Policy + Live Per-City Ethnic Assimilation
        // =====================================================================

        public static int GetEthnicPolicy(Kingdom k)
        {
            if (k == null || k.data == null) return EthnicPolicyIntegrate;
            int v;
            k.data.get(KeyKingdomEthnicPolicy, out v, EthnicPolicyIntegrate);
            return Mathf.Clamp(v, EthnicPolicyIntegrate, EthnicPolicyForceAssim);
        }

        public static string GetEthnicPolicyLabelZh(int policy)
        {
            switch (policy)
            {
                case EthnicPolicyAutonomy:   return "羁縻自治";
                case EthnicPolicyForceAssim: return "迁民同化";
                default:                     return "怀柔融汇";
            }
        }

        public static string GetEthnicPolicyEffectZh(int policy)
        {
            switch (policy)
            {
                case EthnicPolicyAutonomy:   return "暂停同化 · 降低异族动荡和异圈隔阂 · 贡税 −8%";
                case EthnicPolicyForceAssim: return "同化每年基础 +15 · 异族城动荡 +5";
                default:                     return "同化每年基础 +6 · 满 100 后改变城市文化与语言";
            }
        }

        public static void SetEthnicPolicy(Kingdom k, int policy, out string msg)
        {
            msg = string.Empty;
            if (!CanSetEthnicPolicy(k)) { msg = "请在本国颁布民族国策。"; return; }
            int p = Mathf.Clamp(policy, EthnicPolicyIntegrate, EthnicPolicyForceAssim);
            if (GetEthnicPolicy(k) == p) { msg = "该国策已在施行。"; return; }
            k.data.set(KeyKingdomEthnicPolicy, p);
            StateVersion++;
            CK3InstitutionSystem.NotifyExternalStateChanged();
            CK3KingdomArchive.RecordMilestone(k.id, "民族策",
                string.Format("颁布民族国策【{0}】：{1}。", GetEthnicPolicyLabelZh(p), GetEthnicPolicyEffectZh(p)));
            msg = string.Format("◆ {0} 改行民族国策：【{1}】（{2}）", k.name, GetEthnicPolicyLabelZh(p), GetEthnicPolicyEffectZh(p));
        }

        public static int GetCityAssimilationPct(City c)
        {
            if (c == null || c.data == null) return 0;
            int v;
            c.data.get(KeyCityAssimilationPct, out v, 0);
            return Mathf.Clamp(v, 0, 100);
        }

        private static void TickCityEthnicAssimilation(int curYear)
        {
            if (World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null) return;
            List<Kingdom> ks = World.world.kingdoms.list;
            Kingdom playerK = CK3LordPlaySystem.IsActive ? CK3LordPlaySystem.GetPlayerKingdom() : null;

            for (int ki = 0; ki < ks.Count; ki++)
            {
                Kingdom k = ks[ki];
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild || k.cities == null) continue;
                Culture kCult = k.getCulture();
                if (kCult == null || !kCult.isAlive()) continue;

                WanguoCultureRecord kCRec = GetCultureForExchange(kCult);
                Language kLang = k.getLanguage();
                WanguoLanguageRecord kLRec = (kLang != null && kLang.isAlive()) ? GetOrCreateLanguage(kLang) : null;
                int policy = GetEthnicPolicy(k);

                // Culture Ethos (礼乐文治) or Ideograph Script gentle Mandate stability (+1/yr when <82)
                KingdomInstitution kInfo = CK3InstitutionSystem.GetInfo(k);
                if (kInfo != null && k.data != null && kInfo.Mandate < 82)
                {
                    bool stableTrad = (kCRec != null && kCRec.EthosIdx == 0) || (kLRec != null && kLRec.ScriptTypeKey == "ideograph");
                    if (stableTrad)
                    {
                        kInfo.Mandate = Math.Min(100, kInfo.Mandate + 1);
                        k.data.set("ck3_mandate", kInfo.Mandate);
                    }
                }

                if (policy == EthnicPolicyAutonomy) continue; // Tolerant autonomy does not force-convert cities

                int kStyle = CK3DynastySystem.GetOrAssignCultureNamingStyle(kCult, k);
                int baseStep = (policy == EthnicPolicyForceAssim) ? 15 : 6;
                if (kLRec != null && (kLRec.ScriptTypeKey == "syllabary" || kLRec.ScriptTypeKey == "abugida")) baseStep += 3;
                if (kCRec != null && HasCultureTradition(kCRec, "书院兴学")) baseStep += 3;
                if (kCRec != null && kCRec.LiteracyPct >= 60) baseStep += 2;

                for (int ci = 0; ci < k.cities.Count; ci++)
                {
                    City c = k.cities[ci];
                    if (c == null || !c.isAlive() || c.data == null) continue;
                    Culture cCult = c.getCulture();
                    if (cCult == null || cCult == kCult)
                    {
                        if (GetCityAssimilationPct(c) != 0) c.data.set(KeyCityAssimilationPct, 0);
                        continue;
                    }
                    if (CK3WarSystem.IsCityOccupied(c)) continue;

                    int cStyle = CK3DynastySystem.GetOrAssignCultureNamingStyle(cCult, k);
                    int step = baseStep + (cStyle == kStyle ? 4 : 0) + (c.isCapitalCity() ? 6 : 0);
                    int cur = GetCityAssimilationPct(c);
                    int next = Math.Min(100, cur + step);
                    if (next >= 100)
                    {
                        string oldEth = CK3DynastySystem.GetOrAssignEthnicityName(cCult, k);
                        string newEth = CK3DynastySystem.GetOrAssignEthnicityName(kCult, k);
                        ConvertCityToCultureAndLanguage(c, kCult, kLang);
                        c.data.set(KeyCityAssimilationPct, 0);

                        string note = string.Format("「{0}」完成民族文化融汇（{1} → {2}），归入主体文教！", c.name, oldEth, newEth);
                        CK3KingdomArchive.RecordMilestone(k.id, "融汇", note);
                        if (kCRec != null) AddMetaEvent(kCRec.Events, curYear, "同化", note, k.id);
                        if (k == playerK && TabletopControlUI.Instance != null)
                            TabletopControlUI.Instance.ShowToast("◆ " + note);
                    }
                    else
                    {
                        c.data.set(KeyCityAssimilationPct, next);
                    }
                }
            }
        }

        private static void ConvertCityToCultureAndLanguage(City c, Culture targetCult, Language targetLang)
        {
            if (c == null || !c.isAlive() || targetCult == null || !targetCult.isAlive()) return;
            try
            {
                if (CitySetCultureMethod != null) CitySetCultureMethod.Invoke(c, new object[] { targetCult });
                if (targetLang != null && targetLang.isAlive() && CitySetLanguageMethod != null && c.getLanguage() != targetLang)
                    CitySetLanguageMethod.Invoke(c, new object[] { targetLang });

                if (c.units != null && c.units.Count > 0)
                {
                    int converted = 0;
                    int cap = Math.Max(8, (c.units.Count * 7) / 10);
                    for (int i = 0; i < c.units.Count && converted < cap; i++)
                    {
                        Actor u = c.units[i];
                        if (u == null || !u.isAlive() || !u.isSapient()) continue;
                        if (u.culture != targetCult)
                        {
                            u.setCulture(targetCult);
                            converted++;
                        }
                        if (targetLang != null && targetLang.isAlive() && u.language != targetLang)
                        {
                            u.setLanguage(targetLang);
                        }
                    }
                }
                CK3InstitutionSystem.NotifyExternalStateChanged();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] ConvertCityToCultureAndLanguage warning: " + ex.Message);
            }
        }

        // =====================================================================
        // Real Gameplay Modifier Calculators (CityCap / Tax / Warriors / Unrest / Opinion)
        // =====================================================================

        public static int GetCultureCityCapBonus(Kingdom k)
        {
            if (k == null || !k.isAlive() || !k.isCiv()) return 0;
            EnsureLoaded();
            int bonus = 0;
            Culture cult = k.getCulture();
            if (cult != null && cult.isAlive())
            {
                WanguoCultureRecord cr = GetCultureForExchange(cult);
                if (cr != null)
                {
                    if (cr.EthosIdx == 0 || cr.EthosIdx == 3) bonus += 1; // 礼乐文治 / 官僚集权
                    if (HasCultureTradition(cr, "科举取士")) bonus += 1;
                }
            }
            Language lang = k.getLanguage();
            if (lang != null && lang.isAlive())
            {
                WanguoLanguageRecord lr = GetOrCreateLanguage(lang);
                if (lr != null && lr.ScriptTypeKey == "ideograph") bonus += 1; // 书同文表意郡县承载力
            }
            return Math.Min(2, bonus);
        }

        public static float GetCultureScriptTaxMultiplier(Kingdom k)
        {
            if (k == null || !k.isAlive() || !k.isCiv()) return 1.0f;
            EnsureLoaded();
            float mul = 1.0f;

            Culture cult = k.getCulture();
            if (cult != null && cult.isAlive())
            {
                WanguoCultureRecord cr = GetCultureForExchange(cult);
                if (cr != null)
                {
                    if (cr.EthosIdx == 2) mul += 0.15f; // 商贸通海
                    if (HasCultureTradition(cr, "丝路行商")) mul += 0.12f;
                    if (HasCultureTradition(cr, "海防船政")) mul += 0.10f;
                    if (HasCultureTradition(cr, "水利农耕")) mul += 0.10f;
                    if (HasCultureTradition(cr, "铁甲重骑")) mul -= 0.05f;
                }
            }

            Language lang = k.getLanguage();
            if (lang != null && lang.isAlive())
            {
                WanguoLanguageRecord lr = GetOrCreateLanguage(lang);
                if (lr != null)
                {
                    if (lr.ScriptTypeKey == "abjad") mul += 0.12f;
                    else if (lr.ScriptTypeKey == "alphabet") mul += 0.08f;
                    mul += Mathf.Clamp((lr.LiteracyPct - 35) * 0.002f, -0.04f, 0.12f);
                    if (CK3ScriptWorkshop.HasEdition(lang, 1)) mul += 0.02f;
                }
            }

            Religion rel = k.getReligion();
            if (rel != null && rel.isAlive())
            {
                WanguoReligionRecord rr = GetOrCreateReligion(rel);
                if (rr != null && (HasReligionDoctrine(rr, "什一税") || HasReligionDoctrine(rr, "异教税")))
                    mul += 0.08f;
            }

            if (GetEthnicPolicy(k) == EthnicPolicyAutonomy) mul -= 0.08f;
            return Mathf.Clamp(mul, 0.80f, 1.40f);
        }

        public static float GetCultureReligionWarriorMultiplier(Kingdom k)
        {
            if (k == null || !k.isAlive() || !k.isCiv()) return 1.0f;
            EnsureLoaded();
            float mul = 1.0f;

            Culture cult = k.getCulture();
            if (cult != null && cult.isAlive())
            {
                WanguoCultureRecord cr = GetCultureForExchange(cult);
                if (cr != null)
                {
                    if (cr.EthosIdx == 1) mul += 0.18f;      // 尚武兵家
                    else if (cr.EthosIdx == 4) mul += 0.22f; // 游牧骑射
                    if (HasCultureTradition(cr, "铁甲重骑")) mul += 0.20f;
                    if (HasCultureTradition(cr, "府兵寓农")) mul += 0.15f;
                    if (HasCultureTradition(cr, "海防船政")) mul += 0.08f;
                }
            }

            Religion rel = k.getReligion();
            if (rel != null && rel.isAlive())
            {
                WanguoReligionRecord rr = GetOrCreateReligion(rel);
                if (rr != null)
                {
                    if (HasReligionDoctrine(rr, "武僧修会")) mul += 0.15f;
                    if (HasReligionDoctrine(rr, "圣战") || HasReligionDoctrine(rr, "牲祭")) mul += 0.10f;
                    if (HasReligionDoctrine(rr, "和平主义")) mul -= 0.12f;
                }
            }
            return Mathf.Clamp(mul, 0.78f, 1.45f);
        }

        public static int GetCulturalUnrestDelta(Kingdom k, City c)
        {
            if (k == null || c == null || !k.isAlive() || !c.isAlive()) return 0;
            EnsureLoaded();
            int delta = 0;

            Culture kCult = k.getCulture();
            Culture cCult = c.getCulture();
            WanguoCultureRecord kCRec = (kCult != null && kCult.isAlive()) ? GetCultureForExchange(kCult) : null;
            int policy = GetEthnicPolicy(k);

            // 1. Ethnicity & Cultural Sphere Affinity + Ethnic Policy
            if (cCult != null && kCult != null)
            {
                if (cCult == kCult)
                {
                    delta -= 2; // 同族归心
                }
                else
                {
                    int kSt = CK3DynastySystem.GetOrAssignCultureNamingStyle(kCult, k);
                    int cSt = CK3DynastySystem.GetOrAssignCultureNamingStyle(cCult, k);
                    int foreignPen = (kSt == cSt) ? 3 : 7;
                    if (policy == EthnicPolicyAutonomy) foreignPen = Math.Max(1, foreignPen / 2 - 1);
                    else if (policy == EthnicPolicyForceAssim) foreignPen += 5;
                    if (kCRec != null && HasCultureTradition(kCRec, "羁縻怀柔")) foreignPen = Math.Max(0, foreignPen - 4);
                    delta += foreignPen;
                }
            }

            // 2. Script Shared Writing Stability (书同文减乱!)
            Language kLang = k.getLanguage();
            Language cLang = c.getLanguage();
            if (kLang != null && kLang.isAlive())
            {
                WanguoLanguageRecord kLRec = GetOrCreateLanguage(kLang);
                if (kLRec != null)
                {
                    string relZh;
                    int comp = GetBaseLanguageComprehension(kLang, cLang, out relZh);
                    if (CK3ScriptWorkshop.HasEdition(kLang, 0)) delta--;
                    if (kLRec.ScriptTypeKey == "ideograph" && comp >= 70) delta -= 3;
                    else if (kLRec.ScriptTypeKey == "syllabary" || kLRec.ScriptTypeKey == "abugida") delta -= 2;
                }
            }

            // 3. Culture Ethos & Traditions Stability
            if (kCRec != null)
            {
                if (kCRec.EthosIdx == 3) delta -= 3;      // 官僚集权
                else if (kCRec.EthosIdx == 5) delta -= 4; // 灵修教化
                if (HasCultureTradition(kCRec, "府兵寓农")) delta -= 2;
                if (HasCultureTradition(kCRec, "水利农耕")) delta -= 2;
            }

            // 4. Religion Match & Doctrine Tolerance
            Religion kRel = k.getReligion();
            Religion cRel = c.getReligion();
            if (kRel != null && cRel != null)
            {
                WanguoReligionRecord kRRec = GetOrCreateReligion(kRel);
                if (kRel != cRel)
                {
                    int relPen = 5;
                    if (kRRec != null)
                    {
                        if (kRRec.ToleranceScore >= 70) relPen = 1;
                        else if (kRRec.ToleranceScore <= 30) relPen = 8;
                    }
                    delta += relPen;
                }
                if (kRRec != null && (HasReligionDoctrine(kRRec, "行善济世") || HasReligionDoctrine(kRRec, "和平主义")))
                    delta -= 2;
            }

            return delta;
        }

        // How easily can the two communities communicate? Shared texts and a
        // living interpreter are alternative channels, neither changes a person's fluency.
        public static int GetLanguageComprehension(Language a, Language b, out string relZh)
        {
            int baseline = GetBaseLanguageComprehension(a, b, out relZh);
            return CK3LanguageSchool.WithInterpreters(a, b, baseline, ref relZh);
        }

        internal static int GetBaseLanguageComprehension(Language a, Language b, out string relZh)
        {
            relZh = string.Empty;
            if (a == null || b == null || !a.isAlive() || !b.isAlive()) return 0;
            if (a.id == b.id) { relZh = "同语同文"; return 100; }
            WanguoLanguageRecord ra = GetOrCreateLanguage(a);
            WanguoLanguageRecord rb = GetOrCreateLanguage(b);
            if (ra == null || rb == null) return 0;
            if (!string.IsNullOrEmpty(ra.ScriptName) && string.Equals(ra.ScriptName, rb.ScriptName, StringComparison.Ordinal))
            {
                relZh = "同文书契";
                return 100;
            }
            if ((!string.IsNullOrEmpty(ra.ParentScript) && string.Equals(ra.ParentScript, rb.ScriptName, StringComparison.Ordinal)) ||
                (!string.IsNullOrEmpty(rb.ParentScript) && string.Equals(rb.ParentScript, ra.ScriptName, StringComparison.Ordinal)) ||
                (!string.IsNullOrEmpty(ra.ParentScript) && string.Equals(ra.ParentScript, rb.ParentScript, StringComparison.Ordinal)))
            {
                relZh = "同源文字";
                return 70;
            }
            if (string.Equals(ra.FamilyZh, rb.FamilyZh, StringComparison.Ordinal) || ra.NamingStyle == rb.NamingStyle)
            {
                relZh = "同语系亲属";
                return 40;
            }
            return 0;
        }

        public static int GetCulturalDiplomacyOpinionBonus(Kingdom ka, Kingdom kb, List<OpinionModifier> outMods)
        {
            if (ka == null || kb == null || ka == kb) return 0;
            EnsureLoaded();
            int delta = 0;

            // 1. Cultural Circle Affinity (when cultures differ)
            Culture ca = ka.getCulture();
            Culture cb = kb.getCulture();
            WanguoCultureRecord cra = (ca != null && ca.isAlive()) ? GetCultureForExchange(ca) : null;
            if (ca != null && cb != null && ca != cb)
            {
                int sa = CK3DynastySystem.GetOrAssignCultureNamingStyle(ca, ka);
                int sb = CK3DynastySystem.GetOrAssignCultureNamingStyle(cb, kb);
                if (sa == sb)
                {
                    int bonus = (cra != null && cra.EthosIdx == 0) ? 10 : 6;
                    if (outMods != null) outMods.Add(new OpinionModifier("同文明圈亲近", bonus));
                    delta += bonus;
                }
                else
                {
                    int pen = -5;
                    if (GetEthnicPolicy(ka) == EthnicPolicyAutonomy || GetEthnicPolicy(kb) == EthnicPolicyAutonomy) pen += 5;
                    if (cra != null && HasCultureTradition(cra, "羁縻怀柔")) pen += 5;
                    if (pen < 0)
                    {
                        if (outMods != null) outMods.Add(new OpinionModifier("异域文化隔阂", pen));
                        delta += pen;
                    }
                    else if (GetEthnicPolicy(ka) == EthnicPolicyAutonomy || (cra != null && HasCultureTradition(cra, "羁縻怀柔")))
                    {
                        if (outMods != null) outMods.Add(new OpinionModifier("怀柔远邦之策", 5));
                        delta += 5;
                    }
                }
            }

            // 2. Script / Language Mutual Intelligibility (书同文外交加成!)
            Language la = ka.getLanguage();
            Language lb = kb.getLanguage();
            if (la != null && lb != null && la.isAlive() && lb.isAlive())
            {
                string relZh;
                int comp = GetBaseLanguageComprehension(la, lb, out relZh);
                if (comp >= 95)
                {
                    if (outMods != null) outMods.Add(new OpinionModifier("书同文 · 典籍相通", 12));
                    delta += 12;
                }
                else if (comp >= 65)
                {
                    if (outMods != null) outMods.Add(new OpinionModifier("母子同源文字", 6));
                    delta += 6;
                }
                else if (comp >= 35)
                {
                    if (outMods != null) outMods.Add(new OpinionModifier("同语系亲属语", 3));
                    delta += 3;
                }
                else if (cra != null && HasCultureTradition(cra, "万国译馆"))
                {
                    if (outMods != null) outMods.Add(new OpinionModifier("万国译馆通使", 6));
                    delta += 6;
                }
                if (la.id != lb.id)
                {
                    delta += CK3LanguageSchool.InterpreterOpinion(ka, kb, la, lb, outMods);
                    if (CK3ScriptWorkshop.HasEdition(la, 2))
                    {
                        if (outMods != null) outMods.Add(new OpinionModifier("驿书通使", 2));
                        delta += 2;
                    }
                }
            }

            // 3. Culture Traditions & Religion Tolerance Diplomatic Modifiers
            if (cra != null && HasCultureTradition(cra, "丝路行商"))
            {
                if (outMods != null) outMods.Add(new OpinionModifier("丝路通商睦邻", 4));
                delta += 4;
            }
            if (cra != null && HasCultureTradition(cra, "世家门阀") &&
                (CK3TributarySystem.GetHegemon(kb) == ka || CK3TributarySystem.GetHegemon(ka) == kb))
            {
                if (outMods != null) outMods.Add(new OpinionModifier("世家门阀宗藩礼敬", 8));
                delta += 8;
            }
            if (ka.getReligion() != null && kb.getReligion() != null && ka.getReligion() != kb.getReligion())
            {
                WanguoReligionRecord rrb = GetOrCreateReligion(kb.getReligion());
                if (rrb != null && rrb.ToleranceScore >= 68)
                {
                    if (outMods != null) outMods.Add(new OpinionModifier("宗教宽容缓和", 10));
                    delta += 10;
                }
            }

            return delta;
        }

        private static bool HasCultureTradition(WanguoCultureRecord rec, string tradName)
        {
            if (rec == null || rec.Traditions == null || string.IsNullOrEmpty(tradName)) return false;
            for (int i = 0; i < rec.Traditions.Length; i++)
                if (string.Equals(rec.Traditions[i], tradName, StringComparison.Ordinal)) return true;
            return false;
        }

        private static bool HasReligionDoctrine(WanguoReligionRecord rec, string docName)
        {
            if (rec == null || rec.Doctrines == null || string.IsNullOrEmpty(docName)) return false;
            for (int i = 0; i < rec.Doctrines.Length; i++)
                if (string.Equals(rec.Doctrines[i], docName, StringComparison.Ordinal)) return true;
            return false;
        }

        private static int DefaultEthosIndexForStyle(int style)
        {
            switch (style)
            {
                case CK3DynastySystem.StyleHuaxia:    return 0; // 礼乐文治
                case CK3DynastySystem.StyleWestern:   return 1; // 尚武兵家
                case CK3DynastySystem.StyleByzantine: return 3; // 官僚集权
                case CK3DynastySystem.StyleMena:      return 2; // 商贸通海
                case CK3DynastySystem.StyleJapanese:  return 1; // 尚武兵家
                case CK3DynastySystem.StyleSteppe:    return 4; // 游牧骑射
                case CK3DynastySystem.StyleIndian:    return 5; // 灵修教化
                case CK3DynastySystem.StyleSeAsia:    return 2; // 商贸通海
                default:                              return 0;
            }
        }

        private static string[] BuildDefaultTraditionsForStyle(int style)
        {
            switch (style)
            {
                case CK3DynastySystem.StyleHuaxia:    return new[] { "科举取士", "书院兴学", "水利农耕" };
                case CK3DynastySystem.StyleWestern:   return new[] { "铁甲重骑", "世家门阀", "海防船政" };
                case CK3DynastySystem.StyleByzantine: return new[] { "府兵寓农", "万国译馆", "海防船政" };
                case CK3DynastySystem.StyleMena:      return new[] { "丝路行商", "书院兴学", "羁縻怀柔" };
                case CK3DynastySystem.StyleJapanese:  return new[] { "世家门阀", "海防船政", "书院兴学" };
                case CK3DynastySystem.StyleSteppe:    return new[] { "铁甲重骑", "羁縻怀柔", "丝路行商" };
                case CK3DynastySystem.StyleIndian:    return new[] { "书院兴学", "丝路行商", "水利农耕" };
                case CK3DynastySystem.StyleSeAsia:    return new[] { "海防船政", "水利农耕", "羁縻怀柔" };
                default:                              return new[] { "科举取士", "丝路行商", "水利农耕" };
            }
        }

        private static string[] ParseTraditionsArray(string raw, int style)
        {
            string[] def = BuildDefaultTraditionsForStyle(style);
            string[] res = new string[3];
            string[] parts = !string.IsNullOrEmpty(raw) ? raw.Split(',') : null;
            for (int i = 0; i < 3; i++)
            {
                res[i] = (parts != null && i < parts.Length && !string.IsNullOrEmpty(parts[i])) ? parts[i] : def[i];
            }
            return res;
        }

        private static int ComputeCultureLiteracy(Culture c, WanguoCultureRecord rec)
        {
            int lit = rec.LiteracyPct;
            if (rec.EthosIdx == 2) lit += 8;
            else if (rec.EthosIdx == 5) lit += 10;
            if (HasCultureTradition(rec, "科举取士")) lit += 8;
            if (HasCultureTradition(rec, "书院兴学")) lit += 12;
            if (HasCultureTradition(rec, "万国译馆")) lit += 8;
            return Mathf.Clamp(lit, 15, 98);
        }

        public static string GetDoctrineEffectZh(string doctrineName)
        {
            if (string.IsNullOrEmpty(doctrineName)) return "传统教义";
            string eff;
            return DoctrineEffects.TryGetValue(doctrineName, out eff) ? eff : "传统教义传承";
        }

        public static string GetRuleEffectZh(string ruleName)
        {
            if (string.IsNullOrEmpty(ruleName)) return "传统戒律";
            string eff;
            return RuleEffects.TryGetValue(ruleName, out eff) ? eff : "传统教规仪制";
        }

        internal static string FaithPreview(WanguoReligionRecord current, bool rule, int slot, string choice)
        {
            var draft = new WanguoReligionRecord
            {
                Doctrines = (string[])current.Doctrines.Clone(),
                Rules = (string[])current.Rules.Clone()
            };
            (rule ? draft.Rules : draft.Doctrines)[slot] = choice;
            RecalcReligionScores(draft);
            string effect = rule ? GetRuleEffectZh(choice) : GetDoctrineEffectZh(choice);
            if (draft.ToleranceScore != current.ToleranceScore || draft.ZealScore != current.ZealScore)
                effect += "\n宽容 " + current.ToleranceScore + " → " + draft.ToleranceScore +
                    "   热忱 " + current.ZealScore + " → " + draft.ZealScore;
            return effect;
        }

        internal static string[] FaithOptions(bool rule, int slot)
        {
            string[][] options = rule ? RuleOptions : DoctrineOptions;
            return slot >= 0 && slot < options.Length ? options[slot] : null;
        }

        public static bool CycleDoctrineReform(Religion r, int slotIndex, out string msg)
        {
            return ChangeFaith(r, false, slotIndex, null, out msg);
        }

        public static bool CycleRuleReform(Religion r, int ruleIndex, out string msg)
        {
            return ChangeFaith(r, true, ruleIndex, null, out msg);
        }

        internal static bool ChangeFaith(Religion r, bool rule, int slot, string choice, out string msg)
        {
            msg = "请在本国国教中修订教义或教规。";
            if (!CanReformReligion(r)) return false;
            string[] options = FaithOptions(rule, slot);
            if (options == null) { msg = "无效的议题。"; return false; }
            WanguoReligionRecord rec = GetOrCreateReligion(r);
            if (rec == null) return false;
            string[] current = rule ? rec.Rules : rec.Doctrines;
            string previous = current[slot];
            if (choice == null) choice = options[(Array.IndexOf(options, previous) + 1) % options.Length];
            if (Array.IndexOf(options, choice) < 0 || choice == previous)
            {
                msg = "请选择此议题的另一项主张。";
                return false;
            }
            current[slot] = choice;
            RecalcReligionScores(rec);
            string subject = (rule ? RuleSlotLabelsZh : DoctrineSlotLabelsZh)[slot];
            msg = subject + "由「" + previous + "」改为「" + choice + "」。";
            AddMetaEvent(rec.Events, Date.getCurrentYear(), rule ? "教规修订" : "教义改革", msg, rec.SeeRealmId);
            StateVersion++;
            CK3InstitutionSystem.NotifyExternalStateChanged();
            return true;
        }

        public static bool TriggerScriptReform(Language l, out string msg)
        {
            if (!CK3ScriptWorkshop.CanPublish(l)) { msg = "领主只能改革本国官语的文字。"; return false; }
            msg = string.Empty;
            if (l == null || !l.isAlive())
            {
                msg = "语言对象无效";
                return false;
            }
            WanguoLanguageRecord rec = GetOrCreateLanguage(l);
            if (rec == null) return false;

            if (rec.ReformCount >= 3)
            {
                msg = string.Format("【{0}】文字体系（{1}）已臻完备，无需继续大改。", rec.Name, rec.ScriptName);
                return false;
            }

            string oldScript = rec.ScriptName;
            int s = ScriptStyle(rec);
            if (string.IsNullOrEmpty(rec.ParentScript))
            {
                rec.ParentScript = oldScript;
            }

            rec.ReformCount++;
            rec.ScriptVersion++;
            if (rec.ReformCount == 1)
            {
                rec.ScriptName = ReformedScriptNames[s];
                if (rec.ScriptTypeKey == "ideograph" || rec.ScriptTypeKey == "abjad")
                {
                    rec.ScriptTypeKey = "syllabary";
                    rec.ScriptTypeZh = "音节改良文";
                    rec.ScriptEffectZh = "减省繁难字形并辅以标音，识字率显著跃升且兼通旧籍";
                }
                else
                {
                    rec.ScriptTypeKey = "alphabet";
                    rec.ScriptTypeZh = "规范字母文";
                    rec.ScriptEffectZh = "统一正字法与拼写规范，官民识字与典籍刊印大兴";
                }
            }
            else if (rec.ReformCount == 2)
            {
                rec.ScriptName = "标准" + ReformedScriptNames[s];
                rec.ScriptTypeKey = "alphabet";
                rec.ScriptTypeZh = "通用正字文";
                rec.ScriptEffectZh = "全面规范文法与字表，跨地域公文与学术交流无障";
            }
            else
            {
                rec.ScriptName = "大统" + ReformedScriptNames[s];
                rec.ScriptTypeKey = "alphabet";
                rec.ScriptTypeZh = "典范通文";
                rec.ScriptEffectZh = "书同文之巅峰形态，识字普及率与典籍存续率臻至极境";
            }

            rec.LiteracyPct = ComputeLanguageLiteracy(l, rec);

            int yr = Date.getCurrentYear();
            AddMetaEvent(rec.Events, yr, "文字改革",
                string.Format("第 {0} 年推行第 {1} 次文字改革：由「{2}」演进为「{3}」（识字率升至 {4}%）。",
                    yr, rec.ReformCount, oldScript, rec.ScriptName, rec.LiteracyPct),
                l.data != null ? l.data.creator_kingdom_id : -1L);

            StateVersion++;
            CK3InstitutionSystem.NotifyExternalStateChanged();
            msg = string.Format("◆ 【{0}】文字改革成功：「{1}」→「{2}」（识字率 {3}%）", rec.Name, oldScript, rec.ScriptName, rec.LiteracyPct);
            return true;
        }

        public static List<KinLanguageInfo> GetKinLanguages(Language l)
        {
            List<KinLanguageInfo> res = new List<KinLanguageInfo>(8);
            if (l == null || World.world == null || World.world.languages == null || World.world.languages.list == null)
                return res;

            WanguoLanguageRecord self = GetOrCreateLanguage(l);
            if (self == null) return res;

            List<Language> all = World.world.languages.list;
            for (int i = 0; i < all.Count; i++)
            {
                Language other = all[i];
                if (other == null || !other.isAlive() || other.id == l.id) continue;
                WanguoLanguageRecord oRec = GetOrCreateLanguage(other);
                if (oRec == null) continue;

                string rel;
                int pct = GetLanguageComprehension(l, other, out rel);
                if (pct > 0)
                {
                    res.Add(new KinLanguageInfo
                    {
                        LanguageId = other.id,
                        Name = other.name ?? oRec.Name,
                        ScriptName = oRec.ScriptName,
                        ComprehensionPct = pct,
                        RelationZh = rel
                    });
                }
            }

            res.Sort(delegate (KinLanguageInfo a, KinLanguageInfo b)
            {
                int c = b.ComprehensionPct.CompareTo(a.ComprehensionPct);
                return c != 0 ? c : a.LanguageId.CompareTo(b.LanguageId);
            });
            return res;
        }

        public static List<ScriptLegendEntry> GetWorldScriptLegend(int maxCount = 8)
        {
            List<ScriptLegendEntry> list = new List<ScriptLegendEntry>(8);
            if (World.world == null || World.world.cities == null || World.world.cities.list == null)
                return list;

            EnsureLoaded();
            Dictionary<string, ScriptLegendEntry> byScript = new Dictionary<string, ScriptLegendEntry>(16, StringComparer.Ordinal);
            int totalPop = 0;

            List<City> cities = World.world.cities.list;
            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || !c.isAlive()) continue;
                string sName, sType, sEff, lName;
                Color32 sCol;
                int sKeyId;
                if (!TryGetCityScriptInfo(c, out sName, out sType, out sEff, out lName, out sCol, out sKeyId))
                    continue;
                int pop = Math.Max(1, c.getPopulationPeople());
                totalPop += pop;

                ScriptLegendEntry entry;
                if (!byScript.TryGetValue(sName, out entry))
                {
                    entry = new ScriptLegendEntry
                    {
                        ScriptName = sName,
                        ScriptTypeZh = sType,
                        Color = sCol,
                        Pop = 0
                    };
                    byScript[sName] = entry;
                }
                entry.Pop += pop;
            }

            foreach (KeyValuePair<string, ScriptLegendEntry> kv in byScript)
            {
                kv.Value.WorldShare = totalPop > 0 ? (float)kv.Value.Pop / totalPop : 0f;
                list.Add(kv.Value);
            }

            list.Sort(delegate (ScriptLegendEntry a, ScriptLegendEntry b)
            {
                int cmp = b.Pop.CompareTo(a.Pop);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.ScriptName, b.ScriptName);
            });

            if (maxCount > 0 && list.Count > maxCount)
            {
                list.RemoveRange(maxCount, list.Count - maxCount);
            }
            return list;
        }

        public static bool TryGetCityScriptInfo(
            City c,
            out string scriptName,
            out string scriptTypeZh,
            out string scriptEffectZh,
            out string langName,
            out Color32 scriptColor,
            out int scriptKeyId)
        {
            scriptName = string.Empty;
            scriptTypeZh = string.Empty;
            scriptEffectZh = string.Empty;
            langName = string.Empty;
            scriptColor = new Color32(180, 160, 120, 255);
            scriptKeyId = 0;
            if (c == null || !c.isAlive()) return false;

            EnsureLoaded();
            Language lang = c.getLanguage();
            if (lang == null && c.kingdom != null && c.kingdom.isAlive())
                lang = c.kingdom.getLanguage();

            if (lang != null && lang.isAlive())
            {
                WanguoLanguageRecord lrec = GetOrCreateLanguage(lang);
                if (lrec != null && !string.IsNullOrEmpty(lrec.ScriptName))
                {
                    scriptName = lrec.ScriptName;
                    scriptTypeZh = lrec.ScriptTypeZh ?? "文字";
                    scriptEffectZh = lrec.ScriptEffectZh ?? string.Empty;
                    langName = lang.name ?? lrec.Name ?? string.Empty;
                    scriptColor = ParseHexColor32(lrec.ScriptColorHex, lrec.NamingStyle);
                    scriptKeyId = ComputeStableScriptKeyId(scriptName);
                    return true;
                }
            }

            // Fallback to city's culture script when language has not yet emerged
            Culture cult = c.getCulture() ?? (c.kingdom != null ? c.kingdom.getCulture() : null);
            int style = CK3DynastySystem.GetOrAssignCultureNamingStyle(cult, c.kingdom);
            int s = Mathf.Clamp(style, 0, CK3DynastySystem.StyleCount - 1);
            NativeScriptSpec spec = NativeScripts[s];
            scriptName = spec.Name;
            scriptTypeZh = spec.TypeZh;
            scriptEffectZh = spec.EffectZh;
            langName = LanguageFamiliesZh[s];
            scriptColor = ParseHexColor32(spec.ColorHex, s);
            scriptKeyId = ComputeStableScriptKeyId(scriptName);
            return true;
        }

        public static Color32 ParseHexColor32(string hex, int fallbackStyle)
        {
            if (!string.IsNullOrEmpty(hex))
            {
                string clean = hex.StartsWith("#", StringComparison.Ordinal) ? hex : ("#" + hex);
                Color col;
                if (ColorUtility.TryParseHtmlString(clean, out col))
                    return (Color32)col;
            }
            return CK3DynastySystem.GetCultureSphereColor(fallbackStyle);
        }

        private static int ComputeStableScriptKeyId(string scriptName)
        {
            if (string.IsNullOrEmpty(scriptName)) return 1;
            for (int i = 0; i < NativeScripts.Length; i++)
            {
                if (string.Equals(NativeScripts[i].Name, scriptName, StringComparison.Ordinal))
                    return i + 1;
            }
            for (int i = 0; i < ReformedScriptNames.Length; i++)
            {
                if (string.Equals(ReformedScriptNames[i], scriptName, StringComparison.Ordinal))
                    return 20 + i;
            }
            unchecked
            {
                uint h = 2166136261u;
                for (int i = 0; i < scriptName.Length; i++)
                {
                    h ^= scriptName[i];
                    h *= 16777619u;
                }
                return 40 + (int)(h % 60000u);
            }
        }

        public static List<Kingdom> GetFollowersKingdoms(Religion r)
        {
            List<Kingdom> res = new List<Kingdom>(8);
            if (r == null || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null)
                return res;
            List<Kingdom> ks = World.world.kingdoms.list;
            for (int i = 0; i < ks.Count; i++)
            {
                Kingdom k = ks[i];
                if (LiveRealm(k) && k.getReligion() == r)
                    res.Add(k);
            }
            res.Sort(CompareKingdomsByPopDesc);
            return res;
        }

        public static List<Kingdom> GetSpeakerKingdoms(Language l)
        {
            List<Kingdom> res = new List<Kingdom>(8);
            if (l == null || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null)
                return res;
            List<Kingdom> ks = World.world.kingdoms.list;
            for (int i = 0; i < ks.Count; i++)
            {
                Kingdom k = ks[i];
                if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                Language kl = k.getLanguage();
                if (kl == l || (k.capital != null && k.capital.isAlive() && k.capital.getLanguage() == l))
                    res.Add(k);
            }
            res.Sort(CompareKingdomsByPopDesc);
            return res;
        }

        public static List<Kingdom> GetCultureKingdoms(Culture c)
        {
            List<Kingdom> res = new List<Kingdom>(8);
            if (c == null || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null)
                return res;
            List<Kingdom> ks = World.world.kingdoms.list;
            for (int i = 0; i < ks.Count; i++)
            {
                Kingdom k = ks[i];
                if (LiveRealm(k) && k.getCulture() == c)
                    res.Add(k);
            }
            res.Sort(CompareKingdomsByPopDesc);
            return res;
        }

        public static string GenerateCulturalReligionName(int style, long seed)
        {
            int s = Mathf.Clamp(style, 0, CK3DynastySystem.StyleCount - 1);
            string fromLib = CK3WordLibraryLoader.PickReligionName(s, seed, UsedReligionNames);
            if (!string.IsNullOrEmpty(fromLib))
            {
                UsedReligionNames.Add(fromLib);
                return fromLib;
            }
            string[] pool = ReligionNamePools[s];
            int start = (int)(Hash64(seed, 41L) % (ulong)pool.Length);
            for (int i = 0; i < pool.Length; i++)
            {
                string cand = pool[(start + i) % pool.Length];
                if (!UsedReligionNames.Contains(cand))
                {
                    UsedReligionNames.Add(cand);
                    return cand;
                }
            }
            string[] prefs = { "古", "新", "正", "大", "圣", "真" };
            string baseNm = pool[start];
            for (int i = 0; i < prefs.Length; i++)
            {
                string cand = prefs[i] + baseNm;
                if (!UsedReligionNames.Contains(cand))
                {
                    UsedReligionNames.Add(cand);
                    return cand;
                }
            }
            return baseNm;
        }

        public static string GenerateCulturalLanguageName(int style, Culture culture, long seed)
        {
            int s = Mathf.Clamp(style, 0, CK3DynastySystem.StyleCount - 1);
            string fromLib = CK3WordLibraryLoader.PickLanguageName(s, seed, UsedLanguageNames);
            if (!string.IsNullOrEmpty(fromLib))
            {
                UsedLanguageNames.Add(fromLib);
                return fromLib;
            }
            // If culture already has a clean Chinese name, derive an idiomatic language name if unique
            if (culture != null && !string.IsNullOrEmpty(culture.name) && !IsAsciiOnly(culture.name))
            {
                string cBase = culture.name.Length >= 2 ? culture.name.Substring(0, 2) : culture.name;
                string derived = cBase + (s == CK3DynastySystem.StyleHuaxia ? "雅言" : "语");
                if (!UsedLanguageNames.Contains(derived))
                {
                    UsedLanguageNames.Add(derived);
                    return derived;
                }
            }

            string[] pool = LanguageNamePools[s];
            int start = (int)(Hash64(seed, 59L) % (ulong)pool.Length);
            for (int i = 0; i < pool.Length; i++)
            {
                string cand = pool[(start + i) % pool.Length];
                if (!UsedLanguageNames.Contains(cand))
                {
                    UsedLanguageNames.Add(cand);
                    return cand;
                }
            }
            string[] prefs = { "古", "北", "南", "东", "西", "雅" };
            string baseNm = pool[start];
            for (int i = 0; i < prefs.Length; i++)
            {
                string cand = prefs[i] + baseNm;
                if (!UsedLanguageNames.Contains(cand))
                {
                    UsedLanguageNames.Add(cand);
                    return cand;
                }
            }
            return baseNm;
        }

        // =====================================================================
        // Harmony Patches (Religion.newReligion & Language.newLanguage)
        // =====================================================================

        [HarmonyPatch(typeof(Religion), "newReligion", new Type[] { typeof(Actor), typeof(WorldTile), typeof(bool) })]
        public static class Patch_Religion_NewReligion
        {
            public static void Postfix(Religion __instance, Actor pActor)
            {
                if (!TabletopConfig.Enabled || __instance == null || pActor == null || !pActor.isSapient()) return;
                try
                {
                    EnsureLoaded();
                    Culture effCult = pActor.culture ?? (pActor.city != null ? pActor.city.getCulture() : null) ?? (pActor.kingdom != null ? pActor.kingdom.getCulture() : null);
                    int style = CK3DynastySystem.GetOrAssignCultureNamingStyle(effCult, pActor.kingdom);
                    if (__instance.data != null && !__instance.data.custom_name &&
                        (IsAsciiOnly(__instance.name) || IsMismatchedHuaxiaReligionName(__instance.name, style)))
                    {
                        string nm = GenerateCulturalReligionName(style, __instance.id);
                        if (!string.IsNullOrEmpty(nm)) __instance.setName(nm, pTrack: false);
                    }
                    GetOrCreateReligion(__instance);
                    StateVersion++;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] Religion.newReligion patch warning: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(Language), "newLanguage", new Type[] { typeof(Actor), typeof(bool) })]
        public static class Patch_Language_NewLanguage
        {
            public static void Postfix(Language __instance, Actor pActor)
            {
                if (!TabletopConfig.Enabled || __instance == null || pActor == null || !pActor.isSapient()) return;
                try
                {
                    EnsureLoaded();
                    Culture effCult = pActor.culture ?? (pActor.city != null ? pActor.city.getCulture() : null) ?? (pActor.kingdom != null ? pActor.kingdom.getCulture() : null);
                    int style = CK3DynastySystem.GetOrAssignCultureNamingStyle(effCult, pActor.kingdom);
                    if (__instance.data != null && !__instance.data.custom_name &&
                        (IsAsciiOnly(__instance.name) || IsMismatchedHuaxiaLanguageName(__instance.name, style)))
                    {
                        string nm = GenerateCulturalLanguageName(style, effCult, __instance.id);
                        if (!string.IsNullOrEmpty(nm)) __instance.setName(nm, pTrack: false);
                    }
                    GetOrCreateLanguage(__instance);
                    RefreshLinguaFrancaRanks();
                    StateVersion++;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] Language.newLanguage patch warning: " + ex.Message);
                }
            }
        }

        // =====================================================================
        // Internal Helpers
        // =====================================================================

        private static int ResolveStyleForReligion(Religion r)
        {
            if (r == null) return CK3DynastySystem.StyleHuaxia;
            if (r.kingdoms != null)
            {
                for (int i = 0; i < r.kingdoms.Count; i++)
                {
                    Kingdom k = r.kingdoms[i];
                    if (k != null && k.isAlive()) return CK3DynastySystem.GetOrAssignCultureNamingStyle(k.getCulture(), k);
                }
            }
            if (r.cities != null)
            {
                for (int i = 0; i < r.cities.Count; i++)
                {
                    City c = r.cities[i];
                    if (c != null && c.isAlive()) return CK3DynastySystem.GetOrAssignCultureNamingStyle(c.getCulture(), c.kingdom);
                }
            }
            if (r.data != null && r.data.creator_kingdom_id > 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom fk = World.world.kingdoms.get(r.data.creator_kingdom_id);
                if (fk != null && fk.isAlive()) return CK3DynastySystem.GetOrAssignCultureNamingStyle(fk.getCulture(), fk);
            }
            if (r.units != null)
            {
                for (int i = 0; i < r.units.Count; i++)
                {
                    Actor u = r.units[i];
                    if (u != null && u.isAlive() && u.culture != null)
                        return CK3DynastySystem.GetOrAssignCultureNamingStyle(u.culture, u.kingdom);
                }
            }
            return (int)(Hash64(r.id, 13L) % (ulong)CK3DynastySystem.StyleCount);
        }

        private static int ResolveStyleForLanguage(Language l, out Culture sampleCulture)
        {
            sampleCulture = null;
            if (l == null) return CK3DynastySystem.StyleHuaxia;
            if (l.cities != null)
            {
                for (int i = 0; i < l.cities.Count; i++)
                {
                    City c = l.cities[i];
                    if (c != null && c.isAlive())
                    {
                        sampleCulture = c.getCulture();
                        return CK3DynastySystem.GetOrAssignCultureNamingStyle(sampleCulture, c.kingdom);
                    }
                }
            }
            if (l.kingdoms != null)
            {
                for (int i = 0; i < l.kingdoms.Count; i++)
                {
                    Kingdom k = l.kingdoms[i];
                    if (k != null && k.isAlive())
                    {
                        sampleCulture = k.getCulture();
                        return CK3DynastySystem.GetOrAssignCultureNamingStyle(sampleCulture, k);
                    }
                }
            }
            if (l.data != null && l.data.creator_kingdom_id > 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom fk = World.world.kingdoms.get(l.data.creator_kingdom_id);
                if (fk != null && fk.isAlive())
                {
                    sampleCulture = fk.getCulture();
                    return CK3DynastySystem.GetOrAssignCultureNamingStyle(sampleCulture, fk);
                }
            }
            if (l.units != null)
            {
                for (int i = 0; i < l.units.Count; i++)
                {
                    Actor u = l.units[i];
                    if (u != null && u.isAlive() && u.culture != null)
                    {
                        sampleCulture = u.culture;
                        return CK3DynastySystem.GetOrAssignCultureNamingStyle(sampleCulture, u.kingdom);
                    }
                }
            }
            return (int)(Hash64(l.id, 23L) % (ulong)CK3DynastySystem.StyleCount);
        }

        private static void ResolveReligionTypeForStyle(int style, long seed, out string typeKey, out string typeZh, out string descZh, out string headTitle)
        {
            ulong h = Hash64(seed, style * 17L + 5L);
            switch (style)
            {
                case CK3DynastySystem.StyleHuaxia:
                    if ((h & 1UL) == 0UL)
                    {
                        typeKey = "ances"; typeZh = "礼教祖灵"; descZh = "敬天法祖、制礼作乐，兼重宗法与伦理秩序"; headTitle = "太常祭酒";
                    }
                    else
                    {
                        typeKey = "phil"; typeZh = "哲理道统"; descZh = "清静无为或格物修身，以经典文教化育万民"; headTitle = "大天师";
                    }
                    break;
                case CK3DynastySystem.StyleWestern:
                    typeKey = "mono"; typeZh = "一神教"; descZh = "崇奉唯一至高主宰，教阶严密且具强烈普世传教精神"; headTitle = "教宗";
                    break;
                case CK3DynastySystem.StyleByzantine:
                    typeKey = "mono"; typeZh = "一神教"; descZh = "承袭古圣城正统礼仪，皇权与圣座共治牧民"; headTitle = "普世牧首";
                    break;
                case CK3DynastySystem.StyleMena:
                    typeKey = "mono"; typeZh = "一神教"; descZh = "遵循天启圣典与律法，商路经院遍布东西"; headTitle = "大伊玛目";
                    break;
                case CK3DynastySystem.StyleJapanese:
                    if ((h & 1UL) == 0UL)
                    {
                        typeKey = "ances"; typeZh = "礼教祖灵"; descZh = "敬奉神明与氏族祖灵，山川社稷皆有灵护"; headTitle = "神主大宫司";
                    }
                    else
                    {
                        typeKey = "poly"; typeZh = "多神教"; descZh = "八百万诸神并祀，兼容并包各方神祇与禅道"; headTitle = "大僧正";
                    }
                    break;
                case CK3DynastySystem.StyleSteppe:
                    typeKey = "anim"; typeZh = "自然萨满"; descZh = "崇敬长生天与苍狼白鹿，巫祝沟通天地护佑铁骑"; headTitle = "大萨满";
                    break;
                case CK3DynastySystem.StyleIndian:
                    if ((h & 1UL) == 0UL)
                    {
                        typeKey = "poly"; typeZh = "多神教"; descZh = "三神一体与诸天护法，重轮回因果与祭典仪轨"; headTitle = "大婆罗门";
                    }
                    else
                    {
                        typeKey = "phil"; typeZh = "哲理道统"; descZh = "倡言缘起寂灭与慈悲戒行，书院精舍林立"; headTitle = "大阿阇梨";
                    }
                    break;
                case CK3DynastySystem.StyleSeAsia:
                default:
                    typeKey = "phil"; typeZh = "哲理道统"; descZh = "上座经律与神王礼制融合，佛寺金塔庇佑水乡"; headTitle = "国师大僧王";
                    break;
            }
        }

        private static string[] BuildDefaultDoctrines(int style, string relTypeKey, long seed)
        {
            ulong h = Hash64(seed, 101L);
            string[] d = new string[7];
            if (relTypeKey == "mono")
            {
                d[0] = (h & 1UL) == 0UL ? "预定" : "神谕";
                d[1] = "末日审判";
                d[2] = style == CK3DynastySystem.StyleMena ? "唯读圣语" : "封经";
                d[3] = style == CK3DynastySystem.StyleMena ? "朝圣" : (style == CK3DynastySystem.StyleByzantine ? "圣像艺术" : "祈祷");
                d[4] = (h & 2UL) == 0UL ? "传教热忱" : (style == CK3DynastySystem.StyleMena ? "异教税" : "护教");
                d[5] = style == CK3DynastySystem.StyleWestern ? "教权至上" : (style == CK3DynastySystem.StyleMena ? "政教合一" : "神授君权");
                d[6] = style == CK3DynastySystem.StyleMena ? "什一税" : "教阶制";
            }
            else if (relTypeKey == "ances")
            {
                d[0] = "天命";
                d[1] = "祖灵";
                d[2] = "译经";
                d[3] = "礼乐教化";
                d[4] = "宽容共存";
                d[5] = "神授君权";
                d[6] = "神职世袭";
            }
            else if (relTypeKey == "phil")
            {
                d[0] = style == CK3DynastySystem.StyleHuaxia ? "自然之道" : "宇宙循环";
                d[1] = style == CK3DynastySystem.StyleHuaxia ? "祖灵" : "轮回";
                d[2] = "译经";
                d[3] = (h & 1UL) == 0UL ? "冥想" : "行善济世";
                d[4] = (h & 2UL) == 0UL ? "和平主义" : "宽容共存";
                d[5] = "政教分离";
                d[6] = "会众自治";
            }
            else if (relTypeKey == "anim")
            {
                d[0] = "自然之道";
                d[1] = "祖灵";
                d[2] = "口传";
                d[3] = "牲祭";
                d[4] = "宽容共存";
                d[5] = "政教分离";
                d[6] = "萨满";
            }
            else // poly
            {
                d[0] = "宇宙循环";
                d[1] = (h & 1UL) == 0UL ? "轮回" : "冥界";
                d[2] = "口传";
                d[3] = "牲祭";
                d[4] = "宽容共存";
                d[5] = "神授君权";
                d[6] = "神职世袭";
            }
            return d;
        }

        private static string[] BuildDefaultRules(int style, string relTypeKey, long seed)
        {
            string[] r = new string[7];
            r[0] = style == CK3DynastySystem.StyleMena ? "一夫多妻"
                 : (style == CK3DynastySystem.StyleHuaxia || style == CK3DynastySystem.StyleJapanese ? "纳妾制" : "一夫一妻");
            r[1] = relTypeKey == "mono" ? "教廷准许" : (style == CK3DynastySystem.StyleHuaxia ? "七出休妻" : "合意和离");
            r[2] = style == CK3DynastySystem.StyleWestern ? "神职独身"
                 : (style == CK3DynastySystem.StyleHuaxia ? "科举任官" : (relTypeKey == "ances" ? "世袭祭司" : "允许娶妻"));
            r[3] = (style == CK3DynastySystem.StyleSteppe || style == CK3DynastySystem.StyleSeAsia) ? "男女平等" : "男主外女主内";
            r[4] = style == CK3DynastySystem.StyleHuaxia ? "同姓不婚" : (style == CK3DynastySystem.StyleMena ? "表亲可婚" : "禁绝近亲");
            r[5] = style == CK3DynastySystem.StyleMena ? "斋月禁食"
                 : (style == CK3DynastySystem.StyleIndian ? "素食净口" : "无特别戒律");
            r[6] = relTypeKey == "mono" ? "积极宣教"
                 : (relTypeKey == "phil" ? "典籍教化" : (style == CK3DynastySystem.StyleMena ? "随商路远播" : "唯限本族"));
            return r;
        }

        private static void RecalcReligionScores(WanguoReligionRecord rec)
        {
            if (rec == null || rec.Doctrines == null || rec.Rules == null) return;
            int tol = 50;
            int zeal = 50;

            string att = rec.Doctrines.Length > 4 ? rec.Doctrines[4] : string.Empty;
            if (att == "宽容共存") { tol += 32; zeal -= 16; }
            else if (att == "和平主义") { tol += 28; zeal -= 22; }
            else if (att == "异教税") { tol += 14; zeal -= 4; }
            else if (att == "护教") { tol -= 10; zeal += 16; }
            else if (att == "传教热忱") { tol -= 12; zeal += 24; }
            else if (att == "圣战") { tol -= 30; zeal += 36; }
            else if (att == "异端审判") { tol -= 34; zeal += 32; }

            string pol = rec.Doctrines.Length > 5 ? rec.Doctrines[5] : string.Empty;
            if (pol == "政教分离") { tol += 12; zeal -= 8; }
            else if (pol == "教权至上" || pol == "政教合一") { tol -= 8; zeal += 12; }

            string spr = rec.Rules.Length > 6 ? rec.Rules[6] : string.Empty;
            if (spr == "积极宣教") zeal += 12;
            else if (spr == "随商路远播") tol += 8;
            else if (spr == "典籍教化") tol += 6;

            rec.ToleranceScore = Mathf.Clamp(tol, 5, 100);
            rec.ZealScore = Mathf.Clamp(zeal, 5, 100);
        }

        private static void RefreshReligionHeadAndHolyCity(Religion r, WanguoReligionRecord rec, int curYear, bool logSuccession)
        {
            if (r == null || rec == null || World.world == null) return;

            // 1. Holy city: creator city if alive, else largest follower city
            City holy = (rec.HolyCityId > 0L && World.world.cities != null) ? World.world.cities.get(rec.HolyCityId) : null;
            if (holy == null || holy.isRekt() || holy.data == null || !holy.isAlive() || !LiveRealm(holy.kingdom))
            {
                City best = null;
                int bestPop = -1;
                if (r.cities != null)
                {
                    for (int i = 0; i < r.cities.Count; i++)
                    {
                        City c = r.cities[i];
                        if (c != null && c.data != null && !c.isRekt() && c.isAlive() && LiveRealm(c.kingdom) &&
                            World.world.cities != null && World.world.cities.get(c.id) == c &&
                            c.getReligion() == r && c.getPopulationPeople() > bestPop)
                        {
                            bestPop = c.getPopulationPeople();
                            best = c;
                        }
                    }
                }
                holy = best;
                rec.HolyCityId = best != null ? best.id : 0L;
                rec.HolyCityName = best != null ? best.name ?? string.Empty : string.Empty;
            }
            else
            {
                rec.HolyCityName = holy.name ?? rec.HolyCityName;
            }

            // 2. See Realm (controlling kingdom of holy city or strongest follower kingdom)
            Kingdom seeK = (holy != null && holy.isAlive() && holy.kingdom != null && !holy.kingdom.isRekt() && holy.kingdom.isAlive() && holy.kingdom.isCiv())
                ? holy.kingdom : null;
            if (seeK == null && r.kingdoms != null)
            {
                int bestP = -1;
                for (int i = 0; i < r.kingdoms.Count; i++)
                {
                    Kingdom k = r.kingdoms[i];
                    if (LiveRealm(k) && k.getReligion() == r && k.getPopulationTotal() > bestP)
                    {
                        bestP = k.getPopulationTotal();
                        seeK = k;
                    }
                }
            }
            rec.SeeRealmId = seeK != null ? seeK.id : 0L;
            rec.SeeRealmName = seeK != null ? seeK.name ?? string.Empty : string.Empty;

            // 3. Religious Head (live actor: keep current if alive, else elect wise elder / leader / king in See)
            Actor curHead = CK3DynastySystem.TryFindLiveActor(rec.HeadActorId);
            if (EligibleHead(curHead, r))
            {
                rec.HeadName = curHead.getName() ?? rec.HeadName;
                return;
            }

            Actor elected = null;
            if (holy != null && holy.isAlive() && EligibleHead(holy.leader, r) && holy.leader.city == holy && !holy.leader.isKing())
            {
                elected = holy.leader;
            }
            if (elected == null && r.units != null && r.units.Count > 0)
            {
                int bestScore = -1;
                int limit = r.units.Count;
                // Sample up to 80, extending the search only when no eligible adult was found.
                for (int i = 0; i < limit && (i < 80 || elected == null); i++)
                {
                    Actor u = r.units[i];
                    if (!EligibleHead(u, r)) continue;
                    int sc = u.intelligence * 3 + u.diplomacy * 2 + (u.hasTrait("wise") ? 30 : 0) + Math.Min(40, u.getAge() / 2);
                    if (u.isCityLeader()) sc += 15;
                    if (sc > bestScore) { bestScore = sc; elected = u; }
                }
            }
            if (elected == null && seeK != null && seeK.hasKing() && EligibleHead(seeK.king, r))
            {
                elected = seeK.king;
            }

            if (elected != null)
            {
                bool hadPrev = rec.HeadActorId > 0L && rec.HeadActorId != elected.id;
                rec.HeadActorId = elected.id;
                rec.HeadName = elected.getName() ?? string.Empty;
                if (logSuccession && hadPrev)
                {
                    AddMetaEvent(rec.Events, curYear, "继任",
                        string.Format("{0} 继任【{1}】{2}，主持圣座教务。", rec.HeadName, rec.Name, rec.HeadTitleZh),
                        rec.SeeRealmId);
                }
            }
            else
            {
                rec.HeadActorId = 0L;
                rec.HeadName = string.Empty;
            }
        }

        private static bool EligibleHead(Actor actor, Religion faith)
        {
            return actor != null && actor.data != null && !actor.isRekt() && actor.isAlive() &&
                actor.isAdult() && actor.religion == faith && World.world != null && World.world.units != null &&
                World.world.units.get(actor.id) == actor;
        }

        // A language keeps its grammar when borrowing a different writing system.
        internal static int ScriptStyle(WanguoLanguageRecord rec)
        {
            if (rec == null) return 0;
            if (!string.IsNullOrEmpty(rec.ScriptName))
            {
                for (int i = 0; i < NativeScripts.Length; i++)
                    if (rec.ScriptName == NativeScripts[i].Name ||
                        rec.ScriptName.EndsWith(ReformedScriptNames[i], StringComparison.Ordinal))
                        return i;
            }
            return Mathf.Clamp(rec.NamingStyle, 0, NativeScripts.Length - 1);
        }

        internal static int ComputeLanguageLiteracy(Language l, WanguoLanguageRecord rec)
        {
            int baseLit = NativeScripts[ScriptStyle(rec)].BaseLiteracy;
            int books = l != null ? Math.Max(l.countWrittenBooks(), l.data != null ? l.data.books_written : 0) : 0;
            int cities = (l != null && l.cities != null) ? l.cities.Count : 0;
            int bonus = Math.Min(28, books * 3) + Math.Min(12, cities * 2) + rec.ReformCount * 11;
            bonus += CK3ScriptWorkshop.LiteracyBonus(rec.LanguageId);
            return Mathf.Clamp(baseLit + bonus, 15, 98);
        }

        private static void RefreshLinguaFrancaRanks()
        {
            if (World.world == null || World.world.languages == null || World.world.languages.list == null) return;
            List<KeyValuePair<WanguoLanguageRecord, int>> ranked = new List<KeyValuePair<WanguoLanguageRecord, int>>(Languages.Count);
            List<Language> list = World.world.languages.list;
            for (int i = 0; i < list.Count; i++)
            {
                Language l = list[i];
                if (l == null || !l.isAlive()) continue;
                WanguoLanguageRecord rec;
                if (!Languages.TryGetValue(l.id, out rec) || rec == null) continue;
                int score = (l.units != null ? l.units.Count : 0)
                          + (l.cities != null ? l.cities.Count * 25 : 0)
                          + (l.kingdoms != null ? l.kingdoms.Count * 60 : 0)
                          + l.countWrittenBooks() * 15;
                ranked.Add(new KeyValuePair<WanguoLanguageRecord, int>(rec, score));
            }
            ranked.Sort(delegate (KeyValuePair<WanguoLanguageRecord, int> a, KeyValuePair<WanguoLanguageRecord, int> b)
            {
                int byScore = b.Value.CompareTo(a.Value);
                return byScore != 0 ? byScore : a.Key.LanguageId.CompareTo(b.Key.LanguageId);
            });
            for (int i = 0; i < ranked.Count; i++)
            {
                ranked[i].Key.LinguaFrancaRank = i + 1;
            }
        }

        private static void SyncCultureRecordLive(Culture c, WanguoCultureRecord rec)
        {
            if (c == null || rec == null) return;
            int style = CK3DynastySystem.GetOrAssignCultureNamingStyle(c, null);
            int s = Mathf.Clamp(style, 0, CK3DynastySystem.StyleCount - 1);
            rec.Name = c.name ?? rec.Name;
            rec.NamingStyle = s;
            rec.CivSphereZh = CK3DynastySystem.GetNamingStyleLabelZh(s);
            rec.CultureCircleZh = CK3DynastySystem.GetCultureCircleName(s);
            rec.EthnicityName = CK3DynastySystem.GetOrAssignEthnicityName(c, null);
            if (rec.Traditions == null || rec.Traditions.Length != 3)
                rec.Traditions = BuildDefaultTraditionsForStyle(s);
            rec.EthosIdx = Mathf.Clamp(rec.EthosIdx, 0, CultureEthosNamesZh.Length - 1);
            if (string.IsNullOrEmpty(rec.EthosZh))
                rec.EthosZh = GetCultureEthosNameZh(rec.EthosIdx) + " · " + CultureEthosPool[s];
            rec.GovTendencyZh = CultureGovTendencyPool[s];
            rec.NamingSampleZh = CultureNamingSamplePool[s];

            // A culture's first city need not speak its most widely used
            // language. Count residents, including minorities in other towns,
            // and use the same result for the overview, script and literacy.
            SurveyResidents(c, rec);
            Language primary = rec.PrimaryLanguageId > 0 ? World.world.languages.get(rec.PrimaryLanguageId) : null;
            WanguoLanguageRecord writing = primary != null ? GetOrCreateLanguage(primary) : null;
            rec.PrimaryScriptZh = writing != null ? writing.ScriptName : NativeScripts[s].Name;
            rec.LiteracyPct = writing != null ? writing.LiteracyPct : NativeScripts[s].BaseLiteracy;
            rec.LiteracyPct = ComputeCultureLiteracy(c, rec);
        }

        private static void SurveyResidents(Culture c, WanguoCultureRecord rec)
        {
            rec.Residents = rec.LocalMembers = rec.AssimilationPct = 0;
            rec.PrimaryLanguageId = 0;
            if (c.cities == null || World.world == null || World.world.cities == null || World.world.units == null) return;
            var languages = new Dictionary<long, int>(4);
            int most = 0;
            for (int i = 0; i < c.cities.Count; i++)
            {
                City town = c.cities[i];
                if (town == null || town.data == null || !town.isAlive() || town.isRekt() || town.units == null ||
                    town.getCulture() != c || World.world.cities.get(town.id) != town) continue;
                for (int j = 0; j < town.units.Count; j++)
                {
                    Actor person = town.units[j];
                    if (person == null || person.data == null || person.asset == null || person.city != town ||
                        person.kingdom != town.kingdom || !person.isAlive() || person.isRekt() || !person.isSapient() ||
                        World.world.units.get(person.id) != person) continue;
                    rec.Residents++;
                    if (person.culture == c) rec.LocalMembers++;
                    Language lang = person.language;
                    if (lang == null || lang.data == null || !lang.isAlive() || lang.isRekt() ||
                        World.world.languages == null || World.world.languages.get(lang.id) != lang) continue;
                    int count;
                    languages.TryGetValue(lang.id, out count);
                    languages[lang.id] = ++count;
                    if (count > most || (count == most && lang.id < rec.PrimaryLanguageId))
                    {
                        most = count;
                        rec.PrimaryLanguageId = lang.id;
                    }
                }
            }
            if (rec.Residents > 0)
                rec.AssimilationPct = Mathf.RoundToInt(100f * rec.LocalMembers / rec.Residents);
        }

        internal static void AddMetaEvent(List<WanguoMetaEvent> list, int year, string kind, string summary, long relId)
        {
            if (list == null) return;
            list.Add(new WanguoMetaEvent
            {
                Year = year,
                Kind = kind ?? string.Empty,
                SummaryZh = summary ?? string.Empty,
                RelatedId = relId
            });
            if (list.Count > MaxSavedEventsPerEntry) list.RemoveAt(0);
        }

        private static void AppendEventsLines(StringBuilder sb, string tag, long ownerId, List<WanguoMetaEvent> evs)
        {
            if (evs == null || evs.Count == 0) return;
            int st = Math.Max(0, evs.Count - MaxSavedEventsPerEntry);
            for (int i = st; i < evs.Count; i++)
            {
                WanguoMetaEvent e = evs[i];
                if (e == null) continue;
                sb.Append(tag).Append('|').Append(ownerId)
                  .Append('|').Append(e.Year)
                  .Append('|').Append(CK3MetaArchive.Escape(e.Kind))
                  .Append('|').Append(CK3MetaArchive.Escape(e.SummaryZh))
                  .Append('|').Append(e.RelatedId)
                  .Append('\n');
            }
        }

        private static string JoinSubArray(string[] arr)
        {
            if (arr == null || arr.Length == 0) return string.Empty;
            StringBuilder sb = new StringBuilder(64);
            for (int i = 0; i < arr.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(CK3MetaArchive.Escape(arr[i]).Replace(",", " "));
            }
            return sb.ToString();
        }

        private static string[] SplitFixedArray(string raw, int len, string[][] defaults)
        {
            string[] res = new string[len];
            string[] parts = !string.IsNullOrEmpty(raw) ? raw.Split(',') : null;
            for (int i = 0; i < len; i++)
            {
                if (parts != null && i < parts.Length && !string.IsNullOrEmpty(parts[i]))
                    res[i] = parts[i];
                else
                    res[i] = defaults[i][0];
            }
            return res;
        }

        private static int CompareKingdomsByPopDesc(Kingdom a, Kingdom b)
        {
            if (a == null && b == null) return 0;
            if (a == null) return 1;
            if (b == null) return -1;
            return b.getPopulationTotal().CompareTo(a.getPopulationTotal());
        }

        private static bool IsMismatchedHuaxiaReligionName(string name, int style)
        {
            if (style == CK3DynastySystem.StyleHuaxia || string.IsNullOrEmpty(name)) return false;
            string[] hx = ReligionNamePools[CK3DynastySystem.StyleHuaxia];
            for (int i = 0; i < hx.Length; i++)
            {
                if (name.IndexOf(hx[i], StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        private static bool IsMismatchedHuaxiaLanguageName(string name, int style)
        {
            if (style == CK3DynastySystem.StyleHuaxia || string.IsNullOrEmpty(name)) return false;
            string[] hx = LanguageNamePools[CK3DynastySystem.StyleHuaxia];
            for (int i = 0; i < hx.Length; i++)
            {
                if (name.IndexOf(hx[i], StringComparison.Ordinal) >= 0) return true;
            }
            if (name.EndsWith("雅言", StringComparison.Ordinal) && style != CK3DynastySystem.StyleJapanese && style != CK3DynastySystem.StyleSeAsia)
                return true;
            return false;
        }

        private static bool IsAsciiOnly(string s)
        {
            if (string.IsNullOrEmpty(s)) return true;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] >= 0x2E80) return false;
            }
            return true;
        }

        private static ulong Hash64(long a, long b)
        {
            unchecked
            {
                ulong v = (ulong)(a * 2654435761L) ^ ((ulong)b * 2246822519UL) ^ 0x9E3779B97F4A7C15UL;
                v ^= v >> 33;
                v *= 0xff51afd7ed558ccdUL;
                v ^= v >> 33;
                return v;
            }
        }

        private static int ParseInt(string s, int defVal)
        {
            int v;
            return int.TryParse(s, out v) ? v : defVal;
        }

        private static long ParseLong(string s, long defVal)
        {
            long v;
            return long.TryParse(s, out v) ? v : defVal;
        }
    }
}

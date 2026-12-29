using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace CK3TabletopMod
{
    public sealed class DynastyMemberRecord
    {
        public long ActorId;
        public long HouseId;
        public string Name = string.Empty;
        public long ParentActorId = -1L;
        public int Generation;
        public bool IsFemale;
        public bool IsDead;
        public int BirthYear;
        public int DeathYear;
        public int FinalAge;
        public string DeathCauseZh = string.Empty;
        public int Kills;
        public int RoleFlags;
        public long RealmId = -1L;
        public string RealmName = string.Empty;
        public int ReignFromYear;
        public int ReignToYear;

        // Persistent visual fingerprint so dead & reloaded characters restore 1:1 grayscale pixel portraits
        public string AssetId = "human";
        public int HeadId = -1;
        public int PhenotypeIdx;
        public int PhenotypeShade;
        public string ColorHex = "C8B080";

        // Spouse tracking (optional fields appended at end for backwards-compatible .wbox saves)
        public long SpouseActorId = -1L;
        public string SpouseName = string.Empty;
    }

    public sealed class DynastyRealmTenure
    {
        public long RealmId;
        public string RealmName = string.Empty;
        public int FromYear;
        public int ToYear;
        public int MaxTier;
        public int PeakCities;
    }

    public sealed class DynastyMarriageRecord
    {
        public int Year;
        public long OtherHouseId;
        public string OtherHouseName = string.Empty;
        public string SummaryZh = string.Empty;
    }

    public sealed class DynastyEventRecord
    {
        public int Year;
        public string Kind = string.Empty;
        public string SummaryZh = string.Empty;
        public long RelatedRealmId = -1L;
    }

    public sealed class DynastyHouseRecord
    {
        public long HouseId;
        public string Name = string.Empty;
        public string Surname = string.Empty;
        public string MottoZh = string.Empty;
        public int NamingStyle;
        public long CultureId = -1L;
        public string CultureName = string.Empty;
        public string ColorHex = "C8A85A";
        public int FoundedYear;
        public int ExtinctYear;
        public bool IsAlive = true;
        public bool IsRoyal;
        public int Renown;
        public long FounderActorId = -1L;
        public string FounderName = string.Empty;
        public long HeadActorId = -1L;
        public int AliveMemberCount;
        public int TotalRecordedMembers;
        public long CurrentRealmId = -1L;
        public string CurrentRealmName = string.Empty;

        public List<DynastyRealmTenure> RuledRealms = new List<DynastyRealmTenure>(4);
        public List<DynastyMemberRecord> Members = new List<DynastyMemberRecord>(16);
        public List<DynastyMarriageRecord> Marriages = new List<DynastyMarriageRecord>(4);
        public List<DynastyEventRecord> Events = new List<DynastyEventRecord>(8);
    }

    public sealed class EthnicityLegendEntry
    {
        public long CultureId;
        public string Name = string.Empty;
        public int Style;
        public Color32 Color;
        public int Pop;
        public float WorldShare;
    }

    public sealed class CultureSphereLegendEntry
    {
        public long KeyId;
        public string Name = string.Empty;
        public int Style;
        public Color32 Color;
        public int Cities;
        public int Pop;
        public float WorldShare;
    }

    /// <summary>
    /// Wanguo-style Dynasty / Noble House System + 1:1 Cultural Naming Replacement + Persistent .wbox Archive.
    /// - Maps every WorldBox Culture 1:1 to one of 8 classical cultural naming styles (persisted in culture.data["ck3_naming_style"]).
    /// - Replaces vanilla gibberish Unit / Clan / Family / Culture names via Harmony prefix on NameGenerator.generateName.
    /// - Tracks full generational trees, monarch reigns, visual appearance fingerprints (for dead/reloaded grayscale portraits),
    ///   cross-house marriages, renown tiers, and extinct houses forever in map_stats.custom_data["ck3_dynasty_v1"].
    /// </summary>
    public static class CK3DynastySystem
    {
        // Role bitmask constants
        public const int RoleKing = 1;
        public const int RoleLeader = 2;
        public const int RoleWarrior = 4;
        public const int RoleWise = 8;
        public const int RoleChief = 16;
        public const int RoleFounder = 32;

        // 8 Cultural Naming Styles
        public const int StyleHuaxia = 0;
        public const int StyleWestern = 1;
        public const int StyleByzantine = 2;
        public const int StyleMena = 3;
        public const int StyleJapanese = 4;
        public const int StyleSteppe = 5;
        public const int StyleIndian = 6;
        public const int StyleSeAsia = 7;
        public const int StyleCount = 8;

        private const string KeyCultureStyle = "ck3_naming_style";
        private const string KeyCultureEthnicity = "ck3_eth_name";
        private const string KeyDynastyMapStats = "ck3_dynasty_v1";
        private const int MaxSavedHouses = 160;
        private const int MaxSavedMembersPerHouse = 48;
        private const int MaxSavedEventsPerHouse = 20;
        private const int MaxSavedMarriagesPerHouse = 16;
        private const int MaxSavedRealmsPerHouse = 16;

        public static int StateVersion { get; private set; }

        private sealed class CityEthCacheEntry
        {
            public float Timestamp;
            public long DomCultureId;
            public string DomEthName;
            public int DomStyle;
            public float DomShare;
            public string BreakdownZh;
        }

        private static readonly Dictionary<long, DynastyHouseRecord> HousesById = new Dictionary<long, DynastyHouseRecord>(128);
        private static readonly Dictionary<long, DynastyMemberRecord> MembersByActorId = new Dictionary<long, DynastyMemberRecord>(512);
        // House and archive reservations may legitimately exceed the history
        // allowance. Remember the excess so a stable year is a count check only.
        private sealed class CultureCache
        {
            internal readonly Dictionary<long, int> Styles = new Dictionary<long, int>(32);
            internal readonly Dictionary<long, string> Ethnicities = new Dictionary<long, string>(32);
            internal readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal readonly HashSet<string> EthnicNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            internal bool PendingNames;
            internal int RowAllowance = CK3MetaArchive.HistoryLimit;
            internal int NameAllowance = CK3MetaArchive.HistoryLimit;

            internal void Reserve(string culture, string ethnicity)
            {
                if (!string.IsNullOrEmpty(culture)) Names.Add(culture);
                if (!string.IsNullOrEmpty(ethnicity)) EthnicNames.Add(ethnicity);
            }
        }

        private static CultureCache _culture = new CultureCache();
        private static Dictionary<long, int> CultureStyleCache => _culture.Styles;
        private static Dictionary<long, string> CultureEthCache => _culture.Ethnicities;
        private static HashSet<string> UsedCultureNames => _culture.Names;
        private static HashSet<string> UsedEthNames => _culture.EthnicNames;
        private static readonly Dictionary<long, CityEthCacheEntry> CityEthCache = new Dictionary<long, CityEthCacheEntry>(128);
        private static readonly Dictionary<long, int> CityEthCountScratch = new Dictionary<long, int>(16);
        private static readonly List<KeyValuePair<long, int>> CityEthSortScratch = new List<KeyValuePair<long, int>>(16);
        private static readonly HashSet<string> UsedHouseNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> UsedCityNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> UsedKingdomNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<long> SeenMarriagePairs = new HashSet<long>();
        private static readonly Dictionary<long, int> PendingCultureStyleBySeed = new Dictionary<long, int>(32);
        private static readonly Dictionary<long, int> PendingCultureStyleByActor = new Dictionary<long, int>(32);
        private static HashSet<string> _huaxiaExclusiveNames;

        private static MapStats _loadedMap;
        private static bool _worldSynced;

        // =====================================================================
        // Cultural Name Pools (8 Civilizations)
        // =====================================================================

        private static readonly string[] StyleLabelsZh =
        {
            "华夏", "西欧", "拜占庭", "大食", "东瀛", "草原", "天竺", "交南"
        };

        private static readonly string[][] CultureNamePools =
        {
            // 0 华夏
            new[] { "华夏礼乐", "关陇风俗", "吴越文风", "齐鲁儒风", "荆楚辞韵", "巴蜀天府", "燕赵侠风", "河洛中州",
                    "岭南百越", "陇右边风", "江淮清韵", "闽海儒商", "三晋古风", "江东士风", "幽燕古俗", "中原正统" },
            // 1 西欧
            new[] { "法兰克传统", "莱茵法典", "不列颠骑士", "诺曼征伐", "伦巴第商俗", "卡斯蒂利亚", "勃艮第宫廷", "萨克森古俗",
                    "阿基坦游吟", "奥地利皇风", "维京海风", "伊比利亚", "波西米亚", "低地行会", "苏格兰高地", "威尼斯海商" },
            // 2 拜占庭
            new[] { "东罗马希风", "君士坦丁礼法", "安纳托利亚", "色雷斯军区", "罗斯公国", "基辅东正", "瓦兰吉卫风", "雅典古典",
                    "马其顿皇风", "保加利亚", "塞尔维亚", "格鲁吉亚", "亚美尼亚", "黑海商统", "爱琴海风", "特拉比松" },
            // 3 大食
            new[] { "大食圣训", "波斯萨珊", "呼罗珊文风", "巴格达智慧", "叙利亚古俗", "埃及尼罗", "马格里布", "安达卢斯",
                    "阿拉伯游商", "塞尔柱武风", "花剌子模", "黎凡特商风", "两河古风", "希贾兹风俗", "河中绿洲", "大马士革" },
            // 4 东瀛
            new[] { "大和和风", "平安公卿", "镰仓武士", "京畿雅乐", "关东坂东", "畿内茶道", "陆奥边风", "筑紫海风",
                    "越后兵法", "甲斐山林", "尾张织风", "萨摩隼人", "出云古俗", "近江商道", "长州志士", "东海道风" },
            // 5 草原
            new[] { "突厥穹庐", "蒙古长生", "契丹行帐", "女真白山", "鲜卑拓跋", "回鹘绿洲", "柔然铁骑", "匈奴单于",
                    "钦察草原", "党项西夏", "吐谷浑风", "乌孙天马", "喀喇汗风", "察合台风", "帖木儿风", "漠北狼旗" },
            // 6 天竺
            new[] { "恒河梵风", "孔雀王道", "笈多古典", "朱罗海商", "拉其普特", "德干高原", "孟加拉文风", "旁遮普武风",
                    "迦湿弥罗", "古吉拉特", "摩揭陀古风", "戒日王风", "维查耶那", "帕拉佛韵", "马拉塔风", "信德商风" },
            // 7 交南
            new[] { "吴哥高棉", "大越升龙", "占婆海风", "暹罗佛国", "蒲甘古风", "真腊水乡", "三佛齐海", "满者伯夷",
                    "南诏大理", "澜沧象兵", "马六甲商", "苏门答腊", "爪哇宫廷", "安南儒风", "湄公河韵", "白象王风" }
        };

        private static readonly string[][] SurnamePools =
        {
            // 0 华夏
            new[] { "李", "赵", "刘", "朱", "司马", "曹", "孙", "杨", "宇文", "陈", "萧", "高", "周", "王", "谢", "崔",
                    "卢", "郑", "韦", "杜", "裴", "韩", "魏", "秦", "宋", "唐", "孟", "苏", "陆", "顾", "沈", "范",
                    "诸葛", "欧阳", "慕容", "独孤", "长孙", "皇甫", "夏侯", "公孙" },
            // 1 西欧
            new[] { "霍亨索伦", "哈布斯堡", "卡佩", "金雀花", "瓦卢瓦", "波旁", "美第奇", "诺曼底", "都铎", "斯图亚特",
                    "卢森堡", "维特尔斯巴赫", "斯福尔扎", "勃艮第", "兰开斯特", "约克", "安茹", "奥尔良", "洛林", "萨伏依",
                    "布拉干萨", "霍亨斯陶芬", "韦尔夫", "萨利安", "奥托", "加洛林", "墨洛温", "韦塞克斯", "香槟", "佛兰德",
                    "纳瓦拉", "阿拉贡" },
            // 2 拜占庭
            new[] { "科穆宁", "巴列奥略", "杜卡斯", "马其顿", "留里克", "罗曼诺夫", "安格洛斯", "拉斯卡里斯", "坎塔库泽诺斯", "福卡斯",
                    "齐米斯凯斯", "伊苏里亚", "希拉克略", "查士丁尼", "瓦塔泽斯", "莫诺马霍斯", "阿森", "内马尼亚", "巴格拉季昂", "戈杜诺夫",
                    "奥博连斯基", "迪奥根尼斯", "阿尔吉罗斯", "梅利塞诺斯", "帕拉奥洛", "特尔特", "布兰科维奇", "舒伊斯基" },
            // 3 大食
            new[] { "阿尤布", "阿拔斯", "倭马亚", "萨珊", "塞尔柱", "法蒂玛", "马穆鲁克", "奥斯曼", "萨非", "伽色尼",
                    "萨曼", "白益", "帖木儿", "花剌子模", "赞吉", "伊德里斯", "阿格拉布", "图伦", "纳斯尔", "卡扎尔",
                    "巴尔马克", "塔希尔", "拉苏尔", "齐里", "哈夫斯", "马林", "古尔", "哈桑" },
            // 4 东瀛
            new[] { "织田", "丰臣", "德川", "源", "平", "藤原", "武田", "上杉", "毛利", "岛津", "伊达", "北条",
                    "足利", "今川", "浅井", "朝仓", "明智", "黑田", "真田", "长宗我部", "细川", "大友", "龙造寺", "尼子",
                    "最上", "佐竹", "前田", "立花", "橘", "菅原", "大江", "三好", "井伊", "本多" },
            // 5 草原
            new[] { "孛儿只斤", "阿史那", "耶律", "完颜", "爱新觉罗", "拓跋", "嵬名", "呼延", "挛鞮", "察合台",
                    "术赤", "窝阔台", "拖雷", "巴鲁剌思", "弘吉剌", "克烈", "乃蛮", "札只剌", "贺兰", "斛律",
                    "契苾", "仆固", "阿跌", "葛逻禄", "回鹘", "兀良哈", "准噶尔", "土尔扈特" },
            // 6 天竺
            new[] { "孔雀", "笈多", "朱罗", "帕拉", "拉其普特", "莫卧儿", "马拉塔", "帕拉瓦", "遮娄其", "罗湿陀罗",
                    "普拉蒂哈拉", "森纳", "潘迪亚", "哲罗", "贵霜", "索兰基", "乔汉", "拉托尔", "西索迪亚", "维查耶",
                    "巴赫曼尼", "雅达瓦", "卡卡提亚", "曷萨拉", "戒日", "伽湿弥罗", "苏尔", "洛迪" },
            // 7 交南
            new[] { "吴哥", "陈越", "李越", "黎越", "阮越", "丁越", "莫越", "阿瑜陀耶", "素可泰", "却克里",
                    "蒲甘", "东吁", "贡榜", "满者伯夷", "三佛齐", "夏连特拉", "占婆", "段氏大理", "蒙氏南诏", "澜沧",
                    "阿瓦", "勃固", "马六甲", "柔佛", "新柯沙里", "谏义里", "吞武里", "郑信" }
        };

        private static readonly string[][] MaleGivenPools =
        {
            // 0 华夏
            new[] { "世民", "玄龄", "子仪", "崇焕", "靖", "岳", "元璋", "匡胤", "邦", "彻", "渊", "隆基", "景略", "去病", "青", "光弼",
                    "存勖", "荣", "文祥", "仁杰", "居正", "延寿", "承乾", "泰", "恪", "瞻基", "佑樘", "伯温", "达", "常遇", "道济", "子龙" },
            // 1 西欧
            new[] { "腓特烈", "查理", "亨利", "爱德华", "理查", "威廉", "路易", "菲利普", "奥托", "康拉德", "鲍德温", "戈弗雷",
                    "罗伯特", "阿方索", "斐迪南", "马克西米利安", "鲁道夫", "西吉斯蒙德", "阿尔布雷希特", "约翰", "斯蒂芬", "罗杰",
                    "雷蒙德", "休", "拉尔夫", "瓦尔特", "利奥波德", "恩斯特", "海因里希", "古斯塔夫", "克洛维", "埃塞尔斯坦" },
            // 2 拜占庭
            new[] { "阿莱克修斯", "君士坦丁", "约翰", "曼努埃尔", "巴西尔", "利奥", "米海尔", "尼基福鲁斯", "狄奥多西", "查士丁尼",
                    "安德洛尼卡", "狄米特里", "伊凡", "弗拉基米尔", "雅罗斯拉夫", "亚历山大", "奥列格", "伊戈尔", "斯维亚托斯拉夫",
                    "格奥尔基", "伊萨克", "罗曼努斯", "塞奥多罗斯", "斯蒂芬", "贝利撒留", "纳尔西斯" },
            // 3 大食
            new[] { "萨拉丁", "哈伦", "马蒙", "曼苏尔", "阿卜杜拉", "奥马尔", "阿里", "哈桑", "侯赛因", "苏莱曼", "穆拉德", "巴耶济德",
                    "穆罕默德", "伊斯梅尔", "阿拔斯", "库思老", "阿尔达希尔", "沙普尔", "马哈茂德", "马利克", "努尔丁", "拜巴尔",
                    "塔里克", "优素福", "卡里姆", "拉希德", "纳赛尔", "法鲁克" },
            // 4 东瀛
            new[] { "信长", "秀吉", "家康", "义经", "赖朝", "尊氏", "信玄", "谦信", "政宗", "元就", "义弘", "氏康",
                    "长政", "光秀", "官兵卫", "幸村", "清盛", "道长", "时宗", "义满", "忠胜", "利家", "康政", "宗茂",
                    "元亲", "辉元", "义久", "胜赖", "景胜", "直江", "半兵卫", "义元" },
            // 5 草原
            new[] { "铁木真", "忽必烈", "拔都", "旭烈兀", "速不台", "哲别", "木华黎", "阿保机", "阿骨打", "努尔哈赤", "皇太极", "冒顿",
                    "颉利", "默啜", "毗伽", "阙特勤", "帖木儿", "兀鲁伯", "巴布尔", "也先", "俺答", "达延", "拓跋珪", "拓跋焘",
                    "德光", "宗弼", "伯颜", "脱脱", "也速该", "合撒儿" },
            // 6 天竺
            new[] { "阿育", "旃陀罗", "沙摩陀罗", "戒日", "罗阇罗阇", "拉金德拉", "普里特维", "阿克巴", "沙贾汗", "希瓦吉",
                    "维克拉玛", "迦腻色伽", "补罗稽舍", "达摩帕拉", "提婆帕拉", "克里希纳", "阿周那", "迦尔纳", "毗湿摩", "悉达多",
                    "罗摩", "拉纳", "普拉塔普", "巴吉拉奥" },
            // 7 交南
            new[] { "阇耶跋摩", "苏耶跋摩", "公蕴", "兴道", "黎利", "阮惠", "部领", "兰甘亨", "乌通", "纳黎萱", "拉玛", "阿奴律陀",
                    "莽应龙", "雍籍牙", "加查马达", "哈延武禄", "罗阁凤", "思平", "法昂", "拜里米苏拉", "太宗", "常杰", "福映", "仁宗" }
        };

        private static readonly string[][] FemaleGivenPools =
        {
            // 0 华夏
            new[] { "清照", "婉儿", "昭君", "兰陵", "太平", "平阳", "木兰", "红玉", "道韫", "文姬", "如是", "玉环",
                    "飞燕", "灵均", "明月", "凝霜", "知微", "锦瑟", "清欢", "若兰", "婉清", "素心", "徽音", "淑慎",
                    "景宁", "嘉宁", "永安", "宣华", "文成", "金城", "玉真", "长宁" },
            // 1 西欧
            new[] { "伊丽莎白", "埃莉诺", "玛蒂尔达", "凯瑟琳", "伊莎贝拉", "玛格丽特", "阿德莱德", "布兰奇", "安妮", "玛丽",
                    "维多利亚", "克里斯蒂娜", "贝阿特丽斯", "康斯坦丝", "乔安娜", "菲利帕", "阿格尼丝", "希尔德加德", "索菲亚",
                    "夏洛特", "海伦娜", "塞西莉亚", "露易丝", "克拉拉" },
            // 2 拜占庭
            new[] { "狄奥多拉", "安娜", "伊琳娜", "佐伊", "欧多西亚", "海伦娜", "索菲亚", "玛丽亚", "奥尔加", "叶卡捷琳娜",
                    "阿纳斯塔西娅", "塔玛拉", "塞奥法诺", "尤弗罗西妮", "卡塔琳娜", "艾琳", "克塞尼亚", "瓦西里萨", "娜塔莉亚", "柳德米拉" },
            // 3 大食
            new[] { "法蒂玛", "阿伊莎", "宰纳布", "玛丽亚姆", "莱拉", "亚斯敏", "索拉雅", "希琳", "帕里", "罗克萨娜",
                    "萨尔玛", "阿米娜", "哈迪贾", "努尔", "萨菲亚", "泽赫拉", "米娜", "达莉娅", "法里达", "纳迪娅" },
            // 4 东瀛
            new[] { "归蝶", "阿市", "宁宁", "茶茶", "江姬", "静御前", "巴御前", "政子", "伽罗奢", "小松姬", "甲斐姬", "訚千代",
                    "直虎", "鹤姬", "初姬", "千姬", "督姬", "松姬", "妙玖", "菊姬", "绫御前", "冬姬", "五德", "雪姬" },
            // 5 草原
            new[] { "孛儿帖", "察必", "昭睿", "满都海", "萧绰", "述律平", "孝庄", "海兰珠", "唆鲁禾帖尼", "脱列哥那",
                    "海迷失", "阔阔真", "帖木伦", "阿兰豁阿", "斡兀立", "朵儿只", "乌云", "其其格", "萨仁", "阿茹娜" },
            // 6 天竺
            new[] { "帕德米尼", "拉克希米", "米拉", "悉多", "德劳帕迪", "沙恭达罗", "阿汉娅", "杜尔加", "伽耶特黎", "因陀罗尼",
                    "普里扬卡", "迪维亚", "安努什卡", "卡维塔", "玛雅", "拉达", "塔拉", "乌玛", "桑迪亚", "尼莎" },
            // 7 交南
            new[] { "征侧", "征贰", "伊兰德维", "因陀罗德维", "素丽瑶泰", "玉欣", "玄珍", "倚兰", "梅花", "金莲",
                    "芳草", "玉兰", "明珠", "莲花", "青莲", "雪梅", "碧玉", "明月", "翠云", "银杏" }
        };

        private static readonly string[][] MottoPools =
        {
            // 0 华夏
            new[] { "忠孝传家，诗书继世", "受命于天，既寿永昌", "以德服人，以武安邦", "慎终追远，明德惟馨", "修身齐家，治国平天下", "鼎定中原，四海归心" },
            // 1 西欧
            new[] { "以剑护冠，以信立约", "荣耀归于骑士与圣徽", "铁血不屈，誓守封疆", "雄狮所指，百城俯首", "高塔永固，世系绵长", "光耀王庭，勇毅无双" },
            // 2 拜占庭
            new[] { "双头鹰翼，庇佑紫袍", "圣城不坠，法统永续", "凭此徽记，战无不胜", "东土皇脉，万邦来朝", "智略与铁甲共守帝冠", "正统长存，光彻君堡" },
            // 3 大食
            new[] { "新月照沙，慧剑定邦", "商路通海，典籍传世", "绿洲长青，弯刀护民", "荣耀生于信念与慷慨", "承袭先贤，光照四方", "星辰引路，威震沙漠" },
            // 4 东瀛
            new[] { "风林火山，不动如山", "天下布武，忠义贯日", "武运长久，家名不坠", "一期一会，以诚立身", "花落知春，剑出定乱", "御旗所向，四海澄平" },
            // 5 草原
            new[] { "长生天佑，苍狼白鹿", "弯弓射雕，铁骑纵横", "金帐所立，万部宾服", "逐水草而兴，挽强弓而胜", "骏马疾风，雄霸大漠", "狼旗不倒，汗统千秋" },
            // 6 天竺
            new[] { "法轮常转，正法护国", "象阵威严，四海咸服", "莲华净土，智勇双全", "日光所照，皆为王土", "承梵天之佑，开盛世之基", "恒河不息，王脉长存" },
            // 7 交南
            new[] { "白象镇国，金塔千秋", "山海相依，商帆络绎", "稻浪连天，佛光护佑", "南疆一统，威德远播", "水国千帆，世系永昌", "竹林清风，武德并重" }
        };

        // =====================================================================
        // Wanguo Cultural City / De Jure / Ethnicity Wordlists & Sphere Colors
        // =====================================================================

        private static readonly Color32[] CultureSphereColors =
        {
            new Color32(196, 54, 48, 255),   // 0 华夏 - 朱红
            new Color32(52, 102, 188, 255),  // 1 西欧 - 皇蓝
            new Color32(138, 66, 168, 255),  // 2 拜占庭 - 帝紫
            new Color32(46, 154, 96, 255),   // 3 大食 - 翠绿
            new Color32(216, 104, 134, 255), // 4 东瀛 - 樱绯
            new Color32(212, 158, 52, 255),  // 5 草原 - 琥珀
            new Color32(224, 122, 42, 255),  // 6 天竺 - 藏红
            new Color32(44, 168, 164, 255)   // 7 交南 - 碧青
        };

        // Wanguo E_P1 + E_P2 (Huaxia cities)
        private static readonly string[] HuaxiaCityP1 =
        {
            "青", "冀", "兖", "徐", "扬", "荆", "豫", "雍", "幽", "并", "凉", "益", "交", "广", "湘", "赣",
            "皖", "汴", "洛", "长", "临", "安", "平", "宁", "永", "建", "兴", "嘉", "定", "武", "昌", "龙",
            "凤", "鹤", "泉", "漳", "潮", "韶", "桂", "柳", "襄", "鄂", "渝", "蓉", "杭", "苏", "徽", "宛",
            "南", "北", "东", "西", "云", "玉", "金", "银", "锦", "清", "明", "顺", "怀", "德", "庆", "泽"
        };
        private static readonly string[] HuaxiaCityP2 =
        {
            "州", "阳", "安", "宁", "平", "城", "川", "原", "陵", "门", "关", "谷", "都", "江", "山", "津", "海", "溪"
        };

        // Wanguo J_P1 + J_P2 (Japanese cities)
        private static readonly string[] JapanCityP1 =
        {
            "长", "高", "大", "小", "松", "山", "川", "冈", "福", "广", "熊", "鹿", "宫", "新", "富", "金",
            "石", "和", "秋", "青", "白", "黑", "北", "南", "千", "八", "伊", "佐", "鸟", "奈", "神", "若",
            "丰", "樱", "杉", "镰", "宇", "久", "吉", "清"
        };
        private static readonly string[] JapanCityP2 =
        {
            "崎", "岛", "冈", "山", "田", "川", "本", "野", "原", "泽", "浦", "津", "滨", "井", "宫", "户",
            "良", "仓", "知", "贺", "根", "城", "谷", "江"
        };

        // Wanguo SYL (Western syllables) + classic European cities
        private static readonly string[] WesternSyl =
        {
            "阿", "尔", "瓦", "伦", "索", "拉", "卡", "斯", "诺", "德", "伊", "布", "塔", "林", "維", "恩",
            "莫", "米", "奥", "特", "兰", "萨", "贝", "格", "洛", "赫", "泽", "纳", "雷", "克", "玛", "欧",
            "菲", "兹", "杜", "法", "希", "珀", "迈", "坦"
        };
        private static readonly string[] WesternCities =
        {
            "阿琛", "美因茨", "科隆", "布鲁日", "里昂", "图卢兹", "米兰", "佛罗伦萨", "威尼斯", "维也纳",
            "布拉格", "约克", "温彻斯特", "巴塞罗那", "托莱多", "马赛", "波尔多", "纽伦堡", "奥格斯堡", "日内瓦",
            "博洛尼亚", "热那亚", "不来梅", "吕贝克", "斯特拉斯堡", "第戎", "鲁昂", "巴黎", "伦敦", "马德里",
            "里斯本", "克拉科夫", "布达佩斯", "安特卫普", "根特", "慕尼黑"
        };

        // Wanguo NO_A + NO_B (Byzantine / Northern cities) + Eastern Roman classics
        private static readonly string[] ByzNorthA =
        {
            "诺夫", "基辅", "乌普", "比尔", "罗斯", "霍尔", "斯塔", "特维", "普斯", "雷克", "奥尔", "瓦尔",
            "维堡", "卑尔", "尼德", "格但", "拉多", "伊尔", "苏兹", "梁赞", "赫尔", "约姆", "哥特", "斯莫",
            "波洛", "切尔", "别洛", "加利", "特隆", "奥登", "罗加", "穆罗"
        };
        private static readonly string[] ByzNorthB =
        {
            "哥罗德", "堡", "港", "斯克", "格勒", "城", "镇", "拉", "尼察", "达尔", "海", "湾"
        };
        private static readonly string[] ByzClassicCities =
        {
            "君士坦丁", "尼西亚", "塞萨洛尼基", "特拉比松", "安条克", "士麦那", "以弗所", "阿德里安",
            "雅典", "科林斯", "锡诺普", "尼科米底亚", "拉文纳", "贝尔格莱德", "索菲亚", "第比利斯",
            "埃里温", "赫尔松", "克里特", "罗德"
        };

        private static readonly string[] MenaCities =
        {
            "巴格达", "大马士革", "开罗", "亚历山大", "麦加", "麦地那", "巴士拉", "摩苏尔", "阿勒颇", "耶路撒冷",
            "伊斯法罕", "设拉子", "大不里士", "撒马尔罕", "布哈拉", "内沙布尔", "梅尔夫", "赫拉特", "科尔多瓦", "格拉纳达",
            "非斯", "马拉喀什", "凯鲁万", "突尼斯", "的黎波里", "亚丁", "马斯喀特", "霍尔木兹", "加兹尼", "巴尔赫",
            "拉伊", "哈马丹", "泰西封", "安曼", "贝鲁特", "苏伊士"
        };

        private static readonly string[] SteppeCities =
        {
            "哈拉和林", "上都", "大都", "和林", "斡难", "怯绿连", "萨莱", "喀山", "阿斯特拉罕", "克里米亚",
            "巴拉沙衮", "喀什噶尔", "叶尔羌", "和阗", "高昌", "别失八里", "碎叶", "怛罗斯", "讹答剌", "乌尔根奇",
            "上京", "中京", "临潢", "会宁", "盛京", "归化", "库伦", "科布多", "呼伦", "伊犁",
            "赤峰", "多伦", "亦力把里", "庭州", "轮台", "龟兹"
        };

        private static readonly string[] IndianCities =
        {
            "华氏城", "德里", "阿格拉", "拉合尔", "木尔坦", "瓦拉纳西", "曲女城", "乌贾因", "建志", "坦焦尔",
            "马杜赖", "毗奢耶那伽罗", "普纳", "苏拉特", "艾哈迈达巴德", "斋浦尔", "乌代布尔", "焦特布尔", "果阿", "卡利卡特",
            "高尔", "达卡", "克久拉霍", "那烂陀", "王舍城", "舍卫城", "秣菟罗", "白沙瓦", "柯枝", "迈索尔",
            "海得拉巴", "比贾布尔", "古尔伯加", "占婆城", "塔克西拉", "巴特那"
        };

        // Wanguo JN_S1 + JN_S2 (SE Asia) + classics
        private static readonly string[] SeAsiaS1 =
        {
            "占", "蒲", "甘", "扶", "真", "婆", "苏", "满", "勃", "林", "哇", "达", "罗", "马", "暹", "骠"
        };
        private static readonly string[] SeAsiaS2 =
        {
            "腊", "南", "婆", "泥", "剌", "兰", "邑", "甸", "沙", "罗", "陀", "加", "迦", "城", "那", "摩"
        };
        private static readonly string[] SeAsiaClassicCities =
        {
            "升龙", "顺化", "嘉定", "会安", "吴哥", "金边", "大城", "素可泰", "清迈", "蒲甘",
            "曼德勒", "勃固", "仰光", "马六甲", "巨港", "满者伯夷", "琅勃拉邦", "万象", "大理", "太和",
            "鄯阐", "美山", "佛逝", "淡马锡", "亚齐", "万丹", "日惹", "谏义里"
        };

        private static readonly string[][] DuchyStemPools =
        {
            // 0 华夏
            new[] { "关中", "河东", "江南", "岭南", "巴蜀", "燕云", "河西", "中原", "江淮", "齐鲁", "荆襄", "幽蓟",
                    "陇右", "淮南", "剑南", "朔方", "吴越", "闽海", "辽东", "湖广", "山南", "河朔", "三晋", "江东" },
            // 1 西欧
            new[] { "勃艮第", "阿基坦", "诺曼底", "巴伐利亚", "萨克森", "士瓦本", "伦巴第", "托斯卡纳", "佛兰德", "布列塔尼",
                    "安茹", "香槟", "奥地利", "波西米亚", "蒂罗尔", "洛林", "普罗旺斯", "威塞克斯", "麦西亚", "诺森布里亚",
                    "加泰罗尼亚", "莱昂", "加利西亚", "勃兰登堡" },
            // 2 拜占庭
            new[] { "色雷斯", "马其顿", "安纳托利亚", "亚美尼亚", "卡帕多西亚", "爱琴海", "伯罗奔尼撒", "诺夫哥罗德", "基辅", "弗拉基米尔",
                    "斯摩棱斯克", "加利奇", "梁赞", "波洛茨克", "特维尔", "瓦良格", "伊庇鲁斯", "帖撒利亚", "本都", "奇里乞亚" },
            // 3 大食
            new[] { "呼罗珊", "河中", "叙利亚", "巴勒斯坦", "埃及", "希贾兹", "也门", "伊拉克", "法尔斯", "阿塞拜疆",
                    "安达卢斯", "马格里布", "突尼斯", "努比亚", "黎凡特", "美索不达米亚", "呼齐斯坦", "克尔曼", "锡斯坦", "阿曼" },
            // 4 东瀛
            new[] { "畿内", "关东", "东海", "北陆", "甲信", "中国道", "四国", "九州", "奥羽", "出羽",
                    "陆奥", "筑紫", "山阳", "山阴", "近江", "尾张", "美浓", "越后", "甲斐", "萨摩" },
            // 5 草原
            new[] { "漠北", "漠南", "河套", "西域", "七河", "钦察", "金帐", "辽西", "松花", "长白",
                    "阿尔泰", "杭爱", "阴山", "天山", "准噶尔", "呼伦贝尔", "额尔齐斯", "楚河", "伊犁", "塔里木" },
            // 6 天竺
            new[] { "摩揭陀", "旁遮普", "拉贾斯坦", "古吉拉特", "孟加拉", "德干", "泰米尔", "克什米尔", "信德", "摩腊婆",
                    "奥里萨", "卡纳塔克", "马拉塔", "阿萨姆", "喀拉拉", "高尔", "比哈尔", "康坎", "迈索尔", "安得拉" },
            // 7 交南
            new[] { "红河", "交趾", "占城", "真腊", "暹罗", "兰纳", "上缅甸", "下缅甸", "马来", "苏门答腊",
                    "爪哇", "婆罗洲", "澜沧", "南诏", "大理", "湄公", "伊洛瓦底", "昭披耶", "巽他", "吕宋" }
        };

        private static readonly string[][] KingdomStemPools =
        {
            // 0 华夏 (Wanguo E_STEM)
            new[] { "夏", "商", "周", "秦", "齐", "楚", "燕", "韩", "赵", "魏", "吴", "越", "宋", "卫", "郑", "鲁",
                    "晋", "蜀", "巴", "陈", "蔡", "曹", "唐", "虞", "梁", "汉", "隋", "辽", "金", "凉", "代", "中山",
                    "明", "元", "清", "殷", "许", "滕", "薛", "随" },
            // 1 西欧
            new[] { "法兰西", "英格兰", "德意志", "卡斯蒂利亚", "阿拉贡", "波兰", "匈牙利", "勃艮第", "伦巴第", "西西里",
                    "那不勒斯", "苏格兰", "爱尔兰", "挪威", "瑞典", "丹麦", "葡萄牙", "波西米亚", "萨克森", "巴伐利亚",
                    "洛塔林吉亚", "阿基坦", "纳瓦拉", "威尼斯" },
            // 2 拜占庭 (Wanguo NO_ST + Eastern Roman)
            new[] { "拜占庭", "希腊", "色雷斯", "尼西亚", "特拉比松", "伊庇鲁斯", "保加利亚", "塞尔维亚", "格鲁吉亚", "亚美尼亚",
                    "罗斯", "瓦良格", "诺夫哥罗德", "基辅", "斯维亚", "哥特", "波洛茨克", "苏兹达尔", "斯摩棱斯克", "加利奇",
                    "梁赞", "特维尔", "芬兰", "伊尔门" },
            // 3 大食
            new[] { "阿拉伯", "波斯", "埃及", "叙利亚", "呼罗珊", "安达卢斯", "摩洛哥", "突尼斯", "也门", "阿曼",
                    "伊拉克", "花剌子模", "塞尔柱", "罗姆", "阿尤布", "萨曼", "伽色尼", "马穆鲁克", "白益", "赞吉" },
            // 4 东瀛 (Wanguo J_STEM)
            new[] { "倭", "扶桑", "大和", "出云", "筑紫", "萨摩", "琉球", "虾夷", "蓬莱", "瀛洲", "日向", "肥前",
                    "肥后", "丰后", "伊予", "土佐", "赞岐", "长门", "周防", "安艺", "备前", "播磨", "摄津", "近江",
                    "美浓", "尾张", "三河", "骏河", "甲斐", "信浓", "越后", "武藏" },
            // 5 草原
            new[] { "突厥", "蒙古", "契丹", "女真", "鲜卑", "回鹘", "柔然", "匈奴", "钦察", "西夏",
                    "吐谷浑", "乌孙", "喀喇汗", "察合台", "帖木儿", "准噶尔", "瓦剌", "鞑靼", "叶尔羌", "克烈", "乃蛮", "金帐" },
            // 6 天竺
            new[] { "孔雀", "笈多", "朱罗", "帕拉", "拉其普特", "莫卧儿", "马拉塔", "帕拉瓦", "遮娄其", "罗湿陀罗",
                    "普拉蒂哈拉", "潘迪亚", "哲罗", "贵霜", "戒日", "维查耶那", "德里", "孟加拉", "古吉拉特", "信德", "克什米尔" },
            // 7 交南
            new[] { "大越", "高棉", "吴哥", "占婆", "暹罗", "素可泰", "大城", "蒲甘", "东吁", "贡榜",
                    "真腊", "扶南", "三佛齐", "满者伯夷", "马六甲", "澜沧", "南诏", "大理", "柔佛", "亚齐" }
        };

        private static readonly string[][] EmpireStemPools =
        {
            new[] { "中华", "大唐", "大汉", "大秦", "大明", "神州", "天朝", "大宋", "大周", "大隋", "九州", "华夏" },
            new[] { "神圣罗马", "法兰克", "不列颠", "西班牙", "日耳曼", "西罗马", "拉丁", "哈布斯堡", "北欧", "欧罗巴" },
            new[] { "东罗马", "拜占庭", "全罗斯", "瓦良格", "斯拉夫", "黑海", "新罗马", "君士坦丁", "马其顿", "加尔达" },
            new[] { "哈里发", "大食", "萨珊波斯", "奥斯曼", "阿拉伯", "阿拔斯", "帖木儿", "马穆鲁克", "塞尔柱", "安达卢斯" },
            new[] { "大日本", "扶桑", "八洲", "苇原", "大和", "皇国", "东瀛", "日出", "丰苇原", "瀛洲" },
            new[] { "大蒙古", "突厥汗", "大辽", "大金", "大元", "苍狼", "金帐", "大漠", "长生", "可汗" },
            new[] { "婆罗多", "全印", "孔雀", "笈多", "莫卧儿", "天竺", "摩揭陀", "朱罗", "马拉塔", "恒河" },
            new[] { "吴哥", "大越", "金地", "南洋", "三佛齐", "满者伯夷", "暹罗", "东吁", "南诏", "扶南" }
        };

        private static readonly string[][] HegemonyStemPools =
        {
            new[] { "天下", "九州", "寰宇", "华夏共主", "四海", "神州大统" },
            new[] { "欧罗巴", "西方世界", "大西洋", "拉丁天下", "泰西诸邦", "骑士天下" },
            new[] { "全东正", "欧亚之桥", "紫袍天下", "北方之海", "斯拉夫天下", "君堡共主" },
            new[] { "新月天下", "波斯海湾", "绿洲诸邦", "东西商统", "大食寰宇", "星月共主" },
            new[] { "东海诸岛", "扶桑天下", "日出之海", "八洲共主", "黑潮天下", "瀛洲寰宇" },
            new[] { "长生天下", "欧亚草原", "大漠汗海", "狼旗天下", "北疆共主", "黄金大统" },
            new[] { "南亚次大陆", "恒河天下", "印度洋", "婆罗多寰宇", "天竺共主", "梵天大统" },
            new[] { "南洋诸国", "湄公海疆", "千岛之海", "白象天下", "南海共主", "金地寰宇" }
        };

        // Wanguo Ethnicity Pools (8 Civilizations: E_ETH / J_ETH / NO_ETH + 5 other spheres)
        private static readonly string[][] EthnicityPools =
        {
            // 0 华夏 (E_ETH)
            new[] { "华夏人", "关陇人", "吴越人", "齐鲁人", "荆楚人", "巴蜀人", "燕赵人", "羌人", "苗人", "百越人",
                    "闽人", "滇人", "氐人", "东夷人", "淮夷人", "戎人", "狄人", "巴人" },
            // 1 西欧
            new[] { "法兰克人", "日耳曼人", "盎格鲁人", "诺曼人", "伦巴第人", "伊比利亚人", "凯尔特人", "拉丁人", "勃艮第人", "萨克森人",
                    "维京人", "波西米亚人", "法兰西人", "卡斯蒂利亚人", "苏格兰人", "佛兰德人" },
            // 2 拜占庭 (NO_ETH + Eastern Roman)
            new[] { "希腊人", "罗斯人", "瓦良格人", "斯维亚人", "哥特人", "保加尔人", "塞尔维亚人", "格鲁吉亚人", "亚美尼亚人", "诺斯人",
                    "芬兰人", "波利安人", "克里维奇人", "伊尔门人", "约特人", "楚德人" },
            // 3 大食
            new[] { "阿拉伯人", "波斯人", "埃及人", "叙利亚人", "柏柏尔人", "安达卢斯人", "塞尔柱人", "库尔德人", "河中人", "也门人",
                    "阿曼人", "黎凡特人", "努比亚人", "呼罗珊人", "马格里布人", "希贾兹人" },
            // 4 东瀛 (J_ETH)
            new[] { "大和人", "隼人", "熊袭人", "虾夷人", "琉球人", "出云人", "筑紫人", "吉备人", "毛野人", "土佐人",
                    "阿伊努人", "关东人", "肥人", "奄美人" },
            // 5 草原
            new[] { "蒙古人", "突厥人", "契丹人", "女真人", "鲜卑人", "回鹘人", "柔然人", "匈奴人", "钦察人", "党项人",
                    "吐谷浑人", "乌孙人", "粟特人", "瓦剌人", "鞑靼人", "肃慎人" },
            // 6 天竺
            new[] { "雅利安人", "泰米尔人", "拉其普特人", "孟加拉人", "马拉塔人", "旁遮普人", "古吉拉特人", "克什米尔人", "信德人", "泰卢固人",
                    "卡纳达人", "僧伽罗人", "奥里萨人", "阿萨姆人" },
            // 7 交南
            new[] { "高棉人", "京族人", "占族人", "泰族人", "缅族人", "爪哇人", "马来人", "老挝人", "白族人", "彝族人",
                    "孟族人", "掸族人", "巽他人", "骠族人" }
        };

        // =====================================================================
        // Public Static API (Shared Contract)
        // =====================================================================

        public static void OnWorldCleared()
        {
            HousesById.Clear();
            MembersByActorId.Clear();
            _culture = new CultureCache();
            CityEthCache.Clear();
            CityEthCountScratch.Clear();
            CityEthSortScratch.Clear();
            UsedHouseNames.Clear();
            UsedCityNames.Clear();
            UsedKingdomNames.Clear();
            SeenMarriagePairs.Clear();
            PendingCultureStyleBySeed.Clear();
            PendingCultureStyleByActor.Clear();
            _loadedMap = null;
            _worldSynced = false;
            StateVersion++;
        }

        public static void EnsureLoaded()
        {
            MapStats map = World.world == null ? null : World.world.map_stats;
            if (ReferenceEquals(_loadedMap, map)) return;
            if (_loadedMap != null) OnWorldCleared();
            // A map may exist before its custom data is attached. Keep any
            // founders created during generation if this is a fresh world.
            if (map == null || SmoothLoader.isLoading()) return;
            _loadedMap = map;
            if (map.custom_data == null) return;
            _culture.PendingNames = true;
            map.custom_data.get(KeyDynastyMapStats, out string raw, string.Empty);
            if (string.IsNullOrEmpty(raw)) return;

            HousesById.Clear();
            MembersByActorId.Clear();
            CultureStyleCache.Clear();
            CultureEthCache.Clear();
            UsedCultureNames.Clear();
            UsedEthNames.Clear();
            UsedHouseNames.Clear();
            SeenMarriagePairs.Clear();

            try
            {
                string[] lines = raw.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrEmpty(line) || line.Length < 3) continue;
                    string[] p = line.Split('|');
                    if (p.Length < 3) continue;

                    string tag = p[0];
                    if (tag == "CS" && p.Length >= 3)
                    {
                        long cid;
                        int st;
                        if (long.TryParse(p[1], out cid) && int.TryParse(p[2], out st) && st >= 0 && st < StyleCount)
                            CultureStyleCache[cid] = st;
                    }
                    else if (tag == "H" && p.Length >= 21)
                    {
                        long hid;
                        if (!long.TryParse(p[1], out hid) || hid <= 0L) continue;
                        DynastyHouseRecord h = new DynastyHouseRecord
                        {
                            HouseId = hid,
                            Name = Unesc(p[2]),
                            Surname = Unesc(p[3]),
                            MottoZh = Unesc(p[4]),
                            NamingStyle = ParseInt(p[5], 0),
                            CultureId = ParseLong(p[6], -1L),
                            CultureName = Unesc(p[7]),
                            ColorHex = string.IsNullOrEmpty(p[8]) ? "C8A85A" : p[8],
                            FoundedYear = ParseInt(p[9], 1),
                            ExtinctYear = ParseInt(p[10], 0),
                            IsAlive = p[11] == "1",
                            IsRoyal = p[12] == "1",
                            Renown = ParseInt(p[13], 0),
                            FounderActorId = ParseLong(p[14], -1L),
                            FounderName = Unesc(p[15]),
                            HeadActorId = ParseLong(p[16], -1L),
                            AliveMemberCount = ParseInt(p[17], 0),
                            TotalRecordedMembers = ParseInt(p[18], 0),
                            CurrentRealmId = ParseLong(p[19], -1L),
                            CurrentRealmName = Unesc(p[20])
                        };
                        HousesById[hid] = h;
                        _culture.Reserve(h.CultureName, null);
                        if (!string.IsNullOrEmpty(h.Name)) UsedHouseNames.Add(h.Name);
                    }
                    else if (tag == "M" && p.Length >= 23)
                    {
                        long hid = ParseLong(p[1], -1L);
                        long aid = ParseLong(p[2], -1L);
                        if (aid <= 0L) continue;
                        DynastyMemberRecord m = new DynastyMemberRecord
                        {
                            HouseId = hid,
                            ActorId = aid,
                            Name = Unesc(p[3]),
                            ParentActorId = ParseLong(p[4], -1L),
                            Generation = ParseInt(p[5], 1),
                            IsFemale = p[6] == "1",
                            IsDead = p[7] == "1",
                            BirthYear = ParseInt(p[8], 0),
                            DeathYear = ParseInt(p[9], 0),
                            FinalAge = ParseInt(p[10], 0),
                            DeathCauseZh = Unesc(p[11]),
                            Kills = ParseInt(p[12], 0),
                            RoleFlags = ParseInt(p[13], 0),
                            RealmId = ParseLong(p[14], -1L),
                            RealmName = Unesc(p[15]),
                            ReignFromYear = ParseInt(p[16], 0),
                            ReignToYear = ParseInt(p[17], 0),
                            AssetId = string.IsNullOrEmpty(p[18]) ? "human" : p[18],
                            HeadId = ParseInt(p[19], -1),
                            PhenotypeIdx = ParseInt(p[20], 0),
                            PhenotypeShade = ParseInt(p[21], 0),
                            ColorHex = string.IsNullOrEmpty(p[22]) ? "C8B080" : p[22],
                            SpouseActorId = p.Length >= 25 ? ParseLong(p[23], -1L) : -1L,
                            SpouseName = p.Length >= 25 ? Unesc(p[24]) : string.Empty
                        };
                        MembersByActorId[aid] = m;
                        DynastyHouseRecord h;
                        if (hid > 0L && HousesById.TryGetValue(hid, out h))
                        {
                            h.Members.Add(m);
                        }
                    }
                    else if (tag == "R" && p.Length >= 8)
                    {
                        long hid = ParseLong(p[1], -1L);
                        DynastyHouseRecord h;
                        if (hid > 0L && HousesById.TryGetValue(hid, out h))
                        {
                            h.RuledRealms.Add(new DynastyRealmTenure
                            {
                                RealmId = ParseLong(p[2], -1L),
                                RealmName = Unesc(p[3]),
                                FromYear = ParseInt(p[4], 1),
                                ToYear = ParseInt(p[5], 0),
                                MaxTier = ParseInt(p[6], 1),
                                PeakCities = ParseInt(p[7], 1)
                            });
                        }
                    }
                    else if (tag == "W" && p.Length >= 6)
                    {
                        long hid = ParseLong(p[1], -1L);
                        DynastyHouseRecord h;
                        if (hid > 0L && HousesById.TryGetValue(hid, out h))
                        {
                            long ohid = ParseLong(p[3], -1L);
                            h.Marriages.Add(new DynastyMarriageRecord
                            {
                                Year = ParseInt(p[2], 1),
                                OtherHouseId = ohid,
                                OtherHouseName = Unesc(p[4]),
                                SummaryZh = Unesc(p[5])
                            });
                            if (ohid > 0L) SeenMarriagePairs.Add(MakeHousePairKey(hid, ohid));
                        }
                    }
                    else if (tag == "E" && p.Length >= 6)
                    {
                        long hid = ParseLong(p[1], -1L);
                        DynastyHouseRecord h;
                        if (hid > 0L && HousesById.TryGetValue(hid, out h))
                        {
                            h.Events.Add(new DynastyEventRecord
                            {
                                Year = ParseInt(p[2], 1),
                                Kind = Unesc(p[3]),
                                SummaryZh = Unesc(p[4]),
                                RelatedRealmId = ParseLong(p[5], -1L)
                            });
                        }
                    }
                }
                foreach (KeyValuePair<long, DynastyHouseRecord> kv in HousesById)
                {
                    RecomputeHouseGenerations(kv.Value);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Failed loading ck3_dynasty_v1: " + ex.Message);
            }
            StateVersion++;
        }

        public static void OnWorldReadySync()
        {
            if (!TabletopConfig.Enabled || World.world == null) return;
            EnsureLoaded();
            if (_loadedMap == null || _worldSynced || World.world.clans?.list == null ||
                World.world.cultures?.list == null) return;
            _worldSynced = true;

            try
            {
                int curYear = Date.getCurrentYear();

                // 1. Sync & migrate existing sapient Cultures (1:1 naming style + replace ASCII gibberish)
                if (World.world.cultures != null && World.world.cultures.list != null)
                {
                    List<Culture> cultures = World.world.cultures.list;
                    for (int i = 0; i < cultures.Count; i++)
                    {
                        Culture c = cultures[i];
                        if (c == null || !c.isAlive() || c.data == null) continue;
                        Kingdom sampleK = FindKingdomForCulture(c);
                        int style = GetOrAssignCultureNamingStyle(c, sampleK);
                        string eth = GetOrAssignEthnicityName(c, sampleK);
                        if (style != StyleHuaxia && IsMismatchedHuaxiaName(eth, style))
                        {
                            string fixedEth = PickUniqueEthnicityName(style, c.id);
                            if (!string.IsNullOrEmpty(fixedEth))
                            {
                                c.data.set(KeyCultureEthnicity, fixedEth);
                                CultureEthCache[c.id] = fixedEth;
                                UsedEthNames.Add(fixedEth);
                            }
                        }
                        if (!c.data.custom_name && (IsAsciiGibberish(c.name) || IsMismatchedHuaxiaName(c.name, style)))
                        {
                            string newName = PickUniqueCultureName(style, c.id);
                            if (!string.IsNullOrEmpty(newName))
                            {
                                c.setName(newName, pTrack: false);
                                UsedCultureNames.Add(newName);
                            }
                        }
                        else if (!string.IsNullOrEmpty(c.name))
                        {
                            UsedCultureNames.Add(c.name);
                        }
                    }
                }

                // 2. Sync & migrate existing Clans -> DynastyHouseRecords + members
                if (World.world.clans != null && World.world.clans.list != null)
                {
                    List<Clan> clans = World.world.clans.list;
                    for (int i = 0; i < clans.Count; i++)
                    {
                        Clan cl = clans[i];
                        if (cl == null || !cl.isAlive() || cl.data == null) continue;
                        Culture cult = cl.getClanCulture();
                        Kingdom k = FindKingdomForClan(cl);
                        int style = GetOrAssignCultureNamingStyle(cult, k);

                        if (!cl.data.custom_name && (IsAsciiGibberish(cl.name) || IsMismatchedHuaxiaName(cl.name, style)))
                        {
                            string spId = (cl.units != null && cl.units.Count > 0 && cl.units[0] != null && cl.units[0].asset != null)
                                ? cl.units[0].asset.id : "human";
                            string newClanName = PickUniqueHouseName(style, cl.id, null, spId);
                            if (!string.IsNullOrEmpty(newClanName))
                            {
                                cl.setName(newClanName, pTrack: false);
                                UsedHouseNames.Add(newClanName);
                                DynastyHouseRecord existingH;
                                if (HousesById.TryGetValue(cl.id, out existingH) && existingH != null)
                                {
                                    existingH.Name = newClanName;
                                    existingH.Surname = StripHouseSuffix(newClanName);
                                    existingH.NamingStyle = style;
                                }
                            }
                        }

                        DynastyHouseRecord h = EnsureHouseFromLiveClan(cl, style, curYear);
                        if (h != null && cl.units != null)
                        {
                            for (int u = 0; u < cl.units.Count; u++)
                            {
                                Actor a = cl.units[u];
                                if (a == null || !a.isAlive() || !a.isSapient()) continue;
                                SyncActorNameWithHouse(a, h);
                                UpsertMemberFromLiveActor(a, h, curYear);
                            }
                            RecalcHouseSummary(h, cl, curYear);
                        }
                    }
                }

                // 3. Ensure every living city leader (小领主/县伯) has a real Clan + DynastyHouseRecord
                SyncAllCityLeadersHaveClans(curYear, recordEvents: false);

                // 4. Also smooth-migrate living kings/city leaders who may have ASCII names without a clan
                if (World.world.kingdoms != null && World.world.kingdoms.list != null)
                {
                    List<Kingdom> ks = World.world.kingdoms.list;
                    for (int i = 0; i < ks.Count; i++)
                    {
                        Kingdom k = ks[i];
                        if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                        if (k.hasKing() && k.king != null && k.king.isAlive() && k.king.isSapient())
                        {
                            Actor king = k.king;
                            if (king.hasClan() && king.clan != null)
                            {
                                DynastyHouseRecord h;
                                if (HousesById.TryGetValue(king.clan.id, out h))
                                {
                                    SyncActorNameWithHouse(king, h);
                                    UpsertMemberFromLiveActor(king, h, curYear);
                                }
                            }
                            else if (king.data != null && !king.data.custom_name && IsAsciiGibberish(king.getName()))
                            {
                                int st = GetOrAssignCultureNamingStyle(king.culture, k);
                                string nm = GenerateUnitName(st, string.Empty, king.data.sex, king.id, true);
                                if (!string.IsNullOrEmpty(nm)) king.setName(nm, pTrack: false);
                            }
                        }
                    }
                }

                // Run one lightweight pass so RuledRealms / Renown / HeadActorId are populated immediately on load
                RefreshHousesAndRealms(curYear, recordEvents: false);
                StateVersion++;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] OnWorldReadySync warning: " + ex.Message);
            }
        }

        // The dynasty register loads before the culture archive. Restore names
        // lazily, before the first draw from either name pool after loading.
        private static void ReserveArchiveNames()
        {
            if (!_culture.PendingNames || !_worldSynced || !ReferenceEquals(_loadedMap, World.world?.map_stats)) return;
            var archive = CK3WanguoMetaSystem.CultureArchive;
            if (archive == null) return;
            foreach (var row in archive.Values)
                if (row != null) _culture.Reserve(row.Name, row.EthnicityName);
            _culture.PendingNames = false;
        }

        // Prepare a replacement without changing the current indexes. The save
        // path installs it only after the entire dynasty archive has been written.
        private static CultureCache RetainCultureNames()
        {
            var registry = World.world.cultures;
            if (!_worldSynced || registry?.list == null || World.world.clans?.list == null ||
                !ReferenceEquals(_loadedMap, World.world.map_stats)) return _culture;
            int listed = registry.list.Count;
            if (Math.Max(CultureStyleCache.Count, CultureEthCache.Count) - listed <= _culture.RowAllowance &&
                Math.Max(UsedCultureNames.Count, UsedEthNames.Count) - listed <= _culture.NameAllowance) return _culture;
            var archive = CK3WanguoMetaSystem.CultureArchive;
            if (archive == null || Date.getCurrentYear() < 0) return _culture;

            var next = new CultureCache();
            var live = new HashSet<long>();
            var houses = new HashSet<long>();
            // Native lists can lag behind the authoritative manager enumerator.
            foreach (Culture c in registry)
            {
                if (c?.data == null || registry.get(c.id) != c) return _culture;
                live.Add(c.id);
                c.data.get(KeyCultureEthnicity, out string label, string.Empty);
                next.Reserve(c.name, label);
                if (!string.IsNullOrEmpty(label)) next.Ethnicities[c.id] = label;
            }
            foreach (Clan clan in World.world.clans)
            {
                if (clan?.data == null) return _culture;
                if (clan.data.culture_id > 0) houses.Add(clan.data.culture_id);
            }
            foreach (DynastyHouseRecord house in HousesById.Values)
            {
                if (house == null) continue;
                if (house.CultureId > 0) houses.Add(house.CultureId);
                next.Reserve(house.CultureName, null);
            }

            var keep = CK3MetaArchive.CultureIds(live, houses, archive.Keys, CultureStyleCache.Keys, CultureEthCache.Keys);
            foreach (long id in keep)
            {
                if (CultureStyleCache.TryGetValue(id, out int style)) next.Styles.Add(id, style);
                if (CultureEthCache.TryGetValue(id, out string label))
                {
                    if (!next.Ethnicities.ContainsKey(id)) next.Ethnicities.Add(id, label);
                    next.Reserve(null, label);
                }
                if (archive.TryGetValue(id, out var row) && row != null)
                    next.Reserve(row.Name, row.EthnicityName);
            }
            next.RowAllowance = Math.Max(CK3MetaArchive.HistoryLimit, Math.Max(next.Styles.Count, next.Ethnicities.Count) - live.Count);
            next.NameAllowance = Math.Max(CK3MetaArchive.HistoryLimit, Math.Max(next.Names.Count, next.EthnicNames.Count) - live.Count);
            return next;
        }

        public static void YearlyTick()
        {
            if (!TabletopConfig.Enabled || World.world == null) return;
            EnsureLoaded();
            if (_loadedMap == null || SmoothLoader.isLoading() || World.world.clans?.list == null ||
                World.world.cultures?.list == null) return;
            if (!_worldSynced) OnWorldReadySync();

            try
            {
                int curYear = Date.getCurrentYear();
                SyncAllCityLeadersHaveClans(curYear, recordEvents: true);
                RefreshHousesAndRealms(curYear, recordEvents: true);
                DetectMarriagesYearly(curYear);
                _culture = RetainCultureNames();
                StateVersion++;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] CK3DynastySystem.YearlyTick warning: " + ex.Message);
            }
        }

        public static void FlushToMapStats()
        {
            if (_loadedMap == null || World.world == null || !ReferenceEquals(_loadedMap, World.world.map_stats)) return;
            if (_loadedMap.custom_data == null) _loadedMap.custom_data = new SaveCustomData();
            SaveCustomData cd = _loadedMap.custom_data;

            if (HousesById.Count == 0 && CultureStyleCache.Count == 0)
            {
                cd.set(KeyDynastyMapStats, string.Empty);
                return;
            }

            try
            {
                StringBuilder sb = new StringBuilder(8192);

                // 1. Culture naming style backup
                CultureCache next = RetainCultureNames();
                foreach (KeyValuePair<long, int> kv in next.Styles)
                {
                    sb.Append("CS|").Append(kv.Key).Append('|').Append(kv.Value).Append('\n');
                }

                // 2. Select up to MaxSavedHouses (priority: alive > royal > renown > older)
                List<DynastyHouseRecord> sortedHouses = new List<DynastyHouseRecord>(HousesById.Values);
                sortedHouses.Sort(CompareHousesForSave);
                int houseCap = Math.Min(MaxSavedHouses, sortedHouses.Count);

                for (int hi = 0; hi < houseCap; hi++)
                {
                    DynastyHouseRecord h = sortedHouses[hi];
                    if (h == null || h.HouseId <= 0L) continue;

                    sb.Append("H|").Append(h.HouseId)
                      .Append('|').Append(Esc(h.Name))
                      .Append('|').Append(Esc(h.Surname))
                      .Append('|').Append(Esc(h.MottoZh))
                      .Append('|').Append(h.NamingStyle)
                      .Append('|').Append(h.CultureId)
                      .Append('|').Append(Esc(h.CultureName))
                      .Append('|').Append(Esc(h.ColorHex))
                      .Append('|').Append(h.FoundedYear)
                      .Append('|').Append(h.ExtinctYear)
                      .Append('|').Append(h.IsAlive ? 1 : 0)
                      .Append('|').Append(h.IsRoyal ? 1 : 0)
                      .Append('|').Append(h.Renown)
                      .Append('|').Append(h.FounderActorId)
                      .Append('|').Append(Esc(h.FounderName))
                      .Append('|').Append(h.HeadActorId)
                      .Append('|').Append(h.AliveMemberCount)
                      .Append('|').Append(h.TotalRecordedMembers)
                      .Append('|').Append(h.CurrentRealmId)
                      .Append('|').Append(Esc(h.CurrentRealmName))
                      .Append('\n');

                    // Members (capped at 48, prioritized: King > Founder > Head > Alive > Leader/Chief > Kills)
                    if (h.Members != null && h.Members.Count > 0)
                    {
                        List<DynastyMemberRecord> ms = new List<DynastyMemberRecord>(h.Members);
                        if (ms.Count > MaxSavedMembersPerHouse)
                        {
                            long headId = h.HeadActorId;
                            ms.Sort(delegate (DynastyMemberRecord a, DynastyMemberRecord b)
                            {
                                return MemberSavePriority(b, headId).CompareTo(MemberSavePriority(a, headId));
                            });
                        }
                        int mCap = Math.Min(MaxSavedMembersPerHouse, ms.Count);
                        for (int mi = 0; mi < mCap; mi++)
                        {
                            DynastyMemberRecord m = ms[mi];
                            if (m == null || m.ActorId <= 0L) continue;
                            sb.Append("M|").Append(h.HouseId)
                              .Append('|').Append(m.ActorId)
                              .Append('|').Append(Esc(m.Name))
                              .Append('|').Append(m.ParentActorId)
                              .Append('|').Append(m.Generation)
                              .Append('|').Append(m.IsFemale ? 1 : 0)
                              .Append('|').Append(m.IsDead ? 1 : 0)
                              .Append('|').Append(m.BirthYear)
                              .Append('|').Append(m.DeathYear)
                              .Append('|').Append(m.FinalAge)
                              .Append('|').Append(Esc(m.DeathCauseZh))
                              .Append('|').Append(m.Kills)
                              .Append('|').Append(m.RoleFlags)
                              .Append('|').Append(m.RealmId)
                              .Append('|').Append(Esc(m.RealmName))
                              .Append('|').Append(m.ReignFromYear)
                              .Append('|').Append(m.ReignToYear)
                              .Append('|').Append(Esc(string.IsNullOrEmpty(m.AssetId) ? "human" : m.AssetId))
                              .Append('|').Append(m.HeadId)
                              .Append('|').Append(m.PhenotypeIdx)
                              .Append('|').Append(m.PhenotypeShade)
                              .Append('|').Append(Esc(string.IsNullOrEmpty(m.ColorHex) ? "C8B080" : m.ColorHex))
                              .Append('|').Append(m.SpouseActorId)
                              .Append('|').Append(Esc(m.SpouseName))
                              .Append('\n');
                        }
                    }

                    // Ruled realms (up to 16)
                    if (h.RuledRealms != null && h.RuledRealms.Count > 0)
                    {
                        int rStart = Math.Max(0, h.RuledRealms.Count - MaxSavedRealmsPerHouse);
                        for (int ri = rStart; ri < h.RuledRealms.Count; ri++)
                        {
                            DynastyRealmTenure r = h.RuledRealms[ri];
                            if (r == null) continue;
                            sb.Append("R|").Append(h.HouseId)
                              .Append('|').Append(r.RealmId)
                              .Append('|').Append(Esc(r.RealmName))
                              .Append('|').Append(r.FromYear)
                              .Append('|').Append(r.ToYear)
                              .Append('|').Append(r.MaxTier)
                              .Append('|').Append(r.PeakCities)
                              .Append('\n');
                        }
                    }

                    // Marriages (up to 16 newest)
                    if (h.Marriages != null && h.Marriages.Count > 0)
                    {
                        int wStart = Math.Max(0, h.Marriages.Count - MaxSavedMarriagesPerHouse);
                        for (int wi = wStart; wi < h.Marriages.Count; wi++)
                        {
                            DynastyMarriageRecord w = h.Marriages[wi];
                            if (w == null) continue;
                            sb.Append("W|").Append(h.HouseId)
                              .Append('|').Append(w.Year)
                              .Append('|').Append(w.OtherHouseId)
                              .Append('|').Append(Esc(w.OtherHouseName))
                              .Append('|').Append(Esc(w.SummaryZh))
                              .Append('\n');
                        }
                    }

                    // Events (up to 20 newest)
                    if (h.Events != null && h.Events.Count > 0)
                    {
                        int eStart = Math.Max(0, h.Events.Count - MaxSavedEventsPerHouse);
                        for (int ei = eStart; ei < h.Events.Count; ei++)
                        {
                            DynastyEventRecord ev = h.Events[ei];
                            if (ev == null) continue;
                            sb.Append("E|").Append(h.HouseId)
                              .Append('|').Append(ev.Year)
                              .Append('|').Append(Esc(ev.Kind))
                              .Append('|').Append(Esc(ev.SummaryZh))
                              .Append('|').Append(ev.RelatedRealmId)
                              .Append('\n');
                        }
                    }
                }

                cd.set(KeyDynastyMapStats, sb.ToString());
                _culture = next;
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CK3TabletopMod] Failed flushing ck3_dynasty_v1: " + ex.Message);
            }
        }

        public static int GetOrAssignCultureNamingStyle(Culture culture, Kingdom fallbackKingdom = null)
        {
            if (culture != null && culture.data != null)
            {
                int cached;
                if (CultureStyleCache.TryGetValue(culture.id, out cached) && cached >= 0 && cached < StyleCount)
                    return cached;

                int saved;
                culture.data.get(KeyCultureStyle, out saved, -1);
                if (saved >= 0 && saved < StyleCount)
                {
                    CultureStyleCache[culture.id] = saved;
                    return saved;
                }

                int pending;
                if (PendingCultureStyleBySeed.TryGetValue(culture.id, out pending) && pending >= 0 && pending < StyleCount)
                {
                    PendingCultureStyleBySeed.Remove(culture.id);
                    culture.data.set(KeyCultureStyle, pending);
                    CultureStyleCache[culture.id] = pending;
                    return pending;
                }

                int assigned = ChooseStyleForCulture(culture, fallbackKingdom);
                culture.data.set(KeyCultureStyle, assigned);
                CultureStyleCache[culture.id] = assigned;
                return assigned;
            }

            if (fallbackKingdom != null && !fallbackKingdom.isRekt())
            {
                Culture kc = fallbackKingdom.getCulture();
                if (kc != null && kc.data != null)
                {
                    return GetOrAssignCultureNamingStyle(kc, null);
                }
                if (fallbackKingdom.data != null)
                {
                    int savedArch;
                    fallbackKingdom.data.get("ck3_arch_style", out savedArch, -1);
                    if (savedArch >= 0 && savedArch < CK3InstitutionSystem.ArchStyleCount)
                        return ArchStyleToNamingStyle(savedArch);
                }
                return (int)(Hash64(fallbackKingdom.id, 137L) % (ulong)StyleCount);
            }
            return StyleHuaxia;
        }

        public static int NamingStyleToArchStyle(int namingStyle)
        {
            switch (namingStyle)
            {
                case StyleHuaxia: return CK3InstitutionSystem.ArchEastAsia;
                case StyleJapanese: return CK3InstitutionSystem.ArchJapanese;
                case StyleSeAsia: return CK3InstitutionSystem.ArchSEAsia;
                case StyleWestern: return CK3InstitutionSystem.ArchWestern;
                case StyleByzantine: return CK3InstitutionSystem.ArchByzantine;
                case StyleMena: return CK3InstitutionSystem.ArchMENA;
                case StyleIndian: return CK3InstitutionSystem.ArchIndian;
                case StyleSteppe: return CK3InstitutionSystem.ArchSteppe;
                default: return CK3InstitutionSystem.ArchEastAsia;
            }
        }

        public static int PickBalancedStyleForNewCulture(Actor actor, long seed)
        {
            int[] counts = new int[StyleCount];
            if (World.world != null && World.world.cultures != null && World.world.cultures.list != null)
            {
                List<Culture> list = World.world.cultures.list;
                for (int i = 0; i < list.Count; i++)
                {
                    Culture c = list[i];
                    if (c == null || !c.isAlive() || c.data == null) continue;
                    int st;
                    if (!CultureStyleCache.TryGetValue(c.id, out st))
                    {
                        c.data.get(KeyCultureStyle, out st, -1);
                    }
                    if (st >= 0 && st < StyleCount) counts[st]++;
                }
            }
            foreach (KeyValuePair<long, int> kv in PendingCultureStyleBySeed)
            {
                if (kv.Value >= 0 && kv.Value < StyleCount) counts[kv.Value]++;
            }

            int minCount = int.MaxValue;
            for (int s = 0; s < StyleCount; s++)
            {
                if (counts[s] < minCount) minCount = counts[s];
            }

            List<int> candidates = new List<int>(StyleCount);
            for (int s = 0; s < StyleCount; s++)
            {
                if (counts[s] == minCount) candidates.Add(s);
            }
            if (candidates.Count == 1) return candidates[0];
            if (candidates.Count == 0) return (int)(Hash64(seed, 311L) % (ulong)StyleCount);

            // Gentle biome & longitude tie-break ONLY among equally-underrepresented candidates
            if (actor != null && actor.current_tile != null && World.world != null)
            {
                TileTypeBase tt = actor.current_tile.Type;
                int preferredA = -1;
                int preferredB = -1;
                if (tt != null && tt.sand)
                {
                    preferredA = StyleMena;
                    preferredB = StyleSteppe;
                }
                else if (tt != null && (tt.mountains || tt.rocks || (tt.id != null && (tt.id.IndexOf("snow", StringComparison.OrdinalIgnoreCase) >= 0 || tt.id.IndexOf("permafrost", StringComparison.OrdinalIgnoreCase) >= 0))))
                {
                    preferredA = StyleSteppe;
                    preferredB = StyleByzantine;
                }
                else if (tt != null && tt.id != null && (tt.id.IndexOf("jungle", StringComparison.OrdinalIgnoreCase) >= 0 || tt.id.IndexOf("swamp", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    preferredA = StyleSeAsia;
                    preferredB = StyleIndian;
                }
                else
                {
                    float mapW = Mathf.Max(1f, MapBox.width);
                    float nx = actor.current_tile.x / mapW;
                    if (nx >= 0.65f) { preferredA = StyleHuaxia; preferredB = StyleJapanese; }
                    else if (nx <= 0.35f) { preferredA = StyleWestern; preferredB = StyleByzantine; }
                    else { preferredA = StyleMena; preferredB = StyleIndian; }
                }

                if (preferredA >= 0 && candidates.Contains(preferredA) && (Hash64(seed, 419L) & 1UL) == 0UL)
                    return preferredA;
                if (preferredB >= 0 && candidates.Contains(preferredB) && (Hash64(seed, 421L) & 1UL) == 0UL)
                    return preferredB;
            }

            int pickIdx = (int)(Hash64(seed, 73L) % (ulong)candidates.Count);
            return candidates[pickIdx];
        }

        public static bool IsMismatchedHuaxiaName(string name, int style)
        {
            if (style == StyleHuaxia || string.IsNullOrEmpty(name)) return false;
            EnsureHuaxiaExclusiveNameSet();
            string trimmed = name.Trim();
            if (_huaxiaExclusiveNames.Contains(trimmed)) return true;
            string stripped = StripHouseSuffix(trimmed);
            if (!string.IsNullOrEmpty(stripped) && _huaxiaExclusiveNames.Contains(stripped)) return true;
            return false;
        }

        private static void EnsureHuaxiaExclusiveNameSet()
        {
            if (_huaxiaExclusiveNames != null) return;
            HashSet<string> set = new HashSet<string>(StringComparer.Ordinal);
            AddStrings(set, CultureNamePools[StyleHuaxia]);
            AddStrings(set, EthnicityPools[StyleHuaxia]);
            AddStrings(set, SurnamePools[StyleHuaxia]);
            for (int i = 0; i < SurnamePools[StyleHuaxia].Length; i++)
            {
                set.Add(SurnamePools[StyleHuaxia][i] + "氏");
                set.Add(SurnamePools[StyleHuaxia][i] + "家");
                set.Add(SurnamePools[StyleHuaxia][i] + "门");
            }
            AddStrings(set, MaleGivenPools[StyleHuaxia]);
            AddStrings(set, FemaleGivenPools[StyleHuaxia]);
            AddStrings(set, DuchyStemPools[StyleHuaxia]);
            AddStrings(set, KingdomStemPools[StyleHuaxia]);
            AddStrings(set, EmpireStemPools[StyleHuaxia]);
            AddStrings(set, HegemonyStemPools[StyleHuaxia]);

            // Remove any string that legitimately exists in styles 1..7 so zero false positives occur
            for (int s = 1; s < StyleCount; s++)
            {
                RemoveStrings(set, CultureNamePools[s]);
                RemoveStrings(set, EthnicityPools[s]);
                RemoveStrings(set, SurnamePools[s]);
                for (int i = 0; i < SurnamePools[s].Length; i++)
                {
                    set.Remove(SurnamePools[s][i] + "氏");
                    set.Remove(SurnamePools[s][i] + "家");
                    set.Remove(SurnamePools[s][i] + "门");
                }
                RemoveStrings(set, MaleGivenPools[s]);
                RemoveStrings(set, FemaleGivenPools[s]);
                RemoveStrings(set, DuchyStemPools[s]);
                RemoveStrings(set, KingdomStemPools[s]);
                RemoveStrings(set, EmpireStemPools[s]);
                RemoveStrings(set, HegemonyStemPools[s]);
            }
            _huaxiaExclusiveNames = set;
        }

        private static void AddStrings(HashSet<string> set, string[] arr)
        {
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                if (!string.IsNullOrEmpty(arr[i])) set.Add(arr[i]);
            }
        }

        private static void RemoveStrings(HashSet<string> set, string[] arr)
        {
            if (arr == null) return;
            for (int i = 0; i < arr.Length; i++)
            {
                if (!string.IsNullOrEmpty(arr[i])) set.Remove(arr[i]);
            }
        }

        public static string GetNamingStyleLabelZh(int style)
        {
            if (style < 0 || style >= StyleLabelsZh.Length) return StyleLabelsZh[0];
            return StyleLabelsZh[style];
        }

        public static string GetCultureCircleName(int style)
        {
            return GetNamingStyleLabelZh(style) + "文化圈";
        }

        public static Color32 GetCultureSphereColor(int style)
        {
            if (style < 0 || style >= CultureSphereColors.Length) return CultureSphereColors[0];
            return CultureSphereColors[style];
        }

        public static Color32 GetEthnicityColor(long cultureId, int style)
        {
            Color baseCol = (Color)GetCultureSphereColor(style);
            float h, s, v;
            Color.RGBToHSV(baseCol, out h, out s, out v);
            ulong hash = Hash64(cultureId, style + 29L);
            float hShift = (((hash & 255UL) / 255f) - 0.5f) * 0.14f;
            float sShift = ((((hash >> 8) & 255UL) / 255f) - 0.5f) * 0.16f;
            float vShift = ((((hash >> 16) & 255UL) / 255f) - 0.5f) * 0.18f;
            h = (h + hShift + 1f) % 1f;
            s = Mathf.Clamp(s + sShift, 0.42f, 0.90f);
            v = Mathf.Clamp(v + vShift, 0.50f, 0.92f);
            return (Color32)Color.HSVToRGB(h, s, v);
        }

        public static string GetOrAssignEthnicityName(Culture culture, Kingdom fallbackKingdom = null)
        {
            if (culture != null && culture.data != null)
            {
                string cached;
                if (CultureEthCache.TryGetValue(culture.id, out cached) && !string.IsNullOrEmpty(cached))
                    return cached;

                string saved;
                culture.data.get(KeyCultureEthnicity, out saved, string.Empty);
                // A returning culture may have a saved identity only in the
                // history register. Never overwrite an explicit native label.
                if (string.IsNullOrEmpty(saved) && World.world?.cultures?.get(culture.id) == culture)
                {
                    var archive = CK3WanguoMetaSystem.CultureArchive;
                    if (archive != null && archive.TryGetValue(culture.id, out var old) &&
                        !string.IsNullOrEmpty(old?.EthnicityName))
                    {
                        saved = old.EthnicityName;
                        culture.data.set(KeyCultureEthnicity, saved);
                    }
                }
                if (!string.IsNullOrEmpty(saved))
                {
                    CultureEthCache[culture.id] = saved;
                    UsedEthNames.Add(saved);
                    return saved;
                }

                // Non-human sapient species get dedicated authentic race ethnicity names
                string spId = culture.data.original_actor_asset;
                string assigned = MapNonHumanEthnicity(spId);
                if (string.IsNullOrEmpty(assigned))
                {
                    int style = GetOrAssignCultureNamingStyle(culture, fallbackKingdom);
                    assigned = PickUniqueEthnicityName(style, culture.id);
                }
                culture.data.set(KeyCultureEthnicity, assigned);
                CultureEthCache[culture.id] = assigned;
                UsedEthNames.Add(assigned);
                return assigned;
            }

            int fbStyle = GetOrAssignCultureNamingStyle(null, fallbackKingdom);
            string[] fbPool = EthnicityPools[Mathf.Clamp(fbStyle, 0, StyleCount - 1)];
            return fbPool[0];
        }

        private static string MapNonHumanEthnicity(string assetId)
        {
            if (string.IsNullOrEmpty(assetId) || string.Equals(assetId, "human", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            string low = assetId.ToLowerInvariant();
            if (low.IndexOf("elf", StringComparison.Ordinal) >= 0) return "高阶精灵";
            if (low.IndexOf("dwarf", StringComparison.Ordinal) >= 0) return "山地矮人";
            if (low.IndexOf("orc", StringComparison.Ordinal) >= 0) return "绿皮兽人";
            return string.Empty;
        }

        private static string PickUniqueEthnicityName(int style, long cultureId)
        {
            ReserveArchiveNames();
            int s = Mathf.Clamp(style, 0, StyleCount - 1);
            string fromLib = CK3WordLibraryLoader.PickEthnicityName(s, cultureId, UsedEthNames);
            if (!string.IsNullOrEmpty(fromLib)) return fromLib;

            string[] pool = EthnicityPools[s];
            int start = (int)(Hash64(cultureId, 61L) % (ulong)pool.Length);
            for (int i = 0; i < pool.Length; i++)
            {
                string cand = pool[(start + i) % pool.Length];
                if (!UsedEthNames.Contains(cand)) return cand;
            }
            string[] dirs = { "东", "西", "南", "北", "上", "下" };
            string baseNm = pool[start];
            for (int d = 0; d < dirs.Length; d++)
            {
                string cand = dirs[d] + baseNm;
                if (!UsedEthNames.Contains(cand)) return cand;
            }
            return baseNm;
        }

        public static string GenerateCulturalCityName(int style, long seed, HashSet<string> used, bool isCoastal = false, bool isMountain = false, bool isDesert = false, bool isForest = false, string speciesId = "human")
        {
            int s = Mathf.Clamp(style, 0, StyleCount - 1);
            bool nonHuman = !string.IsNullOrEmpty(speciesId) && !string.Equals(speciesId, "human", StringComparison.OrdinalIgnoreCase);
            if (nonHuman || (Hash64(seed, 503L) % 100UL) < 65UL)
            {
                string libCity = CK3WordLibraryLoader.PickCityName(s, speciesId, seed, used);
                if (!string.IsNullOrEmpty(libCity))
                {
                    if (used != null) used.Add(libCity);
                    return libCity;
                }
            }
            for (int attempt = 0; attempt < 24; attempt++)
            {
                long sKey = seed + attempt * 131L;
                string cand = BuildCulturalCityCandidate(s, sKey, isCoastal, isMountain, isDesert, isForest);
                if (string.IsNullOrEmpty(cand)) continue;
                if (used == null || !used.Contains(cand))
                {
                    if (used != null) used.Add(cand);
                    return cand;
                }
            }
            string fallback = BuildCulturalCityCandidate(s, seed ^ 0x5A5A5AL, isCoastal, isMountain, isDesert, isForest);
            if (used != null && used.Contains(fallback))
            {
                string[] dirs = { "东", "西", "南", "北", "新", "古" };
                for (int d = 0; d < dirs.Length; d++)
                {
                    string c2 = dirs[d] + fallback;
                    if (!used.Contains(c2)) { used.Add(c2); return c2; }
                }
            }
            if (used != null && !string.IsNullOrEmpty(fallback)) used.Add(fallback);
            return fallback;
        }

        private static string BuildCulturalCityCandidate(int style, long seed, bool isCoastal, bool isMountain, bool isDesert, bool isForest)
        {
            ulong h = Hash64(seed, style * 97L + 11L);
            switch (style)
            {
                case StyleHuaxia:
                {
                    string p1 = HuaxiaCityP1[(int)(h % (ulong)HuaxiaCityP1.Length)];
                    string p2;
                    if (isCoastal && ((h >> 12) & 1UL) == 0UL)
                    {
                        string[] cSuf = { "江", "海", "津", "州", "宁" };
                        p2 = cSuf[(int)((h >> 16) % (ulong)cSuf.Length)];
                    }
                    else if (isMountain && ((h >> 12) & 1UL) == 0UL)
                    {
                        string[] mSuf = { "关", "山", "谷", "陵", "城" };
                        p2 = mSuf[(int)((h >> 16) % (ulong)mSuf.Length)];
                    }
                    else if (isDesert && ((h >> 12) & 1UL) == 0UL)
                    {
                        string[] dSuf = { "原", "关", "州", "门", "平" };
                        p2 = dSuf[(int)((h >> 16) % (ulong)dSuf.Length)];
                    }
                    else if (isForest && ((h >> 12) & 1UL) == 0UL)
                    {
                        string[] fSuf = { "阳", "溪", "川", "安", "宁" };
                        p2 = fSuf[(int)((h >> 16) % (ulong)fSuf.Length)];
                    }
                    else
                    {
                        p2 = HuaxiaCityP2[(int)((h >> 16) % (ulong)HuaxiaCityP2.Length)];
                    }
                    if (p1 == p2) p2 = "城";
                    return p1 + p2;
                }
                case StyleJapanese:
                {
                    string p1 = JapanCityP1[(int)(h % (ulong)JapanCityP1.Length)];
                    string p2;
                    if (isCoastal && ((h >> 12) & 1UL) == 0UL)
                    {
                        string[] cSuf = { "崎", "岛", "浦", "津", "滨", "江" };
                        p2 = cSuf[(int)((h >> 16) % (ulong)cSuf.Length)];
                    }
                    else if (isMountain && ((h >> 12) & 1UL) == 0UL)
                    {
                        string[] mSuf = { "山", "冈", "谷", "城", "仓" };
                        p2 = mSuf[(int)((h >> 16) % (ulong)mSuf.Length)];
                    }
                    else
                    {
                        p2 = JapanCityP2[(int)((h >> 16) % (ulong)JapanCityP2.Length)];
                    }
                    if (p1 == p2) p2 = "城";
                    return p1 + p2;
                }
                case StyleWestern:
                {
                    if ((h & 3UL) != 0UL)
                        return WesternCities[(int)((h >> 4) % (ulong)WesternCities.Length)];
                    string s1 = WesternSyl[(int)((h >> 4) % (ulong)WesternSyl.Length)];
                    string s2 = WesternSyl[(int)((h >> 14) % (ulong)WesternSyl.Length)];
                    string suf = isCoastal ? "港" : (isMountain ? "堡" : (isForest ? "林" : "城"));
                    return s1 + s2 + suf;
                }
                case StyleByzantine:
                {
                    if ((h & 1UL) == 0UL)
                        return ByzClassicCities[(int)((h >> 4) % (ulong)ByzClassicCities.Length)];
                    string a = ByzNorthA[(int)((h >> 4) % (ulong)ByzNorthA.Length)];
                    string b = isCoastal ? "港" : ByzNorthB[(int)((h >> 16) % (ulong)ByzNorthB.Length)];
                    return a + b;
                }
                case StyleMena:
                    return MenaCities[(int)(h % (ulong)MenaCities.Length)];
                case StyleSteppe:
                    return SteppeCities[(int)(h % (ulong)SteppeCities.Length)];
                case StyleIndian:
                    return IndianCities[(int)(h % (ulong)IndianCities.Length)];
                case StyleSeAsia:
                {
                    if ((h & 1UL) == 0UL)
                        return SeAsiaClassicCities[(int)((h >> 4) % (ulong)SeAsiaClassicCities.Length)];
                    string a = SeAsiaS1[(int)((h >> 4) % (ulong)SeAsiaS1.Length)];
                    string b = SeAsiaS2[(int)((h >> 16) % (ulong)SeAsiaS2.Length)];
                    return a + b;
                }
                default:
                    return HuaxiaCityP1[(int)(h % (ulong)HuaxiaCityP1.Length)] + HuaxiaCityP2[(int)((h >> 16) % (ulong)HuaxiaCityP2.Length)];
            }
        }

        public static string GenerateCulturalDeJureStem(int style, int tier, long seed, HashSet<string> used)
        {
            int s = Mathf.Clamp(style, 0, StyleCount - 1);
            if (tier <= CK3InstitutionSystem.TierCounty)
            {
                return GenerateCulturalCityName(s, seed, used);
            }
            if (tier == CK3InstitutionSystem.TierMarquessate)
            {
                string libMarq = CK3WordLibraryLoader.PickCityName(s, "human", seed ^ 0x4D415251L, used);
                if (!string.IsNullOrEmpty(libMarq))
                {
                    if (used != null) used.Add(libMarq);
                    return libMarq;
                }
                return GenerateCulturalCityName(s, seed ^ 0x4D415251L, used);
            }

            if (tier == CK3InstitutionSystem.TierKingdom && (Hash64(seed, 547L) % 100UL) < 55UL)
            {
                string libRealm = CK3WordLibraryLoader.PickRealmName(s, "human", seed, used);
                if (!string.IsNullOrEmpty(libRealm))
                {
                    if (used != null) used.Add(libRealm);
                    return libRealm;
                }
            }

            string[] pool;
            if (tier == CK3InstitutionSystem.TierDuchy) pool = DuchyStemPools[s];
            else if (tier == CK3InstitutionSystem.TierKingdom) pool = KingdomStemPools[s];
            else if (tier == CK3InstitutionSystem.TierEmpire) pool = EmpireStemPools[s];
            else pool = HegemonyStemPools[s];

            int start = (int)(Hash64(seed, tier * 173L + s * 31L) % (ulong)pool.Length);
            for (int i = 0; i < pool.Length; i++)
            {
                string cand = pool[(start + i) % pool.Length];
                if (used == null || !used.Contains(cand))
                {
                    if (used != null) used.Add(cand);
                    return cand;
                }
            }

            // Fallback with cardinal direction prefix
            string[] dirs = { "东", "西", "南", "北", "上", "下", "大", "新" };
            string baseStem = pool[start];
            for (int d = 0; d < dirs.Length; d++)
            {
                string cand = dirs[d] + baseStem;
                if (used == null || !used.Contains(cand))
                {
                    if (used != null) used.Add(cand);
                    return cand;
                }
            }
            if (used != null) used.Add(baseStem);
            return baseStem;
        }

        public static void GetCityEthnicityStats(City city, out long domCultureId, out string domEthName, out int domStyle, out float domShare, out string breakdownZh)
        {
            domCultureId = -1L;
            domEthName = "未知";
            domStyle = StyleHuaxia;
            domShare = 1f;
            breakdownZh = string.Empty;
            if (city == null || !city.isAlive()) return;

            float now = Time.unscaledTime;
            CityEthCacheEntry cached;
            if (CityEthCache.TryGetValue(city.id, out cached) && cached != null && (now - cached.Timestamp) < 3.0f)
            {
                domCultureId = cached.DomCultureId;
                domEthName = cached.DomEthName;
                domStyle = cached.DomStyle;
                domShare = cached.DomShare;
                breakdownZh = cached.BreakdownZh;
                return;
            }

            CityEthCountScratch.Clear();
            int total = 0;
            if (city.units != null)
            {
                for (int i = 0; i < city.units.Count; i++)
                {
                    Actor u = city.units[i];
                    if (u == null || !u.isAlive()) continue;
                    Culture uc = u.hasCulture() ? u.culture : null;
                    if (uc == null) continue;
                    int cnt;
                    CityEthCountScratch.TryGetValue(uc.id, out cnt);
                    CityEthCountScratch[uc.id] = cnt + 1;
                    total++;
                }
            }

            if (total == 0)
            {
                Culture cc = city.getCulture();
                domStyle = GetOrAssignCultureNamingStyle(cc, city.kingdom);
                domCultureId = cc != null ? cc.id : -1L;
                domEthName = GetOrAssignEthnicityName(cc, city.kingdom);
                domShare = 1f;
                breakdownZh = domEthName + " 100%";
            }
            else
            {
                CityEthSortScratch.Clear();
                foreach (KeyValuePair<long, int> kv in CityEthCountScratch)
                    CityEthSortScratch.Add(kv);
                CityEthSortScratch.Sort(CompareCountPairsDesc);

                long topCid = CityEthSortScratch[0].Key;
                Culture topCult = World.world != null && World.world.cultures != null ? World.world.cultures.get(topCid) : city.getCulture();
                domCultureId = topCid;
                domStyle = GetOrAssignCultureNamingStyle(topCult, city.kingdom);
                domEthName = GetOrAssignEthnicityName(topCult, city.kingdom);
                domShare = Mathf.Clamp01((float)CityEthSortScratch[0].Value / total);

                StringBuilder sb = new StringBuilder(64);
                int show = Math.Min(3, CityEthSortScratch.Count);
                for (int i = 0; i < show; i++)
                {
                    long cid = CityEthSortScratch[i].Key;
                    Culture cObj = World.world != null && World.world.cultures != null ? World.world.cultures.get(cid) : null;
                    string en = GetOrAssignEthnicityName(cObj, city.kingdom);
                    int pct = Mathf.Max(1, Mathf.RoundToInt(100f * CityEthSortScratch[i].Value / total));
                    if (i > 0) sb.Append(" · ");
                    sb.Append(en).Append(' ').Append(pct).Append('%');
                }
                breakdownZh = sb.ToString();
            }

            if (CityEthCache.Count > 512) CityEthCache.Clear();
            CityEthCache[city.id] = new CityEthCacheEntry
            {
                Timestamp = now,
                DomCultureId = domCultureId,
                DomEthName = domEthName,
                DomStyle = domStyle,
                DomShare = domShare,
                BreakdownZh = breakdownZh
            };
        }

        public static List<EthnicityLegendEntry> GetTopWorldEthnicities(int maxCount = 6)
        {
            List<EthnicityLegendEntry> res = new List<EthnicityLegendEntry>(maxCount);
            if (World.world == null || World.world.cities == null || World.world.cities.list == null) return res;

            Dictionary<long, int> popByCult = new Dictionary<long, int>(32);
            Dictionary<long, int> styleByCult = new Dictionary<long, int>(32);
            Dictionary<long, string> nameByCult = new Dictionary<long, string>(32);
            int worldPop = 0;

            List<City> cities = World.world.cities.list;
            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || !c.isAlive()) continue;
                int pop = Math.Max(1, c.getPopulationPeople());
                long domCid;
                string domEth;
                int domStyle;
                float domShare;
                string bd;
                GetCityEthnicityStats(c, out domCid, out domEth, out domStyle, out domShare, out bd);
                long key = domCid > 0L ? domCid : -(long)(domStyle + 1);
                int prev;
                popByCult.TryGetValue(key, out prev);
                popByCult[key] = prev + pop;
                styleByCult[key] = domStyle;
                nameByCult[key] = domEth;
                worldPop += pop;
            }
            if (worldPop <= 0) return res;

            List<KeyValuePair<long, int>> pairs = new List<KeyValuePair<long, int>>(popByCult);
            pairs.Sort(CompareCountPairsDesc);
            int lim = Math.Min(Math.Max(1, maxCount), pairs.Count);
            for (int i = 0; i < lim; i++)
            {
                long key = pairs[i].Key;
                int st = styleByCult[key];
                long cid = key > 0L ? key : -key;
                res.Add(new EthnicityLegendEntry
                {
                    CultureId = key > 0L ? key : -1L,
                    Name = nameByCult[key],
                    Style = st,
                    Color = GetEthnicityColor(cid, st),
                    Pop = pairs[i].Value,
                    WorldShare = (float)pairs[i].Value / worldPop
                });
            }
            return res;
        }

        public static List<CultureSphereLegendEntry> GetWorldCultureSpheres(bool regionalSubMode, int maxCount = 8)
        {
            List<CultureSphereLegendEntry> res = new List<CultureSphereLegendEntry>(maxCount);
            if (World.world == null || World.world.cities == null || World.world.cities.list == null) return res;

            Dictionary<long, int> popByKey = new Dictionary<long, int>(32);
            Dictionary<long, int> citiesByKey = new Dictionary<long, int>(32);
            Dictionary<long, int> styleByKey = new Dictionary<long, int>(32);
            Dictionary<long, string> nameByKey = new Dictionary<long, string>(32);
            int worldPop = 0;

            List<City> cities = World.world.cities.list;
            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || !c.isAlive()) continue;
                Culture cc = c.getCulture();
                int st = GetOrAssignCultureNamingStyle(cc, c.kingdom);
                int pop = Math.Max(1, c.getPopulationPeople());

                long key = regionalSubMode
                    ? (cc != null ? cc.id : -(long)(st + 1))
                    : (long)st;
                string nm = regionalSubMode
                    ? ((cc != null && !string.IsNullOrEmpty(cc.name)) ? cc.name : GetCultureCircleName(st))
                    : GetCultureCircleName(st);

                int prevP, prevC;
                popByKey.TryGetValue(key, out prevP);
                citiesByKey.TryGetValue(key, out prevC);
                popByKey[key] = prevP + pop;
                citiesByKey[key] = prevC + 1;
                styleByKey[key] = st;
                nameByKey[key] = nm;
                worldPop += pop;
            }
            if (worldPop <= 0) return res;

            List<KeyValuePair<long, int>> pairs = new List<KeyValuePair<long, int>>(popByKey);
            pairs.Sort(CompareCountPairsDesc);
            int lim = Math.Min(Math.Max(1, maxCount), pairs.Count);
            for (int i = 0; i < lim; i++)
            {
                long key = pairs[i].Key;
                int st = styleByKey[key];
                Color32 col = regionalSubMode ? GetEthnicityColor(key > 0L ? key : -key, st) : GetCultureSphereColor(st);
                res.Add(new CultureSphereLegendEntry
                {
                    KeyId = key,
                    Name = nameByKey[key],
                    Style = st,
                    Color = col,
                    Cities = citiesByKey[key],
                    Pop = pairs[i].Value,
                    WorldShare = (float)pairs[i].Value / worldPop
                });
            }
            return res;
        }

        private static int CompareCountPairsDesc(KeyValuePair<long, int> a, KeyValuePair<long, int> b)
        {
            return b.Value.CompareTo(a.Value);
        }

        public static string GetRenownTierZh(int renown, bool isRoyal)
        {
            if (renown >= 720 && isRoyal) return "千秋帝胄";
            if (renown >= 420 && isRoyal) return "百年王室";
            if (renown >= 260) return "天下望族";
            if (renown >= 140) return "州郡名门";
            if (renown >= 60) return "地方豪族";
            return "草莽初兴";
        }

        public static List<DynastyHouseRecord> GetAllHouses(int styleFilter = -1, int statusFilter = 0, int sortMode = 0, string searchQuery = null)
        {
            EnsureLoaded();
            if (!_worldSynced) OnWorldReadySync();

            string q = string.IsNullOrEmpty(searchQuery) ? null : searchQuery.Trim();
            List<DynastyHouseRecord> res = new List<DynastyHouseRecord>(HousesById.Count);
            foreach (KeyValuePair<long, DynastyHouseRecord> kv in HousesById)
            {
                DynastyHouseRecord h = kv.Value;
                if (h == null) continue;
                if (styleFilter >= 0 && styleFilter < StyleCount && h.NamingStyle != styleFilter) continue;

                // statusFilter: 0=all, 1=alive, 2=royal(alive+isRoyal), 3=extinct
                if (statusFilter == 1 && !h.IsAlive) continue;
                if (statusFilter == 2 && (!h.IsAlive || !h.IsRoyal)) continue;
                if (statusFilter == 3 && h.IsAlive) continue;

                if (q != null && q.Length > 0)
                {
                    bool hit = (!string.IsNullOrEmpty(h.Name) && h.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                            || (!string.IsNullOrEmpty(h.Surname) && h.Surname.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                            || (!string.IsNullOrEmpty(h.FounderName) && h.FounderName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                            || (!string.IsNullOrEmpty(h.CurrentRealmName) && h.CurrentRealmName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                            || (!string.IsNullOrEmpty(h.CultureName) && h.CultureName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hit && h.RuledRealms != null)
                    {
                        for (int r = 0; r < h.RuledRealms.Count; r++)
                        {
                            if (!string.IsNullOrEmpty(h.RuledRealms[r].RealmName) &&
                                h.RuledRealms[r].RealmName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                hit = true;
                                break;
                            }
                        }
                    }
                    if (!hit) continue;
                }
                res.Add(h);
            }

            // sortMode: 0=Renown desc, 1=FoundedYear asc, 2=Members desc
            if (sortMode == 1)
            {
                res.Sort(delegate (DynastyHouseRecord a, DynastyHouseRecord b)
                {
                    int c = a.FoundedYear.CompareTo(b.FoundedYear);
                    return c != 0 ? c : b.Renown.CompareTo(a.Renown);
                });
            }
            else if (sortMode == 2)
            {
                res.Sort(delegate (DynastyHouseRecord a, DynastyHouseRecord b)
                {
                    int c = b.TotalRecordedMembers.CompareTo(a.TotalRecordedMembers);
                    return c != 0 ? c : b.AliveMemberCount.CompareTo(a.AliveMemberCount);
                });
            }
            else
            {
                res.Sort(delegate (DynastyHouseRecord a, DynastyHouseRecord b)
                {
                    int c = b.IsRoyal.CompareTo(a.IsRoyal);
                    if (c != 0) return c;
                    c = b.IsAlive.CompareTo(a.IsAlive);
                    if (c != 0) return c;
                    c = b.Renown.CompareTo(a.Renown);
                    return c != 0 ? c : a.FoundedYear.CompareTo(b.FoundedYear);
                });
            }

            return res;
        }

        public static DynastyHouseRecord GetHouse(long houseId)
        {
            if (houseId <= 0L) return null;
            EnsureLoaded();
            DynastyHouseRecord h;
            return HousesById.TryGetValue(houseId, out h) ? h : null;
        }

        public static DynastyHouseRecord FindHouseByName(string houseName)
        {
            if (string.IsNullOrEmpty(houseName)) return null;
            EnsureLoaded();
            string clean = houseName.Trim();
            foreach (KeyValuePair<long, DynastyHouseRecord> kv in HousesById)
            {
                DynastyHouseRecord h = kv.Value;
                if (h == null) continue;
                if (string.Equals(h.Name, clean, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(h.Surname, clean, StringComparison.OrdinalIgnoreCase))
                    return h;
            }
            string noShi = StripHouseSuffix(clean);
            if (!string.IsNullOrEmpty(noShi))
            {
                foreach (KeyValuePair<long, DynastyHouseRecord> kv in HousesById)
                {
                    DynastyHouseRecord h = kv.Value;
                    if (h == null) continue;
                    if (string.Equals(h.Surname, noShi, StringComparison.OrdinalIgnoreCase))
                        return h;
                }
            }
            return null;
        }

        public static long FindHouseIdForRealm(long realmId)
        {
            if (realmId <= 0L) return -1L;
            EnsureLoaded();

            // 1. Live kingdom's king clan or royal_clan_id
            if (World.world != null && World.world.kingdoms != null)
            {
                Kingdom live = World.world.kingdoms.get(realmId);
                if (live != null && live.isAlive())
                {
                    if (live.hasKing() && live.king != null && live.king.isAlive() && live.king.hasClan() && live.king.clan != null)
                    {
                        long cid = live.king.clan.id;
                        if (!HousesById.ContainsKey(cid))
                            EnsureHouseFromLiveClan(live.king.clan, GetOrAssignCultureNamingStyle(live.king.culture, live), Date.getCurrentYear());
                        return cid;
                    }
                    if (live.data != null && live.data.royal_clan_id > 0L && HousesById.ContainsKey(live.data.royal_clan_id))
                    {
                        return live.data.royal_clan_id;
                    }
                }
            }

            // 2. Active house currently ruling this realm
            foreach (KeyValuePair<long, DynastyHouseRecord> kv in HousesById)
            {
                DynastyHouseRecord h = kv.Value;
                if (h != null && h.CurrentRealmId == realmId) return h.HouseId;
            }

            // 3. Historical RuledRealms (pick most recent / highest-renown ruling house)
            long bestHid = -1L;
            int bestEnd = -1;
            int bestRenown = -1;
            foreach (KeyValuePair<long, DynastyHouseRecord> kv in HousesById)
            {
                DynastyHouseRecord h = kv.Value;
                if (h == null || h.RuledRealms == null) continue;
                for (int i = 0; i < h.RuledRealms.Count; i++)
                {
                    DynastyRealmTenure r = h.RuledRealms[i];
                    if (r != null && r.RealmId == realmId)
                    {
                        int endSort = r.ToYear <= 0 ? int.MaxValue : r.ToYear;
                        if (endSort > bestEnd || (endSort == bestEnd && h.Renown > bestRenown))
                        {
                            bestEnd = endSort;
                            bestRenown = h.Renown;
                            bestHid = h.HouseId;
                        }
                    }
                }
            }
            return bestHid;
        }

        public static DynastyMemberRecord GetMemberRecord(long actorId)
        {
            if (actorId <= 0L) return null;
            EnsureLoaded();
            DynastyMemberRecord rec;
            return MembersByActorId.TryGetValue(actorId, out rec) ? rec : null;
        }

        public static Actor TryFindLiveActor(long actorId)
        {
            if (actorId <= 0L || World.world == null || World.world.units == null) return null;
            Actor a = World.world.units.get(actorId);
            return (a != null && a.isAlive() && !a.isRekt()) ? a : null;
        }

        public static DynastyHouseRecord BuildHouseViewForFamily(Family family)
        {
            if (family == null || family.data == null) return null;
            EnsureLoaded();

            int curYear = Date.getCurrentYear();
            int foundedYear = family.data.created_time > 0.0
                ? Math.Max(1, curYear - Math.Max(0, Date.getYearsSince(family.data.created_time)))
                : Math.Max(1, curYear);

            long matchedClanId = -1L;
            Culture sampleCult = null;
            Kingdom sampleKingdom = null;
            Actor alphaLive = family.data.alpha_id > 0L ? TryFindLiveActor(family.data.alpha_id) : null;

            List<Actor> liveUnits = new List<Actor>(16);
            if (family.units != null)
            {
                for (int i = 0; i < family.units.Count; i++)
                {
                    Actor u = family.units[i];
                    if (u == null || !u.isAlive() || !u.isSapient()) continue;
                    liveUnits.Add(u);
                    if (sampleCult == null && u.culture != null) sampleCult = u.culture;
                    if (sampleKingdom == null && u.kingdom != null && u.kingdom.isCiv()) sampleKingdom = u.kingdom;
                    if (u.hasClan() && u.clan != null)
                    {
                        if (matchedClanId <= 0L || u == alphaLive || u.isKing() || u.isCityLeader())
                            matchedClanId = u.clan.id;
                    }
                }
            }

            if (sampleKingdom == null && family.data.founder_kingdom_id > 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom fk = World.world.kingdoms.get(family.data.founder_kingdom_id);
                if (fk != null && fk.isAlive() && fk.isCiv()) sampleKingdom = fk;
            }
            if (sampleCult == null && sampleKingdom != null) sampleCult = sampleKingdom.getCulture();
            int style = GetOrAssignCultureNamingStyle(sampleCult, sampleKingdom);

            string famName = !string.IsNullOrEmpty(family.name) ? family.name : "无名世家";
            DynastyHouseRecord house = new DynastyHouseRecord
            {
                HouseId = matchedClanId > 0L ? matchedClanId : -Math.Max(1L, family.id),
                Name = famName,
                Surname = StripHouseSuffix(famName),
                NamingStyle = style,
                CultureId = sampleCult != null ? sampleCult.id : -1L,
                CultureName = (sampleCult != null && !string.IsNullOrEmpty(sampleCult.name)) ? sampleCult.name : GetNamingStyleLabelZh(style),
                CurrentRealmId = sampleKingdom != null ? sampleKingdom.id : family.data.founder_kingdom_id,
                CurrentRealmName = sampleKingdom != null ? (sampleKingdom.name ?? string.Empty) : (family.data.founder_kingdom_name ?? string.Empty),
                FoundedYear = foundedYear,
                FounderActorId = family.data.main_founder_id_1,
                FounderName = family.data.founder_actor_name_1 ?? string.Empty,
                IsAlive = liveUnits.Count > 0,
                Renown = 10 + liveUnits.Count * 8
            };

            HashSet<long> added = new HashSet<long>();
            long f1 = family.data.main_founder_id_1;
            long f2 = family.data.main_founder_id_2;

            // 1. Add living family members
            for (int i = 0; i < liveUnits.Count; i++)
            {
                Actor u = liveUnits[i];
                if (!added.Add(u.id)) continue;
                DynastyMemberRecord m = BuildTransientSnapshotFromLiveActor(u);
                if (m == null) continue;
                m.HouseId = house.HouseId;
                if (u.id == f1 || u.id == f2) m.RoleFlags |= RoleFounder;
                if (u.isKing()) { house.IsRoyal = true; }
                house.Members.Add(m);
            }

            // 2. Pull any archived dead founders / parents from MembersByActorId so dead ancestors show crisp grayscale portraits!
            long[] seedIds = { f1, f2 };
            for (int i = 0; i < seedIds.Length; i++)
            {
                long sid = seedIds[i];
                if (sid <= 0L || added.Contains(sid)) continue;
                DynastyMemberRecord archived;
                if (MembersByActorId.TryGetValue(sid, out archived) && archived != null)
                {
                    added.Add(sid);
                    DynastyMemberRecord clone = CloneMemberForHouseView(archived, house.HouseId);
                    clone.RoleFlags |= RoleFounder;
                    house.Members.Add(clone);
                }
            }

            int initCount = house.Members.Count;
            for (int i = 0; i < initCount; i++)
            {
                long pid = house.Members[i].ParentActorId;
                if (pid <= 0L || added.Contains(pid)) continue;
                DynastyMemberRecord archived;
                if (MembersByActorId.TryGetValue(pid, out archived) && archived != null)
                {
                    added.Add(pid);
                    house.Members.Add(CloneMemberForHouseView(archived, house.HouseId));
                }
            }

            // 3. Ensure primary founder exists as root node even if they died before any clan existed
            if (f1 > 0L && !added.Contains(f1) && !string.IsNullOrEmpty(family.data.founder_actor_name_1))
            {
                added.Add(f1);
                string founderSpecies = !string.IsNullOrEmpty(family.data.species_id) ? family.data.species_id : "human";
                string founderHex = (sampleKingdom != null && sampleKingdom.getColor() != null)
                    ? ColorUtility.ToHtmlStringRGB(sampleKingdom.getColor().getColorMain())
                    : "C9A85C";
                house.Members.Add(new DynastyMemberRecord
                {
                    ActorId = f1,
                    HouseId = house.HouseId,
                    Name = family.data.founder_actor_name_1,
                    ParentActorId = -1L,
                    Generation = 1,
                    IsDead = true,
                    BirthYear = foundedYear,
                    DeathYear = Math.Max(foundedYear, curYear - 1),
                    DeathCauseZh = "卒",
                    RoleFlags = RoleFounder,
                    RealmId = house.CurrentRealmId,
                    RealmName = house.CurrentRealmName,
                    AssetId = founderSpecies,
                    HeadId = -1,
                    PhenotypeIdx = 0,
                    PhenotypeShade = 0,
                    ColorHex = founderHex
                });
            }

            // 4. Repair parent links so every child links cleanly to an in-family parent
            for (int i = 0; i < house.Members.Count; i++)
            {
                DynastyMemberRecord m = house.Members[i];
                if (m.ActorId == f1 || m.ActorId == f2) { m.ParentActorId = -1L; continue; }
                if (m.ParentActorId > 0L && added.Contains(m.ParentActorId)) continue;
                Actor liveU = TryFindLiveActor(m.ActorId);
                if (liveU != null && liveU.data != null)
                {
                    if (liveU.data.parent_id_1 > 0L && added.Contains(liveU.data.parent_id_1))
                        m.ParentActorId = liveU.data.parent_id_1;
                    else if (liveU.data.parent_id_2 > 0L && added.Contains(liveU.data.parent_id_2))
                        m.ParentActorId = liveU.data.parent_id_2;
                    else if (f1 > 0L && added.Contains(f1))
                        m.ParentActorId = f1;
                }
                else if (f1 > 0L && added.Contains(f1))
                {
                    m.ParentActorId = f1;
                }
            }

            RecomputeHouseGenerations(house);

            int living = 0;
            int maxGen = 1;
            DynastyMemberRecord bestHead = null;
            for (int i = 0; i < house.Members.Count; i++)
            {
                DynastyMemberRecord m = house.Members[i];
                if (!m.IsDead)
                {
                    living++;
                    if (alphaLive != null && m.ActorId == alphaLive.id) bestHead = m;
                    else if (bestHead == null || (alphaLive == null && m.FinalAge > bestHead.FinalAge)) bestHead = m;
                }
                if (m.Generation > maxGen) maxGen = m.Generation;
            }
            house.AliveMemberCount = living;
            house.TotalRecordedMembers = house.Members.Count;
            if (bestHead != null)
            {
                house.HeadActorId = bestHead.ActorId;
                bestHead.RoleFlags |= RoleChief;
            }
            if (matchedClanId > 0L)
            {
                DynastyHouseRecord clanH;
                if (HousesById.TryGetValue(matchedClanId, out clanH) && clanH != null)
                {
                    house.Renown = clanH.Renown;
                    house.RuledRealms = clanH.RuledRealms;
                    house.Events = clanH.Events;
                }
            }
            return house;
        }

        private static DynastyMemberRecord CloneMemberForHouseView(DynastyMemberRecord src, long houseId)
        {
            return new DynastyMemberRecord
            {
                ActorId = src.ActorId,
                HouseId = houseId,
                Name = src.Name,
                ParentActorId = src.ParentActorId,
                Generation = src.Generation,
                IsFemale = src.IsFemale,
                IsDead = src.IsDead,
                BirthYear = src.BirthYear,
                DeathYear = src.DeathYear,
                FinalAge = src.FinalAge,
                Kills = src.Kills,
                RoleFlags = src.RoleFlags,
                RealmId = src.RealmId,
                RealmName = src.RealmName,
                DeathCauseZh = src.DeathCauseZh,
                ReignFromYear = src.ReignFromYear,
                ReignToYear = src.ReignToYear,
                AssetId = src.AssetId,
                HeadId = src.HeadId,
                PhenotypeIdx = src.PhenotypeIdx,
                PhenotypeShade = src.PhenotypeShade,
                ColorHex = src.ColorHex,
                SpouseActorId = src.SpouseActorId,
                SpouseName = src.SpouseName
            };
        }

        private static void SyncAllCityLeadersHaveClans(int curYear, bool recordEvents)
        {
            if (World.world == null || World.world.cities == null || World.world.cities.list == null || World.world.clans == null)
                return;
            List<City> cities = World.world.cities.list;
            for (int i = 0; i < cities.Count; i++)
            {
                City c = cities[i];
                if (c == null || !c.isAlive() || c.leader == null || !c.leader.isAlive()) continue;
                if (c.kingdom == null || !c.kingdom.isAlive() || !c.kingdom.isCiv() || c.kingdom.wild) continue;
                EnsureCityLeaderClan(c, c.leader, recordEvents);
            }
        }

        private static void EnsureCityLeaderClan(City city, Actor leader, bool recordEvent)
        {
            if (!TabletopConfig.Enabled || city == null || !city.isAlive()) return;
            if (leader == null || !leader.isAlive() || !leader.isSapient()) return;
            if (city.kingdom == null || !city.kingdom.isAlive() || !city.kingdom.isCiv() || city.kingdom.wild) return;
            if (World.world == null || World.world.clans == null) return;

            EnsureLoaded();
            int curYear = Date.getCurrentYear();
            bool createdNow = false;

            if (!leader.hasClan() || leader.clan == null)
            {
                Clan inheritedClan = TryFindLivingParentClan(leader);
                if (inheritedClan != null && inheritedClan.isAlive())
                {
                    leader.setClan(inheritedClan);
                }
                else
                {
                    Clan newCl = World.world.clans.newClan(leader, true);
                    createdNow = newCl != null;
                }
            }

            if (leader.hasClan() && leader.clan != null)
            {
                Culture cult = leader.clan.getClanCulture() ?? leader.culture ?? city.getCulture();
                int style = GetOrAssignCultureNamingStyle(cult, city.kingdom);
                DynastyHouseRecord h = EnsureHouseFromLiveClan(leader.clan, style, curYear);
                if (h != null)
                {
                    SyncActorNameWithHouse(leader, h);
                    DynastyMemberRecord mr = UpsertMemberFromLiveActor(leader, h, curYear);
                    if (mr != null) mr.RoleFlags |= RoleLeader;

                    if (recordEvent || createdNow)
                    {
                        string cityNm = !string.IsNullOrEmpty(city.name) ? city.name : "未知城邑";
                        string summary = createdNow
                            ? string.Format("{0} 出任「{1}」伯国领主，开创地方名门。", leader.getName(), cityNm)
                            : string.Format("{0} 出任「{1}」伯国领主。", leader.getName(), cityNm);
                        bool dup = false;
                        for (int i = h.Events.Count - 1; i >= 0 && i >= h.Events.Count - 4; i--)
                        {
                            if (h.Events[i].Year == curYear && string.Equals(h.Events[i].SummaryZh, summary, StringComparison.Ordinal))
                            {
                                dup = true;
                                break;
                            }
                        }
                        if (!dup)
                        {
                            AppendEvent(h, curYear, "领主封邑", summary, city.kingdom.id);
                        }
                    }
                    StateVersion++;
                }
            }
        }

        private static Clan TryFindLivingParentClan(Actor actor)
        {
            if (actor == null || actor.data == null || World.world == null || World.world.clans == null) return null;
            long[] pids = { actor.data.parent_id_1, actor.data.parent_id_2 };
            for (int i = 0; i < pids.Length; i++)
            {
                long pid = pids[i];
                if (pid <= 0L) continue;
                Actor pLive = TryFindLiveActor(pid);
                if (pLive != null && pLive.isAlive() && pLive.hasClan() && pLive.clan != null && pLive.clan.isAlive())
                    return pLive.clan;
                DynastyMemberRecord pRec;
                if (MembersByActorId.TryGetValue(pid, out pRec) && pRec != null && pRec.HouseId > 0L)
                {
                    Clan cl = World.world.clans.get(pRec.HouseId);
                    if (cl != null && cl.isAlive()) return cl;
                }
            }
            return null;
        }

        public static DynastyMemberRecord BuildTransientSnapshotFromLiveActor(Actor actor)
        {
            if (actor == null || actor.data == null) return null;
            int curYear = Date.getCurrentYear();
            int age = actor.getAge();
            long houseId = (actor.hasClan() && actor.clan != null) ? actor.clan.id : -1L;
            DynastyMemberRecord m = new DynastyMemberRecord
            {
                ActorId = actor.id,
                HouseId = houseId,
                Name = actor.getName() ?? string.Empty,
                ParentActorId = ResolveParentId(actor, houseId),
                Generation = 1,
                IsFemale = actor.data.sex == ActorSex.Female,
                IsDead = !actor.isAlive() || actor.isRekt(),
                BirthYear = Math.Max(1, curYear - Math.Max(0, age)),
                DeathYear = 0,
                FinalAge = age,
                Kills = actor.data.kills,
                RoleFlags = ComputeRoleFlags(actor, null),
                RealmId = (actor.kingdom != null && actor.kingdom.isCiv()) ? actor.kingdom.id : -1L,
                RealmName = (actor.kingdom != null && actor.kingdom.isCiv()) ? (actor.kingdom.name ?? string.Empty) : string.Empty
            };
            CaptureVisualFingerprint(actor, m);
            CaptureSpouseInfo(actor, m);
            return m;
        }

        // =====================================================================
        // Harmony Patches (NameGenerator, Culture, ClanManager, Actor)
        // =====================================================================

        [HarmonyPatch(typeof(NameGenerator), "generateName", new Type[] { typeof(Actor), typeof(MetaType), typeof(long), typeof(ActorSex) })]
        public static class Patch_NameGenerator_GenerateName
        {
            public static bool Prefix(Actor pActor, MetaType pType, long pSeed, ActorSex pSex, ref string __result)
            {
                if (!TabletopConfig.Enabled || pActor == null || !pActor.isSapient()) return true;
                if (pType != MetaType.Unit && pType != MetaType.Clan && pType != MetaType.Family &&
                    pType != MetaType.Culture && pType != MetaType.City && pType != MetaType.Kingdom &&
                    pType != MetaType.Religion && pType != MetaType.Language)
                    return true;

                try
                {
                    long seed = pSeed != 0L ? pSeed : (pActor.id * 31L + (long)pType * 997L + Environment.TickCount);
                    string speciesId = (pActor.asset != null && !string.IsNullOrEmpty(pActor.asset.id)) ? pActor.asset.id : "human";
                    bool nonHuman = !string.Equals(speciesId, "human", StringComparison.OrdinalIgnoreCase);

                    if (pType == MetaType.Culture)
                    {
                        // CRITICAL: If the culture founder ALREADY has a Clan, Language, or Kingdom style
                        // (e.g. an Indian Clan/Language already spawned before createCulture), inherit THAT exact style
                        // so Clan + Culture + Ethnicity + Language + Script stay 100% unified!
                        int cStyle = -1;
                        if (pActor.hasClan() && pActor.clan != null)
                        {
                            DynastyHouseRecord existingH;
                            if (HousesById.TryGetValue(pActor.clan.id, out existingH) && existingH != null && existingH.NamingStyle >= 0 && existingH.NamingStyle < StyleCount)
                                cStyle = existingH.NamingStyle;
                        }
                        if (cStyle < 0)
                        {
                            Language aLang = pActor.language ?? (pActor.city != null ? pActor.city.getLanguage() : null) ?? (pActor.kingdom != null ? pActor.kingdom.getLanguage() : null);
                            int langSt;
                            if (CK3WanguoMetaSystem.TryGetExistingLanguageStyle(aLang, out langSt))
                                cStyle = langSt;
                        }
                        if (cStyle < 0 && pActor.kingdom != null && !pActor.kingdom.isRekt())
                        {
                            KingdomInstitution ki = CK3InstitutionSystem.GetInfo(pActor.kingdom);
                            if (ki != null && ki.ArchStyle >= 0 && ki.ArchStyle < CK3InstitutionSystem.ArchStyleCount)
                                cStyle = ArchStyleToNamingStyle(ki.ArchStyle);
                        }
                        if (cStyle < 0)
                        {
                            cStyle = PickBalancedStyleForNewCulture(pActor, seed);
                        }
                        if (PendingCultureStyleBySeed.Count > 256) PendingCultureStyleBySeed.Clear();
                        if (PendingCultureStyleByActor.Count > 256) PendingCultureStyleByActor.Clear();
                        PendingCultureStyleBySeed[seed] = cStyle;
                        if (pSeed != 0L) PendingCultureStyleBySeed[pSeed] = cStyle;
                        PendingCultureStyleByActor[pActor.id] = cStyle;

                        string cn = null;
                        if (nonHuman || (Hash64(seed, 601L) % 100UL) < 60UL)
                        {
                            ReserveArchiveNames();
                            cn = CK3WordLibraryLoader.PickCultureName(cStyle, speciesId, seed, UsedCultureNames);
                        }
                        if (string.IsNullOrEmpty(cn))
                        {
                            cn = PickUniqueCultureName(cStyle, seed);
                        }
                        if (!string.IsNullOrEmpty(cn))
                        {
                            UsedCultureNames.Add(cn);
                            __result = cn;
                            return false;
                        }
                        return true;
                    }

                    int style = ResolveActorNamingStyle(pActor, seed);

                    if (pType == MetaType.Religion)
                    {
                        string rn = CK3WanguoMetaSystem.GenerateCulturalReligionName(style, seed);
                        if (!string.IsNullOrEmpty(rn))
                        {
                            __result = rn;
                            return false;
                        }
                        return true;
                    }

                    if (pType == MetaType.Language)
                    {
                        Culture effCultL = pActor.culture ?? (pActor.city != null ? pActor.city.getCulture() : null) ?? (pActor.kingdom != null ? pActor.kingdom.getCulture() : null);
                        string ln = CK3WanguoMetaSystem.GenerateCulturalLanguageName(style, effCultL, seed);
                        if (!string.IsNullOrEmpty(ln))
                        {
                            __result = ln;
                            return false;
                        }
                        return true;
                    }

                    if (pType == MetaType.City)
                    {
                        WorldTile tile = pActor.current_tile;
                        TileTypeBase tt = tile != null ? tile.Type : null;
                        bool isCoast = tile != null && tile.zone != null && tile.zone.tiles_with_liquid > 8;
                        bool isMtn = tt != null && (tt.mountains || tt.rocks);
                        bool isDes = tt != null && tt.sand;
                        bool isFor = tt != null && tt.id != null && tt.id.IndexOf("forest", StringComparison.OrdinalIgnoreCase) >= 0;
                        string cityNm = GenerateCulturalCityName(style, seed, UsedCityNames, isCoast, isMtn, isDes, isFor, speciesId);
                        if (!string.IsNullOrEmpty(cityNm))
                        {
                            __result = cityNm;
                            return false;
                        }
                        return true;
                    }

                    if (pType == MetaType.Kingdom)
                    {
                        string kStem = null;
                        if (nonHuman || (Hash64(seed, 617L) % 100UL) < 60UL)
                        {
                            kStem = CK3WordLibraryLoader.PickRealmName(style, speciesId, seed, UsedKingdomNames);
                            if (!string.IsNullOrEmpty(kStem)) UsedKingdomNames.Add(kStem);
                        }
                        if (string.IsNullOrEmpty(kStem))
                        {
                            kStem = GenerateCulturalDeJureStem(style, CK3InstitutionSystem.TierKingdom, seed, UsedKingdomNames);
                        }
                        if (!string.IsNullOrEmpty(kStem))
                        {
                            __result = kStem;
                            return false;
                        }
                        return true;
                    }

                    if (pType == MetaType.Clan)
                    {
                        string preferredSurname = ExtractSurnameFromActorName(pActor.getName(), style);
                        string hn = PickUniqueHouseName(style, seed, preferredSurname, speciesId);
                        if (!string.IsNullOrEmpty(hn))
                        {
                            UsedHouseNames.Add(hn);
                            __result = hn;
                            return false;
                        }
                        return true;
                    }

                    if (pType == MetaType.Family)
                    {
                        string fam = GenerateFamilyName(style, pActor, seed, speciesId);
                        if (!string.IsNullOrEmpty(fam))
                        {
                            __result = fam;
                            return false;
                        }
                        return true;
                    }

                    // MetaType.Unit
                    ActorSex sex = pSex != ActorSex.None ? pSex : (pActor.data != null ? pActor.data.sex : ActorSex.Male);
                    string surname = ResolveInheritedSurname(pActor, ref style);
                    bool isNoble = !string.IsNullOrEmpty(surname) || pActor.isKing() || pActor.hasClan();
                    string unitName = GenerateUnitName(style, surname, sex, seed, isNoble, speciesId);
                    if (!string.IsNullOrEmpty(unitName))
                    {
                        __result = unitName;
                        return false;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] NameGenerator patch fallback: " + ex.Message);
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(Culture), "createCulture", new Type[] { typeof(Actor), typeof(bool) })]
        public static class Patch_Culture_CreateCulture
        {
            public static void Postfix(Culture __instance, Actor pActor)
            {
                if (!TabletopConfig.Enabled || __instance == null || pActor == null || !pActor.isSapient()) return;
                try
                {
                    int pendingStyle;
                    bool hasPending = false;
                    if (PendingCultureStyleBySeed.TryGetValue(__instance.id, out pendingStyle))
                    {
                        PendingCultureStyleBySeed.Remove(__instance.id);
                        hasPending = true;
                    }
                    else if (PendingCultureStyleByActor.TryGetValue(pActor.id, out pendingStyle))
                    {
                        PendingCultureStyleByActor.Remove(pActor.id);
                        hasPending = true;
                    }
                    if (hasPending && pendingStyle >= 0 && pendingStyle < StyleCount && __instance.data != null)
                    {
                        __instance.data.set(KeyCultureStyle, pendingStyle);
                        CultureStyleCache[__instance.id] = pendingStyle;
                    }

                    int style = GetOrAssignCultureNamingStyle(__instance, pActor.kingdom);
                    GetOrAssignEthnicityName(__instance, pActor.kingdom);
                    if (__instance.data != null && !__instance.data.custom_name &&
                        (IsAsciiGibberish(__instance.name) || IsMismatchedHuaxiaName(__instance.name, style)))
                    {
                        string spId = (pActor.asset != null && !string.IsNullOrEmpty(pActor.asset.id)) ? pActor.asset.id : "human";
                        ReserveArchiveNames();
                        string cn = CK3WordLibraryLoader.PickCultureName(style, spId, __instance.id, UsedCultureNames);
                        if (string.IsNullOrEmpty(cn)) cn = PickUniqueCultureName(style, __instance.id);
                        if (!string.IsNullOrEmpty(cn))
                        {
                            __instance.setName(cn, pTrack: false);
                            UsedCultureNames.Add(cn);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] Culture.createCulture patch warning: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(ClanManager), "newClan", new Type[] { typeof(Actor), typeof(bool) })]
        public static class Patch_ClanManager_NewClan
        {
            public static void Postfix(Actor pFounder, Clan __result)
            {
                if (!TabletopConfig.Enabled || __result == null || pFounder == null || !pFounder.isSapient()) return;
                try
                {
                    EnsureLoaded();
                    int curYear = Date.getCurrentYear();
                    Culture cult = __result.getClanCulture() ?? pFounder.culture;
                    int style = GetOrAssignCultureNamingStyle(cult, pFounder.kingdom);

                    if (__result.data != null && !__result.data.custom_name && IsAsciiGibberish(__result.name))
                    {
                        string pref = ExtractSurnameFromActorName(pFounder.getName(), style);
                        string hn = PickUniqueHouseName(style, __result.id, pref);
                        if (!string.IsNullOrEmpty(hn))
                        {
                            __result.setName(hn, pTrack: false);
                            UsedHouseNames.Add(hn);
                        }
                    }

                    DynastyHouseRecord h = EnsureHouseFromLiveClan(__result, style, curYear);
                    if (h != null)
                    {
                        SyncActorNameWithHouse(pFounder, h);
                        DynastyMemberRecord fm = UpsertMemberFromLiveActor(pFounder, h, curYear);
                        if (fm != null)
                        {
                            fm.Generation = 1;
                            fm.RoleFlags |= RoleFounder;
                            h.FounderActorId = pFounder.id;
                            h.FounderName = fm.Name;
                        }
                        if (__result.units != null)
                        {
                            for (int i = 0; i < __result.units.Count; i++)
                            {
                                Actor u = __result.units[i];
                                if (u == null || !u.isAlive() || u == pFounder || !u.isSapient()) continue;
                                SyncActorNameWithHouse(u, h);
                                UpsertMemberFromLiveActor(u, h, curYear);
                            }
                        }
                        RecalcHouseSummary(h, __result, curYear);
                        StateVersion++;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] ClanManager.newClan patch warning: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(City), "setLeader", new Type[] { typeof(Actor), typeof(bool) })]
        public static class Patch_City_SetLeader
        {
            public static void Postfix(City __instance, Actor pActor, bool pNew)
            {
                if (!TabletopConfig.Enabled || __instance == null || pActor == null) return;
                try
                {
                    EnsureCityLeaderClan(__instance, pActor, recordEvent: pNew);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] City.setLeader patch warning: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(Actor), "setClan", new Type[] { typeof(Clan) })]
        public static class Patch_Actor_SetClan
        {
            public static void Postfix(Actor __instance, Clan pObject)
            {
                if (!TabletopConfig.Enabled || __instance == null || pObject == null || !__instance.isSapient()) return;
                try
                {
                    EnsureLoaded();
                    int curYear = Date.getCurrentYear();
                    Culture cult = pObject.getClanCulture() ?? __instance.culture;
                    int style = GetOrAssignCultureNamingStyle(cult, __instance.kingdom);
                    DynastyHouseRecord h = EnsureHouseFromLiveClan(pObject, style, curYear);
                    if (h == null) return;

                    SyncActorNameWithHouse(__instance, h);
                    UpsertMemberFromLiveActor(__instance, h, curYear);
                    StateVersion++;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] Actor.setClan patch warning: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(Actor), "die", new Type[] { typeof(bool), typeof(AttackType), typeof(bool), typeof(bool) })]
        public static class Patch_Actor_Die
        {
            public static void Prefix(Actor __instance, AttackType pType)
            {
                if (!TabletopConfig.Enabled || __instance == null || __instance.data == null) return;
                // O(1) fast path: skip untracked commoners immediately!
                bool hasClan = __instance.hasClan() && __instance.clan != null;
                bool important = hasClan || __instance.isKing() || __instance.isCityLeader() || MembersByActorId.ContainsKey(__instance.id);
                if (!important) return;

                try
                {
                    EnsureLoaded();
                    int curYear = Date.getCurrentYear();
                    DynastyMemberRecord rec;
                    if (!MembersByActorId.TryGetValue(__instance.id, out rec))
                    {
                        if (!__instance.isSapient()) return;
                        DynastyHouseRecord h = null;
                        if (hasClan)
                        {
                            int st = GetOrAssignCultureNamingStyle(__instance.clan.getClanCulture() ?? __instance.culture, __instance.kingdom);
                            h = EnsureHouseFromLiveClan(__instance.clan, st, curYear);
                        }
                        rec = UpsertMemberFromLiveActor(__instance, h, curYear);
                    }
                    if (rec == null) return;

                    // Lock final live visual fingerprint & combat/reign stats right before death
                    CaptureVisualFingerprint(__instance, rec);
                    CaptureSpouseInfo(__instance, rec);
                    rec.Name = __instance.getName() ?? rec.Name;
                    rec.IsDead = true;
                    rec.DeathYear = curYear;
                    rec.FinalAge = Math.Max(rec.FinalAge, __instance.getAge());
                    rec.Kills = Math.Max(rec.Kills, __instance.data.kills);
                    rec.DeathCauseZh = MapAttackTypeToDeathCauseZh(pType, rec.FinalAge);
                    rec.RoleFlags |= ComputeRoleFlags(__instance, null);
                    if (rec.ReignFromYear > 0 && rec.ReignToYear <= 0) rec.ReignToYear = curYear;

                    DynastyHouseRecord house;
                    if (rec.HouseId > 0L && HousesById.TryGetValue(rec.HouseId, out house) && house != null)
                    {
                        bool isNotable = (rec.RoleFlags & (RoleKing | RoleFounder | RoleChief)) != 0 || rec.ActorId == house.HeadActorId;
                        if (isNotable)
                        {
                            string title = (rec.RoleFlags & RoleKing) != 0 ? "君主"
                                : ((rec.RoleFlags & RoleFounder) != 0 ? "始祖" : "家主");
                            AppendEvent(house, curYear, "薨逝",
                                string.Format("{0} {1} {2}（享年 {3} 岁）。", title, rec.Name, rec.DeathCauseZh, rec.FinalAge),
                                rec.RealmId);
                        }
                        if (house.AliveMemberCount > 0) house.AliveMemberCount--;
                        StateVersion++;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] Actor.die patch warning: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(ClanManager), "removeObject", new Type[] { typeof(Clan) })]
        public static class Patch_ClanManager_RemoveObject
        {
            public static void Postfix(Clan pClan)
            {
                if (!TabletopConfig.Enabled || pClan == null) return;
                try
                {
                    EnsureLoaded();
                    DynastyHouseRecord h;
                    if (!HousesById.TryGetValue(pClan.id, out h) || h == null) return;
                    if (!h.IsAlive) return;

                    int curYear = Date.getCurrentYear();
                    MarkHouseExtinct(h, curYear);
                    StateVersion++;
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[CK3TabletopMod] ClanManager.removeObject patch warning: " + ex.Message);
                }
            }
        }

        // =====================================================================
        // Core Synchronization, Renown & Marriage Detection
        // =====================================================================

        private static void RefreshHousesAndRealms(int curYear, bool recordEvents)
        {
            if (World.world == null || SmoothLoader.isLoading()) return;
            var registry = World.world.clans;
            if (registry?.list != null)
            {
                List<Clan> clans = registry.list;
                for (int i = 0; i < clans.Count; i++)
                {
                    Clan cl = clans[i];
                    if (cl == null || !cl.isAlive() || cl.data == null || registry.get(cl.id) != cl) continue;

                    Culture cult = cl.getClanCulture();
                    Kingdom k = FindKingdomForClan(cl);
                    int style = GetOrAssignCultureNamingStyle(cult, k);
                    DynastyHouseRecord h = EnsureHouseFromLiveClan(cl, style, curYear);
                    if (h == null) continue;

                    // Update living members & appearance fingerprints
                    if (cl.units != null)
                    {
                        for (int u = 0; u < cl.units.Count; u++)
                        {
                            Actor a = cl.units[u];
                            if (a == null || !a.isAlive() || !a.isSapient()) continue;
                            UpsertMemberFromLiveActor(a, h, curYear);
                        }
                    }

                    // Mark missing members as dead if somehow missed die()
                    if (h.Members != null)
                    {
                        for (int m = 0; m < h.Members.Count; m++)
                        {
                            DynastyMemberRecord rec = h.Members[m];
                            if (rec == null || rec.IsDead) continue;
                            Actor live = TryFindLiveActor(rec.ActorId);
                            if (live == null)
                            {
                                rec.IsDead = true;
                                if (rec.DeathYear <= 0) rec.DeathYear = curYear;
                                if (string.IsNullOrEmpty(rec.DeathCauseZh)) rec.DeathCauseZh = "卒";
                                if (rec.ReignFromYear > 0 && rec.ReignToYear <= 0) rec.ReignToYear = curYear;
                            }
                        }
                    }

                    RecalcHouseSummary(h, cl, curYear);
                }
            }
            else return;

            // New clans are registered before checkLists updates the display list.
            // Only an absent or dead registered clan confirms extinction.
            foreach (DynastyHouseRecord house in HousesById.Values)
            {
                if (house == null || !house.IsAlive) continue;
                Clan registered = registry.get(house.HouseId);
                if (registered == null || !registered.isAlive()) MarkHouseExtinct(house, curYear);
            }

            // Reset current royal markers before scanning active kingdoms
            Dictionary<long, long> prevRealmByHouse = new Dictionary<long, long>(HousesById.Count);
            foreach (KeyValuePair<long, DynastyHouseRecord> kv in HousesById)
            {
                DynastyHouseRecord h = kv.Value;
                if (h == null) continue;
                prevRealmByHouse[h.HouseId] = h.CurrentRealmId;
                h.IsRoyal = false;
                h.CurrentRealmId = -1L;
                h.CurrentRealmName = string.Empty;
            }

            // Scan living kingdoms -> update RuledRealms, royal flags, king reigns & events
            if (World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                List<Kingdom> ks = World.world.kingdoms.list;
                for (int i = 0; i < ks.Count; i++)
                {
                    Kingdom k = ks[i];
                    if (k == null || !k.isAlive() || !k.isCiv() || k.wild) continue;
                    if (!k.hasKing() || k.king == null || !k.king.isAlive()) continue;
                    Actor king = k.king;
                    if (!king.hasClan() || king.clan == null) continue;

                    DynastyHouseRecord h;
                    if (!HousesById.TryGetValue(king.clan.id, out h) || h == null)
                    {
                        int st = GetOrAssignCultureNamingStyle(king.clan.getClanCulture() ?? king.culture, k);
                        h = EnsureHouseFromLiveClan(king.clan, st, curYear);
                    }
                    if (h == null) continue;

                    KingdomInstitution kInfo = CK3InstitutionSystem.GetInfo(k);
                    int tier = kInfo != null ? Math.Max(kInfo.Tier, kInfo.PrimaryTitleTier) : CK3InstitutionSystem.TierCounty;
                    int cities = k.countCities();

                    h.IsRoyal = true;
                    if (h.CurrentRealmId <= 0L || cities > 0)
                    {
                        h.CurrentRealmId = k.id;
                        h.CurrentRealmName = k.name ?? string.Empty;
                    }

                    DynastyMemberRecord kingRec = UpsertMemberFromLiveActor(king, h, curYear);
                    if (kingRec != null)
                    {
                        kingRec.RoleFlags |= RoleKing;
                        kingRec.RealmId = k.id;
                        kingRec.RealmName = k.name ?? string.Empty;
                        if (kingRec.ReignFromYear <= 0) kingRec.ReignFromYear = curYear;
                        kingRec.ReignToYear = 0;
                    }

                    DynastyRealmTenure openTenure = null;
                    for (int ri = h.RuledRealms.Count - 1; ri >= 0; ri--)
                    {
                        DynastyRealmTenure t = h.RuledRealms[ri];
                        if (t != null && t.RealmId == k.id && t.ToYear <= 0)
                        {
                            openTenure = t;
                            break;
                        }
                    }

                    if (openTenure == null)
                    {
                        openTenure = new DynastyRealmTenure
                        {
                            RealmId = k.id,
                            RealmName = k.name ?? string.Empty,
                            FromYear = curYear,
                            ToYear = 0,
                            MaxTier = tier,
                            PeakCities = cities
                        };
                        h.RuledRealms.Add(openTenure);
                        if (recordEvents)
                        {
                            AppendEvent(h, curYear, "登基",
                                string.Format("{0} 登临【{1}】君位，开启本族御极新章。", king.getName() ?? h.Name, k.name),
                                k.id);
                        }
                    }
                    else
                    {
                        openTenure.RealmName = k.name ?? openTenure.RealmName;
                        if (tier > openTenure.MaxTier)
                        {
                            int oldTier = openTenure.MaxTier;
                            openTenure.MaxTier = tier;
                            if (recordEvents && tier >= CK3InstitutionSystem.TierEmpire && oldTier < CK3InstitutionSystem.TierEmpire)
                            {
                                AppendEvent(h, curYear, "称帝",
                                    string.Format("{0} 晋升{1}位阶，{2} 晋身皇室帝胄！", k.name, CK3InstitutionSystem.TierLabel(tier), h.Name),
                                    k.id);
                            }
                        }
                        if (cities > openTenure.PeakCities) openTenure.PeakCities = cities;
                    }
                }
            }

            // Seal closed RuledRealms tenures & recompute Renown
            foreach (KeyValuePair<long, DynastyHouseRecord> kv in HousesById)
            {
                DynastyHouseRecord h = kv.Value;
                if (h == null) continue;
                for (int ri = 0; ri < h.RuledRealms.Count; ri++)
                {
                    DynastyRealmTenure t = h.RuledRealms[ri];
                    if (t == null || t.ToYear > 0) continue;
                    bool stillRuling = false;
                    if (h.IsAlive && World.world.kingdoms != null)
                    {
                        Kingdom rk = World.world.kingdoms.get(t.RealmId);
                        if (rk != null && rk.isAlive() && rk.hasKing() && rk.king != null && rk.king.isAlive() &&
                            rk.king.hasClan() && rk.king.clan != null && rk.king.clan.id == h.HouseId)
                        {
                            stillRuling = true;
                        }
                    }
                    if (!stillRuling)
                    {
                        t.ToYear = curYear;
                        long prevRid;
                        if (recordEvents && h.IsAlive && prevRealmByHouse.TryGetValue(h.HouseId, out prevRid) && prevRid == t.RealmId)
                        {
                            AppendEvent(h, curYear, "失位",
                                string.Format("{0} 失去【{1}】王统，宗室退守地方。", h.Name, t.RealmName),
                                t.RealmId);
                        }
                    }
                }

                h.Renown = ComputeHouseRenown(h, curYear);
            }
        }

        private static void DetectMarriagesYearly(int curYear)
        {
            if (World.world == null) return;

            // 1. Cross-house Actor.lover bonds
            if (World.world.clans != null && World.world.clans.list != null)
            {
                List<Clan> clans = World.world.clans.list;
                for (int i = 0; i < clans.Count; i++)
                {
                    Clan cl = clans[i];
                    if (cl == null || !cl.isAlive() || cl.units == null) continue;
                    DynastyHouseRecord ha;
                    if (!HousesById.TryGetValue(cl.id, out ha) || ha == null) continue;

                    for (int u = 0; u < cl.units.Count; u++)
                    {
                        Actor a = cl.units[u];
                        if (a == null || !a.isAlive() || !a.hasLover() || a.lover == null || !a.lover.isAlive()) continue;
                        Actor b = a.lover;
                        if (!b.hasClan() || b.clan == null || b.clan.id == cl.id) continue;
                        DynastyHouseRecord hb;
                        if (!HousesById.TryGetValue(b.clan.id, out hb) || hb == null) continue;

                        long pairKey = MakeHousePairKey(ha.HouseId, hb.HouseId);
                        if (SeenMarriagePairs.Add(pairKey))
                        {
                            string sumA = string.Format("{0} 与 {1}（{2}）缔结姻亲。", a.getName(), b.getName(), hb.Name);
                            string sumB = string.Format("{0} 与 {1}（{2}）缔结姻亲。", b.getName(), a.getName(), ha.Name);
                            AddMarriageRecord(ha, curYear, hb.HouseId, hb.Name, sumA);
                            AddMarriageRecord(hb, curYear, ha.HouseId, ha.Name, sumB);
                            AppendEvent(ha, curYear, "联姻", sumA, ha.CurrentRealmId);
                            AppendEvent(hb, curYear, "联姻", sumB, hb.CurrentRealmId);
                        }
                    }
                }
            }

            // 2. Diplomatic Royal Marriages from CK3PersonalDiplomacySystem
            if (World.world.kingdoms != null && World.world.kingdoms.list != null)
            {
                List<Kingdom> ks = World.world.kingdoms.list;
                for (int i = 0; i < ks.Count; i++)
                {
                    Kingdom ka = ks[i];
                    if (ka == null || !ka.isAlive() || !ka.isCiv() || !ka.hasKing() || ka.king == null || !ka.king.hasClan() || ka.king.clan == null)
                        continue;
                    for (int j = i + 1; j < ks.Count; j++)
                    {
                        Kingdom kb = ks[j];
                        if (kb == null || !kb.isAlive() || !kb.isCiv() || !kb.hasKing() || kb.king == null || !kb.king.hasClan() || kb.king.clan == null)
                            continue;
                        if (ka.king.clan.id == kb.king.clan.id) continue;
                        if (!CK3PersonalDiplomacySystem.AreRoyallyMarried(ka, kb)) continue;

                        DynastyHouseRecord ha, hb;
                        if (!HousesById.TryGetValue(ka.king.clan.id, out ha) || !HousesById.TryGetValue(kb.king.clan.id, out hb))
                            continue;
                        long pairKey = MakeHousePairKey(ha.HouseId, hb.HouseId);
                        if (SeenMarriagePairs.Add(pairKey))
                        {
                            string sumA = string.Format("{0} 与 {1}（{2}）王室联姻结盟。", ka.name, kb.name, hb.Name);
                            string sumB = string.Format("{0} 与 {1}（{2}）王室联姻结盟。", kb.name, ka.name, ha.Name);
                            AddMarriageRecord(ha, curYear, hb.HouseId, hb.Name, sumA);
                            AddMarriageRecord(hb, curYear, ha.HouseId, ha.Name, sumB);
                            AppendEvent(ha, curYear, "联姻", sumA, kb.id);
                            AppendEvent(hb, curYear, "联姻", sumB, ka.id);
                        }
                    }
                }
            }
        }

        private static DynastyHouseRecord EnsureHouseFromLiveClan(Clan cl, int style, int curYear)
        {
            if (cl == null || cl.data == null) return null;
            DynastyHouseRecord h;
            if (HousesById.TryGetValue(cl.id, out h) && h != null)
            {
                if (!string.IsNullOrEmpty(cl.name)) h.Name = cl.name;
                string sn = StripHouseSuffix(h.Name);
                if (!string.IsNullOrEmpty(sn)) h.Surname = sn;
                h.IsAlive = cl.isAlive();
                Culture c = cl.getClanCulture();
                if (c != null)
                {
                    if (h.CultureId != c.id)
                        _culture.RowAllowance = _culture.NameAllowance = CK3MetaArchive.HistoryLimit;
                    h.CultureId = c.id;
                    h.CultureName = c.name ?? h.CultureName;
                }
                ColorAsset ca = cl.getColor();
                if (ca != null) h.ColorHex = ColorUtility.ToHtmlStringRGB(ca.getColorMain32());
                return h;
            }

            string houseName = !string.IsNullOrEmpty(cl.name) ? cl.name : PickUniqueHouseName(style, cl.id, null);
            string surname = StripHouseSuffix(houseName);
            Culture cult = cl.getClanCulture();
            ColorAsset colorAsset = cl.getColor();
            string colorHex = colorAsset != null ? ColorUtility.ToHtmlStringRGB(colorAsset.getColorMain32()) : "C8A85A";
            int foundedYear = cl.data.created_time > 0.0
                ? Math.Max(1, curYear - Math.Max(0, Date.getYearsSince(cl.data.created_time)))
                : Math.Max(1, curYear);

            string[] mottos = MottoPools[Mathf.Clamp(style, 0, StyleCount - 1)];
            string motto = mottos[(int)(Hash64(cl.id, 17L) % (ulong)mottos.Length)];

            h = new DynastyHouseRecord
            {
                HouseId = cl.id,
                Name = houseName,
                Surname = surname,
                MottoZh = motto,
                NamingStyle = style,
                CultureId = cult != null ? cult.id : cl.data.culture_id,
                CultureName = cult != null ? (cult.name ?? string.Empty) : string.Empty,
                ColorHex = colorHex,
                FoundedYear = foundedYear,
                ExtinctYear = 0,
                IsAlive = true,
                IsRoyal = false,
                Renown = 25,
                FounderActorId = cl.data.founder_actor_id,
                FounderName = cl.data.founder_actor_name ?? string.Empty,
                HeadActorId = cl.data.chief_id
            };

            AppendEvent(h, foundedYear, "立族",
                string.Format("{0} 肇基立族于第 {1} 年，家训「{2}」。", h.Name, foundedYear, h.MottoZh),
                cl.data.founder_kingdom_id);

            HousesById[cl.id] = h;
            if (!string.IsNullOrEmpty(h.Name)) UsedHouseNames.Add(h.Name);
            return h;
        }

        private static DynastyMemberRecord UpsertMemberFromLiveActor(Actor a, DynastyHouseRecord house, int curYear)
        {
            if (a == null || a.data == null) return null;
            long targetHouseId = house != null ? house.HouseId : ((a.hasClan() && a.clan != null) ? a.clan.id : -1L);
            DynastyMemberRecord m;
            bool isNew = !MembersByActorId.TryGetValue(a.id, out m) || m == null;
            if (isNew)
            {
                int age = a.getAge();
                m = new DynastyMemberRecord
                {
                    ActorId = a.id,
                    HouseId = targetHouseId,
                    Name = a.getName() ?? string.Empty,
                    ParentActorId = ResolveParentId(a, targetHouseId),
                    IsFemale = a.data.sex == ActorSex.Female,
                    IsDead = false,
                    BirthYear = Math.Max(1, curYear - Math.Max(0, age)),
                    FinalAge = age
                };
                m.Generation = ComputeGeneration(m, house);
                MembersByActorId[a.id] = m;
                if (house != null)
                {
                    house.Members.Add(m);
                    house.TotalRecordedMembers = Math.Max(house.TotalRecordedMembers + 1, house.Members.Count);
                }
            }
            else
            {
                if (house != null && m.HouseId != house.HouseId)
                {
                    m.HouseId = house.HouseId;
                    if (!house.Members.Contains(m)) house.Members.Add(m);
                }
                // Self-heal parent bloodline whenever current parent is unset or outside this house!
                if (m.ParentActorId <= 0L || (targetHouseId > 0L && !IsActorInHouse(m.ParentActorId, targetHouseId)))
                {
                    long betterParent = ResolveParentId(a, targetHouseId);
                    if (betterParent > 0L && betterParent != m.ActorId)
                        m.ParentActorId = betterParent;
                }
                if (m.Generation <= 0) m.Generation = ComputeGeneration(m, house);
            }

            m.Name = a.getName() ?? m.Name;
            m.IsFemale = a.data.sex == ActorSex.Female;
            m.IsDead = !a.isAlive() || a.isRekt();
            m.FinalAge = Math.Max(m.FinalAge, a.getAge());
            m.Kills = Math.Max(m.Kills, a.data.kills);
            m.RoleFlags |= ComputeRoleFlags(a, house);
            if (a.kingdom != null && a.kingdom.isCiv())
            {
                m.RealmId = a.kingdom.id;
                m.RealmName = a.kingdom.name ?? m.RealmName;
            }
            if (a.isKing() && m.ReignFromYear <= 0) m.ReignFromYear = curYear;

            CaptureVisualFingerprint(a, m);
            CaptureSpouseInfo(a, m);
            return m;
        }

        private static void RecalcHouseSummary(DynastyHouseRecord h, Clan cl, int curYear)
        {
            if (h == null) return;
            int aliveCnt = 0;
            if (cl != null && cl.isAlive() && cl.units != null)
            {
                for (int i = 0; i < cl.units.Count; i++)
                {
                    if (cl.units[i] != null && cl.units[i].isAlive()) aliveCnt++;
                }
                Actor chief = cl.getChief();
                if (chief != null && chief.isAlive())
                {
                    h.HeadActorId = chief.id;
                    DynastyMemberRecord cm;
                    if (MembersByActorId.TryGetValue(chief.id, out cm)) cm.RoleFlags |= RoleChief;
                }
            }
            else if (h.Members != null)
            {
                for (int i = 0; i < h.Members.Count; i++)
                {
                    if (h.Members[i] != null && !h.Members[i].IsDead) aliveCnt++;
                }
            }

            h.AliveMemberCount = aliveCnt;
            h.TotalRecordedMembers = Math.Max(h.TotalRecordedMembers, h.Members != null ? h.Members.Count : 0);

            // Ensure FounderActorId / FounderName populated
            if (h.FounderActorId <= 0L && h.Members != null && h.Members.Count > 0)
            {
                DynastyMemberRecord first = h.Members[0];
                h.FounderActorId = first.ActorId;
                h.FounderName = first.Name;
                first.RoleFlags |= RoleFounder;
            }
            else if (h.FounderActorId > 0L)
            {
                DynastyMemberRecord fRec;
                if (MembersByActorId.TryGetValue(h.FounderActorId, out fRec) && fRec != null && !string.IsNullOrEmpty(fRec.Name))
                {
                    h.FounderName = fRec.Name;
                    fRec.RoleFlags |= RoleFounder;
                }
            }

            // Prune member list gently in-memory if it grows huge on 500-year worlds
            if (h.Members != null && h.Members.Count > 96)
            {
                long headId = h.HeadActorId;
                h.Members.Sort(delegate (DynastyMemberRecord a, DynastyMemberRecord b)
                {
                    return MemberSavePriority(b, headId).CompareTo(MemberSavePriority(a, headId));
                });
                for (int i = 64; i < h.Members.Count; i++)
                {
                    DynastyMemberRecord drop = h.Members[i];
                    if (drop != null && drop.IsDead && (drop.RoleFlags & (RoleKing | RoleFounder)) == 0)
                    {
                        MembersByActorId.Remove(drop.ActorId);
                    }
                }
                h.Members.RemoveRange(64, h.Members.Count - 64);
            }

            RecomputeHouseGenerations(h);
            h.Renown = ComputeHouseRenown(h, curYear);
        }

        private static void MarkHouseExtinct(DynastyHouseRecord h, int curYear)
        {
            if (h == null) return;
            h.IsAlive = false;
            h.IsRoyal = false;
            h.ExtinctYear = curYear;
            h.AliveMemberCount = 0;
            h.CurrentRealmId = -1L;
            h.CurrentRealmName = string.Empty;

            if (h.Members != null)
            {
                for (int i = 0; i < h.Members.Count; i++)
                {
                    DynastyMemberRecord m = h.Members[i];
                    if (m != null && !m.IsDead)
                    {
                        m.IsDead = true;
                        if (m.DeathYear <= 0) m.DeathYear = curYear;
                        if (string.IsNullOrEmpty(m.DeathCauseZh)) m.DeathCauseZh = "卒";
                        if (m.ReignFromYear > 0 && m.ReignToYear <= 0) m.ReignToYear = curYear;
                    }
                }
            }
            if (h.RuledRealms != null)
            {
                for (int i = 0; i < h.RuledRealms.Count; i++)
                {
                    if (h.RuledRealms[i] != null && h.RuledRealms[i].ToYear <= 0)
                        h.RuledRealms[i].ToYear = curYear;
                }
            }
            AppendEvent(h, curYear, "绝嗣",
                string.Format("{0} 历 {1} 载而绝嗣，唯留世系载于史册。", h.Name, Math.Max(1, curYear - h.FoundedYear)),
                -1L);
        }

        private static int ComputeHouseRenown(DynastyHouseRecord h, int curYear)
        {
            if (h == null) return 0;
            int endYr = h.IsAlive ? curYear : Math.Max(h.FoundedYear, h.ExtinctYear);
            int span = Math.Max(0, endYr - h.FoundedYear);
            int score = 20 + Math.Min(220, span * 2);
            score += Math.Min(120, h.AliveMemberCount * 8);
            score += Math.Min(100, h.TotalRecordedMembers * 3);
            if (h.IsRoyal) score += 160;

            int kingCount = 0;
            if (h.Members != null)
            {
                for (int i = 0; i < h.Members.Count; i++)
                {
                    DynastyMemberRecord m = h.Members[i];
                    if (m == null) continue;
                    if ((m.RoleFlags & RoleKing) != 0) kingCount++;
                    if ((m.RoleFlags & RoleLeader) != 0) score += 8;
                    score += Math.Min(20, m.Kills / 3);
                }
            }
            score += Math.Min(300, kingCount * 45);

            if (h.RuledRealms != null)
            {
                for (int i = 0; i < h.RuledRealms.Count; i++)
                {
                    DynastyRealmTenure r = h.RuledRealms[i];
                    if (r == null) continue;
                    score += 35 + r.MaxTier * 28 + Math.Min(80, r.PeakCities * 6);
                }
            }
            if (h.Marriages != null) score += Math.Min(80, h.Marriages.Count * 14);
            return score;
        }

        private static void CaptureVisualFingerprint(Actor a, DynastyMemberRecord m)
        {
            if (a == null || a.data == null || m == null) return;
            if (a.asset != null && !string.IsNullOrEmpty(a.asset.id)) m.AssetId = a.asset.id;
            else if (!string.IsNullOrEmpty(a.data.asset_id)) m.AssetId = a.data.asset_id;
            m.HeadId = a.data.head;
            m.PhenotypeIdx = a.data.phenotype_index;
            m.PhenotypeShade = a.data.phenotype_shade;
            if (a.kingdom != null && !a.kingdom.isRekt() && a.kingdom.getColor() != null)
            {
                m.ColorHex = ColorUtility.ToHtmlStringRGB(a.kingdom.getColor().getColorMain32());
            }
            else if (a.hasClan() && a.clan != null && a.clan.getColor() != null)
            {
                m.ColorHex = ColorUtility.ToHtmlStringRGB(a.clan.getColor().getColorMain32());
            }
        }

        private static int ComputeRoleFlags(Actor a, DynastyHouseRecord house)
        {
            if (a == null) return 0;
            int flags = 0;
            if (a.isKing()) flags |= RoleKing;
            if (a.isCityLeader()) flags |= RoleLeader;
            if (a.isWarrior()) flags |= RoleWarrior;
            if (a.hasTrait("wise")) flags |= RoleWise;
            if (a.hasClan() && a.clan != null && a.clan.getChief() == a) flags |= RoleChief;
            if (house != null && house.FounderActorId == a.id) flags |= RoleFounder;
            return flags;
        }

        private static void CaptureSpouseInfo(Actor a, DynastyMemberRecord m)
        {
            if (a == null || a.data == null || m == null) return;
            Actor spouse = (a.hasLover() && a.lover != null) ? a.lover : null;
            if (spouse == null && a.data.lover > 0L)
            {
                spouse = TryFindLiveActor(a.data.lover);
            }

            if (spouse != null && spouse.id != a.id)
            {
                m.SpouseActorId = spouse.id;
                string sn = spouse.getName();
                if (!string.IsNullOrEmpty(sn)) m.SpouseName = sn;
            }
            else if (a.data.lover > 0L && a.data.lover != a.id)
            {
                m.SpouseActorId = a.data.lover;
                if (string.IsNullOrEmpty(m.SpouseName))
                {
                    DynastyMemberRecord sRec;
                    if (MembersByActorId.TryGetValue(a.data.lover, out sRec) && sRec != null && !string.IsNullOrEmpty(sRec.Name))
                    {
                        m.SpouseName = sRec.Name;
                    }
                }
            }
        }

        private static bool IsActorInHouse(long actorId, long houseId)
        {
            if (actorId <= 0L || houseId <= 0L) return false;
            DynastyMemberRecord rec;
            if (MembersByActorId.TryGetValue(actorId, out rec) && rec != null && rec.HouseId == houseId)
                return true;
            Actor live = TryFindLiveActor(actorId);
            return live != null && live.hasClan() && live.clan != null && live.clan.id == houseId;
        }

        private static int ParentBloodlinePriority(long parentActorId)
        {
            if (parentActorId <= 0L) return -10000;
            int score = 0;
            DynastyMemberRecord rec;
            if (MembersByActorId.TryGetValue(parentActorId, out rec) && rec != null)
            {
                if ((rec.RoleFlags & RoleKing) != 0) score += 1000;
                if ((rec.RoleFlags & RoleChief) != 0) score += 600;
                if ((rec.RoleFlags & RoleFounder) != 0) score += 500;
                if ((rec.RoleFlags & RoleLeader) != 0) score += 300;
                if (rec.BirthYear > 0) score += Math.Max(0, 400 - Math.Min(400, rec.BirthYear));
            }
            else
            {
                Actor live = TryFindLiveActor(parentActorId);
                if (live != null)
                {
                    if (live.isKing()) score += 1000;
                    if (live.hasClan() && live.clan != null && live.clan.getChief() == live) score += 600;
                    if (live.isCityLeader()) score += 300;
                    score += Math.Min(150, live.getAge());
                }
            }
            return score;
        }

        private static long ResolveParentId(Actor a, long targetHouseId = -1L)
        {
            if (a == null || a.data == null) return -1L;
            long p1 = a.data.parent_id_1;
            long p2 = a.data.parent_id_2;
            if (p1 == a.id) p1 = -1L;
            if (p2 == a.id) p2 = -1L;

            long houseId = targetHouseId > 0L
                ? targetHouseId
                : ((a.hasClan() && a.clan != null) ? a.clan.id : -1L);

            if (houseId > 0L)
            {
                bool p1In = p1 > 0L && IsActorInHouse(p1, houseId);
                bool p2In = p2 > 0L && IsActorInHouse(p2, houseId);
                if (p1In && p2In)
                {
                    int s1 = ParentBloodlinePriority(p1);
                    int s2 = ParentBloodlinePriority(p2);
                    if (s1 != s2) return s1 > s2 ? p1 : p2;
                    return p1 <= p2 ? p1 : p2;
                }
                if (p1In) return p1;
                if (p2In) return p2;
            }

            if (p1 > 0L) return p1;
            if (p2 > 0L) return p2;
            return -1L;
        }

        private static int ComputeGeneration(DynastyMemberRecord m, DynastyHouseRecord house)
        {
            if (m == null) return 1;
            if (house != null && (m.ActorId == house.FounderActorId || house.Members.Count == 0)) return 1;
            if (m.ParentActorId > 0L && m.ParentActorId != m.ActorId)
            {
                DynastyMemberRecord parent;
                if (MembersByActorId.TryGetValue(m.ParentActorId, out parent) && parent != null && parent.Generation > 0 &&
                    (house == null || parent.HouseId == house.HouseId))
                    return Math.Min(32, parent.Generation + 1);
            }
            if (house != null && house.FoundedYear > 0 && m.BirthYear > house.FoundedYear)
            {
                return Math.Min(32, 1 + (m.BirthYear - house.FoundedYear) / 22);
            }
            return 1;
        }

        /// <summary>
        /// Recomputes true generations across a house's parent-child tree with cycle detection
        /// so visual family trees never break branches or loop infinitely.
        /// </summary>
        private static void RecomputeHouseGenerations(DynastyHouseRecord house)
        {
            if (house == null || house.Members == null || house.Members.Count == 0) return;

            Dictionary<long, DynastyMemberRecord> byId = new Dictionary<long, DynastyMemberRecord>(house.Members.Count);
            for (int i = 0; i < house.Members.Count; i++)
            {
                DynastyMemberRecord m = house.Members[i];
                if (m != null && m.ActorId > 0L) byId[m.ActorId] = m;
            }

            Dictionary<long, int> resolved = new Dictionary<long, int>(byId.Count);
            HashSet<long> visiting = new HashSet<long>();

            for (int i = 0; i < house.Members.Count; i++)
            {
                DynastyMemberRecord m = house.Members[i];
                if (m == null || m.ActorId <= 0L) continue;
                int gen = ResolveMemberGenRecursive(m, house, byId, resolved, visiting);
                m.Generation = Mathf.Clamp(gen, 1, 32);
            }
        }

        private static int ResolveMemberGenRecursive(
            DynastyMemberRecord m,
            DynastyHouseRecord house,
            Dictionary<long, DynastyMemberRecord> byId,
            Dictionary<long, int> resolved,
            HashSet<long> visiting)
        {
            int cached;
            if (resolved.TryGetValue(m.ActorId, out cached)) return cached;

            if (m.ActorId == house.FounderActorId)
            {
                resolved[m.ActorId] = 1;
                return 1;
            }

            long pid = m.ParentActorId;
            DynastyMemberRecord parent;
            if (pid > 0L && pid != m.ActorId && byId.TryGetValue(pid, out parent) && parent != null)
            {
                if (!visiting.Add(m.ActorId))
                {
                    // Break any corrupted cycle safely
                    m.ParentActorId = -1L;
                    resolved[m.ActorId] = 1;
                    return 1;
                }
                int pGen = ResolveMemberGenRecursive(parent, house, byId, resolved, visiting);
                visiting.Remove(m.ActorId);
                int g = Math.Min(32, pGen + 1);
                resolved[m.ActorId] = g;
                return g;
            }

            // Root of a branch (founder or unlinked member): keep 1 for founder-era or estimate if born much later
            int rootGen = 1;
            if (house.FoundedYear > 0 && m.BirthYear > house.FoundedYear + 24)
            {
                rootGen = Math.Min(16, 1 + (m.BirthYear - house.FoundedYear) / 24);
            }
            resolved[m.ActorId] = rootGen;
            return rootGen;
        }

        private static string MapAttackTypeToDeathCauseZh(AttackType pType, int age)
        {
            switch (pType)
            {
                case AttackType.Age: return "寿终正寝";
                case AttackType.Weapon: return "阵亡";
                case AttackType.Plague:
                case AttackType.Infection:
                case AttackType.AshFever:
                case AttackType.Tumor: return "疫病身亡";
                case AttackType.Starvation: return "饥馑而亡";
                case AttackType.Poison:
                case AttackType.Acid: return "中毒身亡";
                case AttackType.Fire:
                case AttackType.Explosion:
                case AttackType.Drowning:
                case AttackType.Water:
                case AttackType.Gravity:
                case AttackType.Eaten: return "意外身亡";
                case AttackType.Divine: return "天谴身亡";
                default: return age >= 60 ? "寿终正寝" : "卒";
            }
        }

        // =====================================================================
        // Cultural Naming & Style Assignment Helpers
        // =====================================================================

        private static int ArchStyleToNamingStyle(int archStyle)
        {
            switch (archStyle)
            {
                case CK3InstitutionSystem.ArchEastAsia: return StyleHuaxia;
                case CK3InstitutionSystem.ArchJapanese: return StyleJapanese;
                case CK3InstitutionSystem.ArchSEAsia: return StyleSeAsia;
                case CK3InstitutionSystem.ArchWestern: return StyleWestern;
                case CK3InstitutionSystem.ArchByzantine: return StyleByzantine;
                case CK3InstitutionSystem.ArchMENA: return StyleMena;
                case CK3InstitutionSystem.ArchIndian: return StyleIndian;
                case CK3InstitutionSystem.ArchSteppe: return StyleSteppe;
                default: return StyleHuaxia;
            }
        }

        private static int ResolveActorNamingStyle(Actor pActor, long seed)
        {
            if (pActor == null) return (int)(Hash64(seed, 277L) % (ulong)StyleCount);
            Culture effCult = pActor.culture
                ?? (pActor.city != null ? pActor.city.getCulture() : null)
                ?? (pActor.kingdom != null ? pActor.kingdom.getCulture() : null);
            if (effCult != null && effCult.data != null)
                return GetOrAssignCultureNamingStyle(effCult, pActor.kingdom);

            int pending;
            if (PendingCultureStyleByActor.TryGetValue(pActor.id, out pending) && pending >= 0 && pending < StyleCount)
                return pending;

            if (pActor.kingdom != null && !pActor.kingdom.isRekt())
                return GetOrAssignCultureNamingStyle(null, pActor.kingdom);

            return (int)(Hash64(pActor.id ^ seed, 281L) % (ulong)StyleCount);
        }

        private static int ChooseStyleForCulture(Culture culture, Kingdom fallbackKingdom)
        {
            // 1. Honor pending style chosen during NameGenerator.generateName(MetaType.Culture)
            int pending;
            if (PendingCultureStyleBySeed.TryGetValue(culture.id, out pending) && pending >= 0 && pending < StyleCount)
            {
                PendingCultureStyleBySeed.Remove(culture.id);
                return pending;
            }

            // 2. Honor kingdom arch style ONLY if manually locked by the player
            Kingdom k = fallbackKingdom ?? FindKingdomForCulture(culture);
            if (k != null && !k.isRekt() && k.data != null)
            {
                bool archManual = false;
                k.data.get("ck3_arch_manual", out archManual, false);
                if (archManual)
                {
                    int arch;
                    k.data.get("ck3_arch_style", out arch, -1);
                    if (arch >= 0 && arch < CK3InstitutionSystem.ArchStyleCount)
                        return ArchStyleToNamingStyle(arch);
                }
            }

            // 3. Strictly balanced 8-way allocation across living cultures (no Huaxia default bias)
            Actor sampleActor = null;
            if (culture.units != null && culture.units.Count > 0) sampleActor = culture.units[0];
            else if (k != null && k.hasKing()) sampleActor = k.king;
            return PickBalancedStyleForNewCulture(sampleActor, culture.id);
        }

        private static Kingdom FindKingdomForCulture(Culture culture)
        {
            if (culture == null || World.world == null || World.world.kingdoms == null || World.world.kingdoms.list == null)
                return null;
            List<Kingdom> ks = World.world.kingdoms.list;
            for (int i = 0; i < ks.Count; i++)
            {
                Kingdom k = ks[i];
                if (k != null && k.isAlive() && k.isCiv() && k.getCulture() == culture) return k;
            }
            return null;
        }

        private static Kingdom FindKingdomForClan(Clan cl)
        {
            if (cl == null) return null;
            Actor chief = cl.getChief();
            if (chief != null && chief.isAlive() && chief.kingdom != null && chief.kingdom.isCiv())
                return chief.kingdom;
            if (cl.units != null)
            {
                for (int i = 0; i < cl.units.Count; i++)
                {
                    Actor u = cl.units[i];
                    if (u != null && u.isAlive() && u.kingdom != null && u.kingdom.isCiv())
                        return u.kingdom;
                }
            }
            if (cl.data != null && cl.data.founder_kingdom_id > 0L && World.world != null && World.world.kingdoms != null)
            {
                Kingdom fk = World.world.kingdoms.get(cl.data.founder_kingdom_id);
                if (fk != null && fk.isAlive()) return fk;
            }
            return null;
        }

        private static string PickUniqueCultureName(int style, long seed)
        {
            ReserveArchiveNames();
            int s = Mathf.Clamp(style, 0, StyleCount - 1);
            string[] pool = CultureNamePools[s];
            int start = (int)(Hash64(seed, 19L) % (ulong)pool.Length);
            for (int i = 0; i < pool.Length; i++)
            {
                string cand = pool[(start + i) % pool.Length];
                if (!UsedCultureNames.Contains(cand)) return cand;
            }
            string[] prefixes = { "东", "西", "南", "北", "上", "下", "古", "新" };
            string baseNm = pool[start];
            for (int p = 0; p < prefixes.Length; p++)
            {
                string cand = prefixes[p] + baseNm;
                if (!UsedCultureNames.Contains(cand)) return cand;
            }
            return baseNm + (Math.Abs(seed) % 97 + 1);
        }

        private static string PickUniqueHouseName(int style, long seed, string preferredSurname, string speciesId = "human")
        {
            int s = Mathf.Clamp(style, 0, StyleCount - 1);
            if (!string.IsNullOrEmpty(preferredSurname))
            {
                string clean = StripHouseSuffix(preferredSurname);
                if (!string.IsNullOrEmpty(clean) && !IsAsciiGibberish(clean) && !IsMismatchedHuaxiaName(clean, s))
                {
                    string cand = clean + "氏";
                    if (!UsedHouseNames.Contains(cand)) return cand;
                }
            }

            bool nonHuman = !string.IsNullOrEmpty(speciesId) && !string.Equals(speciesId, "human", StringComparison.OrdinalIgnoreCase);
            if (nonHuman || (Hash64(seed, 701L) % 100UL) < 65UL)
            {
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    string libSn = CK3WordLibraryLoader.PickSurname(s, speciesId, seed + attempt * 59L);
                    if (string.IsNullOrEmpty(libSn)) break;
                    string cand = StripHouseSuffix(libSn) + "氏";
                    if (!UsedHouseNames.Contains(cand)) return cand;
                }
            }

            string[] pool = SurnamePools[s];
            int start = (int)(Hash64(seed, 37L) % (ulong)pool.Length);
            for (int i = 0; i < pool.Length; i++)
            {
                string cand = pool[(start + i) % pool.Length] + "氏";
                if (!UsedHouseNames.Contains(cand)) return cand;
            }

            string[] branchPrefix = { "东", "西", "南", "北", "左", "右", "长", "幼" };
            string baseSn = pool[start];
            for (int b = 0; b < branchPrefix.Length; b++)
            {
                string cand = branchPrefix[b] + baseSn + "氏";
                if (!UsedHouseNames.Contains(cand)) return cand;
            }
            return baseSn + (Math.Abs(seed) % 89 + 1) + "氏";
        }

        private static string GenerateFamilyName(int style, Actor actor, long seed, string speciesId = "human")
        {
            string sn = ResolveInheritedSurname(actor, ref style);
            if (!string.IsNullOrEmpty(sn)) return sn + "门";
            int s = Mathf.Clamp(style, 0, StyleCount - 1);
            string libSn = CK3WordLibraryLoader.PickSurname(s, speciesId, seed);
            if (!string.IsNullOrEmpty(libSn)) return StripHouseSuffix(libSn) + "家";
            string[] pool = SurnamePools[s];
            string pick = pool[(int)(Hash64(seed, 53L) % (ulong)pool.Length)];
            return pick + "家";
        }

        private static string ResolveInheritedSurname(Actor actor, ref int style)
        {
            if (actor == null) return string.Empty;

            // 1. Own Clan
            if (actor.hasClan() && actor.clan != null)
            {
                DynastyHouseRecord h;
                if (HousesById.TryGetValue(actor.clan.id, out h) && h != null)
                {
                    style = h.NamingStyle;
                    if (!string.IsNullOrEmpty(h.Surname)) return h.Surname;
                }
                string fromClan = StripHouseSuffix(actor.clan.name);
                if (!string.IsNullOrEmpty(fromClan) && !IsAsciiGibberish(fromClan))
                    return fromClan;
            }

            // 2. Parent's Clan / Recorded House
            if (actor.data != null)
            {
                long[] pids = { actor.data.parent_id_1, actor.data.parent_id_2 };
                for (int i = 0; i < pids.Length; i++)
                {
                    long pid = pids[i];
                    if (pid <= 0L) continue;
                    DynastyMemberRecord prec;
                    if (MembersByActorId.TryGetValue(pid, out prec) && prec != null && prec.HouseId > 0L)
                    {
                        DynastyHouseRecord ph;
                        if (HousesById.TryGetValue(prec.HouseId, out ph) && ph != null && !string.IsNullOrEmpty(ph.Surname))
                        {
                            style = ph.NamingStyle;
                            return ph.Surname;
                        }
                    }
                    Actor pLive = TryFindLiveActor(pid);
                    if (pLive != null && pLive.hasClan() && pLive.clan != null)
                    {
                        string sn = StripHouseSuffix(pLive.clan.name);
                        if (!string.IsNullOrEmpty(sn) && !IsAsciiGibberish(sn)) return sn;
                    }
                }
            }

            return string.Empty;
        }

        private static string GenerateUnitName(int style, string surname, ActorSex sex, long seed, bool isNoble, string speciesId = "human")
        {
            int s = Mathf.Clamp(style, 0, StyleCount - 1);
            bool female = (sex == ActorSex.Female);
            bool nonHuman = !string.IsNullOrEmpty(speciesId) && !string.Equals(speciesId, "human", StringComparison.OrdinalIgnoreCase);
            string given = null;
            if (nonHuman || (Hash64(seed, 733L) % 100UL) < 70UL)
            {
                given = CK3WordLibraryLoader.PickGivenName(s, speciesId, female, seed);
            }
            if (string.IsNullOrEmpty(given))
            {
                string[] givenPool = female ? FemaleGivenPools[s] : MaleGivenPools[s];
                given = givenPool[(int)(Hash64(seed, female ? 109L : 89L) % (ulong)givenPool.Length)];
            }

            if (string.IsNullOrEmpty(surname))
            {
                return given;
            }

            if (s == StyleHuaxia)
            {
                return surname + given;
            }
            if (s == StyleJapanese)
            {
                // Japanese noble women may bear 姬 suffix if not already ending with 姬/御前
                if (female && isNoble && !given.EndsWith("姬", StringComparison.Ordinal) && !given.EndsWith("御前", StringComparison.Ordinal) && (Hash64(seed, 211L) & 3UL) == 0UL)
                {
                    return surname + given + "姬";
                }
                return surname + given;
            }

            // Western / Byzantine / MENA / Steppe / Indian / SEAsia: "Given·Surname"
            return given + "·" + surname;
        }

        private static void SyncActorNameWithHouse(Actor actor, DynastyHouseRecord house)
        {
            if (actor == null || actor.data == null || house == null || actor.data.custom_name) return;
            if (string.IsNullOrEmpty(house.Surname)) return;

            string cur = actor.getName() ?? string.Empty;
            bool hasSurname = !string.IsNullOrEmpty(cur) && cur.IndexOf(house.Surname, StringComparison.Ordinal) >= 0;
            if (!IsAsciiGibberish(cur) && hasSurname) return;

            string newName = GenerateUnitName(house.NamingStyle, house.Surname, actor.data.sex, actor.id, true);
            if (!string.IsNullOrEmpty(newName) && !string.Equals(cur, newName, StringComparison.Ordinal))
            {
                actor.setName(newName, pTrack: false);
            }
        }

        private static string ExtractSurnameFromActorName(string name, int style)
        {
            if (string.IsNullOrEmpty(name) || IsAsciiGibberish(name)) return string.Empty;
            string n = name.Trim();
            int dot = n.IndexOf('·');
            if (dot > 0 && dot < n.Length - 1)
            {
                return StripHouseSuffix(n.Substring(dot + 1));
            }
            if (style == StyleHuaxia || style == StyleJapanese)
            {
                string[] pool = SurnamePools[Mathf.Clamp(style, 0, StyleCount - 1)];
                for (int i = 0; i < pool.Length; i++)
                {
                    if (n.StartsWith(pool[i], StringComparison.Ordinal) && n.Length > pool[i].Length)
                        return pool[i];
                }
            }
            return string.Empty;
        }

        private static string StripHouseSuffix(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            string s = name.Trim();
            if (s.Length > 1 && (s.EndsWith("氏", StringComparison.Ordinal) || s.EndsWith("家", StringComparison.Ordinal) || s.EndsWith("族", StringComparison.Ordinal)))
            {
                s = s.Substring(0, s.Length - 1).Trim();
            }
            return s;
        }

        private static bool IsAsciiGibberish(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            for (int i = 0; i < name.Length; i++)
            {
                if (name[i] >= 0x2E80) return false;
            }
            return true;
        }

        private static void AddMarriageRecord(DynastyHouseRecord h, int year, long otherHid, string otherName, string summary)
        {
            if (h == null) return;
            h.Marriages.Add(new DynastyMarriageRecord
            {
                Year = year,
                OtherHouseId = otherHid,
                OtherHouseName = otherName ?? string.Empty,
                SummaryZh = summary ?? string.Empty
            });
            if (h.Marriages.Count > MaxSavedMarriagesPerHouse)
                h.Marriages.RemoveAt(0);
        }

        private static void AppendEvent(DynastyHouseRecord h, int year, string kind, string summary, long relatedRealmId)
        {
            if (h == null) return;
            h.Events.Add(new DynastyEventRecord
            {
                Year = year,
                Kind = kind ?? string.Empty,
                SummaryZh = summary ?? string.Empty,
                RelatedRealmId = relatedRealmId
            });
            if (h.Events.Count > MaxSavedEventsPerHouse)
                h.Events.RemoveAt(0);
        }

        private static long MakeHousePairKey(long a, long b)
        {
            long lo = a < b ? a : b;
            long hi = a < b ? b : a;
            return (lo << 32) ^ (hi & 0xFFFFFFFFL);
        }

        private static int CompareHousesForSave(DynastyHouseRecord a, DynastyHouseRecord b)
        {
            if (a == null && b == null) return 0;
            if (a == null) return 1;
            if (b == null) return -1;
            int c = b.IsAlive.CompareTo(a.IsAlive);
            if (c != 0) return c;
            c = b.IsRoyal.CompareTo(a.IsRoyal);
            if (c != 0) return c;
            c = b.Renown.CompareTo(a.Renown);
            return c != 0 ? c : a.FoundedYear.CompareTo(b.FoundedYear);
        }

        private static int MemberSavePriority(DynastyMemberRecord m, long headActorId)
        {
            if (m == null) return -10000;
            int p = 0;
            if ((m.RoleFlags & RoleKing) != 0) p += 10000;
            if ((m.RoleFlags & RoleFounder) != 0) p += 8000;
            if (m.ActorId == headActorId) p += 6000;
            if (!m.IsDead) p += 4000;
            if ((m.RoleFlags & RoleChief) != 0) p += 2000;
            if ((m.RoleFlags & RoleLeader) != 0) p += 1500;
            p += Math.Min(1000, m.Kills * 10);
            p += Math.Max(0, 100 - m.Generation * 3);
            return p;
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

        private static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("|", " ").Replace("\n", " ").Replace("\r", " ").Trim();
        }

        private static string Unesc(string s)
        {
            return s ?? string.Empty;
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

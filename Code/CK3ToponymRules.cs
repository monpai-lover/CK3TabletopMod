using System;
using System.Collections.Generic;
using System.Globalization;

namespace CK3TabletopMod
{
    /// <summary>Only the base name and the first naming tradition belong in the save.</summary>
    internal static class CK3ToponymRules
    {
        internal const int Unsettled = -1;
        internal const int Locked = -2;
        internal const int StyleCount = 8;
        internal enum Land { Plain, Highland, Coast, Desert, Forest }

        // Each column follows CK3DynastySystem.Style*. These are roots for stylized
        // place names. A translation keeps the landmark, even after de jure drift.
        private static readonly Dictionary<char, string[]> Roots = Lexicon(
            "白 素 White Leuko Bayad Shira Ak Shveta Trang",
            "青 碧 Green Chloro Khudra Ao Kok Harita Xanh",
            "赤 丹 Red Erythro Hamra Aka Kizil Rakta Do",
            "黑 玄 Black Melano Sawad Kuro Kara Krishna Den",
            "金 鎏 Gold Chryso Dhahab Kane Altin Kanaka Vang",
            "银 皓 Silver Argyro Fidda Gin Kumush Rajata Bac",
            "玉 瑶 Jade Iaspo Yashm Tama Yashma Mani Ngoc",
            "石 磐 Stone Petro Hajar Ishi Tash Shila Da",
            "月 蟾 Moon Selino Qamar Tsuki Ay Chandra Nguyet",
            "星 辰 Star Astro Najm Hoshi Yildiz Tara Sao",
            "云 霄 Cloud Nephelo Sahab Kumo Bulut Megha May",
            "雪 霁 Snow Chiono Thalj Yuki Kar Hima Tuyet",
            "松 苍 Pine Pefko Sanawbar Matsu Cham Sarala Thong",
            "柳 杨 Willow Iteo Safsaf Yanagi Sogut Vetasa Lieu",
            "梅 芳 Plum Damaskino Barquq Ume Erik Amra Mai",
            "枫 赭 Maple Sfendo Qayqab Kaede Akagach Aruna Phong",
            "鹿 麋 Stag Elapho Ghazal Shika Maral Mriga Nai",
            "龙 蛟 Dragon Drako Tinnin Tatsu Evren Naga Rong",
            "鹤 羽 Crane Gerano Kurki Tsuru Turna Sarasa Hac",
            "鹰 隼 Hawk Ierako Saqr Taka Kartal Shyena Ung",
            "马 骏 Horse Hippo Khayl Uma At Ashva Ma",
            "风 岚 Wind Anemo Rih Kaze Yel Vayu Gio",
            "莲 荷 Lotus Loto Nilufar Hasu Nilufer Padma Sen",
            "竹 篁 Bamboo Kalamo Qasab Take Kamish Vamsha Truc",
            "虎 彪 Tiger Tigro Nimr Tora Kaplan Vyaghra Ho",
            "狼 苍狼 Wolf Lyko Dhib Okami Kurt Vrika Soi",
            "日 曦 Sun Helio Shams Hi Kun Surya Nhat",
            "雨 霖 Rain Vrocho Matar Ame Yagmur Varsha Vu");

        private static readonly Dictionary<char, string[]> Features = Lexicon(
            "原 原 field pedion Sahl hara Dala kshetra Dong",
            "野 野 heath agros Barr no Bozkir vana Da",
            "泉 泉 well pigi Ayn izumi Bulak dhara Suoi",
            "溪 溪 brook potamos Wadi sawa Chay srota Khe",
            "川 川 water rheuma Nahr kawa Su nadi Song",
            "谷 谷 dale nape Fajj tani Dere khata Thung",
            "泽 泽 marsh limni Buhayra numa Kol saras Dam",
            "林 林 wood dasos Ghaba mori Orman aranya Rung",
            "山 山 mount oros Jabal yama Tagh giri Son",
            "岭 岭 ridge lophos Tall mine Sirt shaila Linh",
            "关 关 gate pylai Bab seki Kapi dvara Quan",
            "湾 湾 bay kolpos Khalij ura Koy upasagara Vinh",
            "港 港 haven limen Marsa minato Liman pattana Cang",
            "津 津 ford poros Mabar tsu Kechit tirtha Ben",
            "滩 滩 strand akti Sahil hama Kiyi tata Bai",
            "沙 沙 sands ammos Raml suna Kum valuka Cat",
            "丘 丘 hill pagus Rabwa oka Tepe kuta Go",
            "井 井 spring kreni Bir i Kuyu kupa Gieng");

        private static readonly Dictionary<char, string[]> Qualifiers = Lexicon(
            "东 东 East Anatoli Sharq Higashi Dogu Purva Dong",
            "西 西 West Dysis Gharb Nishi Bati Pashchima Tay",
            "南 南 South Notos Janub Minami Guney Dakshina Nam",
            "北 北 North Vorras Shamal Kita Kuzey Uttara Bac",
            "上 上 Upper Ano Ulya Kami Yukari Upari Thuong",
            "下 下 Lower Kato Sufla Shimo Asagi Adho Ha",
            "大 大 Great Megalo Kabir O Buyuk Maha Dai",
            "小 小 Little Mikro Saghir Ko Kichik Laghu Tieu",
            "新 新 New Neo Jadid Shin Yeni Nava Tan",
            "古 古 Old Palaio Qadim Furu Eski Purana Co");

        private static Dictionary<char, string[]> Lexicon(params string[] rows)
        {
            var words = new Dictionary<char, string[]>(rows.Length);
            foreach (string row in rows) words.Add(row[0], row.Substring(2).Split(' '));
            return words;
        }

        private const string RootChars = "白青赤黑金银玉石月星云雪松柳梅枫鹿龙鹤鹰马风莲竹虎狼日雨";
        private const string PrefixChars = "东西南北上下大小新古";
        private static readonly string[] FeatureChars = { "原野泉溪川谷泽林丘", "山岭关谷丘", "湾港津滩", "沙丘井原", "林溪谷野泉" };
        private static readonly string[] Constantinople =
        {
            "拂菻城", "Constantinopolis", "Konstantinoupolis", "Al-Qustantiniyya",
            "Konstantinoporu", "Istanbul", "Kustuntuniya", "Thanh Constantin"
        };
        private static readonly string[] Jerusalem =
        {
            "圣城", "Hierusalem", "Hierosolyma", "Al-Quds", "Erusaremu", "Kudus", "Yarushalem", "Gierusalem"
        };

        internal static void AdoptSeat(DeJureTitle title, string seatName, bool custom)
        {
            if (title.ZoneCount <= 0 || !string.IsNullOrWhiteSpace(title.Name)) return;
            string name = CK3DeJureRegister.Sanitize(seatName);
            if (string.IsNullOrEmpty(name)) return;
            title.Name = name;
            title.Named = true;
            if (custom) title.ToponymStyle = Locked;
        }

        internal static void AssignNames(List<DeJureTitle> titles, int tier, int seed, Func<DeJureTitle, Land> terrain)
        {
            bool missing = false;
            foreach (DeJureTitle title in titles)
            {
                if (title.ZoneCount <= 0) continue;
                title.Named = !string.IsNullOrWhiteSpace(title.Name);
                if (!title.Named) missing = true;
            }
            if (!missing) return;
            var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DeJureTitle title in titles)
                if (title.ZoneCount > 0 && title.Named) reserved.Add(title.Name);
            for (int i = 0; i < titles.Count; i++)
            {
                DeJureTitle title = titles[i];
                if (title.ZoneCount <= 0 || title.Named) continue;
                title.Name = Draw(seed, tier, i, terrain(title), reserved);
                title.Named = true;
            }
        }

        internal static bool UpdateLocal(DeJureTitle title, int style, bool regional, bool force = false)
        {
            if (title.ZoneCount <= 0 || !title.Named) return false;
            if (!force && style == title.LocalStyle && !string.IsNullOrEmpty(title.LocalStem)) return false;
            title.ToponymStyle = Anchor(title.ToponymStyle, style);
            title.LocalStyle = style;
            title.LocalStem = Local(title.Name, title.ToponymStyle, style, regional);
            return true;
        }

        internal static int Anchor(int original, int local)
        {
            if (original == Locked || (original >= 0 && original < StyleCount)) return original;
            return local >= 0 && local < StyleCount ? local : Unsettled;
        }

        // A stable per-title sequence independent of runtimes' string hashes, game RNG,
        // culture/settlement order and time. Existing names are reserved before drawing.
        internal static string Draw(int seed, int tier, int index, Land land, HashSet<string> reserved)
        {
            string endings = FeatureChars[(int)land];
            uint state = unchecked((uint)seed ^ (uint)(tier + 1) * 0x9e3779b9u ^ (uint)(index + 1) * 0x85ebca6bu);
            string stem = null;
            for (int attempt = 0; attempt < 32; attempt++)
            {
                state = unchecked(state * 1664525u + 1013904223u);
                uint roll = state ^ (state >> 16);
                char root = RootChars[(int)(roll % RootChars.Length)];
                char ending = endings[(int)((roll >> 8) % endings.Length)];
                stem = attempt < 4 ? string.Concat(root, ending) :
                    string.Concat(PrefixChars[(int)((roll >> 16) % PrefixChars.Length)], root, ending);
                if (reserved.Add(stem)) return stem;
            }
            // Exhausted a terrain's vocabulary on a very large map. Never reuse a name.
            for (int i = index + 1; ; i++)
            {
                string numbered = stem + "·" + i.ToString(CultureInfo.InvariantCulture);
                if (reserved.Add(numbered)) return numbered;
            }
        }

        internal static string Local(string name, int original, int style, bool regional)
        {
            if (string.IsNullOrEmpty(name) || original == Locked || style < 0 || style >= StyleCount ||
                style == original || (original == Unsettled && style == 0)) return name;

            string[] root, feature, prefix = null;
            int n = name.Length;
            if (n > 4 && name[3] == '·' && char.IsDigit(name[4]))
                return Local(name.Substring(0, 3), original, style, regional) + name.Substring(3);
            if ((n == 2 || (n == 3 && Qualifiers.TryGetValue(name[0], out prefix))) &&
                Roots.TryGetValue(name[n - 2], out root) && Features.TryGetValue(name[n - 1], out feature))
            {
                string term = root[style], place = feature[style];
                if (style == 3 || style == 7)
                    return place + (style == 3 ? " al-" : " ") + term + (prefix == null ? "" : " " + prefix[style]);
                string lead = prefix == null ? "" : prefix[style] + (style == 0 ? "" : " ");
                return lead + term + (style == 5 ? " " : "") + place;
            }

            // Keep historical and imported stems recognizable. Established exonyms take
            // precedence over the ordinary local name for a city or territory.
            if (name == "君士坦丁堡" || name == "Constantinople") return Constantinople[style];
            if (name == "耶路撒冷" || name == "Jerusalem") return Jerusalem[style];
            if (name[0] >= 0x2e80)
            {
                switch (style)
                {
                    case 0: return name + (regional ? "境" : name[n - 1] == '城' ? "府" : "城");
                    case 1: return name + (regional ? "兰" : name[n - 1] == '堡' ? "镇" : "堡");
                    case 2: return name + (regional ? "西亚" : "波利斯");
                    case 3: return (regional ? "比拉德·" : "麦地那·") + name;
                    case 4: return name + (regional ? "之地" : "之里");
                    case 5: return name + (regional ? "兀鲁思" : "浩特");
                    case 6: return name + (regional ? "提舍" : "补罗");
                    default: return (regional ? "芒·" : "城·") + name;
                }
            }
            switch (style)
            {
                case 0: return name + (regional ? " Zhou" : " Cheng");
                case 1: return name + (regional ? "mark" : "burg");
                case 2: return name + (regional ? "ia" : "polis");
                case 3: return (regional ? "Bilad " : "Madinat ") + name;
                case 4: return name + (regional ? "-no-kuni" : "-no-sato");
                case 5: return name + (regional ? " Eli" : " Kent");
                case 6: return name + (regional ? "desha" : "pura");
                default: return (regional ? "Xu " : "Thanh ") + name;
            }
        }
    }
}

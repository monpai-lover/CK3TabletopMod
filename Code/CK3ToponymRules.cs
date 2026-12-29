using System;
using System.Collections.Generic;
using System.Globalization;

namespace CK3TabletopMod
{
    /// <summary>Stable roots, player spellings and generated cultural readings.</summary>
    internal static class CK3ToponymRules
    {
        internal const int Unsettled = -1;
        internal const int Locked = -2;
        internal const int StyleCount = 8;
        internal enum Land { Plain, Highland, Coast, Desert, Forest, Island }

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
            "雨 霖 Rain Vrocho Matar Ame Yagmur Varsha Vu",
            "霞 晖 Dawn Eo Fajr Akane Tan Usha BinhMinh",
            "紫 绛 Purple Porphyro Urjuwan Murasaki Mor Jambu Tim",
            "虹 霓 Rainbow Irido Qaws Niji Alakush Indra CauVong",
            "雁 鸿 Goose Cheno Wazz Kari Kaz Hamsa Ngan",
            "燕 玄鸟 Swallow Chelido Khuttaf Tsubame Kirlangich Chataka Yen",
            "杉 杉木 Cedar Kedro Arz Sugi Sedir Devadaru TuyetTung",
            "柏 翠柏 Cypress Kyparisso Sarw Kashiwa Selvi Sarja Bach",
            "狐 灵狐 Fox Alopeko Thalab Kitsune Tilki Lomasha Cao",
            "熊 罴 Bear Arkto Dubb Kuma Ayi Riksha Gau",
            "钟 磬 Bell Kampano Jaras Suzu Chan Ghanta Chuong",
            "帆 舟 Sail Istio Shira Ho Yelken Nau Buom",
            "鲸 巨鲸 Whale Keto Hut Kujira Balina Timi Kinh",
            "鹭 鸶 Heron Erodi Malik Sagi Balikchil Baka Co",
            "鸥 海鸥 Gull Glaro Nawras Kamome Marti Kurara Mong",
            "珠 玑 Pearl Margarito Lulu Shinju Inci Mukta Chau",
            "潮 汐 Tide Palirroia Madd Shio Gelgit Vela Trieu",
            "浪 涛 Wave Kymo Mawj Nami Dalga Taranga SongBien",
            "驼 骆驼 Camel Kamilo Jamal Rakuda Deve Ushtra LacDa");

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
            "湾 湾 Bay kolpos Khalij wan Koy upasagara Vinh",
            "港 港 haven limen Marsa minato Liman pattana Cang",
            "津 津 ford poros Mabar tsu Kechit tirtha Ben",
            "滩 滩 strand akti Sahil hama Kiyi tata Bai",
            "沙 沙 sands ammos Raml suna Kum valuka Cat",
            "丘 丘 hill pagus Rabwa oka Tepe kuta Go",
            "井 井 spring kreni Bir i Kuyu kupa Gieng",
            "岛 岛 Island nisi Jazira shima Ada dvipa Dao",
            "屿 屿 holm nesion Juzayra jima Adacik dvipaka Hon",
            "礁 礁 Reef yfalos Shib se Kaya shila DaNgam",
            "岬 岬 Point akro Ras misaki Burun agra Mui",
            "岸 岸 shore ochthi Daffa kishi Yaka tira Bo",
            "浦 浦 port ormos Mina ura Iskele pota Pho",
            "澳 澳 Cove kolpiskos Khawr iri Korfez khadi Vung",
            "洲 洲 Islet nesos Jazirat su Adasi dvipam CuLao",
            "汀 汀 Beach ammosia Ramla nagisa Kumsal pulina BenCat",
            "峰 峰 Peak koryfi Qimma dake Zirve shikhara Dinh",
            "岩 岩 Rock petra Sakhra iwa Kayalik pashana Nham",
            "崖 崖 Cliff kremnos Jurf gake Yalcin bhrigu Vach",
            "峡 峡 Gorge farangi Madiq kyo Bogaz kandara Hep",
            "坡 坡 slope plagia Safh saka Yamach sanu Doc",
            "涧 涧 burn revma Jadwal keikoku Akarsu jhara Lach",
            "台 台 mesa trapeza Hadaba dai Yayla pitha Dai",
            "田 田 meadow chorafi Haql ta Tarla bhumi Dien");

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
            "古 古 Old Palaio Qadim Furu Eski Purana Co",
            "双 双 Twin Diplo Muthanna Futatsu Chifte Dvi Song",
            "远 远 Far Makro Baid To Uzak Dura Vien",
            "外 外 Outer Exo Khariji Soto Dis Bahir Ngoai",
            "中 中 Middle Meso Awsat Naka Orta Madhya Trung");

        private static Dictionary<char, string[]> Lexicon(params string[] rows)
        {
            var words = new Dictionary<char, string[]>(rows.Length);
            foreach (string row in rows) words.Add(row[0], row.Substring(2).Split(' '));
            return words;
        }

        private const string RootChars = "白青赤黑金银玉石月星云雪松柳梅枫鹿龙鹤鹰马风莲竹虎狼日雨霞紫虹雁燕杉柏狐熊钟";
        private const string MarineRoots = RootChars + "帆鲸鹭鸥珠潮浪";
        private const string AridRoots = "白青赤黑金银玉石月星云雪鹿龙鹤鹰马风虎狼日霞紫雁燕狐钟驼";
        private const string PrefixChars = "东西南北上下大小新古双远外中";
        private static readonly string[] FeatureChars =
        {
            "原野泉溪川谷泽林丘田坡台", "山岭关谷丘峰岩崖峡坡涧", "湾港津滩浦岸汀岬澳洲",
            "沙丘井原关台岩坡泉岭", "林溪谷野泉涧坡山岭丘", "岛屿洲礁岬湾港浦澳汀"
        };
        // Bookmarks have Chinese city names. Use matching CK3Native province spellings
        // where possible, but don't copy the region used to position a city (e.g. Paris
        // is placed via Ile de France). These are gameplay readings, mixing customary
        // exonyms and phonetic approximations, not claims about a particular year.
        private static readonly Dictionary<string, string[]> Sites = SiteReadings();

        private static Dictionary<string, string[]> SiteReadings()
        {
            var sites = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            void Add(string zh, string latin, string han, string west, string greek, string arab,
                     string japan, string steppe, string indic, string viet)
            {
                sites[zh] = sites[latin] = new[] { han, west, greek, arab, japan, steppe, indic, viet };
            }
            Add("君士坦丁堡", "Constantinople", "拂菻城", "Constantinopolis", "Konstantinoupolis",
                "Al-Qustantiniyya", "Konstantinoporu", "Istanbul", "Kustuntuniya", "Thanh Constantin");
            Add("耶路撒冷", "Jerusalem", "圣城", "Hierusalem", "Hierosolyma", "Al-Quds",
                "Erusaremu", "Kudus", "Yarushalem", "Gierusalem");
            Add("长安", "Chang'an", "京兆", "Chang'an", "Tzangan", "Khumdan", "Choan", "Chang An", "Changan", "Truong An");
            Add("杭州", "Hangzhou", "钱塘", "Quinsai", "Hangtzou", "Khansa", "Koshu", "Hangju", "Hangzhou", "Hang Chau");
            Add("广州", "Guangzhou", "番禺", "Canton", "Kantona", "Khanfu", "Kanton", "Guangju", "Kaintan", "Quang Chau");
            Add("洛阳", "Luoyang", "洛京", "Luoyang", "Louoyang", "Luyan", "Rakuyo", "Loyang", "Loyan", "Lac Duong");
            Add("罗马", "Roma", "罗马城", "Rome", "Romi", "Rumiyya", "Rooma", "Rum", "Rom", "La Ma");
            Add("巴黎", "Paris", "巴黎城", "Lutetia", "Parisi", "Baris", "Pari", "Paris", "Pairis", "Pa Ri");
            Add("伦敦", "London", "伦敦城", "Londinium", "Londino", "Lundan", "Rondon", "Londra", "Landan", "Luan Don");
            Add("汉堡", "Hamburg", "汉堡城", "Hammaburg", "Amvourgo", "Hamburgh", "Hanburuku", "Hamburg", "Haimbarg", "Ham Bua");
            Add("奥格斯堡", "Augsburg", "奥格斯堡城", "Augusta Vindelicum", "Avgousta",
                "Awghsburg", "Aukusuburuku", "Augsburg", "Augsbarg", "Au Co Bua");
            Add("亚历山大", "Alexandria", "亚历山大港", "Alexandrie", "Alexandreia", "Al-Iskandariyya",
                "Arekusandoria", "Iskenderiye", "Sikandariya", "Alexandria");
            Add("安条克", "Antiocheia", "安提阿", "Antioch", "Antiocheia", "Antakiyya",
                "Antiokia", "Antakya", "Antiyok", "An Ti Ok");
            Add("巴格达", "Baghdad", "报达", "Baldac", "Bagdati", "Baghdad", "Bagudado", "Bagdat", "Bagdaad", "Bat Da");
            Add("大马士革", "Damascus", "沙姆", "Damas", "Damaskos", "Dimashq", "Damasukasu", "Sham", "Damishq", "Dam Mat");
            Add("开罗", "Cairo", "开罗城", "Caire", "Kairo", "Al-Qahira", "Kairo-shi", "Kahire", "Kahira", "Cai Ro");
            Add("德里", "Delhi", "德里城", "Dehli", "Delchi", "Dihli", "Derii", "Delhi", "Dilli", "De Li");
            Add("撒马尔罕", "Samarkand", "飒秣建", "Samarcanda", "Marakanda", "Samarqand",
                "Samarukando", "Semerkant", "Samarkand", "Sa Mac Can");

            // Tang, Song and their neighbours
            Add("汴州", "Bianzhou", "大梁", "Pien-chou", "Pientzou", "Biyanzhu", "Benshu", "Bianju", "Biyanchau", "Bien Chau");
            Add("幽州", "Youzhou", "蓟城", "Yu-chou", "Ioutzou", "Yuzhu", "Yushu", "Yuju", "Yuchau", "U Chau");
            Add("成都", "Chengdu", "锦官城", "Chengtu", "Tsentou", "Shengdu", "Seito", "Chengdu", "Chengadu", "Thanh Do");
            Add("扬州", "Yangzhou", "广陵", "Yangiu", "Iangtzou", "Yanju", "Yoshu", "Yangju", "Yangchau", "Duong Chau");
            Add("太原", "Taiyuan", "晋阳", "Tai-yuan", "Taiouan", "Taywan", "Taigen", "Tayuan", "Taiyuvan", "Thai Nguyen");
            Add("开封", "Kaifeng", "汴京", "Kai-feng", "Kaipheng", "Kayfang", "Kaiho", "Kayfeng", "Kaiphang", "Khai Phong");
            Add("建康", "Jiankang", "金陵", "Nanking", "Tziankang", "Jiyankang", "Kenko", "Jiankang", "Jayankang", "Kien Khang");
            Add("福州", "Fuzhou", "榕城", "Foochow", "Foutzou", "Fuzhu", "Fukushu", "Fuju", "Fuchau", "Phuc Chau");
            Add("燕京", "Yanjing", "燕都", "Cambaluc", "Iantzing", "Khan Baliq", "Enkei", "Khanbalik", "Yanajing", "Yen Kinh");
            Add("蓟州", "Jizhou", "渔阳", "Chi-chou", "Tzitzou", "Jizhu", "Kishu", "Jiju", "Jichau", "Ke Chau");
            Add("兴庆", "Xingqing", "兴州", "Hsing-ching", "Singtsing", "Shinshing", "Kokei", "Irgai", "Shingching", "Hung Khanh");
            Add("敦煌", "Dunhuang", "沙州", "Tun-huang", "Tounouang", "Dunhwan", "Tonko", "Shachu", "Dunahuang", "Don Hoang");
            Add("兰州", "Lanzhou", "金城郡", "Lan-chou", "Lantzou", "Lanzhu", "Ranshu", "Lanju", "Lanchau", "Lan Chau");
            Add("平安京", "Heian-kyo", "京都", "Miaco", "Kioto", "Kyutu", "Heian-kyo", "Kyoto", "Kiyoto", "Binh An Kinh");
            Add("难波", "Naniwa", "浪速", "Naniwa", "Nanioua", "Naniwah", "Namba", "Naniva", "Naaniva", "Nan Ba");
            Add("筑紫", "Tsukushi", "筑紫野", "Tsukusi", "Tsoukousi", "Tsukush", "Tsukushi", "Chikushi", "Chukushi", "Truc Tu");
            Add("武藏", "Musashi", "武藏野", "Mousashi", "Mousasi", "Musash", "Musashi", "Musasi", "Mushashi", "Vu Tang");
            Add("庆州", "Gyeongju", "金城", "Kyongju", "Kiongtzou", "Kyungju", "Keishu", "Kyongjoo", "Gyeongju", "Khanh Chau");
            Add("开京", "Kaegyong", "松岳", "Kaesong", "Kaisong", "Kaysung", "Kaikyo", "Gaeseong", "Kaesang", "Khai Kinh");
            Add("平壤", "Pyongyang", "西京", "Pyengyang", "Piongkiang", "Byungyang", "Heijo", "Pyongyang", "Piyongyang", "Binh Nhuong");
            Add("逻些", "Rasa", "逻娑", "Lhasa", "Lasa", "Lahsa", "Rasa", "Juu", "Lahasa", "La Ta");
            Add("拉萨", "Lhasa", "逻些", "Lhassa", "Lasa", "Lahsa", "Rasa", "Juu", "Lahasa", "La Tat");
            Add("昌都", "Chamdo", "察木多", "Chamdo", "Tsamnto", "Jamdu", "Chamu-do", "Chamdu", "Chamda", "Xuong Do");
            Add("山南", "Shannan", "雅砻", "Yarlung", "San Nan", "Shanan", "Sannan", "Yarlang", "Yarlunga", "Son Nam");
            Add("大理", "Dali", "羊苴咩", "Tali-fu", "Ntali", "Dali", "Dairi", "Daly", "Dalika", "Dai Ly");
            Add("昆明", "Kunming", "拓东", "Yunnan-fu", "Kounmingk", "Kunmingh", "Konmei", "Kunmin", "Kunming", "Con Minh");
            Add("吴哥", "Angkor", "禄兀", "Angkor", "Angkoron", "Ankur", "Ankoru", "Angkur", "Nagara", "Ang Ko");
            Add("吴哥南境", "South Angkor", "吴哥南郊", "South Angkor", "Notio Angkor",
                "Janub Ankur", "Minami Ankoru", "Guney Angkor", "Dakshina Nagara", "Nam Ang Ko");
            Add("蒲甘", "Bagan", "蒲甘故都", "Pagan", "Paganon", "Baghan", "Bagan", "Pakan", "Arimaddana", "Bo Cam");
            Add("卑谬", "Prome", "室利差呾罗", "Prome", "Promeia", "Barum", "Pi", "Pyay", "Sri Ksetra", "Ty Mieu");
            Add("升龙", "Thang Long", "大罗", "Kecho", "Thanglon", "Tang Lung", "Shoryu", "Tang Long", "Udita Naga", "Thang Long");
            Add("红河", "Red River", "元江", "Red River", "Erythros Potamos",
                "An-Nahr al-Ahmar", "Koga", "Kizil Irmak", "Lohita Nadi", "Song Hong");

            // Silk Road, steppe and western Asia
            Add("喀什噶尔", "Kashgar", "疏勒", "Cascar", "Kasgara", "Kashghar", "Kashugaru", "Qeshqer", "Kashigar", "Kha Thap");
            Add("高昌", "Qocho", "西州", "Kara-Khoja", "Kotsou", "Qara Khwaja", "Kosho", "Qochu", "Gaochang", "Cao Xuong");
            Add("阿得", "Itil", "阿提尔", "Atil", "Atilon", "Al-Khazar", "Ichiru", "Itil", "Atala", "A Dac");
            Add("萨克尔", "Sarkel", "白寨", "Sarkel", "Sarkelon", "Sarkal", "Sarukeru", "Sari Kal", "Sarakela", "Ta Khac");
            Add("伏尔加", "Volga", "伏尔迦", "Volga", "Rha", "Nahr Itil", "Voruga", "Idil", "Volga Nadi", "Von Ga");
            Add("保加尔", "Bolghar", "不里阿耳", "Bolgar", "Boulgaron", "Bulghar", "Borugaru", "Bolghar", "Bulgara", "Bao Gia Nhi");
            Add("喀山", "Kazan", "喀赞", "Casan", "Kazani", "Kazan", "Kazan-shi", "Qazan", "Kajana", "Kha Son");
            Add("草原", "Uly Dala", "大草原", "Great Steppe", "Skythia", "Dasht-i Qipchaq", "Sogen", "Uly Dala", "Trinabhumi", "Thao Nguyen");
            Add("布哈拉", "Bukhara", "捕喝", "Bocara", "Boukhara", "Bukhara", "Buhara", "Buxoro", "Bukhara Sharif", "Bo Ha La");
            Add("木鹿", "Merv", "末禄", "Merv", "Antiocheia Margiane", "Marw", "Meruvu", "Mary", "Margiana", "Moc Loc");
            Add("麦加", "Mecca", "天方", "Mecca", "Mekke", "Makkah", "Mekka", "Makka", "Maka", "Me Ca");
            Add("麦地那", "Medina", "麦底纳", "Medina", "Medini", "Al-Madinah", "Madina", "Medine", "Madina Munawwara", "Me Di Na");
            Add("伊斯法罕", "Isfahan", "亦思法杭", "Ispahan", "Aspadana", "Esfahan", "Isufahan", "Isfahan", "Isphahan", "Y Tu Pha Han");
            Add("内沙布尔", "Nishapur", "尼沙普尔", "Nishapur", "Nisapour", "Naysabur", "Nishapuru", "Nisabur", "Nishapura", "Ne Sa Bu");
            Add("喀布尔", "Kabul", "迦布罗", "Cabul", "Kaboura", "Kabul", "Kaburu", "Kabil", "Kubha", "Ca Bun");
            Add("加兹尼", "Ghazni", "伽色尼", "Ghazna", "Gazni", "Ghaznah", "Gazuni", "Gazne", "Gajini", "Gia Ni");
            Add("雷伊", "Rayy", "剌夷", "Rey", "Rhagai", "Ar-Rayy", "Rei", "Ray", "Rayi", "Ray Y");
            Add("大不里士", "Tabriz", "桃里寺", "Tauris", "Tauriza", "Tabriz", "Taburizu", "Tebriz", "Tabariz", "Ta Brit");

            // Mediterranean and North Africa
            Add("突尼斯", "Tunis", "突尼丝", "Tunis", "Tunes", "Tunis al-Khadra", "Chunisu", "Tunus", "Tunisa", "Tu Nit");
            Add("巴勒莫", "Palermo", "巴勒摩", "Palermo", "Panormos", "Balarm", "Parerumo", "Palermu", "Palerma", "Pa Lec Mo");
            Add("非斯", "Fes", "菲斯", "Fez", "Phes", "Fas", "Fesu", "Fes", "Fasa", "Phet");
            Add("丹吉尔", "Tangier", "坦吉尔", "Tangiers", "Tingis", "Tanja", "Tanjiru", "Tanca", "Tanjira", "Tang Gie");
            Add("科尔多瓦", "Cordoba", "哥多华", "Corduba", "Kordove", "Qurtuba", "Korudoba", "Kurtuba", "Kordova", "Co Do Va");
            Add("托莱多", "Toledo", "托雷多", "Toletum", "Toleto", "Tulaytula", "Toredo", "Toledo", "Toledoa", "To Le Do");
            Add("塞维利亚", "Sevilla", "塞维亚", "Seville", "Hispalis", "Ishbiliya", "Sebiria", "Isbiliye", "Seviliya", "Xe Vi La");
            Add("格拉纳达", "Granada", "格拉那达", "Granada", "Granata", "Gharnata", "Guranada", "Girnata", "Garanada", "Gra Na Da");
            Add("特拉比松", "Trebizond", "特拉布宗", "Trebizond", "Trapezous", "Tarabuzun", "Torabuzon", "Trabzon", "Tarabajun", "Tra Bi Don");
            Add("那不勒斯", "Naples", "拿坡里", "Naples", "Neapolis", "Nabuli", "Napori", "Napoli", "Nepoli", "Na Po Li");
            Add("希腊", "Hellas", "希腊地", "Greece", "Hellas", "Al-Yunan", "Girisha", "Yunanistan", "Yavana", "Hy Lap");
            Add("普雷斯拉夫", "Preslav", "普列斯拉夫", "Preslav", "Preslava", "Brislav", "Puresurafu", "Eski Istanbul", "Praslav", "Pre Xlap");
            Add("索非亚", "Sofia", "索菲亚", "Serdica", "Serdike", "Sufiya", "Sofia", "Sofya", "Sophiya", "Xo Phi A");
            Add("保加利亚", "Bulgaria", "保加利", "Bulgaria", "Boulgaria", "Bulghariya", "Burugaria", "Bulgaristan", "Balgariya", "Bun Ga Ri");
            Add("阿克苏姆", "Aksum", "阿克森", "Axum", "Axomis", "Aksoum", "Akusumu", "Aksum", "Akshuma", "Ac Xum");
            Add("贡德尔", "Gondar", "贡达尔", "Gondar", "Gontar", "Gundar", "Gondaru", "Gonder", "Gondara", "Gon Da");
            Add("高", "Gao", "加奥", "Gawo", "Gaou", "Kawkaw", "Gao", "Gaw", "Gavao", "Cao");
            Add("卡内姆", "Kanem", "加奈姆", "Kanem", "Kanemou", "Kanim", "Kanemu", "Kanam", "Kanema", "Ca Nem");

            // South Asia
            Add("曲女城", "Kanyakubja", "羯若鞠阇", "Kannauj", "Kanogiza", "Qannawj", "Kannyakuja", "Kanaoj", "Kanyakubja", "Khuc Nu");
            Add("乌贾因", "Ujjain", "邬阇衍那", "Oujein", "Ozene", "Ujjayn", "Ujjain", "Uceyn", "Ujjayini", "U Gian");
            Add("木尔坦", "Multan", "茂罗三部卢", "Multan", "Malli", "Al-Multan", "Murutan", "Multen", "Mulasthana", "Moc Tan");
            Add("高达", "Gauda", "乔荼", "Gaur", "Gaouda", "Gawr", "Gauda", "Gor", "Gauda Desa", "Cao Da");
            Add("瓦拉纳西", "Varanasi", "波罗奈", "Benares", "Baranasi", "Banaras", "Baranashi", "Benaras", "Kashi", "Ba La Nai");
            Add("卡利安尼", "Kalyani", "迦梨耶尼", "Kalyan", "Kaliane", "Kalyani", "Karyani", "Kalian", "Kalyana", "Ca Ly Ni");
            Add("代干", "Deccan", "德干", "Deccan", "Dakhine", "Ad-Dakkan", "Dekkan", "Dekan", "Dakshinapatha", "De Can");
            Add("朱罗曼陀罗", "Cholamandalam", "朱罗曼荼罗", "Coromandel", "Koromantelon",
                "Maabar", "Koromanderu", "Korumandel", "Cholamandalam", "Chu La");
            Add("马杜赖", "Madurai", "摩菟来", "Madura", "Modoura", "Madura'i", "Madurai", "Maduray", "Mathurai", "Ma Du Rai");

            // Western, northern and eastern Europe
            Add("图卢兹", "Toulouse", "土鲁斯", "Toulouse", "Tolosa", "Tulusha", "Turuzu", "Tulus", "Tuluj", "Tu Lu Do");
            Add("里昂", "Lyon", "里翁", "Lugdunum", "Lougdounon", "Liyun", "Riyon", "Lyon", "Liyon", "Li Ong");
            Add("鲁昂", "Rouen", "卢昂", "Rouen", "Rotomagos", "Ruwan", "Ruan", "Ruen", "Ruana", "Ru Ang");
            Add("法兰克福", "Frankfurt", "法兰克渡", "Franconofurt", "Frangkfourti",
                "Frankfurt", "Furankufuruto", "Frankfort", "Phrenkphart", "Phran Phuot");
            Add("亚琛", "Aachen", "阿亨", "Aix-la-Chapelle", "Akisgranon", "Akhin", "Ahen", "Aachen", "Akhen", "A Chen");
            Add("慕尼黑", "Munich", "明兴", "Munich", "Monacho", "Miyunikh", "Myunhen", "Munih", "Myunikh", "Muy Nich");
            Add("威尼斯", "Venice", "威尼西亚", "Venice", "Venetia", "Al-Bunduqiyya", "Venezia", "Venedik", "Venis", "Ve Ni");
            Add("米兰", "Milan", "米拉诺", "Mediolanum", "Mediolanon", "Milanu", "Mirano", "Milano", "Milan", "Mi Lan");
            Add("莱昂", "Leon", "利昂", "Legion", "Legeon", "Layun", "Reon", "Leyon", "Leon", "Le On");
            Add("布尔戈斯", "Burgos", "布尔戈士", "Burgi", "Bourgos", "Burghush", "Burugosu", "Burgos", "Burgosa", "Bu Got");
            Add("威尔特", "Wiltshire", "威尔特郡", "Wiltshire", "Ouiltoun", "Wiltshir", "Wirutosha", "Viltshir", "Viltashir", "Uyn So");
            Add("都柏林", "Dublin", "都伯林", "Dublin", "Douvlino", "Dublinah", "Daburin", "Dablin", "Dabaleen", "Do Ba Linh");
            Add("西兰", "Sjaelland", "西兰岛", "Zealand", "Zilandia", "Shiland", "Sheran", "Zelanda", "Jiland", "Tay Lan");
            Add("日德兰", "Jylland", "日德兰半岛", "Jutland", "Ioutlandia", "Yutland", "Yutorando", "Yutlandiya", "Jataland", "Giu Lan");
            Add("乌普萨拉", "Uppsala", "乌普沙拉", "Upsala", "Oupsala", "Ubsala", "Uppusara", "Uppsala", "Upasala", "Up Xa La");
            Add("基辅", "Kyiv", "基夫", "Kyiv", "Kioava", "Kuyaba", "Kiiu", "Kiyev", "Kiv", "Kiep");
            Add("诺夫哥罗德", "Novgorod", "诺夫哥罗得", "Holmgard", "Nemogardas", "Nufgharad", "Novugorodo", "Novgorod", "Navagarh", "Nov Go Rot");
            Add("斯摩棱斯克", "Smolensk", "斯摩连斯克", "Smolensko", "Smolenskon", "Ismulinsk", "Sumorensuku", "Smolensk", "Samolensk", "Xmo Len");
            Add("布拉格", "Prague", "布拉哈", "Prague", "Praga", "Barag", "Puraha", "Prag", "Praag", "Pra Ha");
            Add("纽伦堡", "Nuremberg", "纽伦贝格", "Nuremberg", "Nuremvergi", "Nurimbirgh", "Nyurunberuku", "Nurnberg", "Nyurambarg", "Nu Rem Bec");
            Add("巴塞罗那", "Barcelona", "巴塞隆纳", "Barcelona", "Barkelon", "Barshaluna", "Baruserona", "Barselona", "Barsilona", "Ba Xe Lo Na");
            Add("埃斯泰尔戈姆", "Esztergom", "埃斯特加姆", "Strigonium", "Strigonion", "Istirghum", "Esuterugomu", "Estergon", "Esteergom", "Et Te Gom");
            Add("布达", "Buda", "布陀", "Ofen", "Vouda", "Budun", "Buda", "Budin", "Budaa", "Bu Da");
            Add("克拉科夫", "Krakow", "克拉考", "Cracow", "Krakovia", "Krakuf", "Kurakufu", "Krakov", "Krakav", "Kra Cop");
            Add("格涅兹诺", "Gniezno", "格涅斯诺", "Gnesen", "Gnieznon", "Ghniznu", "Gunezuno", "Gniezno", "Gnezana", "Gnie Do");
            Add("切尔尼戈夫", "Chernihiv", "切尔尼希夫", "Chernihiv", "Tzernigov", "Tshirniguf", "Cherunihiu", "Chernigov", "Chernihav", "Che Nhi Gov");
            Add("弗拉基米尔", "Vladimir", "弗拉迪米尔", "Vladimir", "Vladimiros", "Filadimir", "Urajimiru", "Vladimer", "Vladimira", "Vla Di Mia");

            // Additional province keys and common alternative spellings.
            sites["Rome"] = sites["Roma"];
            sites["Londinium"] = sites["London"];
            sites["Antioch"] = sites["Antiocheia"];
            sites["Byzantion"] = sites["Constantinople"];
            sites["Gaeseong"] = sites["Kaegyong"];
            sites["Kaesong"] = sites["Kaegyong"];
            sites["Kyoto"] = sites["Heian-kyo"];
            sites["Pagan"] = sites["Bagan"];
            sites["Thăng Long"] = sites["Thang Long"];
            sites["Ghazna"] = sites["Ghazni"];
            sites["Ujjayini"] = sites["Ujjain"];
            sites["Tangiers"] = sites["Tangier"];
            sites["Fez"] = sites["Fes"];
            sites["Córdoba"] = sites["Cordoba"];
            sites["Seville"] = sites["Sevilla"];
            sites["Napoli"] = sites["Naples"];
            sites["Trabzon"] = sites["Trebizond"];
            sites["München"] = sites["Munich"];
            sites["Munchen"] = sites["Munich"];
            sites["Venezia"] = sites["Venice"];
            sites["Milano"] = sites["Milan"];
            sites["León"] = sites["Leon"];
            sites["Sjælland"] = sites["Sjaelland"];
            sites["Jutland"] = sites["Jylland"];
            sites["Kiev"] = sites["Kyiv"];
            sites["Praha"] = sites["Prague"];
            sites["Nürnberg"] = sites["Nuremberg"];
            sites["Nurnberg"] = sites["Nuremberg"];
            sites["Kraków"] = sites["Krakow"];
            sites["Chernigov"] = sites["Chernihiv"];
            return sites;
        }

        internal static bool HistoricalReading(string original, string rendered)
        {
            string[] readings;
            return !string.IsNullOrEmpty(original) && !string.IsNullOrEmpty(rendered) &&
                Sites.TryGetValue(original, out readings) &&
                (original == rendered || Array.IndexOf(readings, rendered) >= 0);
        }

        // Old saves can predate separate county names. A modern county that
        // already has local readings must never adopt one as its missing root.
        internal static void AdoptSeat(DeJureTitle title, string seatName, bool custom, bool recoverOldSeats)
        {
            if (!recoverOldSeats || title.ZoneCount <= 0 || title.HasReadings ||
                !string.IsNullOrWhiteSpace(title.Name)) return;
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

        internal static string Custom(DeJureTitle title, int style)
        {
            if (title == null || !title.HasReadings || style < 0 || style >= StyleCount) return string.Empty;
            return title.Readings[style] ?? string.Empty;
        }

        internal static string Reading(DeJureTitle title, int style, bool regional)
        {
            if (title == null) return string.Empty;
            string custom = Custom(title, style);
            return custom.Length > 0 ? custom : Local(title.Name, title.ToponymStyle, style, regional);
        }

        internal static bool SetReading(DeJureTitle title, int style, string value)
        {
            if (title == null || style < 0 || style >= StyleCount || value == null || value.Length > 32) return false;
            if (value.Length != 0)
            {
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    if (char.IsControl(c) || c == '|' || c == '<' || c == '>' || c == '\u2028' || c == '\u2029') return false;
                    if (!char.IsSurrogate(c)) continue;
                    if (!char.IsSurrogatePair(value, i)) return false;
                    i++;
                }
                value = value.Trim();
                if (value.Length == 0) return false;
            }
            if (Custom(title, style) == value) return true;
            if (value.Length == 0)
            {
                title.Readings[style] = null;
                if (title.ReadingCount == 0) title.Readings = null;
            }
            else
            {
                if (!title.HasReadings) title.Readings = new string[StyleCount];
                title.Readings[style] = value;
            }
            // RefreshTitleName compares Display against the new form before
            // deciding whether a primary realm actually changed its name.
            if (title.LocalStyle == style) title.LocalStem = string.Empty;
            return true;
        }

        internal static bool UpdateLocal(DeJureTitle title, int style, bool regional, bool force = false)
        {
            if (title.ZoneCount <= 0 || !title.Named) return false;
            if (!force && style == title.LocalStyle && !string.IsNullOrEmpty(title.LocalStem)) return false;
            title.ToponymStyle = Anchor(title.ToponymStyle, style);
            title.LocalStyle = style;
            title.LocalStem = Reading(title, style, regional);
            return true;
        }

        // Record the first settlement before the next census elects the largest
        // city. A second settlement can read the same name in its own language.
        internal static string SettlementName(DeJureTitle county, int style)
        {
            county.ToponymStyle = Anchor(county.ToponymStyle, style);
            return style == county.LocalStyle && !string.IsNullOrEmpty(county.LocalStem)
                ? county.LocalStem : Reading(county, style, false);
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
            string roots = land == Land.Island || land == Land.Coast ? MarineRoots :
                land == Land.Desert ? AridRoots : RootChars;
            string endings = FeatureChars[(int)land];
            uint state = unchecked((uint)seed ^ (uint)(tier + 1) * 0x9e3779b9u ^ (uint)(index + 1) * 0x85ebca6bu);
            string stem = null;
            for (int attempt = 0; attempt < 32; attempt++)
            {
                state = unchecked(state * 1664525u + 1013904223u);
                uint roll = state ^ (state >> 16);
                char root = roots[(int)(roll % roots.Length)];
                int kinds = land == Land.Island && attempt == 0 ? 4 : endings.Length;
                char ending = endings[(int)((roll >> 8) % kinds)];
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
                {
                    // In these traditions the feature precedes the modifier.
                    if (style == 3) term = ArabicModifier(name[n - 2], name[n - 1], term);
                    return place + " " + term + (prefix == null ? "" : " " + prefix[style]);
                }
                string lead = prefix == null ? "" : prefix[style] + (style == 0 ? "" : " ");
                if (style == 2 && term.EndsWith("o", StringComparison.Ordinal) && "aeiou".IndexOf(place[0]) >= 0)
                    term = term.Substring(0, term.Length - 1);
                if (style == 6 && term[term.Length - 1] == 'a' && place[0] == 'a') place = place.Substring(1);
                bool separate = style == 5 || (style == 1 && char.IsUpper(place[0]));
                return lead + term + (separate ? " " : "") + place;
            }

            string[] readings;
            if (Sites.TryGetValue(name, out readings)) return readings[style];
            if (name[0] >= 0x2e80)
            {
                switch (style)
                {
                    case 0: return Attach(name, regional ? "境" : "城", "府");
                    case 1: return Attach(name, regional ? "兰" : "堡", regional ? "边地" : "镇");
                    case 2: return Attach(name, regional ? "西亚" : "波利斯", "城");
                    case 3: return Prefix(name, regional ? "比拉德·" : "麦地那·");
                    case 4: return Attach(name, regional ? "之地" : "之里", "町");
                    case 5: return Attach(name, regional ? "兀鲁思" : "浩特", "营");
                    case 6: return Attach(name, regional ? "提舍" : "补罗", "城");
                    default: return Prefix(name, regional ? "芒·" : "城·");
                }
            }
            switch (style)
            {
                case 0: return Attach(name, regional ? " Zhou" : " Cheng", " Fu");
                case 1:
                    if (name.EndsWith("burg", StringComparison.OrdinalIgnoreCase)) return name.Substring(0, n - 4) + "borough";
                    if (name.IndexOf(' ') >= 0) return Prefix(name, regional ? "March of " : "Fort ");
                    return Attach(name, regional ? "mark" : "burg", "shire");
                case 2: return Attach(name, regional ? "ia" : "polis", " Chora");
                case 3: return Prefix(name, regional ? "Bilad " : "Madinat ");
                case 4: return Attach(name, regional ? "-no-kuni" : "-no-sato", "-machi");
                case 5: return Attach(name, regional ? " Eli" : " Kent", " Ordu");
                case 6: return Attach(name, regional ? "desha" : "pura", " Nagar");
                default: return Prefix(name, regional ? "Xu " : "Thanh ");
            }
        }

        private static string Attach(string stem, string suffix, string alternate)
        {
            return stem + (stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? alternate : suffix);
        }

        private static string Prefix(string stem, string prefix)
        {
            return stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? stem : prefix + stem;
        }

        private static string ArabicModifier(char root, char feature, string term)
        {
            bool feminine = "泉泽林丘井岛屿岸洲汀峰岩台".IndexOf(feature) >= 0;
            switch (root)
            {
                case '白': return feminine ? "al-Bayda" : "al-Abyad";
                case '黑': return feminine ? "as-Sawda" : "al-Aswad";
                case '赤': return feminine ? "al-Hamra" : "al-Ahmar";
                case '青': return feminine ? "al-Khadra" : "al-Akhdar";
            }
            // The article assimilates to the initial sun consonant in speech.
            if (term.StartsWith("Th", StringComparison.Ordinal)) return "ath-" + term;
            if (term.StartsWith("Dh", StringComparison.Ordinal)) return "adh-" + term;
            if (term.StartsWith("Sh", StringComparison.Ordinal)) return "ash-" + term;
            return ("TDRZSNL".IndexOf(term[0]) >= 0 ? "a" + char.ToLowerInvariant(term[0]) + "-" : "al-") + term;
        }
    }
}

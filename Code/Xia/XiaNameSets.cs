using System.Collections.Generic;

namespace CK3TabletopMod
{
    // AW3 Xia fallback names. Retain the IDs referenced by imported cultures and languages.
    internal static class XiaNameSets
    {
        private const string SINO_ONOMASTICS = "016V4Cf|0:ch g h l m q sh w x y zh;1:ang ao ei en i ia in iu ou u uo;4:a e i o u;6:b ch d f g h k m n sh";

        internal const string DefaultSet = "Xia_default_set";
        internal const string AllianceGenerator = "Xia_alliance";
        internal const string CityGenerator = "Xia_city";
        internal const string ClanGenerator = "Xia_clan";
        internal const string CultureGenerator = "Xia_culture";
        internal const string KingdomGenerator = "Xia_kingdom";
        internal const string LanguageGenerator = "Xia_language";
        internal const string ReligionGenerator = "Xia_religion";
        internal const string SubspeciesGenerator = "Xia_subspecies";
        internal const string UnitGenerator = "Xia_name";

        public static void Init()
        {
            if (AssetManager.name_sets.has(DefaultSet)) return;
            RegisterVanillaFallbackGenerators();
            RegisterNameSet();
        }

        private static void RegisterNameSet()
        {
            var set = AssetManager.name_sets.add(new NameSetAsset { id = DefaultSet });

            set.city = CityGenerator;
            set.clan = ClanGenerator;
            set.culture = CultureGenerator;
            set.family = ClanGenerator;
            set.kingdom = KingdomGenerator;
            set.language = LanguageGenerator;
            set.unit = UnitGenerator;
            set.religion = ReligionGenerator;
        }

        private static void RegisterVanillaFallbackGenerators()
        {
            RegisterDictionaryGenerator(
                UnitGenerator,
                new[]
                {
                    "given", "\u53D1,\u653F,\u90A6,\u4E15,\u708E,\u660C,\u8D77,\u4FE1,\u826F,\u6BC5,\u5E73,\u5EF6,\u6B66,\u6587,\u5FB7,\u660E,\u5B89,\u6210,\u662D,\u5BA3,\u7A46,\u6853,\u666F,\u5143,\u4F2F,\u4EF2,\u53D4,\u5B63",
                    "given2", "\u4E4B,\u5143,\u5B50,\u5FB7,\u660E,\u6587,\u6B66,\u5B89,\u5E73,\u6210",
                    "han", "邦,盈,恒,启,彻,弗陵,病已,奭,骜,欣,衎,婴,如意,长,肥,恢,建,旦,胥,髆,贺,据,进,弘,章,和,祜,保,缵,志,宏,协,秀,庄,炟,肇,隆,良,平,信,参,何,勃,绾,苍,亚夫,广,青,去病,迁,向,歆,雄,衡,固,超,宪,伦,融,邕,玄,彪,寿,宠,霸,敞,禹,恭,恽,延年,宽饶,汤,吉,福,光,丰,商,友,定,武,德,明,安,成,昭,宣,穆,景,元"
                },
                "given,given2",
                "han,given2");

            RegisterDictionaryGenerator(
                CityGenerator,
                new[]
                {
                    "real", "广南,淮阴,昌平,太原,榆次,静乐,碎叶,玄池,长道,同谷,武都,盘堤,万年,渭南,蓝田,咸阳,醴泉,富平,泾阳,武功,许昌,汝南,荆北,新野,兴元,襄阳,周至,京兆,夏绥,朔方,玄菟,京畿,海西,海东,下邽,华阴,潼关,华山,冯翊,郃阳,白水,韩城,新平,永寿,安化,方渠,萧关,阴盘,安定,临泾,襄平,建业,汉中,羲和,剑阁,永安,南中,建宁,成都,上洛,扶风,汧阳,彭原,顺化,洛交,中部,咸宁,延安,灵武,会宁,五原,嵩山,阳翟,鲁山,弘农,朱阳,芮城,崤谷,银川,宁朔,怀德,榆林,新秦,九原,安康,汉南,保定,平凉,梓潼,南海,交趾,巴蜀,会稽,柴桑,建安,江夏,江陵,荆南,长沙,武陵,零陵,桂阳,吴越,麟游,陈仓,岐山,鹑觚,良原,上邽,藩安,曲阜,海阴,东阳,秦岭,清水,汴宋,东林,陇城,街亭,成纪,伏羌,襄武,渭源,溢乐,祐川,灵川,南亭,昌明,荆楚,下邳,武威,天水,赤水,广陵,淮南,寿春,庐江,北平,陈留,濮阳,南皮,平原,北海,司隶,蓟,陇南,邺,宛,上庸,晋阳,延福,城平,大斌,鸣沙,凤翔,汧源,华亭,平高,德阳,严州,山州,峦州,罗州,潘州,容州,辩州,白州,牢州,钦州,禺州,滚州,汤州,武峨州,粤州,芝州,爱州,福禄州,长州,罐州,林州,景州,峰州,陆州,廉州,雷州,笼州,环州,德化州,郎茫州,崖州,儋州,琼州,振州,万安州,幽州,并州,冀州,华州,同州,坊州,丹州,凤翔府,邪州,泾州,陇州,宁州,庆州,娜州,定州,绥州,秦州,成州,渭州,兰州,临州,河州,武州,洮州,廓州,叠州,宕州,凉州,甘州,瓜州,伊州,沙州,西州,银州,夏州,灵州,盐州,丰州,会州,宥州,胜州,麟州,成都府,汉州,彭州,蜀州,眉州,锦州,剑州,梓州,阆州,果州,遂州,普州,陵州,资州,荣州,简州,嘉州,邛州,雅州,黎州,泸州,茂州,翼州,涂州,炎州,彻州,向州,冉州,穹州,笮州,戎州,嵩州,松州,文州,扶州,龙州,当州,悉州,恭州,保州,真州,霸州,柘州,长安,宋州,汴州,孟州,陕州,郑州,虢州,汝州,许州,蔡州,陈州,颍州,亳州,濮州,郓州,泗州,海州,兖州,徐州,宿州,沂州,密州,齐州,青州,棣州,莱州,登州,洛阳,吴,绛州,晋州,隰州,汾州,慈州,潞州,泽州,沁州,辽州,蔚州,忻州,岚州,石州,朔州,云州,小沛,怀州,卫州,相州,魏州,澶州,博州,贝州,洛州,磁州,邢州,赵州,深州,沧州,德州,祁州,易州,瀛州,莫州,豫州,涿州,檀州,妫州,平州,顺州,归顺州,营州,燕州,威州,慎州,玄州,崇州,夷宾州,师州,鲜州,带州,沃州,昌州,归义州,瑞州,信州,青山州,凛州,扬州,兴州,凤州,利州,通州,洋州,合州,集州,巴州,蓬州,壁州,商州,金州,开州,渠州,渝州,邓州,唐州,均州,房州,隋州,郢州,襄州,复州,江陵府,硖州,归州,夔州,万州,忠州,交州,益州,楚州,和州,濠州,寿州,光州,蕲州,申州,黄州,安州,舒州,江州,润州,常州,苏州,湖州,杭州,越州,明州,台州,婺州,衢州,睦州,歙州,处州,温州,福州,泉州,建州,汀州,漳州,宣州,池州,洪州,虔州,抚州,吉州,袁州,鄂州,岳州,潭州,衡州,澧州,朗州,永州,道州,郴州,邵州,连州,黔州,辰州,施州,巫州,夷州,播州,思州,费州,南州,溪州,溱州,珍州,珜州,云南,虎牢关,阳平关,陈仓关,壶关,葭萌关,广州,韶州,潮州,循州,贺州,端州,新州,康州,封州,泷州,恩州,春州,高州,藤州,义州,窦州,勤州,桂州,昭州,富州,梧州,蒙州,龚州,浔州,郁林州,平琴州,宾州,澄州,绣州,象州,柳州,融州,邕州,贵州,党州,横州,田州"
                },
                "real");

            RegisterDictionaryGenerator(
                ClanGenerator,
                new[]
                {
                    "home", "\u6D1B,\u5468,\u79E6,\u664B,\u9C81,\u9F50,\u695A,\u71D5,\u8D75,\u5B8B,\u90D1,\u536B,\u9648,\u8521,\u5434,\u8D8A",
                    "shi", "\u59EC,\u5B34,\u5218,\u66F9,\u53F8\u9A6C,\u59DC,\u59DA,\u59D2,\u4EFB,\u98CE,\u718A,\u5B50,\u59AB,\u59AB,\u59D3"
                },
                "home,shi");

            RegisterDictionaryGenerator(
                CultureGenerator,
                new[]
                {
                    "origin", "\u8BF8\u590F,\u534E\u590F,\u4E2D\u539F,\u6CB3\u6D1B,\u4E5D\u5DDE,\u793C\u4E50,\u9752\u94DC",
                    "suffix", "\u6587\u5316,\u96C5\u98CE,\u793C\u5236"
                },
                "origin,suffix");

            RegisterDictionaryGenerator(
                KingdomGenerator,
                new[]
                {
                    "name", "齐,鲁,晋,燕,卫,宋,郑,陈,蔡,曹,滕,杞,许,邢,吴,越,秦,楚,韩,赵,魏,中山,代,梁,唐,南燕,管,霍,郕,郜,毛,毕,邘,应,蒋,芮,沈,单,召,刘,荣,甘,樊,祭,温,滑,苏,原,詹,酆,聃,密,杜,霸,虢,东虢,西虢,南虢,北虢,虞,贾,荀,耿,冀,井,缙,杨,凡,共,巩,邾,邹,小邾,郳,莒,纪,莱,谭,遂,鄅,郯,鄫,任,宿,须句,颛臾,根牟,牟,介,鄣,蒲姑,奄,薛,葛,戴,萧,徐,舒,舒鸠,舒蓼,舒庸,舒龙,舒鲍,钟离,钟吾,六,英,黄,江,弦,息,道,房,顿,胡,项,申,吕,谢,鄀,鄾,鄂,随,曾,罗,邓,绞,权,庸,麇,夔,郧,贰,轸,巴,蜀,苴,鱼,彭,巢,桐,柏,赖,黎,州,淳于,莘,焦,茅,费,郇,胙,郐,鄢,阳,章,程,习,邿,鄟,蓼,厉,肥,鼓,潞,蓟,鲜虞,仇由,孤竹,令支,无终,义渠,大荔,犬戎,山戎,骊戎,姜戎,陆浑,白狄,赤狄,林胡,楼烦,东胡,戎蛮,曲沃,安陵,东周,西周,有穷,甲父,祝其,微,丰,瑕,观,骀,箕,蓐,向,谷,祝,聂,叶"
                },
                "name");

            RegisterDictionaryGenerator(
                AllianceGenerator,
                new[]
                {
                    "fixed_alliance", "Nine Provinces League,Four Seas Pact,Jade Concord,Xia Covenant"
                },
                "fixed_alliance");

            RegisterDictionaryGenerator(
                LanguageGenerator,
                new[]
                {
                    "root", "\u590F,\u534E\u590F,\u8BF8\u590F,\u96C5,\u4E2D\u539F,\u6CB3\u6D1B,\u4E5D\u5DDE,\u738B\u757F,\u793C\u4E50,\u90A6\u56FD",
                    "ending", "\u8BED",
                    "classic_ending", "\u96C5\u8A00,\u534E\u8A00",
                    "fixed_language", "\u590F\u8BED,\u96C5\u8A00,\u534E\u8A00,\u8BF8\u590F\u96C5\u8A00,\u4E5D\u5DDE\u96C5\u8A00"
                },
                "root,ending",
                "root,classic_ending",
                "fixed_language");

            RegisterDictionaryGenerator(
                ReligionGenerator,
                new[]
                {
                    "root", "\u793E\u7A37,\u5B97\u5E99,\u793C\u4E50,\u534E\u590F,\u8BF8\u590F,\u5929\u547D,\u738B\u757F,\u6CB3\u6D1B,\u4E5D\u5DDE",
                    "ending", "\u793C,\u796D,\u7956\u7940,\u5927\u793C,\u4FE1\u4EF0",
                    "fixed_religion", "\u793E\u7A37\u793C,\u5B97\u5E99\u793C,\u793C\u4E50\u7956\u7940,\u534E\u590F\u5927\u793C,\u8BF8\u590F\u793C,\u5929\u547D\u793C,\u738B\u757F\u7956\u7940,\u6CB3\u6D1B\u793C"
                },
                "root,ending",
                "fixed_religion");

            RegisterDictionaryGenerator(
                SubspeciesGenerator,
                new[]
                {
                    "prefix", "\u6CB3\u6D1B,\u4E2D\u539F,\u4E5D\u5DDE,\u738B\u757F,\u9752\u94DC,\u7384\u9E1F,\u793C\u4E50,\u90A6\u56FD,\u6D1B\u9091,\u9550\u4EAC",
                    "base", "\u590F\u4EBA",
                    "fixed_subspecies", "\u534E\u590F\u4EBA,\u8BF8\u590F\u4EBA,\u6CB3\u6D1B\u590F\u4EBA,\u4E2D\u539F\u590F\u4EBA,\u4E5D\u5DDE\u590F\u4EBA,\u738B\u757F\u590F\u4EBA,\u793C\u4E50\u590F\u4EBA,\u7384\u9E1F\u590F\u4EBA"
                },
                "prefix,base",
                "fixed_subspecies");
        }

        private static void RegisterDictionaryGenerator(string pId, string[] pDictPairs, params string[] pTemplates)
        {
            if (AssetManager.name_generator.has(pId)) return;
            var generator = AssetManager.name_generator.add(new NameGeneratorAsset { id = pId });

            generator.use_dictionary = true;
            generator.dict_parts = new Dictionary<string, string>();
            generator.templates = new List<string[]>();
            generator.vowels = NameGeneratorAsset.vowels_all;
            generator.consonants = NameGeneratorAsset.consonants_all;
            generator.onomastics_templates = new List<string>();
            generator.addOnomastic(SINO_ONOMASTICS);

            for (int i = 0; i + 1 < pDictPairs.Length; i += 2)
            {
                generator.addDictPart(pDictPairs[i], pDictPairs[i + 1]);
            }

            foreach (string template in pTemplates)
            {
                generator.addTemplate(template);
            }
        }
    }
}

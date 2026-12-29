using System;

namespace CK3TabletopMod
{
    /// <summary>
    /// Three parallel readings per naming tradition. Each is one representative
    /// language, not a claim that every tongue in a tradition shares its syntax.
    /// The speech lesson uses NamingStyle. A scribe can use another script.
    /// Keep the words in spoken order for the inscription atlas and the tutor.
    /// </summary>
    internal static class CK3LanguageExamples
    {
        internal const int TopicCount = 3;
        internal const int StyleCount = 8;

        internal sealed class Phrase
        {
            internal readonly string[] Words, Readings;
            internal readonly string[] Glosses = new string[3];
            internal string Text, Roman, Translation, Order;

            internal Phrase(string first, string second, string third, string a, string b, string c)
            {
                Words = new[] { first, second, third };
                Readings = new[] { a, b, c };
            }
        }

        internal sealed class Grammar
        {
            internal readonly string Model, Order, Rule;
            internal Grammar(string model, string order, string rule)
            {
                Model = model;
                Order = order;
                Rule = rule;
            }
        }

        // The order describes the displayed construction, not a rigid word-order rule.
        private static readonly Grammar[] Models =
        {
            new Grammar("汉语", "SVO", "先说施事，再说动作和对象。动词不随主语的人称或数变形。"),
            new Grammar("拉丁语", "SOV", "宾格标出受事，动词放在句尾。词尾能指明角色，因此语序也能变化。"),
            new Grammar("俄语", "SVO", "主格作主语，宾格作宾语。这里用第三人称单数动词，语序可随重音调整。"),
            new Grammar("阿拉伯语", "VSO", "从右向左读。这里先说动作，再交代谁做、作用于谁。也可由名词起句。"),
            new Grammar("日语", "SOV", "助词 ga 标主语，o 标宾语。动词收在末尾，助词紧跟前面的名词。"),
            new Grammar("蒙古语", "SOV", "竖读，由左列起。限定的宾语常有宾格后缀，谓语收尾。"),
            new Grammar("梵语", "SOV", "主格与宾格标明角色。这里将动词后置，词尾随人称和数变化。"),
            new Grammar("高棉语", "SVO", "动作放在主语和宾语之间。动词没有人称变化，时间常靠上下文说明。")
        };

        private static readonly string[][] Meanings =
        {
            new[] { "国王", "守护", "城池" },
            new[] { "商人", "运送", "谷物" },
            new[] { "使者", "携来", "书信" }
        };

        // Plain ASCII readings keep the phonetic cue legible when game fonts
        // do not include the original script. These are simplified transcriptions.
        private static readonly Phrase[] Phrases =
        {
            new Phrase("国王", "守护", "城池", "guowang", "shouhu", "chengchi"),
            new Phrase("商人", "运送", "谷物", "shangren", "yunsong", "guwu"),
            new Phrase("使者", "携来", "书信", "shizhe", "xielai", "shuxin"),

            new Phrase("Rex", "urbem", "defendit", "rex", "urbem", "defendit"),
            new Phrase("Mercator", "frumentum", "vehit", "mercator", "frumentum", "vehit"),
            new Phrase("Nuntius", "litteras", "affert", "nuntius", "litteras", "affert"),

            new Phrase("Король", "защищает", "город", "korol'", "zashchishchaet", "gorod"),
            new Phrase("Купец", "везёт", "зерно", "kupets", "vezyot", "zerno"),
            new Phrase("Посол", "приносит", "письмо", "posol", "prinosit", "pis'mo"),

            new Phrase("يحمي", "الملك", "المدينة", "yahmi", "al-malik", "al-madina"),
            new Phrase("ينقل", "التاجر", "الحبوب", "yanqul", "at-tajir", "al-hubub"),
            new Phrase("يجلب", "الرسول", "رسالة", "yajlib", "ar-rasul", "risala"),

            new Phrase("王が", "城を", "守る", "ou ga", "shiro o", "mamoru"),
            new Phrase("商人が", "穀物を", "運ぶ", "shounin ga", "kokumotsu o", "hakobu"),
            new Phrase("使者が", "手紙を", "届ける", "shisha ga", "tegami o", "todokeru"),

            new Phrase("ᠬᠠᠭᠠᠨ", "ᠬᠣᠲᠠ ᠶᠢ", "ᠬᠠᠮᠠᠭᠠᠯᠠᠨ᠎ᠠ", "qaghan", "qota-yi", "qamaghala-na"),
            new Phrase("ᠬᠤᠳᠠᠯᠳᠤᠭᠠᠴᠢ", "ᠲᠠᠷᠢᠶ᠎ᠠ", "ᠲᠡᠭᠡᠭᠡᠨ᠎ᠡ", "qudaldughachi", "tariya", "tegene"),
            new Phrase("ᠡᠯᠴᠢ", "ᠪᠢᠴᠢᠭ", "ᠠᠪᠴᠢᠷᠠᠨ᠎ᠠ", "elchi", "bichig", "abchir-a-na"),

            new Phrase("राजा", "नगरं", "रक्षति", "raajaa", "nagaram", "rakshati"),
            new Phrase("व्यापारी", "धान्यं", "वहति", "vyaapaarii", "dhaanyam", "vahati"),
            new Phrase("दूतः", "पत्रम्", "आनयति", "duutah", "patram", "aanayati"),

            new Phrase("ស្តេច", "ការពារ", "ក្រុង", "sdech", "karpear", "krong"),
            new Phrase("ឈ្មួញ", "ដឹក", "ស្រូវ", "chhmuonh", "doek", "srov"),
            new Phrase("ទូត", "នាំមកនូវ", "សំបុត្រ", "tuut", "noam-mok-nov", "sambot")
        };

        static CK3LanguageExamples()
        {
            for (int i = 0; i < Phrases.Length; ++i)
            {
                int style = i / TopicCount;
                string[] meaning = Meanings[i % TopicCount];
                Phrase phrase = Phrases[i];
                phrase.Order = Models[style].Order;
                phrase.Text = string.Join(style == 0 || style == 4 || style == 7 ? "" : " ", phrase.Words);
                phrase.Roman = string.Join(" ", phrase.Readings);
                phrase.Translation = string.Concat(meaning);
                for (int word = 0; word < 3; ++word)
                    phrase.Glosses[word] = meaning["SVO".IndexOf(phrase.Order[word])];
            }
        }

        internal static Grammar Model(int style)
        {
            return Models[style >= 0 && style < StyleCount ? style : 0];
        }

        internal static Phrase Get(int style, int topic)
        {
            if (style < 0 || style >= StyleCount) style = 0;
            if (topic < 0 || topic >= TopicCount) topic = 0;
            return Phrases[style * TopicCount + topic];
        }
    }
}

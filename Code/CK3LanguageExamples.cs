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
            internal string Text, Roman, Translation, Order, Note;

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

        // The three examples show different details of each construction.
        private static readonly string[] Annotations =
        {
            "把“国王”换成“士兵们”，“守护”的形式不变。",
            "“商人”在“运送”前，是做事的人。“谷物”在动词后，是被运送的东西。",
            "“携来”中的“来”表示书信朝说话者所在的方向移动。",

            "urbem 是 urbs 的宾格。谁在守城由主格 Rex 指明。",
            "frumentum 是中性单数，主宾格同形。这里由商人来“运送”。",
            "litteras 是复数宾格，也可合指一封书信。affert 表示“带来”。",

            "gorod 是无生命阳性名词，宾格与主格同形，位置有助于辨认角色。",
            "vezyot 表示用车船等运送，动词的形式指向第三人称单数。",
            "pis'mo 是中性名词。这里用单数宾格作 prinosit 的宾语。",

            "yahmi 起句。al-malik 是守护者，al-madina 是被守护的城市。",
            "at-tajir 中的冠词 al- 遇到 t 会同化，读成 at-。",
            "ar-rasul 带定冠词。risala 不带，表示“一封信”。",

            "“王”后接 ga，“城”后接 o。即使先说 shiro o，城仍是宾语。",
            "kokumotsu o 中写作「を」的助词读 o，标出运送的对象。",
            "tegami 后的 o 指明递送的是信。todokeru 收在句尾。",

            "qota 后的 -yi 标出有定宾语，指守护的那座城。",
            "tariya 泛指谷物，这里没有加前例中的宾格后缀 -yi。",
            "bichig 表示文书，elchi 表示使者。动词在最后一列。",

            "raajaa 作主语，nagaram 作宾语，rakshati 的 -ti 标记第三人称单数。",
            "vyaapaarii 是商人，dhaanyam 是谷物。vahati 的 -ti 与单数主语呼应。",
            "duutah 是主格，patram 是宾格。aanayati 表示“带来”。",

            "karpear 放在守卫者 sdech 与受保护的 krong 之间。",
            "doek 放在 chhmuonh 和 srov 之间，srov 在这里特指稻谷。",
            "noam-mok 表示“带来”，nov 引出后面的宾语 sambot。"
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
                phrase.Note = Annotations[i];
                phrase.Text = string.Join(style == 0 || style == 4 || style == 7 ? "" : " ", phrase.Words);
                phrase.Roman = string.Join(" ", phrase.Readings);
                phrase.Translation = string.Concat(meaning);
                for (int word = 0; word < 3; ++word)
                    phrase.Glosses[word] = meaning["SVO".IndexOf(phrase.Order[word])];
            }
        }

        internal sealed class Question
        {
            internal string Prompt, Explanation;
            internal readonly string[] Choices = new string[3];
            internal int Answer;
        }

        internal static string Role(char role)
        {
            return role == 'S' ? "主语" : role == 'V' ? "动词" : "宾语";
        }

        // Stable for a particular speaker, target and year, including after a
        // save/reload. Cycle through syntax, word order and vocabulary.
        internal static Question Ask(int style, long student, long target, int year)
        {
            int seed = (int)(student % 3 + target % 3);
            int kind = (year % 3 + seed) % 3;
            int topic = (year / 3 + seed) % TopicCount;
            int word = (int)((year / 3 + year / 9 + student % 3) % 3);
            Phrase phrase = Get(style, topic);
            var q = new Question();
            char role = phrase.Order[word];
            q.Explanation = "「" + phrase.Readings[word] + "」是" + Role(role) + "，意为“" + phrase.Glosses[word] + "”。";
            if (kind == 0)
            {
                q.Prompt = phrase.Roman + "   /   「" + phrase.Readings[word] + "」在句中是什么？";
                q.Answer = "SVO".IndexOf(role);
                for (int i = 0; i < 3; ++i) q.Choices[i] = Role("SVO"[i]);
            }
            else if (kind == 1)
            {
                q.Prompt = "依" + Model(style).Model + "范句的语序，怎样排出“" + phrase.Translation + "”？";
                q.Explanation = phrase.Order + "  ·  " + phrase.Roman;
                string[] orders = { "SVO", "SOV", "VSO" };
                for (int i = 0; i < 3; ++i)
                {
                    string order = orders[i];
                    if (order == phrase.Order) q.Answer = i;
                    q.Choices[i] = Meanings[topic]["SVO".IndexOf(order[0])] + " · " +
                        Meanings[topic]["SVO".IndexOf(order[1])] + " · " + Meanings[topic]["SVO".IndexOf(order[2])];
                }
            }
            else
            {
                q.Prompt = "“" + phrase.Translation + "”中，哪个词组表示“" + phrase.Glosses[word] + "”？";
                q.Answer = word;
                for (int i = 0; i < 3; ++i) q.Choices[i] = phrase.Readings[i];
            }
            return q;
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

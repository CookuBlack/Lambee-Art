// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-A71B-4D2C-9F63  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Text;
using SheepComfy.Plugin.Moss.Views;

namespace SheepComfy.Plugin.Moss.Services;

/// <summary>
/// Anima Turbo 提示词离线转换器。
/// Anima 的文本编码器只在英文 Danbooru 标签 / 英文自然语言上训练，直接输入中文会被模型忽略；
/// 这里在提交前把常见中文提示词按最长短语匹配转换成英文标签，保证中文输入也能被模型正确理解。
/// </summary>
public static class AnimaPromptTranslator
{
    private static readonly Dictionary<string, string> PhraseMap = BuildPhraseMap();

    private static readonly Dictionary<char, string> ColorNameMap = new()
    {
        ['白'] = "white", ['黑'] = "black", ['红'] = "red", ['蓝'] = "blue", ['绿'] = "green",
        ['黄'] = "yellow", ['金'] = "blonde", ['银'] = "silver", ['粉'] = "pink", ['紫'] = "purple",
        ['橙'] = "orange", ['棕'] = "brown", ['灰'] = "grey", ['青'] = "teal"
    };

    private static readonly string[] SkipParticles =
    {
        "的", "了", "着", "在", "中", "里", "内", "上", "下", "与", "和", "及", "并", "且", "有", "是",
        "一个", "一位", "一名", "一只", "一条", "一件", "一双", "一朵", "一片", "一种", "一份", "些",
        "很", "非常", "十分", "超级", "特别", "最", "更", "又", "还", "也", "都", "就", "而", "地", "得",
        "吧", "呢", "啊", "呀", "哦", "嘛", "把", "被", "给", "为", "从", "向", "往", "到", "对", "跟"
    };

    private static readonly string[] FeminineCues =
    {
        "少女", "女孩", "女生", "女性", "她", "裙子", "连衣裙", "双马尾", "长发", "猫娘", "萝莉", "公主",
        "女仆", "花艺师", "女王", "巫女", "少女感", "妈妈", "姐姐", "妹妹", "少女风", "礼服", "婚纱", "旗袍"
    };

    public static bool ContainsChinese(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (var c in text)
        {
            if ((c >= 0x4E00 && c <= 0x9FFF) || (c >= 0x3400 && c <= 0x4DBF)) return true;
        }
        return false;
    }

    /// <summary>
    /// 将中文提示词转换为英文标签；纯英文输入原样返回。
    /// translated 表示是否发生了转换，untranslated 返回未能识别的中文片段。
    /// </summary>
    public static string Translate(string? input, out bool translated, out string untranslated)
    {
        translated = false;
        untranslated = string.Empty;
        if (string.IsNullOrWhiteSpace(input) || !ContainsChinese(input)) return input ?? string.Empty;

        translated = true;
        var segments = SplitSegments(input);
        var results = new List<string>();
        var unknown = new List<string>();

        foreach (var raw in segments)
        {
            var segment = raw.Trim();
            if (segment.Length == 0) continue;

            if (!ContainsChinese(segment))
            {
                AddTag(results, segment);
                continue;
            }

            TranslateChineseSegment(segment, results, unknown);
        }

        // “单人”类提示词补充 1girl，避免只写 solo 时人物性别漂移
        var soloIndex = results.FindIndex(t => string.Equals(t, "solo", StringComparison.OrdinalIgnoreCase));
        if (soloIndex >= 0 &&
            !results.Any(t => t.Equals("1girl", StringComparison.OrdinalIgnoreCase) ||
                              t.Equals("1boy", StringComparison.OrdinalIgnoreCase)) &&
            FeminineCues.Any(c => input.Contains(c, StringComparison.Ordinal)))
        {
            results.Insert(soloIndex, "1girl");
        }

        untranslated = string.Join(" ", unknown.Distinct(StringComparer.Ordinal));
        return string.Join(", ", results);
    }

    private static List<string> SplitSegments(string input)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        foreach (var c in input)
        {
            if (c is ',' or '，' or '、' or '。' or ';' or '；' or '\n' or '\r' or '|')
            {
                if (sb.Length > 0) { list.Add(sb.ToString()); sb.Clear(); }
            }
            else sb.Append(c);
        }
        if (sb.Length > 0) list.Add(sb.ToString());
        return list;
    }

    private static void TranslateChineseSegment(string segment, List<string> results, List<string> unknown)
    {
        var clean = segment.Replace(" ", string.Empty).Trim();
        if (clean.Length == 0) return;

        if (PhraseMap.TryGetValue(clean, out var exact))
        {
            AddTagsFromMapped(results, exact);
            return;
        }

        // 去掉开头的连接词 / 数量词再试一次整句匹配
        var stripped = clean.TrimStart('，', ',', '、', ' ');
        foreach (var prefix in new[] { "穿着", "戴着", "拿着", "提着", "抱着", "可爱的", "一个", "一位", "一名", "一只" })
        {
            if (stripped.StartsWith(prefix, StringComparison.Ordinal) && stripped.Length > prefix.Length)
            {
                if (PhraseMap.TryGetValue(stripped[prefix.Length..], out var inner))
                {
                    AddTag(results, PhraseMap.TryGetValue(prefix, out var p) ? p : string.Empty);
                    AddTagsFromMapped(results, inner);
                    return;
                }
            }
        }

        var i = 0;
        while (i < clean.Length)
        {
            if (clean[i] < 0x3400)
            {
                if (clean[i] == ' ' || clean[i] == ',') { i++; continue; }
                // 保留片段中已有的英文/数字内容
                var start = i;
                while (i < clean.Length && clean[i] < 0x3400 && clean[i] != ',') i++;
                var ascii = clean[start..i].Trim();
                if (ascii.Length > 0) AddTag(results, ascii);
                continue;
            }

            var matched = false;
            for (var len = Math.Min(12, clean.Length - i); len >= 1; len--)
            {
                var key = clean.Substring(i, len);
                if (!PhraseMap.TryGetValue(key, out var mapped)) continue;
                AddTagsFromMapped(results, mapped);
                i += len;
                matched = true;
                break;
            }
            if (matched) continue;

            if (TryTranslateColorPhrase(clean, ref i, results))
            {
                continue;
            }

            var skipped = false;
            foreach (var particle in SkipParticles)
            {
                if (i + particle.Length <= clean.Length &&
                    string.CompareOrdinal(clean, i, particle, 0, particle.Length) == 0)
                {
                    i += particle.Length;
                    skipped = true;
                    break;
                }
            }
            if (skipped) continue;

            unknown.Add(clean[i].ToString());
            i++;
        }
    }

    private static bool TryTranslateColorPhrase(string text, ref int index, List<string> results)
    {
        // 支持「白色长发」「浅绿色连衣裙」「绿色眼睛」「金色双马尾」等常见组合
        var start = index;
        string? color = null;
        var colorLength = 0;
        if (text[start] == '浅' || text[start] == '深' || text[start] == '淡')
        {
            if (start + 1 < text.Length && ColorNameMap.TryGetValue(text[start + 1], out var baseColor))
            {
                color = (text[start] == '浅' ? "light " : text[start] == '深' ? "dark " : "pale ") + baseColor;
                colorLength = 2;
            }
        }
        if (color is null && ColorNameMap.TryGetValue(text[start], out var c))
        {
            color = c;
            colorLength = 1;
        }
        if (color is null) return false;

        // 可选「色」字
        var nounStart = start + colorLength;
        if (nounStart < text.Length && text[nounStart] == '色') nounStart++;

        var rest = text[nounStart..];
        if (text[start] == '金' && (rest.StartsWith("眼睛", StringComparison.Ordinal) || rest.StartsWith("瞳", StringComparison.Ordinal)))
            color = "golden";
        else if (text[start] == '银' && (rest.StartsWith("眼睛", StringComparison.Ordinal) || rest.StartsWith("瞳", StringComparison.Ordinal)))
            color = "silver";
        (string Prefix, string Suffix, string Format)[] patterns =
        {
            ("长发", "", "long {0} hair"),
            ("短发", "", "short {0} hair"),
            ("中长发", "", "medium {0} hair"),
            ("双马尾", "", "{0} twintails"),
            ("马尾", "", "{0} ponytail"),
            ("头发", "", "{0} hair"),
            ("发", "", "{0} hair"),
            ("眼睛", "", "{0} eyes"),
            ("瞳", "", "{0} eyes"),
            ("连衣裙", "", "{0} dress"),
            ("裙子", "", "{0} skirt"),
            ("衬衫", "", "{0} shirt"),
            ("外套", "", "{0} coat"),
            ("卫衣", "", "{0} hoodie"),
            ("毛衣", "", "{0} sweater"),
            ("帽子", "", "{0} hat"),
            ("披肩", "", "{0} shawl"),
            ("礼服", "", "{0} dress"),
            ("和服", "", "{0} kimono"),
            ("校服", "", "{0} school uniform"),
            ("翅膀", "", "{0} wings"),
            ("尾巴", "", "{0} tail")
        };
        foreach (var (prefix, suffix, format) in patterns)
        {
            if (!rest.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var value = string.Format(format, color);
            if (suffix.Length > 0) value += " " + suffix;
            AddTag(results, value);
            index = nounStart + prefix.Length;
            return true;
        }
        return false;
    }

    private static void AddTagsFromMapped(List<string> results, string mapped)
    {
        if (string.IsNullOrWhiteSpace(mapped)) return;
        foreach (var part in mapped.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            AddTag(results, part);
    }

    private static void AddTag(List<string> results, string tag)
    {
        tag = string.Join(' ', tag.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim().TrimEnd(',');
        if (tag.Length == 0) return;
        // 角色标签已自带作品名（如 nahida (genshin impact)）时，省略重复的单独作品标签
        if (!tag.Contains('(') && results.Any(t => t.Contains($"({tag})", StringComparison.OrdinalIgnoreCase))) return;
        if (results.Any(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase))) return;
        results.Add(tag);
    }

    private static Dictionary<string, string> BuildPhraseMap()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        // 复用标签库的「中文 → 英文」映射
        foreach (var cat in PromptTagLibrary.GetCategories(false).Concat(PromptTagLibrary.GetCategories(true)))
        {
            foreach (var tag in cat.Tags)
            {
                if (!string.IsNullOrWhiteSpace(tag.Chinese) && !map.ContainsKey(tag.Chinese))
                    map[tag.Chinese] = tag.English;
            }
        }

        // 高频口语 / 复合短语补充（按最长匹配优先）
        (string Zh, string En)[] extra =
        {
            ("单人", "solo"), ("一个人", "solo"), ("单人立绘", "solo, standing"), ("立绘", "standing"),
            ("半身像", "upper body"), ("全身立绘", "full body"), ("角色设计", "character design"),
            ("纳西妲", "nahida (genshin impact)"), ("原神", "genshin impact"),
            ("甘雨", "ganyu (genshin impact)"), ("胡桃", "hu tao (genshin impact)"),
            ("雷电将军", "raiden shogun (genshin impact)"), ("八重神子", "yae miko (genshin impact)"),
            ("神里绫华", "kamisato ayaka (genshin impact)"), ("芙宁娜", "furina (genshin impact)"),
            ("荧", "lumine (genshin impact)"), ("派蒙", "paimon (genshin impact)"),
            ("初音未来", "hatsune miku"), ("初音", "hatsune miku"),
            ("雷姆", "rem (re:zero)"), ("爱蜜莉雅", "emilia (re:zero)"),
            ("亚丝娜", "asuna (sword art online)"), ("阿尔托莉雅", "saber (fate)"),
            ("远坂凛", "tohsaka rin"), ("樱岛麻衣", "sakurajima mai"),
            ("时崎狂三", "tokisaki kurumi"), ("御坂美琴", "misaka mikoto"),
            ("绫波丽", "ayanami rei"), ("明日香", "souryuu asuka langley"),
            ("星野爱", "hoshino ai"), ("阿尼亚", "anya (spy x family)"),
            ("约尔", "yor briar"), ("祢豆子", "kamado nezuko"),
            ("蝴蝶忍", "kochou shinobu"), ("甘露寺蜜璃", "kanroji mitsuri"),
            ("五条悟", "gojou satoru"), ("虎杖悠仁", "itadori yuuji"),
            ("伏黑惠", "fushiguro megumi"), ("钉崎野蔷薇", "kugisaki nobara"),
            ("七海建人", "nanami kento"), ("火影忍者", "naruto"),
            ("漩涡鸣人", "uzumaki naruto"), ("宇智波佐助", "uchiha sasuke"),
            ("宇智波鼬", "uchiha itachi"), ("春野樱", "haruno sakura"),
            ("日向雏田", "hyuuga hinata"), ("旗木卡卡西", "hatake kakashi"),
            ("海贼王", "one piece"), ("路飞", "monkey d. luffy"),
            ("索隆", "roronoa zoro"), ("娜美", "nami (one piece)"),
            ("罗宾", "nico robin"), ("黑崎一护", "kurosaki ichigo"),
            ("朽木露琪亚", "kuchiki rukia"), ("鬼灭之刃", "kimetsu no yaiba"),
            ("灶门炭治郎", "kamado tanjirou"), ("进击的巨人", "shingeki no kyojin"),
            ("三笠", "mikasa ackerman"), ("艾伦", "eren yeager"), ("利威尔", "levi"),
            ("咒术回战", "jujutsu kaisen"), ("间谍过家家", "spy x family"),
            ("孤独摇滚", "bocchi the rock"), ("葬送的芙莉莲", "sousou no frieren"),
            ("芙莉莲", "frieren"), ("菲伦", "fern (sousou no frieren)"),
            ("猫耳", "cat ears"), ("猫尾", "cat tail"), ("狐耳", "fox ears"), ("狐尾", "fox tail"),
            ("兔耳", "rabbit ears"), ("兔女郎", "bunny girl"), ("龙角", "dragon horns"),
            ("精灵耳", "pointed ears"), ("尖耳", "pointed ears"), ("精灵少女", "elf girl"),
            ("白色长发", "long white hair"), ("白发", "white hair"), ("白色头发", "white hair"),
            ("银色长发", "long silver hair"), ("银发", "silver hair"), ("金色长发", "long blonde hair"),
            ("金发", "blonde hair"), ("黑色长发", "long black hair"), ("黑发", "black hair"),
            ("粉色长发", "long pink hair"), ("粉色双马尾", "pink twintails"),
            ("蓝色双马尾", "blue twintails"), ("金色双马尾", "blonde twintails"),
            ("白色双马尾", "white twintails"), ("深色长发", "long dark hair"),
            ("发梢浅绿", "light green hair tips"), ("浅绿发梢", "light green hair tips"),
            ("发梢渐变", "gradient hair tips"), ("渐变发梢", "gradient hair tips"),
            ("渐变发色", "gradient hair"), ("挑染", "streaked hair"),
            ("卷发", "curly hair"), ("直发", "straight hair"), ("波浪长发", "wavy long hair"),
            ("丸子头", "hair bun"), ("单马尾", "ponytail"), ("双马尾", "twintails"),
            ("白色眼睛", "white eyes"), ("碧绿眼睛", "emerald eyes"), ("粉眼睛", "pink eyes"),
            ("大眼睛", "large eyes"), ("眼罩", "eyepatch"), ("泪痣", "mole under eye"),
            ("腮红", "blush"), ("柔和腮红", "soft blush"), ("脸颊微红", "soft blush"),
            ("白皙皮肤", "pale skin"), ("白色皮肤", "pale skin"), ("小麦色皮肤", "tan skin"),
            ("可爱花艺师服装", "cute florist outfit"), ("花艺师服装", "florist outfit"),
            ("花艺师", "florist"),
            ("白色与浅绿色花瓣纹连衣裙", "white and light green floral dress"),
            ("白色与浅绿色连衣裙", "white and light green dress"),
            ("白色连衣裙", "white dress"), ("黑色连衣裙", "black dress"),
            ("红色连衣裙", "red dress"), ("蓝色连衣裙", "blue dress"),
            ("粉色连衣裙", "pink dress"), ("紫色连衣裙", "purple dress"),
            ("绿色连衣裙", "green dress"), ("浅绿色连衣裙", "light green dress"),
            ("花瓣纹连衣裙", "floral dress"), ("碎花连衣裙", "floral print dress"),
            ("花朵纹样", "floral pattern"), ("白色与浅绿色", "white and light green"),
            ("叶片形披肩", "leaf-shaped shawl"), ("叶片披肩", "leaf shawl"),
            ("草帽", "straw hat"), ("宽檐草帽", "wide-brimmed straw hat"),
            ("小花发饰", "small flower hair ornament"), ("花朵发饰", "flower hair ornament"),
            ("花环", "flower wreath"), ("发卡", "hairclip"),
            ("手提花篮", "holding flower basket"), ("提着花篮", "holding flower basket"),
            ("拿着花篮", "holding flower basket"), ("手捧花束", "holding bouquet"),
            ("花篮", "flower basket"), ("花束", "bouquet"),
            ("站在阳光植物园中", "standing in a sunlit botanical garden"),
            ("阳光植物园", "sunlit botanical garden"), ("植物园", "botanical garden"),
            ("温室", "greenhouse"), ("周围有鲜花和绿植", "surrounded by flowers and green plants"),
            ("周围有花", "surrounded by flowers"), ("鲜花和绿植", "flowers and green plants"),
            ("鲜花", "flowers"), ("绿植", "green plants"), ("植物", "plants"),
            ("温柔微笑", "gentle smile"), ("俏皮站姿", "playful pose"),
            ("站姿", "standing pose"), ("俏皮", "playful"), ("动态姿势", "dynamic pose"),
            ("动漫插画", "anime illustration"), ("动漫风格", "anime style"),
            ("官方画风", "official art style"), ("官方画风", "official art"),
            ("杰作", "masterpiece"), ("最佳质量", "best quality"), ("最佳画质", "best quality"),
            ("超高细节", "ultra-detailed"), ("高分辨率", "high resolution"),
            ("超高分辨率", "absurdres"), ("高画质", "high quality"), ("高质量", "high quality"),
            ("电影感灯光", "cinematic lighting"), ("电影感光影", "cinematic lighting"),
            ("电影感", "cinematic"), ("详细背景", "detailed background"),
            ("精细背景", "detailed background"), ("复杂背景", "complex background"),
            ("简单背景", "simple background"), ("纯白背景", "white background"),
            ("白色背景", "white background"), ("黑色背景", "black background"),
            ("夜晚背景", "night background"), ("樱花背景", "cherry blossom background"),
            ("风景", "scenery"), ("风景画", "landscape"), ("原画", "official art"),
            ("概念艺术", "concept art"), ("插画", "illustration"), ("动漫", "anime"),
            ("二次元", "anime"), ("可爱", "cute"), ("美丽", "beautiful"), ("唯美", "aesthetic"),
            ("优雅", "elegant"), ("帅气", "handsome"), ("酷", "cool"),
            ("丰富细节", "detailed"), ("细节丰富", "detailed"), ("精致细节", "intricate details"),
            ("精细", "detailed"), ("精致", "delicate"), ("真实感", "realistic"),
            ("柔和色彩", "soft colors"), ("暖色调", "warm colors"), ("冷色调", "cool colors"),
            ("高对比度", "high contrast"), ("电影感构图", "cinematic composition"),
            ("构图", "composition"), ("景深", "depth of field"), ("背景虚化", "blurry background"),
            ("镜头光晕", "lens flare"), ("光斑", "bokeh"), ("柔光", "soft light"),
            ("光影", "lighting"), ("阴影", "shadows"),
            ("柔和光线", "soft lighting"), ("柔和光", "soft lighting"),
            ("动漫少女", "anime girl"), ("少女", "girl"), ("女孩", "girl"), ("女生", "girl"),
            ("男孩", "boy"), ("少年", "boy"), ("女性", "female"), ("男性", "male"),
            ("女仆装", "maid outfit"), ("女仆", "maid"), ("公主裙", "princess dress"),
            ("连衣裙", "dress"), ("裙子", "skirt"), ("百褶裙", "pleated skirt"),
            ("短裙", "miniskirt"), ("长裙", "long skirt"), ("短裤", "shorts"),
            ("长裤", "pants"), ("牛仔裤", "jeans"), ("T恤", "t-shirt"), ("t恤", "t-shirt"),
            ("连帽衫", "hoodie"), ("卫衣", "hoodie"), ("毛衣", "sweater"), ("夹克", "jacket"),
            ("外套", "coat"), ("衬衫", "blouse"), ("校服", "school uniform"),
            ("水手服", "serafuku"), ("和服", "kimono"), ("浴衣", "yukata"), ("汉服", "hanfu"),
            ("旗袍", "qipao"), ("制服", "uniform"), ("洛丽塔", "lolita fashion"),
            ("婚纱", "wedding dress"), ("礼服", "formal dress"), ("运动服", "sportswear"),
            ("泳装", "swimsuit"), ("比基尼", "bikini"), ("睡衣", "pajamas"),
            ("披风", "cape"), ("斗篷", "cloak"), ("披肩", "shawl"), ("帽子", "hat"),
            ("贝雷帽", "beret"), ("巫师帽", "witch hat"), ("王冠", "crown"),
            ("蝴蝶结", "ribbon"), ("领结", "bow"), ("领带", "necktie"), ("围巾", "scarf"),
            ("手套", "gloves"), ("过膝袜", "thighhighs"), ("长筒袜", "thighhighs"),
            ("短袜", "socks"), ("靴子", "boots"), ("高跟鞋", "high heels"),
            ("运动鞋", "sneakers"), ("项链", "necklace"), ("耳环", "earrings"),
            ("戒指", "ring"), ("眼镜", "glasses"), ("墨镜", "sunglasses"),
            ("耳机", "headphones"), ("发带", "hair ribbon"), ("头饰", "headwear"),
            ("翅膀", "wings"), ("天使翅膀", "angel wings"), ("恶魔翅膀", "demon wings"),
            ("尾巴", "tail"), ("光环", "halo"), ("尾巴", "tail"),
            ("剑", "sword"), ("武器", "weapon"), ("法杖", "staff"), ("书本", "book"),
            ("魔法", "magic"), ("魔法少女", "magical girl"), ("奇幻", "fantasy"),
            ("赛博朋克", "cyberpunk"), ("未来感", "futuristic"), ("科幻", "science fiction"),
            ("看向镜头", "looking at viewer"), ("看着镜头", "looking at viewer"),
            ("看向观众", "looking at viewer"), ("眼神看向镜头", "looking at viewer"),
            ("看向别处", "looking away"), ("回头看", "looking back"), ("向上看", "looking up"),
            ("向下看", "looking down"), ("闭眼", "closed eyes"), ("闭着眼睛", "closed eyes"),
            ("眨眼", "wink"), ("俏皮眨眼", "playful wink"), ("张嘴", "open mouth"),
            ("微笑", "smile"), ("开心", "happy"), ("大笑", "laughing"), ("腼腆", "shy"),
            ("害羞", "shy"), ("脸红", "blush"), ("生气", "angry"), ("难过", "sad"),
            ("悲伤", "sad"), ("哭泣", "crying"), ("惊讶", "surprised"),
            ("面无表情", "expressionless"), ("认真", "serious"), ("得意", "smug"),
            ("梦幻神情", "dreamy"), ("小虎牙", "fang"),
            ("站着", "standing"), ("站立", "standing"), ("坐着", "sitting"),
            ("坐在", "sitting on"), ("站着", "standing"), ("走路", "walking"),
            ("行走", "walking"), ("奔跑", "running"), ("跑步", "running"),
            ("跳跃", "jumping"), ("跳起", "jumping"), ("躺着", "lying"), ("躺卧", "lying"),
            ("睡觉", "sleeping"), ("跪坐", "kneeling"), ("蹲下", "crouching"),
            ("身体前倾", "leaning forward"), ("挥手", "waving"), ("伸手", "reaching out"),
            ("伸手向前", "hand extended"), ("举起手", "arm up"), ("举手", "arms up"),
            ("叉腰", "hand on hip"), ("抱臂", "arms crossed"), ("托腮", "hand on own cheek"),
            ("比耶", "peace sign"), ("拿着书", "holding book"), ("看书", "reading"),
            ("看书", "reading book"), ("拿花", "holding flower"), ("拿伞", "holding umbrella"),
            ("撑伞", "holding umbrella"), ("拿着", "holding"), ("提着", "holding"),
            ("抱着", "holding"), ("穿着", "wearing"), ("戴着", "wearing"),
            ("站在", "standing"), ("位于", "in"), ("柔和的阳光", "soft sunlight"), ("柔和", "soft"),
            ("樱花树下", "under cherry blossom tree"), ("树下", "under tree"),
            ("在阳光下", "in sunlight"), ("阳光下", "sunlight"), ("阳光明媚", "bright sunlight"),
            ("坐在窗边", "sitting by window"), ("窗边", "window"), ("窗台", "windowsill"),
            ("黄昏", "dusk"), ("日落", "sunset"), ("傍晚", "evening"),
            ("清晨", "early morning"), ("早晨", "morning"), ("白天", "day"),
            ("夜晚", "night"), ("夜景", "night view"), ("夜晚的天空", "night sky"),
            ("星空下", "under starry sky"), ("星空", "starry sky"), ("月亮", "moon"),
            ("满月", "full moon"), ("烟花", "fireworks"), ("樱花树", "cherry blossom tree"),
            ("樱花飘落", "falling cherry blossoms"), ("樱花", "cherry blossoms"),
            ("花瓣", "petals"), ("树叶", "leaves"), ("森林", "forest"), ("草地", "grass"),
            ("花田", "flower field"), ("花海", "sea of flowers"), ("麦田", "wheat field"),
            ("海边", "beach"), ("海洋", "ocean"), ("海滩", "beach"), ("沙滩", "beach"),
            ("雪山", "snowy mountain"), ("山脉", "mountains"), ("小镇", "small town"),
            ("街道", "street"), ("城市", "city"), ("校园", "school"),
            ("教室", "classroom"), ("图书馆", "library"), ("咖啡店", "cafe"),
            ("咖啡馆", "cafe"), ("房间", "room"), ("卧室", "bedroom"),
            ("客厅", "living room"), ("厨房", "kitchen"), ("浴室", "bathroom"),
            ("神社", "shrine"), ("教堂", "church"), ("城堡", "castle"),
            ("宫殿", "palace"), ("废墟", "ruins"), ("花园", "garden"),
            ("湖边", "lakeside"), ("湖边小径", "lakeside path"), ("泉水", "spring"),
            ("花丛中", "among flowers"), ("在花海中", "in a sea of flowers"),
            ("光线追踪", "ray tracing"), ("高清", "high definition"),
            ("水彩", "watercolor"), ("油画", "oil painting"), ("素描", "sketch"),
            ("线稿", "lineart"), ("厚涂", "impasto"), ("赛璐璐", "cel shading"),
            ("笔触", "brush strokes"), ("细腻笔触", "delicate brushstrokes")
        };
        foreach (var (zh, en) in extra) map[zh] = en;
        return map;
    }
}
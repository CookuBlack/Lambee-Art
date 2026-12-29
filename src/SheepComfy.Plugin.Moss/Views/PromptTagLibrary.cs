// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-E75B-F2C2-9E7E  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Globalization;
using System.Text;

namespace SheepComfy.Plugin.Moss.Views;

/// <summary>提示词标签：中文名用于展示，英文原名按 Anima / Danbooru 规范写入提示词。</summary>
public sealed class PromptTag
{
    public string English { get; }
    public string Chinese { get; }
    public string SearchKey { get; }
    /// <summary>用于与提示词文本匹配的规范化写法（忽略大小写、下划线 / 空格差异与括号权重）。</summary>
    public string Normalized { get; }

    public PromptTag(string english, string chinese)
    {
        English = english;
        Chinese = chinese;
        SearchKey = $"{english} {chinese}".ToLowerInvariant();
        Normalized = Normalize(english);
    }

    /// <summary>把提示词片段规范化为可比较的标签名：去掉外括号权重、下划线转空格、压缩空白并小写。</summary>
    public static string Normalize(string raw)
    {
        var s = (raw ?? string.Empty).Trim();
        if (s.Length > 2 && s[0] == '(' && s[^1] == ')')
        {
            var inner = s[1..^1].Trim();
            var colon = inner.LastIndexOf(':');
            if (colon > 0 && double.TryParse(inner[(colon + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                inner = inner[..colon].Trim();
            s = inner;
        }

        var sb = new StringBuilder(s.Length);
        var pendingSpace = false;
        foreach (var c in s)
        {
            if (c == '_' || char.IsWhiteSpace(c))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }
            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}

/// <summary>提示词标签分类。</summary>
public sealed class PromptTagCategory
{
    public string Key { get; }
    public string Title { get; }
    public IReadOnlyList<PromptTag> Tags { get; }

    public PromptTagCategory(string key, string title, IReadOnlyList<PromptTag> tags)
    {
        Key = key;
        Title = title;
        Tags = tags;
    }
}

/// <summary>
/// Anima Turbo 提示词标签库：参考 Easy Prompt Selector 的「分类 → 点击添加」与
/// Danbooru 标签组装器的「再点一次移除」交互；英文统一小写、空格替代下划线，
/// 仅 score_ 系列保留下划线，符合 Anima 官方推荐写法。
/// </summary>
public static class PromptTagLibrary
{
    public const string DefaultCategoryKey = "recommended";

    private static readonly PromptTagCategory[] Positive =
    {
        Category("recommended", "推荐",
            ("masterpiece", "杰作"),
            ("best quality", "最佳画质"),
            ("score_7", "评分 7"),
            ("safe", "安全向"),
            ("1girl", "一位少女"),
            ("solo", "单人"),
            ("looking at viewer", "看向镜头"),
            ("upper body", "上半身"),
            ("full body", "全身"),
            ("standing", "站立"),
            ("gentle smile", "温柔微笑"),
            ("long hair", "长发"),
            ("blonde hair", "金发"),
            ("blue eyes", "蓝眼睛"),
            ("school uniform", "校服"),
            ("outdoors", "户外"),
            ("soft lighting", "柔和光线"),
            ("detailed background", "精细背景")),
        Category("quality", "画质",
            ("masterpiece", "杰作"),
            ("best quality", "最佳画质"),
            ("good quality", "优秀画质"),
            ("score_9", "评分 9"),
            ("score_8", "评分 8"),
            ("score_7", "评分 7"),
            ("highres", "高分辨率"),
            ("absurdres", "超高分辨率"),
            ("newest", "最新画风"),
            ("recent", "近期画风"),
            ("safe", "安全向"),
            ("sharp focus", "锐利对焦"),
            ("detailed", "细节丰富"),
            ("highly detailed", "高度细节"),
            ("intricate details", "精致细节")),
        Category("character", "人物",
            ("1girl", "一位少女"),
            ("1boy", "一位少年"),
            ("2girls", "两位少女"),
            ("2boys", "两位少年"),
            ("multiple girls", "多位少女"),
            ("multiple boys", "多位少年"),
            ("solo", "单人"),
            ("child", "孩童"),
            ("mature female", "成熟女性"),
            ("petite", "娇小体型"),
            ("tall female", "高挑女性"),
            ("muscular", "肌肉感"),
            ("animal ears", "兽耳"),
            ("cat girl", "猫娘"),
            ("fox girl", "狐娘"),
            ("wolf girl", "狼娘"),
            ("elf", "精灵"),
            ("demon girl", "恶魔少女"),
            ("angel", "天使"),
            ("monster girl", "魔物娘")),
        Category("appearance", "发型·眼睛",
            ("long hair", "长发"),
            ("medium hair", "中长发"),
            ("short hair", "短发"),
            ("very long hair", "超长发"),
            ("twintails", "双马尾"),
            ("ponytail", "马尾"),
            ("side ponytail", "侧马尾"),
            ("braid", "麻花辫"),
            ("twin braids", "双麻花辫"),
            ("bangs", "刘海"),
            ("blunt bangs", "齐刘海"),
            ("ahoge", "呆毛"),
            ("hair ornament", "发饰"),
            ("hair ribbon", "发带"),
            ("black hair", "黑发"),
            ("blonde hair", "金发"),
            ("silver hair", "银发"),
            ("white hair", "白发"),
            ("brown hair", "棕发"),
            ("red hair", "红发"),
            ("blue hair", "蓝发"),
            ("pink hair", "粉发"),
            ("purple hair", "紫发"),
            ("green hair", "绿发"),
            ("gradient hair", "渐变发色"),
            ("blue eyes", "蓝眼睛"),
            ("red eyes", "红眼睛"),
            ("green eyes", "绿眼睛"),
            ("golden eyes", "金瞳"),
            ("purple eyes", "紫眼睛"),
            ("heterochromia", "异色瞳"),
            ("closed eyes", "闭眼"),
            ("half-closed eyes", "半睁眼"),
            ("pale skin", "白皙皮肤"),
            ("tan", "小麦肤色"),
            ("dark skin", "深色皮肤"),
            ("freckles", "雀斑"),
            ("mole under eye", "泪痣")),
        Category("expression", "表情",
            ("smile", "微笑"),
            ("gentle smile", "温柔微笑"),
            ("grin", "咧嘴笑"),
            ("open mouth", "张嘴"),
            ("closed mouth", "闭嘴"),
            ("blush", "脸红"),
            ("embarrassed", "害羞"),
            ("shy", "腼腆"),
            ("pout", "鼓起脸颊"),
            ("angry", "生气"),
            ("sad", "难过"),
            ("crying", "哭泣"),
            ("tears", "眼泪"),
            ("surprised", "惊讶"),
            ("expressionless", "面无表情"),
            ("serious", "认真"),
            ("sleepy", "困倦"),
            ("wink", "眨眼"),
            ("one eye closed", "单眼闭起"),
            ("fang", "小虎牙"),
            ("smug", "得意"),
            ("dreamy", "梦幻神情")),
        Category("outfit", "服装",
            ("dress", "连衣裙"),
            ("school uniform", "校服"),
            ("serafuku", "水手服"),
            ("blouse", "衬衫"),
            ("shirt", "上衣"),
            ("t-shirt", "T 恤"),
            ("hoodie", "连帽衫"),
            ("sweater", "毛衣"),
            ("jacket", "夹克"),
            ("coat", "大衣"),
            ("skirt", "裙子"),
            ("pleated skirt", "百褶裙"),
            ("miniskirt", "短裙"),
            ("long skirt", "长裙"),
            ("shorts", "短裤"),
            ("pants", "长裤"),
            ("kimono", "和服"),
            ("yukata", "浴衣"),
            ("maid", "女仆装"),
            ("nurse", "护士服"),
            ("armor", "盔甲"),
            ("cape", "披风"),
            ("cloak", "斗篷"),
            ("hat", "帽子"),
            ("beret", "贝雷帽"),
            ("ribbon", "蝴蝶结"),
            ("bow", "领结"),
            ("necktie", "领带"),
            ("scarf", "围巾"),
            ("gloves", "手套"),
            ("thighhighs", "过膝袜"),
            ("boots", "靴子"),
            ("sneakers", "运动鞋"),
            ("jewelry", "珠宝"),
            ("earrings", "耳环"),
            ("necklace", "项链")),
        Category("pose", "姿态·动作",
            ("standing", "站立"),
            ("sitting", "坐姿"),
            ("walking", "行走"),
            ("running", "奔跑"),
            ("jumping", "跳跃"),
            ("lying", "躺卧"),
            ("sleeping", "睡觉"),
            ("kneeling", "跪坐"),
            ("crouching", "蹲下"),
            ("leaning forward", "身体前倾"),
            ("looking at viewer", "看向镜头"),
            ("looking away", "看向别处"),
            ("looking back", "回头看"),
            ("looking up", "向上看"),
            ("looking down", "向下看"),
            ("arms up", "举手"),
            ("arm up", "单手举起"),
            ("hand on hip", "叉腰"),
            ("arms crossed", "抱臂"),
            ("hand on own cheek", "托腮"),
            ("holding", "拿着物品"),
            ("holding book", "拿着书"),
            ("holding umbrella", "撑伞"),
            ("peace sign", "比耶"),
            ("outstretched arm", "伸出手臂"),
            ("reaching out", "伸手"),
            ("hand extended", "伸手向前")),
        Category("camera", "镜头·构图",
            ("upper body", "上半身"),
            ("full body", "全身"),
            ("cowboy shot", "七分身"),
            ("portrait", "肖像"),
            ("close-up", "特写"),
            ("from above", "俯视"),
            ("from below", "仰视"),
            ("from side", "侧面视角"),
            ("from behind", "背面视角"),
            ("dutch angle", "倾斜构图"),
            ("wide shot", "远景"),
            ("depth of field", "景深虚化"),
            ("blurry background", "背景虚化"),
            ("centered", "居中构图"),
            ("rule of thirds", "三分法构图"),
            ("dynamic angle", "动态视角"),
            ("fisheye", "鱼眼镜头")),
        Category("scene", "场景",
            ("outdoors", "户外"),
            ("indoors", "室内"),
            ("bedroom", "卧室"),
            ("classroom", "教室"),
            ("city", "城市"),
            ("street", "街道"),
            ("night", "夜晚"),
            ("day", "白天"),
            ("evening", "傍晚"),
            ("sunset", "日落"),
            ("sunrise", "日出"),
            ("night sky", "夜空"),
            ("starry sky", "星空"),
            ("rain", "雨天"),
            ("snow", "雪景"),
            ("cherry blossoms", "樱花"),
            ("forest", "森林"),
            ("mountain", "山景"),
            ("ocean", "海洋"),
            ("beach", "海滩"),
            ("garden", "花园"),
            ("library", "图书馆"),
            ("cafe", "咖啡馆"),
            ("ruins", "遗迹"),
            ("fantasy", "奇幻世界"),
            ("detailed background", "精细背景")),
        Category("lighting", "光影·氛围",
            ("soft lighting", "柔和光线"),
            ("dramatic lighting", "戏剧性光影"),
            ("cinematic lighting", "电影感光影"),
            ("rim light", "轮廓光"),
            ("backlighting", "逆光"),
            ("volumetric lighting", "体积光"),
            ("god rays", "丁达尔光"),
            ("sunlight", "阳光"),
            ("moonlight", "月光"),
            ("neon lights", "霓虹灯"),
            ("lens flare", "镜头光晕"),
            ("bokeh", "光斑虚化"),
            ("glowing", "发光效果"),
            ("warm lighting", "暖色光"),
            ("cool lighting", "冷色光"),
            ("golden hour", "黄金时刻"),
            ("dreamy", "梦幻氛围"),
            ("mist", "薄雾"),
            ("fog", "雾气")),
        Category("style", "风格·质感",
            ("anime style", "动漫风格"),
            ("anime coloring", "动漫上色"),
            ("cel shading", "赛璐璐阴影"),
            ("watercolor", "水彩"),
            ("oil painting", "油画"),
            ("impasto", "厚涂"),
            ("sketch", "素描"),
            ("lineart", "线稿"),
            ("monochrome", "单色"),
            ("vibrant colors", "鲜艳色彩"),
            ("pastel colors", "粉彩色调"),
            ("pastel palette", "柔和配色"),
            ("painterly", "绘画质感"),
            ("film grain", "胶片颗粒"),
            ("retro style", "复古风格"),
            ("pixel art", "像素风格"),
            ("chibi", "Q 版"),
            ("cinematic", "电影感"))
    };

    private static readonly PromptTagCategory[] Negative =
    {
        Category("recommended", "推荐",
            ("worst quality", "最差画质"),
            ("low quality", "低画质"),
            ("score_1", "评分 1"),
            ("score_2", "评分 2"),
            ("score_3", "评分 3"),
            ("artist name", "画师署名"),
            ("blurry", "模糊"),
            ("jpeg artifacts", "压缩噪点"),
            ("chromatic aberration", "色差"),
            ("watermark", "水印")),
        Category("quality", "画质",
            ("worst quality", "最差画质"),
            ("low quality", "低画质"),
            ("normal quality", "普通画质"),
            ("lowres", "低分辨率"),
            ("score_1", "评分 1"),
            ("score_2", "评分 2"),
            ("score_3", "评分 3"),
            ("pixelated", "像素化"),
            ("noise", "噪点"),
            ("grain", "颗粒感")),
        Category("anatomy", "人体结构",
            ("bad anatomy", "人体结构错误"),
            ("bad proportions", "比例失调"),
            ("bad hands", "手部错误"),
            ("extra fingers", "多余手指"),
            ("missing fingers", "缺少手指"),
            ("fused fingers", "手指粘连"),
            ("extra limbs", "多余肢体"),
            ("missing limbs", "缺少肢体"),
            ("malformed limbs", "肢体畸形"),
            ("extra arms", "多余手臂"),
            ("extra legs", "多余腿"),
            ("long neck", "脖子过长"),
            ("mutated", "变异"),
            ("deformed", "畸形"),
            ("disfigured", "外形扭曲"),
            ("duplicate", "重复人物")),
        Category("defects", "画面缺陷",
            ("blurry", "模糊"),
            ("jpeg artifacts", "压缩噪点"),
            ("chromatic aberration", "色差"),
            ("watermark", "水印"),
            ("signature", "签名"),
            ("text", "文字"),
            ("logo", "标志"),
            ("username", "用户名"),
            ("cropped", "画面裁切"),
            ("ugly", "丑陋"),
            ("noise", "噪点"),
            ("pixelated", "像素化"),
            ("out of focus", "失焦"),
            ("overexposed", "过曝"),
            ("underexposed", "欠曝"))
    };

    public static IReadOnlyList<PromptTagCategory> GetCategories(bool negative)
        => negative ? Negative : Positive;

    public static string DefaultSearchPlaceholder => "搜索标签（中文 / English）";

    private static PromptTagCategory Category(string key, string title, params (string English, string Chinese)[] items)
    {
        var tags = new List<PromptTag>(items.Length);
        foreach (var (english, chinese) in items) tags.Add(new PromptTag(english, chinese));
        return new PromptTagCategory(key, title, tags);
    }
}
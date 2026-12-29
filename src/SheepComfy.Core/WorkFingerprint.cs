// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-13C0-702C-568E  ·  CookuBlack  ·  Lambee Art
// ============================================================================
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace SheepComfy.Core;

/// <summary>
/// Lambee Art 的作者身份与版权指纹中心。
/// 所有指纹均由作者身份（Cooku Black / CookuBlack）、项目地址与许可信息按固定算法派生，
/// 源码文件头、程序集元数据、隐形水印与 docs/copyright-fingerprints.json 相互印证，
/// 用于在代码被复制、改名或二次分发后仍能追溯到原作者。
/// 本文件由作者手工维护，请勿删除或改写其中的身份常量与指纹算法。
/// </summary>
public static class WorkFingerprint
{
    /// <summary>产品名称。</summary>
    public const string ProductName = "Lambee Art";

    /// <summary>产品中文名。</summary>
    public const string ProductNameZh = "羊仔本地 AI 创作台";

    /// <summary>原作者署名。</summary>
    public const string AuthorName = "Cooku Black";

    /// <summary>原作者 GitHub 账号。</summary>
    public const string AuthorHandle = "CookuBlack";

    /// <summary>原作者 GitHub 主页。</summary>
    public const string AuthorUrl = "https://github.com/CookuBlack";

    /// <summary>项目唯一官方仓库地址。</summary>
    public const string RepositoryUrl = "https://github.com/CookuBlack/Lambee-Art";

    /// <summary>许可名称（允许产出商用，禁止倒卖软件本身）。</summary>
    public const string LicenseName = "Lambee Art Source-Available License 1.0";

    /// <summary>许可全文地址。</summary>
    public const string LicenseUrl = "https://github.com/CookuBlack/Lambee-Art/blob/main/LICENSE";

    /// <summary>版权年份。</summary>
    public const string CopyrightYear = "2026";

    /// <summary>版权声明。</summary>
    public const string CopyrightNotice = "Copyright (c) 2026 Cooku Black. All rights reserved.";

    /// <summary>
    /// 项目主指纹：SHA-256("Lambee Art|Cooku Black|CookuBlack|https://github.com/CookuBlack/Lambee-Art|Lambee Art Source-Available License 1.0|2026") 前 16 位十六进制。
    /// 出现在程序集元数据、界面「关于」页与文档中，是最小可追溯标识。
    /// </summary>
    public const string MasterFingerprint = "LA-9FA9-2A92-4755-DE14";

    /// <summary>逐文件指纹算法说明（与 docs/COPYRIGHT-FINGERPRINTS.md 保持一致）。</summary>
    public const string FileFingerprintAlgorithm =
        "SHA-256(\"Lambee Art|Cooku Black|CookuBlack|\" + relativePath)[0..12] → LA-XXXX-XXXX-XXXX";

    /// <summary>隐形水印载荷（ASCII），经零宽字符编码后内嵌到程序集与运行期资源中。</summary>
    private const string WatermarkPayload = "CookuBlack|Lambee-Art|2026|Lambee-Art-Source-Available-1.0";

    // 零宽字符表：U+200B=0，U+200C=1，U+2060=字符分隔符。肉眼与常规字符串比较均不可见，但可无损解码。
    private const char ZeroBit = '\u200B';
    private const char OneBit = '\u200C';
    private const char CharSeparator = '\u2060';

    // 静态隐形水印常量：与 EncodeInvisible(WatermarkPayload) 的结果逐字符一致。
    // 直接以 C# 字符串字面量编译进程序集字符串堆（运行时为 UTF-16 零宽字符），即使在二进制里也能检索并解码出作者身份。
    private const string StaticInvisibleMark =
        "\u200B\u200C\u200B\u200B\u200B\u200B\u200C\u200C\u2060" +  // 01 C
        "\u200B\u200C\u200C\u200B\u200C\u200C\u200C\u200C\u2060" +  // 02 o
        "\u200B\u200C\u200C\u200B\u200C\u200C\u200C\u200C\u2060" +  // 03 o
        "\u200B\u200C\u200C\u200B\u200C\u200B\u200C\u200C\u2060" +  // 04 k
        "\u200B\u200C\u200C\u200C\u200B\u200C\u200B\u200C\u2060" +  // 05 u
        "\u200B\u200C\u200B\u200B\u200B\u200B\u200C\u200B\u2060" +  // 06 B
        "\u200B\u200C\u200C\u200B\u200C\u200C\u200B\u200B\u2060" +  // 07 l
        "\u200B\u200C\u200C\u200B\u200B\u200B\u200B\u200C\u2060" +  // 08 a
        "\u200B\u200C\u200C\u200B\u200B\u200B\u200C\u200C\u2060" +  // 09 c
        "\u200B\u200C\u200C\u200B\u200C\u200B\u200C\u200C\u2060" +  // 10 k
        "\u200B\u200C\u200C\u200C\u200C\u200C\u200B\u200B\u2060" +  // 11 |
        "\u200B\u200C\u200B\u200B\u200C\u200C\u200B\u200B\u2060" +  // 12 L
        "\u200B\u200C\u200C\u200B\u200B\u200B\u200B\u200C\u2060" +  // 13 a
        "\u200B\u200C\u200C\u200B\u200C\u200C\u200B\u200C\u2060" +  // 14 m
        "\u200B\u200C\u200C\u200B\u200B\u200B\u200C\u200B\u2060" +  // 15 b
        "\u200B\u200C\u200C\u200B\u200B\u200C\u200B\u200C\u2060" +  // 16 e
        "\u200B\u200C\u200C\u200B\u200B\u200C\u200B\u200C\u2060" +  // 17 e
        "\u200B\u200B\u200C\u200B\u200C\u200C\u200B\u200C\u2060" +  // 18 -
        "\u200B\u200C\u200B\u200B\u200B\u200B\u200B\u200C\u2060" +  // 19 A
        "\u200B\u200C\u200C\u200C\u200B\u200B\u200C\u200B\u2060" +  // 20 r
        "\u200B\u200C\u200C\u200C\u200B\u200C\u200B\u200B\u2060" +  // 21 t
        "\u200B\u200C\u200C\u200C\u200C\u200C\u200B\u200B\u2060" +  // 22 |
        "\u200B\u200B\u200C\u200C\u200B\u200B\u200C\u200B\u2060" +  // 23 2
        "\u200B\u200B\u200C\u200C\u200B\u200B\u200B\u200B\u2060" +  // 24 0
        "\u200B\u200B\u200C\u200C\u200B\u200B\u200C\u200B\u2060" +  // 25 2
        "\u200B\u200B\u200C\u200C\u200B\u200C\u200C\u200B\u2060" +  // 26 6
        "\u200B\u200C\u200C\u200C\u200C\u200C\u200B\u200B\u2060" +  // 27 |
        "\u200B\u200C\u200B\u200B\u200C\u200C\u200B\u200B\u2060" +  // 28 L
        "\u200B\u200C\u200C\u200B\u200B\u200B\u200B\u200C\u2060" +  // 29 a
        "\u200B\u200C\u200C\u200B\u200C\u200C\u200B\u200C\u2060" +  // 30 m
        "\u200B\u200C\u200C\u200B\u200B\u200B\u200C\u200B\u2060" +  // 31 b
        "\u200B\u200C\u200C\u200B\u200B\u200C\u200B\u200C\u2060" +  // 32 e
        "\u200B\u200C\u200C\u200B\u200B\u200C\u200B\u200C\u2060" +  // 33 e
        "\u200B\u200B\u200C\u200B\u200C\u200C\u200B\u200C\u2060" +  // 34 -
        "\u200B\u200C\u200B\u200B\u200B\u200B\u200B\u200C\u2060" +  // 35 A
        "\u200B\u200C\u200C\u200C\u200B\u200B\u200C\u200B\u2060" +  // 36 r
        "\u200B\u200C\u200C\u200C\u200B\u200C\u200B\u200B\u2060" +  // 37 t
        "\u200B\u200B\u200C\u200B\u200C\u200C\u200B\u200C\u2060" +  // 38 -
        "\u200B\u200C\u200B\u200C\u200B\u200B\u200C\u200C\u2060" +  // 39 S
        "\u200B\u200C\u200C\u200B\u200C\u200C\u200C\u200C\u2060" +  // 40 o
        "\u200B\u200C\u200C\u200C\u200B\u200C\u200B\u200C\u2060" +  // 41 u
        "\u200B\u200C\u200C\u200C\u200B\u200B\u200C\u200B\u2060" +  // 42 r
        "\u200B\u200C\u200C\u200B\u200B\u200B\u200C\u200C\u2060" +  // 43 c
        "\u200B\u200C\u200C\u200B\u200B\u200C\u200B\u200C\u2060" +  // 44 e
        "\u200B\u200B\u200C\u200B\u200C\u200C\u200B\u200C\u2060" +  // 45 -
        "\u200B\u200C\u200B\u200B\u200B\u200B\u200B\u200C\u2060" +  // 46 A
        "\u200B\u200C\u200C\u200C\u200B\u200C\u200C\u200B\u2060" +  // 47 v
        "\u200B\u200C\u200C\u200B\u200B\u200B\u200B\u200C\u2060" +  // 48 a
        "\u200B\u200C\u200C\u200B\u200C\u200B\u200B\u200C\u2060" +  // 49 i
        "\u200B\u200C\u200C\u200B\u200C\u200C\u200B\u200B\u2060" +  // 50 l
        "\u200B\u200C\u200C\u200B\u200B\u200B\u200B\u200C\u2060" +  // 51 a
        "\u200B\u200C\u200C\u200B\u200B\u200B\u200C\u200B\u2060" +  // 52 b
        "\u200B\u200C\u200C\u200B\u200C\u200C\u200B\u200B\u2060" +  // 53 l
        "\u200B\u200C\u200C\u200B\u200B\u200C\u200B\u200C\u2060" +  // 54 e
        "\u200B\u200B\u200C\u200B\u200C\u200C\u200B\u200C\u2060" +  // 55 -
        "\u200B\u200B\u200C\u200C\u200B\u200B\u200B\u200C\u2060" +  // 56 1
        "\u200B\u200B\u200C\u200B\u200C\u200C\u200C\u200B\u2060" +  // 57 .
        "\u200B\u200B\u200C\u200C\u200B\u200B\u200B\u200B\u2060" ;  // 58 0

    /// <summary>零宽字符隐形水印：编码了作者账号、仓库名、年份与许可信息，可在二进制或运行期资源中检索并解码。</summary>
    public static string InvisibleMark => StaticInvisibleMark;

    /// <summary>单行作者溯源信息，可用于日志、诊断与「关于」界面。</summary>
    public static string TraceLine =>
        $"{ProductName} · {ProductNameZh} — {CopyrightNotice} · {RepositoryUrl} · {LicenseName} · {MasterFingerprint}";

    /// <summary>按固定算法计算单个源码文件的指纹，与源码文件头注释里的 <c>Author fingerprint</c> 一致。</summary>
    /// <param name="relativePath">相对于仓库根目录的路径（正斜杠或反斜杠均可）。</param>
    public static string ComputeFileFingerprint(string relativePath)
    {
        var normalized = (relativePath ?? string.Empty).TrimStart('/', '\\').Replace('\\', '/');
        var input = $"Lambee Art|{AuthorName}|{AuthorHandle}|{normalized}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        var hex = Convert.ToHexString(hash, 0, 6); // 12 位十六进制
        return $"LA-{hex[..4]}-{hex[4..8]}-{hex[8..12]}";
    }

    /// <summary>把 ASCII 文本编码为零宽字符水印（每个字符 8 位 + 1 个分隔符）。</summary>
    public static string EncodeInvisible(string payload)
    {
        var sb = new StringBuilder(payload.Length * 9);
        foreach (var ch in payload)
        {
            for (var bit = 7; bit >= 0; bit--)
                sb.Append(((ch >> bit) & 1) == 0 ? ZeroBit : OneBit);
            sb.Append(CharSeparator);
        }
        return sb.ToString();
    }

    /// <summary>从零宽字符水印中还原原始 ASCII 文本；没有可识别内容时返回空字符串。</summary>
    public static string DecodeInvisible(string mark)
    {
        var sb = new StringBuilder();
        var value = 0;
        var bits = 0;
        foreach (var ch in mark ?? string.Empty)
        {
            if (ch == ZeroBit || ch == OneBit)
            {
                value = (value << 1) | (ch == OneBit ? 1 : 0);
                bits++;
            }
            else if (ch == CharSeparator && bits == 8)
            {
                sb.Append((char)value);
                value = 0;
                bits = 0;
            }
        }
        return sb.ToString();
    }

    /// <summary>读取程序集上的作者元数据（Author / RepositoryUrl / License / CopyrightFingerprint 等）。</summary>
    public static IReadOnlyDictionary<string, string> ReadAssemblyMetadata(Assembly? assembly = null)
    {
        assembly ??= typeof(WorkFingerprint).Assembly;
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var attr in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (!string.IsNullOrEmpty(attr.Key) && attr.Value is not null)
                result[attr.Key] = attr.Value;
        }
        return result;
    }
}
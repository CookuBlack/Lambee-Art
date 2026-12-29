# 版权与作者指纹说明

> 本文件说明 Lambee Art 中用于追溯原作者的版权指纹体系。任何指纹都指向同一位作者与同一个官方仓库，请勿删除或改写。

## 作者与官方来源

| 项目 | 内容 |
| --- | --- |
| 产品 | **Lambee Art · 羊仔本地 AI 创作台** |
| 作者 | **Cooku Black**（GitHub：[@CookuBlack](https://github.com/CookuBlack)） |
| 唯一官方仓库 | <https://github.com/CookuBlack/Lambee-Art> |
| 许可 | Lambee Art Source-Available License 1.0（**产出可商用，软件本体禁止倒卖**，见 [`LICENSE`](../LICENSE)） |
| 版权声明 | `Copyright (c) 2026 Cooku Black. All rights reserved.` |
| **项目主指纹** | **`LA-9FA9-2A92-4755-DE14`** |

主指纹算法（与 [`WorkFingerprint.cs`](../src/SheepComfy.Core/WorkFingerprint.cs) 中的常量一致）：

```text
SHA-256("Lambee Art|Cooku Black|CookuBlack|https://github.com/CookuBlack/Lambee-Art|Lambee Art Source-Available License 1.0|2026")
取前 16 位十六进制 → LA-9FA9-2A92-4755-DE14
```

## 五层版权指纹

### 1. 源码文件头：逐文件唯一指纹

`src/` 与 `installer/` 下全部 `.cs`、`.xaml`、`.csproj`（以及 `Directory.Build.props`、根目录一键构建脚本 `build.ps1`、安装包构建脚本 `installer/build-installer.ps1`、展示页脚本 `showcase/build.py`）的文件头都带有统一版权声明与**逐文件指纹**，例如 `src/SheepComfy.App/App.xaml.cs`：

```csharp
// ============================================================================
//  Lambee Art · 羊仔本地 AI 创作台
//  Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack). All rights reserved.
//  Licensed under the Lambee Art Source-Available License 1.0 — output commercial use allowed; software resale prohibited.
//  Author fingerprint: LA-F2B8-8D84-103E  ·  CookuBlack  ·  Lambee Art
// ============================================================================
```

逐文件指纹算法：

```text
SHA-256("Lambee Art|Cooku Black|CookuBlack|" + 相对仓库根目录、正斜杠的路径) 取前 12 位十六进制
→ LA-XXXX-XXXX-XXXX
```

全部文件的指纹清单见 [`docs/copyright-fingerprints.json`](copyright-fingerprints.json)（随源码同步维护）。

### 2. 程序集元数据

`LambeeArt.exe` / `SheepComfy.Core.dll` / 插件程序集 / 安装器 / 卸载器的程序集元数据均写入：

- `AssemblyCompany` / `AssemblyCopyright` / `AssemblyTitle` 等标准字段：`Cooku Black`、`Copyright (c) 2026 Cooku Black. All rights reserved.`
- `AssemblyMetadata` 自定义键值：

| 键 | 值 |
| --- | --- |
| `Author` | `Cooku Black (CookuBlack)` |
| `AuthorUrl` | `https://github.com/CookuBlack` |
| `RepositoryUrl` | `https://github.com/CookuBlack/Lambee-Art` |
| `License` | `Lambee Art Source-Available License 1.0 (outputs may be used commercially; software resale prohibited)` |
| `CopyrightFingerprint` | `LA-9FA9-2A92-4755-DE14` |

在 Windows 资源管理器中右键 `LambeeArt.exe` → 属性 → 详细信息，也能看到作者（Cooku Black）、版权声明与仓库地址。

### 3. 零宽字符隐形水印（静态 + 运行期）

`WorkFingerprint` 把以下载荷编码为零宽字符序列（`U+200B` = 0，`U+200C` = 1，`U+2060` = 字符分隔符）：

```text
CookuBlack|Lambee-Art|2026|Lambee-Art-Source-Available-1.0
```

- **静态**：以 C# 字符串常量编译进 `SheepComfy.Core.dll` 的字符串堆（`WorkFingerprint.StaticInvisibleMark`），可直接在二进制中检索到这段不可见字符；
- **运行期**：应用启动时写入 WPF 资源 `LambeeArt.Provenance`（另有 `LambeeArt.CopyrightFingerprint = LA-9FA9-2A92-4755-DE14`），可用 `WorkFingerprint.DecodeInvisible(...)` 还原为上面的明文载荷。

即使有人删除源码文件头、改掉程序集名称，二进制里的隐形水印与程序集元数据仍可解码出作者账号、仓库名与许可类型。

### 4. 软件界面展示

- **标题栏**：左上角品牌名旁的 **GitHub · Star** 按钮直达官方仓库；
- **设置 → 关于**：展示作者 `Cooku Black (@CookuBlack)`、版权声明、许可、项目主指纹 `LA-9FA9-2A92-4755-DE14`，以及「打开仓库 / 点个 Star」按钮。

### 5. 仓库文档与许可

- [`LICENSE`](../LICENSE)：Lambee Art Source-Available License 1.0 全文 + `Required Notice: Copyright (c) 2026 Cooku Black (https://github.com/CookuBlack/Lambee-Art)`；
- [`README.md`](../README.md)：徽章、许可说明与 Star 引导；
- 本文件与 [`copyright-fingerprints.json`](copyright-fingerprints.json)。

## 如何验证与追溯

在仓库根目录打开 PowerShell 7 执行：

```powershell
# 1）核对单个源文件的版权头指纹（示例输出 LA-F2B8-8D84-103E）
$rel = "src/SheepComfy.App/App.xaml.cs"
$sha = [System.Security.Cryptography.SHA256]::HashData(
    [System.Text.Encoding]::UTF8.GetBytes("Lambee Art|Cooku Black|CookuBlack|$rel"))
$hex = [Convert]::ToHexString($sha).Substring(0, 12)
"LA-$($hex.Substring(0,4))-$($hex.Substring(4,4))-$($hex.Substring(8,4))"

# 2）读取程序集里的作者元数据
$asm = [System.Reflection.Assembly]::LoadFrom(".\src\SheepComfy.App\bin\Release\net8.0-windows\SheepComfy.Core.dll")
$asm.GetCustomAttributes([System.Reflection.AssemblyMetadataAttribute], $false) | Format-Table Key, Value

# 3）解码零宽字符隐形水印 → CookuBlack|Lambee-Art|2026|Lambee-Art-Source-Available-1.0
$t = $asm.GetType("SheepComfy.Core.WorkFingerprint")
$mark = $t.GetProperty("InvisibleMark").GetValue($null)
$t.GetMethod("DecodeInvisible").Invoke($null, @($mark))

# 4）核对全部源文件指纹与清单是否一致
$m = Get-Content .\docs\copyright-fingerprints.json -Raw | ConvertFrom-Json
$bad = 0
foreach ($p in $m.files.PSObject.Properties) {
    $sha = [System.Security.Cryptography.SHA256]::HashData(
        [System.Text.Encoding]::UTF8.GetBytes("Lambee Art|Cooku Black|CookuBlack|$($p.Name)"))
    $h = [Convert]::ToHexString($sha).Substring(0, 12)
    $fp = "LA-$($h.Substring(0,4))-$($h.Substring(4,4))-$($h.Substring(8,4))"
    if ($fp -ne $p.Value) { $bad++; Write-Host "MISMATCH $($p.Name)" }
}
"checked: $($m.files.PSObject.Properties.Name.Count), mismatches: $bad"
```

### 发现被剥离指纹的副本时

如果有人拿走了代码或程序却删掉了版权信息，可以：

1. 在可疑文件 / 二进制中搜索关键词 `CookuBlack`、`Cooku Black`、`Lambee-Art`、`LA-9FA9-2A92-4755-DE14`；
2. 在二进制中搜索连续零宽字符（`U+200B/U+200C/U+2060`），用 `WorkFingerprint.DecodeInvisible` 解码；
3. 计算可疑源码文件的逐文件指纹并与 [`copyright-fingerprints.json`](copyright-fingerprints.json) 比对；
4. 核对 `SheepComfy.Core` / `LambeeArt` 程序集的 `AssemblyMetadata`（`Author`、`RepositoryUrl`、`CopyrightFingerprint`）。

命中任意一项即可确认其来源于 **Cooku Black 的 Lambee Art（https://github.com/CookuBlack/Lambee-Art）**。
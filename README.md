<p align="center">
  <img src="docs/images/logo.png" width="112" alt="Lambee Art Logo" />
</p>

<h1 align="center">Lambee Art · 羊仔本地 AI 创作台</h1>

<p align="center">
  <em>把 ComfyUI 的模型、工作流、队列、图库与展示，收进一块会呼吸的桌面画布。</em>
</p>

<p align="center">
  <a href="#"><img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D6?style=flat-square&logo=windows&logoColor=white" alt="Platform" /></a>
  <a href="#"><img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 8" /></a>
  <a href="#"><img src="https://img.shields.io/badge/UI-WPF%20%2F%20XAML-E14B45?style=flat-square" alt="WPF" /></a>
  <a href="#"><img src="https://img.shields.io/badge/backend-ComfyUI-2C3E50?style=flat-square" alt="ComfyUI" /></a>
  <a href="#"><img src="https://img.shields.io/badge/version-1.0.0-E14B45?style=flat-square" alt="Version" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-Lambee%20Art%20Source--Available%201.0-E14B45?style=flat-square" alt="License: Lambee Art Source-Available License 1.0" /></a>
  <a href="https://github.com/CookuBlack"><img src="https://img.shields.io/badge/author-Cooku%20Black-E14B45?style=flat-square" alt="Author: Cooku Black" /></a>
  <a href="https://github.com/CookuBlack/Lambee-Art"><img src="https://img.shields.io/github/stars/CookuBlack/Lambee-Art?style=flat-square&color=E14B45&logo=github&label=GitHub%20Stars" alt="GitHub Stars" /></a>
  <a href="https://cookublack.github.io/Lambee-Art/"><img src="https://img.shields.io/badge/website-在线展示页-E14B45?style=flat-square&logo=githubpages&logoColor=white" alt="Website" /></a>
  <a href="#"><img src="https://img.shields.io/badge/offline%20installer-80%20MB-6b7280?style=flat-square" alt="Installer" /></a>
</p>

<p align="center">
  <img src="docs/images/banner.jpg" width="100%" alt="Lambee Art 主视觉：戴着红色贝雷帽的小羊画家" />
</p>

**Lambee Art** 是一个基于 **.NET 8 + WPF** 的 Windows 桌面端本地 AI 图像创作工作台。它把 ComfyUI 的模型配置、工作流选择、提示词编写、生成队列、作品图库、对比与幻灯片浏览收进同一个界面，**所有模型推理、图片与提示词都留在本机**。

首次启动默认使用**内置演示后端（Mock）**，不安装 ComfyUI 也能完整体验界面与流程；配置好本地 ComfyUI 后即可切换到真实模型出图。

---

## ✨ 为什么是 Lambee Art

| | |
| --- | --- |
| 🧩 **插件化工作流** | 9 个创作工具以插件清单动态发现、按需加载，支持在「设置 → 导航栏管理」中启用 / 隐藏 / 排序 / 分组 |
| 🎛 **一个外壳，多模型家族** | Moss / Qwen / Z-Image / Krea 2 / Anima / Ideogram / Kandinsky / SeedVR2 统一交互语言：同一套卡片、滑杆、比例与尺寸控件 |
| 📡 **实时预览** | 生成过程中节流解码预览帧（`LivePreviewPump`：单飞 worker、只保留最新帧、384px 解码、epoch 丢弃旧结果），高频推理也不卡界面 |
| 🗂 **会整理的图库** | 多来源目录、子文件夹卡片 / 展开、关键词搜索、色块筛选、色彩特征索引加速、右侧详情、独立小窗查看，支持**批量管理**一键勾选与批量移入回收站 |
| ♻️ **回收站** | 删除先入「设置 → 回收站」，最长保留 **30 天**，可点开看大图、恢复原位置、彻底删除或清空 |
| 🎠 **幻灯片轮播** | 全屏放映图库作品，图片之间使用溶解、淡入淡出等**纯图片转场**，随机播放时控制条自动隐身 |
| 🖥 **资源监视** | 桌面右下角悬浮球常驻显示 CPU / 内存 / GPU / 显存，展开可看详情并一键安全释放显存 |
| 🌗 **三套主题 · 双语** | 跟随系统 / 深色纯灰 / 浅色奶白；简体中文 / English 即时切换，无需重启 |
| 📦 **开箱即用的安装包** | 约 80 MB 的离线安装包自带 .NET 8 自包含运行时与全部 9 个工作流插件，免装运行库 |

---

## 🎨 示例作品

> 以下作品均由 Lambee Art 的 **Anima Turbo v1.2** 工作流生成（768×1368 竖版，8 步蒸馏），点击图片可查看原图细节。

<p align="center">
  <img src="docs/images/gallery-01.jpg" width="28%" alt="夏日海边兔耳少女" />
  <img src="docs/images/gallery-02.jpg" width="28%" alt="游乐园兔耳少女与棉花糖" />
  <img src="docs/images/gallery-03.jpg" width="28%" alt="雪夜撑伞的银发兽耳少年" />
</p>
<p align="center">
  <img src="docs/images/gallery-04.jpg" width="28%" alt="涂鸦背景的街头滑板少年" />
  <img src="docs/images/gallery-05.jpg" width="28%" alt="咖啡店里的黑发兽耳侍者" />
  <img src="docs/images/gallery-06.jpg" width="28%" alt="古镇提剑的黑衣剑客" />
</p>
<p align="center">
  <img src="docs/images/gallery-07.jpg" width="28%" alt="雪林中的红围巾白发少女" />
  <img src="docs/images/gallery-08.jpg" width="28%" alt="森林里提莓果篮的狐耳少女" />
  <img src="docs/images/gallery-09.jpg" width="28%" alt="图书馆里的银发猫耳少女" />
</p>

---

## 🧩 创作工具（9 个插件）

| 工具 | 主要能力 |
| --- | --- |
| **Moss Image SFT** | 通用图像生成与编辑：文生图 / 图生图 / 动漫转真人 / 深度与边缘控制（输入缩放直接缩小真实采样画布并自动放大成品，降低 token 与显存占用） |
| **面部修复** | 选定原图后直达涂抹面板，预览帧按任务隔离；重绘五官与皮肤细节，支持任意扩散模型（默认推荐 Z-Image Turbo） |
| **Qwen Image 2.1** | 生图 / 图像编辑 / 扩图（锁定比例拖动选框、画布内移动图片、16 像素对齐避免潜空间花屏）/ 元素移除 / 局部重绘（支持输入缩放并回贴未缩放原图尺寸） |
| **Z-Image Turbo** | 文生图 / 图生图 / 边缘控制生图（控制中间结果预览与默认负面提示词） |
| **Anima Turbo v1.2** | 动漫插画文生图 / 图生图（8 步蒸馏）、LoRA、二次采样（Hires Fix）、3D 机位视角、提示词标签选择，支持中文提示词离线转换为 Danbooru 标签 |
| **Kandinsky ImageSR** | AI 超分辨率无损放大 |
| **Ideogram 4.6** | 开放权重文生图与图像编辑（Magic Prompt / Snapback） |
| **SeedVR2 放大** | 一步式扩散图像修复与超分辨率放大（3B / 7B） |
| **Krea 2** | Krea AI 文生图 / 图生图：Turbo（8 步 · CFG 1.0）/ RAW（52 步 · CFG 3.5）模型自动推荐采样参数；图生图支持参考图上传 / 历史选择、输入缩放、原图比例与重绘幅度；LoRA 面板与其它插件统一，可叠加任意多个 LoRA 并分别调节强度，9 种官方风格 LoRA 自动追加触发词；支持分块 VAE 省显存 |

---

## 🛠 工作台能力

### 创作流

- **首页**：最近作品电影带、快捷入口、创作足迹与本地目录入口。
- **生成队列**：全局任务队列，参数快照、连续提交、暂停 / 取消 / 重试，竖向悬浮条与标题栏面板两种展示形态。
- **实时预览**：生成过程中节流解码预览帧，只保留最新一帧，避免高频解码卡顿。
- **图像对比**：并排或拖动分割线比较两张图片，支持双侧上传与从历史记录选择，分割线随鼠标实时跟随。

### 资产与管理

- **图库**：自动保存所有生成结果；支持多来源目录、子文件夹卡片 / 完全展开、关键词搜索、色块筛选、图像尺寸调节、右侧详情、独立小窗查看；顶部「批量管理」支持跨滚动多选、全选当前、批量删除（确认后进入回收站，可恢复）。
- **回收站**：删除作品先进入「设置 → 回收站」，最长保留 30 天，到期自动清理；支持点开查看图片内容、恢复原位置、彻底删除与清空。
- **幻灯片轮播**：全屏播放图库作品，纯图片转场；随机播放时控制条自动隐藏。
- **资源监视**：CPU / 内存 / GPU / 显存悬浮球与详情面板，支持安全释放显存。

### 体验

- **新手引导**：首次启动自动弹出，也可随时从标题栏「指南」重新打开；包含 ComfyUI 目录、模型目录、启动方式与测试连接等逐步说明，并提供直达对应设置页的快捷按钮。
- **主题与语言**：跟随系统 / 深色纯灰 / 浅色奶白三套主题；简体中文 / English 即时切换。
- **启动体验**：启动动画小窗平滑过渡到首页。
- **统一圆角 / 动效体系**：全局圆角规范（窗口 20 / 卡片 18 / 控件 11 / 小件 8 / 胶囊高度一半），窗口缩放落位、视图切换弹簧位移、主题切换圆形揭示等克制动效。
- **使用时长统计**：首页展示累计使用时间。
- **GitHub 与「关于」**：标题栏常驻 **GitHub · Star** 按钮直达官方仓库；**设置 → 关于** 页展示作者、版本、许可、版权指纹与「打开仓库 / 点个 Star」入口。

---

## 🏗 架构总览

```mermaid
flowchart LR
  subgraph App["SheepComfy.App · WPF 外壳"]
    Shell["主窗口 / 标题栏 / 导航"]
    Views["首页 · 图库 · 设置 · 指南 · 幻灯片 · 图像对比 · 资源监视"]
  end
  subgraph Core["SheepComfy.Core · 核心服务"]
    Settings["设置（原子写入）"]
    Gallery["图库 / 回收站 / 色彩特征索引"]
    Queue["任务队列 / 会话历史"]
    Client["ComfyUI 客户端 / 进程托管"]
  end
  subgraph Plugins["SheepComfy.Plugin.Moss · 9 个插件"]
    P1["Moss / Qwen / Z-Image / Krea 2 / Anima"]
    P2["Ideogram / Kandinsky / SeedVR2 / 面部修复"]
  end
  Shell --> Core
  Views --> Core
  Shell --> Plugins
  Plugins --> Core
  Client <-->|"HTTP / WebSocket"| Comfy["本机 ComfyUI"]
```

**设计要点**

- **分层清晰**：`Core` 不依赖界面，负责设置、图库、回收站、队列、ComfyUI 客户端、主题 / 语言基础与模型下载目录；`App` 是纯展示外壳；`Plugin.Moss` 承载 9 个插件入口、工作流与资源。
- **插件即目录**：构建后每个插件以独立目录 + `plugin.manifest.json` 部署，外壳按清单发现与加载，新增 / 下线插件不影响主程序。
- **安全持久化**：设置与索引采用「临时文件 + 原子替换」写入；异常日志超过 2 MB 自动轮转；退出流程按步骤独立兜底，单步异常不阻断后续清理。
- **性能优先**：预览帧节流解码、图库颜色特征固定并发度计算、界面统一 `UseLayoutRounding` / `SnapsToDevicePixels`，大图列表依然跟手。
- **托管 ComfyUI 进程**：可选择由应用自动拉起并在退出时回收；异常退出后下次启动自动清理孤儿进程。

---

## 📦 安装包

仓库提供制作好的 Windows 离线安装包：

```text
dist\LambeeArt-Setup-1.0.0.exe
```

- **开箱即用**：约 80 MB，已内置 .NET 8 自包含运行时（win-x64）与全部 9 个工作流插件，目标电脑无需安装 .NET 或其它依赖。
- **按用户安装**：默认安装到 `%LocalAppData%\Programs\Lambee Art`，不需要管理员权限；安装向导中可点击「更改…」选择其它目录。
- **智能目录选择**：选择的文件夹为空时直接安装到该目录；选择的文件夹非空（或为磁盘根目录）时，自动在其下创建 `Lambee Art` 子文件夹后再安装（同名非空时递增为 `Lambee Art 2` 等），避免程序文件与已有文件混在一起；已登记的专属安装目录仍沿原路径覆盖升级。
- **安装向导**：Lambee Art 品牌主题界面，包含欢迎页（安装位置、桌面 / 开始菜单快捷方式）、安装进度页、完成页与错误提示页；支持检测旧版本并预填安装目录。
- **快捷方式与卸载信息**：自动创建桌面与开始菜单快捷方式，并写入当前用户的「应用和功能」卸载项（显示品牌图标、版本 `1.0.0`、发布者与占用大小）。
- **升级保留数据**：覆盖安装或升级时只替换程序文件与插件，保留安装目录中的 `WorkData`（作品、设置与回收站）。
- **卸载程序**：安装目录内的 `uninstall.exe` 会移除程序文件、快捷方式与注册表项；默认**保留** `WorkData`，也可勾选「同时删除作品、设置与回收站」彻底清理。卸载完成后自动清理卸载程序自身与空目录。

### 静默安装 / 卸载（可选）

```powershell
# 静默安装到指定目录，不创建快捷方式、不写注册表、不自动启动
LambeeArt-Setup-1.0.0.exe --silent --dir="D:\Apps\Lambee Art" --no-shortcuts --no-registry --no-launch

# 静默卸载（保留数据 / 同时删除数据）
"%LocalAppData%\Programs\Lambee Art\uninstall.exe" --silent
"%LocalAppData%\Programs\Lambee Art\uninstall.exe" --silent --delete-data
```

支持的参数：`--silent` / `/S`、`--dir=<路径>`、`--no-shortcuts`、`--no-registry`、`--no-launch`、`--delete-data`（卸载器）。

### 重新制作安装包

安装器与卸载器是 `installer\` 下的两个轻量 WPF 项目（目标框架 `net48`，直接复用 Windows 10/11 自带运行时），打包流程会依次完成 Release 构建、自包含发布、合入插件与卸载器、压缩 payload、嵌入并编译安装器。

推荐在仓库根目录使用一键构建脚本 `build.ps1`（自动检查环境与占用进程、支持清理和打开输出目录）：

```powershell
pwsh -File .\build.ps1                  # 完整构建：Release + 自包含发布 + 安装包
pwsh -File .\build.ps1 -Mode App        # 只编译 Release 解决方案（快速验证代码）
pwsh -File .\build.ps1 -Mode Installer  # 复用上次发布暂存目录，只重新打包安装包
pwsh -File .\build.ps1 -Version 1.1.0   # 指定安装包版本号（默认读取 App 项目的 <Version>）
pwsh -File .\build.ps1 -Clean -OpenDist # 清理临时产物后完整构建，并在资源管理器中选中安装包
```

需要单独控制打包流程时，也可以直接调用底层脚本：

```powershell
pwsh -File installer\build-installer.ps1
```

输出位于 `dist\LambeeArt-Setup-<Version>.exe`。安装 / 卸载日志写入 `%LocalAppData%\LambeeArt\setup.log`（超过 512 KB 自动轮转）。

---

## 🚀 快速开始

### 环境要求

- Windows 10 / 11（64 位）
- 直接运行安装包时**无需安装 .NET**：安装包已自带 .NET 8 运行时与 9 个创作工作流
- 从源码构建需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- 真实出图需要本地已安装 [ComfyUI](https://github.com/comfyanonymous/ComfyUI) 及对应模型
- 推荐 NVIDIA GPU（显存依模型大小而定）

### 1. 构建

在仓库根目录执行：

```powershell
dotnet build LambeeArt.sln
```

发布构建：

```powershell
dotnet build LambeeArt.sln -c Release
```

> 如果应用正在运行，先关闭它再构建，否则输出目录下的 DLL 会被占用。
> 构建会自动把 `SheepComfy.Plugin.Moss` 部署为 9 个插件目录（`plugins\Anima`、`Ideogram`、`Inpaint`、`Krea2`、`Moss`、`Qwen`、`SeedVR2`、`Upscale`、`ZImage`）。

### 2. 启动

- Debug：`src\SheepComfy.App\bin\Debug\net8.0-windows\LambeeArt.exe`
- Release：`src\SheepComfy.App\bin\Release\net8.0-windows\LambeeArt.exe`

首次启动默认使用演示后端，可直接浏览各工具页面与界面流程。

### 3. 配置真实 ComfyUI 后端

打开 **设置 → 后端**：

1. 取消勾选「使用内置演示后端（无需安装 ComfyUI）」。
2. **ComfyUI 目录**：选择包含 `main.py` 的根目录，例如 `D:\ComfyUI`，或整合包中的 ComfyUI 文件夹。
3. **模型目录**：选择 ComfyUI 的 `models` 文件夹（内含 `unet` / `diffusion_models` / `clip` / `text_encoders` / `vae` / `loras` 等子目录），插件会据此列出可用模型。
4. **Python**：填写 Python 可执行文件（如 `python` 或完整 `python.exe` 路径，整合包通常使用其内置 Python）。
5. **启动参数**：默认 `--listen 127.0.0.1 --preview-method auto`。
6. **端口**：默认 `8188`，需与 ComfyUI 实际监听端口一致。
7. **ComfyUI 启动方式**：
   - 「应用自动启动」：由 Lambee Art 启动并在退出时管理 ComfyUI 进程；
   - 「手动启动（自行打开后端）」：先自行启动 ComfyUI，应用只负责连接。
8. 点击 **测试连接**；就绪后标题栏状态胶囊会亮起品牌红圆点。

设置保存后会自动重建后端连接并重载插件，无需重启应用。

### 4. 下载模型

打开 **设置 → 模型**，按工作流分组查看所需主模型、文本编码器 / VAE 与必要 LoRA：

- 同一分组只需选择 **一个版本** 下载，带「推荐」标签的优先；
- 提供 ModelScope 与 HuggingFace 镜像（`hf-mirror.com`）链接，国内可直连，点击用浏览器打开；全部地址已逐条校验可访问；
- 下载后放入「模型目录」对应子文件夹（如 `diffusion_models`、`text_encoders`、`vae`、`loras`）；
- 下载完成后点击「重新检测」刷新安装状态；
- Ideogram 4.6 权重采用 Non-Commercial 许可（禁止商用），已提供免登录的 ModelScope 镜像；
- Krea 2 模型位于 **Comfy-Org/Krea-2** 仓库：主模型可任选 Turbo / RAW 版本（默认 `krea2_turbo_int8_convrot.safetensors`，显存有限可选约 9 GB 的社区 INT8 ConvRot Compact+ `krea2_turbo-int-compact_plus.safetensors`），文本编码器选 `qwen3vl_4b_fp8_scaled.safetensors`，VAE 选 `qwen_image_vae.safetensors`，另提供 9 种官方风格 LoRA 供按需下载；每条链接同时提供 HF 镜像与 ModelScope 官方源；工作流页支持文生图与图生图切换，切换 RAW 模型时会自动切换为 52 步 · CFG 3.5，切换回 Turbo 自动恢复 8 步 · CFG 1.0；LoRA 可叠加多个，官方风格 LoRA 自动追加触发词，本地其它 LoRA 也可在「+ 添加」中选择。

---

## 🗂 目录结构

```text
LambeeArt.sln
Directory.Build.props
build.ps1                      # 一键构建脚本：应用编译 / 安装包制作（All / App / Installer）
docs/images/                   # README 配图（主视觉、Logo、示例作品）
docs/COPYRIGHT-FINGERPRINTS.md # 版权指纹与作者溯源说明
docs/copyright-fingerprints.json # 全部源码文件的逐文件指纹清单
src/
  SheepComfy.Core/             # 核心服务：设置、图库、回收站、队列、ComfyUI 客户端、主题/语言基础、模型下载目录等
  SheepComfy.App/              # WPF 外壳：主窗口、导航、首页、图库、设置、指南、幻灯片、资源监视
  SheepComfy.Plugin.Moss/      # 共享插件程序集：9 个插件入口、工作流与资源
installer/
  build-installer.ps1          # 底层安装包制作脚本（由根目录 build.ps1 调用）
  LambeeArt.Setup/             # net48 WPF 安装向导（嵌入式 payload、快捷方式、卸载登记）
  LambeeArt.Uninstaller/       # net48 WPF 卸载程序（复制为安装目录下的 uninstall.exe）
dist/
  LambeeArt-Setup-1.0.0.exe    # 制作完成的 Windows 离线安装包（不入库，可自行构建）
showcase/                      # 界面设计展示页
```

### 插件部署

`SheepComfy.Plugin.Moss.csproj` 在构建后自动把同一程序集与各自资源部署到 `src\SheepComfy.App\bin\<Configuration>\net8.0-windows\plugins\<名称>\`。每个目录包含 `plugin.manifest.json`（除主入口外由 `*Resources` 提供），外壳启动时自动发现并按清单加载。

### 添加或修改插件

1. 在 `SheepComfy.Plugin.Moss` 中实现 `IPlugin` 与对应 ViewModel / View；
2. 在 `*Resources\plugin.manifest.json` 声明 `Id`、`DisplayName`、`Description`、`Group`、`DefaultOrder`、`IconKey`、`AssemblyFile`、`PluginType`；
3. 在 `SheepComfy.Plugin.Moss.csproj` 增加或复用部署 Target；
4. 重新构建并在 **设置 → 导航栏管理** 中启用 / 排序 / 分组。

---

## 💾 数据与配置

应用数据默认保存在可执行文件同级的 `WorkData` 目录（不写入系统用户目录，便于绿色便携使用；安装版即 `%LocalAppData%\Programs\Lambee Art\WorkData`，卸载时默认保留）：

| 路径 | 说明 |
| --- | --- |
| `WorkData\settings.json` | 全部用户设置（主题、语言、后端、模型目录、插件状态、图库、资源监视等），临时文件 + 原子替换写入 |
| `WorkData\Gallery\` | 内置图库，保存生成的图片 |
| `WorkData\RecycleBin\` | 回收站图片与 `recyclebin.json` 索引，最长保留 30 天 |
| `WorkData\Plugins\` | 插件状态数据 |
| `WorkData\color-features.json` | 图库色彩特征索引，加速色块筛选 |
| `WorkData\recent-seeds.json` | 最近使用的种子 |
| `WorkData\app.log` | 未处理异常 / 界面日志，超过 2 MB 自动轮转到 `app.log.old` |
| `WorkData\backend.log` | 自动拉起 ComfyUI 失败时的诊断日志 |
| `%LocalAppData%\LambeeArt\backend.pid` | 应用托管的 ComfyUI 进程 PID，异常退出后下次启动时自动清理孤儿进程 |

旧版本遗留的 `%LocalAppData%\SheepComfy\backend.pid` 会在启动时自动清理；旧配置中的默认图片前缀 `SheepComfy` 会自动迁移为 `LambeeArt`，用户自定义前缀保持不变。

### 设置项说明

**设置 → 通用**：主题（跟随系统 / 深色 / 浅色）、语言（简体中文 / English）、资源监视悬浮球开关、图库子文件夹展开方式、二次采样输出首采样图。

**设置 → 后端**：内置演示后端开关、ComfyUI 目录、模型目录、Python、启动参数、端口、启动方式、测试连接。

**设置 → 模型**：按工作流查看所需模型 / LoRA 安装状态与下载链接。

**设置 → 工作流**：各工作流参数重置。

**设置 → 导航栏管理**：插件启用 / 隐藏、排序与分组。

**设置 → 回收站**：查看回收图片、打开大图、恢复、彻底删除、清空；到期条目自动清理。

---

## ❓ 常见问题

**Q：构建时报文件被占用？**
先退出正在运行的 `LambeeArt.exe`（以及对应调试进程），再重新构建。

**Q：测试连接失败？**
确认已取消勾选内置演示后端；确认 ComfyUI 已启动并监听设置中的端口；手动启动模式下需先自行启动 ComfyUI；若自动启动失败，查看 `WorkData\backend.log`。

**Q：模型下拉框为空？**
在「设置 → 后端」确认模型目录指向 ComfyUI 的 `models` 文件夹，且模型文件放在正确子目录；回到「设置 → 模型」点击「重新检测」，或在工作流页刷新模型列表。

**Q：删除的图片还能找回吗？**
可以。删除后进入「设置 → 回收站」，最长保留 30 天，可点开查看、恢复或彻底删除；超过期限会自动清理。

**Q：如何切换英文界面？**
「设置 → 通用 → 语言」选择 English，界面即时切换，下次启动保持。

**Q：资源监视悬浮球如何关闭？**
「设置 → 通用 → 资源监视」取消勾选，悬浮球隐藏并停止后台采样。

**Q：为什么代码 / 插件中还能看到 `SheepComfy` 字样？**
`SheepComfy.*` 是内部命名空间、项目目录名与插件程序集文件名。为保证现有插件清单、配置与加载逻辑兼容，内部标识暂保留；用户可见的品牌名称、程序集输出名（`LambeeArt.exe`）、解决方案名（`LambeeArt.sln`）、默认文件名前缀、状态目录与文档均已统一为 **Lambee Art**。

---

## 🧑‍💻 开发说明

| 维度 | 选型 / 约定 |
| --- | --- |
| 语言与框架 | C# / .NET 8（`net8.0-windows`）、WPF、`Nullable enable`、`LangVersion latest` |
| 安装器 | `net48` WPF，独立子项目 + PowerShell 构建脚本 |
| 后端协议 | 本机 ComfyUI HTTP / WebSocket（`--listen 127.0.0.1`） |
| 内部命名空间 | `SheepComfy.Core` / `SheepComfy.App` / `SheepComfy.Plugin.Moss` |
| 产物命名 | 可执行文件 `LambeeArt.exe`，解决方案 `LambeeArt.sln`，安装包 `LambeeArt-Setup-<Version>.exe` |

- `Directory.Build.props` 处理了 .NET 8 SDK 下 VS Code C# Dev Kit 注入目标导致的 `MSB4062` 构建问题。
- 退出流程按步骤独立兜底：保存使用时长 → 卸载插件 → 停止托管的 ComfyUI → 释放队列 → 释放主题监听 → 清空会话历史 → 释放客户端与进程管理器；单步异常不会阻断后续清理。
- 插件预览帧通过 `LivePreviewPump` 节流解码：单飞 worker、仅保留最新帧、384px 解码、切换任务时通过 epoch 丢弃旧结果。
- 图库颜色特征采用固定并发度并行计算，避免大量图片一次性创建过多任务。
- 圆角控件统一使用 `RoundedClip` 附加属性裁剪子内容；含 `DropShadowEffect` 的控件避免放在半透明（`Opacity < 1`）祖先容器内，以保证圆角渲染正确。

---

## 📄 许可与致谢

本项目采用 **[Lambee Art Source-Available License 1.0](LICENSE)**（源码可用许可）：**软件产出物可以商用，但软件本体禁止倒卖或商业化再分发**。完整条款见 [`LICENSE`](LICENSE)。

> 该许可允许商业使用软件产出，但限制软件本体的转售与商业化再分发，因此属于 **source-available（源码可用）** 许可，而不是 OSI 定义下的传统开源许可证。

| 使用场景 | 是否允许 |
| --- | --- |
| 使用软件生成图片、视频等产出物，包括用于商业项目、广告、客户交付或出售产出物 | ✅ 允许 |
| 个人学习、研究、实验、业余项目与内部业务使用 | ✅ 允许 |
| 复制、修改源码用于自己使用，或非商业分享（须保留许可、署名与版权指纹） | ✅ 允许 |
| 出售、转售、出租、再许可软件本体或修改版 | ❌ 禁止 |
| 将软件本体打包进付费产品、付费服务、付费模板包或付费托管服务，并以软件为主要价值 | ❌ 禁止 |
| 移除 `LICENSE`、`Required Notice`、作者署名或版权指纹 | ❌ 禁止 |

> **软件商业再分发 / 倒卖授权？** 请通过 GitHub [@CookuBlack](https://github.com/CookuBlack) 联系作者获取单独书面许可。
> 软件产出物的商用不受本许可限制，但第三方模型、工作流与 ComfyUI 等仍遵循各自原作者的许可条款；例如 Ideogram 4.6 权重为非商用许可，使用该模型生成的产出物请遵守其条款。

### 🧬 版权指纹（可追溯原作者）

| 项目 | 内容 |
| --- | --- |
| 作者 | **Cooku Black**（GitHub：[@CookuBlack](https://github.com/CookuBlack)） |
| 唯一官方仓库 | <https://github.com/CookuBlack/Lambee-Art> |
| 版权声明 | `Copyright (c) 2026 Cooku Black. All rights reserved.` |
| **项目主指纹** | **`LA-9FA9-2A92-4755-DE14`** |

即使源码被改名、搬移或二次分发，仍可通过以下四层指纹追溯到原作者：

- **源码文件头**：`src/` 与 `installer/` 下全部 215 个 `.cs` / `.xaml` / `.csproj` 文件均带版权声明与逐文件指纹 `Author fingerprint: LA-XXXX-XXXX-XXXX`（算法：`SHA-256("Lambee Art|Cooku Black|CookuBlack|" + 相对路径)` 前 12 位十六进制）；
- **程序集元数据**：`LambeeArt.exe`、`SheepComfy.Core.dll`、插件、安装器与卸载器均写入 `Company` / `Copyright` / `RepositoryUrl` 以及 `AssemblyMetadata`（`Author`、`AuthorUrl`、`RepositoryUrl`、`License`、`CopyrightFingerprint`），Windows 文件属性「详细信息」中同样可见 **Cooku Black** 的版权信息；
- **零宽字符隐形水印**：`CookuBlack|Lambee-Art|2026|Lambee-Art-Source-Available-1.0` 以 `U+200B/U+200C/U+2060` 编码后静态编译进 `SheepComfy.Core.dll` 的字符串堆，并在应用启动时写入资源 `LambeeArt.Provenance`，可用 `WorkFingerprint.DecodeInvisible` 解码；
- **界面与文档**：软件「设置 → 关于」页公开展示作者、许可与主指纹；完整算法、校验脚本与清单见 [`docs/COPYRIGHT-FINGERPRINTS.md`](docs/COPYRIGHT-FINGERPRINTS.md) 与 [`docs/copyright-fingerprints.json`](docs/copyright-fingerprints.json)。

- 感谢 [ComfyUI](https://github.com/comfyanonymous/ComfyUI) 及所有开放权重模型与工作流作者。

<p align="center">
  <img src="docs/images/mascot.png" width="120" alt="羊仔" />
</p>

<p align="center">
  <sub>如果 Lambee Art 对你有帮助，欢迎到 <a href="https://github.com/CookuBlack/Lambee-Art">GitHub 仓库</a> 点一个 ⭐ Star 支持一下小羊仔～<br/>软件内入口：标题栏「GitHub · Star」按钮，或「设置 → 关于」页的「点个 Star」。</sub>
</p>
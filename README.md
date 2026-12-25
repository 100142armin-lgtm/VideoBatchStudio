# VideoBatchStudio V10.1.0

[![Release](https://img.shields.io/github/v/release/100142armin-lgtm/VideoBatchStudio?label=Latest%20Release&color=2563eb)](https://github.com/100142armin-lgtm/VideoBatchStudio/releases/latest)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011%20(x64)-0284c7.svg)
![Runtime](https://img.shields.io/badge/.NET-Framework%204.8%20(x64)-16a34a.svg)
![Security](https://img.shields.io/badge/Security-SHA256%20%7C%20PKCE%20%7C%20ASLR%2FDEP-0f766e.svg)
![License](https://img.shields.io/badge/License-Proprietary%20%2F%20Team%20Edition-64748b.svg)

**VideoBatchStudio** 是一套面向短视频矩阵团队、出海影视制作与内容运营的 64 位 Windows 音视频全流程批量生产系统。软件内置 **12 大核心生产力工作区**（含 Google Sheets / Drive 云端闭环「🤖 智能合成」工作台），采用纯 64 位架构与全链路安全加固，开箱自带完整离线运行环境，支持一键扩展 AI 模型与在线无感自动升级。

---

## ⚡ 团队极速上手指南

软件提供**开箱即用**的完整 64 位便携包，无需配置 Python、FFmpeg 或系统环境变量，解压即可出片。

### 1. 下载与解压
* 前往 **[GitHub Releases 最新版（v10.1.0）](https://github.com/100142armin-lgtm/VideoBatchStudio/releases/latest)** 下载 **`VideoBatchStudio_Portable.zip`**（约 500 MB）。
* **重要**：请将压缩包**完整解压**到本地独立目录（例如 `D:\VideoBatchStudio\` 或桌面文件夹），**切勿在压缩包内直接双击运行**。

### 2. 双击启动
* 直接双击 **`VideoBatchStudio.exe`** 或 **`双击启动软件.bat`**（`Start_VideoBatchStudio.cmd`）。
* 软件主窗口左上角标题为 **`VideoBatchStudio V10.1.0`**；若新电脑缺少微软运行环境（`.NET Framework 4.8` / `VC++` / `WebView2`），安装脚本会自动拉取经微软官方 Authenticode 数字签名校验的安装程序完成就绪。
* **护眼与大字号一键切换**：界面右下角支持一键切换 **`🌙 深色高清 / ☀️ 清爽浅白 / 🌿 护眼豆沙绿`** 三套高对比主题与 **`Aa 标准 / Aa 大字(+15%) / Aa 超大(+30%)`** 三档字号（自动记忆，重启即恢复），并原生开启 Windows 高分屏高清锐化。

### 3. 开箱自带组件（解压即用）
完整便携包已预装并经云端 CI 全量验证通过：
* **FFmpeg 9.1 / FFprobe**：永久官方发行源，负责音视频剪辑、混音、响度标准化（`-14 LUFS`）与字幕烧录。
* **yt-dlp + Node.js**：全网高清直链解析与多平台下载辅助。
* **Edge-TTS 独立运行环境**：内置隔离嵌入式 Python 3.12.10 运行时，免费多语种自然配音。
* **Whisper 离线字幕引擎 + Base 极速模型**：无需独立显卡即可本地离线识别并生成逐词对齐字幕。
* **64 位 WebView2Loader**：与主程序严格对齐 `x64` 架构，支持 9:16 实时有声预览与鼠标拖拽定位。

### 4. 一键扩展 AI 模型 & 在线自动升级
* **按需扩展模型**：点击界面底部 **【组件 / 模型】**（或运行 `Install_Components.cmd`），按需勾选 `Whisper Small / Turbo / Large-v3`、`Whisper NVIDIA 显卡加速` 或 `Chatterbox 本地离线声音克隆`，全程断点续传 + SHA256 防篡改校验。
* **一键无感升级**：后续发布新版时，打开软件点击弹窗中的 **【🚀 立即更新】**（或点击底部 **【🔔 检查更新】**），软件会自动完成 SHA256 校验、静默替换与重启。

---

## 🚀 12 大核心功能工作区全览

| 图标 | 工作区 | 核心能力 |
| :---: | :--- | :--- |
| 🤖 | **智能合成**<br>*(WorkspaceSmartCompose)* | • **Google Sheets + Google Drive 云端全自动闭环**：读取表格文案与云盘素材链接，自动下载、AI 切气口/拼接、烧录字幕、上传成品并自动回填云盘链接与状态<br>• **9:16 有声实时预览舞台**：所见即所得，鼠标直接拖拽调整字幕与水印坐标<br>• **5 维成品质检门禁**：头/前/中/后分段字幕覆盖、标准文案↔音频匹配（兼容葡语重音符号）、音量健康、视频完整性与音画同步校验，不达标自动拦截并支持人工复核放行<br>• **生产-上传异步双流水线**：3 路并发下载 + 30 秒卡顿看门狗 + 上传自动让行下载带宽、极速单遍 Whisper、频道方案一键切换与自动巡检值守 |
| 📝 | **文案成片**<br>*(WorkspaceScriptBatch)* | • 文案一键批量生成竖屏短视频成品<br>• 内嵌 9:16 手机实机播放器，支持快进、音量调节与全屏预审<br>• 动态 GIF 贴纸自由定位、爆款滚动字幕、磨砂卡片与多音轨 BGM 混音 |
| 🔊 | **文字转音**<br>*(WorkspaceTextToSpeech)* | • 批量文案高速配音工作台，支持表格导入与剪贴板粘贴<br>• 集成 Chatterbox 本地克隆、Edge-TTS 与 ElevenLabs 三引擎无缝切换<br>• 内置 5 重语音与字幕自检诊断报告，支持单条试听与快速重跑 |
| 🎙️ | **智能字幕**<br>*(WorkspaceTranscribe)* | • 本地离线 Whisper 神经网络语音识别，支持在线链接直接提取音频转字幕<br>• 覆盖 `Base / Small / Turbo / Large-v3` 全尺寸模型与 NVIDIA CUDA 加速<br>• 自动输出精准 SRT 时间轴并支持多语种双语对照 |
| 📥 | **视频下载**<br>*(WorkspaceDownload)* | • 支持 YouTube / TikTok / Facebook / Instagram / Google Drive 及 `muse.ai` / CDN 直链 MP4 批量解析与 8 线程并发下载<br>• Google Drive 图片原格式无损保留；AV1 / Opus 编码自动极速转码兼容 H.264 + AAC MP4 |
| 📦 | **批量合并**<br>*(WorkspaceMerge)* | • 画面相似度聚类与多文件夹交叉轮巡，尾组防落单自动均衡<br>• 目标总时长严格控制，支持 12 种平滑转场与流拷贝无损合并 |
| ✂️ | **视频拆分**<br>*(WorkspaceSplit)* | • 固定秒数切分或 2～100 等份均匀拆分<br>• 关键帧对齐容差与失败段自动高精度补做 |
| 💧 | **水印处理**<br>*(WorkspaceWatermark)* | • 同时叠加 3 组立体花字水印与 3 组图片/轮播水印库<br>• 24 种入场、退场、扫光与停留特效，完整保留透明 PNG Alpha 通道 |
| 🖼️ | **图片成片**<br>*(WorkspaceImageVideo)* | • 图集批量生成高清短视频，内置杂志三联、四/六/九宫格多屏排版<br>• 自带动态呼吸律动、智能校色美化与柔和转场 |
| ▦ | **视频拼屏**<br>*(WorkspaceSplitScreen)* | • **☁ 谷歌表格批量模式 + ≡ 本机手动模式双栖工作台**：支持 2～5 格拼屏、A-Z 列映射、全区域云盘/直链预下载、1～8 路并发上传进度条与失败一键重传<br>• **自由画中画 + 无暗带接缝羽化**：支持小窗 8 角拖拽缩放、圆角描边、安全区引导、0～80 px 平滑接缝羽化、独立文字/图片水印与工作台可拖拽分栏 |
| 🎬 | **视频剪辑**<br>*(WorkspaceCutEdit)* | • 独立调整镜像翻转、倒放、横屏裁中转 9:16、0.1x～3.0x 变速变调与 0%～300% 音量增益<br>• 全局多音频混音通道与 CRF 17 高画质输出 |
| 🚀 | **导出交付**<br>*(WorkspaceDeliver)* | • 灵活命名规则宏模板与重名防覆盖自动递增<br>• 智能检测无损流直接封装，提升批量交付吞吐率 |

---

## 🎙️ AI 语音引擎矩阵

1. **Chatterbox 本地离线配音与声音克隆（Resemble AI Multilingual）**：
   * 100% 本地离线推理，无端口监听、无媒体上传；导入 6～12 秒清晰参考音频即可克隆音色。
   * 本地声学逐词对齐，支持 NVIDIA GPU（推荐 8GB 显存）与 CPU 回退及空闲显存自动释放。
   * 详见 [docs/Chatterbox_使用说明.md](docs/Chatterbox_使用说明.md) 与 [docs/Chatterbox_组件说明.txt](docs/Chatterbox_组件说明.txt)。
2. **Edge-TTS 免费在线配音**：
   * 预置独立嵌入式 Python 环境，零手动配置，支持数百种微软官方多语种自然音色。
3. **ElevenLabs 商业高保真配音**：
   * 支持多 Key 密钥池自动轮换与额度监测；密钥统一加密隔离存放于当前用户 `%AppData%\VideoBatchStudio\` 目录，避免随程序目录打包外泄。

---

## 🛡️ 全链路安全加固与兼容性（V10.0.4）

* **纯 64 位原生安全编译**：锁定 `PlatformTarget=x64`（`Prefer32Bit=False`），主程序与 `WebView2Loader.dll` 全面开启 `ASLR / DEP(NX) / HighEntropyVA`，遵循 `asInvoker` 最小权限运行，杜绝 32/64 位混载引发的 `0x8007000B` 异常。
* **供应链与组件完整性**：全部 13 项依赖组件统一由 `ComponentManager` 托管，强制官方 HTTPS 源 + 64 位 SHA256 校验（拒绝 HTTP 及非 HTTPS 重定向）；微软运行库执行前强制验证 `Microsoft Corporation` Authenticode 数字签名。
* **自动更新防篡改**：在线静默更新强制校验有效 64 位 SHA256 哈希，解压过程阻断 Zip Slip 路径越界与 Unix 符号链接，并自动跳过用户个人配置与密钥文件。
* **云端授权与注入防护**：Google OAuth 2.0 桌面回环授权采用随机端口 + `state` 防 CSRF + **RFC 7636 PKCE (`S256`)**；Google Sheets 回填内置公式注入转义；`yt-dlp` 调用强制使用 `--` 终止参数解析；WebView2 预览采用纯 Canvas 2D 零 DOM 注入，关闭 DevTools 与 `HostObjects` 并严格校验消息来源。
* **长路径与多语种系统兼容**：原生启用 Windows `longPathAware` 与全链路 UTF-8 编码，突破 260 字符路径限制并兼容海外非中文 Windows 环境。

---

## 📋 近期版本更新记录

| 版本 | 发布日期 | 核心更新内容 |
| :---: | :---: | :--- |
| **V10.1.0** | 2026-12-25 | 重磅接入 1,614+ 款云端动态/滚动字幕与粒子/边框/动画元素库（支持一键同步最新内核）；「视频拼屏」上线谷歌表格批量工作台（2~5 格全预下载、自由画中画圆角描边、无暗带接缝羽化、1~8 路并发上传可视化与失败重传、本机模式同步补齐接缝羽化）；新增 `muse.ai` 等直链 MP4 原生高速下载；全面升级高分屏高清锐化与「深色高清 / 清爽浅白 / 护眼豆沙绿」3 主题 + 3 档大字号永久记忆 |
| **V10.0.4** | 2026-12-05 | 全面统一品牌名称为 `VideoBatchStudio V10.0.4`；完成全链路安全加固（`yt-dlp` 补装强制 SHA256、更新器强制 64 位哈希门禁、ElevenLabs 密钥迁移至 `%AppData%`、Google OAuth 升级 PKCE `S256`、WebView2 禁用 `HostObjects`） |
| **V10.0.3** | 2026-11-24 | 全量锁定 64 位编译目标，彻底解决团队成员安装/检测 WebView2 运行库报 `0x8007000B` 错误；打包脚本新增 64 位 `WebView2Loader.dll` 防回归门禁 |
| **V10.0.2** | 2026-11-23 | FFmpeg 组件切换至永久官方发行版 `GyanD/codexffmpeg 9.1`，彻底解决旧版临时构建链接 404 问题 |
| **V10.0.1** | 2026-11-22 | WebView2 虚拟主机来源校验加固、Google Sheets 公式注入防护与外部链接协议校验 |
| **V10.0.0** | 2026-11-21 | 重磅上线「🤖 智能合成」Google Sheets / Drive 云端闭环工作台、9:16 实时预览、5 维成品质检门禁、生产-上传双流水线与 3 级自动缓存清理 |

---

## 📦 便携包目录结构

```text
VideoBatchStudio/
├── VideoBatchStudio.exe          # 64 位主程序（ASLR / DEP / 长路径支持）
├── VideoBatchStudio.exe.config   # .NET Framework 4.8 与长路径运行配置
├── WebView2Loader.dll            # 64 位 WebView2 原生加载器
├── runtimes/win-x64/native/      # 64 位原生运行库目录
├── 双击启动软件.bat              # 一键快捷启动脚本
├── Start_VideoBatchStudio.cmd    # 命令行启动与环境自检入口
├── Install_Components.cmd        # 组件与 AI 模型安装管理器快捷入口
├── web_preview/                  # 9:16 实时 Canvas 预览舞台资源
├── Setup/                        # 组件清单（components.json）、依赖锁与签名安装脚本
├── ScriptBatch/                  # Edge-TTS / Chatterbox 配音工作脚本
├── fonts/                        # 内置商用开源字幕花字字体库
└── docs/                         # 组件架构与离线配音说明文档
```

---

## 🛠️ 开发者本地构建

### 环境要求
* Windows 10 (1903+) / Windows 11 (64-bit)
* .NET Framework 4.8 Developer Pack 与 .NET 8 / 9 / 10 SDK

### 编译与打包
```powershell
# 编译 64 位 Release 版本
dotnet build VideoBatchStudio.csproj -c Release

# 全自动组装、安装并校验完整便携包
./Setup/Package-Release.ps1 -BuildDirectory bin_out/Release/net48 -OutputDirectory release_assets
```

---

## 📄 版权与开源声明

* 本项目核心业务代码版权所有（VideoBatchStudio Team）。
* 集成的第三方开源组件（FFmpeg、yt-dlp、Node.js、Whisper.cpp、Chatterbox、Microsoft WebView2、OFL 字体等）均遵循各自原始开源许可证，详见 [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt) 与发行包内的 `licenses/` 目录。

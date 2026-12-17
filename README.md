# Lyrx

Lyrx 是一款面向 Windows 和 Android 的双语歌词伴侣。在常用的播放器里放一首歌，Lyrx 会跟随播放进度显示歌词。你可以逐字跟唱、切换译文，也可以选几行歌词做成图片分享。

## 下载与开始使用

| 版本 | 系统要求 | 下载 |
| --- | --- | --- |
| Windows 1.0.1 正式版 | Windows 10 2004 及以上或 Windows 11 · x64 | [便携版 ZIP](https://github.com/S1LenTcg/Lyrx/releases/download/v1.0.1/Lyrx-Windows-x64.zip) |
| Android 1.0.3 正式版 | Android 8.0 及以上 · arm64 | [正式版 APK](https://github.com/S1LenTcg/Lyrx/releases/download/v1.0.0/Lyrx-Android-arm64.apk) |
| Android 1.1.0 Beta 1 · Fix 5 | Android 8.0 及以上 · arm64 | [查看公测说明与下载](https://github.com/S1LenTcg/Lyrx/releases/tag/v1.1.0-beta.1-fix.5) |

**Windows** 用户请完整解压 ZIP，运行 `Lyrx.exe`。**Android** 用户安装 APK 后，请按应用提示开启「通知使用权」，再回到播放器开始播放。[查看所有版本](https://github.com/S1LenTcg/Lyrx/releases)

## Android 公测新功能 · 悬浮歌词

**Fix 5** 修复了网易云音乐切歌后状态栏歌词可能整首消失的问题。智能吸附在切换页面时会平滑移动，减少微信切换标签页、进入朋友圈和快速切换应用时的跳动。

安装 Android 公测版后，打开 **设置 → 悬浮歌词 → 启用悬浮歌词**，按提示允许 Lyrx 显示在其他应用上层。

| 显示模式 | 使用方式 |
| --- | --- |
| **自由悬浮** | 上下拖动歌词调整高度，长按锁定。锁定后可以直接点按歌词下方的页面。 |
| **智能吸附**（实验性） | 跟随页面布局寻找空白，长句随播放滚动。空间变小时先收起译文，再缩小字号，必要时临时使用状态栏歌词。 |
| **状态栏歌词** | 在状态栏下方显示一行歌词。可调位置、字号和逐字高亮颜色，边调边预览。 |

只有智能吸附需要额外开启无障碍服务，用于识别标题栏、搜索框和按钮的位置。自由悬浮和状态栏歌词无需此权限。

> **公测提示**　智能吸附已在 Redmi K70 Ultra 上测试。部分应用启动时暂时无法提供窗口位置，歌词可能短暂隐藏。如果状态栏歌词遮挡页面内容，可在智能吸附设置中关闭「空间不足时使用状态栏歌词」。

[查看 Android 使用指南](android/README.md) · [反馈适配问题](https://github.com/S1LenTcg/Lyrx/issues/new)

## 播放器设置与常见问题

Lyrx 通过系统媒体会话读取曲目和进度。暂停、切歌、跳转等控制取决于播放器开放的能力。使用网页播放器时，Windows 端默认已包含浏览器音频，Android 端可在设置中开启「包含浏览器音频」。两端均支持在设置中通过偏好白名单或固定播放源过滤不需要的媒体应用。

### Android 无法开启通知使用权

在 Android 13 及以上版本，如果安装 APK 后「通知使用权」开关为灰色，请先确认安装包来自可信来源。前往 **系统设置 → 应用 → Lyrx → 右上角 `⋮` → 允许受限设置**，再返回开启通知使用权。

### Windows 无法识别播放器

1. **先检查 Windows 是否收到歌曲信息。** 播放一首歌，看 Windows 的媒体播放卡片能否显示歌名。若播放器设置提供「系统媒体控制」或「SMTC」开关，可以开启后重启播放器再试。QQ 音乐的开关在「设置 → 常规设置 → 通知」。
2. **检查 Lyrx 选中的播放源。** 保持音乐播放，重新打开 Lyrx 的「设置 → 播放与窗口 → 播放源」。如果列表里有目标播放器，可以直接锁定它，或选择「自动检测」并点击「清空限制」。使用网页播放器时，还需检查「包含浏览器音频」。
3. **仍显示「等待播放」时收集日志。** 如果 Windows 的媒体播放卡片已经显示正确的歌名，请按下方的问题反馈说明提供播放器名称和版本、Windows 版本，以及日志中 `[smtc] 会话列表` 和 `[smtc] 选择` 附近的几行。如果 Lyrx 已经显示歌名，请在反馈里注明是找不到歌词，还是歌词进度不对。

#### 网易云桌面版接入指南（BetterNCM 与 InfLink-rs）

如果网易云桌面版播放时没有出现在 Windows 媒体卡片和 Lyrx 的播放源列表里，可以用 InfLink-rs 让它向 Windows 上报歌名和播放进度。

1. **安装 BetterNCM。** 先从系统托盘退出网易云。在 Lyrx 的「设置 → 播放与窗口 → 播放源」中找到「网易云音乐插件」，点击「下载 BetterNCM 安装器」。在发布页的 Assets 下载并运行 `betterncm_installer.exe`，按提示完成安装，再打开网易云。也可以直接打开 [BetterNCM 安装器发布页](https://github.com/std-microblock/BetterNCM-Installer/releases/latest)。
2. **安装 InfLink-rs。** 在同一处点击「安装 InfLink-rs…」，选中 BetterNCM 的 `plugins` 文件夹，默认位置是 `C:\betterncm\plugins\`。如果装过旧版 InfLink（InfinityLink），请先停用旧插件。安装后从系统托盘退出并重新打开网易云。若使用的 Lyrx 版本还没有此入口，可以从 BetterNCM 插件商店安装，或从 [InfLink-rs 发布页](https://github.com/apoint123/inflink-rs/releases/latest) 下载 `InfLink-rs.plugin` 并放入同一目录。
3. **在 Lyrx 验证。** 在网易云播放一首歌，然后打开 Lyrx 的「设置 → 播放与窗口 → 播放源」，选择「锁定：网易云音乐」。切一首歌，确认 Lyrx 显示的歌名也随之更新。

InfLink-rs 作者公布的网易云测试版本为 `3.1.20` 至 `3.1.41`，以及 `2.10.13`。我们也在一台 Windows 电脑上确认了 Lyrx 可以识别网易云 `3.1.43.205627` 搭配 InfLink-rs `3.4.0` 上报的曲目。[插件说明与兼容列表](https://github.com/apoint123/inflink-rs#已测试的网易云音乐版本)

Windows 便携包中的 `integrations/netease/` 目录保存 InfLink-rs 插件、对应源码和许可证，请随 `Lyrx.exe` 一起保留。 [随附插件说明](integrations/netease/README.md)

也可以使用网易云网页版。网页播放时 Windows 若能显示歌名，在 Lyrx 开启「包含浏览器音频」，再从「播放源」选择当前浏览器。

## 功能

- **同步歌词与双语显示** — 支持并行检索网易云音乐、QQ 音乐、酷狗音乐和 LRCLIB，自动优选匹配歌词；歌词带逐字时间轴时可逐字高亮，点击歌词行可跳转播放进度，也支持全局或按曲目记忆的时间偏移微调。译文支持显示歌词源自带翻译，并可选用 MyMemory、DeepL、Google Cloud Translation 或 OpenRouter 在线补充翻译。
- **歌词卡片分享** — 两端均可通过底部工具栏分享按钮、Windows 右键歌词行或 Android 长按歌词行进入选词模式（最多 6 行），支持切换卡片样式、译文显示与背景效果，并可导出 PNG、复制图片或调用系统分享。
- **Windows** — 支持窗口置顶、双击或 `F11` 全屏、自定义歌词字体（`.ttf` / `.otf`）、系统托盘快捷控制，以及手动搜索、编辑和导出 `.lrc` 歌词（关闭主窗口会退出程序）。
- **Android** — 支持手机和平板布局、横竖屏切换、横屏常亮、沉浸式隐藏导航栏、底部音频输出/蓝牙设备显示与音量浮窗，以及重新搜索、通过系统分享发送 LRC 文本（无法打开分享面板时复制到剪贴板）和保存卡片到相册。

### 联网与服务说明

- 查找歌词时，Lyrx 会向启用的歌词源查询歌名、歌手等曲目信息（网易云音乐、QQ 音乐、酷狗音乐通过公开非官方接口获取，可用性受第三方服务影响）。
- 当播放器未通过系统媒体会话提供专辑封面时，Lyrx 会按曲目信息在线检索或拉取对应封面图片。Windows 端识别到浏览器或视频来源时，会优先在线查找封面。
- 当歌词缺少自带译文且开启在线翻译时，需要翻译的歌词会发送到所选翻译服务。**Android 端默认开启 MyMemory 在线翻译，Windows 端默认关闭在线机器翻译**，均可在「设置 → 双语与翻译」中调整。MyMemory 免费且无需 API Key。DeepL、Google Cloud Translation 和 OpenRouter 需要在设置中填入各自的 API Key。

## 开发历程

Lyrx 从 Windows 桌面歌词窗口开始。早期工作的重点是封面取色、双语切换，以及切歌和拖动进度后的歌词同步。后来，Android 端复用了同一套歌词搜索与同步引擎，并加入了平板和横屏布局。歌词卡片分享先在 Android 实现，随后移植到 Windows。

## 从源码构建

- **Windows** — 安装 .NET 8 SDK，在项目根目录运行 `.\build.bat`。默认输出自包含多文件目录到 `dist/`（分发时需保留整个目录）；如需单文件版可运行 `powershell -ExecutionPolicy Bypass -File .\build.ps1 -SingleFile`。首次还原依赖后，也可运行 `.\build-fast.bat` 快速输出到 `dist-fast/`（需本机安装 .NET 8 Desktop Runtime）。运行配置与本地缓存保存在 `%LOCALAPPDATA%\Lyrx\`。
- **Android** — 配置 .NET 10 Android 工作负载、Android SDK 和 JDK，再运行 `.\android\build-android.bat`，默认在 `android/Lyrx.Android/bin/Release/net10.0-android/` 下输出 arm64 APK。详见 [Android 构建文档](android/README.md)。

| 目录 | 用途 |
| --- | --- |
| `src/Lyrx.Windows/` | Windows WPF 界面和媒体会话 |
| `android/Lyrx.Android/` | Android 界面、媒体监听、悬浮歌词和分享 |
| `src/Lyrx.Core/` | 两端共用的歌词搜索、解析、翻译和缓存 |
| `src/Lyrx.Engine/` | 两端共用的播放状态、歌词匹配和同步 |

## 许可证与致谢

Lyrx 源码采用 [Mozilla Public License 2.0](LICENSE)。第三方组件与素材适用各自的许可证。歌词分享卡片中的播放器样式与品牌标识仅作视觉致敬，相关商标归各自权利人所有，Lyrx 与上述平台及各歌词、翻译服务提供商无官方关联。

Lyrx 基于 [Musebase for Windows](https://github.com/countnine/musebase) 的桌面歌词实现继续开发。部分歌词解析与搜索实现经 Musebase 从 [LyricsKit](https://github.com/ddddxxx/LyricsKit) 移植。感谢 [Sleexycg](https://github.com/Sleexycg) 对 Android 端、平板适配和歌词分享的贡献。

## 问题反馈

欢迎在 [GitHub Issues](https://github.com/S1LenTcg/Lyrx/issues) 反馈。请附上 Lyrx 版本（如 Release 标签或安装包文件名）、系统版本、播放器名称和复现步骤。歌词问题可以说明是「识别不到歌曲」「找不到歌词」，还是「歌词进度不对」。

**反馈 Android 悬浮歌词问题时**，请注明手机型号、系统版本、歌词模式和当时打开的应用。如果只有某个页面会出现问题，请描述操作前后歌词的位置变化。

> 反馈示例　我在系统设置首页使用智能吸附。向下滚动后歌词切成单行，回到顶部后仍未恢复译文。

排查识别或同步异常时，可在「设置 → 播放与窗口 → 开发者模式」开启「导出log」并附上日志（Windows 日志位于 `%LOCALAPPDATA%\Lyrx\app.log`，Android 可在设置中直接点击「分享最近日志」）。

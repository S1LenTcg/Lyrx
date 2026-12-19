# Lyrx Android

[返回项目首页](../README.md) · [Android 1.1.0 Beta 1 · Fix 5 公测说明与下载](https://github.com/S1LenTcg/Lyrx/releases/tag/v1.1.0-beta.1-fix.5)

## 第一次使用

1. 打开 Lyrx，点击「去授权」，在系统的「通知使用权」或「通知读取权限」中开启 Lyrx。
2. 在常用播放器里播放一首歌。回到 Lyrx，确认歌名和同步歌词已经显示。
3. 如果安装了 **Android 公测版**，可以继续开启悬浮歌词。仅在 Lyrx 内看歌词时，完成前两步即可。

在 Android 13 及以上版本，如果「通知使用权」开关为灰色，请先确认 APK 来自可信来源，再前往 **系统设置 → 应用 → Lyrx → 右上角 `⋮` → 允许受限设置**，然后返回授权。

## 按需开启权限

| 系统权限 | 何时需要 | 用途 |
| --- | --- | --- |
| 通知使用权 | 同步播放信息 | 获取播放器提供的歌名、歌手和播放进度 |
| 显示在其他应用上层 | 三种悬浮模式 | 离开 Lyrx 后继续显示歌词 |
| 无障碍服务 | 仅智能吸附 | 识别前台页面的控件位置，避开标题、搜索框和按钮 |
| 发送通知 | 需要从通知栏控制悬浮歌词时 | 在通知中关闭悬浮歌词或解锁位置 |

「通知使用权」和「发送通知」是两项不同的权限。只允许发送通知，Lyrx 仍然无法获取播放进度。

智能吸附使用前台页面公开的控件类型、标识和屏幕位置，不读取控件文字或输入内容，也不保存或上传页面数据。你可以在系统无障碍设置中关闭 Lyrx，继续使用自由悬浮或状态栏歌词。

## 悬浮歌词 · Beta 1 · Fix 5

> **测试范围**　在 Redmi K70 Ultra 上使用网易云音乐，测试了微信底部标签切换、朋友圈往返和跨应用切换。部分应用启动时暂时无法提供窗口位置，歌词可能短暂隐藏，重新定位后会恢复。长句滚动已通过离线测试。

在 **设置 → 悬浮歌词** 打开「启用悬浮歌词」。首次开启时，请在系统页面允许 Lyrx 显示在其他应用上层。离开 Lyrx 后，有同步歌词的歌曲会跟随进度和时间偏移设置显示。暂停、熄屏、回到 Lyrx 或没有同步歌词时隐藏。

三种模式共用开关，各自记住外观、译文和横屏隐藏设置。升级前若已使用常规悬浮，自由悬浮和智能吸附会分别继承原来的外观。无框模式用深色描边提升浅底可读性，也可以选择半透明胶囊。

悬浮歌词、状态栏歌词和设置预览均优先使用随应用打包的 Spotify Mix UI。字体未覆盖的字符（如汉字）由 Android 自动选择后备字体。

在系统快捷设置的编辑页添加 **悬浮歌词** 磁贴。点按磁贴开关当前模式，支持长按设置入口的系统可长按磁贴打开 Lyrx 设置切换模式。也可以通过前台通知关闭悬浮歌词。

### 自由悬浮

上下拖动歌词调整高度，长按歌词锁定位置或关闭。锁定后触摸会传给下方应用，展开通知即可解锁。高度和锁定状态会保留。自由悬浮与智能吸附都可以单独调整字号和译文，首次使用独立译文开关前沿用主界面设置。

### 智能吸附

选择 **智能吸附**，阅读权限说明并在系统无障碍设置中启用 Lyrx。歌词优先显示在标题栏下方，也会尝试标题上方的空白区域。触摸会传给下方应用。自由悬浮和状态栏歌词无需无障碍权限。

切换页面时，Lyrx 会等窗口位置稳定后再移动歌词。移动路径上有控件时，歌词会在目标区域内短距离滑入。关闭系统动画后，歌词直接移到新位置。

页面滚动或切换时，Lyrx 会重新检查标题、按钮和列表的位置，按以下顺序选择能放下的样式。空间恢复后自动恢复原有样式，不会改写显示模式、字号或位置。

1. 显示原文和译文。没有译文或关闭「显示译文」时跳过这一步。
2. 仅显示单行原文，必要时缩窄宽度，避开两侧按钮。
3. 临时缩小原文字号和上下间距。
4. 使用已保存的状态栏歌词位置和样式。此时歌词可能覆盖页面内容。在智能吸附设置中关闭 **空间不足时使用状态栏歌词** 即可跳过这一步。此选项默认开启。
5. 仍无法显示时暂时隐藏。无障碍服务断开、前台页面无法定位或识别到受保护页面时直接隐藏。

长句跟随播放进度滚动，两侧渐隐。原文有逐字时间轴时跟随演唱位置，其他原文和译文按整句时长滚动。短句居中。关闭系统动画或缺少有效行时长时，长句用省略号截断。部分应用提供的控件位置不完整，仍可能出现遮挡。

### 状态栏歌词

选择 **状态栏歌词 → 外观、逐字颜色与位置**。默认居中，宽度为可用区域的 75%，字号 12 sp，距离系统状态栏下沿 2 dp。可以调整间距、水平偏移、宽度、字号、不透明度和字重，顶部实时预览。水平偏移受可用宽度限制，需要再向两侧移动时可先减小宽度。此模式会把触摸传给下方应用，不会自动避开其他应用的标题和按钮，横屏默认隐藏。

**逐字高亮** 默认开启。点选六种预设色之一，或展开 **自定义 RGB** 调节红、绿、蓝三个通道，界面显示对应的十六进制色值。颜色自动保存，可一键恢复薄荷绿（#5BFFB3）。点击 **播放原文长句示例** 可预览 6 秒的高亮和滚动。

原文带逐字时间轴时，已唱部分使用选择的颜色。短句保持居中，长句跟随演唱位置滚动，左右边缘渐隐。开启「优先显示译文」后，有译文时显示译文。关闭逐字高亮、原文没有可用时间轴或显示译文时，长句按整行时长滚动。关闭系统动画或缺少时长时用省略号截断。

在荣耀 Play 4T Pro（Android 10）上，如果暂停一段时间后继续播放，歌词需要重新打开 Lyrx 才出现，可在 **系统设置 → 应用 → 应用管理 → Lyrx → 耗电详情 → 启动管理** 中关闭「自动管理」，仅打开「允许后台活动」。这可能增加后台耗电。测试设备在自动管理下出现过进程冻结，手动允许后台活动后，实测恢复播放时歌词能重新出现。

### 网易云播放进度停滞

如果音乐中断但歌词仍在滚动，点封面或歌名，在 **当前歌曲** 右上角点 **打开网易云**，确认播放器状态后再返回。此入口仅在网易云是当前音源时显示，不会自动改变播放进度或修改单曲偏移。

网易云仍报告播放中，且歌词页进度连续到达曲尾至少 10 秒时，Lyrx 会提示「网易云播放进度未更新」。可点 **打开网易云** 查看播放器，再返回 Lyrx。Lyrx 不会自行打开播放器、重播或跳到下一首。暂停、换歌或进度回到曲中后提示会消失。此提示只反映媒体会话进度，无法判断扬声器是否正在出声。

## 取色预览版（本地内测）

试用包名为 `app.lyrx.palette`，桌面名称为「Lyrx 取色预览」。它使用单独的设置、通知监听服务和分享文件地址，能与原版并存。试用时单独为「Lyrx 取色预览 · 播放状态监听」开启通知使用权。只体验歌词页配色无需悬浮窗或无障碍权限。

在「设置 → 显示与沉浸 → 背景配色」点带「新」的「取色预览」色块。切回「跟随封面」即可恢复现有默认算法。分享卡片继续沿用原有取色规则。

开发环境配置好后，在仓库根目录单独构建 arm64 试用包。发布构建不传此属性。

```powershell
dotnet build android/Lyrx.Android -c Release -p:LyrxPalettePreview=true --artifacts-path artifacts/palette-android/v2.4.4
```

## 开发者测试

在仓库根目录执行 `dotnet run --project android/tests/TrackSwitch`，可检查切歌、位置回报延迟、曲尾等待、单曲循环、暂停、拖动、倍速和预览取色任务取消。

[封面取色真机回归](tests/PaletteDevice/README.md) 可在独立测试包中检查 Android 位图解码、预览采样、分享配色和歌词对比度，并与 Windows 的同批样本逐张比较。

在仓库根目录执行 `dotnet run --project android/tests/StatusBarLyrics`，可用 .NET 10 SDK 检查时间轴插值、拖动进度、字符边界、译文回退、滚动范围、设置迁移、智能吸附降级及恢复。测试包含 K70 Ultra 布局样本和 2,000 组模拟页面变化。实际字体排版、动画流畅度和触摸穿透需要在 Android 设备上验证。

## 目录结构

```text
android/
├─ Lyrx.Android.sln                 # Android 独立解决方案（引用 Lyrx.Core 与 Lyrx.Engine）
├─ build-android.ps1                # 自动探测 SDK / JDK 并执行构建或部署
├─ build-android.bat                # Windows 快捷入口
├─ README.md
└─ Lyrx.Android/
   ├─ Lyrx.Android.csproj           # net10.0-android (SupportedOSPlatformVersion 26.0)
   ├─ AndroidManifest.xml
   ├─ LyrxApp.cs                    # Application 入口，装配引擎与设置
   ├─ MainActivity.cs               # 主界面（专辑封面取色、同步滚动歌词、点按跳转、译文/偏移控制）
   ├─ Resources/values/
   │  ├─ strings.xml
   │  └─ styles.xml
   ├─ Services/
   │  ├─ AndroidLog.cs              # Logcat + 应用私有目录日志文件
   │  ├─ AndroidEngineDispatcher.cs # IEngineDispatcher / IEngineTimer (Looper.MainLooper)
   │  ├─ AndroidSecretStore.cs      # ISecretStore (AndroidKeyStore AES-256-GCM)
   │  ├─ AndroidAppSettings.cs      # settings.json 持久化
   │  ├─ MediaListenerService.cs    # NotificationListenerService 声明
   │  └─ AndroidNowPlayingSource.cs # INowPlayingSource (MediaSessionManager + 进度外推 + 传输控制)
   └─ UI/
      └─ LyricsPalette.cs           # 专辑封面 HSL 分桶动态背景取色
```

## 跨平台复用说明

`Lyrx.Android` 直接通过 `ProjectReference` 引用：
- `../src/Lyrx.Core/Lyrx.Core.csproj`（LRC 解析、多源搜索、SQLite 缓存、多引擎翻译）
- `../src/Lyrx.Engine/Lyrx.Engine.csproj`（`LyricsCoordinator` 状态机、广告判定、关键词净化）

Android 端仅重写平台抽象与界面层，无需重新实现歌词搜索、评分过滤、本地缓存或同步状态机。

## 环境准备与构建

### ① 安装 .NET Android 工作负载（首次）

由于安装 workload 需要写入 .NET SDK 目录（`C:\Program Files\dotnet`），请以 **管理员身份** 打开 PowerShell 或命令提示符执行：

```powershell
dotnet workload install android
```

### ② Android SDK 与 JDK

构建脚本 [`build-android.ps1`](./build-android.ps1) 会自动按优先级探测：
- Android SDK：`$env:ANDROID_HOME` → `$env:ANDROID_SDK_ROOT` → `D:\IDE\Android\plugin` → `%LOCALAPPDATA%\Android\Sdk`
- JDK：`$env:JAVA_HOME` → `D:\IDE\Android\Android Studio\jbr`

### ③ 构建与真机部署

```cmd
:: 默认构建 Release 包
android\build-android.bat

:: 构建 Debug 包（按需）
android\build-android.bat -Configuration Debug

:: 构建并直接安装 Release 包到已连接 ADB 的设备 / 模拟器
android\build-android.bat -Install
```

# Windows 歌词窗口检查

在项目根目录用 .NET 8 SDK 和 Windows PowerShell 运行。检查程序使用临时的 MSBuild 入口，单独编译同一套 WPF 窗口代码。测试目录中的可执行文件只用于检查，请勿作为应用分发。

```powershell
$rules = (Resolve-Path tests/WindowsLyrics/WindowChecks.targets).Path
dotnet publish src/Lyrx.Windows -c Release -r win-x64 --self-contained true --artifacts-path ./artifacts/window-check -o ./artifacts/window-check/preview "-p:CustomAfterMicrosoftCommonTargets=$rules"
if ($LASTEXITCODE -eq 0) { & ./artifacts/window-check/preview/Lyrx.exe }
```

程序使用内存中的示例歌词和专辑封面，不连接播放器。它在 WPF 布局树中检查 9 组窗口尺寸、单语和双语、末行换行、底栏显隐和快速重入、关闭自动隐藏以及分享选词。PNG 截图写到测试程序旁边。实际系统窗口切换、鼠标捕获、触控、多屏和真实播放仍需交互验收。

还会验证后台图片解码、取消、过期封面回写、无图回退和 20 次快速切换。可把本地封面文件路径逐个作为检查程序的参数，生成使用示例歌词的 `cover-01.png` 等预览。批量评估方法见 [PaletteChecks](../PaletteChecks/README.md)。

仅验证设置窗口可运行 `./artifacts/window-check/preview/Lyrx.exe --settings-only`，可在参数后附一张本地封面图片。检查程序使用内存配置与模拟回调，输出六张 `settings-*.png`。不写入用户设置，不安装插件，不向翻译服务发送请求。

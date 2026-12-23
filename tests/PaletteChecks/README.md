# Windows 封面取色回归

在 Windows 上使用 .NET 8 SDK。从仓库根目录运行以下命令即可检查 13 张合成封面和缺图分支，无需播放器、网络图片或个人曲库。

```powershell
dotnet run -c Release --project tests/PaletteChecks
```

可选的本地样本库包含一个 manifest.json 和对应图片。程序只读本地文件，按 SHA-256 核对样本。以下命令在已有目录写入新报告，目标文件存在时会拒绝覆盖。

```powershell
dotnet run -c Release --project tests/PaletteChecks -- artifacts/palette-review artifacts/palette-review/check-new.json
```

清单顶层包含整数 `total_samples` 和数组 `samples`。每项包含唯一的字符串 `id`、相对清单目录的 `cover_file` 和文件的十六进制 `cover_sha256`。不需要曲名、播放历史或外部链接。真实封面、清单和报告保留在本机。

批量检查还将同一组采样像素交给 Android 的 `ReadingPalettePreview` 后台任务，逐张核对背景色与待唱行颜色。报告的 `androidSamePixelsPassed` 只统计相同输入的结果，Android 平台的图片解码、缩放和界面显示要另外做真机验证。

检查项包括重复取色、BGRA 与 ARGB 输入一致性、白字对比度 ≥ 5.5、待唱行对比度 ≥ 4.5。另用 6 种鲜艳纯色检查最终背景的色相、饱和度、相对亮度和待唱行配色。

报告中 full 代表原图直采，live 代表 Windows 生产解码路径。最长边超过 1024 像素时会限制解码尺寸，两者允许存在差异。ms 只计单次核心取色，不含解码、缩放、绘制和队列等待。

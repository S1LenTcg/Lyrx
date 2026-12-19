# Android 封面取色真机回归

在已配置 .NET 10 Android 工作负载的仓库根目录执行。使用一台已解锁的 arm64 USB 设备。独立测试包 `app.lyrx.palettetest` 在前台运行，无需通知使用权，不启动播放器。安装前确认同名包没有其他用途。

```powershell
$dir = 'artifacts/palette-android/device-bench'
dotnet build android/tests/PaletteDevice -c Release --artifacts-path $dir
adb -d install -t --no-streaming "$dir/bin/PaletteDevice/release/app.lyrx.palettetest-Signed.apk"
adb -d shell am instrument -w app.lyrx.palettetest/.Checks | Tee-Object "$dir/instrument.txt"
adb -d uninstall app.lyrx.palettetest
```

默认包含 13 张合成 PNG，另测缺图、透明条纹和超长竖图。检查最后的 `PASS 13 covers`，仅凭 adb 退出码无法判断测试成功。测试使用 Android 位图解码，检查预览配色、对比度、中性回退及旧版分享取色入口。耗时包括预览采样和后台取色，不包括文件解码、界面动画和等待播放器的时间。

若有本地样本，构建时追加 `"-p:PaletteSampleDirectory=$PWD/artifacts/palette-review/covers"`。该目录只放与 [Windows 评估](../../../tests/PaletteChecks/README.md) 相同的 `S编号_分类.jpg`。样本会打进临时 APK，仅限本地使用。212 张真实封面加 13 张合成图应显示 `PASS 225 covers`。Windows 评估输出保存为 `$dir/windows.json` 后，可按样本 ID 比较两端结果。

```powershell
$rows = ./android/tests/PaletteDevice/Compare-Palette.ps1 "$dir/instrument.txt" "$dir/windows.json"
$rows | Export-Csv "$dir/comparison.csv" -NoTypeInformation
$rows | Where-Object deltaRGB -GE 60 | Sort-Object deltaRGB -Descending
```

`deltaRGB` 是背景色 R、G、B 三个通道绝对差之和，仅用来筛选需要人工复核的封面。此测试不能替代真实播放器的切歌、主题持久化及分享卡片检查。

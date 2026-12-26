# Lyrx 项目长期规则

## Android 开发与模拟器

以下规则适用于本项目及其子目录的所有 Android 开发、构建与测试任务。

1. **只使用 D 盘。** 运行 Android 工具前设置并核对以下路径。禁止向 C 盘下载或创建 Android SDK、系统镜像、AVD 或缓存。Android 用户目录、模拟器配置、临时文件、Gradle 及其他构建缓存也必须落在 D 盘。路径异常时先排查，禁止回退到 C 盘。保留 C 盘原有指向 D 盘的 NTFS 链接，不解除、不重建、不另建副本。

   | 环境变量 | 固定路径 |
   | --- | --- |
   | `ANDROID_HOME` | `D:\Android\Sdk` |
   | `ANDROID_SDK_ROOT` | `D:\Android\Sdk` |
   | `ANDROID_AVD_HOME` | `D:\Android\.android\avd` |
   | `ANDROID_USER_HOME`、`ANDROID_EMULATOR_HOME` | `D:\Android\.android` |

2. **同一时间只允许一台模拟器。** 每次启动前同时检查 `emulator`、`qemu-system-x86_64-headless`、`qemu-system-x86_64` 等进程和 `D:\Android\Sdk\platform-tools\adb.exe devices -l`。已有可用实例就直接复用。发现启动中、离线或未识别的进程时先核实状态，不能仅凭 ADB 列表为空再次启动。优先用一台 AVD 完成整轮测试。确需切换时先确认上一台已完全退出。

3. **本轮启动的实例必须关闭。** 启动时记录 AVD 名称、序列号和进程 ID。在验证完成后或结束当前轮次前主动执行 `adb -s <序列号> emu kill`，包括失败、中断和提前结束的情况。优先在 `finally` 中收尾，再检查设备列表与进程。若未退出，核对身份后仅结束本轮对应的 `emulator`、`qemu-system-x86_64-headless` 等进程，再次确认退出。不得遗留无界面模拟器，不得误关用户原有实例。

4. **保留 AVD。** 关闭实例不删除虚拟设备。尽量复用现有 AVD，避免为单次任务占用多个 AVD。确定某个测试 AVD 不再需要时，先提醒用户并说明名称、路径、占用与影响，按工作区清理规则确认后再删除。

5. **默认使用可见窗口测试。** 启动 Android 模拟器时正常显示窗口，测试期间保持可见，方便用户实时观察操作和效果。除非用户明确要求无窗口测试，否则不使用 `-no-window`，不隐藏或主动最小化模拟器窗口。已有可用实例时优先复用并显示其窗口。若现有实例无窗口且无法直接显示，优先使用可用的实时投屏方式，不并行启动第二台模拟器。测试结束后仍按第 3 条关闭本轮启动的实例。

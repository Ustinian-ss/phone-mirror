# phone-mirror · 手机投屏

把安卓手机画面 + 声音投到 Windows 电脑的**单文件小工具**：一个 exe，双击出一个中文面板，改 IP、连无线、开投屏全在一个界面上。

底层用的是官方 [scrcpy](https://github.com/Genymobile/scrcpy) 5.0.1（Android 16 实测可用），exe 里已经把 scrcpy + adb 运行时打包进去了，**不依赖任何外部环境**。

![界面](docs/screenshot.png)

## 功能

| 分组 | 操作 | 说明 |
|---|---|---|
| ① 设备列表 | 刷新设备 / 读取手机 IP | 同时列出 USB 和无线设备，选中一台再操作 |
| ② 无线连接 | 无线连接 / 断开无线 | 填 IP 一键 `adb connect`，默认补 `:5555` |
| | 配对（首次用） | 填「无线调试 → 使用配对码配对」里的端口 + 配对码 |
| | USB 一键开启无线 | 插着 USB 时一键 `adb tcpip 5555`，之后可拔线 |
| ③ 投屏 | 分辨率 / 码率 / 声音开关 | 720 / 1080 / 1440 / 原生，4M / 8M / 16M |
| | ▶ 开始投屏 / ■ 停止 | 拉起 scrcpy 窗口，日志实时打在下面 |

## 快速开始

到 [Releases](https://github.com/Ustinian-ss/phone-mirror/releases) 下载 `PhoneMirror.exe`（约 11 MB），双击运行。

首次运行会把内置运行时解压到 `%LOCALAPPDATA%\PhoneMirror\runtime-<hash>\`，之后秒开。

### 首次连接手机（两种方式，任选）

**方式 A：插 USB（最省事）**
1. 手机 → 设置 → 关于手机 → 连点「版本号」7 次，打开开发者选项
2. 开发者选项 → 打开「USB 调试」，插数据线，手机上点「允许」
3. 面板里点「刷新设备」→ 选中那台设备 → 点「USB 一键开启无线」
4. 点「读取手机 IP」→ 点「无线连接」→ 成功后可以拔线

**方式 B：纯无线配对（Android 11+）**
1. 开发者选项 → 打开「无线调试」
2. 点「使用配对码配对设备」，把显示的 **IP:端口** 和 **6 位配对码** 填进面板
3. 点「配对（首次用）」，成功后点「无线连接」
   > 注意：配对端口和连接端口不是一个，面板「设备 IP」填的是无线调试主界面那个 IP（端口默认 5555）

### 日常使用

手机和电脑连同一个 Wi-Fi，开「无线调试」→ 面板「读取手机 IP」→「无线连接」→「开始投屏」。
手机重启或换网络后无线 adb 会掉，重复这两步即可。

## 命令行（排障用）

```powershell
PhoneMirror.exe --selftest     # 自检：解压运行时、列设备，结果写到 exe 同目录的 selftest.txt
```

## 从源码构建

```powershell
# 需要 vendor\scrcpy\ 下放一份 scrcpy 的 Windows 包（scrcpy.exe + adb.exe + *.dll + scrcpy-server）
pwsh -File build.ps1
```

构建流程：`Compress-Archive` 把 `vendor\scrcpy\*` 压成 `build\payload.zip` → `csc` 以 `/resource:payload.zip,payload.zip` 编译成单文件 `dist\PhoneMirror.exe`。
程序启动时按 payload 的 SHA256 前缀解压到 `%LOCALAPPDATA%\PhoneMirror\runtime-<hash>`，所以换了 scrcpy 版本会自动重新解压，不会用到旧的。

编译只用系统自带的 .NET Framework 4 的 `csc.exe`，**不需要装 SDK**，源码是 C# 5 语法。

## 目录结构

```
phone-mirror/
├─ src/PhoneMirror.cs      # 全部源码（WinForms 面板 + 运行时解压 + adb/scrcpy 调用）
├─ build.ps1               # 一键构建单文件 exe
├─ vendor/scrcpy/          # 内置的 scrcpy 5.0.1 运行时（被压进 exe）
├─ dist/使用说明.txt        # 给最终用户看的简版说明（exe 由构建脚本生成并发布到 Releases，不入库）
└─ docs/screenshot.png
```

## 故障排查

| 现象 | 处理 |
|---|---|
| 设备列表空的 | 插好线并点手机上的「允许 USB 调试」；或先做无线连接 |
| 列表里设备是 `offline` / `unauthorized` | 手机上重新点「允许」，或在开发者选项里「撤销 USB 调试授权」后重插 |
| 无线连接失败 | 确认手机和电脑同一网段；面板「读取手机 IP」再试；手机锁屏也会导致 connect 失败 |
| 没声音 | 面板勾选「声音传到电脑」；部分 App 禁止被采集音频（Android 的播放捕获限制） |
| 画面卡 | 码率降到 4M，分辨率降到 720；无线不稳就插 USB |
| 想清理 | 删掉 `%LOCALAPPDATA%\PhoneMirror` 即可，注册表无残留 |

## 已验证 / 未验证

已验证：
- 单文件 exe 自检通过（解压运行时、`adb devices` 正常返回设备）
- 面板在 1080p 屏正常渲染，设备列表正确显示无线设备
- 同参数的 scrcpy 5.0.1 命令实测可用：`-e`/`-d` 两种选设备方式退出码 0，录制文件里 Opus 音轨 + H.264 视频轨都在

未验证：
- 没有对面板按钮做自动化点击测试（GUI 逻辑是 adb/scrcpy 命令的薄封装，命令本身已验证）
- 声音是否真的从电脑喇叭出声，需要人耳确认

## 许可

本项目 MIT，见 [LICENSE](LICENSE)；内置的 scrcpy 为 Apache-2.0，许可证见 `vendor/scrcpy/LICENSE.txt`。

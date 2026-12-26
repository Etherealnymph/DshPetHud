# DshPetHud

[安装包 1.1.4](release/DshPetHud-1.1.4.msi) · [便携版](release/DshPetHud-1.1.4.zip) · [校验文件](release/SHA256SUMS.txt)

在 Windows 桌宠旁显示本机 DSH 的对话数、工作中的回合与任务，以及等待处理的提问和审批。可以配合 [DeepSeek 大肥鱼桌宠](https://github.com/RYANFFY/deepseek-dafeiyu-pet) 使用。

DshPetHud is a Windows companion for DeepSeek Harness. It displays session, task and pending request counts beside a desktop pet. Actions stay in DSH.

## 安装与使用

需要 Windows、.NET Framework 4.8、Node.js 24 或更高版本，以及已安装的 DSH 和桌宠。下载中心提供文件大小和 SHA-256 校验值。当前版本未使用 Windows 代码签名证书。

- **安装版**　打开 `DshPetHud-1.1.4.msi`，安装到当前用户的程序目录，从开始菜单启动「DshPetHud」。可从 Windows「已安装的应用」卸载。
- **便携版**　完整解压 `DshPetHud-1.1.4.zip` 到可写文件夹，运行 `PetHud.exe`。升级前保留旧的 `config.json`。请保留同目录的 `bridge` 文件夹。
- 两种包都默认关闭开机自启。退出前可在「连接」中取消手动开启的启动项。安装包不创建计划任务。

1.1.4 于 2026-12-26 更新。在「设置」中点击「检查更新」。程序先验证[发布清单](release/update.json)的签名，再核对安装包大小和 SHA-256。确认更新后，请从托盘退出桌宠助手。安装版打开 MSI 向导，便携版只替换程序和已有的桥接组件，两者都保留个人配置。版本号和更新日期可在「设置 → 外观」中查看。设置窗口右上角的作者按钮会在默认浏览器打开 [Etherealnymph 主页](https://etherealnymph.github.io/web-projects/index.html)。

首次启动会打开设置，以后双击托盘图标进入设置。点击「保存并应用」保留选项。

| 页面 | 功能 |
| --- | --- |
| 连接 | 选择桌宠可执行文件所在的目录，必要时补充窗口标题关键词。可指定 DSH 启动脚本，并手动重新检测窗口。 |
| 位置 | 选择气泡在上方还是下方，调整锚点、偏移、缩放和快捷按钮。可用「测试气泡」预览。 |
| 外观 | 支持跟随系统、日间、夜间主题和三档字号。紧凑、标准、宽屏控制下次打开的设置窗口大小。 |

快捷按钮在 DSH 已运行时打开网页，未运行时使用已配置的启动脚本。审批和回答在 DSH 页面完成。桌宠消失 15 秒后，气泡会退出。源码中的随桌宠启动脚本为独立可选工具。

## 数据与排查

- 桥接脚本读取 `%DSH_HOME%\sessions`，默认目录是 `%USERPROFILE%\.dsh\sessions`。日志支持 JSONL 和逐帧追加的 Zstandard。只统计本机工作区，包括子代理会话。
- 桌面模式通过子进程标准输出推送计数与连接状态，不开 HTTP 监听端口。文件变化时只刷新对应的会话，并定期复核目录。提问在 12 小时后过期，审批在 2 小时后过期。
- 安装版配置位于 `%LOCALAPPDATA%\DshPetHud\config.json`，便携版优先读取程序目录的可写配置。缓存和日志可能保留本地路径，请勿公开上传。修改 `dshPort` 后重启，默认端口为 3080。
- 数据没有更新时，检查 Node.js 版本、日志目录与「连接」页的提示。`node bridge/bridge.js --summary --once` 只打印汇总。单独执行 `node bridge/bridge.js` 会提供本地 HTTP 接口，详细模式可能包含会话内容。

## 构建与验证

在 Windows 项目根目录执行以下命令。打包需要 WiX Toolset 3.14，可通过 `-WixBin` 传入工具目录。

```powershell
.\src\build.bat
node --test bridge/bridge.test.js
.\src\package.ps1
```

构建脚本把多尺寸透明图标写入 EXE。发布脚本只收录运行必需的三个文件，便携版另带空白配置，输出在 `bin`。默认执行 MSI ICE 校验，只有在构建环境缺少校验服务时，才可显式传入 `-SkipIce` 跳过该步骤。

测试使用临时生成的会话，覆盖增量读取、同大小和增长型改写、过期、并发、缓存重启、摘要隐私与正常退出。

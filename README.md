# DSH 桌宠气泡（DshPetHud）

<p align="center">
  <strong>A live DeepSeek Harness status bubble for your desktop pet.</strong><br>
  <em>Read-only, lightweight, and built to survive desktop-pet updates.</em>
</p>

> **中文**：DshPetHud 把 DeepSeek Harness 的会话、运行中任务与待回答状态变成桌宠旁边的实时气泡，让你一眼知道是否需要回到网页处理。  
> **English**: DshPetHud turns DeepSeek Harness session, task and pending-question state into a live bubble beside your desktop pet, so you know when attention is needed.

## 亮点 Highlights

- **只读桥接 / Read-only bridge**：增量读取本地日志，不修改 DSH 或桌宠文件。
- **跟随桌宠 / Follows the pet**：按文件夹识别窗口，支持重启、换 exe 名称和窗口位置变化。
- **低占用 / Lightweight**：Node 无第三方依赖桥接 + C# 分层窗口，静态时几乎不重绘。
- **可操作提醒 / Actionable status**：点击气泡即可把 DSH 网页切到前台。

## English

DshPetHud is a Windows companion for DeepSeek Harness (DSH). A dependency-free Node bridge incrementally decodes local session logs and exposes a local JSON state endpoint; a tiny C# layered window renders the status next to the selected desktop pet. Unknown events are ignored, malformed sessions are isolated, and cached state keeps cold starts useful.

把 **DeepSeek Harness（dsh 网页版）** 的实时状态，画成一个小气泡，挂在**桌面宠物的脑门上**。

- 气泡是独立覆盖层：**不改、不注入、不读**桌宠的任何文件，桌宠升级/换皮/换 exe 名字都不影响。
- 数据只从 DSH 的会话日志里读，不干扰 DSH 本身，也不需要改 DSH 配置。
- 桌宠左边还有一个**小圆按钮**：在设置中配置启动脚本后，DSH 没开时点它即可拉起服务；已经开着时点它把网页切到前台。
- 小工具**跟着桌宠走**：桌宠关了 15 秒它就退出；桌宠再开，看门狗会在一分钟内把它拉回来。
- 配合[RYANFFY/deepseek-dafeiyu-pet: 🐋 DeepSeek 大肥鱼桌宠 · Windows 独立桌面宠物：会散步、查天气，并盯着你的 DeepSeek 余额——余额 / 今日已用 / 峰谷时段 / 每轮消耗统计；拖拽吸附、左吸附翻面、Q弹音效、数字滚动、自定义形象、应用联动。DeepSeek Harness(DSH) 同款小鲸鱼余额挂件的桌宠版，MIT 开源](https://github.com/RYANFFY/deepseek-dafeiyu-pet)使用

```
                      (◕‿◕)
                        △   ← 尾巴尖落在脚下（朝上）
        ╭───────────────┴──────────────╮
        │ ● 对话 48  ● 进行 1  ● 待答 1   │  ← 常驻：对话数 / 进行中 / 待你处理
        │      ╭ 切到 DSH 网页去回答 → ╮ │  ← 只有“有待回答”时才多出这一行按钮
        ╰──────────────────────────────╯
```

**任何时候点一下气泡**，都会把 DSH 网页窗口叫到前台（最小化会还原），你直接在网页里点选项/填空即可。
气泡本身不展开长内容，只提醒你“该过去了”。点击是全局有效的，不需要气泡处于“待答”状态。

---

## 一、快速开始

1. 双击桌面上的 **`DSH 桌宠气泡`** 快捷方式（等价于 `启动桌宠气泡.bat` / `PetHud.exe`）。
   - 托盘出现一个气泡小图标；第一次运行会自动弹出设置窗口。
2. 在设置里 **① 桌宠文件夹** 点「浏览…」，选中桌宠所在目录，例如
   `D:\Apps\Deepseek-Pet`。
   - 正常情况下下一行就会显示「已找到：大肥鱼桌宠（395×551 @ 2166,783）」。
3. 用 **② 气泡位置** 的四个滑块微调：
   - **放在脚下**：勾上就是“气泡在脚下、尾巴朝上”（默认）；取消就是“气泡在头顶、尾巴朝下”；
   - **垂直**：尾巴尖落在桌宠哪个高度（放下方时默认 96%，即脚底；放上方时建议 36%）；
   - **左右 / 上下**：微调像素偏移；
   - **大小**：整块气泡缩放。
   拖动时气泡会实时跟着变，满意后点「保存并应用」。
4. 想确认效果，点 **「测试气泡」**，会用假数据演示一遍"有待回答"的两行状态（8 秒）。

> 提示：设置窗口右上角关闭 = 收进托盘；托盘图标双击可以再打开设置。
> 托盘右键菜单还有：显示/隐藏气泡、重新检测桌宠窗口、打开配置文件夹、开机自启、退出。

---

## 二、气泡上显示什么

| 位置 | 含义 | 数据来源 |
| --- | --- | --- |
| ● 对话 N | 一共有多少个会话（侧边栏里的对话数量） | `$DSH_HOME/sessions/` 下的会话目录 |
| ● 进行 N | 正在跑的回合 + 后台任务（子代理 / 长时间命令） | `turn/start`、`job/registered` 未闭合的 |
| ● 待答 N | 等着你回一句的东西：提问 + 权限审批 | `ask_user_question` 没有结果 / `approval/asked` 没有裁决 |
| 第二行 | 蓝色按钮「切到 DSH 网页去回答 / 去授权」，点一下跳到网页 | 同上 |

- **有待回答时**气泡边框变成蓝色呼吸光晕，并多出一行蓝色按钮「切到 DSH 网页去回答」；回答完立刻收回一行。
- 配色是深色玻璃 + 蓝色系（对话浅蓝、进行青色、待答亮蓝），没有黄色块。
- DSH 网页服务没开（端口 3080 连不上）时，右下角会多一个淡淡的「离线」，数字仍然显示（读的是磁盘日志）。
- 什么都不做时气泡保持静态，只有内容/位置变化才重绘，CPU 占用可以忽略。

---

## 三、它是怎么做的（以及为什么不容易被更新搞坏）

### 1. 数据侧：只读 DSH 的会话日志

DSH 把每个会话实时追加写到：

```
%USERPROFILE%\.dsh\sessions\<工作区>\<session-id>\session.v4.jsonl.zstd
```

`bridge/bridge.js`（Node，无第三方依赖）做四件事：

1. 扫描目录，统计会话数；
2. 按 **zstd 帧** 增量解码：只读文件新增的字节，不重复解析历史（首次冷启动约几秒，之后毫秒级）；
3. 把事件折叠成状态：回合开合、任务注册/结束、提问/回答、审批/裁决、会话标题；
4. 起一个 `http://127.0.0.1:<随机端口>/state` 的本地接口，把 JSON 交给覆盖层。

**应对 DSH 更新的设计**

- 只依赖「目录约定 + 事件 type 白名单」，**未知事件静默忽略**，新版本加事件不会让工具崩溃；
- 日志版本不是 4 也照常尝试解析，只在状态里标记 `health`；
- 单条日志解不开只影响那一个会话，并计入 `decodeErrors`（不会整体失效）；
- 状态解析结果落盘缓存（`%LOCALAPPDATA%\DshPetHud\bridge-cache.json`），重启秒开；
- 如果将来 DSH 把日志格式整个换掉：只要改 `bridge.js` 里的 `applyEvent()` 一个函数，覆盖层和 UI 都不用动。

### 启动按钮（桌宠左侧的小圆钮）

| 状态 | 图标 | 点一下 |
| --- | --- | --- |
| DSH 没在跑 | 蓝色 ▶ | 等同于**双击** `deepseek-harness.bat`（ShellExecute），等它把服务拉起来（60 秒内再点无效，也不会重复启动） |
| DSH 已经在跑 | 蓝色 ↗ | 把 DSH 网页窗口切到前台 |
| 浏览器最小化了 | — | 会自动还原再切前台 |

**位置/大小**在设置页 ③「启动按钮」里调，拖动即时生效：

| 控件 | 作用 | 默认 |
| --- | --- | --- |
| 上下 | 按钮中心落在桌宠窗口高度的百分比 | 62% |
| 左右 | 在默认位置基础上左右平移多少像素 | 0 px |
| 大小 | 按钮直径缩放 | 100% |
| 放在桌宠右边 | 勾上就从左边换到右边 | 不勾（左侧） |

判断“DSH 在不在跑”用的是**进程 + 端口双重判断**：只要还有 `node ... bin.js web` 的进程，就算在线（哪怕端口被换成别的），不会再重复启动。

启动就是**一次性**的：点一下 = 双击 bat，绝不自动重试（DSH 冷启动要十几秒，抢跑会让第二个实例写 `cordis.yml` 失败报 `EPERM`）。
刚点完 15 秒内的重复点击会被忽略；超过 15 秒还没看到 DSH 进程，可以再点一次。

> 如果启动失败报 `EPERM ... cordis.yml`：那是**旧实例还没退干净**，它的配置文件还占着，新的 `dsh web` 写不进去。等旧的控制台窗口关掉（或任务管理器里结束残留的 node）再点一次就好。

启动脚本路径写在 `config.json` 的 `dshLauncher` 里，换机器/换路径改这一项就行；
不想要这个按钮就把 `showButton` 改成 `false`。

### 2. 显示侧：独立的分层窗口 + 按“文件夹”认人

`PetHud.exe`（C# / .NET Framework 4.x，单文件 50KB，无需安装）用 `UpdateLayeredWindow` 画一块
**逐像素透明、置顶、鼠标穿透** 的气泡，每 60ms 读一次桌宠窗口的位置并跟随。

**应对桌宠更新的设计**

| 可能的变化 | 应对方式 |
| --- | --- |
| 换个 exe 名字 / 版本号 | 认的是「进程可执行文件在不在你选的那个文件夹里」，不认文件名 |
| 窗口尺寸/立绘比例变了 | 锚点是**窗口宽高的比例**（默认 50% / 57%），不是绝对坐标；偏了用滑块几秒调好 |
| 完全换了个窗口实现（Electron/Tauri…） | 仍然靠"进程 exe 在所选目录"来认；再不行就在设置里填「窗口标题包含」兜底 |
| 桌宠重启 / 换了 PID | 每 800ms 重新检测，窗口一出现气泡就回来 |
| 桌宠把自己顶到最前挡住气泡 | 每 60ms 把气泡重新压到置顶层（已实测能压住） |
| 桌宠升级后布局全变 | 打开设置 → 拖动「垂直」滑块 → 保存，30 秒内重新校准，不用改代码 |

配置保存在 `%LOCALAPPDATA%\DshPetHud\config.json`；如果那个目录不可写（绿色版放 U 盘等），会自动写到程序目录。

---

## 四、常见问题

**Q：设置里一直显示「未找到桌宠窗口」**
1. 确认桌宠已经启动；
2. 确认「桌宠文件夹」选的是**桌宠 exe 所在的那一层**（不是它的上级目录）；
3. 还不行就在「窗口标题包含」里填标题的一部分（例如 `大肥鱼`），点「保存并应用」。

**Q：气泡位置不对 / 挡住脸了**
调「垂直」滑块即可。尾巴尖会落在你指定的高度，气泡主体在它上方。

**Q：气泡被别的窗口挡住**
它是置顶窗口，正常会一直在最前；如果某些全屏游戏/全屏视频强制置顶，气泡会被压住（游戏里本来也不需要看）。

**Q：数字不更新**
- 看设置底部的「数据源」：`已连接 127.0.0.1:xxxxx · 日志 v4 · N 个会话文件 · ok` 才是正常；
- `health=degraded` 说明有个别会话日志解析失败（不影响其它会话）；
- 程序目录下的 `hud.log` 有启动、找窗口、桥连接的记录，排查时先看它。

**Q：不想要开机自启**
设置里取消「开机自启」，或删掉注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下的 `DshPetHud`。

---

## 五、目录结构

```
DshPetHud/
├─ 启动桌宠气泡.bat      ← 双击启动
├─ 退出桌宠气泡.bat
├─ PetHud.exe            ← 覆盖层 + 设置界面（C#，已编译）
├─ bridge/
│  └─ bridge.js          ← 读 DSH 会话日志，吐 /state（Node，无依赖）
├─ src/                  ← 源码，改完双击 build.bat 重新编译
│  ├─ Program.cs         托盘 / 主循环 / 窗口跟随
│  ├─ BubbleForm.cs      气泡绘制（分层窗口、圆角、尾巴、两行布局）
│  ├─ SettingsForm.cs    设置界面
│  ├─ Core.cs            配置、状态模型、bridge 子进程管理、日志
│  ├─ Native.cs          Win32 封装 + 桌宠窗口识别
│  ├─ Json.cs            极简 JSON
│  └─ build.bat          用系统自带 csc 编译
├─ hud.log               ← 运行日志（自动生成）
└─ README.md
```

### 自己改代码后重新编译

双击 `src\build.bat`（用 Windows 自带的 .NET Framework csc，不需要装 Visual Studio / dotnet SDK）。

### 端口/路径说明

- bridge 端口是**随机**的，由 `PetHud.exe` 启动时读取子进程输出获得，不会和别的程序抢端口；
- DSH 网页端口默认 3080；如果你改过，在 `config.json` 里改 `dshPort`；
- 想手动看数据：`node bridge/bridge.js --dump`（人类可读摘要）或 `--once`（原始 JSON）。

---

## 六、已知边界

- 只显示**本机** `%DSH_HOME%`（默认 `~/.dsh`）下的会话；远程/容器里的 DSH 读不到。
- 「对话数」统计的是所有工作区的会话总数（含子代理会话）。
- 待回答的提问保留 12 小时、审批保留 2 小时，超时就不再占用气泡（历史遗留的不会再冒出来）。
- 覆盖层不做点击交互（鼠标穿透）——回答还是在 DSH 网页里点，气泡只负责提醒你"该过去了"。
- 桌宠关掉 15 秒后小工具退出；桌宠再启动时，计划任务 `DshPetHud-Watchdog` 会在一分钟内把它重新拉起来。
  这个任务用 `wscript.exe //B watchdog.vbs` 静默运行，**不会闪 cmd 窗口**（`随桌宠启动-安装.bat` 安装 / `随桌宠启动-取消.bat` 取消）。
- 配置只有一个文件：如果程序目录里有 `config.json` 就用它（便携模式），否则用 `%LOCALAPPDATA%\DshPetHud\config.json`；读写永远是同一个文件。

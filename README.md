# Yostar Launcher

**简体中文** · [日本語](docs/README.ja.md) · [English](docs/README.en.md)

一款面向 Windows 11 的**非官方**日服 PC 游戏整合启动器。在一个窗口中管理《明日方舟》《蔚蓝档案》《星塔旅人》《雀魂》和《蓝色星原：旅谣》的日服客户端，支持浏览官方公告、下载与更新游戏、管理日本 Yostar ID，并在本机永久归档抽卡记录。

[下载发布包](https://github.com/AnitsuriW/YostarLauncher/releases) · [核心特性](#核心特性) · [快速安装](#快速安装) · [抽卡记录](#抽卡记录) · [更新与备份](#更新与备份) · [从源码构建](#从源码构建) · [协议与免责声明](#开源协议与免责声明)

> [!IMPORTANT]
> **非官方第三方项目声明**：本项目为玩家个人开发的**非官方**开源整合启动器，与株式会社 Yostar（Yostar, Inc.）、上海悠星网络科技有限公司及各游戏的开发商与版权方（Hypergryph / Studio Montagne、NEXON Games、Cat Food Studio、Manjuu 等）无任何隶属、合作、授权或背书关系。请勿就本启动器的问题联系官方客服。

![Yostar Launcher 主界面，左侧切换游戏，右侧显示星塔旅人的公告与启动按钮](docs/images/Preview-zh.png)

## 核心特性

- **五合一客户端管理**：在单个无边框深色窗口内切换日服客户端，查看各游戏专属排版的官方公告与轮播图；支持自动获取最新版官方启动器（实时解析 `latest.yml` + SHA-512 校验 + 断点续传）、游戏专属风格操作按钮与深色安装路径弹窗（自动附带游戏目录名并实时检测可用空间）、悬浮进度卡片（实时速率、体积与剩余时间，超长标题平滑滚动），并在 **设置 → 游戏管理** 中提供安全的一键卸载游戏与官方启动器。
- **原生 Yostar ID 面板**：仅在首次验证时使用内置 WebView2（Google 登录可调用系统默认浏览器完成授权，免重复输入账号），角色信息、设备移除与引继码复制/重新发行均由原生深色 WPF 界面完成。
- **本地永久抽卡记录与深色抽卡分析**：
  - **明日方舟**：无感增量同步并永久保存在本机，突破官网仅保留最近 90 天的限制，下架限定卡池仍可随时翻阅。
  - **星塔旅人 / 蓝色星原：旅遥**：纯只读屏幕 OCR 识别（**零模拟点击、零内存读取**），支持翻页实时监测、截图批量拖入及 JSON 导入导出。
  - **专属深色抽卡分析**：三款游戏均支持一键切换至「抽卡分析」看板，基于本地存档实时计算欧非评级、平均出货抽数、各游戏真实保底/软保底概率、十连多金与各卡池详情彩色进度条，并按需缓存角色/秘纹/干员头像。
- **三语自动适配**：根据 Windows 系统语言自动切换**简体中文 / 日本語 / English** 界面，按语言自动加载官方多语言启动按钮（星塔旅人简中/英、明日方舟英、雀魂英，缺失时回退日文原版）；英文界面优先使用日文字体渲染日文内容，并在抽卡记录中分别提供 `日本語 / 中文`（中文界面）与 `日本語 / English`（英文界面）切换与在线词典更新。
- **安全自动更新**：对接 GitHub Releases，弹窗展示版本变更与 Release Notes，强制校验 `SHA256SUMS.txt` 哈希后自动替换升级并完整保留本地个人数据。

## 快速安装

环境要求：**Windows 11 x64**，以及系统自带的 **.NET Framework 4.x**、**Microsoft Edge WebView2 Runtime** 和 **PowerShell**（Windows PowerShell 5.1 或 PowerShell 7）。**Python 3**（及 Logo 自动识别所需的 OpenCV / NumPy）为可选环境——若未检测到，程序会自动从官方源下载便携版 Python 3.12 与最小化 `opencv-python-headless` / `numpy` 依赖（均经 SHA-256 校验）并解压至 `runtime/python/`，不修改系统环境、注册表或 PATH。

### 1. 解压并打开启动器

1. 前往 [GitHub Releases](https://github.com/AnitsuriW/YostarLauncher/releases)，在 **Assets** 中下载 `YostarLauncher-v<版本号>.zip`，解压到可写的 `YostarLauncher` 文件夹。
   > 若下载的是 GitHub 自动生成的 `Source code` 源码包，请改按[从源码构建](#从源码构建)步骤操作。
2. 保留随包的 DLL 和子目录，双击 **Yostar Launcher.exe**。即使电脑上没有官方启动器，也可以直接打开。选择游戏，点击右下角的 **下载启动器**，等待安装包通过 SHA-512 校验后按提示安装。
3. 将官方启动器与 `YostarLauncher` 放在**同一父目录**下。已有官方启动器可直接使用，请保留其目录。以《明日方舟》为例。

```text
D:\YostarGames\
├── YostarLauncher\
│   └── Yostar Launcher.exe
└── Arknights_JP_Gamelauncher\
    └── Arknights_JP_Gamelauncher.exe
```

| 游戏 | 日服名称 | 官方启动器目录 | 抽卡记录方式 |
| --- | --- | --- | --- |
| 明日方舟 | アークナイツ | `Arknights_JP_Gamelauncher` | Yostar ID 中心同步 + 本地永久归档 |
| 蔚蓝档案 | ブルーアーカイブ | `BlueArchive_JP_Gamelauncher` | — |
| 星塔旅人 | ステラソラ | `StellaSora_JP_Gamelauncher` | 游戏窗口只读 OCR / 截图导入 |
| 雀魂 | 雀魂 -じゃんたま- | `MajSoul_JP_Gamelauncher` | — |
| 蓝色星原：旅遥 | アズールプロミリア | `AZUPRO_JP_Gamelauncher` | 游戏窗口只读 OCR / 截图导入 |

### 2. 等待初始化并安装游戏

首次识别到安装完成的官方启动器时，程序会自动运行随包的 `scripts/setup.ps1 -UseBundledLauncher`，生成本机的 `runtime/` 和 `providers/`。若系统未安装 Python 3（或仅有微软商店空占位），会自动从 python.org 下载并校验便携版 Python 3.12 放入 `runtime/python/`（无需管理员权限，也不改动系统 PATH）。

如果初始化文件缺失，点击弹窗中的 **GitHub 链接**或**下载并运行**，程序会从与当前版本对应的仓库提交下载缺失文件，通过 SHA-256 校验后再执行。取消后可点击**安装**重试。

- 若要下载新游戏，点击**安装**，确认游戏目录和可用空间。悬停可查看下载速度和剩余时间，点击可暂停或继续。
- 若已有游戏，点击左下角四格菜单 → **选择游戏目录**，选中同时包含游戏主程序与 `game-launcher-config.json` 的文件夹。

如果移动过目录，需要手动重新生成组件，请先退出启动器，再在 `YostarLauncher` 目录打开 PowerShell 并运行以下命令。

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\setup.ps1 -UseBundledLauncher
```

## Yostar ID 与充值

点击右上角 **登录**，在 [日本 Yostar ID 通行证中心](https://account.yostar.co.jp/) 完成邮箱验证码与人机验证。登录成功后点击右上角昵称 → **个人中心**，即可查看左侧当前选中游戏的 UID、角色昵称、等级、服务器或雀魂段位。

- **Google 账号登录**：在登录页点击 Google 图标会自动调用**系统默认浏览器**打开官方授权页（直接复用浏览器已登录的 Google 账号）。页面显示「認証完了」后，在浏览器地址栏按 `Ctrl+L` → `Ctrl+C` 复制完整回调链接，回到启动器点击 **读取剪贴板并完成登录** 即可；也可随时点 **改用内置窗口登录**。请勿向他人泄露回调链接。
- **设备与引继码管理**：支持按游戏查看登录设备并移除旧设备，或直接查看、复制及 **重新发行** 引继码。所有敏感操作均通过启动器原生确认框核对游戏与 UID，**引继码重新发行后旧码立即失效**。
- **退出登录**：仅清除本启动器独立的 WebView2 会话，已保存在本机的抽卡记录、游戏客户端及外部浏览器的登录状态均不受影响。
- **充值中心**：点击右上角充值按钮将在系统默认浏览器中独立打开 [日本 Yostar 支付中心](https://payment.yostar.co.jp/)；已收录至网页版充值中心的**蔚蓝档案**、**星塔旅人**、**蓝色星原：旅遥**会直接跳转至各自专属充值页，未收录的**明日方舟**与**雀魂**继续打开支付中心首页。付款前请核对网页显示的账号与角色。

## 抽卡记录

### 明日方舟

选择 **明日方舟 → 昵称 → 个人中心 → 抽卡记录**。打开页面即展示最新第 1 页，并在后台温和限速增量同步其余卡池，按游戏 UID 独立保存至 `data/gacha/Arknights_JP/<UID>.json`（每页最多 10 条，时间为日本标准时间 JST）。

- **永久保留过期历史**：根据[日服官方 FAQ](https://www.arknights.jp/contact-1-hint)，Yostar ID 中心仅保留最近约 **90 天**的抽卡记录。建议每月打开一次抽卡记录页留出数秒同步时间；已归档的记录与已下架限定卡池在超出官网保留期后仍可完整连续查看。
- **防覆盖与容灾恢复**：每次写入自动维护 `.bak` 备份并在主存档异常时自动恢复；支持检测外部导入并无损合并，官网保留期内的旧记录还会自动补全 `charId / poolId / type / at` 原始字段。

### 星塔旅人与蓝色星原：旅遥

1. 确保已在 Windows **设置 → 时间和语言 → 语言和区域** 中安装 **日语（日本語）** 语言包的基础 OCR 功能。
2. 选择对应游戏，从 **个人中心 → 抽卡记录** 进入（按游戏 UID 存档），或未登录时从左下角菜单打开 **抽卡记录**（保存在该游戏的 `local.json`）。
   > **提示**：两个入口分别对应独立存档文件。若发现记录为空，请确认是否使用了与上次相同的入口。
3. 点击 **开始监测**，在游戏内打开「ガチャ履歴」（蓝色星原：旅遥为「提供確率 → 履歴」）并**手动逐页翻看**。启动器仅做只读窗口截图识别，绝不向游戏发送任何点击或按键指令；每采完一页会有轻提示音，若翻页过快提示漏页，翻回对应页码即可自动补齐（右侧喇叭按钮可静音）。
4. 也支持 **抓取当前页**、直接将多张游戏截图拖入面板批量识别，以及 **导入 JSON / 导出 JSON**（兼容本启动器备份与 StellaDB / ssgacha 格式）。执行 **清空** 前建议先导出备份。

### 抽卡分析

明日方舟、星塔旅人与蓝色星原：旅遥的抽卡记录页右上角均提供 **抽卡分析** 入口（中/日/英三语均可用），直接基于本地已有存档内存实时计算，不生成额外格式文件：

- **总览看板**：展示综合欧非评级、总抽数与最高星出率、平均/最欧/最非抽数、各游戏对应保底水位与下一抽实时概率（明日方舟 51+ 软保底、星塔旅人 UP 双轨保底与当期 120 抽特殊招募进度、蓝色星原：旅遥 71/61 软高保底及限定不歪），以及十连多金、一发入魂与各星级分布标签。
- **各卡池详情**：按卡池倒序展示每次最高星出货的彩色抽数条、十连多金高亮容器、星塔 UP/歪标签、可选「显示五星 / 显示四星」与「详细 / 紧凑」视图切换，并按需从公开图源缓存头像至 `data/images/`（离线自动回退首字徽章）。星塔旅人同期双池交错抽卡时保留按连续时段分段的时间线卡片，当期 `X/120` 进度按同一期次正确合并统计并排除超过 30 天的历史复刻。

### 名称切换与词典更新

- **简体中文**界面提供 `日本語 / 中文` 切换（三款游戏均支持），并提供 **更新对照表** / **更新词典** 按钮在线拉取最新译名（更新前自动保留 `.bak` 备份；蓝色星原：旅遥更新词典时同步更新角色/限定灵波头像索引）。
- **English** 界面提供 **`日本語 / English`** 切换：明日方舟与星塔旅人内置官方英文词典并支持在线更新；**蓝色星原：旅遥**国际服尚未发行，不收录非官方英译，英文模式下自动置灰禁用切换并保留日文原名。
- **日本語** 界面固定展示日文原名，不显示译名切换按钮；星塔旅人与蓝色星原：旅遥历史列表上方的单行文字统计条仅在简体中文界面显示（独立 **ガチャ分析** 页面在三语界面均完整可用）。
- 星塔旅人与蓝色星原：旅遥词典查询支持全半角括号/标点归一与空 `id` 反查兜底，先抽卡后更新词典时旧记录无需重采即可自动翻译并匹配头像。

| 游戏 | 本地词典文件 | 在线更新数据源 |
| --- | --- | --- |
| 明日方舟 | [dicts/arknights-i18n.json](dicts/arknights-i18n.json) | [AK-Dataknights](https://github.com/MusicOnline/AK-Dataknights) · [ArknightsGamedata](https://github.com/ArknightsAssets/ArknightsGamedata) |
| 星塔旅人 | [dicts/stella-i18n.json](dicts/stella-i18n.json) | [StellaSoraData](https://github.com/Hiro420/StellaSoraData) |
| 蓝色星原：旅遥 | [dicts/azupro-i18n.json](dicts/azupro-i18n.json) | [AzurPromiliaData](https://github.com/X-Zero-L/AzurPromiliaData) |

词典更新需连接 `raw.githubusercontent.com`；网络不可用时继续使用本地词典，尚未收录译名的条目保留日文原名。

## 更新与备份

| 更新对象 | 操作方式 |
| --- | --- |
| **Yostar Launcher** | 联网启动时自动按周期检查（发现新版主动弹出 Release Notes 更新窗）；也可在 **设置 → 关于 → 检查更新** 手动触发 |
| **游戏客户端** | 按 `F5` 或在 **设置 → 游戏管理** 中点击 **检查更新** |
| **官方原版启动器** | 未安装时在 **设置 → 游戏管理** 中点击 **下载启动器** 自动拉取官方 `latest.yml` 最新版（SHA-512 校验）；已安装时点击 **打开原版更新** 由官方启动器完成升级 |

- **安全卸载**：**设置 → 游戏管理** 中提供 **卸载游戏**（多重安全路径校验 + 红色二次确认，仅删除游戏本体并保留 Yostar Launcher 内的抽卡记录、账号会话与设置）与 **卸载启动器**（调用官方自带卸载程序并在完成后自动清理 `providers/` 同步组件，不影响游戏本体）。

- **安全自更新**：点击 **立即更新** 前请先完成或暂停正在进行的游戏下载。启动器仅允许从 GitHub 官方域名下载更新包，强制核验 `SHA256SUMS.txt` 的 SHA-256 哈希，自动将上一版主程序备份至 `work/update/backup/`，替换完成后自动重启，并完整保留 `data/`、`providers/` 与 `runtime/`。
- **发行商变更与停服兼容**：启动器会同步 [`config/sunset.json`](config/sunset.json) 中的退场时间表；当某款游戏到达预设的移交或停服时间后，下次启动将自动从侧栏无感隐藏。
- **迁移与备份**：更换电脑或手动重装前，请退出启动器并备份整个 `data/` 文件夹。迁移到新环境后，将 `data/` 放回 `YostarLauncher` 目录并重新执行一次初始化脚本即可。

| 路径 | 保存内容 |
| --- | --- |
| `data/settings.json` | 游戏安装路径、Logo 显示模式与启动器偏好设置 |
| `data/gacha/` | `Arknights_JP`、`StellaSora_JP`、`AZUPRO_JP` 本地抽卡历史存档与 `.bak` 备份 |
| `%LOCALAPPDATA%\YostarLauncher\YostarID-JP` | 当前系统用户的 WebView2 官网会话数据 |

> [!CAUTION]
> 向他人分享本工具时请仅分发官方 Release 压缩包。**切勿上传或分享个人的 `data/` 目录、`%LOCALAPPDATA%\YostarLauncher` 目录、引继码、邮箱验证码、Google 授权回调链接，或包含会话 Cookie 的 `.har` 抓包文件。**

## 界面语言与快捷键

启动器默认跟随 Windows 系统显示语言自动切换，也可通过启动参数 `--lang=zh`、`--lang=ja`、`--lang=en`（或环境变量 `YOSTAR_LANG`）临时指定语言，例如：

```powershell
& ".\Yostar Launcher.exe" --lang=zh
```

| 快捷键 | 功能 |
| --- | --- |
| `Ctrl+1` ～ `Ctrl+5` | 按左侧边栏顺序快速切换游戏 |
| `F5` | 刷新当前游戏的官方公告、轮播图并检查客户端版本 |
| `F8` | 临时切换各游戏专属公告字体与系统默认字体 |
| `F11` | 切换沉浸模式（隐藏侧栏与顶底控件欣赏壁纸） |
| `Esc` | 返回上一级、关闭当前面板/弹窗或退出沉浸模式 |

<details>
<summary>游戏 Logo 自动识别与专属公告字体</summary>

在 **设置 → 游戏 Logo** 中可按游戏单独选择 **自动识别**、**始终显示 Logo** 或 **仅使用官方背景**。如需启用本地 OpenCV SIFT 自动识别（仅在背景左上角不含游戏标志时叠加透明 PNG），可执行：

```powershell
python -m pip install opencv-python-headless
```

未安装 OpenCV 或识别置信度不足时会自动保留原图；若活动背景本身已带标题导致双重叠加，可将该游戏设为 **仅使用官方背景**。

![五款游戏的公告栏目、标题和日期字体对比](docs/images/NewsPreview.png)

| 游戏 | 栏目字体 | 标题字体 | 日期字体 |
| --- | --- | --- | --- |
| 明日方舟 | Source Han Sans JP Bold | Source Han Sans JP Medium | Bender |
| 蔚蓝档案 | 默认 | Noto Sans JP | Noto Sans JP |
| 星塔旅人 | 默认 | 默认 | Outfit Medium |
| 雀魂 | FOT-Greco Std | FOT-Greco Std | FTT-KswGokubutokaisho |
| 蓝色星原：旅遥 | Yu Gothic | Yu Gothic | Yu Gothic |

鼠标悬停在公告栏右上角「查看全部公告」箭头按钮上可查看当前生效字体。源码构建环境下如需重新采集官网字体，退出启动器后运行 `scripts\refresh-fonts.cmd`。

</details>

## 从源码构建

1. 将本仓库克隆或解压为 `YostarLauncher`，按[快速安装](#快速安装)说明与日服官方启动器目录并列放置。
2. 确保系统已安装 `Yu Gothic` 字体及 `%WINDIR%\Fonts\NotoSansJP-VF.ttf`。
3. 在项目根目录打开 PowerShell，安装构建依赖并执行初始化构建：

```powershell
python -m pip install fonttools brotli opencv-python-headless
powershell -ExecutionPolicy Bypass -File .\scripts\setup.ps1
```

首次构建会采集官网公告字体并在需要时从 NuGet 下载校验 [WebView2 SDK 1.0.3179.45](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3179.45)，最终在项目根目录生成 `Yostar Launcher.exe`。二次分发构建产物前，请自行确认相关字体与素材的使用许可。

### 分支与贡献规范

- `main` 为稳定发布分支（承载正式版 Release 与在线配置文件）。
- `dev` 为日常开发集成分支。**提交 Pull Request 时，请基于 `dev` 分支开发并将目标分支（base）指向 `dev`。**

<details>
<summary>目录结构、自动化测试与发布打包</summary>

```text
YostarLauncher/
├── assets/          # 窗口图标、品牌标识与各游戏启动按钮/透明 Logo 素材
├── config/          # 游戏元数据 (games.json)、社媒图标、干员键名映射与退场时间表 (sunset.json)
├── dicts/           # 明日方舟、星塔旅人、蓝色星原：旅遥中/日/英名称对照词典
├── docs/            # 多语言 README、本地使用说明与界面预览图
├── scripts/         # 环境初始化 (setup.ps1)、编译构建 (build.ps1) 与发布打包 (package.ps1)
├── src/             # C# 源码（app / account / gacha）与 WPF XAML 界面（ui）
└── tests/           # 离线模拟账号中心测试与单元验证套件
```

在已完成初始化的目录中运行离线单元与模拟官网测试（无需登录真实账号）：

```powershell
.\scripts\compile.ps1 -Target "$PWD\YostarLauncher.test.exe" -TestYostarId
$test = Start-Process .\YostarLauncher.test.exe -WindowStyle Hidden -Wait -PassThru
Get-Content .\work\yostar-id-tests\result.txt
if ($test.ExitCode) { throw 'Yostar ID test failed' }
Remove-Item .\YostarLauncher.test.exe -Force
```

运行三语界面自检与发布打包：

```powershell
.\scripts\build.ps1 -Verify
.\scripts\package.ps1
```

`package.ps1` 会在 `work/release/` 下生成 `YostarLauncher-v<version>.zip` 与 `SHA256SUMS.txt`（自动排除 `data/`、`providers/`、`runtime/` 与 `work/`），发布 GitHub Release 时请同时上传这两个文件。

</details>

## 开源协议与免责声明

- **开源协议**：本仓库的原创源代码、构建脚本与界面定义采用 **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)** 开源（Copyright (C) 2026 AnitsuriW and contributors），并根据 GPL-3.0 第 7 条附带针对 Microsoft Edge WebView2 SDK 与系统运行库的链接豁免条款；第三方数据仓库致谢、WebView2 分发说明及官方游戏资产排除范围详见 **[THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)**。
- **非官方性质**：`Yostar Launcher` 是由社区玩家独立编写的第三方**非官方**工具，旨在为同时游玩多款日服客户端的桌面端玩家提供便利，与株式会社 Yostar（Yostar, Inc.）、上海悠星网络科技有限公司及各关联游戏开发商、发行商与版权方不存在任何官方关联、商业合作或授权关系。
- **知识产权归属**：本项目中涉及的游戏名称、角色名称、图标、背景图像、启动按钮及官网字体等全部知识产权均归各自原权利人所有，**不纳入 GPL-3.0 开源授权范围**。
- **合规与安全边界**：本启动器不修改、不破解任何游戏客户端程序或内存数据，不拦截或篡改游戏通信协议，也不向游戏窗口注入任何模拟按键或鼠标点击。账号验证均在用户本机的独立 WebView2 环境或系统浏览器中直接与官方站点交互，所有配置与抽卡存档仅保存在用户本地磁盘，不包含任何遥测上报行为。使用本软件所产生的任何风险由使用者自行承担。

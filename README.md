# Yostar Launcher

Windows 11 个人版 · 1.2.5

在一个窗口中管理明日方舟、蔚蓝档案、星塔旅人、雀魂和蓝色星原的日服客户端。支持查看公告、检查版本、下载游戏和断点续传。

![蔚蓝档案界面](docs/images/Preview.png)

## 目录结构

```text
YostarLauncher/
├── assets/          # 应用图标、品牌图与五款游戏内置资源
├── config/          # 游戏配置、社媒入口与干员键名映射
├── dicts/           # 抽卡记录中日文对照词典（运行期在线更新保留 .bak）
├── docs/            # 使用说明与预览截图
├── scripts/         # 安装、构建、字体封装、运行时整理与 Logo 工具
├── src/             # 启动器 C# 源码（app / account / gacha）与 XAML 界面（ui）
└── tests/           # 离线自动化与单元验证测试
```

## 日本 Yostar ID 和充值中心

1. 点击右上角「ログイン」，再点侧栏中的「ログイン」。两个按钮的无障碍名称都是「登录 Yostar ID」。在启动器内的 [日本 Yostar ID 中心](https://account.yostar.co.jp/) 完成邮箱和人机验证；**选择 Google 账号登录时，启动器会自动调用系统默认浏览器打开官方 `/google` 授权页，在系统浏览器授权出现「認証完了」后复制地址栏链接（`Ctrl+L` → `Ctrl+C`），回到启动器点击「读取剪贴板并完成登录」（或手动粘贴提交），也支持随时一键切换为内置窗口直接登录**。读到昵称后面板自动收起。如果已显示个人资料但面板仍开着，点「已完成验证」重试。
2. 点昵称 →「个人中心」查看左侧选中游戏的 UID、角色名、等级、服务器或雀魂的三麻和四麻段位。面板打开时也可点左侧游戏图标或按 Ctrl + 1 至 5 换游戏，角色、设备和引继码面板会跟随切换。没有关联角色时，管理入口不可用。
3. 「デバイス管理」按最近登录时间列出设备，使用账号中心的 PC、Web、iOS 和 Android 图标。点「削除」在原生 WPF 确认框内核对游戏、UID、设备型号和登录时间，确认后直接调用官网接口删除并自动刷新设备列表。
4. 「引継ぎコード管理」读取当前游戏的 SDK UID（`ゲームユーザーID`）和引继码，可直接点「コピーする」按官网格式复制，或点「再発行」在原生确认框内确认后直接再发行并即时更新。旧码在再发行后立即失效。
5. 选择「アークナイツ」，点昵称 →「个人中心」→「抽卡记录（ガチャ履歴 / Gacha History）」。右上角可切换[账号中心](https://account.yostar.co.jp/game-info?game=ark&tab=gacha)提供的卡池（以及曾保存过的已过期限定卡池）。打开卡池后第 1 页即时展示，并在后台温和限速静默增量同步并保留 `.bak` 备份（按 UID 存储在 `data/gacha/Arknights_JP/`），命中已有记录锚点即停，超出官网 3–6 个月保留期后历史记录依然完整连续；每页最多 10 条，按官网顺序显示干员、星级、卡池名和日本时间。退出登录不清除已保存的抽卡历史。中文与英文界面提供「日本語 / 中文」切换及「更新对照表」按钮，日文界面固定显示日文原名。
6. 选择「ステラソラ」或「アズールプロミリア」，可在个人中心点「抽卡记录」，或未登录时直接点左下角菜单 →「抽卡记录」。支持实时监测 `StellaSora.exe` / `AzurPromiliaJP.exe` 游戏窗口（纯只读截屏、零模拟输入；在游戏内打开「ガチャ履歴」或「提供確率 → 履歴」逐页翻看即自动识别、跳过展开的下拉菜单、按页号精确重叠去重入库，并提供每页采集轻提示音、漏页提醒、状态栏闪烁与静音开关），也可单页抓取、批量导入/拖入游戏截图、清空当前卡池或导入/导出 JSON 备份（兼容本启动器备份与 StellaDB / ssgacha JSON）。界面根据 Windows 系统语言自动切换为简体中文、日文或英文（可用 `--lang=zh|ja|en` 参数覆盖）：中文与英文版支持「日本語 / 中文」名称切换及「更新词典」（分别从 [StellaSoraData](https://github.com/Hiro420/StellaSoraData) / [AzurPromiliaData](https://github.com/X-Zero-L/AzurPromiliaData) 在线更新并保留 `.bak` 备份），日文版省略切名与更新按钮，且日文版与英文版不显示保底/抽数统计分析栏。记录按账号分别保存在 `data/gacha/StellaSora_JP/` 与 `data/gacha/AZUPRO_JP/`。
7. 换号时点昵称 →「退出登录」，清除本启动器专用的 WebView2 会话。游戏、外部浏览器和其他设备的会话不受影响。再次启动时点「ログイン」重新核验，能否复用会话由官网决定。

「ガチャ記録」右上角的「干员名」默认选中「日本語」。选「中文」可在当前页切换干员名，悬停查看日文原名。切换时不会请求官网，卡池和页码保持不变。启动器会记住上次选择。

中文名来自启动器同级目录下的 [dicts/character-i18n-new.json](dicts/character-i18n-new.json)（星塔旅人与蓝色星原分别为 [dicts/stella-i18n.json](dicts/stella-i18n.json) 与 [dicts/azupro-i18n.json](dicts/azupro-i18n.json)）。点语言开关旁的「更新对照表」可手动联网更新，完成后当前页立即生效。右侧圆形刷新按钮会重新读取本地表和当前卡池记录。未收录或有歧义的名称保留日文。

更新器读取 [AK-Dataknights 跟踪的版本](https://github.com/MusicOnline/AK-Dataknights/blob/main/data/.game-data-sha)，从同一版 [ArknightsGamedata](https://github.com/ArknightsAssets/ArknightsGamedata) 下载中日服干员和职业切换数据。它只请求公开文件，不发送账号和抽卡记录。现有键名保持不变，新条目用游戏 ID 生成键名。日服暂无对应名称的条目写入 `jp: null`，后续更新时补齐。

对照表内容有变化并通过校验时，启动器会保留上一版 `dicts/character-i18n-new.json.bak` 并替换原表。下载或校验失败时继续使用本地表。更新需要访问 `raw.githubusercontent.com`。

「ガチャ記録」显示「一時リスト」时，启动器暂时无法获取官网卡池列表。此时保留现有选项，首次加载为空时提供 7 个已知卡池名称。临时列表可能包含已过期的卡池，点右上角刷新可重新获取。每个卡池的抽卡记录都由官网实时返回，单个卡池加载失败时仍可切换。

只有登录验证会显示内嵌网页（选择 Google 登录时会按官网 `/google` 授权方式呼起系统默认浏览器完成授权，复制「認証完了」地址栏回传即可登录，也可切换为内置窗口登录）。「削除」、「再発行」、退出登录与清空卡池等确认或提示操作均在启动器统一样式的深色 WPF 弹窗内完成，不会弹出老式系统确认框；「削除」和「再発行」期间会暂时锁定游戏切换，确认后在当前已验证的同源会话内直接提交请求并刷新结果。

「充值中心」通过默认浏览器独立打开 [Yostar 充值网站](https://payment.yostar.co.jp/)。启动器没有接入跨站免登录。请以网页实际显示的账号为准，必要时重新验证。

原生 WPF 面板按需调用账号中心网页使用的同源接口：角色、设备与引继码查询来自 `/api/user/detail`、`/api/user/game-list`、`/api/device`、`/api/transcode` 和 `/api/transcode/detail`；设备删除和引继码再发行分别调用 `POST /api/device/delete` 和 `POST /api/transcode/gen`；仅打开「ガチャ記録」时才查询 `/api/game/gacha-types` 和 `/api/game/gachas`，并在本地 `data/gacha/Arknights_JP/` 做无感增量归档（资料、设备与引继码仅在内存中使用，不写入本地文件也不导入 HAR）。WebView2 按官网规则将网页数据保存在当前 Windows 用户的 `%LOCALAPPDATA%\YostarLauncher\YostarID-JP` 中。请勿上传该目录或包含验证码、会话信息和引继码的网络记录。

构建使用 Windows 11 x64、Microsoft Edge WebView2 运行时和 [WebView2 SDK 1.0.3179.45](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3179.45)。首次编译会从 NuGet 下载并校验所需文件。请保留主程序旁的 `Microsoft.Web.WebView2.Core.dll`、`Microsoft.Web.WebView2.Wpf.dll`、`WebView2Loader.dll`，以及 `assets`、`config`、`dicts`、`src` 和 `scripts` 目录。

## 1.2.5 发布包

从 [GitHub Releases](https://github.com/AnitsuriW/YostarLauncher/releases) 下载附件 YostarLauncher.zip。退出旧版后解压，升级时保留 data 目录。将 YostarLauncher 放在五个原版 *_JP_Gamelauncher 目录旁边，并保留这些目录。

发布包已包含主程序和公告字体。首次使用、迁移目录或更新联网组件时，在 YostarLauncher 目录打开 PowerShell 7，使用 Python 3 运行以下命令。第一条用于自动识别游戏 Logo，可选。

```powershell
python -m pip install opencv-python-headless
.\scripts\setup.ps1 -UseBundledLauncher
```

完成后双击「Yostar Launcher.exe」。右上角齿轮打开居中设置面板，向下滚动可管理当前游戏、查看同步时间和检查更新。「关于」显示个人版版本号。启动器会根据 Windows 系统语言自动呈现全中文、全日文或全英文界面（测试或强制切换可传入 `--lang=zh` / `--lang=ja` / `--lang=en`）。

## 游戏 Logo

在设置中按游戏选择「自动识别」「始终显示 Logo」或「仅使用官方背景」。自动模式只检查背景左上角。检测到已有标志或结果不确定时保留原图，缺少标志时叠加透明 PNG。强制显示可能与背景自带的标志重叠。

识别使用本地 Python、OpenCV 和 SIFT，按背景内容、参考图和算法版本缓存到 `data/logos/matches`。缺少依赖时保留原图，手动模式仍可用。将鼠标停在游戏 Logo 选项上可查看自动判断结果。

五款游戏均内置透明 Logo，图片及来源见各游戏目录的 logo.png 和 logo-source.json。启动器不会额外联网获取 Logo。

蓝色星原使用日服原版启动器默认背景中的蓝白标题。运行 `python scripts/logos/logo_sources.py --inspect AZUPRO_JP` 可从本地 app.asar 重新提取。原版更新更换素材后，脚本可使用已校验的随附背景。提取位置仅用于制作透明素材，不参与活动背景识别。

其余四款使用日服官网素材。手动运行 `python scripts/logos/logo_sources.py` 可查找这四款游戏的高清图片，匹配成功后保存在 data/logos。

## 公告字体

1.2.3 默认启用下表中的字体。首次安装时在本机生成「Yostar Launcher.exe」，将所需的官网字体封装到程序中。仓库提供源码和构建脚本。

![五款游戏的公告栏](docs/images/NewsPreview.png)

| 游戏 | 栏目 | 标题 | 日期 |
| --- | --- | --- | --- |
| 明日方舟 | Source Han Sans JP Bold | Source Han Sans JP Medium | Bender |
| 蔚蓝档案 | 1.2.2 原字体 | Noto Sans JP | Noto Sans JP |
| 星塔旅人 | 1.2.2 原字体 | 1.2.2 原字体 | Outfit Medium |
| 雀魂 | FOT-Greco Std | FOT-Greco Std | FTT-KswGokubutokaisho |
| 蓝色星原 | Yu Gothic | Yu Gothic | Yu Gothic |

选中栏目显示白色粗体和青色下划线。日期保留月/日格式。星塔旅人的日期字体根据官网首页截图与官网字体样本比对选取。

## 从源码构建

1. 在 GitHub 选择需要的分支，然后点击 **Code → Download ZIP**。
2. 解压后，将包含 `src`、`scripts`、`config`、`dicts` 和 `assets` 的文件夹改名为 `YostarLauncher`，放到原版 `*_JP_Gamelauncher` 文件夹的同级目录。联网组件会读取当前有效游戏的原版启动器本地文件（[config/sunset.json](config/sunset.json) 中已退场或未安装的原版目录会自动跳过）。
3. 安装 Python 3 和 PowerShell 7，确保系统已启用 .NET Framework 4.x，并安装 Windows 字体 Noto Sans JP 和 Yu Gothic。
4. 在 `YostarLauncher` 目录打开 PowerShell 7，运行下方命令生成本机组件。首次构建会联网读取官网字体，请确认字体适用于你的使用方式。

```powershell
python -m pip install fonttools brotli opencv-python-headless
.\scripts\setup.ps1
```

完成后双击 `Yostar Launcher.exe`。已有游戏可在设置中选择安装目录，未安装的游戏可点击「下载游戏」。

启动器运行时从本地加载字体。悬停在公告右上角箭头可查看当前字体。需要重新获取官网字体时，退出启动器后运行 `scripts/refresh-fonts.cmd`。

## 更新

联网时，启动器会定期向本仓库 [GitHub Releases](https://github.com/AnitsuriW/YostarLauncher/releases) 检查整合版更新，并在设置 →「关于」页提供手动「检查更新」。检测到新版时会主动弹出深色更新窗，完整展示当前与目标版本号及该版本的 Release Notes：

- 下载地址严格限制在 `github.com` / `*.githubusercontent.com` HTTPS 白名单，并强制对照附件 `SHA256SUMS.txt` 校验更新包哈希与路径安全；
- 若当前有游戏正在下载，会提示等待或暂停后再执行自更新；
- 应用更新前自动备份上一版 `Yostar Launcher.exe` 至 `work/update/backup/`，仅替换可分发文件，完整保留用户的 `data/`、`providers/`、`runtime/` 与游戏目录，替换完成后自动重启启动器。

制作 Release 发行包时，可运行 `.\scripts\package.ps1` 自动构建并生成 `work/release/YostarLauncher-v<ver>.zip` 与 `SHA256SUMS.txt`。

联网时，启动器同时会检查当前有效游戏和对应原版启动器的版本，也可以在设置中手动检查当前游戏。原版启动器通过自身更新功能升级。

公告栏目沿用各游戏官网新闻数据中的原名。蓝色星原没有可用的官方启动器轮播图时，按原比例展示官网新闻缩略图，点击可打开对应文章。

## 快捷键

| 按键 | 功能 |
| --- | --- |
| Ctrl + 1 至 5 | 切换游戏 |
| F5 | 刷新官方内容并检查版本 |
| F8 | 临时切换专属字体和原版字体 |
| F11 | 切换沉浸模式 |
| Esc | 关闭账号面板、设置或退出沉浸模式 |

### 离线验证登录流程

在项目目录执行下列命令。测试使用独立的临时配置和模拟官网，检查登录识别、资料筛选、设备排序与删除、引继码读取与再发行、卡池选择与分页、验证页位置、刷新时保持网页隐藏、错误处理及退出，不连接真实账号。测试结果写入 `work/yostar-id-tests/result.txt`。运行 `.\scripts\build.ps1 -Verify` 可另外核对各游戏原版启动按钮的常态和悬停图，测试 WPF 确认框、设备删除、引继码复制/再发行、抽卡记录和切换游戏，并生成示例截图。

```powershell
.\scripts\compile.ps1 -Target "$PWD\YostarLauncher.build.exe" -TestYostarId
$test = Start-Process .\YostarLauncher.build.exe -WindowStyle Hidden -Wait -PassThru
Get-Content .\work\yostar-id-tests\result.txt
if ($test.ExitCode) { throw 'Yostar ID test failed' }
```

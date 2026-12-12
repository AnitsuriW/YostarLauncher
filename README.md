# 悠星启动器

Windows 11 个人版 · 1.2.5

在一个窗口中管理明日方舟、蔚蓝档案、星塔旅人、雀魂和蓝色星原的日服客户端。支持查看公告、检查版本、下载游戏和断点续传。

![蔚蓝档案界面](Preview.png)

## 日本 Yostar ID 和充值中心（功能分支）

本分支基于 1.2.5。下方的 1.2.5 发布包尚未包含登录功能。试用新版请在本分支按「从源码构建」安装。

1. 点击右上角「登录」。在右侧的 [Yostar ID 中心](https://account.yostar.co.jp/) 按官网提示完成验证。识别到已登录的账号页面后，按钮会显示「Yostar ID」。
2. 点击面板里的「充值中心」，或关闭面板后点击主界面的卡片图标。[充值中心](https://payment.yostar.co.jp/) 会在同一浏览器会话中打开。若已识别到登录状态而充值首页仍显示登录入口，启动器会尝试一次「ログイン」。官网可能要求再次验证或确认条款。请核对充值页的游戏和账号后再付款。
3. 换号或在共用电脑上使用完毕后，点击「清除本机登录」。该操作清除启动器专用的网页数据，不影响游戏和默认浏览器。需要在服务器上退出账号时，请先使用官网的「ログアウト」。

登录表单由官网加载。WebView2 使用当前 Windows 用户的专用目录 `%LOCALAPPDATA%\YostarLauncher\YostarID-JP`，按网站设置管理 Cookie 和网页存储。启动器仅根据页面上的公开控件判断登录状态，不保存邮箱、验证码或 Cookie 副本。关闭面板保留会话，重启后能否继续使用由网站决定。若网页加载失败，可重试或选择「在浏览器中打开」，默认浏览器使用自己的登录状态。

构建使用 Windows 11 x64、Microsoft Edge WebView2 运行时和 [WebView2 SDK 1.0.3179.45](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3179.45)。首次编译会从 NuGet 下载并校验所需文件。请保留主程序旁的 `Microsoft.Web.WebView2.Core.dll`、`Microsoft.Web.WebView2.Wpf.dll`、`WebView2Loader.dll` 和 `src` 目录。

## 1.2.5 发布包

从 [GitHub Releases](https://github.com/AnitsuriW/YostarLauncher/releases) 下载附件 YostarLauncher.zip。退出旧版后解压，升级时保留 data 目录。将 YostarLauncher 放在五个原版 *_JP_Gamelauncher 目录旁边，并保留这些目录。

发布包已包含主程序和公告字体。首次使用、迁移目录或更新联网组件时，在 YostarLauncher 目录打开 PowerShell 7，使用 Python 3 运行以下命令。第一条用于自动识别游戏 Logo，可选。

```powershell
python -m pip install opencv-python-headless
.\src\setup.ps1 -UseBundledLauncher
```

完成后双击「悠星启动器.exe」。右上角齿轮打开居中设置面板，向下滚动可管理当前游戏、查看同步时间和检查更新。「关于」显示整合版版本号。

## 游戏 Logo

在设置中按游戏选择「自动识别」「始终显示 Logo」或「仅使用官方背景」。自动模式只检查背景左上角。检测到已有标志或结果不确定时保留原图，缺少标志时叠加透明 PNG。强制显示可能与背景自带的标志重叠。

识别使用本地 Python、OpenCV 和 SIFT，按背景内容、参考图和算法版本缓存到 `data/logos/matches`。缺少依赖时保留原图，手动模式仍可用。将鼠标停在游戏 Logo 选项上可查看自动判断结果。

五款游戏均内置透明 Logo，图片及来源见各游戏目录的 logo.png 和 logo-source.json。启动器不会额外联网获取 Logo。

蓝色星原使用日服原版启动器默认背景中的蓝白标题。运行 python src/logo_sources.py --inspect AZUPRO_JP 可从本地 app.asar 重新提取。原版更新更换素材后，脚本可使用已校验的随附背景。提取位置仅用于制作透明素材，不参与活动背景识别。

其余四款使用日服官网素材。手动运行 python src/logo_sources.py 可查找这四款游戏的高清图片，匹配成功后保存在 data/logos。

## 公告字体

1.2.3 默认启用下表中的字体。首次安装时在本机生成「悠星启动器.exe」，将所需的官网字体封装到程序中。仓库提供源码和构建脚本。

![五款游戏的公告栏](NewsPreview.png)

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
2. 解压后，将包含 `src` 和 `assets` 的文件夹改名为 `YostarLauncher`，放到五个原版 `*_JP_Gamelauncher` 文件夹的同级目录。联网组件需要读取这些原版启动器的本地文件。
3. 安装 Python 3 和 PowerShell 7，确保系统已启用 .NET Framework 4.x，并安装 Windows 字体 Noto Sans JP 和 Yu Gothic。
4. 在 `YostarLauncher` 目录打开 PowerShell 7，运行下方命令生成本机组件。首次构建会联网读取官网字体，请确认字体适用于你的使用方式。

```powershell
python -m pip install fonttools brotli opencv-python-headless
.\src\setup.ps1
```

完成后双击 `悠星启动器.exe`。已有游戏可在设置中选择安装目录，未安装的游戏可点击「下载游戏」。

启动器运行时从本地加载字体。悬停在公告右上角箭头可查看当前字体。需要重新获取官网字体时，退出启动器后运行 `读取官网字体.cmd`。

## 更新

联网时，启动器会自动检查五款游戏和对应原版启动器的版本。也可以在设置中手动检查当前游戏。原版启动器通过自身更新功能升级，整合版通过本仓库的压缩包升级。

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

在项目目录执行下列命令。测试使用独立的临时配置与模拟网页，检查会话复用、登录入口、网络重试和退出，不连接真实账号。测试结果写入 `work/yostar-id-tests/result.txt`。跨站免验证仍需使用自己的账号在官网确认。

```powershell
.\src\compile.ps1 -Target "$PWD\YostarLauncher.build.exe" -TestYostarId
$test = Start-Process .\YostarLauncher.build.exe -WindowStyle Hidden -Wait -PassThru
Get-Content .\work\yostar-id-tests\result.txt
if ($test.ExitCode) { throw 'Yostar ID test failed' }
```

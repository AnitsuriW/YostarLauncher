# 悠星启动器

Windows 11 个人版 · 1.2.2

在一个窗口中管理明日方舟、蔚蓝档案、星塔旅人、雀魂和蓝色星原的日服客户端。支持查看公告、检查版本、下载游戏和断点续传。

![蔚蓝档案界面](Preview.png)

## 公告字体试用分支

本分支保留 1.2.2 正式程序。试用版在本机打包，第三方字体文件和内嵌这些字体的程序不随仓库分发。

![五款游戏的公告栏](NewsPreview.png)

| 游戏 | 栏目 | 标题 | 日期 |
| --- | --- | --- | --- |
| 明日方舟 | Source Han Sans JP Bold | Source Han Sans JP Medium | Bender |
| 蔚蓝档案 | 1.2.2 原字体 | Noto Sans JP | Noto Sans JP |
| 星塔旅人 | 1.2.2 原字体 | 1.2.2 原字体 | Outfit Medium |
| 雀魂 | FOT-Greco Std | FOT-Greco Std | FTT-KswGokubutokaisho |
| 蓝色星原 | Yu Gothic | Yu Gothic | Yu Gothic |

选中栏目显示白色粗体和青色下划线。日期保留月/日格式。星塔旅人的日期字体根据官网首页截图与官网字体样本比对选取。

先按下方首次使用步骤准备运行环境。打包还需要 Windows 的 Noto Sans JP、Yu Gothic，以及 Python 的 FontTools 和 Brotli。请确认所用字体允许你的使用方式。

```powershell
python -m pip install fonttools brotli
.\src\font-preview\build.ps1
```

打开 `悠星启动器-字体试用.exe`，按 F8 对比原版。悬停在公告右上角箭头可查看字体。试用程序从本地加载字体。重新采集时运行 `读取官网字体.cmd`。已安装全部五款游戏时，可加 `-Verify` 运行窗口自测。

## 首次使用

1. 点击 [下载完整 ZIP](https://github.com/AnitsuriW/YostarLauncher/archive/refs/heads/preview/news-fonts.zip)，或在仓库首页选择 **Code → Download ZIP**。
2. 解压后，将包含 `悠星启动器.exe` 的文件夹改名为 `YostarLauncher`，放到五个原版 `*_JP_Gamelauncher` 文件夹的同级目录。联网组件需要读取这些原版启动器的本地文件。
3. 安装 Python 3 和 PowerShell 7，确保系统已启用 .NET Framework 4.x。
4. 在 `YostarLauncher` 目录打开 PowerShell 7，运行下方命令生成本机组件。

```powershell
.\src\setup.ps1
```

完成后双击 `悠星启动器.exe`。已有游戏可在设置中选择安装目录，未安装的游戏可点击「下载游戏」。

## 更新

联网时，启动器会自动检查五款游戏和对应原版启动器的版本。也可以在设置中手动检查当前游戏。原版启动器通过自身更新功能升级，整合版通过本仓库的压缩包升级。

公告栏目沿用各游戏官网新闻数据中的原名。蓝色星原没有可用的官方启动器轮播图时，按原比例展示官网新闻缩略图，点击可打开对应文章。旧版用户升级后请重新运行 `src/setup.ps1`，以同步新文章的缩略图。

## 快捷键

| 按键 | 功能 |
| --- | --- |
| Ctrl + 1 至 5 | 切换游戏 |
| F5 | 刷新官方内容并检查版本 |
| F11 | 切换沉浸模式 |
| Esc | 关闭设置或退出沉浸模式 |

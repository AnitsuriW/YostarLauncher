# 悠星启动器

Windows 11 个人版 · 1.2.1

在一个窗口中管理明日方舟、蔚蓝档案、星塔旅人、雀魂和蓝色星原的日服客户端。支持查看公告、检查版本、下载游戏和断点续传。

![蔚蓝档案界面](Preview.png)

## 首次使用

1. 点击 [下载完整 ZIP](https://github.com/AnitsuriW/YostarLauncher/archive/refs/heads/main.zip)，或在仓库首页选择 **Code → Download ZIP**。
2. 解压后，将包含 `悠星启动器.exe` 的文件夹改名为 `YostarLauncher`，放到五个原版 `*_JP_Gamelauncher` 文件夹的同级目录。联网组件需要读取这些原版启动器的本地文件。
3. 安装 Python 3 和 PowerShell 7，确保系统已启用 .NET Framework 4.x。
4. 在 `YostarLauncher` 目录打开 PowerShell 7，运行下方命令生成本机组件。

```powershell
.\src\setup.ps1
```

完成后双击 `悠星启动器.exe`。已有游戏可在设置中选择安装目录，未安装的游戏可点击「下载游戏」。

## 更新

联网时，启动器会自动检查五款游戏和对应原版启动器的版本。也可以在设置中手动检查当前游戏。原版启动器通过自身更新功能升级，整合版通过本仓库的压缩包升级。

## 快捷键

| 按键 | 功能 |
| --- | --- |
| Ctrl + 1 至 5 | 切换游戏 |
| F5 | 刷新官方内容并检查版本 |
| F11 | 切换沉浸模式 |
| Esc | 关闭设置或退出沉浸模式 |

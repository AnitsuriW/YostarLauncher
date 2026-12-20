# License Scope, Additional Permissions & Third-Party Notices

**English** · [简体中文](#简体中文说明) · [日本語](#日本語でのご案内)

---

## 1. Copyright & Open-Source License

Copyright (C) 2026 AnitsuriW and contributors.

The original source code, build scripts, test suites, and UI layouts of **Yostar Launcher** (`src/`, `scripts/`, `tests/`) are free software: you can redistribute them and/or modify them under the terms of the **GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version** (`GPL-3.0-or-later`). See [`LICENSE`](LICENSE) for the full text.

This program is distributed in the hope that it will be useful, **WITHOUT ANY WARRANTY**; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.

## 2. GPL-3.0 Section 7 Additional Permission (WebView2 & System Libraries)

As an additional permission under **Section 7** of the GNU General Public License version 3, the copyright holders of **Yostar Launcher** grant you permission to link or combine the original work of Yostar Launcher with unmodified redistributable libraries of the **Microsoft Edge WebView2 SDK** (`Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.Wpf.dll`, `WebView2Loader.dll`), **Windows Runtime (`WinRT`)**, and **Microsoft .NET Framework** runtime libraries, and to convey the resulting executable work, provided that:

1. Those libraries themselves remain governed by and distributed in accordance with their own applicable license terms; and
2. All other parts of the combined work continue to be governed by the GNU General Public License version 3.

If you modify Yostar Launcher, you may extend this exception to your version of the software, but you are not obligated to do so. If you do not wish to do so, delete this exception statement from your version.

## 3. Exclusion of Game Intellectual Property & Non-Code Assets

**The GNU General Public License does NOT apply to third-party game intellectual property.**

- All game titles, character/item/banner names (`dicts/*.json`, `config/operator-keys.json`), icons, launch button graphics, transparent game logos, promotional banners, background illustrations (`assets/`), and official web fonts fetched locally during source builds remain the **exclusive copyright and trademark property of their respective owners**, including **Yostar, Inc.** (株式会社 Yostar), **Shanghai Yostar Network Technology Co., Ltd.**, **Hypergryph Network Technology Co., Ltd. / Studio Montagne**, **NEXON Games Co., Ltd.**, **Cat Food Studio**, and **Manjuu Co., Ltd.**
- Such materials are referenced or included solely for personal, non-commercial desktop interoperability and visual identification. No license or right to reuse official game assets for commercial or redistributive purposes is granted by this repository.

## 4. Upstream Community Repositories & Third-Party Components

| Component / Repository | License / Status | Usage in Yostar Launcher |
| --- | --- | --- |
| [**Hiro420/StellaSoraData**](https://github.com/Hiro420/StellaSoraData) | **GPL-3.0** *(game assets © Yostar, educational use)* | Source tables used to build and update [`dicts/stella-i18n.json`](dicts/stella-i18n.json) (JP/CN Trekker, Disc, and banner name mappings). |
| [**MusicOnline/AK-Dataknights**](https://github.com/MusicOnline/AK-Dataknights) | Unlicensed *(Arknights content © Hypergryph, educational use)* | No code copied. Queried online strictly for its `.game-data-sha` revision hash when updating [`dicts/character-i18n-new.json`](dicts/character-i18n-new.json). |
| [**ArknightsAssets/ArknightsGamedata**](https://github.com/ArknightsAssets/ArknightsGamedata) | Unlicensed *(Arknights content © Hypergryph / Studio Montagne / Yostar)* | No code copied. Queried online for `character_table.json` and `char_patch_table.json` to extract JP/CN operator names. |
| [**yuanyan3060/ArknightsGameResource**](https://github.com/yuanyan3060/ArknightsGameResource) | **AGPL-3.0** *(not bundled; Arknights assets © Hypergryph / Yostar)* | Not bundled in repository or releases. Queried on demand at runtime to cache operator avatar thumbnails locally in `data/images/ark-avatars/`. |
| [**AutumnVN/ssassets**](https://github.com/AutumnVN/ssassets) | Unlicensed *(not bundled; Stella Sora assets © Yostar)* | Not bundled in repository or releases. Queried on demand at runtime to cache Trekker and Disc icon thumbnails locally in `data/images/stella-avatars/`. |
| [**X-Zero-L/AzurPromiliaData**](https://github.com/X-Zero-L/AzurPromiliaData) | Unlicensed *(game data © developer & publisher, study/research only)* | Source tables used to build and update [`dicts/azupro-i18n.json`](dicts/azupro-i18n.json) (JP/CN character, Anima, and banner name mappings). |
| [**MaratangNearl/azupro_gacha_simulator**](https://github.com/MaratangNearl/azupro_gacha_simulator) | Unlicensed *(not bundled; Azur Promilia assets © Manjuu / Yostar)* | Not bundled in repository or releases. Queried on demand at runtime to cache character and limited Anima portrait thumbnails locally in `data/images/azupro-avatars/`. |
| [**Microsoft.Web.WebView2 (1.0.3179.45)**](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3179.45) | **Microsoft WebView2 SDK License** *(© Microsoft Corporation)* | Unmodified redistributable binaries (`Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.Wpf.dll`, `WebView2Loader.dll`) bundled for the isolated Yostar ID WebView2 host. |
| **Optional Python CLI Tools** (`opencv-python-headless`, `fonttools`, `brotli`) | Apache-2.0 / MIT *(not bundled)* | Installed separately by the user via `pip` for optional local logo SIFT matching and source-build font packaging. |

---

## 简体中文说明

1. **原创代码开源协议**：`Yostar Launcher` 的原创源代码、构建脚本、测试套件与界面定义（`src/`、`scripts/`、`tests/`）基于 **GNU 通用公共许可证第 3 版（[`GPL-3.0`](LICENSE)）** 开源（Copyright (C) 2026 AnitsuriW and contributors）。任何基于本项目源码修改并分发的衍生软件，必须同样遵循 GPL-3.0 开放源代码。
2. **GPL-3.0 第 7 条附加许可（WebView2 链接豁免）**：作为原创代码著作权人，我们根据 GPL-3.0 第 7 条授予附加许可，允许将本项目与未修改的 **Microsoft Edge WebView2 SDK**（`Microsoft.Web.WebView2.Core.dll`、`Microsoft.Web.WebView2.Wpf.dll`、`WebView2Loader.dll`）、Windows Runtime 及 .NET Framework 系统库链接并随同分发；上述微软组件本身仍受其各自原始许可条款约束。
3. **官方游戏知识产权排除声明**：**GPL-3.0 协议不涵盖仓库中的任何第三方游戏官方素材与游戏文本数据。** `assets/` 目录下的游戏图标、启动按钮、Logo、预览图，源码构建时本地采集的官网字体，以及 `dicts/`、`config/` 中引用的角色/道具/卡池名称，其著作权与商标权均归株式会社 Yostar、上海悠星及各游戏开发商/发行商（鹰角网络 / 蒙塔山工作室、NEXON Games、猫粮工作室、蛮啾网络等）所有，仅限玩家个人非商业识别与互操作用途。
4. **上游社区仓库与第三方组件致谢**：词典在线更新涉及的数据源仓库（`Hiro420/StellaSoraData`［GPL-3.0］、`MusicOnline/AK-Dataknights`、`ArknightsAssets/ArknightsGamedata`、`X-Zero-L/AzurPromiliaData`）及随附的 `Microsoft.Web.WebView2` SDK 详见上方表格。

---

## 日本語でのご案内

1. **ソースコードのライセンス**：`Yostar Launcher` の独自ソースコード、ビルドスクリプト、テストスイート、UI 定義（`src/`、`scripts/`、`tests/`）は、**GNU 一般公衆利用許諾契約書 バージョン 3（[`GPL-3.0`](LICENSE)）** のもとで公開されています（Copyright (C) 2026 AnitsuriW and contributors）。本ソフトウェアを改変して再配布する場合は、GPL-3.0 に従いソースコードを公開する必要があります。
2. **GPL-3.0 第 7 条に基づく追加許可（WebView2 リンク例外）**：著作権者は GPL-3.0 第 7 条に基づき、未改変の **Microsoft Edge WebView2 SDK**（`Microsoft.Web.WebView2.Core.dll`、`Microsoft.Web.WebView2.Wpf.dll`、`WebView2Loader.dll`）、Windows ランタイム、および Microsoft .NET Framework ライブラリと本プログラムをリンクして配布することを許可します（これらのライブラリ自体はそれぞれのライセンス条項に従います）。
3. **ゲーム関連の知的財産権の除外**：**GPL-3.0 ライセンスは、各ゲームの公式素材やゲーム内名称データには適用されません。** `assets/` 内のアイコン、起動ボタン、ロゴ、プレビュー画像、ビルド時に取得される公式 Web フォント、および `dicts/`・`config/` 内のキャラクター名・アイテム名・ガチャ名等のすべての著作権・商標権は、株式会社 Yostar ならびに各開発元・配信元（Hypergryph / Studio Montagne、NEXON Games、Cat Food Studio、Manjuu 等）に帰属します。
4. **参照データリポジトリおよびサードパーティ製コンポーネント**：辞書更新で参照する各コミュニティリポジトリ（`Hiro420/StellaSoraData`［GPL-3.0］、`MusicOnline/AK-Dataknights`、`ArknightsAssets/ArknightsGamedata`、`X-Zero-L/AzurPromiliaData`）および同梱の `Microsoft.Web.WebView2` SDK については上表をご参照ください。

# CK3 3D Antique Tabletop Mod (WorldBox)

基于 WorldBox (`0.51.2` / NeoModLoader) 的 **CK3 3D 古风桌面大战略模组**，融合 3D 透视古风地图桌（东亚御案 / 中世纪西欧双主题）、六级法理与宗藩体系、八大继承法、文化/文字/民族/宗教深度机制、高清五层纹章国旗、2D 可缩放拖拽世系族谱与国家历史 Wiki 百科。

## 本分支的玩法入口

进入 WorldBox 世界，按 **F8** 开启桌面与「CK3 头衔 · 法理 · 政体系统」。王国窗口的主头衔下有文字、语言、文化、宗教和宫廷五个入口。详见 [中文玩法指南](Docs/Gameplay.md)。

| 入口 | 可以试的操作 |
| --- | --- |
| 文字 · 刊坊 | 读八种文字的五组范句，点字版查释义，校勘并刊行《城防榜》《行商簿》《驿传书》《赈济簿》《骑战令》 |
| 语言 · 译馆 | 对读两种语序，选人拜师、相互授课、口试和培养通事 |
| 文化 | 沿邻城、都城、丝路和移民路线学艺立坊，对比三项国策对居民、母语与动荡的影响 |
| 宗教 · 教务 | 看香火与教区实情，选择朝圣、施济、布道和教法裁决 |
| 宫廷 | 听讼、急奏、四司赞助、封臣觐见、开科任官、处理俘虏、管军马 |
| 王国工具栏 · 修订法理 | 预命名荒地，分文化改称呼，扩界、划出、新建、合并、抹除。F6 查看全图或只重划伯侯 |
| 人物详情 · 骑乘指令 | 指定人物上马。近战骑兵助跑三格后可正面冲散步兵。骑营校场可换军色、转向、放慢和逐帧查看动作 |

## 核心特性

- **3D 古风桌面与羊皮卷地图**：真实 3D 透视相机、弯曲地图国名、多图层快捷切换（王国 / 城市 / 联盟 / 民族 / 文化 / 宗教 / 氏族 / 语言 / 文字 / 地形 / 六级法理 / 政体 / 行省 / 继承）与历史疆域回放。
- **六级法理头衔与宗藩体系**：完整 `伯国 → 侯国（大城涌现）→ 公国 → 王国 → 帝国 → 霸权` 六级法理、单县 24 区上限、直辖超限自动分封封臣与关系拓扑。
- **CK3 战争占领与和约引擎**：攻城先占领（斜纹标识 + 自动推进未占领城邑 / 光复沦陷城）、按比例 + 逐年累计战分、全境沦陷自动和约割城、10 年裁军与战争赔款、战前先礼后兵战书。
- **八大继承法与储君预览**：部落推选、均分继承（按王权等级独立裂土或分封世袭封臣）、长子继承、氏族择贤、共和选举、库里台推举、帝国举荐、选帝侯制，支持钦定储君与 `继承` 地图模式 1:1 裂土预览。
- **文化 / 文字 / 民族 / 宗教实效系统**：
  - 6 大文化理念 + 10 项可革新传统 + 文化融合；
  - 4 大文字体系实效 + 文字改革 + 书同文外交好感加成 + 改用世界通用文；
  - 三档民族国策（怀柔融汇 / 羁縻自治 / 迁民同化）与城邑逐年真实民族同化；
  - 7 栏教义 + 7 条教规实时改革与宽容/狂热实效。
- **古籍宣纸双页国家历史 Wiki & 手绘舆图**：摊开的紫檀革面铜角精装大典，内置书眉朱砂「史館」印、垂坠红丝书签、双页中缝「魚尾 · 卷次」、双边乌丝栏目录与信息框；交互疆域图采用瓦片级连续水文算法与古籍手绘设色舆图（完整还原连续河湖与海岸线），配宣纸账册国势曲线与木刻 2D 宗谱树。
- **高清五层纹章国旗 & 世家 2D 族谱**：支持国旗工坊实时调整与历代国旗演变画廊；原版风格石框宽窗改造（氏族 / 家庭 / 文化 / 宗教 / 语言），支持亡故先祖黑白像素头像与在世成员点击直跳本人。
- **宗藩自动同盟联动 & 流畅疆域回放**：全部非叛乱直属/多级附庸自动与最高宗主同步进出原版联盟；历史疆域回放无缝联动地图模式切换与暂停恢复。
- **108 份多文明词库（28,565+ 词条）**：覆盖华夏、西欧、拜占庭/罗斯、大食/波斯/埃及、东瀛、草原游牧、天竺、交南东南亚以及精灵/矮人/兽人。

## 安装与使用

新系统位于 `feature/civilizations-and-court` 分支。发布页的 **v1.1.0 完整包**早于这批更新。体验新玩法请使用本分支安装包，或按下方源码方式配合原版资源包安装。更新前建议备份世界，并把旧模组目录移出 Mods，避免同一 GUID 加载两次。

### 本分支安装包

安装 NeoModLoader 后，将 `CK3TabletopMod-Civilizations.zip` 解压到游戏的 `Mods` 目录。解压后应当能直接找到 `Mods/CK3TabletopMod/mod.json` 与 `Mods/CK3TabletopMod/ABPackages/ck3_tabletop.bundle`。

### 已发布的 v1.1.0 完整包
1. 安装 [NeoModLoader](https://github.com/WorldBoxOpenMods/NeoModLoader)（适配 WorldBox `0.51.2`）。
2. 从 **[Releases (`v1.1.0`)](https://github.com/monpai-lover/CK3TabletopMod/releases)** 下载 **`CK3TabletopMod-v1.1.0-Full.zip`**（已内置全部源码、108 份词库、数据与 156 MB 3D 桌面资源包），解压到 `<WorldBox>/Mods/CK3TabletopMod/`。
3. 启动 WorldBox，在模组列表中启用 **CK3 3D Antique Tabletop** 即可。

### 本分支源码和资源包
1. 获取 `feature/civilizations-and-court` 分支的源码，放至 `<WorldBox>/Mods/CK3TabletopMod/`（注意不要在模组根目录放置预编译 `.dll`，NeoModLoader 会直接编译 `Code/`）。
2. 从 **[Releases (`v1.1.0`)](https://github.com/monpai-lover/CK3TabletopMod/releases)** 下载 **`ck3_tabletop.bundle`**（156 MB），放入 `<WorldBox>/Mods/CK3TabletopMod/ABPackages/ck3_tabletop.bundle`。

## 本地开发构建

```powershell
dotnet build CK3TabletopMod.csproj -c Release --no-incremental
.\deploy-local.ps1
```

### 验证与打包

纯规则测试使用 .NET 8。测试覆盖文字和语法、城邑传习、信仰、法理重划、骑乘和冲锋、宫廷结算与存档兼容。无需启动游戏。

```sh
dotnet run --project Tests/CivilizationRules.csproj -c Release
```

用实际游戏程序集构建 Release 后，可以用下列命令检查 Harmony 拦截目标和参数。将路径改为含 `AssemblyPublicizer` 与 `NeoModLoader.dll` 的目录、游戏 Managed 目录。

```sh
dotnet run --project Tools/CheckHost/CheckHost.csproj -c Release -- "/path/to/NML" "/path/to/worldbox_Data/Managed"
```

准备好 v1.1.0 的桌面资源包后，执行以下命令。脚本使用 Python 3.9+ 标准库，核验资源包校验值与图集尺寸，输出可直接解压到 Mods 的完整包。使用自己构建的桌面资源包时，可通过 `--bundle-sha256` 指定预期 SHA-256。

```sh
python3 Tools/package_mod.py ../CK3TabletopMod-Civilizations.zip
```

[骑兵图集生成器](Tools/bake_cavalry.py) 和 [演武场图集生成器](Tools/bake_practice.py) 可用 Python 与 Pillow 重绘像素动作。游戏运行时直接使用仓库中的 PNG。

用 .NET 8 可以从游戏的演武动作和四张图集生成可离线打开的 [演武预览](Tools/RidingYard/)。在浏览器中选动作和军色，按空格播放、方向键逐帧、F 转向、T 切换透明背景。支持保存画面和导出透明图集。最后一个参数可省略，加上时会另存动作与位置数据。

```sh
dotnet run --project Tools/RidingYard/RidingYard.csproj -c Release -- ../CK3-Riding-Yard.html ../Motion.json
```

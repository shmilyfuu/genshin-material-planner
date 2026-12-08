# 原神养成规划

[English](README_EN.md)

面向原神的 Windows 桌面养成规划工具，支持多角色、多武器培养计划、共享材料库存与每周刷取日历。

**[下载正式版 v0.6.5](https://github.com/shmilyfuu/genshin-material-planner/releases/tag/desktop-v0.6.5)**

[GitHub 下载](https://github.com/shmilyfuu/genshin-material-planner/releases/tag/desktop-v0.6.5) · [CNB 正式版](https://cnb.cool/ethanshmily/github-mirror/-/releases/tag/genshin-material-planner) · [CNB 测试版](https://cnb.cool/ethanshmily/github-mirror/-/releases/tag/genshin-material-planner-test) · [开发版构建](https://github.com/shmilyfuu/genshin-material-planner/actions/workflows/build-webview2.yml)

![原神养成规划桌面版界面](docs/images/screenshot.png)

## 功能

- 主界面集中展示刷取日历、正在培养的目标、背包材料与养成计算；支持拖动调整培养目标顺序。
- 通过「添加培养」进入统一的培养目标面板，按名称、星级、元素及武器类型筛选角色和武器，直接配置等级、突破阶段与天赋，突破阶段使用 0–6 的实际编号（0 为未突破），一、二星武器最高第 4 阶段。
- 支持多项培养计划、暂停计算及养成结束；也可在养成计算卡片中直接编辑培养等级和天赋。
- 同名武器支持多个独立实例，角色可关联已有武器或新建武器实例。支持一至五星武器培养，低星武器最高 Lv.70。
- 按培养与拥有状态、前瞻状态、首次推出日期及星级排列角色和武器；前瞻对象以名称后星号标识。
- 统一计算多个培养目标的突破材料、天赋材料、角色经验书、武器强化矿石及摩拉，按材料 ID 共享库存。
- 养成计算区支持全部培养目标与单项目标对照，点击总览标题可展开或收起。「仅显示不足」保留合成后仍不足及库存未知的材料，并记住筛选状态；摩拉按数量使用万、亿单位。
- 每周刷取日历显示当前培养目标所需的秘境材料。
- 手动背包支持点击数量全选输入、通过加号快捷追加数量，并预览结果；支持确认按钮和 Enter 提交。
- 多规划账号独立保存培养目标、角色、武器和手动／同步背包。
- 支持 GGScanner GOOD v3 数据导入，匹配角色与武器当前练度，以及规划配置导入导出。
- 启动优先使用本地游戏资料，后台检查远程变化。Nanoka 不可用时尝试 Lunaris 备用资料；离线时保留有效缓存。
- 游戏图片优先通过 Snap Hutao 获取，支持多源回退、按图标原名持久化缓存、角色与武器目录及背包和培养材料预缓存。各来源均未收录的图片在 24 小时后或程序升级后重新检查。
- 库存同步、资料加载及导入等任务显示居中等待提示，任务结束后恢复界面操作。

### 米游社材料同步

支持扫码自动确认、自动读取国服 UID，并绑定已有规划账号或新建规划账号。顶部「同步库存」按当前规划账号的绑定执行同步。通过米游社官方养成计算器的角色和武器目录进行全量材料探测，覆盖官方已收录的未拥有角色与武器。

按材料系列结合需求、缺口和剩余材料反推原始库存，对未确定的品质追加请求。可证明的库存下限单独标记，未知材料留空。每个规划账号独立保存手动背包与同步背包，切换模式后按所选库存计算材料缺口和日历。同步背包为只读，手动背包支持编辑。同步背包可核对手动库存及数量差异，点击「应用背包」后将所有已确认的数量写入手动背包；下限与未知数量保留原手动记录。部分材料库存仍可能只能获得下限或无法确定。

## 下载与使用

1. 前往 [GitHub Releases](https://github.com/shmilyfuu/genshin-material-planner/releases/tag/desktop-v0.6.5) 下载 Windows x64 ZIP；也可从 [CNB Releases](https://cnb.cool/ethanshmily/github-mirror/-/releases/tag/genshin-material-planner) 下载相同发行包。
2. 将压缩包解压到有写入权限的固定目录。
3. 运行 `GenshinPlanner.exe`。

系统要求：Windows 10/11 x64，Microsoft Edge WebView2 Runtime。发布包包含 .NET 运行时。

点击顶部「添加培养」，在培养目标面板左侧选择角色或武器，右侧设置当前等级、目标等级、突破、天赋及关联武器，保存后加入培养计划。主界面可选择培养目标查看对应材料，使用养成计算卡片中的等级控件调整计划，或通过养成结束与暂停计算控件管理培养状态。

## 更新与本地数据

程序启动时自动检查更新，也可通过「设置 → 检查更新」手动检查。在设置菜单中可选择 GitHub 或 CNB 作为首选更新源，并选择是否接收测试版。默认优先 GitHub，仅接收正式版。首选源连接超时或请求失败时尝试另一线路；下载失败时尝试从另一线路获取相同版本。更新设置自动保存。下载界面显示当前线路及实时速度，持续下载缓慢时可选择继续下载或切换线路。确认后下载、校验并安装更新，保留 `data/` 目录，更新后自动重启。

升级前备份 `data/`，将新版文件覆盖到原程序目录，并保留原有 `data/`。

```text
GenshinPlanner.exe
resources/wwwroot/
data/
  planner.json
  planner.json.bak
  desktop-layout.json
  NanokaCache/
    images/
  LunarisCache/
  ReleaseCache/
  Miyoushe/
  WebView2/
```

规划数据与缓存存放在程序目录。米游社登录凭证使用 Windows DPAPI 当前用户加密，保存在 `data/Miyoushe/`，规划导出文件仅包含规划与库存数据。更换 Windows 用户或电脑后需要重新登录。

## 数据来源

- [Nanoka](https://nanoka.cc/)：角色、武器、材料与正式服及前瞻数据。
- [Lunaris](https://api.lunaris.moe/)：备用角色、武器及材料资料；正式服和前瞻状态以可用版本资料为准。
- [Snap Hutao](https://static-tiny.snapgenshin.cn/)：首选游戏图片资源。
- [Enka Network](https://enka.network/) 与 [Yatta](https://gi.yatta.moe/)：备用游戏图片资源。
- [GachaTracker](https://www.gachatracker.app/games/genshin/)：角色与武器发布时间。
- [Snap.Metadata](https://github.com/SnapHutaoRemasteringProject/Snap.Metadata)：历史卡池记录，补充发布时间。
- 米游社养成计算器：材料库存探测。
- [SeelieEx](https://github.com/KeyPJ/seelieEx)：材料请求方式参考。

外部数据接口变更可能影响资料读取和同步。在线资料获取失败时保留可用本地缓存；新资料及缺失图片需要联网获取。

## 开发

桌面应用源码位于 [desktop/GenshinPlanner/](desktop/GenshinPlanner/)，使用 WPF、WebView2 与 JavaScript ES Modules。

需要 .NET 10 SDK 和 Node.js。在仓库根目录执行：

```powershell
node --test desktop/GenshinPlanner/tests/*.test.mjs
dotnet publish desktop/GenshinPlanner/GenshinPlanner.csproj -c Release -r win-x64 --self-contained true -o desktop/publish
```

主分支为 `main`。Windows 构建通过 GitHub Actions 生成便携 ZIP 及 SHA-256 校验文件，正式版与明确发布的测试版在 GitHub 保留历史发行包，CNB 使用固定的正式版与测试版 Release 分类，各保留最近三个版本，验证匿名下载后更新独立版本清单。正式版本使用三段式版本号（如 `0.6.5`），测试包追加第四位（如 `0.6.5.1`）。GitHub 正式版使用 `desktop-vX.Y.Z`，测试版使用 `desktop-vX.Y.Z.N` 预发行标签。开启「接收测试版」后，自动更新同时识别正式版及测试版。历史浏览器扩展源码归档于 [release/v1.5.1](https://github.com/shmilyfuu/genshin-material-planner/tree/release/v1.5.1)。

## 反馈与版权

反馈问题时请附上程序版本、Windows 版本、相关角色或武器名称以及错误提示或截图。

本项目为非官方工具，与米哈游、HoYoverse 及第三方数据提供者无隶属或合作关系。当前仓库未提供开源许可证；未经版权所有者许可，除适用法律明确允许的情形外，不得复制、修改、再分发或将本项目用于其他项目。第三方名称、数据和图片受各自权利人的条款约束。

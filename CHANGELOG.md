# Changelog

## Desktop 0.6.5

- 设置菜单支持选择 GitHub 或 CNB 更新源，默认 GitHub；可开启接收测试版，按版本号检查更新，并保留双向同版本下载回退、低速换源提示与 SHA-256 校验。
- CNB 正式版与测试版分别采用固定 Release 分类，各保留最近三个版本；GitHub 保留历史发行包。
- 游戏图片优先通过 Snap Hutao 获取，按游戏图标原名缓存并兼容已有缓存，扩展背包和培养材料预缓存；确认缺失的图片在 24 小时后或程序升级后重新检查。
- 统一游戏资料加载与备用资料提示，底部状态详情保留来源和失败原因。
- 「全部培养目标」的仅显示不足开关自动记忆状态，重启后恢复。

## Desktop 0.6.4

- 「全部培养目标」的仅显示不足筛选按合成后的材料状态显示剩余缺口和未知库存，隐藏已满足及可合成满足的材料。
- 角色及武器突破控件统一显示实际突破阶段编号，保留未突破的第 0 阶段及低星武器的突破上限。
- 点击「全部培养目标」标题或箭头可展开、收起总览，筛选开关独立操作。
- 材料计算区域统一命名为「养成计算」。

## Desktop 0.6.3

- 更新线路采用 GitHub 与 GitCode，使用独立公开版本清单、同版本下载回退与 SHA-256 校验；更新界面显示当前来源及下载速度，持续下载缓慢时提供继续下载或切换线路的选择。
- 重构主界面，集中展示刷取日历、正在培养、背包材料与材料缺口；支持拖动排序、总需求展开收起及单项查看。
- 新增统一培养目标面板，支持筛选角色与武器、设置等级突破和天赋、关联已有武器或新建武器实例；武器选择浮层独立展开。
- 支持在材料缺口卡片中直接调整培养等级和天赋，增加养成结束与暂停计算控件。
- 新增角色经验书、武器强化矿石及对应摩拉需求计算，按多个培养目标共享库存，改进经验材料库存同步与诊断。
- 优化材料合成缺口、数量及状态显示，摩拉按数量采用万、亿单位。
- 简化手动背包输入与追加交互，统一手动／同步背包布局、账号切换及操作按钮。
- 优化游戏图标、表单尺寸、卡片选中状态及筛选换行，避免点选时重复重建图鉴。
- 优先读取本地 JSON 及图片缓存，在线资料检查支持 Nanoka 与 Lunaris 备用源，单次请求和资料源均有超时限制；图片支持多源下载、持久化缓存与目录预缓存。
- 资料更新失败时继续使用有效本地资料，并显示来源及失败原因。

## Desktop 0.6.2

- 应用更新优先检查 GitHub，连接超时或请求失败时切换 Gitee。
- 更新包下载或校验失败时尝试另一线路的相同正式版本，继续执行 SHA256 校验及安全安装。
- 正式版自动同步 GitHub 与 Gitee 的代码、标签、更新日志及构建产物。

## Desktop 0.6.1

- 手动背包增加快捷追加材料数量按钮、局部浮层及确认前数量预览，支持 Enter 提交。
- 启动优先读取本地游戏资料缓存，后台校验 Nanoka 及发布时间资料。
- 支持 HTTP 条件请求和内容哈希比较，未变化的缓存保持原样；更新数据在界面空闲时统一应用。
- 网络异常时保留有效缓存，继续使用已有游戏资料。

## Desktop 0.6.0

- 新增居中的黄色圆点等待提示，覆盖库存同步、资料加载、账号查询及数据导入。
- 阻塞任务期间暂停界面操作，任务完成或失败后自动解除限制。
- 并行任务独立管理等待状态，实时显示主要任务进度。
- 正式版采用三段式版本号，测试包在当前正式版本后追加第四位，通过 Actions Artifacts 分发。

## Desktop 0.5.9

- Added one- and two-star weapon ascension and corrected individual crafting deficit presentation.
- Improved GOOD weapon instance matching and consistent instance numbering.
- Protected local planning data, saved changes on close, and retried incomplete legacy inventory migration.
- Refined roster filters, game icons, preview names and card badges.
- Desktop-specific update discovery and fail-fast build validation.

## 1.2.12

- Added compact up and down controls to every inventory quantity field.
- Each click increases or decreases the evaluated value by 1.
- Values do not go below 0.
- Arithmetic expressions remain supported.
- Button changes trigger automatic calculation and local saving.

## 1.2.11

- Refined the inventory material layout and image display.
- Preserved the Nanoka, Lunaris, and placeholder image fallback order.

## Earlier versions

- Added merged live and latest character and weapon data.
- Added preview tagging, search, filters, and material images.

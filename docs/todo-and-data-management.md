# 待办与数据管理迭代记录

本轮从 `v2.3` 的 `523f682` 开始。保留首页布局、独立壁纸页面、托盘和本地记录的默认行为。通用应用进程归并、首页组件拖拽编辑两项留待后续讨论。

## 交付顺序和验证

文件位置默认从 `src/MiniWallpaper/` 算起。每一阶段均可用隔离的设置和测试数据库验证。

| 阶段与难度 | v2.3 的行为 | 本轮交付与主要文件 | 风险和验收场景 |
|---|---|---|---|
| 1 日历拖放 · 中 | 可拖动，缩放热区很小 | `Presentation/TodoDrag.cs`、`TodoView.xaml(.cs)`、`TodoView.Drag.cs`、`TodoTimeline.cs`、`TodoTimeline.Drag.cs` 实现跟手卡片、悬停进周、拖回月历、上下边缘调整和滚动 | 悬停 0.8 秒进入所选日期的周，拖回列表不改日期。检查跨列移动、上下滚动、连续缩放、取消和重叠确认 |
| 2 存储与升级保护 · 高 | 使用与待办共用 SQLite，无完整快照 | `Usage/UsageStore.cs`、`UsageStore.Backup.cs` 负责变更前快照、校验和恢复。后续阶段按版本扩展表 | 检查旧库首次打开、已提交的 WAL 数据、未提交事务、缺损备份、写锁回滚和恢复前副本 |
| 3 分类与标签 · 中 | 只有任务优先级 | `Todo/TodoItem.cs`、`TodoService.cs`、`Usage/UsageStore.Labels.cs`、`UsageStore.Todo.cs`、`MainWindow.TodoLabels.cs`、`MainWindow.Usage.cs`、`MainWindow.Todo.cs` 复用选色弹窗，任务独立保存单分类和多个标签 | 新建、改名、改色、移除后检查任务、应用分类和其他标签未变 |
| 4 检查清单 · 中 | 只有主任务状态 | `MainWindow.TodoSteps.cs`、`Usage/UsageStore.Steps.cs` 和待办服务支持逐项编辑、排序、勾选和进度 | 增删、上下移动、勾完全部后保存，确认主任务完成。手动恢复时保留前面已完成步骤，并检查原有时段 |
| 5 周期任务 · 高 | 只有单次任务 | `Todo/TodoRepeat.cs`、`Usage/UsageStore.Series.cs`、`UsageStore.Todo.cs`、`MainWindow.TodoRepeat.cs` 将规则、模板和单期状态分开 | 月末、闰年、隔周多选、最后一期、只改本期、修改后续、跳过、重复完成、重启后检查下一期提醒和历史 |
| 6 搜索和筛选 · 低 | 未安排、今天、全部待办、已完成、逾期、归档 | `Todo/TodoQuery.cs`、`MainWindow.TodoFilter.cs`、`Presentation/TodoView.xaml(.cs)` 增加即时标题与描述搜索、分类、标签、优先级、状态和安排日期组合筛选 | 清除筛选和零结果时日历计数不变，仍可打开详情。全部状态包括归档与跳过 |
| 7 排序 · 中 | 固定的计划时间顺序 | `Presentation/TodoView.Order.cs`、`Todo/TodoOptions.cs`、`Todo/TodoQuery.cs`、`Usage/UsageStore.Order.cs` 增加手动、截止、优先级、创建、完成状态排序 | 拖到另一行前后，重启检查顺序。排序不调整日历时段，已完成任务不可拖到时间轴 |
| 8 使用记录导出 · 中 | 固定近 7 天 CSV | `MainWindow.Export.cs`、`Usage/DataExport.cs`、`UsageService.cs`、`MainWindow.Usage.cs` 支持今天、近 7 天、近 30 天、自选或全部历史 | 与统计页共用本地日期切分、应用归并和隐私排除。检查跨午夜、边界日期、中文、引号、逗号、公式前缀和 UTF-8 BOM |
| 9 待办导出 · 中 | 暂无 | `MainWindow.Export.cs`、`Usage/DataExport.cs`、`MainWindow.xaml` 提供 JSON 和 CSV | 检查单期与系列关系、分类、标签、描述、子项状态、时间与归档历史。范围按安排日期，未安排项按本地创建日 |
| 10 数据管理 · 高 | 设置中可查看路径和清除时长 | `MainWindow.Backups.cs`、`MainWindow.xaml(.cs)`、`MainWindow.Preferences.cs`、`WallpaperSettings.cs`、`App.xaml.cs` 负责定时策略、目录、备份列表和恢复后重开 | 检查自动补做、数量限制、选择指定快照、取消恢复、成功重开和旧配置兼容，手动与保护副本不参与自动清理 |

## 数据库与恢复

使用原有 `usage.db`。首次遇到已有的低版本数据库，先用 SQLite 备份接口创建一致副本，写入默认的 `Usage\Backups`。备份失败时停止升级。各阶段在独立事务内修改表并更新 `PRAGMA user_version`，从已完成版本继续。空库按顺序初始化，比本程序新的数据库拒绝打开。

| 格式 | 表和字段 | 兼容策略 |
|---|---|---|
| 1–4 | 保留原有应用、使用区间、偏好、待办、提醒与归档列 | 沿用旧迁移顺序，保留任务 ID、完成时间与提醒去重依据 |
| 5 | `TodoCategories(id,name,color)`、`TodoTags(id,name)`、`TodoItemTags(item_id,tag_id)`、`TodoItems.category_id` | 原任务无分类和标签，删除分类置空，删除标签级联清理关联 |
| 6 | `TodoSteps(item_id,position,title,done)` | 按位置读取，任务删除时一并清理。原任务清单为空 |
| 7 | `TodoSeries(id,anchor_day,unit,frequency,weekdays,until_day,template)` 和 `TodoItems` 的 `series_id,occurrence_day,advanced,skipped_ticks` | 旧任务保持单次。系列与计划日唯一索引防重。星期掩码最低位为周日。模板保存默认内容，日期和完成状态按期保存 |
| 8 | `TodoItems.sort_position` | 未手排项按创建时间和 ID 稳定排列。排序模式存在 `settings.json` 的 `todo.sort` 中 |

完成、跳过或逾期后，在同一个事务内标记已推进并创建下一期。启动加载完成后和运行中的时钟检查都会推进到首个尚未逾期的实例，或到达重复规则的结束日。逾期的旧期保留未完成状态，之后可以补做。续期独立于提醒开关和免打扰。单次改期不移动原规则锚点。改规则时为本次及以后保存新版本，过往的完成、跳过记录保留。重新打开旧期再完成不会额外生成下一期。跳过项进入归档，完成时间留空。

`.mwbackup` 是本地 ZIP 容器，包含 SQLite 一致副本、设置文件和记录时间、版本、SHA-256 的清单。选择可信来源的文件。恢复先在临时位置核对摘要、数据库完整性、外键和可读性，再提示确认。原窗口退出前停止记录并保存数据，恢复前创建保护副本。配置文件以同目录临时文件替换，数据库交由 SQLite 事务写入，数据库写入失败时恢复原配置。恢复后重新创建主窗口，重新读取服务、设置和数据。备份包含程序设置和壁纸引用，视频、壁纸库及 Windows 的系统级启动项不随备份迁移。

自动备份默认关闭，启用后可选每天、每 7 天或每 30 天，保留 1 至 100 份。程序运行期间每 30 分钟检查，启动时补做错过的周期。自动清理只处理所选目录内符合本程序命名及清单格式的自动备份。更换目录保留原目录的文件，旧文件可用「浏览…」恢复。

## 复验入口

- 列表输入标题、添加两条子任务后按 `Ctrl+Enter`。在详情中改标题和日期，取消应保留原速记，再保存只创建一条。展开列表、勾选和撤销后检查详情与持久化进度。周视图确认 24 小时刻度、当前时间线和已完成开关。月历停留 800 毫秒进入周视图，拖回列表恢复月历。
- 在仓库根目录运行 `dotnet run --project tools/UsageProbe/UsageProbe.csproj -c Release -- --self-test`。其中 `StorageChecks.cs`、`TodoChecks.cs`、`ReminderChecks.cs`、`OverdueChecks.cs`、`ManagementChecks.cs`、`BackupChecks.cs` 覆盖升级、时长、提醒、排序、重复、导出和恢复。
- 使用 `--check-windows` 运行原有的 Win32 输入、前台进程和锁屏电源通知检查。
- 在隔离目录运行 WPF 验证时，按上表分别检查默认与紧凑布局、日历拖放、编辑弹窗、设置和恢复重开。测试使用独立数据库、设置和壁纸库。

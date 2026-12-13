# OpenCodex 可读性整体调整方案

> 文档状态：本轮已批准范围实施完成，仓内回归验收通过；Core/Proxy/MultiAgent、前端 F0/F1/F2/F3/F4、Canonical 唯一中介、Tools 与六方向 SSE 均已归档。最终后端 2767、Node 110、Vitest 699、E2E 58 项全部通过。真实上游、PostgreSQL/Redis 多实例及桌面壳等平台验证未执行，不属于本次完成声明。
> 整理日期：2026-12-09。
> 核对基线：`2d7f8d0858c2dbecf6b0d1bc7e278a2587d7573c`。
> 来源：用户提供的《OpenCodex 可读性整体调整方案（分册）》。
> 文档化阶段：保存并细化方案，核对主要热点、接口和测试入口；该阶段未修改业务代码。
> 当前实施基线：`acda553`，已通过 `git pull --ff-only` 同步 `origin/main`。

本文保留原方案的范围、任务编号、分册结构和推荐方向，并补充实施约束、兼容性风险、测试要求及审阅修订。前六册保留方案与历史决策口径，实际完成状态以“实施记录”和最终范围矩阵为准；不能仅凭候选条目推断实施完成。

### 目标执行授权

2026-12-12 用户在本轮范围核对后明确回复：“批准所有单元”。本轮所有既定范围内单元已获批准；继续逐单元说明目标、文件和风险后实施，不再重复请求批准。每单元最多 3 个文件，包含测试与文档；现有工作树作为续作基线，不能仅凭文件存在将待验收单元标为完成。该授权不扩展到本文排除事项或新的业务行为变更，不修改 `AGENTS.md`。

此前用户指令：“批准所有改动，你放到目标里，不要每次问我。”这项历史授权覆盖本文已经确认的总目标和范围；本轮执行以以上 2026-12-12 的最新明确批准为准，不修改 `AGENTS.md` 的长期规则。

2026-12-10 用户重新明确批准本方案范围内全部改动，并要求遵从第一性原理、奥卡姆剃刀和正向编程。后续逐单元说明目标、文件、风险后直接实施；优先消除重复事实来源，不增加无意义封装或内部兜底。必要的外部边界校验及既有容错属于冻结契约，不能借此授权自动删除或收紧。

执行目标：完成本方案的 Canonical 唯一中介及其余已纳入单元，保留已确认的九项架构选择和行为冻结；每单元最多 3 个文件，编码前说明目标、文件、风险，随后直接实施、测试和记录，不再重复索要批准。

授权不扩大到渠道配置强类型化、Query 接入、行为严格化、数据库/缓存策略改造、部署、线上数据操作或公开契约破坏。发现新的不兼容问题、需要外部敏感操作或必须变更上述边界时，说明具体问题，不以总体授权绕过安全限制。

目标工具不能修改既有目标正文，本文作为目标的持久执行补充。此前激活操作受工具限制；用户已将目标设为 active，随后通过 `get_goal` 核实状态为 `active`，持续执行，不再因逐单元确认停下。

相关文档：

- [已实现逻辑](implemented-logic.md)：用于确认当前业务契约，不能为了重构而改变既定行为。
- [未实施事项与待决策](unimplemented-plans.md)：已有缺陷、功能缺口和缓存治理等独立事项；不与本方案自动合并。
- [前端架构说明](../frontend/ARCHITECTURE.md)：现有目录、状态、生命周期和依赖规则；本文涉及的修订仍需单独批准。
- [协议转换需求](../prd/08-protocol-conversion.md)、[路由与可靠性需求](../prd/07-routing-and-reliability.md)、[测试与验收](../prd/16-testing-and-acceptance.md)：回归边界参考。

## 阅读导航

- [审阅结论与必要修订](#审阅结论与必要修订)
- [第 0 册：范围、原则与非目标](#第-0-册范围原则与非目标)
- [第 1 册：清理、合并与迁移清单](#第-1-册清理合并与迁移清单)
- [第 2 册：后端 Core、Proxy 与 MultiAgent](#第-2-册后端-coreproxy-与-multiagent)
- [第 3 册：ProtocolConversion](#第-3-册protocolconversion)
- [第 4 册：前端](#第-4-册前端)
- [第 5 册：横切标准与验收](#第-5-册横切标准与验收)
- [第 6 册：落地顺序与依赖](#第-6-册落地顺序与依赖)
- [决策登记](#决策登记)
- [实施单元模板](#实施单元模板)
- [实施记录](#实施记录)
- [本次文档化的检查与边界](#本次文档化的检查与边界)

## 审阅结论与必要修订

### 1. 核心判断

原方案方向基本合理：主要问题不是注释数量不足，而是职责过度集中、相似逻辑重复、状态所有权不清和协议入口语义容易误读。优先缩短理解路径，再给稳定边界补充注释，比全库机械补注释更有价值。

本方案应明确定位为**行为保持型的可读性重构**，而不是性能优化、协议收紧、数据访问治理或功能改造。文件变短不等于性能变好，也不等于复杂度下降；验收应关注读者能否找到职责、状态和失败处理落点。

### 2. 已核实的热点与证据口径

| 热点 | 当前核实结果 | 原方案判断 | 说明 |
|---|---|---|---|
| `ModelCatalogService.cs` | 3754 行 | CRUD、导入导出、计价、代理目录混在一起 | 行数与原方案一致 |
| `ProxyEndpointService.cs` | 全文件 1045 行，`ProxyAsync` 从第 84 行开始 | 长方法混合编排、attempt、failover 和收尾 | 原方案约 612 行指方法估算，不是全文件；本次未独立重算方法长度 |
| `ChannelsView.vue` | 2909 行 | 模板重复、编辑与诊断编排集中 | 行数与原方案一致 |
| `ProtocolConverter.Tools.cs` | 1024 行 | 工具定义、名称和 choice 职责混杂 | 行数与原方案一致 |
| `SseStreamConverter.Chat.cs` | 全文件 910 行 | 多层 Events 入口和长 Frames 状态机 | `ChatToResponsesFrames` 从第 56 行开始；文件长度不能当作方法长度 |
| `SseStreamConverter.Messages.cs` | 全文件 939 行 | 与 Chat 出站存在相似 Emit/Ensure 结构 | `MessagesToResponsesFrames` 从第 56 行开始 |
| `MultiAgentResponseService.WebSocket.cs` | 全文件 464 行 | 原方案估算单方法约 428 行 | 本次只核实全文件长度和会话处理结构，未独立重算方法长度 |

原文提到“约 631 个 C# 源文件、前端约 196 个源文件、公开方法中文注释覆盖率约 3.5%”。这些是**原方案的历史统计**，本次没有复算统计口径，不作为当前全库审计结论或验收基线。若后续用覆盖率衡量效果，须先定义目录、生成文件排除项、方法识别方式和统计脚本。

### 3. 实施前必须修正的八项问题

| 编号 | 原方案中的风险 | 核对与修订建议 |
|---|---|---|
| R1 | “行为冻结”同时要求拒绝坏导入、坏帧并移除容错 | 严格化属于行为变更。先保持现有容错、返回值和错误语义；是否收紧另列决策及复现测试，不混入移动文件的提交 |
| R2 | 把 `submitLogFilters` 归为纯透传 | 当前函数会检查自定义时间范围并发出警告，返回 `false`；不能直接删除。`handleLogPageSizeChange` 也有 `Number(size)` 转换。只删除核实后的纯透传 |
| R3 | `[FromQuery] LogFilterCriteria` 可以直接替代七段参数映射 | 现有 URL 为 `request_id`、`upstream_model` 等 snake_case，DTO 属性为 PascalCase。不能假定绑定器自动去掉下划线；应在 API 层显式映射 query 名称并做真实 HTTP 绑定测试 |
| R4 | 原表中的每单元都能满足最多 3 个文件 | `Tools` 原文件拆为三个新文件至少涉及 4 个生产文件，尚不含测试；JS 改 TS 还会牵连消费者。原表是候选边界，实施前必须按全部改动路径重新拆分 |
| R5 | 新增 `RecordAttemptAsync(snapshot)` 就能消除 attempt 日志重复 | 当前已有 `WriteChannelAttemptLogAsync`，并有多个调用点。应先核对重复的是“日志数据构造”还是“落盘流程”，优先收敛已有边界，不再叠一个等价包装 |
| R6 | 每方向 SSE 只保留一个公开入口，直接删其余 Events 包装 | 部分重载承载默认参数、行到事件解析、序号或输出索引初始化。删除前必须扫描生产和测试调用；单行入口若有兼容价值，不属于无意义封装 |
| R7 | 只有 Model Catalog batch 的 toast 边界需要处理 | 实际 providers、models、editor、import 等 composable 也直接使用 `ElMessage`。需要先确定统一提示策略；不能只改 batch 就声称全模块已统一 |
| R8 | 行数上限与“触碰即 TS”都是不加条件的硬门禁 | 行数是预警目标，不是机械拆分指标。类型迁移受共享契约、全部消费者和测试数量约束；跨模块冻结扩展名的 JS 不能直接改名 |

上述修订是审阅建议，不代表已批准改代码。原方案的任务编号继续保留，便于追踪和逐单元确认。

### 4. 更稳妥的执行路径

1. 确定行为契约和测试入口，先做可验证的纯清理。
2. 对高风险热点先补特征测试，再迁移职责；不同时改变异常、计费、重试或流终态。
3. 优先复用现有服务、组件和 composable；只有稳定的共同语义才提取共享实现。
4. 文件拆分、严格校验、JS/TS 迁移尽量分开，避免一次提交同时改变组织方式与运行行为。
5. 以“本单元能编译、可测试、可独立回滚”为边界，不以原表的名称或行数硬切。

## 第 0 册：范围、原则与非目标

### 0.1 原始问题与目标

目标是降低维护人员理解和修改代码的成本，具体包括：

- 读到 Controller、服务、attempt 和协议转换时，能按名称找到下一步职责。
- 同一业务字段映射、失败处理和关闭确认只有清晰的事实来源。
- 页面负责组合，展示组件负责渲染，状态逻辑负责状态，不互相隐藏业务入口。
- 错误与终态可以追踪，不靠空 catch、默认实体或伪空成功掩盖失败。
- 每次变更可验证，已有路由、权限、计价和协议兼容行为可追溯。

不以提高注释覆盖率、减少文件行数或增加抽象数量本身作为完成目标。

### 0.2 建议纳入的范围

| 范围 | 路径 | 关注点 |
|---|---|---|
| 后端业务服务 | `opencodex_proxy/src/Libraries/OpenCodex.Core/Services/` | Model Catalog、渠道映射、观测查询、诊断 |
| 代理热路径 | 上述目录下 `Proxy/` | 编排、单次尝试、failover、日志与资源收尾 |
| 多代理运行时 | 上述目录下 `MultiAgent/` | 主循环、生命周期、状态和会话存储 |
| 协议转换 | `opencodex_proxy/src/Libraries/OpenCodex.ProtocolConversion/Protocols/` | 工具转换、双轨表示、六方向 SSE |
| API 表层 | `opencodex_proxy/src/Presentation/OpenCodex.Api/` | 重复 query 映射、WebSocket 会话边界、过薄适配 |
| 前端 | `frontend/src/modules/`、`frontend/src/shared/` | Channels、Logs、Model Catalog 和未保存关闭保护 |

CoreBase 接口、DTO、依赖注入装配及测试文件可能因上述边界调整而被触及，但必须在具体单元文件清单中明确说明，不视为隐含授权。

### 0.3 暂不纳入

- EF Migrations、Designer、Snapshot。
- `frontend/dist`、临时目录、构建产物和生成代码。
- 独立的“测试代码可读性专项”；测试只随对应生产边界小步调整。
- Domain 实体层全面重构。
- 渠道 `Dictionary<string, object?>` 强类型化，除非另立专项。
- Rust/Tauri 全面治理；涉及桌面关闭行为时仅核实相关契约。
- 性能、缓存失效、SQL 下推、日志留存、数据库结构或计费规则变更。
- 为了符合架构文档而强行全站接入 TanStack Query。

### 0.4 四条规范的具体含义

| 规范 | 落地方式 | 禁止或限制 |
|---|---|---|
| 正向编程 | 外部边界集中校验，内部代码依赖明确契约，失败显式传播 | 不新增空 catch、失败后伪造实体或把损坏响应当空列表成功 |
| 中文 XML/JSDoc | 给本单元触及的非平凡方法说明意图、边界和关键约束 | 不复述参数名称，不给简单透传堆长注释，不全库批量灌注释 |
| 按设计职责拆解 | 按导入、计价、Emit、Attempt、会话等实际职责拆分 | 不按行数腰斩，不抽出没有业务意义的小步骤来凑指标 |
| 禁止非必要封装 | 优先保留已有边界，真实重复且/语义稳定时共享 | 不增加等价默认参数包装、不在 View 中机械包一层 composable 调用 |

“重复至少两处”是考虑共享的信号，不是自动提取的充分条件；两个方向结构相似但协议语义不同，仍可保留独立实现。

已有 `ArgumentNullException.ThrowIfNull`、入口空值校验及有明确意义的兼容降级，不因“正向编程”而自动删除。关键是边界是否必要、失败是否可见，不是消灭所有条件分支。

### 0.5 协作与实施约束

- 编码前给出本单元方案；本轮按“目标执行授权”直接实施，不再重复询问，留档本身不构成额外范围授权。
- 每个可执行单元最多修改 3 个文件，包含新增、删除、测试、装配和文档文件。
- 重命名须列出旧、新路径和全部消费者，不能用“只是改扩展名”绕过文件清单。
- 超过 3 个文件，先拆成更小单元，分别说明目标、文件、风险和依赖。
- 每个单元必须可编译、独立可测、可回滚；不能靠留下未接入的代码来满足文件数。
- Bug 优先写失败测试或最小复现步骤，再修复，再确认测试通过。
- 不修改用户已有变更，不顺带重构无关模块，不自动提交或发布。
- 不将当前任务的普通纠正写入 `AGENTS.md`。

### 0.6 行为冻结范围

| 契约 | 默认不变的内容 |
|---|---|
| HTTP | 路由、query 名称、默认值、状态码、错误结构、权限 |
| 路由 | 候选顺序、预算、容量、熔断、亲和、视觉转移与 failover 条件 |
| 流式 | 帧顺序、事件名称、输出 ID、序号、usage、工具映射和终止规则 |
| 计费 | 价格选择、峰谷时刻、单位、精度、缓存失效、日志快照 |
| 导入 | 版本、覆盖/增量语义、已有字段保留、事务和失败返回 |
| 前端 | 草稿、选择、分页、URL、提示时机、权限和主要视觉表现 |
| 多代理 | 状态序列化、取消、等待、并发、工具调用映射和持久化格式 |

发现现有行为错误时，记录为独立问题；不能借“可读性调整”悄悄修复。

## 第 1 册：清理、合并与迁移清单

### 1.1 删除或内联的候选

| 项目 | 当前落点 | 建议动作 | 保留条件与测试 |
|---|---|---|---|
| `ApplyCompat` | `ChannelDiagnosticsService.Compat.cs`，调用在主文件 | 调用处直接使用现有 rewriter，删除 Compat partial | 保持 `.Payload` 选择与调用参数不变；跑诊断兼容和日志测试 |
| SSE `*Events` 多层包装 | 六方向 `SseStreamConverter.*.cs` | 先画调用链，再减少无职责的中间层 | 公开兼容入口、解析职责和参数默认值有价值时保留 |
| `AnthropicToolsToCanonical(tools)` | `ProtocolConverter.Tools.cs` | 调用点显式传 `null`，移除仅默认第二参数的私有包装 | 先扫描调用点，保证 MCP 输入处理不变 |
| `ToolChoiceToResponses` 末尾重复分支 | 同文件，`allowed_tools` 分支和最终返回均 `DeepCopy(choice)` | 删除等价分支 | 保留深拷贝和未知 tool choice 兼容行为 |
| Logs 纯透传 | `LogsView.vue` | 核实后让模板或生命周期直接调用 composable | `refreshLogPageData`、`resetLogFilters` 等可评估；`submitLogFilters` 不可直接删 |
| `deleteModel` 别名 | `ModelCatalogView.vue` | 模板直接调用已有 `removeModel` | 保持函数上下文、参数和异步错误处理 |

Logs 中有校验、提示、类型转换或状态推进的函数不属于纯透传。自动补全中固定 field 或 scope 的函数也可能是有意义的事件适配，不按“只有一行”直接删除。

### 1.2 应合并的稳定重复

| 重复区域 | 建议唯一落点 | 实施边界 |
|---|---|---|
| `SaveSingleChannel` 与 `MergeChannelsIntoStore` 字段映射 | `ApplyValidatedChannelToEntity` 或等价现有私有方法 | 只合并已校验后的赋值，不混合创建、权限、覆盖与失效 |
| Proxy attempt 多分支日志数据构造 | 复用 `WriteChannelAttemptLogAsync`，必要时引入清晰快照 | 先识别重复字段，不新增同职责的第二层日志服务 |
| Observability 七段 `LogFilterCriteria` 映射 | API 层明确 query 绑定或统一映射 | 保留 snake_case、字符串解析和端点允许字段差异 |
| `NormalizeJsonValueForChat` 与 `NormalizeJsonValueForMessages` | `NormalizeJsonValue` | 比较递归、容器、数值与 null 行为后再合并 |
| Chat/Messages 到 Responses 的 Emit/Ensure | `ResponsesOutboundEmitter` | 只共享 Responses 出站规则，来源协议判断仍在各自转换器 |
| 多页 `confirmDiscardChanges` | `confirmDiscardDraft`、`bindDirtyBeforeClose` | 统一确认机制，不统一不同页面的脏判定和提交状态 |

### 1.3 文档与注释噪音

1. Channels 和 Logs 中已核实存在“路由仍注入 api/权限/active”的过渡注释，与当前架构规则不符，应在对应清理单元删除。
2. 原方案将三个 View 一并列入扫描范围；Model Catalog 是否有同类过期注释，以实际扫描为准，不强行修改。
3. `frontend/ARCHITECTURE.md` 将服务端数据事实来源描述为 Query，但当前核实的生产 `useQuery` 落点主要在 dashboard 统计。
4. 推荐先明确“已接入 Query 的模块使用 Query；其他模块沿现有数据 composable 管理快照”，不要为满足文档文字而硬改数据层。
5. 是否修订架构文档、是否试点 Logs Query，见决策 D3；本次不修改该文档。

### 1.4 JS/TS 与测试并轨

现有候选包括：

- `channels/state/channelTestState.js` 与 `channelDiagnostics.ts` 的关联状态逻辑。
- 同模块 node:test `*.test.js` 与 Vitest `*.spec.ts` 的并存。
- `logs/state/logTps.js` 与 `logTps.test.js`。

规则建议：

- 不新增 `.js` state；新纯逻辑使用 TypeScript。
- “触碰即迁”仅在边界明确、消费者数量可控、无冻结导出契约时执行。
- node:test 与 Vitest 共存本身不是缺陷，不为了统一后缀而重写所有测试。
- 迁移必须保留既有用例、断言和发现范围；不能只换扩展名导致测试不再运行。
- 架构文档明确冻结的跨模块 `modelEditorState.js`、`pricingOffPeak.js` 导出名与扩展名，不自动纳入改名。

## 第 2 册：后端 Core、Proxy 与 MultiAgent

### 2.1 目标职责结构

以下是目标职责示意，不代表每个名字都必须建成新类、接口或目录：

```text
ModelCatalog/
  ModelProviderCatalog
  GlobalModelCatalog
  ChannelModelCatalog
  ModelCatalogImportExport
  ModelPricingCalculator
  ProxyModelCatalogBuilder

Proxy/
  ProxyEndpointService          请求级编排与最终收尾
  ProxyRouteAttemptExecutor     单个候选的一次尝试
  ProxyFailoverPolicy           保留已有决策边界

MultiAgent/
  Runtime                      主循环与命名阶段
  Lifecycle                    状态推进

Api/Services/
  ResponsesWebSocketSession    API 传输会话边界
```

特别注意：`MultiAgentResponseService.WebSocket.cs` 当前在 API 项目，WebSocket 会话提取默认也在 API 层，不为了目录美观把传输依赖搬进 Core。

Model Catalog 拆分优先维持 `IModelCatalogService` 外部契约。新增类是否需 DI、接口是否真正有复用价值，在具体单元中判断，避免把一个大服务变成一组互相透传的薄服务。

### 2.2 C0：低风险清场

| 单元 | 候选文件 | 目标 | 风险与验证 |
|---|---|---|---|
| C0.1 | `ChannelDiagnosticsService.Compat.cs`、`ChannelDiagnosticsService.cs` | 内联 `ApplyCompat` 并删 partial | 低；验证 rewriter 返回值、诊断完成事件和日志 |
| C0.2 | `ObservabilityController.cs`、`IObservabilityQueryService.cs` 中 DTO、绑定测试文件 | 收敛七段重复参数映射 | 中；真实 HTTP 验证 query、默认值和权限，直接方法调用测试不够 |
| C0.3 | `ProxyEndpointService.cs` | 只修缩进、补关键中文 XML | 极低；无逻辑 diff，编译及 Proxy 测试 |

C0.2 不建议把 MVC 属性加进 CoreBase 来服务 API 绑定。现有 `LogFilterQuery.cs` 是另一组 CoreBase DTO，应先理解与 API `LogFilterCriteria` 的职责差异，不先扩大成全 DTO 治理。

C0.3 与后续 Proxy 大改可能产生冲突；若很快实施 C2，可把局部格式整理随 C2 进行。不要仅为行数指标做全文件格式化。

### 2.3 C1：Channel 字段映射

| 单元 | 候选文件 | 目标 | 风险 |
|---|---|---|---|
| C1.1 | `ChannelService.cs`，必要的现有或新增测试文件 | Save/Merge 共用已校验字段映射 | 中，涉及创建、更新与导入 |

建议步骤：

1. 列出两个路径共有字段、仅创建字段、仅覆盖字段及 owner/ID 的来源。
2. 补充创建、普通更新、合并导入和覆盖导入的特征测试。
3. 提取字段赋值，不改变校验时机、权限和事务。
4. 检查渠道路由缓存、模型缓存与价格缓存的失效时机。
5. 对比重构前后的实体快照和失败返回。

不在此单元删除 `request is null` 分支或改成领域异常。若当前空值处理确需纠正，先说明入口契约与 API 返回差异，另列行为变更。

### 2.4 C2：Proxy 热路径

| 单元 | 候选文件 | 目标 | 风险 |
|---|---|---|---|
| C2.1 | `ProxyEndpointService.cs`、新 `ProxyRouteAttemptExecutor.cs`、对应测试 | 将 attempt 内核与请求级编排分离 | 高，影响代理主链 |
| C2.2 | `ProxyEndpointService.cs`、必要时 `ProxyFailoverPolicy.cs`、对应测试 | 收敛 attempt 日志快照与失败决策接口 | 高，不能改 failover 或日志语义 |
| C2.3 | `ProxyLogService.cs`、对应测试 | Complete/Write 共享 RequestLog 字段填充步骤 | 中，影响审计与计费快照 |

上述文件只是候选；若 DI 注册、接口或多套测试都需改，先进一步拆单元。

`ProxyAsync` 的目标阅读顺序：

```text
PrepareRequestAndBudget
OrderAndFilterCandidates
ExecuteRouteAttempt
HandleAttemptFailure
FinalizeOrRethrow
```

这些名字表达阅读阶段，不要求机械创建五个类或五层函数。已有清晰方法应复用。

职责边界建议：

- 请求级持有：预算、候选序列、跨 attempt 状态、最终结果、主日志与最终清理。
- attempt 级持有：当前渠道请求准备、协议转换、上游调用、单次响应处理、单次 usage 与终止原因。
- failover policy 决定是否换候选；日志记录不能反过来决定重试。
- 共享状态要显式表达，尤其视觉转移已失败路由、工具映射、是否已有有效流输出。
- 不因提取类而复制可变字典、扩大正文缓冲、延长资源生命周期或改取消令牌传播。

必须覆盖的回归：

- 第一候选成功、失败后切换、全部失败、无匹配候选、容量不足、熔断跳过。
- 已有有效流输出后不能错误 failover；尚无有效输出时遵守原策略。
- 上游异常、客户端取消、总预算超时、终态缺失。
- 容量租约和流资源在成功、失败、取消路径均恰当释放。
- attempt 日志不丢失、不重复，父子关联与最终主日志一致。
- 视觉转移去重、会话亲和与计费快照不变。

### 2.5 C3：Model Catalog 按职责拆分

| 单元 | 候选生产文件 | 目标 | 风险 |
|---|---|---|---|
| C3.1 | `ModelCatalogService.cs`、新 `ModelCatalogImportExport.cs` | 先移出 Import/Export，原文估算 Import 约 323 行 | 中高，事务与覆盖语义 |
| C3.2 | 主服务、上一阶段相关文件或新 `ModelPricingCalculator.cs` | 提取计价计算与规则选择的明确职责 | 中，结果必须精确相同 |
| C3.3 | 主服务、新 `ProxyModelCatalogBuilder.cs` | 提取 `/models` 目录组装 | 中，可见性与排序 |
| C3.4+ | 主服务、逐个 Provider/Model/ChannelModel 相关文件 | CRUD 按稳定边界进一步拆 | 中，不一次性建整套服务层 |

每个单元需另外计入测试、接口和装配文件。C3.2/C3.3 不是在 C3.1 的文件清单上无限累加，每次重新明确实际路径。

重点不变量：

- 导出版本、字段、导入增量/覆盖与远端同步边界不变。
- 失败时不出现半写数据；保留既有事务与异常转换。
- Provider 排序、精确/前缀/通配匹配、优先级与渠道覆盖不变。
- 峰谷计费的时刻、时区、单位和小数精度不变。
- 缓存版本和失效触发点原样保留；不顺带迁成无过期缓存。
- 目录可见范围、能力、模型名称和排序不变。

原方案提出禁止空 `catch (JsonException)`、`provider ?? new ModelProvider()`。方向可保留，但执行时需分清“合法的新建 provider”与“失败后的伪默认”。严格失败或 `TryParse` 新契约另行批准，不混在提取 Import/Export 的提交。

### 2.6 C4：MultiAgent

| 单元 | 候选生产文件 | 目标 | 风险 |
|---|---|---|---|
| C4.1 | `MultiAgentRuntime.cs`、`.Lifecycle.cs`，必要的状态定义文件 | 主循环拆命名步骤，评估 Status 字符串 | 高 |
| C4.2 | API `MultiAgentResponseService.WebSocket.cs`、新 `ResponsesWebSocketSession.cs` | 将连接状态与读写循环收进会话边界 | 高 |
| C4.3 | `NativeClientSessionStore.cs`，必要的相关 partial | 收敛锁模式，明确 manifest 读取失败 | 高 |

C4.1 若同时需第三个状态文件和测试，会超过预算，应分为“主循环提取”与“状态表示迁移”。enum 不能直接改变线上的 JSON 字符串和磁盘 manifest 格式。

C4.2 先列出连接状态：活动 response、已完成 ID、注入队列、取消源、写入串行化和连接关闭。核实谁拥有、谁清理，避免把大量闭包原封不动装进新类而没有降低理解成本。

C4.3 必须保证锁顺序、异步等待、原子写与失败恢复行为不变；manifest 从容错改为抛错属于另一个行为决策。

测试重点：spawn/fork/wait/resume/close、重复工具调用、超时与取消、流终态、WebSocket 注入和断连、会话读写并发、损坏 manifest。

### 2.7 C5：Observability 与 Diagnostics

| 单元 | 候选生产文件 | 目标 | 风险 |
|---|---|---|---|
| C5.1 | `ObservabilityService.cs`、新 `ObservabilityStatsQuery.cs` | Summary/Timeseries 等聚合职责分离 | 中，SQL 与统计口径 |
| C5.2 | `ChannelDiagnosticsService.cs`、`.Values.cs`、`.Guard.cs` | 合并过碎职责、明确 terminal SSE | 中，若新增测试需再拆 |

C5.1 先保留查询表达式及 provider 行为，不借提取修复 attempt 统计口径或 SQL 性能问题。相关遗留事项仍归 `unimplemented-plans.md`。

C5.2 保持诊断与普通代理的有意差异：真实上游状态与原文、`channel_test.completed`、日志粒度。不将“统一 terminal”理解为拉平两个业务流的事件名。

### 2.8 后端注释策略

- 先拆清职责，再对本单元新增或实质修改的方法补中文 `/// <summary>`。
- 公开契约、关键 private 和生命周期方法优先写清“做什么、不做什么”。
- 必要时记录取消、资源所有权、事务边界及非显然不变量。
- 不批量为原方案所称的约 1582 个方法灌注释；该数量同样是原文统计，未复核。
- 纯格式改动不自动升级为“给全文件每个方法补注释”。

## 第 3 册：ProtocolConversion

### 3.1 问题画像

- `ProtocolConverter` 有较多 partial；原方案估算约 22 个，数量不作为硬指标。
- `Tools.cs` 为 1024 行，名称、定义、choice 等可按职责分离。
- 六个方向 SSE 存在长 Frames 状态机和多层 Events 包装。
- Chat/Messages 到 Responses 的出站构造相似，但来源协议的完成、工具与思考语义不同。
- Dictionary 图与 `Canonical*` 强类型表示并存；这是独立架构债，不是顺手改名能解决。
- `ConvertResponse` 的 `sourceProtocol`、`targetProtocol` 实际代表客户端和上游协议，容易按数据方向读反。

当前已核实：`ConvertResponseCore` 从 `targetProtocol` 读入 canonical，再向 `sourceProtocol` 输出。只改参数名可澄清语义；不能未经调用链核对交换实参顺序。

### 3.2 原任务与修订拆分

| 原单元 | 原目标 | 修订后的可执行方向 | 风险 |
|---|---|---|---|
| P0.1 | Tools 拆为 ToolWireNames/ToolDefinitions/ToolChoice | P0.1a 先在原文件清理重复；P0.1b/c/d 每次提取一种稳定职责并配测试 | 中高，避免一次至少 4 个生产文件 |
| P0.2 | Chat SSE + `ResponsesOutboundEmitter` | Chat 转换器、新 Emitter、测试；先保持所有入口 | 高，流帧与状态所有权 |
| P0.3 | Messages SSE 复用 Emitter | Messages 转换器、必要的 Emitter 修改、测试 | 高，来源语义不能同质化 |
| P0.4 | 反向 SSE + Shared 合并重复 | P0.4a 先在两个反向文件合并 NormalizeJson；其他 captured/谓词分别核实 | 中高，共享文件加测试可能超预算 |
| P1.1 | Request ToCanonical/FromCanonical 降嵌套 | 按转换方向逐步调整，Anthropic 分支另审 | 高，不能收紧 payload 兼容 |
| P1.2 | Response 对称拆分 | 保持模型恢复、tool mapping、text format 语义 | 高 |
| P1.3 | `ConvertResponse` 参数澄清 | 优先改成 `clientProtocol`/`upstreamProtocol`，不交换顺序 | 中，命名参数调用和 owned 路径需扫描 |

原方案的新名字 `ToolWireNames` 不能覆盖或重复现有 `ProtocolConverter.ToolNames.cs` 职责，提取前必须核对已有名称模块。

### 3.3 SSE 共享边界

`ResponsesOutboundEmitter` 可考虑负责：

- Responses 事件序列号、输出索引、输出项 ID 的一致生成。
- output item/content part 的开始与结束配对。
- 通用文本或参数 delta 的出站帧构造。
- 终态事件的公共结构，但完成原因的判断由来源转换器提供。

不应负责：

- 同时解析 Chat 和 Messages 的上游 payload。
- 决定坏帧是跳过还是失败。
- 跨请求共享可变状态。
- 在转换器之外引入新的大缓冲或重复累积正文。
- 将六个方向塞进一个带大量模式参数的万能状态机。

先明确 Emitter 是每次转换独立实例还是其他既有模式。若共享结构只覆盖少量稳定规则，优先小范围提取，不为了消除所有相似代码扩大抽象。

### 3.4 入口校验与坏帧策略

原方案的“缺 choices 就 BadRequest”不能泛化到所有协议、所有帧。Chat usage-only chunk、Messages 生命周期事件、Responses 终态都需要各自的合法形状判断。

建议区分：

| 输入种类 | 原则 | 本轮默认 |
|---|---|---|
| 客户端请求 | 在对应协议入口校验，使用现有客户端错误契约 | 不新增未经批准的严格规则 |
| 上游合法非数据帧 | 按协议识别并继续，不视为坏帧 | 保持既有处理 |
| 上游格式损坏 | 明确区分失败、兼容跳过和终止 | 先保留行为并补特征测试 |
| 未知扩展字段/事件 | 根据兼容契约保留或忽略 | 不自动当作非法 |
| 流已开始后异常 | 用现有流错误/终止路径 | 不假定还能返回新的 HTTP 400 |

若后续批准容忍坏帧，`SkipMalformedFrame` 应有明确分类及必要计数/日志；是否新增计数、日志和成本需另审，避免每个坏帧写大段敏感原文或造成日志洪泛。

### 3.5 中间表示的架构选择

| 选项 | 含义 | 主要代价 |
|---|---|---|
| A：冻结 Mapper | 生产以 Dictionary 图为主，Canonical 门面只做薄适配 | 保留弱类型路径，需要确认所有现存消费者 |
| B：强类型唯一中介 | 本轮逐步以 Canonical 为唯一中间表示，退役独立的 Dictionary 转换路径 | 涉及完整协议矩阵、工具、多模态、扩展字段和性能验证 |
| C：本轮不动双轨 | 只去重复、拆职责和补注释 | 暂时保留设计债，但降低本轮风险 |

原方案建议 C + 有测试保护的 P0。用户现已明确选择 **B**，因此本轮不能以“保留双轨并完成 P0”作为协议架构目标的完成标准。以下 Canonical 专项是新增的必要实施范围；具体单元设计和开工仍需批准。

### 3.6 协议回归矩阵

- 六个跨协议方向：Chat→Responses、Messages→Responses、Responses→Chat、Responses→Messages、Chat→Messages、Messages→Chat。
- 三个同协议短路：Chat→Chat、Messages→Messages、Responses→Responses。
- 非流式与流式文本、工具定义、tool choice、工具调用 ID/名称/参数、思考、图片、多模态和 usage。
- 空内容、usage-only、未知扩展、取消、上游错误、缺少终态和重复终态。
- 参数拆成多个 delta、多个并行工具、输出索引和序列初始值。
- 转换前后按协议契约比较结构与事件顺序，不能只验证拼接后的文本相同。

性能只做回归观察：避免不必要的深拷贝和缓冲增长，不在本文承诺新的吞吐提升。

### 3.7 已确认的 Canonical 唯一中介目标

选择依据：用户在第一组问题中回复 `1.B`、`2.A`、`3.A`，对应 D2、D3、D6。

方案制定时核实的依赖（历史基线，当前进度见实施记录）：

- `ProtocolConversionFacade.ToCanonicalRequest` 先生成 Dictionary 图，再通过 `CanonicalModelMapper` 构造强类型请求。
- 门面的请求出站又通过 `ToRequestGraph` 返回图表示，由 `ConvertFacadeCanonicalRequest` 复用旧转换流程。
- 响应门面同样通过图映射与旧 `ToCanonicalResponse`/`FromCanonicalResponse` 实现转换。
- 代理热路径调用 `ProtocolConverter.ConvertOwnedRequestWithMetadata`，不能只改门面而不接入实际生产路径。

目标边界：

```text
协议入站读取
  -> Canonical 强类型请求、响应或流状态
  -> 协议出站写入
```

线上的 JSON 对象、协议边界字典以及无损保留扩展所需的原始快照可以存在；需要退役的是**独立维护的字典中间表示转换规则**，而不是删除所有 Dictionary 类型。

必须保留：

- 当前协议字段、工具名称与调用 ID、命名空间、参数原文、思考与多模态内容。
- 同协议透传的扩展字段和既有短路语义；类型统一不授权重写不必要的线上格式。
- owned 请求的所有权和隔离、取消、预算、工具映射、流终态与输出顺序。
- 当前错误结构及容错；不能因为类型解析新增拒绝未知字段、坏帧或坏导入的规则。
- 已有图路径无法直接表达的语义应补进强类型模型，而不是删字段来让迁移测试通过。

候选拆分如下，尚未构成任何具体单元的开工批准：

| 候选专项 | 目标 | 风险与验收 |
|---|---|---|
| P2.0：契约与测试基线 | 列全生产入口、模型表达能力、扩展字段和 owned/透传语义 | 不只测门面；现有协议矩阵与生产调用链都需有对应证据 |
| P2.1：请求链迁移 | 按协议方向将读取与写入转为直接使用 Canonical 请求 | 每步行为等价、可以切入生产；过渡适配须有明确退役点 |
| P2.2：响应链迁移 | 统一响应状态、usage、工具和多模态表示 | 保持原始模型恢复、text format 与同协议扩展 |
| P2.3：流式状态迁移 | 六方向 SSE 使用一致的强类型核心状态，来源解析和出站协议各自明确 | 保持事件顺序、delta 原文、序号、输出索引、终态、取消和内存边界 |
| P2.4：生产并轨与退役 | 门面、owned 入口和所有生产消费者接入唯一转换内核，移除不再需要的旧图转换 | 全调用点扫描、全协议回归和性能验证后，才能证明双轨已退出 |

各专项还需拆成最多 3 个文件的可编译、可测试单元，列出精确路径、状态所有权与回滚方案。P0/P1 的去重复和拆分工作应服务于此目标，不先把待退役路径重构成另一套长期框架。

完成判定：Canonical 不是旧 Dictionary 内核的包装；生产入口和门面不再维护两套转换事实来源；核心语义可由强类型模型表达；必要的线上边界适配和扩展快照不承担第二套转换业务。迁移期间可以有临时过渡路径，但不能将过渡状态当作完成。

## 第 4 册：前端

### 4.1 总策略

原方案判断“欠的是 components，不是更多空壳 composable”值得保留。dashboard 可作为组合与展示下沉的参考，但不代表照搬其所有 Query 或 toast 实现。

前端默认顺序：

```text
减少重复模板
  -> 明确组件 props/emits
  -> 抽取真正有状态的逻辑
  -> 逐步迁移 TypeScript
```

不同时改变主要视觉布局、请求语义和组件所有权。新增组件放在模块内 `components/`，新增纯状态和 composable 使用 TS；遵守 `shared` 不依赖 `modules/app` 的现有方向。

### 4.2 F0/F1：公共清理与未保存保护

| 单元 | 候选文件 | 目标 | 风险与验证 |
|---|---|---|---|
| F0.1 | Channels/Logs/ModelCatalog 三 View，实际有过期注释者 | 删除错误的 props 注入说明 | 低，只删注释 |
| F1.1 | `useUnsavedChanges.ts`、对应 spec、一个消费页 | 新增或收敛 `confirmDiscardDraft`、`bindDirtyBeforeClose` | 中高，涉及草稿和导航 |
| F1.2+ | 每次一个后续消费页与对应测试 | 逐页接入共享关闭确认 | 中，禁止一次覆盖所有页 |

共享 API 的名字是候选，不要求强行使用。优先复用已有全局脏状态注册表与路由守卫，不再建第二套注册机制。

关闭保护的不变量：

- 脏状态基于打开快照与当前草稿差异，不是“打开就脏”。
- X、遮罩、Esc、取消按钮走同一确认结果。
- 未变更时不确认；取消放弃时保留草稿；确认后才关闭或调用 `done()`。
- 保存成功正确重置快照；失败保留输入且不显示成功。
- 提交中禁止关闭，或明确让代次失效；取消请求不等于后端回滚。
- 登录、初始化等 public 导航在认证失效时放行；注销沿现有全局确认流程。
- 重复点击不弹多个确认框，迟到异步结果不关闭新打开的弹窗。
- `beforeunload`、路由离开和弹窗关闭是不同平台能力，不把普通异步弹窗直接用于浏览器卸载事件。

### 4.3 F2：Channels

原编号保留，实际实施顺序优先列表，再编辑和诊断，再状态提取，最后 View TS 化。

| 单元 | 候选生产文件 | 目标 | 主要风险 |
|---|---|---|---|
| F2.4 | 新 `ChannelRawList.vue`、`ChannelsView.vue` | 原始列表桌面表与移动卡片下沉，共用操作事件 | 选择、行 key、权限、加载与空态 |
| F2.5 | 新 `ChannelGroupedList.vue`、View | 分组列表双形态下沉 | 分组展开、排序、批量选择与运行时更新 |
| F2.1 | 新 `ChannelEditorDrawer.vue`、View | 编辑抽屉外提 | 草稿所有权、校验、保存与关闭 |
| F2.2 | 两个诊断 Dialog、View | 诊断展示边界独立 | SSE 关闭顺序与测试文件数；应按一个 Dialog 一步拆 |
| F2.3 | 新定价 Dialog、View | 模型定价编辑展示独立 | 渠道覆盖、峰谷草稿与共享编辑器 |
| F2.6 | `channelColumns` state、`useChannelColumns`、View | 列设置向 Logs 现有模式对齐 | 持久化、默认列、旧设置；加测试后须细拆 |
| F2.7 | `useChannelSelection`、View | 收敛跨列表的选择状态 | 筛选、刷新、删除后选择一致性 |
| F2.8 | `useChannelEditor`、Drawer | 将编辑生命周期集中到真正有状态边界 | 高，组件与 composable 所有权 |
| F2.9 | View 和必要测试 | `lang="ts"` | 编译暴露隐式类型，不能顺手改业务 |

F2.4/F2.5 不一定必须各自再分桌面、移动两个组件。优先一个领域列表边界容纳两种展示，公共动作通过稳定事件表达，避免组件数量增加而状态仍分散。

F2.8 开工前需明确：

- 谁创建并持有 draft。
- 谁维护原始快照、dirty、校验和 submitting。
- 谁执行 API、刷新列表与重置快照。
- 谁发 toast，谁决定抽屉关闭。
- 诊断与模型发现是否读取保存前草稿，是否共享取消作用域。

Channels View 终态只承担：组合状态、绑定组件事件、统一页面级提示、未保存保护及生命周期装配。不新增 `() => composable.foo()` 式无意义包装。

验收场景：新增/编辑/复制/删除/启停/重置健康、导入导出、批量编辑、模型发现、单与批量诊断、分组与原始模式、桌面与移动端、未保存关闭。

### 4.4 F3：Logs

| 单元 | 候选文件/目标 | 主要风险与测试 |
|---|---|---|
| F3.0 | 单 View 删除已核实纯透传 | 保留 `submitLogFilters` 校验和页大小类型转换；验证 URL、提示和高级筛选关闭 |
| F3.1 | `LogDetailDialog` + View + 测试 | 正文、usage、attempt、请求关系展示；关闭释放请求 |
| F3.2 | `LogFilterPanel` + View + 测试 | 草稿与已提交筛选分离、自动补全、时间范围、原子提交 |
| F3.3 | `LogTable` + View + 测试 | 列设置、排序、分页、详情入口与权限 |
| F3.4 | 移动列表 + View + 测试 | 与桌面内容和操作一致，文本不溢出 |
| F3.5 | `logTps.js` → TS、测试迁移、全部 import | 保留 TPS 口径、零值、缺字段、时间单位；超过文件数先拆 |

原方案“禁止再拆第 8 个 composable”应理解为**不再为拆分而增加空壳**，不是固定的数量上限。新增 composable 必须拥有清晰状态或生命周期，且不能与现有七个逻辑边界重复。

必须保留现有的动作代次与原子快照：日志列表、统计等关联读取全部成功后才提交，失败回滚到最后成功的筛选/URL；被替代请求不得回滚新动作。

### 4.5 F4：Model Catalog

| 单元 | 目标 | 主要风险 |
|---|---|---|
| F4.1 | Toolbar、Table 组件化 | 原文件 + 两个组件已占 3 文件；组件测试需拆成先 Toolbar 再 Table |
| F4.2 | 明确 toast 边界，先处理 batch 再逐步推广或登记例外 | providers/models/editor/import 也有提示，不宣称单次已全域统一 |
| F4.3 | 导入 Dialog 下沉展示 | 解析、预览、覆盖确认、上传和同步状态不可混乱 |
| F4.4 | `ModelEditorForm` 迁 TS | 高，冻结 props/emits 和跨模块渠道消费者 |

F4.2 两种可选策略：

- 页面负责用户提示，composable 返回结果或接受提示回调，逐步统一。
- 允许少数领域 composable 封装完整命令与提示，在架构中明确例外。

推荐前者作为新边界默认，但当前模块的选择须确认。不以重构为由让同一次失败同时在 composable 和 View 提示两次。

`ModelEditorForm` 当前是跨模块共享组件，使用响应式 draft prop；迁 TS 不同时改为 defineModel/emit，不顺带解除或改写既有 `vue/no-mutating-props` 例外。

### 4.6 TS/测试迁移的实施模板

1. 列出 JS 导出、全部消费者、既有测试及冻结契约。
2. 确认运行时与测试环境能够加载 TS。
3. 保留逻辑和测试断言，只增加必要类型。
4. 更新全部 import，并确认测试仍被发现和执行。
5. 跑 lint、类型、相关单测与构建；涉及交互跑组件和 e2e。

“源文件 + 测试 + 一个消费者”只在实际确实三个文件时成立。多消费者、共享扩展名或配置变更不能隐去。

## 第 5 册：横切标准与验收

### 5.1 每个单元的行为与正向编程检查

- [x] 没有新增空 catch 或不说明目的的异常吞噬；原有容错随行为冻结保留，不宣称全库消除。
- [x] 没有把失败变成默认实体、空列表或成功提示。
- [x] 明确区分合法无数据与损坏响应；不机械禁止所有 `??`、可选链或空列表。
- [x] 外部边界校验清楚，内部热路径依赖的前置条件可追踪。
- [x] 没有未经批准改变已有容错、错误码、响应结构或协议终态。
- [x] 取消、资源释放、事务和缓存失效仍发生在正确边界；按仓内契约测试验收，平台缺口见最终记录。
- [x] 没有新增非必要包装或第二套事实来源；必要公开兼容与 wire 边界保留。

### 5.2 注释与依赖检查

- [x] 本轮新增或实质修改的非平凡方法有中文意图说明，不进行全库覆盖率补注释。
- [x] summary/JSDoc 写职责、边界和约束，不写实现流水账。
- [x] 已删的透传函数不补注释，保留的适配入口说明兼容价值。
- [x] 过期注释已清理，目标架构和现状没有混写；两类响应入口参数方向分别说明。
- [x] 未引入 shared→modules/app、Core→API 等反向依赖。
- [x] 跨模块 props/emits、状态导出和序列化格式未悄悄变化。

### 5.3 可读性目标

| 指标 | 建议目标 | 使用方式 |
|---|---|---|
| 业务服务文件 | 尽量不超过 800 行 | 预警，不因超限机械建 partial |
| 普通方法 | 尽量不超过 120 行 | 检查是否混合职责，不以小函数数量代替可读性 |
| SSE 状态机方法 | 尽量不超过 200 行，按阶段命名 | 必须优先保持协议状态与顺序正确 |
| Vue 路由 View | 尽量不超过 600 行 | 展示下沉后再衡量，不把所有代码挪进同样庞大的 composable |
| 请求路径理解 | 新读者 10 分钟内定位主要链路 | Controller→ProxyAsync→Attempt→转换→上游，并能找到日志和收尾 |

评审还应能回答：可变状态由谁拥有、失败由谁决策、资源由谁释放、哪个测试保护边界。不能只提交“行数减少了多少”。

### 5.4 后端测试入口

测试项目：`opencodex_proxy/tests/OpenCodex.Api.Tests/OpenCodex.Api.Tests.csproj`。

| 层次 | 已有入口示例 | 新增测试重点 |
|---|---|---|
| Proxy | `ProxyEndpointServiceTests`、`ProxyFailoverPolicyTests`、`RouteTests` | attempt 顺序、failover、租约、取消、主子日志 |
| 代理流与兼容 | `ProxyStreamServiceTests`、`TrackingProxyStreamWriterTests`、`ProxyCompatibilityTests`、`ProxyVisionTransferFallbackTests` | 已输出边界、终态、工具与视觉转移 |
| 日志 | `ProxyLogServiceTests`、`ProxyLogBodyHandleTests` | Complete/Write 一致、计价快照和正文句柄 |
| 目录 | `ModelCatalogServiceTests`、`ModelCatalogSyncServiceTests` | 导入版本/事务、覆盖语义、价格和目录可见性 |
| 渠道与诊断 | `ChannelServiceSelectListTests`、`ChannelDiagnosticsLogTests`、`ChannelDiagnosticsGuardTests` | 映射、权限、诊断错误与完成事件 |
| 观测 | `ObservabilityControllerTests`、`ObservabilityServiceTests`、`ObservabilityDiagnosticLogFilterTests` | 新增真实 query 绑定契约测试 |
| 协议 | `SseStreamConverterTests`、`ProtocolConversionMatrixTests`、`ProtocolStructuralCompatibilityTests`、`ProtocolConversionErrorsTests` | 六方向流、同协议、坏输入与工具映射 |
| 多代理 | `MultiAgentLifecycleTests`、`MultiAgentStreamingTests`、`MultiAgentWebSocketTests`、`NativeClientSessionStoreTests` 等 | 状态、等待、并发、断连、manifest |

已有测试名只表示入口存在，不表示所有所列边界已经覆盖。开工时应读相关用例并列出缺口。

从仓库根目录执行的命令示例：

```sh
dotnet test opencodex_proxy/tests/OpenCodex.Api.Tests/OpenCodex.Api.Tests.csproj --filter "FullyQualifiedName~ProxyEndpointServiceTests|FullyQualifiedName~ProxyFailoverPolicyTests|FullyQualifiedName~RouteTests"
dotnet test opencodex_proxy/tests/OpenCodex.Api.Tests/OpenCodex.Api.Tests.csproj --filter "FullyQualifiedName~ModelCatalog|FullyQualifiedName~SseStreamConverter|FullyQualifiedName~ProtocolConversion"
dotnet test opencodex_proxy/tests/OpenCodex.Api.Tests/OpenCodex.Api.Tests.csproj
```

单元先跑相关测试，跨共享行为或合并前再跑全项目。变更 SQL、并发和多实例相关行为时，SQLite 单测不能替代真实 PostgreSQL/Redis 验证，按已有未实施文档的边界另排。

### 5.5 前端测试入口与门禁

| 层次 | 已有入口示例 | 重点 |
|---|---|---|
| 未保存保护 | `shared/composables/useUnsavedChanges.spec.ts`、`e2e/unsaved-changes.spec.ts` | 取消、提交、注销、public 导航 |
| Channels | `useChannelList.spec.ts`、`useChannelDiagnostics.spec.ts`、`useChannelRuntime.spec.ts`、`useChannelPricing.spec.ts` | 列表、SSE、草稿与定价 |
| Logs | `useLogsViewState.spec.ts`、`useLogsData.spec.ts`、`useLogDetail.spec.ts`、`state/logQuery.spec.ts` | 原子提交、代次、详情与 URL |
| Catalog | `useModelCatalogImport.spec.ts`、`useModelCatalogEditor.spec.ts`、`useModelCatalogModels.spec.ts`、`useModelCatalogProviders.spec.ts` | 导入、编辑、权限和提示 |
| 纯 JS 迁移 | `channelTestState.test.js`、`logTps.test.js` 等 | 既有断言和测试发现范围 |

从仓库根目录执行：

```sh
npm run check:frontend
npm --prefix frontend run test:component -- src/shared/composables/useUnsavedChanges.spec.ts
npm --prefix frontend run test:component -- src/modules/channels src/modules/logs src/modules/model-catalog
npm --prefix frontend run test:e2e
```

已核实根目录 `check:frontend` 调用前端 `check`，包括 lint、应用类型、e2e 类型、node:test、Vitest 和 build。**它不执行 Playwright e2e**，涉及页面交互时必须单独运行 `test:e2e`。

页面组件拆分还应进行桌面与移动端视觉检查：表格/卡片、抽屉/弹窗、长模型名、loading/error/empty 状态、滚动和按钮可达性。功能单测通过不等于视觉无回归。

### 5.6 高风险边界与已知测试缺口

- 真实 HTTP query 绑定：Controller 直接调用不能证明 snake_case 与默认参数兼容。
- PostgreSQL：现有项目文档记录主要是 SQLite 与 SQL 文本验证；本次未连接真实 PG 验证。
- Redis/多实例：租约、亲和、熔断降级与缓存一致性不能只靠单实例测试推断。
- SSE：跨 chunk 的 LF/CRLF/CR、事件名和终态需覆盖，不只断言 data。
- 流开始后的异常：错误码和流终止路径与普通 HTTP 返回不同。
- WebSocket：并发写、注入背压、断连取消与重新连接需要专门场景。
- 桌面生命周期：浏览器 `beforeunload`、路由离开、Tauri 原生关闭并非同一机制。
- 超大日志、长工具参数和正文句柄：提取后不能增加重复缓冲或失去释放。
- 旧导入版本、损坏 manifest、未知协议扩展：严格化必须另行确认。
- 共享模型编辑器：Channels 与 Model Catalog 两侧都要验证，不能只测其中一个页面。

### 5.7 完成定义与回滚

每个实施单元完成后必须列出：

1. 本次修改内容与实际文件清单。
2. 潜在问题和残余风险。
3. 推荐测试场景与实际执行结果，明确哪些未执行。
4. 尚未覆盖的边界。

回滚应以单元对应变更为范围，不撤销用户或其他任务的修改。只做行为保持型提取，不要求迁移数据库或转换磁盘格式；若需要，说明该单元已经超出本方案默认边界。

## 第 6 册：落地顺序与依赖

### 6.1 原方案的五波安排

| 波次 | 原安排 | 原意 |
|---|---|---|
| Wave 1 | C0.1、C0.2、F0.1、F3.0、F1.1 | 低风险可见收益；原估算 1–3 天 |
| Wave 2 | C2.1–C2.2、F2.4–F2.5 | 核心编排与 Channels 列表可读性 |
| Wave 3 | C3.1、P0.2–P0.3 | 最大文件和共享 SSE 出站 |
| Wave 4 | P0.1、P0.4、C4.* | 工具拆分、反向协议、多代理专项 |
| Wave 5 | 注释补齐、JS/TS 并轨 | 收尾治理 |

原时间估算仅留档，不作为承诺；实际耗时取决于测试缺口和单元文件预算。

### 6.2 建议修订后的最短稳定路径

| 阶段 | 建议内容 | 前置条件 |
|---|---|---|
| Wave 0：决策与基线 | 确认优先级、双轨策略、Query 文档口径；高风险区域列测试缺口 | 用户批准范围；不为“准备”全库补测试 |
| Wave 1A：纯清理 | C0.1、F0.1、F3.0、Model Catalog 别名与工具末尾等价分支 | 逐项核实确实无行为变化 |
| Wave 1B：中风险收敛 | C0.2、F1.1 后逐页接入、C1.1 | query 绑定、关闭和映射特征测试先到位 |
| Wave 2：核心热点 | C2.1/C2.2 与 F2.4/F2.5 按优先级分别开展 | 代理热路径或列表交互测试保护 |
| Wave 3：大职责提取 | C3.1，再评估 C3.2/C3.3；P0.2/P0.3 | 不同时改导入严格化或流容错 |
| Wave 4：专项治理 | P0.1 细拆、P0.4 细拆、P1.*、C4.*、C5.* | 独立排期、明确回归矩阵 |
| 持续项 | 中文注释、局部 TS 与测试并轨 | 随单元走，不最后开全库噪音批次 |

F1.1 不是纯低风险文字清理；C0.2 也不是单纯换签名。两者从原 Wave 1 中单独列出测试前提，更有利于稳定交付。

上述波次保留原阅读性重构顺序供参考。D2 已选择 B，D1 已明确先做 Canonical 主线，因此需要优先推进 P2 专项，不能沿用“只做 P0、不动双轨”的范围。Proxy、Catalog、Channels 等后续单元保留在总方案中，不因优先级调整被视为完成或取消。

### 6.3 关键依赖

```text
C0.2 query 契约测试 -> 参数映射收敛
C1.1 字段/导入特征测试 -> 字段映射提取
C2 特征测试 -> C2.1 attempt 边界 -> C2.2 日志收敛
C3 导入/价格基线 -> C3.1 -> C3.2/C3.3 -> C3.4+
F1.1 共享关闭能力 -> 逐页接入 -> 编辑 Drawer/composable 分离
F2.4/F2.5 列表边界 -> F2.1/F2.2/F2.3 -> F2.8 -> F2.9
P0.2 Chat 出站 Emitter -> P0.3 Messages 复用
P0.4 NormalizeJson -> 其他反向重复逐项核实
C4 状态/并发基线 -> Runtime/WebSocket/Store 分别实施
```

后端与前端可以独立推进，但同一热点文件的多个单元应顺序执行。不要并行修改同一 View、`ProxyEndpointService.cs` 或同一 SSE Emitter。

## 决策登记

用户明确回复的选择才记为已确认；架构选择与施工授权分别记录。九项选择完成后，用户已一次性批准本方案范围内的全部改动，按“目标执行授权”持续执行。

- 第一组选择：`1.B`、`2.A`、`3.A`，分别登记在 D2、D3、D6。
- 第二组选择：`4A`、`5A`、`6A`，分别登记在 D1、D5、D7。
- 最后一组选择：`7A`、`8A`、`9A`，分别登记在 D9、D8、D10。用户要求开始实现，不设时间或 token 预算；未指定数值预算，不创建费用或工期承诺。
- 用户要求剩余决策一次列全，使用普通聊天回复，不再分批追加当前已知的方向问题。

| 编号 | 问题 | 选项 | 建议 | 当前状态 |
|---|---|---|---|---|
| D1 | 范围优先级 | 后端 Proxy+Catalog / 前端 Channels / 协议 Canonical（含 SSE） | 优先推进唯一强类型中介，其他热点随后按单元处理 | 已确认 4A：先做 Canonical 主线 |
| D2 | Protocol 双轨 | A 冻结 Mapper / B Canonical 唯一中介 / C 本轮不动 | 原建议 C 已由用户选择 B 覆盖；按 P2 规划唯一强类型内核 | 已确认 B，范围内实施单元已获一次性授权，持续实施 |
| D3 | 前端 Query | A 修订文档为渐进现状 / B 后续 Logs 试点 | 保留现有数据管理，只消除文档误导 | 已确认 A，F0.2 已修订架构文档，不新增 Query 双份状态 |
| D4 | 第一波开工范围 | 原 Wave 1 / 修订 Wave 1A 后再 1B / 另选单元 | 按已授权单元推进，不再重复询问整个 Wave 1 | 本轮全部已授权范围已实施并通过仓内回归，最终范围矩阵见实施记录 |
| D5 | 渠道 Dictionary 强类型化 | 本轮纳入 / 单列远期项 / 不做 | 与协议类型统一分开，本轮不扩大渠道配置范围 | 已确认 5A：单列专项，本轮不做 |
| D6 | 容错严格化 | 保持现状 / 分协议和导入另审严格失败 | 本轮保持，行为变更先复现和决策 | 已确认 A：行为冻结；严格化另行确认 |
| D7 | toast 责任边界 | 页面统一 / 允许明确登记的 composable 例外 | 页面持有用户提示；领域逻辑返回结果、传播错误或接受页面回调 | 已确认 6A：composable 不直接依赖消息组件，逐单元迁移且保持提示时机与次数 |
| D8 | TS 与测试迁移范围 | 按本轮触及边界渐进迁移 / 本轮将三大页面及相关状态全面迁 TS | 渐进，不借重构扩大成全站类型迁移 | 已确认 8A：完成原计划的 TS 单元，按消费者与冻结契约渐进迁移 |
| D9 | MultiAgent 本轮范围 | 保留本轮 C4 单元 / 单列后续专项、本轮不做 | 保留原方案范围，在 Canonical 主线之后逐单元处理 | 已确认 7A：C4 纳入本轮，不改变状态格式、锁与取消语义 |
| D10 | 公开 C# 入口兼容 | 保留现有公开签名及重载 / 允许调整仓内入口并同步全部调用 | 保留公开入口，删除无意义私有包装并共享内部内核 | 已确认 9A：保留现有公开签名与必要重载，确需调整另列方案 |

当某项被批准时记录：批准日期、选择、适用范围、对应单元；不能把一次单元批准扩展成整册或全部波次授权。

### 最后一组决策留档

以下选项已全部回答为 A，仅留档供追踪，不再要求重复选择。实现细节、文件名、字段映射、校验位置和具体测试由实施细则说明，不再机械转成新的选项题。

#### 问题 7：MultiAgent 是否纳入本轮

- **7A（推荐）**：保留原方案的 C4 范围，Canonical 主线之后按单元拆 Runtime、WebSocket 会话和存储职责；保持状态序列化、磁盘格式、锁语义和取消行为。
- **7B**：C4 单列后续专项，本轮不做 MultiAgent 重构；这属于明确缩小本轮范围，不能将 C4 标为已完成。

风险：纳入时需覆盖状态机、等待、注入背压、断连、并发和 manifest；延后则保留这些可读性债务。

#### 问题 8：TS 迁移范围

- **8A（推荐）**：按本轮触及的边界渐进迁移，仍完成原计划明确列出的 TS 单元，不扩展为三大页及所有依赖的全面迁移。
- **8B**：本轮增加 Channels、Logs、Model Catalog 三大页面及相关状态的全面 TS 迁移；仍分为最多 3 个文件的独立单元，同步全部消费者与测试，不修改冻结契约。

风险：全面迁移会扩大文件与测试范围，可能暴露旧有类型问题；类型修正不授权改变运行语义。跨模块冻结的扩展名、props/emits 与导出若需调整，仍需单独说明兼容方案。

#### 问题 9：公开 C# 入口兼容要求

- **9A（推荐）**：保留现有公开方法签名和必要重载，内部统一到一个转换内核；删除无意义私有包装。确有必要调整公开入口时单列方案。
- **9B**：允许调整仓内公开 C# 入口、参数名称或重载，同步所有生产和测试调用；若存在仓外消费者，先列出影响并确认迁移边界，不能假定仓外已同步。

此问题不涉及 HTTP 路由或线上协议，它们始终保持不变。保留入口的轻薄适配不属于第二套转换实现，不能拿兼容包装作为继续维护双轨的理由。

### 已确定、不重复提问的高风险约束

- Canonical 为唯一内部转换事实来源，保留未知扩展和必要原始快照；不能只把 Dictionary 内核包成强类型门面。
- 客户端校验、坏帧、坏导入和损坏 manifest 的既有错误与容错行为保持不变，发现 Bug 先复现，严格化另审。
- Proxy 保持候选、预算、容量租约、failover、视觉转移与主子日志语义，不因提取 attempt 改变决策。
- Model Catalog 保持导入版本、覆盖/增量、事务、计价精度、峰谷时刻和缓存失效。
- 前端保留现有数据管理，修正 Query 文档；页面统一提示，但保持提示次数、时机和失败草稿。
- 编辑器 props/emits、共享扩展名、关闭保护和 SSE 生命周期保留既有契约。
- 不增加数据库迁移、缓存策略改造、自动部署或线上操作。
- 新文件使用 TS，中文注释随单元走，文件数按实际新增、删除、测试和装配计算。
- 高风险先补契约/复现测试，施工逐单元说明目标、文件与风险后直接执行；本轮已获总体范围授权，不扩展到未确认或排除事项。

如果实际核对发现此前未知的对外契约冲突，再提出具体问题，不重复询问以上已确定方向，也不替用户默认选择。

## 实施单元模板

每次编码前按下列模板说明细则；本轮已经获得总体范围授权，不再逐单元等待批准：

```markdown
### 单元编号与名称

状态：已获总体范围授权，尚未实施

目标：
- 本单元解决的具体理解或重复问题。

范围与非目标：
- 哪些行为冻结；哪些严格化、性能或类型迁移本次不做。

文件清单：
- 精确列出全部新增、修改、删除、重命名、测试和装配路径。
- 超过 3 个文件先拆单元，每个子单元独立可编译、可验证。

现状证据：
- 当前符号、调用链、重复代码与约束。

复现或特征测试：
- Bug 先提供失败测试/最小复现。
- 重构先给关键行为的现状保护。

实施步骤：
1. 建立测试基线。
2. 提取或收敛一个稳定职责。
3. 更新本单元调用点及中文注释。
4. 执行相关回归与静态检查。

风险：
- 对外契约、资源所有权、取消、并发、计费与缓存。

验收与回滚：
- 可执行命令、业务场景、回滚范围。

完成报告：
- 修改内容。
- 潜在问题。
- 推荐测试与实际测试结果。
- 未覆盖边界。
```

## 实施记录

### C0.1：内联诊断兼容包装

- 批准日期：2026-12-09。用户批准 C0.1，未批准后续单元或整册重构。
- 状态：已完成，改后回归通过；尚未提交或发布。
- 实施基线：先快进拉取至 `acda553`；远端变更仅涉及 Logs 的显示及测试，未触及本单元。
- 实际文件：修改 `ChannelDiagnosticsService.cs`，删除 `ChannelDiagnosticsService.Compat.cs`，更新本文，共 3 个文件。
- 实现：`PrepareTestChannel` 直接调用 `ChannelCompatRequestRewriter.Apply(...).Payload`；补充该方法的中文 summary。
- 保持不变：请求深拷贝隔离、兼容规则执行、强制参数应用及最后的 `stream=true`、异常传播、诊断 SSE 与日志。
- 改前基线：诊断日志、诊断守卫与代理兼容性测试共 125 个通过，0 失败，0 跳过。
- 改后回归：同一过滤范围重新构建并执行，125 个通过，0 失败，0 跳过。
- 静态核对：源码与测试目录均无 `ApplyCompat` 残留；项目使用 SDK 默认源文件发现，无需修改项目文件。

本单元回归命令：

```sh
dotnet test opencodex_proxy/tests/OpenCodex.Api.Tests/OpenCodex.Api.Tests.csproj --filter "FullyQualifiedName~ChannelDiagnosticsLogTests|FullyQualifiedName~ChannelDiagnosticsGuardTests|FullyQualifiedName~ProxyCompatibilityTests" --verbosity minimal
```

本单元未发现需要修复的 Bug，复用现有行为测试，不增加与已有断言重复的新测试。推荐在真实环境抽查 Chat/Messages/Responses 诊断成功与上游失败时的完成事件和日志内容；本单元测试使用模拟上游，未验证真实上游、PostgreSQL/Redis 多实例、桌面端或全量后端测试。改前构建已存在包引用、可空引用与 xUnit 分析器警告，改后仍存在，不属于本单元，未顺带修改。

### F0.1a：清理 Channels 与 Logs 的过期注释

- 批准日期：2026-12-09。用户批准先做 F0.1 的第 1 步；Model Catalog 的 F0.1b 尚未批准。
- 状态：已完成，前端门禁通过；尚未提交或发布。
- 实施基线：`acda553`，保留 C0.1 已完成的本地变更。
- 实际文件：`frontend/src/modules/channels/views/ChannelsView.vue`、`frontend/src/modules/logs/views/LogsView.vue`、本文，共 3 个文件。
- 现状证据：`routes.ts` 未向两页配置运行时 props；两页直接使用 session store 与领域 API。
- 实现：删除 Channels 两行过渡说明和 Logs 中“路由仍注入 api/isSuperadmin/active”的说明；保留 Logs 对当前数据、权限和生命周期来源的准确注释。
- 保持不变：模板、脚本可执行语句、权限、请求、URL、实时连接与草稿行为。
- 潜在问题：主要风险是误删相邻可执行内容；核对 diff，确保 View 只删除注释。
- 验证结果：`npm run check:frontend` 通过；lint、应用类型检查、e2e 类型检查、node:test 110 个用例、Vitest 58 个文件/467 个用例及生产构建全部通过。
- 构建提示：依赖 `@vueuse/core` 的两处 PURE 注释被 Rollup 忽略；构建成功，未修改依赖或扩展本单元范围。

本单元验证命令：

```sh
npm run check:frontend
git diff --check
```

推荐测试场景：Channels 列表加载、Logs 筛选与分页、离开页面时实时连接释放。仅清理注释，不新增功能测试；上述场景沿用现有测试，真实浏览器 smoke、Playwright 和桌面端暂未验证。

架构选择与高风险边界确认阶段已结束：D2=B、D3=A、D6=A、D1=4A、D5=5A、D7=6A、D9=7A、D8=8A、D10=9A。用户已一次性批准全部范围内改动。接下来优先推进 Canonical 主线，不回到 F0.1b 或其他清理单元抢占优先级；单元方案说明后直接实施，不再重复提问。

### P2.0 准备：Canonical 迁移的调用链与测试基线

- 状态：准备阶段已核对主要入口并跑通现有相关测试；随后完成契约测试、usage 核心和 Chat 写入迁移，当前结果见各实施单元。
- 已核实入口：生产代理使用 `ConvertOwnedRequestWithMetadata`；公开静态入口保持原签名；Canonical 门面仍通过 `CanonicalModelMapper` 和旧图转换实现请求及响应转换。
- 已核实模型：请求、消息、内容、工具、响应及 usage 均已有 Canonical 类型；扩展使用 `JsonElement`，同协议响应保留 `Raw` 快照与显式修改投影。
- 风险：现有门面的无损编辑、来源身份、工具原文、缓存 token 细分与性能预算都有专门测试；迁移不能把这些规则压缩成简单的序列化往返。
- 现有测试结果：Canonical、生产协议矩阵、结构兼容、转换错误、owned 请求、协议性能和 SSE 转换，共 365 个通过，0 失败，0 跳过。
- 构建提示：NU1510 包引用警告仍存在，未扩大本单元去修改项目依赖。

基线命令：

```sh
dotnet test opencodex_proxy/tests/OpenCodex.Api.Tests/OpenCodex.Api.Tests.csproj --filter "FullyQualifiedName~Canonical|FullyQualifiedName~ProtocolConversionMatrixTests|FullyQualifiedName~ProtocolStructuralCompatibilityTests|FullyQualifiedName~ProtocolConversionErrorsTests|FullyQualifiedName~OwnedAttemptRewriteTests|FullyQualifiedName~ProtocolPerformanceTests|FullyQualifiedName~SseStreamConverterTests" --verbosity minimal
```

#### P2.0.1 实施细则：生产入口与门面的契约对照

状态：已完成；新增 20 个契约用例通过，相关基线总计 385 个通过，0 失败，0 跳过；尚未提交或发布。

首次执行：18 个用例中 12 个通过、6 个失败。核对后确认并固定入口边界，不借测试失败改变生产代码：

- Messages→Chat 的无文本助手消息：生产入口输出空数组，门面输出空字符串。
- Chat→Responses 的 null 助手内容：生产入口输出空 `output_text`，门面输出空内容数组。
- Messages 响应的创建值：生产入口使用当前创建值，门面读取原始快照中的 `created`。分别断言各自来源后，仅在对照快照中规范化该字段。
- Chat/Messages 的失败响应若仍携带工具输出：生产入口能转换为 failed，门面向 Responses 输出时拒绝矛盾的 FinishReason。保留独立最小用例和原异常信息，不把拒绝规则传播给生产入口。
- 工具映射元数据原本就有入口差异：生产仅在 Responses 来源跨协议时返回名称映射，门面在非 Responses 目标时返回映射；分别固定返回契约，不强行要求相同的 null/非 null。

对照测试并非忽略差异：上述形状、创建值、错误和元数据均使用独立断言固定，之后仅比较明确列出的共享协议结构。核心迁移需要保留入口投影政策，但不能维护第二套协议转换规则。

目标：在替换转换内核前，为等价输入补充生产静态入口与 Canonical 门面的跨协议输出对照，防止只修好门面而生产路径漂移。现有用例分别覆盖两个入口，但未系统对照完整出站结构；已有同协议无损、手动修改、异常和性能用例继续复用，不重复重写。

文件清单，共 2 个文件：

1. 新增 `opencodex_proxy/tests/OpenCodex.Api.Tests/CanonicalMigrationContractTests.cs`。
2. 更新本文的单元状态、测试结果和发现的兼容边界。

实施步骤：

1. 固定独立的合法请求与响应样本，显式提供 ID、模型和 created 字段。Responses 出站生成新输出项 ID 是既有行为，对照前验证前缀和唯一性，仅规范化这些新 ID，不规范化 root ID、call_id 或其关联字段。
2. 覆盖六个跨协议方向，对照文本、可共同表达的参数、函数工具、usage 与工具映射；按每个入口已有契约判断差异，不能假定所有表层细节都等价。
3. 比较完整协议 JSON 结构，并验证修改出站对象不污染原始输入；不只断言文本相同。
4. 发现差异先保留最小样本和两入口结果，判断是既定边界还是 Bug，不直接修改生产代码或放宽断言。
5. 运行新增测试与上述现有基线，记录结果，再直接实施后续强类型内核单元。

风险：仅修改测试，运行时风险低；主要风险是错误地把某个入口的既定行为当成另一入口的必须行为。测试必须使用独立样本和明确契约，不能用同一待迁移实现同时生成预期与实际。

验收：新矩阵测试与现有相关测试通过；无生产协议代码 diff；所有真实差异均有样本和说明。测试通过只证明回归保护建立，不代表 Canonical 唯一内核已经完成。

未覆盖边界：真实上游和线上部署、所有未知扩展的组合、完整端到端环境与所有并发调度；后续对应迁移单元继续补充，不以该小矩阵代替全协议验收。

### P2.2.1：强类型 usage 出站核心

- 状态：已完成；24 个新增 usage 用例及相关回归通过，后端全量 2212 个用例通过，0 失败、0 跳过。
- 文件：`ProtocolConverter.Usage.cs`、新增 `CanonicalUsageWriterTests.cs`、本文，共 3 个文件。
- 实现：Responses、Chat、Messages 三个 usage 出站规则直接读取 `CanonicalUsage`。现有图调用点仅解析四个计数后调用同一个强类型写入核心，不保留另一份出站规则。
- 过渡边界：图到强类型的适配只读取旧出站会使用的字段，沿用 `ToInt`；不复制无关扩展。调用链完成迁移后删除这些过渡适配。
- 冻结行为：总量为零才回退到输入与输出之和；缓存数为正才写明细；Messages 仍把聚合缓存数写入 read 字段，不新增 total/creation 字段，不新增负值拒绝规则。
- 测试：覆盖三个协议、六组计数边界、旧图数字字符串、保留扩展但不让其覆盖类型字段。
- 风险：共享响应 usage 影响计费与流结束统计；运行既有协议、SSE、性能和日志回归，不把本单元完成视为整个双轨迁移已完成。

### P2.2.2：Canonical 响应直接写入 Chat

- 状态：已完成，后端全量 2212 个测试通过，0 失败、0 跳过；已获总体范围授权。
- 文件：新增 `ProtocolConverter.CanonicalChatResponse.cs`、`ProtocolConversionFacade.cs`、本文，共 3 个文件。
- 实现：门面跨协议或无原始快照的 Chat 出站直接读取 `CanonicalResponse`、`CanonicalToolCall` 和 `CanonicalUsage`，不先生成中间响应图再调用旧 Chat 写入。
- 保持不变：错误对象、原始工具参数、命名空间转换、MCP 拒绝、思考、拒绝正文、引用和 usage；同协议原始快照及修改投影仍走既有无损边界。
- 过渡状态：旧生产图 Chat 写入暂未退役；下一步需将生产调用点接入同一内核，并保留图入口原有的元数据与容错，不把本单元视为唯一内核全部完成。
- 验证范围：P2.0.1 对照矩阵、已有 Canonical 修改/快照/工具测试、协议矩阵、SSE 与性能测试，再跑后端全量回归。

### P2.2.3a：旧 Chat 图入口的兼容投影测试

- 状态：已完成，6 个用例在替换生产写入前全部通过；并轨后补充数组内容，当前 7 个用例在全量回归中通过。
- 文件：新增 `CanonicalLegacyChatProjectionTests.cs`、本文，共 2 个文件。
- 目标：固定旧入口的数字 ID/模型、非整数创建值、高精度参数对象和内容 truthiness，避免强类型投影新增字符串化、精度损失或校验。
- 风险：这些值并非标准协议推荐形状，但旧入口能够输出；本轮按行为冻结保留，不据此引入新的公开兼容承诺。
- 下一单元：`ProtocolConverter.Responses.cs` 与本文，共 2 个文件，将旧图 Chat 写入迁入现有强类型核心；边界投影保留上述旧值，转换规则不再复制。

### P2.2.3b：生产 Chat 响应写入并轨

- 状态：已完成，相关回归 449 个通过，并补充数组边界后后端全量 2219 个测试通过，0 失败、0 跳过。
- 文件：`ProtocolConverter.Responses.cs`、`CanonicalLegacyChatProjectionTests.cs`（补充数组边界）、本文，共 3 个文件。
- 实现：删除旧 Chat 组装主体，图入口投影为 `CanonicalResponse` 后调用 `RenderCanonicalChatResponse`；门面与生产共享一个 Chat 协议写入核心。
- 边界：保留旧图入口的原始根 ID、模型、创建值、内容 truthiness、工具 ID/参数对象和 finish reason，不将边界值强制转换成字符串或 double。
- 风险：投影增加临时模型和参数 JSON 表示；需要运行高精度、旧入口、工具、协议矩阵和性能回归，不复制无关根扩展。
- 后续：Responses/Messages 出站、入站请求/响应及 SSE 仍待迁移；Chat 出站并轨不等于整个 Canonical 目标完成。

### 当前验收摘要

- 本轮已批准范围实施完成；下列摘要保留各阶段证据，最终验收以文末 2026-12-13 记录为准，不再有待开工的既定单元。
- 已完成非流式响应类型读写及旧图解析/出站退役；请求类型读写、整份桥接/内容往返/旧历史算法退役，系统合并和 plan-mode 接入类型流水线。Native store index/manifest 阶段新增 6 个发布和磁盘恢复用例；最终后端全量 2767 个通过，0 失败、0 跳过。
- 三个非流式响应目标的门面与生产入口已接入强类型写入核心，旧字典出站入口及三目标图投影/补回算法已删除；usage、MCP 服务器名、工具名称契约与原生 wire 工厂共享，合法目标的门面不再先产生响应中间图。
- 三个响应协议的生产、门面与 raw 基线均已使用同一类型读取；请求/工具最终写入读取类型字段。旧请求整图和工具测试专用投影/MCP图guard均已退役，测试直接检查类型声明的完整wire/metadata键值或实际生产写出。严格工具 typed,false 也以既有字段准备直接读取，生产不再WriteTools→ReadTools往返；必要最终wire/Raw与严格消息局部边界保持。Chat/Messages到Responses序号/输出/启动由唯一Emitter持有，反向JSON递归共享。
- 公开请求转换已直接准备类型工具与消息，跨协议路径不构造公开消息/工具图；同 Chat 特殊路径也通过类型调用重写和严格类型消息读取，不构造特殊消息图，扩展只补回最终消息。内容/调用/严格工具字段仍保留必要局部适配，协议/语义检查先于类型内容回读。
- 输入门面身份恢复已直接处理类型历史/调用，原字典业务恢复和私有重复读取包装退役；Chat 无效调用形状仅在公开严格边界保留，避免把旧拒绝改为空成功。
- 系统指令触发的隔离复制已直接复制类型字段和元数据，不再投影整条消息后回读；原始内容/参数与未知扩展深复制、字段缺失及忽略调用校验均保留。
- Chat 来源两个跨协议方向的 Responses 输出状态和 Messages 参数片段已由同一工具聚合对象持有，原独立索引字典退役；完整六方向 SSE 已通过最终矩阵。Chat→Messages 等非 Responses 目标的隔离入口不填充 UpstreamCompleted 是已冻结的原有差异，生产另由 capture 校验来源终态，本轮未改变。
- Messages 来源两个跨协议方向已共用类型 block 所有权：源元数据、参数缓冲和 Responses 状态/Chat 索引不再使用独立索引字典。Responses 重复 start 保留已有状态，Chat 重复 start 重新分配，差异已固定；两种来源/目标边界已通过最终流矩阵。
- Responses 来源两方向的工具 ID/名称/kind/delta 标志及目标索引已共用事实状态，两个重复类退役；Chat/Message 生命周期与 MCP 分支分别保持。来源解析/终态恢复、usage 与六方向边界已由流专项及最终全量验证。
- 两来源 Responses 流 usage 与两来源 Chat 流 usage 已使用 CanonicalUsage/共享计数写入，保留 SSE 零/负缓存明细、原始 details、reasoning 和零值输出差异；Messages 目标仅单独 output_tokens 的现有类型字段不机械包装。完整来源解析/终态恢复仍需核验。
- 同协议 Raw 变化检测已使用有序字段投影，不构造 baseline/current 响应图；修改输出直接使用类型写入，保留原无损字段/文本/usage/状态规则。
- 请求/响应整图内部接口与旧出站适配均已删除，公开 Facade/Converter 保留；原始值、精度、字段存在性、引用、MCP/状态与预算断言保持。Tools 已归 ToolDefinitions/ToolWireNames/ToolChoice 同类 partial，Roslyn 保留全部成员 token/方法体、字段初始化；Facade 声明规划局部 WriteTools→ReadTools 已替换为既有类型准备，四种等价用例通过。
- Catalog 导入导出、代理目录、计价计算/计划选择、缓存、定价计划读写、供应商/全局模型/渠道模型 CRUD 和通用匹配已分别归入同类 partial，方法迁移均确认原文可还原，不新增服务/DI。主文件当前 344 行，仅保留装配与共用值工具；24 个公开服务入口签名与 HEAD 基线一致。行数只作观察，不是性能或验收替代。
- 单独创建/更新和合并导入新建/更新均共用 ApplyValidatedChannelToEntity；8 个实际 HTTP 特征用例固定全部配置、JSON、模型映射、身份/创建时间/位置、不同创建入口优先级和失败不写入。创建身份、位置及默认值仍由各入口初始化，不机械统一。
- Proxy 完成/直接日志共用业务字段和元数据映射，私有 RequestLogWriteDto 往返与重复 OCR 认领已退役；6 个字段/生命周期用例固定时间、缺省模型及历史 RequestId。每次 attempt 的身份/准备字段由同一状态持有，流/非流失败共用原 policy/日志/继续或抛出流程；容量、熔断、有效流输出与内置工具执行条件保持。
- Proxy 请求编排/候选排序/最终收尾与跨 attempt 事实归入 Execution，单次准备/转换/上游/失败与日志归入 Attempts。明确输入借用同一身份、预算、帧和视觉失败集；成功或可切换失败返回两个明确结果，其他错误原样传播。容量和预算仍由请求入口释放，后续准备失败保留请求最后已准备信息但不补齐单次日志；182 个相关用例、全量 2712 个及 3 个公开/内部签名核对通过。C2.1 已验收，不以文件长度或单次日志状态代替证据。
- Observability 七个 query 入口已直接绑定 API 层类型筛选，snake_case 名称、空模型前缀和端点白名单明确；25 个实际 HTTP 用例保持默认字符串、未知名称/前缀、统计字段排除和认证。MVC 元数据没有加入 CoreBase。聚合、范围与专用状态已归入 Statistics partial，五种统计共用原半开窗口查询；4 个真实 SQLite 用例固定边界、owner 与显式诊断范围，SQL/查询顺序与口径保持。
- 诊断 Values 方法已并入草稿输入，Guard 保留独立安全边界；成功回调与两类明确错误共用当前事实的完成事件生成。三协议成功事件各一次，配置/缺失渠道/上游错误的真实状态与顺序由增强日志用例固定，取消/未知异常仍按原流程传播。78 个观测/诊断相关用例及全量 2719 个通过，15 个公开入口签名一致；未以此声称全部极端流组合已覆盖。
- MultiAgent 主循环已按准备、事件/注入接收、等待唤醒、模型调度、空闲/活动等待与清理命名，输入协议独立，生命周期补中文代次/预占/历史提交意图。保留同一协调器、状态字符串及持久化格式，2 个注入租约/取消用例及原运行时回归通过。
- MultiAgent WebSocket 会话已持有活动/终态/身份/注入状态，发送、单响应执行、接收分派和三类命令独立；入口保留认证/限额和 socket/stop/sendGate using。2 个拒绝中断用例及原终态故障注入断言通过，原错误/插值文本和公开签名一致。原故障测试观察路径跟随显式状态调整，门控/超时/释放断言未削弱。
- Native store index 统一使用值类型租约，保留发布入口先排空列表/解锁再发布/抛错，以及资源路径同步/异步/非阻塞区别；session/ActivityLock/child permit 次序保持。manifest 读写/回滚/原子写归位，缺失/既定解析与校验失败沿用磁盘恢复，其他 IO/权限不扩大捕获。6 个新用例、464 个相关用例及全量 2729 个通过，10 个公开/内部签名一致；真实多实例/极端并发不据此声称覆盖。
- 前端共享放弃草稿确认已接入 Channels、Access Keys、Users、Web Search、Model Catalog，Channels 四处关闭使用共享绑定，页面仍持有脏状态和关闭动作。原始/归并列表已提取为类型展示组件，父页仍持有数据、列、选择、全局索引与命令；13 个新组件用例和 1 个页面级选择用例通过。
- 渠道列定义/持久化及选择事实已归入类型 state/composable；父页仍负责刷新/视图切换/删除清理和 nextTick 表格恢复，原存储与无 ID/非数组边界保持，无新增兜底。17 个列契约和 8 个选择用例通过。
- 单项/批量诊断展示已归入类型 Dialog，父页仍持有 form/row、请求、取消和关闭；详情判断仅声明原真值所保证的类型谓词，3 个纯规则、15 个组件用例通过。新增 10 个浏览器诊断用例固定请求载荷、错误原文、关闭策略与响应前取消，并用真实临时 HTTP 流证明开始读取 SSE 正文后关闭/取消会断开连接。
- 渠道编辑抽屉及定价列表/模型编辑已归入类型组件，仍借用原 draft/compat/Catalog 和定价状态；原快照、dirty、保存/关闭、模型发现与批量映射保持。新增 17 个组件用例和 10 个浏览器用例固定 POST/PUT/DELETE、错误路径、继承/覆盖/峰谷、确认与取消，均通过。
- 编辑生命周期已归入 useChannelEditor，持有唯一草稿/compat/headers、快照/dirty、打开/关闭/复制和保存构建，原列表 persist 和页面校验提示/成功提示/刷新顺序保持。14 个新状态用例及原页面编辑/定价回归通过；默认草稿入参只扩大类型声明，不改运行时字段映射。
- Channels View 已完成 lang=ts 与 ref/渠道/发现行/输入事件/回调类型。定价动态关系字段声明为初始化缺失的可选字段，开关声明为原事件值集合并保留严格 true；新增 6 个共享契约用例，字段/错误/取消无运行时转换或兜底。
- 最新前端门禁：lint、两个类型检查、110 个 Node 用例、699 个 Vitest 用例及 build 全部通过；完整 58 个 E2E 通过，最终采样修订后 1 个跨布局专项再次通过。原 TPS、Channels/Logs/认证/草稿用例保留；Catalog 补齐草稿/共享 Form/三类展示与结构契约、实际 filechooser/分页/文件提交/移动覆盖/截图，未据此声称所有人工平台边界覆盖。
- 前端原定 F0/F1/F2/F3/F4 范围已验收：Channels/Logs 展示与状态保持原所有权，Catalog Toolbar/Table/Import 展示归组件、共享 ModelEditorForm TS 完成，五类业务消息交回页面。冻结的 JS 工厂/路径/props/emits、未知扩展与原输入 null/NaN/取消保持，不新增 Query/composable/通用框架。共享表单原 UI 折扣消息仍保持，未宣称所有提示只有 View；行数只是观察值。
- 最新后端完整2767项通过（0失败/0跳过），相较上一阶段2737新增4种严格消息边界及26项六方向流边界。三类完整声明44项、NativeMcp/Canonical586项、strict及清理后相关590项及最新流专项580项通过。此前一次旧WebSocket注入波动已原样单测/全量通过，最终再次通过，未改其生产/断言。
- 严格消息局部边界、完整SSE状态/入口语义及Core/总体最终核验已完成；公开Facade/Converter同名强类型入口与必要wire边界保留，旧独立请求/响应/工具图规则已退役。后续仅建议平台验证与已排除专项，不以未执行平台测试声称线上验收。
- 潜在问题：公开门面字段恢复、原始元数据解释和内容/隔离复制仍保留局部边界；其他大扩展组合、异常内部快照组合及真实上游尚未全面验证。最终写入保留全部已固定错误顺序与协议差异；工具字段保留公开数值转换约定，不能为消除投影收紧元数据；此前 SSE 超时本阶段全量未复发。
- 推荐继续验证：六方向工具及 usage、同协议 raw 修改、失败与不完整状态、高精度参数、取消和 SSE 终态；真实上游、PostgreSQL/Redis 多实例与桌面 smoke 仍未执行。
- 原有包引用、可空引用与 xUnit 分析器警告保留，未修改无关代码；未提交、未发布。

### P2.2.4a：MCP 服务器元数据契约

- 状态：已完成，原有 4 个用例通过；随后增加 2 个强类型优先用例，当前 6 个通过。
- 文件：新增 `CanonicalNativeToolMetadataTests.cs`、本文，共 2 个文件。
- 目标：固定 MCP 的服务器名、调用 ID、参数、成功/错误结果以及 Canonical 序列化后跨协议行为。
- 兼容边界：旧调用方可只在扩展中提供 `server_name`，非字符串值原本也可输出；新增强类型字段不能据此新增拒绝或丢失扩展值。
- 后续拆分：模型字段与映射及测试为 3 文件单元；强类型 Messages 写入、门面与本文为 3 文件单元；生产并轨与对应边界测试及本文为 3 文件单元。
- 风险：MCP 与普通工具的字段及结果关联不同，不能把服务器名和结果当成未知数据丢弃。

### P2.2.4b：强类型 MCP 服务器名

- 状态：已完成，142 个 Canonical/MCP 相关测试通过。
- 文件：`CanonicalRequest.cs`、`CanonicalModelMapper.cs`、`CanonicalNativeToolMetadataTests.cs`，共 3 个文件；记录在后续 Messages 写入单元同步更新。
- 实现：`CanonicalToolCall.ServerName` 为可选字段；请求与响应映射读取合法字符串并移除重复扩展，写入时类型字段优先。
- 冻结边界：未指定类型字段时允许旧扩展回退；非字符串旧服务器值仍保留在扩展，不新增反序列化拒绝。

### P2.2.5：Canonical 响应直接写入 Messages

- 状态：已完成，426 个相关 Canonical/MCP/协议/SSE/性能回归用例通过。
- 文件：新增 `ProtocolConverter.CanonicalMessagesResponse.cs`、`ProtocolConversionFacade.cs`、本文，共 3 个文件。
- 实现：直接读取 `CanonicalResponse`、工具调用/结果和 usage，不先产生中间响应图；MCP 服务器名由类型字段或兼容扩展提供。
- 冻结边界：错误形状、文本先于工具块、MCP 按 ID 查找第一个结果、命名空间、stop reason、usage、同协议 raw 投影不变。
- 非目标：既有非流式 Messages 出站不生成思考块，不在本轮增加；SSE 的思考/签名规则独立保留。
- 后续：生产图 Messages 写入仍待并轨，新增强类型写入不是总目标完成。

### P2.2.6a：旧 Messages 图入口兼容测试

- 状态：已完成，8 个用例在替换生产写入前全部通过。
- 文件：新增 `CanonicalLegacyMessagesProjectionTests.cs`、本文，共 2 个文件。
- 目标：固定原始标量 ID 与结果匹配、空 ID、首个重复结果、高精度输入对象、参数解析回退及非布尔旧错误值。
- 原则：数字 ID 与字符串 ID 不相等，不能在投影中统一 `ToString()` 后误配结果；非流式 Messages 既有不输出思考块的行为不变。
- 下一单元：`ProtocolConverter.Responses.cs` 与本文，共 2 个文件，接入已验证的 Messages 强类型内核；兼容投影只保留边界值与关联，不维护第二套写入规则。

### P2.2.6b：生产 Messages 响应写入并轨

- 状态：已完成，468 个相关用例与后端全量 2233 个测试通过，0 失败、0 跳过。
- 文件：`ProtocolConverter.Responses.cs`、本文，共 2 个文件。
- 实现：删除旧 Messages 组装主体，生产图与门面调用同一个 `RenderCanonicalMessagesResponse`；类型核心保持文本、MCP 和普通工具规则。
- 关联边界：旧图按原始值及类型选取首个 MCP 结果，投影时使用内部索引键避免字符串化碰撞，输出前恢复原始 ID；索引键不出现在 wire。
- 兼容边界：保留原始模型/根 ID、输入对象、高精度值、MCP 名称/服务器和非布尔旧错误值；解析回退沿用原函数，不新增必填校验。
- 风险：临时投影和输入序列化仍有额外开销；跑已有矩阵、MCP、旧图、SSE 与性能门禁，后续入站迁移再移除过渡适配。

### P2.2.7a：Responses 工具名称契约并轨准备

- 状态：已完成，535 个相关 Canonical/协议/MCP/SSE/工具兼容用例通过。
- 文件：`ProtocolConverter.Responses.cs`、本文，共 2 个文件。
- 实现：工具名称契约工厂接收明确的 native type、已恢复名称和 namespace；旧图调用点提取这些值，后续强类型写入直接提供同一组值。
- 冻结边界：不再次规范化已恢复的名称，不把分隔符猜成 namespace，不改变原生/custom 工具类型契约。
- 后续：强类型 Responses 写入、门面与本文为 3 文件单元；随后补旧入口的动态 ID、MCP、状态与精度测试，再并轨生产入口。

### P2.2.7b：Canonical 响应直接写入 Responses

- 状态：已完成，535 个相关回归用例通过。
- 文件：新增 `ProtocolConverter.CanonicalResponsesResponse.cs`、`ProtocolConversionFacade.cs`、本文，共 3 个文件。
- 实现：直接读取强类型响应、工具/结果和 usage；工具项复用已有名称契约与原生/custom wire 工厂，文本/拒绝消息共享同一外壳。
- 冻结边界：reasoning→文本→拒绝→工具的顺序、动态 ID 前缀、思考加密内容回退、MCP 首个匹配结果、incomplete details、failed 携带已有输出等行为不变。
- 校验：门面的来源和显式状态校验继续在原位置；类型写入核心不将这些额外校验传播给生产图入口。
- 过渡状态：三个合法目标的门面响应出站已直接使用强类型；旧生产 Responses 写入、入站与 raw 投影仍待迁移，未完成总目标。

### P2.2.8a：旧 Responses 图入口兼容测试

- 状态：已完成，7 个用例在替换生产写入前全部通过。
- 文件：新增 `CanonicalLegacyResponsesProjectionTests.cs`、本文，共 2 个文件。
- 目标：固定内容顺序、动态 ID 前缀、原始模型/创建值、MCP 类型关联与缺失 ID 生成、旧错误 truthiness、高精度参数和引用深拷贝。
- 状态边界：failed 仍保留已有输出，原本存在的 incomplete details 不因 failed 覆盖消失；不把门面的显式状态约束传播到生产图。
- 下一单元：`ProtocolConverter.Responses.cs` 与本文，共 2 个文件，将旧 Responses 写入并入类型核心，工具项继续复用同一原生 wire 工厂。

### P2.R1：长参数投影的分配回归

- 状态：已修复，三个原分配门禁全部通过；完整协议回归继续验证。
- 复现单元：新增 `CanonicalLegacyArgumentAllocationTests.cs`、本文，共 2 个文件。
- 场景：50 万字符参数字符串；Chat/Responses 保留原字符串引用，Messages 仅承担一次必要的 JSON 对象解析。
- 门禁：暖机后按当前线程分配量测量，非解析目标允许固定 64 KiB，Messages 另允许结果字符串的必要 UTF-16 分配，不把时间或费用预算引入目标。
- 修复拆分：模型、Chat 核心和图投影为 3 文件单元；Messages/Responses 核心和图投影为 3 文件单元；记录随下一文档单元更新。
- 原则：公共 Canonical `Arguments` 及序列化契约不变，内部图投影可保留原始不可变字符串引用，不增加第二套参数转换规则。
- 复现数据：Chat 分配 1,503,848 bytes，Messages 分配 3,504,696 bytes；原门禁分别为 65,536 与 1,065,536 bytes。
- 测试沿用既有 `Protocol performance` 非并行 collection，避免共享数组池争用导致分配噪音，不通过调整断言放宽回归。
- 修复：`CanonicalToolCall` 的内部 `ArgumentText` 保留原始不可变字符串，不参与公共模型序列化；三个类型写入核心复用该原文，Messages 不再重复解析字符串参数。
- 修复单元分别为：`CanonicalRequest.cs`/Chat 核心/图适配 3 文件；Messages 核心/Responses 核心/图适配 3 文件；未修改公共 `Arguments` 类型或已有序列化契约。

### P2.2.8b：生产 Responses 响应写入并轨

- 状态：已完成，545 个相关用例和后端全量 2243 个测试通过，0 失败、0 跳过。
- 文件：`ProtocolConverter.Responses.cs`、本文，共 2 个文件。
- 实现：删除旧 Responses 写入主体，生产图与门面共享 `RenderCanonicalResponsesResponse`；投影、写入、边界还原三个阶段各自命名。
- 关联：MCP 按原始 ID 类型匹配结果，缺失 MCP ID 先生成再匹配；普通函数保留缺失 call_id 行为，索引键只用于内部关联。
- 边界：保留原始模型、创建值、引用深拷贝、MCP 参数/服务器/结果值和函数参数精度；可直接复用的参数字符串不再次解析或序列化为 DOM。
- 风险：旧非字符串值仍需类型投影及兼容还原；跑状态、原生工具、长参数分配、矩阵及全量回归，不能据此宣称入站与 SSE 已完成。

本轮收尾仅更新本文的测试结果及继续执行点，不修改生产代码；总目标保持 active，后续范围和授权不变。

### P2.3.1：响应入站 wire 元数据准备

- 状态：已完成类型记录与三个写入核心接入，90 个 wire/Canonical/分配相关用例通过。
- 单元：`CanonicalResponse.cs`/Chat 核心/`CanonicalWireIdentityTests.cs`；Messages 核心/Responses 核心/同一测试；每单元 3 个文件。
- 工具单元：`CanonicalRequest.cs`/Chat 核心/`CanonicalWireToolValueTests.cs`；Messages 核心/Responses 核心/同一测试；每单元 3 个文件。
- 目的：内部 wire 身份、名称和参数值不参与公共序列化，使生产直接生成类型对象时仍保留数字 ID、空值和精度；公开 Canonical 字段继续保持权威。

### P2.3.2a：Chat 响应直接读取到 Canonical

- 状态：公开快照读取已完成，288 个 Canonical/性能/兼容相关用例通过。
- 文件：新增 `ProtocolConverter.CanonicalChatResponseReader.cs`、`ProtocolConversionFacade.cs`、本文，共 3 个文件。
- 实现：复用原有工具名称/类型恢复、custom 参数解码、reasoning 和 usage 规则，直接生成响应与调用类型，不再先生成响应中间图。
- 快照：Raw 只捕获一次，根扩展与 usage 明细引用不可变快照；保留原状态优先级、模型恢复、创建值和字段序列化。
- 生产：读取器预留内部 wire 值路径，生产主链和 raw 基线随后并轨；暂未据此标记 Chat 入站完全完成。

### P2.3.2b：响应 wire 错误与引用

- 状态：类型字段与三个写入接入完成，95 个 wire/Canonical/分配契约用例通过。
- 单元：`CanonicalResponse.cs`/Chat 核心/`CanonicalWireResponseValueTests.cs`；Messages 核心/Responses 核心/同一测试；每单元 3 个文件。
- 目的：生产的 wire 错误和引用保持原值及精度，错误隔离和 Responses 引用深拷贝不变；不参与公共模型序列化。

### P2.3.2c：Chat 生产读取和 raw 基线准备

- 状态：已完成，后续相关回归与后端全量 2260 个测试通过。
- 文件：`ProtocolConverter.CanonicalChatResponseReader.cs`、`CanonicalModelMapper.cs`、本文，共 3 个文件。
- 生产：直接保留 wire 错误、引用和参数值，不先复制成 JSON DOM；公共快照仍生成已定义的序列化字段。
- raw：Chat 同协议修改基线直接复用既有 raw 快照读取到 Canonical，不重新捕获 wire，不再依赖旧响应图解析。
- 后续：生产跨协议主链接入后删除旧 Chat 入站解析；其他协议和请求/SSE 仍继续迁移。

### P2.3.2d：Chat 生产响应主链接入

- 状态：已完成，558 个相关回归用例通过。
- 文件：`ProtocolConverter.cs`、`ProtocolConverter.Responses.cs`、本文，共 3 个文件。
- 实现：Chat 上游跨协议响应直接读取为 `CanonicalResponse`，再按客户端协议交给共享类型写入；不创建响应中间图。
- 冻结边界：公开签名、同协议短路、originalModel、工具映射、失败与不完整语义、text format 后处理仍在既有边界；不把门面的状态校验传播到生产。
- 后续：相关矩阵与性能门禁通过后，退役旧 Chat 图读取，并继续其他协议。

### P2.3.2e：退役旧 Chat 响应图解析

- 状态：旧解析函数已删除，558 个相关回归用例通过。
- 文件：`CanonicalModelMapper.cs`、`ProtocolConverter.Responses.cs`、本文，共 3 个文件。
- 实现：生产、门面和 Chat raw 基线共用类型读取器；保留的内部图辅助入口仅投影同一类型结果，不再维护 Chat 协议解析。
- 映射：兼容投影保留内部 wire ID、模型、创建值、错误、引用和工具参数，公开 Canonical 对象没有这些内部值时行为不变。
- 范围：Chat 入站主链已不经过响应中间图，其他协议入站及请求/SSE 仍未完成。

### P2.3.2f：清理旧 Chat 入站残留

- 状态：已完成，后端全量 2260 个测试通过，0 失败、0 跳过。
- 文件：`ProtocolConverter.Usage.cs`、`SseStreamConverter.MessagesToChat.cs`、本文，共 3 个文件。
- 实现：不保留第二套 Chat usage 读取或已删除的解析名称；未改变 SSE 执行逻辑。
- 后续：继续 Messages/Responses 类型入站读取，requests、SSE 状态及旧图最终退役仍未完成。

本阶段 wire 身份、工具值、错误/引用共新增 17 个测试。内部记录不参与公共 Canonical 序列化；公共模型没有内部 wire 数据时仍沿用既有类型字段。实际生产 Chat 响应不再创建响应中间图，保留的内部图辅助入口仅做同一类型结果的兼容投影。

### P2.3.3a：MCP 入站结果 wire 记录

- 状态：结果与服务器 wire 记录已接入类型写入，85 个 MCP/旧入口/快照用例通过。
- 单元：`CanonicalRequest.cs`/`CanonicalResponse.cs`/Messages 核心；Responses 核心/新增 `CanonicalWireMcpResultTests.cs`/本文；每单元 3 个文件。
- 目标：生产入站直接生成类型对象时保留原始 ID 类型、输出精度、服务器值与旧错误字面值，不创建结果中间图。
- 规则：Messages 按原 ID 匹配并字面输出 is_error；Responses 先生成缺失 MCP ID，并按旧 truthiness 选择 error/output。
- 边界：内部 wire 字段不参与公共模型序列化，公开字段与既有快照语义不变。

### P2.3.3b：响应快照扩展规则共享

- 状态：共享筛选逻辑已提取，随后与新读取器一起回归。
- 文件：`ProtocolConverter.CanonicalChatResponseReader.cs`、本文，共 2 个文件。
- 实现：根扩展按各协议已占用字段筛选，失败时 status/error 接管；usage 非规范计数字段共享同一不可变快照读取。
- 非目标：不改变字段筛选、创建值、状态或公开序列化规则，不增加全 payload 复制。

### P2.3.3c：Messages 响应直接类型读取

- 状态：公开快照读取已完成，301 个相关用例通过。
- 文件：新增 `ProtocolConverter.CanonicalMessagesResponseReader.cs`、`ProtocolConversionFacade.cs`、本文，共 3 个文件。
- 实现：直接生成响应、调用和结果类型，复用工具名称恢复、custom 解码、thinking/redacted 编码及缓存聚合。
- 快照：保持 Raw 一次捕获、原状态/创建值优先级与扩展规则；生产路径保留 wire 值，不把 ID、错误或服务器值强制转换。
- 后续：接入生产和 raw 基线，再退役旧 Messages 图读取。

### P2.3.3d：Messages 生产与 raw 基线并轨

- 状态：已完成，566 个相关回归与后端全量 2264 个用例通过，0 失败、0 跳过。
- 文件：`ProtocolConverter.cs`、`CanonicalModelMapper.cs`、本文，共 3 个文件。
- 实现：生产跨协议 Messages 响应直接交给类型读取与共享写入，不创建响应中间图；raw 修改基线复用既有不可变快照。
- 兼容：辅助映射保留结果 wire ID/输出/错误和服务器值；公共 Canonical 没有内部记录时仍沿原字段映射。
- 后续：回归通过后删除旧 Messages 图解析和 usage 图读取。

本轮新增 4 个 MCP wire 结果用例，内部结果记录不参与公共序列化；命名冲突经编译复现后修正变量名，无逻辑变化。当前测试和构建保留既有包引用、可空引用与 xUnit 警告，未改动无关模块或部署状态。

### P2.3.3e：退役旧 Messages 图解析

- 状态：旧 Messages 响应及 usage 图解析已删除，566 个相关回归用例通过。
- 文件：`ProtocolConverter.Responses.cs`、`ProtocolConverter.Usage.cs`、本文，共 3 个文件。
- 实现：保留的图辅助入口投影同一类型读取结果，不再维护 Messages 协议解析；生产与 raw 基线已直接使用类型读取。
- 边界：不改变创建值、签名、MCP、缓存及公开快照规则，随后继续 Responses 入站。

### P2.3.4a：Responses 响应直接类型读取

- 状态：公开快照读取已完成，301 个相关用例通过。
- 文件：新增 `ProtocolConverter.CanonicalResponsesResponseReader.cs`、`ProtocolConversionFacade.cs`、本文，共 3 个文件。
- 实现：直接生成响应、工具和结果类型，复用 reasoning、refusal、引用及原生/custom 工具识别，服务端执行 tool_search 仍忽略。
- 边界：保留 MCP ID/服务器/参数/结果、输出与 error 优先级、状态/创建值快照和 usage 规则；生产路径保留 wire 值，不提前复制 DOM。
- 后续：接入生产及 raw 基线后删除旧 Responses 图解析，其他请求/SSE 仍继续迁移。

### P2.3.4b：Responses 生产与 raw 基线接入

- 状态：生产及 raw 基线已切到类型读取，566 个相关用例通过。
- 文件：`ProtocolConverter.cs`、`CanonicalModelMapper.cs`、本文，共 3 个文件。
- 实现：三个合法上游响应都直接读为 `CanonicalResponse`，再交给共享类型写入；Responses raw 基线复用既有不可变快照。
- 冻结边界：同协议短路、originalModel、失败/incomplete、工具/mcp、JSON schema 后处理和公共序列化不变。
- 后续：通过矩阵及分配门禁后退役最后一个旧响应图解析，继续请求/SSE。

### P2.3.4c：退役最后的响应图解析

- 状态：已完成，后端全量 2264 个测试通过，0 失败、0 跳过。
- 文件：`ProtocolConverter.Responses.cs`、`ProtocolConverter.Usage.cs`、本文，共 3 个文件。
- 实现：三个非流式响应上游均直接类型读取，生产和门面共享同一类型写入；保留的辅助图接口不再维护协议解析。
- 未完成：请求链、SSE 状态、旧图辅助接口最终删除及其他 Core/前端/MultiAgent 单元仍继续推进，不能标记总目标完成。

本阶段三个响应上游不再先生成协议中间图；同协议 raw 修改仍有兼容投影，辅助图接口尚未全部删除。没有修改 public 方法签名、数据库、缓存策略、权限、计价、failover 或部署状态；真实上游和超大扩展组合继续保留验证缺口。

### P2.4.1a：类型 Chat 请求写入准备

- 状态：类型请求写入已新增，调用点与测试接入随后执行。
- 文件：`CanonicalModelMapper.cs`、新增 `ProtocolConverter.CanonicalChatRequest.cs`、本文，共 3 个文件。
- 实现：直接读取 Canonical 请求的消息、参数、工具与选择；消息/工具局部投影复用原有规则，不先生成整个请求中间图。
- 边界：内部投影函数仍不是第二套转换内核，随后将门面与生产路径接到同一写入，局部工具/内容转换仍需继续类型化。

### P2.4.1b：门面 Chat 请求写入接入

- 状态：已接入，410 个 Canonical/兼容/所有权/性能相关用例通过。
- 文件：`ProtocolConverter.CanonicalFacade.cs`、本文，共 2 个文件。
- 实现：同 Chat 与跨协议桥接规范化之后使用类型 Chat 请求写入；来源语义校验、工具计划、原文调用和未知历史合并仍在既有位置。
- 过渡：桥接规范化和局部消息/工具投影还未完全类型化，生产请求图路径也待迁移；不把门面接通视为总目标完成。

### P2.4.R1：Chat 请求生产投影兼容复现

- 状态：已修复，原 4 个用例及 414 个相关回归用例通过；随后补充的边界以 P2.4.1d 记录为准。
- 复现单元：新增 `CanonicalLegacyChatRequestTests.cs`，固定旧生产已接受的数字调用 ID、空名称、数字名称和高精度参数，共 4 个用例。
- 复现结果：旧生产断言通过，类型投影 4 个用例全部失败；数字身份触发字符串反序列化异常，空名称触发额外校验，参数 `0.123456789012345678` 被舍入为 `0.12345678901234568`。
- 修复单元：`CanonicalRequest.cs`、`CanonicalModelMapper.cs`、`ProtocolConverter.CanonicalChatRequest.cs`，共 3 个文件。
- 实现：内部生产投影保留参数、工具选择、工具声明和调用身份原值；公开 Canonical 的校验、数值转换与序列化约定不变，不修改测试期望掩盖差异。
- 风险：归一化图和局部消息/工具投影仍存在；超大参数与扩展的额外 DOM 分配还需单独验证。

### P2.4.1c：生产 Chat 请求写入接入

- 状态：已接入，414 个相关用例通过。
- 文件：`ProtocolConverter.cs`、`CanonicalLegacyChatRequestTests.cs`、本文，共 3 个文件。
- 实现：跨协议 Chat 请求从既有归一化边界生成类型对象，复用门面的类型写入核心；Responses 工具名称计划、模型覆盖与选择一致性处理仍在原位置。
- 冻结边界：同协议短路、公开签名、owned attempt 隔离和门面额外校验不变；未据此完成请求读入、其他目标写入或完整目标。

### P2.4.R2：请求大字段分配回归

- 状态：已修复，三个新增分配门禁和 417 个相关回归用例通过。
- 复现单元：`CanonicalLegacyArgumentAllocationTests.cs`，新增长参数、大 metadata 和大 schema 三个用例，沿用既有非并行性能 collection。
- 复现结果：50 万字符字段分别产生 1,508,840 / 502,952 / 505,496 bytes 分配，超过归一化之后投影的固定 64 KiB 门禁。
- 修复单元：`CanonicalRequest.cs`、`CanonicalModelMapper.cs`、本文，共 3 个文件。
- 实现：内部 wire 路径不为已保留的参数、选择、内容、schema 和调用参数重复构造 JSON DOM；局部扩展直接记录原值，公开 Canonical 读取与序列化不变。
- 非目标：不移除必要的公共输入隔离、前置归一化或 schema 处理，未放宽断言。

### P2.4.1d：退役旧 Chat 请求写入主体

- 状态：已完成，后端全量 2277 个测试通过，0 失败、0 跳过。
- 准备单元：`CanonicalRequest.cs`、`CanonicalModelMapper.cs`、Chat 写入，保留模型与角色 wire 值；辅助入口没有来源信息时不指定来源协议。
- 复现：两个原始模型/角色用例先失败后通过；普通工具结果的字符串/数字 `is_error` 被新增布尔校验误拒绝，显式 `tool_calls: null` 被改为空数组，均在修复前通过最小测试复现。
- 本单元文件：`CanonicalModelMapper.cs`、`ProtocolConverter.Requests.cs`、本文，共 3 个文件。
- 修复：仅内部 wire 路径区分 null 调用列表，不验证 Chat 不输出的旧错误标记；公开 Canonical 的严格校验、字段与序列化仍保持原状。
- 退役：删除 `CanonicalToChatRequest` 旧主体，图辅助入口仅投影到同一类型写入器；生产与门面共用规则，不再保留第二套 Chat 请求写入主体。
- 未完成：生产请求仍有归一化图，Messages/Responses 请求出站、直接类型入站、工具局部投影、SSE 与其余方案单元继续推进；不能标记总目标完成。

### P2.4.2a：Responses 请求兼容与局部投影准备

- 状态：5 个旧入口契约用例在替换前全部通过，随后补充两处兼容用例并完成修复，430 个相关用例通过。
- 契约单元：新增 `CanonicalLegacyResponsesRequestTests.cs`、本文，固定 MCP 数字 ID/服务器值、错误 truthiness、空助手内容、参数精度和目标字段优先级。
- 准备单元：`CanonicalRequest.cs`、`CanonicalModelMapper.cs`、新增 `ProtocolConverter.CanonicalRequestProjection.cs`，共 3 个文件，内部保留 MCP 原始错误标记。
- 写入单元：新增 `ProtocolConverter.CanonicalResponsesRequest.cs`、Chat 写入、本文，共 3 个文件。
- 实现：共享参数和消息局部投影；Responses 类型写入复用现有输入项、内容和工具规则，Chat 不再复制相同的投影处理。
- 风险：生产请求仍经过归一化图，工具/内容局部转换还未完全类型化；接入前后分别运行契约、六方向矩阵与分配门禁，不提前标记总目标完成。

### P2.4.2b：Responses 请求生产并轨及旧主体退役

- 状态：已完成，后端全量 2287 个测试通过，0 失败、0 跳过。
- 复现：类型投影对旧入口忽略的非字符串消息名称、非对象与缺字段函数历史增加了拒绝；两个最小用例先复现失败，再修内部 wire 读取，公开 Canonical 严格读取不变。
- 修复单元：请求模型、Mapper、共享局部投影，共 3 个文件；原始名称/推理/调用类型和缺失函数字段留在内部 wire 记录，不参与公共序列化。
- 本单元：`ProtocolConverter.cs`、`ProtocolConverter.Requests.cs`、本文，共 3 个文件。
- 退役：删除 `CanonicalToResponsesRequest` 旧主体，生产及门面的桥接请求共用 `RenderCanonicalResponsesRequest`；同协议短路、来源、工具计划和选择一致性仍在原位置。
- 性能单元：`CanonicalLegacyArgumentAllocationTests.cs`，长参数、metadata 和 schema 的固定分配门禁同时覆盖 Chat/Responses，6 个请求用例全部通过，不放宽原有阈值。
- 未完成：Messages 请求写入、三协议直接类型请求读取、局部工具/内容投影、SSE 和其他 Core/前端/MultiAgent 单元仍须完成。

本阶段请求新增 23 个用例；兼容差异均先最小复现、再修内部投影，未改测试期望。未提交、部署或访问真实数据库。公开签名、同协议短路、门面额外校验及业务行为仍按冻结边界保持；后端既有 NU1510、可空引用与 xUnit 警告未顺带处理。前端、Playwright、真实上游和未知超大消息扩展组合尚未在本阶段重新验证，总目标继续 active。

### P2.4.3a：Messages 请求旧入口契约

- 状态：10 个旧入口契约用例全部通过，类型写入对照随后执行。
- 单元：新增 `CanonicalLegacyMessagesRequestTests.cs`、本文，共 2 个文件。
- 契约：MCP 原始 ID/服务器/参数/错误标记、签名 thinking 块顺序与预算优先级、无签名推理文本回退、系统消息顺序、参数精度和缺字段函数调用。
- 冻结边界：不将错误标记转换为布尔，不将无签名推理改成原生 thinking；保留已有目标字段优先级与默认 max_tokens。
- 后续单元：Messages 类型写入/测试/本文为 3 文件；通过对照后，生产入口/旧 Requests/本文为 3 文件，移除最后一个请求写入旧主体。

### P2.4.3b：Messages 类型请求写入

- 状态：已实现，10 个完整输出对照用例与 443 个相关回归用例通过。
- 文件：新增 `ProtocolConverter.CanonicalMessagesRequest.cs`、`CanonicalLegacyMessagesRequestTests.cs`、本文，共 3 个文件。
- 实现：参数/工具处理与历史组装分开；复用共享局部投影和现有内容/工具转换，历史循环只投影单条消息，不先生成整份 Canonical 请求图。
- 冻结：系统消息顺序、普通/MCP 工具结果、签名块与无签名文本回退、thinking 预算、输出格式与默认参数不变。
- 测试：旧图写入与新类型写入做完整 JSON 对照，随后再检查明确字段断言；不规范化或放宽已固定的差异。

### P2.4.3c：Messages 生产接入与旧请求写入退役

- 状态：已完成，后端全量 2300 个测试通过，0 失败、0 跳过；Messages 三个请求分配门禁全部通过。
- 单元：`ProtocolConverter.cs`、`ProtocolConverter.Requests.cs`、本文，共 3 个文件。
- 实现：三种合法请求目标均复用对应类型写入器；删除最后一个 `CanonicalToMessagesRequest` 旧主体，图辅助入口只做类型适配，不维护第二套协议写入。
- 冻结：同协议短路、来源、工具计划、模型覆盖和选择一致性仍在原位置；unsupported target 的既有拒绝边界不变。
- 性能单元：`CanonicalLegacyArgumentAllocationTests.cs`、本文，共 2 个文件；请求长参数/metadata/schema 门禁扩展至 Messages，参数解析只允许必要结果字符串的 UTF-16 分配，其他场景继续固定 64 KiB，不放宽原门禁。
- 未完成：生产请求仍先创建归一化图；直接类型请求入站、工具/内容局部类型化、门面桥接退役、SSE 和其余完整方案单元仍需推进。

### P2.4.4a：请求字段读取边界

- 状态：已提取，6 个新增字段契约用例与 28 个字段/兼容/分配相关用例通过。
- 单元：`CanonicalModelMapper.cs`、新增 `CanonicalRequestFieldReaderTests.cs`、本文，共 3 个文件。
- 实现：原图适配器复用字段读取方法；直接协议读取可提供局部历史、声明、选择和参数，不先创建整份中间图。
- 测试：三个来源的公开类型/序列化和内部 wire 值分别固定，内部字段跨三个目标保留数字身份与参数对象精度。
- 冻结：公开严格读取与序列化、内部 wire 容错和来源记录不变；后续协议历史解析共享，不复制三套规则。
- 验证边界：公开对象实际序列化；内部 wire 载体按既有约定不构造公开参数 DOM，检查序列化元数据中排除内部字段，不新增“内部载体直接 JSON 序列化”的公开契约。

### P2.4.4b：三协议请求直接类型读取准备

- 状态：已新增并共享历史解析，随后生产接入及后端全量 2311 个测试通过。
- 单元：新增 `ProtocolConverter.CanonicalRequestReader.cs`、`ProtocolConverter.Requests.cs`、本文，共 3 个文件。
- 实现：从局部历史/声明/选择/参数生成 Canonical；三协议历史解析成为共享函数，旧图适配器复用它们，不保留第二套历史归一化规则。
- 冻结：Responses 工具历史关联修复、系统消息合并、plan-mode 指令追加的顺序不变；渠道 compat、工具计划和参数复制仍沿原规则执行。
- 过渡：门面桥接、局部消息/声明图和公开图辅助入口仍存在，不能将生产直接读取准备视为完整目标完成。

### P2.4.4c：生产请求直接类型读取接入

- 状态：已完成，后端全量 2311 个测试通过，0 失败、0 跳过。
- 单元：`ProtocolConverter.cs`、新增 `CanonicalRequestReaderTests.cs`、本文，共 3 个文件。
- 实现：合法跨协议请求直接读取到 Canonical 再写入目标协议，主链不再构造整份 Canonical 请求图；非法 target 沿原适配器边界拒绝。
- 测试：三个来源对三个目标的完整输出对照与模型/参数精度断言；非法 Responses input 和未知来源的错误类型/文本保持不变。
- 未完成：门面仍有 Responses 桥接，局部历史、消息/声明投影和兼容图辅助入口仍需退役；SSE 与其余方案单元范围不变。

本阶段新增 24 个用例（Messages 旧入口 10、请求分配 3、字段读取 6、直接协议读取 5），后端全量 2311 个通过。公开对象实际序列化与内部 wire 字段排除分别验证，不新增内部载体序列化约束；默认值、thinking/MCP、参数精度、owned 隔离与非法输入边界保持原契约。尚未重新执行前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证；未知超大消息扩展组合仍是边界缺口。未提交、部署或修改 AGENTS.md，目标保持 active，按一次性授权继续完整范围。

### P2.4.5a：门面请求读取与公开字段契约

- 状态：14 个门面读取/直接编辑/custom 拒绝基线用例全部通过。
- 单元：新增 `CanonicalFacadeRequestReaderTests.cs`、本文，共 2 个文件。
- 契约：三来源公开身份/序列化/输入隔离，直接编辑公开 Content/Arguments 后对九个方向的字段权威性，以及 custom 输入必须为原始字符串的既有拒绝。
- 重点：编辑用例不先序列化 Canonical，防止快照中转掩盖内部 wire 值陈旧的问题。
- 后续：共享名称恢复/局部选择器为 3 文件单元；门面直接类型读取/公开入口/本文为 3 文件单元；对照通过后退役旧读取入口。

### P2.4.5b：门面局部名称恢复与共享选择器

- 状态：已提取，471 个相关回归用例通过；公开入口暂未切换。
- 单元：`ProtocolConverter.CanonicalFacade.cs`、`ProtocolConverter.CanonicalRequestReader.cs`、本文，共 3 个文件。
- 实现：声明身份、namespace、native type 和 custom 参数恢复只接收局部历史/声明；直接读取复用来源、历史与工具选择器，不依赖整份 Canonical 图。
- 冻结：恢复名称和原文的顺序、源 ID 关联、门面的既有错误类型/原文要求不变；生产读取不执行门面额外校验。

### P2.4.5c：门面直接类型请求读取准备

- 状态：完整公开序列化对照通过，74 个门面/读取相关用例通过。
- 单元：`ProtocolConverter.CanonicalRequestReader.cs`、`CanonicalFacadeRequestReaderTests.cs`、本文，共 3 个文件。
- 实现：一次隔离输入，局部历史/工具恢复后直接生成公开 Canonical，不先创建整份中间图；公开字段仍使用原有严格读取和 JSON DOM 契约。
- 测试：三来源的完整公开序列化结果对照、原始输入隔离，以及 custom 原文拒绝的错误文本一致性；已固定的直接字段编辑九方向测试保持不变。
- 过渡：公开入口尚未切换，输出的 Responses 桥接与局部图投影仍未退役。

### P2.4.5d：门面读取接入与旧整图入口退役

- 状态：已完成，后端全量 2325 个测试通过，0 失败、0 跳过。
- 单元：`ProtocolConversionFacade.cs`、`ProtocolConverter.CanonicalFacade.cs`、本文，共 3 个文件。
- 实现：公开 ToCanonicalRequest 直接读取局部字段后生成类型对象，删除 `ToFacadeCanonicalRequest` 旧整图包装；生产和门面共享历史与工具读取，门面特有的名称恢复/严格校验保持独立边界。
- 冻结：公开签名、source 身份、custom 原文、输入隔离及可序列化字段保持原状；直接编辑无需先经过序列化快照。
- 未完成：ConvertRequestWithMetadata 仍经过公开类型到图投影和 Responses 桥接，消息/工具局部投影、SSE 与其他方案范围继续推进。

### P2.4.6a：门面请求输出边界契约

- 状态：17 个原整图输出边界用例全部通过；新旧类型输出对照随后执行。
- 单元：新增 `CanonicalFacadeRequestConversionTests.cs`、本文，共 2 个文件。
- 契约：null 上游模型的既有目标差异、null 角色默认值、无效调用先于无效协议枚举的校验顺序。
- 目的：类型入口迁移保留全部既有公开边界，不顺带统一默认值或收紧参数要求；与九方向直接编辑和名称/原文工具用例一起回归。
- 后续：类型输出入口/读取模式/参数投影为 3 文件单元；对照后公开入口/旧转换包装/本文为 3 文件单元。

### P2.4.6b：门面类型输出入口准备

- 状态：488 个相关用例通过，新旧输出/直接编辑/工具映射对照一致；公开调用点暂未切换。
- 实现单元：新增 `ProtocolConverter.CanonicalFacadeRequestConversion.cs`、请求读取器、共享参数投影，共 3 个文件。
- 实现：公开字段先局部投影与校验，再校验协议和语义；同 Chat 输出及其他目标使用类型写入，桥接后的请求直接类型读取，不创建首尾整份 Canonical 中间图。
- 兼容：same Chat 和跨协议 Chat 沿旧公开读取约束，其他目标沿既有 wire 兼容；保留 null 模型、null 角色、校验顺序、原文与 namespace/工具身份。
- 对照单元：`CanonicalFacadeRequestConversionTests.cs`、`CanonicalFacadeRequestReaderTests.cs`、本文，共 3 个文件；比较完整输出、九方向直接编辑及工具映射。
- 未完成：Responses wire 桥接仍需最终退役，局部历史/内容/工具投影、SSE 及其他方案单元范围不变。

### P2.4.6c：类型输出工具契约

- 状态：6 个新增工具用例及 37 个门面边界/工具对照用例全部通过。
- 单元：新增 `CanonicalFacadeTypedToolRequestTests.cs`、本文，共 2 个文件。
- 契约：namespaced custom 原文/声明选择/映射，MCP 非字符串服务器扩展与结果，原生 MCP 历史向 Chat 的既有拒绝。
- 原则：完整输出与映射都对照旧入口，并显式断言工具身份与原文；不通过规范化掩盖差异。

### P2.4.6d：门面类型输出接入及旧转换包装退役

- 状态：已完成，后端全量 2348 个测试通过，0 失败、0 跳过。
- 单元：`ProtocolConversionFacade.cs`、`ProtocolConverter.CanonicalFacade.cs`、本文，共 3 个文件。
- 实现：公开转换直接接收 Canonical，通过局部字段和类型写入处理；删除旧整图 ConvertFacadeCanonicalRequest 与图式调用恢复，不保留第二套门面转换实现。
- 冻结：公开签名、校验先后、模型/角色默认值、字段权威性、custom/MCP/namespace 和工具映射不变。
- 未完成：Responses wire 桥接与局部历史/消息/工具投影仍待退役；辅助图入口、SSE 和其余完整方案范围继续推进。

### P2.4.6e：删除无消费者的请求整图投影

- 状态：已完成，后端全量 2348 个测试通过，0 失败、0 跳过。
- 单元：`CanonicalModelMapper.cs`、本文，共 2 个文件。
- 证据：全后端 C# 调用点扫描确认 ToRequestGraph 在门面类型输出接入后只剩定义，已删除；RequestStructureFields 仍由 WriteParameters 使用，保留参数结构字段过滤。
- 边界：公开 Facade 与 ProtocolConverter 签名不变；没有删除仍被辅助入口使用的 FromRequestGraph，也没有据此宣称 Responses 桥接或 SSE 已退役。

本阶段新增 37 个用例（门面读取/直接编辑/custom 拒绝 14、输出边界 17、工具契约 6），旧入口切换前做完整类型序列化、wire 与映射对照，切换后后端全量 2348 个通过。保留 null 模型/角色默认值、字段验证顺序与结构字段过滤，不改变公开签名或业务契约；既有 NU1510、可空引用与 xUnit 警告未顺带处理。前端、Playwright、真实上游、数据库/Redis 多实例与桌面验证未在本阶段重新执行；未知超大消息扩展组合继续保留验证缺口。未提交、部署或修改 AGENTS.md，总目标继续 active。

### P2.4.7a：桥接退役的共享规则

- 状态：参数与调用参数共享规则已提取，494 个相关回归用例通过。
- 单元：`ProtocolConverter.CanonicalResponsesRequest.cs`、`ProtocolConverter.ResponsesInput.cs`、本文，共 3 个文件。
- 实现：参数格式/预算别名、MCP 参数补全、apply_patch 规范化和 custom 原文包装共享，后续 Canonical 规范化复用同一规则。
- 边界：原有顺序和字符串参数保留不变，不引入新的解析/严格校验。
- 后续：直接规范化 Canonical 的局部历史/声明/参数，对照现有桥接再接入；Responses 最终出站仍正常写入 wire，不作为中间请求回读。
- 索引单元：`ProtocolConverter.ResponsesInput.cs`、门面类型输出、本文，共 3 个文件；MCP 结果和调用 ID 索引共享，保留重复 ID 的既有拒绝。

### P2.4.7b：Canonical 直接规范化准备

- 状态：已实现，16 个完整输出/映射对照用例及后端全量 2364 个测试通过。
- 单元：新增 `ProtocolConverter.CanonicalFacadeRequestNormalization.cs`、`ProtocolConverter.CanonicalFacadeHistory.cs`、本文，共 3 个文件。
- 实现：参数/声明/选择与历史分开处理；直接恢复名称、custom 参数、MCP 关联、思考及正文顺序，再复用历史修复和系统消息合并，不生成整份 Responses 中间请求。
- 冻结：共享参数、索引和调用参数规则；公开 Chat 的旧读取约束及其他目标 wire 兼容保持不变。
- 过渡：声明与内容仍复用局部协议投影，历史修复仍使用局部字典；这些仍需继续类型化，不能视为完整协议方案完成。

### P2.4.7c：直接规范化与旧桥接对照

- 状态：16 个直接规范化/旧桥接完整输出与映射对照用例全部通过。
- 单元：新增 `CanonicalFacadeNormalizationTests.cs`、本文，共 2 个文件。
- 覆盖：工具回合合并、孤儿结果/缺失输出、签名思考、custom、MCP、多模态、plan-mode、参数别名，分别对 Chat/Messages 输出与映射完整比较。
- 边界：新规范化保留实际 Canonical 来源，不伪造 Responses 来源；调用方对象保持不变，MCP 向 Chat 的拒绝仍对照旧错误。

### P2.4.7d：删除整份 Responses 中间请求桥接

- 状态：已完成，后端全量 2364 个测试通过，0 失败、0 跳过。
- 单元：`ProtocolConverter.CanonicalFacadeRequestConversion.cs`、本文，共 2 个文件。
- 实现：Chat/Messages 目标直接规范化 Canonical 后写入目标，不再先渲染整份 Responses 请求并回读；Responses 目标正常作为最终出站协议写入，不属于中间桥接。
- 冻结：同 Chat 特殊边界、工具规划、名称/原文/历史修复、参数别名、校验与来源不变。
- 未完成：内容和声明局部协议投影、历史局部字典、辅助图入口与 SSE 仍需继续退役，其他 Core/前端/MultiAgent 单元范围不变。

本阶段新增 16 个直接规范化用例，在切换前对照既有桥接的完整输出/映射，切换后后端全量 2364 个通过。共享参数/调用参数/ID 索引规则，不增加新的严格校验；编译发现的局部变量重名已修正，无行为变更。前端、Playwright、真实上游、数据库/Redis 多实例与桌面验证未在本阶段重跑；局部内容/声明往返和未知大扩展组合仍是未完成或未全面验证的边界。未提交、部署或修改 AGENTS.md，总目标继续 active。

### P2.4.8a：类型内容读取与直接规范化准备

- 状态：已完成，26 个内容用例与后端全量 2390 个测试通过。
- 读取单元：`CanonicalRequest.cs`、`CanonicalModelMapper.cs`、新增 `ProtocolConverter.CanonicalContentReader.cs`，共 3 个文件。
- 实现：内部 wire 路径同时填充类型内容块，原始表示仅用于兼容形态与精度；不复制为 JSON DOM，公开读取与序列化约定不变。
- 规范化单元：新增 `ProtocolConverter.CanonicalContentNormalization.cs`、`CanonicalContentNormalizationTests.cs`、本文，共 3 个文件。
- 契约：单文本折叠、多文本、图片 detail/字段过滤、文件字段、未知/缺类型内容、非对象项、源对象隔离与大未知载荷分配。
- 后续：对照后历史调用点使用直接内容规范化，删除局部 Responses 内容往返；声明、历史修复、辅助图入口和 SSE 继续推进。
- 基线修正：初始三个测试期望误认为布尔值转小写、字典提取 text、文件 null 字段保留；旧历史路径的三个独立用例确认实际为 `False`、JSON 文本、过滤 null，故仅修正测试假设，新生产逻辑不变。

### P2.4.8b：删除历史内容的局部协议往返

- 状态：已完成，后端全量复验 2390 个通过，0 失败、0 跳过。
- 单元：`ProtocolConverter.CanonicalFacadeHistory.cs`、`ProtocolConverter.CanonicalFacadeRequestNormalization.cs`、本文，共 3 个文件。
- 实现：历史处理中直接读取 CanonicalContentPart，直接规范化文本/图片/文件/未知块，不再生成 Responses 内容块并回读。
- 验证：内容边界 26 个用例、历史规范化与分配相关合计 54 个用例通过；单文本折叠、图片 original→high、文件 null 过滤、未知块和原数据隔离保持旧约定。
- 未完成：工具声明局部往返、历史字典修复、辅助图入口与 SSE 继续推进，未缩小完整方案范围。

本阶段新增 26 个用例（内容边界 21、类型字段/序列化元数据 1、大载荷分配 1、旧实现基线确认 3）。第一次全量 2389 通过、1 个慢读端断开连接 SSE 用例超时；该用例单独复验、整组 8 个 SSE writer 用例与全量 2390 个复验全部通过，没有修改超时、测试断言或传输实现来绕过失败。未知内容大载荷不复制 JSON DOM，公开类型字段/序列化和协议行为仍保持既有约定。前端、Playwright、真实上游及桌面验证未在本阶段重跑；暂未稳定复现的 SSE 超时与其他超大消息扩展组合仍保留风险记录。未提交、部署或修改 AGENTS.md，总目标继续 active。

### P2.4.9a：类型历史修复准备

- 状态：类型实现已验证，18 个历史对照/分配用例与 56 个历史/内容/参数分配相关用例通过。
- 实现单元：新增 `ProtocolConverter.CanonicalToolHistory.cs`、`ProtocolConverter.CanonicalHistoryMessage.cs`、旧 ToolHistory 内部边界，共 3 个文件。
- 实现：直接在 CanonicalMessage/CanonicalToolCall 上执行五步历史修复；复制消息外壳时同步更新 wire 字段存在性，签名解码失败保持旧目标。
- 对照单元：`ProtocolConverter.CanonicalRequestProjection.cs`、新增 `CanonicalToolHistoryTests.cs`、本文，共 3 个文件。
- 覆盖：思考前后关联、孤儿思考/结果、连续调用与正文合并、缺失/重复/数字 ID、签名合并回退、未知扩展精度、输入隔离和大扩展分配。
- 过渡：旧字典算法暂时保留为切换前对照；对照通过后原调用点复用类型实现并删除旧算法。

### P2.4.9b：wire 消息扩展精度与分配修复

- 状态：已复现并修复，18 个历史用例全部通过。
- 复现：未知扩展小数被舍入为 double，50 万字符扩展分配 1,513,464 bytes，超过固定 64 KiB 门禁；其他 16 个历史用例通过。
- 修复单元：请求模型、Mapper、类型历史消息复制，共 3 个文件。
- 实现：内部 wire 消息扩展保留原值，不额外构造 JSON DOM；复制消息同时保留 wire 扩展；公开读取和序列化约定不变，未改测试期望或放宽阈值。

### P2.4.9c：旧字典历史算法退役

- 状态：已完成，后端全量 2408 个测试通过，0 失败、0 跳过。
- 切换单元：`CanonicalModelMapper.cs`、删除 `ProtocolConverter.ToolHistory.cs`、新增 `ProtocolConverter.CanonicalHistoryAdapter.cs`，共 3 个文件。
- 实现：原局部字典边界只做类型适配，五步历史修复唯一执行 Canonical 算法；删除旧思考折叠、调用合并、正文合并、孤儿清理、缺失输出补齐及其私有谓词。
- 清理单元：`ProtocolConverter.Reasoning.cs`、本文，共 2 个文件，删除扫描确认无消费者的旧思考追加 helper。
- 未完成：局部消息生成/适配、系统合并与 plan-mode、声明往返、辅助图入口及 SSE 仍需推进；其他完整方案范围不变。

本阶段新增 18 个用例（完整历史对照 17、大未知扩展分配 1），切换前对照旧算法，切换后后端全量 2408 个通过。未知消息扩展的精度和额外 DOM 分配回归均先复现再修复，不修改公开序列化规则、测试期望或分配阈值。旧历史算法和无消费者思考追加 helper 已删除，局部边界适配仍暂留。前端、Playwright、真实上游、数据库/Redis 多实例及桌面验证未重跑；此前 SSE 超时继续保留观察记录，本轮全量没有复发。未提交、部署或修改 AGENTS.md，总目标继续 active。

### P2.4.10a：系统消息和指令的类型处理准备

- 状态：15 个系统合并/指令追加完整对照用例通过，类型调用点接入前 569 个相关回归用例通过。
- 基线单元：ResponsesInput/Requests 内部系统边界、新增 `CanonicalSystemHistoryTests.cs`，共 3 个文件。
- 实现单元：新增 `ProtocolConverter.CanonicalSystemHistory.cs`、`ProtocolConverter.CanonicalHistoryMessage.cs`、本文，共 3 个文件。
- 规则：系统消息顺序拼接、空消息丢弃、developer 不作为 system 合并；指令不去重，已有首条 system 时复制历史，其他分支保留旧引用边界。
- 过渡：隔离复制暂复用局部字段边界；对照后调用点复用类型处理，不新增第二套系统算法。
- 对照单元：`CanonicalSystemHistoryTests.cs`、本文，共 2 个文件；完整比较旧/新结果，空指令同引用、首条 system 深复制和前置 system 的共享引用边界分别固定。
- 原始列表边界补充：非字典项在指令追加时保持位置；已有首条 system 时后续对象隔离，无首条 system 时原对象引用保留，不借类型适配丢弃旧允许的 opaque 项。

### P2.4.10b：系统合并与 plan-mode 类型流水线接入

- 状态：已完成，后端全量 2426 个测试通过，0 失败、0 跳过。
- 原入口单元：历史适配器、ResponsesInput、Requests，共 3 个文件；原系统方法委托类型处理，opaque 项位置与引用边界由局部适配保留。
- 主链单元：`ProtocolConverter.CanonicalSystemHistory.cs`、门面历史、请求读取器，共 3 个文件；五步历史修复、系统合并和 plan 指令在一次类型流水线中完成，阶段间不重复投影。
- 对照单元：`CanonicalSystemHistoryTests.cs`、本文，共 2 个文件；补 plan-mode 开关、多系统消息顺序与重复追加行为。
- 过渡：生成消息/最终字段适配、隔离复制局部边界与 wire 输入检测仍保留，后续继续收敛；工具声明及 SSE 范围不变。

本阶段新增 18 个用例（系统合并 7、指令追加/复制边界 6、opaque 列表边界 2、类型流水线与 plan-mode 3）。旧/新完整结果及引用隔离先对照，再接入真实调用点；后端全量 2426 个通过。保留指令不去重、空指令同引用、已有首条 system 隔离复制、其他分支共享引用及非字典项位置，不新增严格校验或变更公开签名。生成/复制边界仍有局部适配，工具声明、SSE 与其他完整方案单元继续推进。前端、Playwright、真实上游、数据库/Redis 多实例及桌面验证未重跑；此前 SSE 超时观察记录保留，本轮未复发。未提交、部署或修改 AGENTS.md，目标继续 active。

### P2.4.11a：类型历史消息生成准备

- 状态：已完成；新增 5 个边界用例，相关 97 个测试及本阶段后端全量 2447 个测试通过。
- 单元：新增 `ProtocolConverter.CanonicalHistoryFactory.cs`、`CanonicalModelMapper.cs`、本文，共 3 个文件。
- 实现：直接创建 CanonicalMessage/CanonicalToolCall，同步生成旧 wire 字段存在性；字段读取接受类型消息列表，wire 路径不再次解析，公开 Chat 读取仍按旧严格边界适配。
- 接入：门面历史已直接生成类型，不再生成字典历史再读入；后续收敛输入项生成与公开门面局部恢复。
- 测试单元：`CanonicalRequestFieldReaderTests.cs`、本文，共 2 个文件，验证类型列表保留/快照边界和原内容形态。
- 收尾单元：历史工厂、字段读取测试、本文，共 3 个文件；补充生成/重复 ID 边界中文注释，固定空列表身份、缺失/null 字段、公开内容与参数快照。门面历史已直接生成类型消息，文档同步该实际状态。

### P2.4.11b：Responses 生产读取的最终历史投影退役

- 状态：已完成；4 个新增业务字段/输入边界用例在修改前全部通过，接入后 507 个相关回归用例通过。
- 单元：`ProtocolConverter.CanonicalRequestReader.cs`、`CanonicalRequestReaderTests.cs`、本文，共 3 个文件。
- 实现：生产读取直接接收类型历史，不再在五步修复/系统处理后投影字典并重复读取；旧图入口与公开门面仍在兼容边界按需投影，历史算法只有一份。
- 验证：独立断言系统顺序、工具 ID/名称/参数原文、调用结果与输入不变性，固定 null/空字符串输入，旧图 messages 仍为原来的对象列表。
- 边界：没有修改 wire 参数、公开严格读取、plan-mode 检测或容错；输入项生成、公开门面恢复和工具声明仍有局部适配，SSE 与其他方案单元未完成。

### P0.1a：工具默认包装与等价分支清理

- 状态：已完成；两个新增工具选择用例在修改前通过，删除后 509 个相关回归用例通过。
- 单元：`ProtocolConverter.Tools.cs`、新增 `ResponsesToolChoiceTests.cs`、本文，共 3 个文件。
- 实现：删除全调用点扫描确认无消费者的单参数 Anthropic 工具包装；删除 `ToolChoiceToResponses` 末尾等价的 allowed_tools 分支，继续使用原深拷贝。
- 验证：allowed_tools/未知选择完整字段、高精度数值、显式 null、嵌套容器隔离；保留全部 MCP 参数与公开转换入口。
- 边界：本单元不等于 Tools 类型化或 SSE 完成；后续职责提取只围绕仍需长期保留的规则，不为待退役图路径新增服务。

### P0.4a1：反向 SSE JSON 规则共享与 Chat 接入

- 状态：已完成，429 个 SSE 与协议相关回归用例通过。
- 单元：`SseStreamConverter.cs`、`SseStreamConverter.ResponsesToChat.cs`、本文，共 3 个文件。
- 实现：将两个反向方向完全相同的递归字典/列表复制移到公共 partial，Chat 两个调用点复用；标量和其他容器仍返回原值，不新增转换或兜底。
- 风险与验证：工具参数序列化、custom/MCP 输入、标量和嵌套内容；执行既有 SSE 完整协议/终态回归，后续 Messages 单独接入。
- 边界：本步骤没有统一来源状态机或终态算法，未据此宣称 Canonical 流状态迁移完成。

### P0.4a2：Messages 复用唯一 JSON 规则

- 状态：已完成，Messages 两个调用点已接入，删除第二份递归实现，429 个 SSE 与协议相关回归用例通过。
- 单元：`SseStreamConverter.ResponsesToMessages.cs`、本文，共 2 个文件。
- 实现：工具参数与 MCP 结果复用公共 NormalizeJsonValue；没有新增解析、默认值或其他容器转换。
- 验证：沿用完整 SSE、custom/MCP、协议矩阵与终态回归，后端全量在本阶段结束时执行。

### P0.2a：Responses 出站序号与索引契约

- 状态：已完成，新增四个两来源文本流用例在提取前全部通过。
- 单元：新增 `ResponsesOutboundStateTests.cs`、本文，共 2 个文件。
- 契约：Chat/Messages、跳过/保留 created、非零初始序号和输出索引、全部文本事件顺序、唯一成功终帧及上游完成事实。
- 后续：Chat 与新的 ResponsesOutboundEmitter 接入后，Messages 单独复用；不变更来源解析、工具 delta 或终态判断。

### P0.2b：Chat 出站序号与索引所有权提取

- 状态：已完成，Chat 已接入 ResponsesOutboundEmitter，433 个 SSE 与协议相关回归用例通过。
- 单元：`SseStreamConverter.Chat.cs`、新增 `ResponsesOutboundEmitter.cs`、本文，共 3 个文件。
- 实现：序号、输出索引与帧所有权选择由每条流独占的类型对象维护；删除本地 Emit/Allocate 实现，调用点直接使用 Emitter，不增加透传包装。
- 冻结：初始值、事件 payload、delta 原文、快照/owned 区别以及直接终帧读取当前序号不变。
- 边界：正文、思考、工具聚合与终态仍由来源转换器处理；Ensure 状态及其他方向尚未迁移，不能标为完整 Canonical SSE。

### P0.3a：Messages 出站序号与索引并轨

- 状态：已完成，Messages 已复用同一 ResponsesOutboundEmitter，433 个 SSE 与协议相关回归用例通过。
- 单元：`SseStreamConverter.Messages.cs`、本文，共 2 个文件。
- 实现：删除第二份序号/输出索引/帧生成实现，全部调用点直接使用出站状态对象；没有新增服务层或默认参数包装。
- 冻结：content block、思考签名、停止原因、工具聚合与来源终态仍归 Messages 转换器，不将来源协议同质化。
- 未完成：Ensure 消息/思考启动规则、完整流状态类型化、声明与辅助图退役以及其他完整方案范围继续实施。

### P0.2c：Chat 消息与思考启动状态收敛

- 状态：已完成，Chat 已复用公共启动规则，433 个 SSE 与协议相关回归用例通过。
- 单元：`ResponsesOutboundEmitter.cs`、`SseStreamConverter.Chat.cs`、本文，共 3 个文件。
- 实现：消息/思考索引同时表示是否启动，移除重复布尔状态和本地 Ensure 实现；首次帧形态与顺序、ID 来源、工具索引共享序列不变。
- 风险：正文/思考/工具交错分配与反复 delta 的幂等启动；既有混合流测试和非零初始值契约共同回归。
- 边界：来源转换器仍决定何时启动，Emitter 不解析来源、吞错或补终态；Messages 下一单元接入。

### P0.2d：两来源文本 part 形态契约

- 状态：已完成，四个来源流用例新增字段存在性断言，修改前后全部通过。
- 单元：`ResponsesOutboundEmitter.cs`、`SseStreamConverter.Chat.cs`、`ResponsesOutboundStateTests.cs`，共 3 个文件。
- 证据：Chat 原启动 part 带 annotations 空列表，Messages 原启动 part 不带；不能因共享而同质化。
- 实现：来源显式选择 includeAnnotations，无默认参数包装；保持首次生成的字段顺序和原有快照语义。

### P0.3b：Messages 消息与思考启动状态并轨

- 状态：已完成；Messages 已接入公共启动状态，新增四组幂等/交错索引用例，437 个相关回归及后端全量 2447 个测试通过。
- 单元：`SseStreamConverter.Messages.cs`、`ResponsesOutboundStateTests.cs`、本文，共 3 个文件。
- 实现：删除第二份 Ensure 方法及重复启动布尔值；正文/思考各自索引与工具共享分配序列，调用点不增加包装。
- 测试：四个真实来源流契约，加四组正文/思考先后、annotations 形态、重复启动、工具分配与序号不重置的独立状态用例。
- 边界：不改变 content block、正文缓冲、工具 decoder、签名或停止原因；完整六方向流状态类型化与其他方案单元仍未完成。

### 2026-12-10：本阶段回归与残余边界

- 修改：类型历史生成收尾、Responses 生产读取最终历史往返退役、工具无消费者包装/等价分支删除、反向 JSON 规则共享、两来源 Responses 出站序号/索引/启动状态收敛；各单元实际路径已列在上文，每单元最多 3 个文件。
- 测试：新增 19 个用例（字段边界 5、Responses 读取 4、工具选择 2、来源流 4、独立出站状态 4）；先固定现状，再接入调用点。相关回归最终 437 个通过；后端全量 2447 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 兼容证据：两来源 annotations 字段存在性先在旧实现断言，再显式保留；没有通过同质化或增加兜底改变协议。测试初次缺少 Models 引用的编译问题已补引用，未改生产行为或放宽断言。
- 潜在问题：共享出站对象只收敛确定的共同状态，不代表完整六方向 Canonical 流内核；声明、输入生成、公开局部适配和辅助图入口仍待退役。原有包引用、可空引用与 xUnit 警告保留，前次偶发 SSE 超时本阶段未复发。
- 推荐继续验证：工具/思考/正文交错、并行工具、非零续接、usage-only、取消/缺终态、同协议 raw 修改、MCP/custom/namespace 和未知大扩展组合；不得仅以文本拼接相同判定流协议等价。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证；单元测试不能证明这些外部边界。未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.12a：Responses 输入项生成契约

- 状态：已完成；20 个新增完整输出和原始字段用例在类型迁移前全部通过。
- 单元：ResponsesInput 内部读取边界、新增 `CanonicalResponsesInputTests.cs`、本文，共 3 个文件。
- 目标：固定标量/无效项、server tool、函数调用/结果、工具搜索、思考、developer、未知 metadata、web search、MCP 的完整生成字段。
- 风险与验证：MCP 非字符串 ID/名称/服务器、参数引用和精度、签名思考；只开放内部测试边界，不改变生产分支或公开签名。
- 后续：输入生成器和请求读取器直接生成类型消息，旧字典生成主体退役；既有门面与生产矩阵继续保护兼容。

### P2.4.12b：Responses 输入项直接生成类型历史

- 状态：已完成；20 个完整输入契约保持不变，527 个相关回归用例通过。
- 单元：`ProtocolConverter.ResponsesInput.cs`、`ProtocolConverter.CanonicalRequestReader.cs`、`CanonicalResponsesInputTests.cs`，共 3 个文件。
- 实现：所有输入项直接复用类型历史工厂，读取器用同一类型列表执行历史修复与系统处理；删除字典消息生成主体及其再次读取，不维护第二套算法。
- 冻结：MCP 原始身份/服务器/参数引用、工具搜索、custom 参数共享规则、签名思考、metadata 和输入不变性；旧图入口只在最终兼容边界投影。
- 未完成：Messages 输入项生成、内容/声明局部适配、公开门面恢复和完整 SSE/辅助图退役继续推进。

### P2.4.13a：Messages 输入消息生成契约

- 状态：已完成，13 个完整字段/顺序与签名用例在类型迁移前全部通过。
- 单元：Requests 内部消息边界、新增 `CanonicalMessagesInputTests.cs`、本文，共 3 个文件。
- 风险：工具回合前后正文顺序、非字符串 MCP 字段、显式 null 工具结果 ID、is_error 的存在性、thinking/redacted 签名块。
- 后续：类型工厂生成消息，原读取器并轨；不把空 ID 丢弃或补造成功，不新增内部兜底或收紧输入。

### P2.4.13b：Messages 消息块直接生成类型历史

- 状态：已完成，13 个完整生成契约保持不变，540 个相关回归用例通过。
- 单元：`ProtocolConverter.Requests.cs`、`ProtocolConverter.CanonicalHistoryFactory.cs`、`CanonicalMessagesInputTests.cs`，共 3 个文件。
- 实现：正文/调用/结果直接复用类型工厂；工具结果的 ID 字段按角色保持存在，包括 null；signature/redacted 块与参数 JSON 规则不变。
- 过渡：旧读取器暂时通过仅投影的适配调用同一类型算法；下一单元接入类型列表并删除适配，不保留第二套算法。
- 基线修正：四个初始期望将空 assistant block 内容误写为字符串；旧实现的详细失败输出确认实际为空列表，只修正基线期望，生产逻辑不变。

### P2.4.13c：Messages 生产历史并轨与临时适配退役

- 状态：已完成，生产读取已接入类型历史，540 个相关回归及后端全量 2480 个测试通过。
- 单元：`ProtocolConverter.CanonicalRequestReader.cs`、`ProtocolConverter.Requests.cs`、本文，共 3 个文件。
- 实现：生产读取直接接收系统/消息块生成的类型列表；删除单消息临时字典适配。旧图入口与公开门面只在必要的最终边界投影。
- 冻结：Chat 原始协议字典仍作为输入边界读取，Messages/Responses 输入生成不再使用独立字典历史；错误/容错、系统顺序、原始字段和公开签名不变。
- 未完成：内容/工具声明适配、公开门面恢复、SSE 完整状态与辅助入口退役及其他完整方案范围继续推进。

### 2026-12-10：输入历史生成阶段回归

- 修改：Responses 与 Messages 输入生成直接使用 Canonical 历史工厂，生产读取直接接收类型列表；旧字典生成主体和单消息临时适配退役。各实施单元最多 3 个文件，生产签名和业务行为保持原状。
- 测试：新增 33 个用例（Responses 20、Messages 13），先固定完整字段/顺序和原始值，再接入；相关回归 540 个通过，后端全量 2480 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 兼容证据：MCP 非字符串身份/服务器/参数引用与精度、思考签名、工具搜索/metadata、空内容形态和工具结果 null ID 均显式验证。四个空内容初始基线假设已由旧实现失败输出纠正，没有改生产行为或放宽比较规则。
- 潜在问题：内容仍经过局部协议形态适配，最终请求写入和公开门面仍有局部消息/调用投影，工具声明及 SSE 完整状态未完成；必要的旧图最终适配不等于第二套业务算法。
- 推荐继续测试：最终写入的校验先后、MCP 重复结果、原始字段存在性、custom 参数原文、工具/正文/思考组合与大扩展分配；继续保持全协议矩阵及 owned/透传契约。
- 未覆盖：本阶段没有重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证，未知大扩展组合尚未全面验证。未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.14a：Responses 最终写入的字段与校验契约

- 状态：已完成，13 个最终写入契约用例在迁移前全部通过。
- 单元：新增 `CanonicalResponsesOutputTests.cs`、本文，共 2 个文件。
- 目标：固定忽略消息中的调用验证先于 MCP 重复结果检查、消息/调用字段缺失、opaque/generic function、非字符串值及 MCP 服务器优先级。
- 风险：类型字段与 wire 字段存在性、校验先后和参数精度；下一步共享现有调用参数读取，再将 Responses 写入直接接入类型消息，不增加内部兜底。

### P2.4.14b：共享请求调用参数读取

- 状态：已完成，原 Mapper 已复用共享参数读取，105 个相关回归用例通过。
- 单元：`CanonicalModelMapper.cs`、本文，共 2 个文件。
- 实现：现有 ID/名称/参数校验及 wire/公开参数读取只有一个落点；内容局部写入提供内部复用，不新增转换规则或失败默认值。
- 后续：字段读取、Responses 输入写入与最终调用点组成 3 文件单元，直接接收 Canonical 消息，删除整份消息图。

### P2.4.14c：Responses 最终写入的消息图退役

- 状态：已完成，13 个原字段/校验契约及三个异常顺序用例通过；本阶段 576 个相关回归及后端全量 2516 个测试通过。
- 单元：新增 `ProtocolConverter.CanonicalRequestOutputFields.cs`、`ProtocolConverter.ResponsesInput.cs`、`ProtocolConverter.CanonicalResponsesRequest.cs`，共 3 个文件。
- 实现：业务编排直接读取 Canonical 消息，调用字段在最终写入边界读取；MCP 索引关联类型消息，删除旧字典历史写入主体和整份消息图。内容仍复用必要的局部协议投影。
- 冻结：字段缺失/null、opaque/generic function、参数原值、服务器优先级、工具结果及签名思考保持原状，不回读 Canonical 或增加失败兜底。

### P2.4.14R：最终写入的异常先后回归

- 状态：已完成，同消息、后续消息无效调用及 MCP 重复结果三种内容失效组合已先复现；修复后三个复现用例、本阶段 576 个相关回归及全量 2516 个测试通过。
- 复现：旧消息图先验证所有调用、再索引 MCP、最后规范化内容；首次类型接入过早读取失效 JsonElement，抛出 ObjectDisposedException，遮盖既有调用/MCP 错误。
- 第一修复单元：出站字段读取、ResponsesInput、输出测试，共 3 个文件；合并临时缓存，恢复同消息内参数验证先后。
- 完整修复单元：出站字段读取、输出测试、本文，共 3 个文件；预读取保留原始内容，直到所有调用与 MCP 索引检查后才在实际写入时规范化。
- 原则：测试先失败、再修复、再复验；不修改异常期望，不通过 catch、默认值或重复图算法掩盖问题。

### P2.4.15a：Messages 最终写入契约

- 状态：已完成，7 个最终写入契约在迁移前全部通过。
- 单元：新增 `CanonicalMessagesOutputTests.cs`、本文，共 2 个文件。
- 目标：固定 Messages 的顶层调用名称/参数回退与 Responses 差异，逐消息校验顺序、字段缺失、工具结果以及思考注入边界。
- 后续：Messages 写入直接读取类型字段，复用已验证的出站字段边界；原字典消息内容写入 helper 退役，不统一两协议不同的默认值或失败先后。

### P2.4.15b：Messages 最终写入的字典消息退役

- 状态：已完成，7 个原 Messages 契约及忽略字段复现通过；本阶段 576 个相关回归及后端全量 2516 个测试通过。
- 单元：出站字段读取、`ProtocolConverter.CanonicalMessagesRequest.cs`、`ProtocolConverter.Requests.cs`，共 3 个文件。
- 实现：Messages 编排直接读取类型消息与调用字段；删除旧 CanonicalMessageToAnthropicContent 字典 helper，保留顶层名称/参数回退、系统聚合、逐消息校验、签名 thinking 和 MCP 表达。
- 边界：Responses 不使用 Messages 的顶层回退；来源默认值与异常先后分别保持，不以共享为由同质化。

### P2.4.15R：普通工具结果的忽略字段复现

- 状态：已完成，失败用例先复现，恢复 MCP 条件后复现用例、本阶段 576 个相关回归及全量 2516 个测试通过。
- 单元：Messages 写入、Messages 输出测试、本文，共 3 个文件。
- 复现：普通工具结果原来不读取 MCP is_error；接入时提前规范化该字段，遇到失效快照抛出 ObjectDisposedException，改变忽略字段语义。
- 修复：恢复既有 MCP 条件，仅在原生 MCP 分支读取 is_error；没有 catch、默认成功或新的兼容降级，测试期望不变。

### P2.4.16a：Chat 最终写入契约

- 状态：已完成，12 个原始字段与错误顺序契约在迁移前全部通过。
- 单元：新增 `CanonicalChatOutputTests.cs`、本文，共 2 个文件。
- 目标：固定原始 role、developer 映射、thinking 标志、字段缺失、opaque function/未知调用字段、MCP 拒绝及调用校验顺序。
- 后续：共享现有调用字段过滤，Chat 直接生成最终消息，不先构造中间消息字典；保留必要的线上 wire 字典与原始快照。

### P2.4.16b：Chat 调用写入边界复用

- 状态：已完成，现有调用写入已提供内部复用，60 个相关回归用例通过。
- 单元：`CanonicalModelMapper.cs`、本文，共 2 个文件。
- 实现：仅共享已有调用写入，不改变字段、参数校验或公开入口；后续原投影与最终 Chat 调用写入共用 wire 字段过滤。

### P2.4.16c：Chat 最终写入的中间消息退役

- 状态：已完成，直接写入已接入，12 个 Chat 契约、本阶段 576 个相关回归及后端全量 2516 个测试通过。
- 单元：`ProtocolConverter.CanonicalChatRequest.cs`、`ProtocolConverter.CanonicalRequestProjection.cs`、本文，共 3 个文件。
- 实现：直接生成一份最终 Chat 消息，调用写入复用 Mapper，原投影和最终调用共用字段存在性过滤；删除中间消息字典及第二份字段拷贝。
- 冻结：原始 role/内容/名称、developer 映射、thinking 标志、调用扩展与 opaque function、MCP 拒绝以及消息字段缺失时的校验/过滤顺序不变。
- 边界：最终协议字典和原始快照是必要的线上边界，不删除未知调用字段；工具声明、公开门面恢复和 SSE 仍继续实施。

### 2026-12-10：最终请求写入阶段回归

- 修改：Responses 与 Messages 业务编排直接读取类型消息，旧字典历史/内容写入主体退役；Chat 直接生成最终消息，删除中间字典与第二份字段拷贝。参数验证和调用字段存在性复用已有边界，各单元最多 3 个文件。
- 测试：新增 36 个用例（Responses 16、Messages 8、Chat 12），基础契约在接入前通过；4 个迁移回归组合先失败复现再修复。本阶段相关回归 576 个通过，后端全量 2516 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：保留原始角色与字段缺失、opaque/generic function、未知调用扩展、参数精度、MCP 服务器优先级、顶层调用回退差异、thinking 标志、MCP 拒绝以及全部已固定错误顺序。
- 修复原则：Responses 预读取不规范化内容，所有调用验证/MCP 索引后才在实际写入读取；Messages 不提前读取普通工具结果的 MCP is_error。未添加 catch、伪成功或新的容错规则，未修改测试期望掩盖差异。
- 潜在问题：必要的内容投影与原始 wire 快照仍存在，工具声明、公开门面局部恢复、隔离复制、辅助图及完整 SSE 尚未完成；极端大扩展和不一致内部快照组合仍需验证，不将本阶段视为整个方案完成。
- 推荐继续测试：声明归一化、同协议 raw 修改、扩展精度与分配、工具/正文/思考交错、取消/终态；后续触及前端、Proxy、Catalog 与 MultiAgent 时分别执行对应门禁。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例与桌面验证，原有编译/分析器警告保留。未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.17a：工具类型构造与字段列表边界

- 状态：已完成，共享工具构造与类型列表已接入，六个新增字段边界及 582 个相关回归用例通过。
- 单元：`CanonicalModelMapper.cs`、`CanonicalRequestFieldReaderTests.cs`、本文，共 3 个文件。
- 实现：原图工具读取使用同一字段工厂；类型列表在 wire 路径直接保留，公开字段路径保持独立读取快照，不引入新的 schema 校验。
- 验证：三来源、wire/公开边界、namespace 叶名、元数据、参数精度和序列化不泄露内部记录。
- 后续：Chat 工具读取直接生成类型声明，旧工具字典生成主体退役；其他声明协议及门面往返继续逐步迁移。

### P2.4.17b：Chat 工具声明生成契约

- 状态：已完成，14 个完整输出、提示标志与参数引用契约在迁移前全部通过。
- 单元：Tools 内部 Chat 读取边界、新增 `CanonicalChatToolDefinitionTests.cs`、本文，共 3 个文件。
- 目标：固定名称分隔符、宽松字段与无效项、重复声明、完整旧图字段、apply_patch 提示与 compat 隔离、参数引用和精度。
- 后续：Chat 读取直接构造类型工具，提示规则共享且保持原文；旧图消费者只保留必要字段投影，不维护第二套生成规则。

### P2.4.17c：Chat 工具生产读取直接生成类型

- 状态：已完成，类型生成与生产读取已接入，14 个原生成契约、596 个相关回归及后端全量 2536 个测试通过。
- 单元：`ProtocolConverter.Tools.cs`、`ProtocolConverter.CanonicalRequestReader.cs`、本文，共 3 个文件。
- 实现：Chat 工具名称、schema 与元数据直接交给统一类型工厂；生产读取接收类型列表，不再生成 Canonical 字典并重读。
- 兼容：旧消费者只投影原有字段和顺序；apply_patch 描述复用既有元数据规则，不复制提示文本、不新增兜底。原始 schema 引用和重复工具行为不变。
- 未完成：Messages/Responses 工具读取、命名规划、门面声明往返及完整 SSE/辅助图退役与其他方案范围继续推进。

### 2026-12-10：Chat 工具声明读取阶段回归

- 修改：工具字段构造由同一 Mapper 工厂负责；类型列表保持 wire 身份与公开快照边界，Chat 工具生产读取直接生成类型声明，旧字典生成主体退役。旧消费者仅按原字段及顺序投影，apply_patch 元数据规则仍只有一份。
- 测试：新增 20 个用例（类型字段列表 6、Chat 生成契约 14），Chat 完整旧输出先固定再接入；相关回归 596 个通过，后端全量 2536 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：保留 namespace 叶名、点/双下划线分隔符、宽松字段、无效项、重复声明、schema 引用与精度、compat 隔离及提示原文；description/schema 读取先于元数据重写，未新增校验或失败默认值。
- 潜在问题：Messages/Responses 工具生成仍待类型化，MCP 配置与门面声明仍有协议往返，命名规划和旧图消费者仍待收敛；本阶段不等于完整工具迁移或总方案完成。
- 推荐继续测试：MCP toolset/服务器配置、namespace/custom/原生工具、重复身份与 wire 冲突、声明顺序/去重、未知元数据精度与分配，以及公开字段直接编辑后的输出。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证；其他超大声明组合尚未全面验证。原有警告保留，未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.18a：Messages 工具及服务器补全契约

- 状态：已完成，12 个完整声明、服务器匹配与隔离复制用例在迁移前全部通过。
- 单元：新增 `CanonicalMessagesToolDefinitionTests.cs`、本文，共 2 个文件。
- 目标：固定普通声明、宽松字段、重复项、toolset/空名称、ordinal 服务器匹配、最后配置优先、元数据保留与 schema 隔离/精度。
- 风险：原服务器补全会复制所有声明，不仅是 MCP；读取与补全必须一起保持所有权和字段，不新增拒绝或失败默认值。
- 后续：类型 toolset 构造与类型补全共用同一算法，Messages 生产读取并轨；旧消费者只做字段投影。

### P2.4.18b：Messages 工具生成及 MCP 元数据类型补全

- 状态：已完成，类型生成与补全已接入，12 个原生成/补全契约及本阶段全量 2584 个测试通过。
- 单元：`ProtocolConverter.Tools.cs`、`ProtocolConverter.Mcp.cs`、本文，共 3 个文件。
- 实现：普通声明与 toolset 直接生成类型工具，服务器补全对全部声明执行隔离复制，仅原生 MCP 更新元数据；删除旧 Canonical 字典生成和字典补全主体。
- 兼容：Chat/Messages 旧消费者共用原字段及顺序投影；保留原值、空名称、最后服务器配置、ordinal 匹配、URL/token/enabled/allowed_tools 与未知服务器元数据。
- 过渡：生产读取尚经旧字段投影，下一单元直接接入类型列表；Responses 工具、命名规划及门面声明往返仍未完成。

### P2.4.18c：Messages 工具生产读取并轨

- 状态：已完成，生产读取已接入类型工具列表，本阶段全量 2584 个测试通过。
- 单元：`ProtocolConverter.CanonicalRequestReader.cs`、本文，共 2 个文件。
- 实现：Messages 工具与 MCP 服务器补全后直接进入 Canonical 请求；旧字段投影仅服务仍需字典的门面边界，不再生成生产中间图。
- 冻结：schema 隔离、原始值和配置行为不变；Responses 读取、工具命名与门面声明往返继续推进。

### P2.4.19a：Responses 工具声明生成契约

- 状态：已完成，18 个完整生成、MCP 错误及引用用例在迁移前全部通过。
- 单元：Tools 内部 Responses 读取边界、新增 `CanonicalResponsesToolDefinitionTests.cs`、本文，共 3 个文件。
- 目标：固定 namespace/嵌套展开、去重与动态声明、custom/native 包装、元数据缺失/null、MCP 标签错误、schema 引用及原始声明隔离。
- 后续：生成器与 MCP 元数据先类型化，再接入生产工具列表；命名规划仍需保留原身份与冲突规则，不增加失败兜底或严格化。

### P2.4.19b：Responses 工具生成与去重类型化

- 状态：已完成，类型生成、namespace 展开、MCP 元数据及去重已接入，18 个原生成契约及本阶段全量 2584 个测试通过。
- 单元：`ProtocolConverter.Tools.cs`、`ProtocolConverter.Mcp.cs`、本文，共 3 个文件。
- 实现：函数/custom/native/MCP 直接生成类型声明，顶层/动态声明执行类型去重；旧消费者只投影原有字段。字典和类型路径共享身份算法，原 MCP 标签校验不变。
- 冻结：namespace 展开与顺序、原始 schema 引用/快照、元数据、重复优先级、custom 包装与语法提示；没有新增失败兜底。
- 过渡：生产命名规划仍需要旧字段投影，下一单元接入类型工具列表；命名规划本身、门面声明往返及其余完整方案仍未完成。

### P2.4.19c：Responses 工具生产列表并轨

- 状态：已完成，生产入口与读取器已直接传递类型工具，本阶段全量 2584 个测试通过。
- 单元：`ProtocolConverter.cs`、`ProtocolConverter.CanonicalRequestReader.cs`、本文，共 3 个文件。
- 实现：生产 Responses 工具生成一次并直接交给类型请求，不再经工具图重读；删除门面读取中无消费者的可选工具参数。命名规划暂在调用处显式投影旧字段，不新增透传包装。
- 冻结：所有公开入口签名、source/target 错误顺序和同协议透传不变；无效目标分支原本没有预生成工具，仍显式传 null。
- 未完成：工具命名规划、门面声明协议往返、公开恢复与完整 SSE/辅助图退役继续推进，其他方案范围未缩小。

### P2.4.20a：工具命名规划契约

- 状态：已完成，8 个规划契约在迁移前全部通过；原 Mapper 工具读取提供内部复用，行为不变。
- 单元：`CanonicalModelMapper.cs`、新增 `CanonicalToolNamePlanTests.cs`、本文，共 3 个文件。
- 目标：固定 MCP 排除、裸名冲突、字面名称优先、含分隔符叶名、跨 native scope 的重复身份、wire 冲突、宽松数值名称及模糊别名。
- 后续：命名规划直接读取类型声明，旧图调用点只做输入适配；删除生产工具列表的规划前字段投影，不增加失败兜底或改变名称规则。

### P2.4.20b：工具命名规划类型并轨

- 状态：已完成，类型规划及生产入口已接入，8 个原规划契约及本阶段全量 2584 个测试通过。
- 单元：`ProtocolConverter.Tools.cs`、`ProtocolConverter.cs`、本文，共 3 个文件。
- 实现：规划直接读取 wire 类型工具名称/元数据，生产入口不再投影工具图；旧图规划入口只适配为类型后复用同一内核。
- 冻结：过滤先于身份读取，MCP 排除、裸名碰撞、namespace 叶名、重复/冲突错误、字面别名优先及模糊别名规则不变。
- 未完成：公开门面字段恢复/声明协议往返及隔离复制、完整 SSE/辅助图退役与其他方案范围继续推进。

### P2.4.21a：无效目标分支的请求图退役契约

- 状态：已完成，10 个错误与所有权契约在迁移前全部通过。
- 单元：新增 `CanonicalInvalidTargetTests.cs`、本文，共 2 个文件。
- 目标：固定三来源公开/owned 的无效目标错误、输入不变性、坏 input/MCP/source 的校验优先级，以及宽松历史不新增调用校验。
- 后续：无效目标也复用类型读取，保留既有目标错误，移除旧请求图的最后生产调用点；旧测试兼容适配后续单独退役。

### P2.4.21b：旧请求图的最后生产调用退役

- 状态：已完成，无效目标分支已复用类型读取，10 个原错误契约、644 个相关回归及后端全量 2584 个测试通过。
- 单元：`ProtocolConverter.cs`、本文，共 2 个文件。
- 实现：来源先按同一类型内核读取，再报告原有目标错误；不再为错误路径构造旧请求图或调用旧写入入口。
- 冻结：三来源、公开/owned、输入不变性、坏 input/MCP/source 优先级及宽松历史仍沿已固定契约；旧测试图适配尚未删除，继续单独退役。

### 2026-12-10：Messages/Responses 工具与规划阶段回归

- 修改：两协议工具与 native/MCP 直接生成类型声明，Messages 服务器补全执行类型元数据复制，namespace 展开/去重和命名规划共用旧身份规则；生产列表不再投影工具图。无效目标分支复用类型读取，旧请求图的生产调用退役，各单元最多 3 个文件。
- 测试：新增 48 个用例（Messages 12、Responses 18、规划 8、无效目标 10），均先固定原实现再接入；最终相关回归 644 个通过，后端全量 2584 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：保留普通 schema 隔离、最后服务器配置/ordinal 匹配、未知服务器字段、MCP 标签错误、namespace/动态声明顺序、重复项优先、custom/native 参数、别名冲突、宽松值、source/target 错误优先级和公开/owned 输入边界。
- 潜在问题：门面声明仍经过局部 Responses 往返，公开字段恢复、隔离复制、raw 修改及完整 SSE 状态仍待迁移；旧图仍有测试兼容入口，不能据生产调用退役宣称辅助图全部删除。
- 推荐继续测试：门面类型工具直接编辑、namespace/custom/MCP 声明往返、同协议 raw 扩展、异常/取消/缺终态、大声明与参数分配；保留完整协议矩阵与所有权门禁。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证，极端声明组合尚未全面验证。首次编译缺少异常 namespace 已补引用，没有改断言或协议行为；原有警告保留，未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.22a：工具输出字段与 Raw 权威性契约

- 状态：已完成，7 个输出字段契约在提取前全部通过。
- 单元：新增 `CanonicalToolOutputFieldsTests.cs`、本文，共 2 个文件。
- 目标：固定公开名称/type/schema 覆盖旧 Raw、wire 元数据结构字段覆盖、原始对象引用、扩展保留与显式 null。
- 后续：提取唯一工具输出字段读取，旧图投影和最终协议写入共用；再将门面声明规范化接入同一边界，不增加容错或新的公共模型。

### P2.4.22b：唯一工具输出字段读取

- 状态：已完成，原 WriteTools 已复用字段读取，7 个原字段契约及本阶段全量 2598 个测试通过。
- 单元：`CanonicalModelMapper.cs`、本文，共 2 个文件。
- 实现：字段值与扩展元数据分开读取，公开 Raw 恢复、wire 结构覆盖/显式 null 及数值转换只维护一份；原图输出按既有字段顺序投影。
- 基线修正：初始四个用例将公开 JSON 数值误当 decimal；旧实现详细输出确认 double 约定，仅修正基线期望，没有改生产精度或阈值。
- 后续：最终工具写入直接使用类型字段，避免 Canonical 工具图；门面声明往返使用同一字段边界继续退役。

### P2.4.22c：Responses 最终工具写入类型并轨

- 状态：已完成，最终写入已接入类型字段，本阶段全量 2598 个测试通过。
- 单元：`ProtocolConverter.Tools.cs`、`ProtocolConverter.CanonicalResponsesRequest.cs`、本文，共 3 个文件。
- 实现：不再先构造 Canonical 工具图，最终 Responses 声明直接读取类型字段；旧图消费者只适配后复用同一实现，原重复 raw 分支合并。
- 冻结：字段读取先于转换，namespace 分组/描述优先级、raw、未知元数据、原生 MCP 配置及错误仍沿旧规则；MCP 动态元数据作为必要协议边界保留。
- 未完成：门面声明往返、Chat/Messages 最终工具写入的字段投影、公开恢复/隔离复制及完整 SSE/测试图退役继续推进。

### P2.4.22d：类型声明准备与最终 namespace 输出分离

- 状态：已完成，声明准备已接入最终写入，本阶段全量 2598 个测试通过。
- 单元：`ProtocolConverter.Tools.cs`、本文，共 2 个文件。
- 实现：声明准备直接保留 Canonical 工具与必要 Raw 快照，namespace 描述采用原最后非空值；最终写入仅生成线上分组结构，MCP 验证和字段读取顺序共享。
- 目标：后续门面规范化直接处理准备好的类型声明，不再渲染整份 Responses tools 数组并回读。
- 边界：Raw 是既有扩展/透传快照，不新增公共模型或失败默认值；尚未切换门面规范化，不能据此标为声明往返已退役。

### P2.4.22e：类型工具叶节点规范化共享

- 状态：已完成，输入读取已复用类型叶节点规范化，本阶段全量 2598 个测试通过。
- 单元：`ProtocolConverter.Tools.cs`、本文，共 2 个文件。
- 实现：函数工具直接读取类型字段，native/MCP/grammar 规则复用既有元数据读取；准备阶段仅持有原始引用，规范化时按旧规则读取，避免提前解码。
- 目标：后续门面声明直接规范化已准备的类型叶节点，不再生成完整 Responses tools 数组并回读；namespace 扩展仍按原输入边界处理。

### P2.4.23a：门面工具声明规范化契约

- 状态：已完成，7 个规范化字段与错误先后用例在接入前全部通过。
- 单元：新增 `CanonicalToolNormalizationTests.cs`、本文，共 2 个文件。
- 目标：固定 flat/namespace 分组、最后描述、Raw/函数字段优先级、custom 名称包装，以及早期 MCP 转换与晚期 Raw MCP 标签错误相对重复调用的顺序。
- 后续：先准备类型声明，名称/调用检查后直接规范化类型叶节点，删除整份 Responses tools 中间数组及回读。

### P2.4.23b：门面声明数组协议往返退役

- 状态：已完成，门面已接入类型声明准备与直接规范化，7 个原门面声明契约及本阶段全量 2598 个测试通过。
- 单元：`ProtocolConverter.Tools.cs`、`ProtocolConverter.CanonicalFacadeRequestNormalization.cs`、本文，共 3 个文件。
- 实现：名称与重复调用检查后直接规范化已准备的 Canonical 叶声明，namespace 元数据最后应用并执行原去重；删除 CanonicalToolsToResponses/ResponsesToolsToCanonical 两个无消费者包装，不渲染中间 tools 协议数组。
- 冻结：原始快照、分组描述、custom/MCP schema 与所有已固定错误顺序保持；Raw 自含 namespace 时仍由必要扩展读取边界展开，不维护另一套转换算法。
- 未完成：公开门面局部恢复、隔离复制、Chat/Messages 最终工具字段投影、完整 SSE 与测试图退役及其他方案范围继续推进。

### P2.4.24a：Chat 最终工具字段并轨

- 状态：已完成，Chat 工具写入已直接读取类型字段，本阶段全量 2598 个测试通过。
- 单元：`ProtocolConverter.Tools.cs`、`ProtocolConverter.CanonicalChatRequest.cs`、本文，共 3 个文件。
- 实现：删除 Canonical 工具图生成，名称/schema/元数据直接读取共享字段；apply_patch 描述重写显式接收原生类型，文本规则只有一份。
- 冻结：字段预读取、名称缺失、namespace 身份、strict、schema 清理、提示与 MCP 拒绝语义不变；MCP 动态配置只在必要元数据边界处理。

### P2.4.24b：Messages 工具与服务器目录字段并轨

- 状态：已完成，生产代码及旧测试调用均已接入类型字段，680 个相关回归及后端全量 2598 个测试通过。
- 单元：`ProtocolConverter.Tools.cs`、`ProtocolConverter.Mcp.cs`、`ProtocolConverter.CanonicalMessagesRequest.cs`，共 3 个生产文件。
- 实现：Messages 工具与服务器目录共享一次字段预读取，不构造 Canonical 工具图；保留 Raw 服务器优先、名称去重、原生 MCP 配置、schema/提示及错误语义。
- 测试接入单元：`NativeMcpProtocolTests.cs`、本文，共 2 个文件；旧内部字典调用改为类型字段读取，原有全部断言保持，没有恢复旧生产字典算法。

### 2026-12-11：工具字段与门面声明规范化阶段回归

- 修改：工具输出字段及公开 Raw 权威性只有一份读取，三协议最终工具写入不再生成 Canonical 工具图；声明准备和类型叶节点规范化共享，门面不再构造完整 Responses tools 数组并回读。两个无消费者桥接包装删除，各实施单元最多 3 个文件。
- 测试：新增 14 个用例（输出字段 7、门面声明/错误先后 7），接入前基线全部通过；680 个相关回归、后端全量 2598 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：保留公开字段覆盖 Raw、wire 结构覆盖/原始引用/显式 null、数值 double 约定、namespace 顺序/最后描述、custom 名称及 MCP 早晚错误顺序。初始四个 decimal 假设仅依据旧实现失败输出修正，没有变更精度规则或放宽断言。
- 潜在问题：公开门面仍需要部分字段恢复和输入隔离，Raw 元数据用于必要协议扩展与快照，完整 SSE、raw 修改与测试兼容图最终退役未完成；不能把数组桥接退役等同整个 Canonical 或总方案完成。
- 推荐继续测试：公开字段直接编辑、来源/目标同协议 raw、未知大型声明、MCP 配置与 grammar、取消/缺终态；后续 Core/Proxy/Catalog/前端/MultiAgent 单元仍按原范围执行。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证，极端 Raw/内部快照组合尚未全面验证。一次旧 MCP 测试调用签名未同步的编译问题已按类型边界接入，原有断言全部保留；原有警告未治理，未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.25a：公开门面工具字段的类型准备

- 状态：已完成，类型准备已由共享字段读取构造，四个新增完整字段用例及本阶段全量 2607 个测试通过。
- 单元：`CanonicalModelMapper.cs`、`CanonicalToolOutputFieldsTests.cs`、本文，共 3 个文件。
- 实现：公开字段直接形成 wire 类型声明，不生成工具图；保留 Raw、namespace/schema、未知元数据及公开数值约定。
- 后续：公开请求转换接入类型工具，同协议 Chat 旧边界暂做必要投影；公开消息恢复和输入读取继续按单元处理。

### P2.4.25b：公开请求转换的工具图退役

- 状态：已完成，公开转换已接入类型工具，本阶段全量 2607 个测试通过。
- 单元：`ProtocolConverter.CanonicalFacadeRequestConversion.cs`、本文，共 2 个文件。
- 实现：公开字段准备直接形成类型工具，跨协议转换不经工具图重读；Responses 名称恢复直接规划类型工具。只有同协议 Chat 特殊路径暂按旧字段投影，保持已有严格读取与扩展恢复。
- 冻结：公开字段与协议校验先后、Raw 权威性、schema/原始值及 namespace/custom/MCP 规则不变；同协议 Chat 和公开消息恢复下一单元处理。

### P2.4.26a：公开消息字段与批量校验契约

- 状态：已完成，4 个公开消息及批量顺序契约在迁移前全部通过。
- 单元：新增 `CanonicalFacadeMessagePreparationTests.cs`、本文，共 2 个文件。
- 目标：固定三目标公开字段忽略内部 wire 缓存、输入不变性、同 Chat 扩展及全部调用验证先于内容回读。
- 后续：公开消息按字段批量准备后形成类型列表，不构造消息图；同 Chat 特殊兼容边界继续单独保留。

### P2.4.26b：公开消息批量类型准备并轨

- 状态：已完成，公开转换已接入批量类型准备，4 个原公开消息契约、一个阶段顺序复现及本阶段全量 2607 个测试通过。
- 单元：`CanonicalModelMapper.cs`、`ProtocolConverter.CanonicalFacadeRequestConversion.cs`、本文，共 3 个文件。
- 实现：内容和调用字段先批量准备，调用校验完成后再形成 Canonical 消息，不生成消息字典；公开字段覆盖缓存并保留未知扩展。
- 边界：内容和调用仍使用必要的局部协议字段读取以保留既有容错/数值，未新增失败默认值；同协议 Chat 暂在特殊边界投影，后续单独退役。

### P2.4.26R：公开消息类型回读的阶段顺序修复

- 状态：已完成，先用失败用例复现，再修复；689 个相关回归及全量 2607 个测试通过。
- 单元：Mapper、公开请求转换、`CanonicalFacadeMessagePreparationTests.cs`，共 3 个文件。
- 复现：无效目标协议本应先报告 ArgumentOutOfRangeException；类型内容过早回读失效快照，改为 ObjectDisposedException，改变旧异常顺序。
- 修复：字段准备只保存已验证的值，协议/语义检查后才显式读取 Canonical；同 Chat 只使用已准备字段投影，不额外重读。未添加 catch、默认成功或改动异常期望。

### 2026-12-11：公开字段类型准备阶段回归

- 修改：公开工具直接从共享输出字段构造类型，不再通过工具图重读；公开消息先批量准备内容/调用/扩展，再在正确阶段形成类型列表。跨协议路径不生成公开消息图，同 Chat 特殊边界暂单独兼容。
- 测试：新增 9 个用例（工具准备 4、公开消息 4、阶段回读顺序 1），公开消息基础契约在接入前通过，阶段回归先失败复现再修复；689 个相关回归、全量 2607 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：保持公开字段忽略内部 wire 缓存、Raw/schema 与未知扩展、输入不变性、批量调用校验优先、协议/语义检查优先和同 Chat 原字段恢复。Responses 名称恢复直接使用类型工具规划。
- 潜在问题：同 Chat 兼容仍投影已准备字段，输入门面身份恢复与局部调用字段、隔离复制/完整 SSE/raw 修改/测试图退役仍待处理；不能据跨协议公开消息图退出标记整个 Canonical 或方案完成。
- 推荐继续测试：同协议 Chat 严格字段与扩展、custom/MCP/namespace 输入恢复、公开直接编辑及调用完整性、极端失效快照、未知大扩展与并发/取消；后续其他模块门禁仍按原方案执行。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证，极端内部组合未全面验证；原有警告保留，未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.27a：输入门面调用身份恢复契约

- 状态：已完成，10 个原文、namespace、扩展及失败顺序契约在迁移前全部通过。
- 单元：新增 `CanonicalFacadeInvocationRecoveryTests.cs`、本文，共 2 个文件。
- 目标：固定 Chat/Messages 身份与函数扩展、Responses custom 原文、对象参数精度、坏 custom 输入及重复调用拒绝。
- 后续：身份恢复直接处理 Canonical 消息/调用，公开读取保留最终严格字段边界；不新增容错或改变名称规则。

### P2.4.27b：输入门面类型身份恢复并轨

- 状态：已完成，类型恢复与输入读取已接入，10 个原恢复/严格契约、699 个相关回归及后端全量 2617 个测试通过。
- 单元：`ProtocolConverter.CanonicalFacade.cs`、`ProtocolConverter.CanonicalRequestReader.cs`、本文，共 3 个文件。
- 实现：恢复直接读取/复制类型调用字段，声明规划使用类型工具；删除原字典业务恢复及无消费者私有读取包装。公开字段仍在最终严格边界读取。
- 兼容：Chat 的原始无效调用形状与 opaque 列表项仅在严格边界保留，避免宽松 wire 读取变空成功；namespace/custom 原文、扩展和重复调用错误不变。
- 基线修正：两个 Responses 初始用例错误假定仅有一条消息；旧实现会补缺失工具结果，故仅定位含调用消息，不改原始字段期望或生产规则。
- 未完成：同 Chat 特殊兼容、局部隔离复制、完整 SSE/raw 修改及测试图退役和其他方案范围继续推进。

### 2026-12-11：输入门面身份恢复阶段回归

- 修改：身份恢复直接读取和复制 Canonical 调用，声明规划使用类型工具，公开读取在最终严格边界执行；旧字典业务恢复和无消费者私有读取包装退役，单元最多 3 个文件。
- 测试：新增 10 个用例（普通身份/扩展 2、Responses 原文/精度 2、坏 custom/重复 ID 2、Chat 原始无效形状 4），接入前基线全部通过；699 个相关回归、后端全量 2617 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：保留 namespace/custom 原文、函数扩展、对象参数精度与重复 ID 拒绝；Chat opaque/无效工具调用在严格边界保留原始位置和形状，不让 wire 宽松读取伪造空成功。
- 基线修正：两个 Responses 初始用例误假定没有补齐的工具结果，旧失败输出确认实际为两条消息；只定位含调用消息，未修改字段期望或历史修复。
- 潜在问题：公开严格读取仍有必要字段投影，同 Chat 特殊边界、局部复制/raw 修改、完整 SSE 与测试图退役未完成；极端嵌套/失效内部快照组合尚未全面验证，不标记完整 Canonical 或总方案完成。
- 推荐继续测试：空名称/缺字段/opaque 组合、MCP 与 namespace 输入身份、同 Chat 字段恢复与扩展、所有权/分配、流终态/取消；其他 Core/Proxy/Catalog/前端/MultiAgent 单元仍按原范围执行。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证，原有警告保留；未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.28a：同 Chat 特殊兼容契约

- 状态：已完成，5 个同协议字段、名称与严格顺序契约在迁移前全部通过。
- 单元：新增 `CanonicalSameChatTests.cs`、本文，共 2 个文件。
- 目标：固定普通 Chat 写入忽略字段的补回、namespace 别名 wire 名称、名称规划先于严格内容读取、函数必需字段与空调用列表形态。
- 后续：同 Chat 名称重写处理类型调用，严格字段读取与扩展补回显式保留，删除特殊路径消息图，不改变原有失败语义。

### P2.4.28b：同 Chat 特殊路径消息图退役

- 状态：已完成，同 Chat 已接入类型调用重写、严格类型消息读取与最终字段补回，5 个原契约、704 个相关回归及后端全量 2622 个测试通过。
- 单元：`CanonicalModelMapper.cs`、`ProtocolConverter.CanonicalFacadeRequestConversion.cs`、本文，共 3 个文件。
- 实现：名称规划后按类型调用重写名称，严格模式读取消息，不生成中间消息图；参数与工具保留旧公开读取，扩展仅补回最终消息。
- 冻结：名称规划先于严格内容、必需函数字段、developer、thinking/is_error/未知扩展和空调用列表形态不变。
- 边界：调用字段仍有必要的 wire 形态读取/过滤，工具公开读取仍保留最终字段适配；后续隔离复制、SSE/raw 与测试图退役及其他方案范围继续推进。

### 2026-12-11：同 Chat 兼容类型化阶段回归

- 修改：同 Chat 名称规划与调用重写直接使用类型，消息在严格模式按字段读取；旧特殊消息图生成退役，扩展只补回最终消息。批量字段、调用原形、参数/工具公开读取边界仍按既有规则保留，单元最多 3 个文件。
- 测试：新增 5 个用例，均在接入前固定；704 个相关回归、后端全量 2622 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：普通 Chat 忽略字段在同 Chat 补回、developer 不被覆盖、namespace wire 名称与函数扩展、规划先于严格内容、必需函数参数与空调用列表形态均保持原状。公开 JSON 参数仍沿既有数值约定。
- 潜在问题：调用 wire 字段与严格工具字段适配、隔离复制、raw 修改、完整 SSE 和测试兼容图退役未完成，不能据特殊消息图退出标记全部 Canonical 或方案完成。
- 推荐继续测试：同 Chat 无效/opaque function 与 metadata、参数精度和名称冲突、隔离复制/原始快照、流工具交错及取消；后续 Core/Proxy/Catalog/前端/MultiAgent 单元仍按原范围执行。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证，极端 metadata/内部快照组合仍有缺口；原有警告保留，未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.29a：历史隔离复制契约

- 状态：已完成，4 个复制字段、引用与原始调用契约在迁移前全部通过。
- 单元：新增 `CanonicalHistoryCopyTests.cs`、本文，共 2 个文件。
- 目标：固定 wire 内容/未知元数据深复制、字段缺失和 raw null、忽略调用仍校验、原始调用身份/扩展/参数精度。
- 后续：系统指令复制直接读取类型字段，不投影整条消息再回读；空指令/无首条 system 的引用边界仍沿既有规则。

### P2.4.29b：隔离复制的整条消息图退役

- 状态：已完成，系统历史复制已接入类型字段，4 个原复制契约、708 个相关回归及后端全量 2626 个测试通过。
- 单元：`ProtocolConverter.CanonicalSystemHistory.cs`、本文，共 2 个文件。
- 实现：批量字段准备与已有调用过滤后直接复制字段和元数据，按原顺序深复制再形成类型消息；删除整条消息投影/DeepCopy/回读。
- 冻结：字段存在性、raw null、原始调用值/参数精度、未知元数据、忽略调用仍校验和指令追加的引用分支不变。
- 边界：内容和调用仍按必要局部字段边界读取，完整 SSE/raw 修改与测试图退役及其他方案范围继续推进。

### 2026-12-11：类型隔离复制阶段回归

- 修改：系统指令追加的历史隔离复制直接读取类型字段，字段过滤后按旧顺序深复制，再形成 Canonical；整条消息图投影/复制/回读退役。必要的局部内容和调用字段适配保留，单元最多 3 个文件。
- 测试：新增 4 个复制用例，在接入前全部固定；708 个相关回归、后端全量 2626 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：未知 wire 内容/元数据隔离、字段缺失/raw null、原始调用身份/参数精度、函数扩展和忽略调用仍验证均保持。空指令及没有首条 system 的既有引用分支未变更。
- 潜在问题：局部字段读取、完整六方向 SSE、raw 修改与测试图退役尚未完成；其他极端快照/元数据组合仍需验证，不标记全部 Canonical 或方案完成。
- 推荐继续测试：复制异常先后、超大扩展分配、参数容器组合、系统指令/工具历史、流取消/终态；后续其他模块仍按原范围与门禁实施。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证；原有警告保留，未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.S1a：Chat 到 Responses 工具状态契约

- 状态：已完成，2 个交错工具流用例在迁移前全部通过。
- 单元：新增 `CanonicalSseToolStateTests.cs`、本文，共 2 个文件。
- 目标：固定来源索引交错、到达顺序分配、完成顺序、参数 delta 拼接、跳过工具与非零序号/输出索引及终态。
- 后续：输出状态随已有工具聚合对象持有，删除同一来源工具的第二张状态字典，不增加包装或更改协议流规则。

### P2.S1b：Chat 工具流状态所有权收敛

- 状态：已完成，输出状态已绑定工具聚合对象，2 个原交错契约及本阶段全量 2630 个测试通过。
- 单元：`SseStreamConverter.Chat.cs`、`SseStreamConverter.cs`、本文，共 3 个文件。
- 实现：按需创建的 Responses 状态由同一工具聚合持有，删除第二张来源索引状态字典，不新增服务/包装类型。
- 冻结：来源索引、到达分配/完成顺序、参数缓冲、decoder、跳过工具和终态不变；其他转换方向暂保持原实现，完整 SSE 仍继续迁移。

### P2.S2a：Chat 到 Messages 工具分块契约

- 状态：已完成，2 个工具缓冲/关闭/跳过用例在迁移前全部通过，与另外 2 个交错分配用例一起复验通过。
- 单元：`CanonicalSseToolStateTests.cs`、本文，共 2 个文件。
- 目标：固定交错参数按工具顺序输出、block 逐块关闭、原始参数拼接、跳过工具及 stop_reason/上游终态。
- 后续：参数片段缓冲随同一工具聚合持有，删除独立来源索引字典，不改变 Messages block 规则。
- 现有行为缺口：Chat→Messages 已输出 message_stop 且捕获上游 finish_reason，但入口从不赋值 UpstreamCompleted，隔离调用仍为 false。两个初始 True 断言已复现此差异；本单元冻结既有标志并保留完整帧/参数/关闭断言，标志行为修复另列，不混入所有权重构。

### P2.S2b：Chat 到 Messages 参数片段所有权收敛

- 状态：已完成，参数片段已绑定工具聚合对象，2 个原分块契约、462 个 SSE/协议回归及后端全量 2630 个测试通过。
- 单元：`SseStreamConverter.ChatToMessages.cs`、`SseStreamConverter.cs`、本文，共 3 个文件。
- 实现：按需创建的片段缓冲由同一工具聚合持有，删除独立来源索引字典；缓冲、原始 delta、工具排序、block 关闭及捕获预算不变。
- 边界：没有改变已有 UpstreamCompleted 缺口，也未统一其他方向状态；完整 SSE 仍继续实施。

### 2026-12-11：Chat 来源 SSE 工具状态阶段回归

- 修改：Chat→Responses 输出状态、Chat→Messages 参数片段随现有工具聚合持有，删除两张独立来源索引字典；复用已有类型/缓冲，不新增服务、包装或取消/终态分支，各单元最多 3 个文件。
- 测试：新增 4 个真实流用例（分配/完成/delta 交错 2、分块/关闭/跳过 2），生产迁移前固定；462 个 SSE/协议回归、后端全量 2630 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：非零序号/输出索引、来源到达分配与完成顺序、最终输出顺序、参数原文、逐块关闭、跳过工具、捕获预算和终态字段保持原状。
- 现有缺口：Chat→Messages 隔离调用已有 message_stop/finish_reason，但 UpstreamCompleted 始终 false；初始 True 断言失败及源码无赋值已确认。测试冻结该现状并保留所有帧/参数断言，标志修复另列，未借重构改变行为。
- 潜在问题：其他四方向、Messages 来源共享状态及完整 Canonical SSE 仍未完成；raw 修改、局部适配与测试图退役及其他模块范围继续推进，不标记整个方案完成。
- 推荐继续测试：交错多工具、迟到名称/ID、custom/MCP/grammar、多内容块、取消/缺终态及大参数分配；现有标志缺口需要独立行为方案与调用方证据。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证；原有警告保留，未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.S3a：Messages 到 Responses block 状态契约

- 状态：已完成，4 个交错工具、重复 start 和缺 start 用例在迁移前全部通过。
- 单元：新增 `CanonicalMessagesStreamStateTests.cs`、本文，共 2 个文件。
- 目标：固定到达分配与来源索引完成、参数缓冲保留、重复 start 状态复用、缺 start 容错、usage 与非零序号/输出索引/终态。
- 后续：三张同索引字典收敛为类型 block 状态，缓冲处理顺序另保留，源协议数据仍是必要读取边界，不新增兜底。

### P2.S3b：Messages 到 Responses block 所有权收敛

- 状态：已完成，类型 block 状态已接入，4 个原 block 契约及本阶段全量 2638 个测试通过。
- 单元：`SseStreamConverter.Messages.cs`、`SseStreamConverter.cs`、本文，共 3 个文件。
- 实现：同来源 block 统一持有源元数据、参数缓冲和 Responses 状态；删除两张独立索引字典，保留缓冲插入顺序的状态引用列表。重复 start 只更新 block，不重置缓冲/输出索引。
- 冻结：交错分配/完成、缺 start 原容错、decoder、MCP/思考/usage/终态不变；旧不可达缺 block 补造分支由真实 owner 状态取代，不新增兜底。
- 边界：源 block 字典仍是协议读取元数据，其他方向状态和完整 SSE 继续逐步迁移。

### P2.S4a：Messages 到 Chat block/工具索引契约

- 状态：已完成，4 个交错、重复 start、缺 start 用例在迁移前全部通过，与 Responses 4 个 block 用例共同复验通过。
- 单元：`CanonicalMessagesStreamStateTests.cs`、本文，共 2 个文件。
- 目标：固定 Chat 工具首见索引/delta 关联、跳过工具、重复 start 重新分配及缺 start 原回退。
- 后续：Chat 索引随同一类型 block 持有，删除独立索引字典；不能与 Responses 的重复 start 状态复用同质化。

### P2.S4b：Messages 到 Chat block 所有权收敛

- 状态：已完成，Chat 索引已随类型 block 持有，4 个原 Chat 契约、470 个 SSE/协议回归及后端全量 2638 个测试通过。
- 单元：`SseStreamConverter.MessagesToChat.cs`、`SseStreamConverter.cs`、本文，共 3 个文件。
- 实现：复用同一类型 block，删除 Chat 工具索引独立字典，源元数据和索引共享 owner；重复 start 显式重新分配，缺 start 仍保留原回退。
- 冻结：参数 delta、首见分配、跳过工具、usage/结束块不变；测试最初将 Done 字符串帧当 JSON 的辅助读取已修正，不改生产期望。
- 边界：Responses 与 Chat 的重复 start 行为不同，保留各自语义；其他方向及完整 SSE 继续迁移。

### 2026-12-11：Messages 来源 SSE block 状态阶段回归

- 修改：Messages→Responses 将源 block、参数缓冲与输出状态统一持有，删除两张独立索引字典并保留缓冲处理插入顺序；Messages→Chat 将工具索引随同一类型 block 持有，删除独立字典。源协议元数据仍保留，不新增兜底，各单元最多 3 个文件。
- 测试：新增 8 个用例（Responses 4、Chat 4），在生产迁移前固定；470 个 SSE/协议回归、后端全量 2638 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：交错到达/分配/完成、参数拼接、跳过、usage、缺 start 回退与终态保持；重复 start 在 Responses 保留缓冲/索引，在 Chat 重新分配索引，不以类型共享同质化。
- 基线修正：Chat 测试辅助读取最初将最后 Done 字符串帧当 JSON，已过滤并单独断言 Done，全部原工具字段断言保留；未改生产终态规则。
- 潜在问题：Responses 来源两个方向、完整类型状态及 raw 修改/局部适配/测试图退役未完成，其他四方向已合并 owner 不代表全部 Canonical SSE 完成；极端来源索引/元数据组合仍需验证。
- 推荐继续测试：思考签名/MCP、多 block/重复或缺 start、output ID/序号、原始参数与捕获预算、取消/缺终态；Responses 来源终态恢复需独立契约。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证，原 Chat→Messages UpstreamCompleted 缺口仍保持；原有警告保留，未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.S5a：Responses 来源工具身份与终帧参数契约

- 状态：已完成，4 个两目标工具身份/索引/参数用例在迁移前全部通过。
- 单元：新增 `CanonicalResponsesStreamToolTests.cs`、本文，共 2 个文件。
- 目标：固定 Chat/Messages 两目标的工具 ID/名称/输出索引、已流出与仅终帧补全参数、完整捕获和结束帧，避免重复输出参数。
- 后续：来源工具事实复用同一类型状态，出站索引与生命周期仍由各方向维护，不以共享为由同质化。
- 基线修正：初始工具事件 output_index=7，而终帧 output 仅有一项，旧转换器按数组位置恢复并拒绝不一致输入；测试改为一致索引 0，未改生产校验或参数断言。

### P2.S5b：Responses 到 Chat 工具事实类型共享

- 状态：已完成，公共工具状态及 Chat 读取已接入，4 个原来源工具契约及本阶段全量 2642 个测试通过。
- 单元：`SseStreamConverter.cs`、`SseStreamConverter.ResponsesToChat.cs`、本文，共 3 个文件。
- 实现：来源 ID/名称/kind/delta 标志及目标索引用公共状态类型，删除旧 Chat 私有工具状态；目标生命周期仍归 Chat 转换器。
- 后续：Messages 单独接入同一类型，不统一原生 MCP 或 block 关闭语义，完整 SSE 继续核验。

### P2.S5c：Responses 到 Messages 工具事实类型共享

- 状态：已完成，Messages 已接入公共工具状态，4 个原来源工具契约、474 个 SSE/协议回归及后端全量 2642 个测试通过。
- 单元：`SseStreamConverter.ResponsesToMessages.cs`、本文，共 2 个文件。
- 实现：删除重复工具事实类，ID/名称/kind/delta 标志共用同一状态；TargetIndex 仍由 Messages 的 block 分配，不统一生命周期或原生 MCP。
- 观察：Chat 接入时一个未修改传输代码的 HTTP 首事件时序测试失败，单独复验 189 ms 通过，整组 466 个复验通过；未调超时/断言或修改 writer，继续记录时序风险。

### 2026-12-11：Responses 来源 SSE 工具事实阶段回归

- 修改：两个方向的工具身份/kind/delta 标志与目标索引采用公共 CanonicalResponsesToolState，删除重复 Chat/Message 私有状态；目标索引和生命周期仍由各转换器维护，单元最多 3 个文件。
- 测试：新增 4 个两目标来源工具用例，接入前基线通过；474 个 SSE/协议回归、后端全量 2642 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：ID/名称/目标索引、已有 delta 与终帧补齐参数不重复、完整上游捕获、Chat Done 与 Messages message_stop 均保持，MCP 和 block 生命周期没有同质化。
- 基线修正：初始输出事件索引 7 与单项终帧数组不一致，旧入口按数组位置恢复并拒绝；测试统一索引 0，未改生产校验。删除类后两个 EOF 空行已清理，无语义变更。
- 时序观察：未修改的 HTTP 首事件测试曾失败，单独 189 ms、整组及全量复验均通过；没有调超时/断言或改传输实现，不断言已消除时序风险。
- 潜在问题：基础工具事实共享不是完整六方向 Canonical 流状态完成；来源终态恢复、usage、raw 修改、局部字段适配与测试图退役及其他模块仍继续推进。
- 推荐继续测试：多并行工具/迟到字段、custom/MCP/namespace、索引与终帧匹配、usage-only/错误/缺终态、流取消与超大参数预算；保留真实传输回归。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证，极端流组合仍有缺口；原有警告保留，未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.S6a：流式 usage 计数与明细契约

- 状态：已完成，9 个两来源完整 usage 用例在迁移前全部通过。
- 单元：新增 `CanonicalStreamUsageTests.cs`、本文，共 2 个文件。
- 目标：固定 SSE 总数求和、零/负缓存明细、原始 input details 回退、reasoning details、Messages 缓存计入输入、字符串数字与输入不变性。
- 后续：计数复用 CanonicalUsage，必要的 SSE 明细单独保留；不能直接套用非流式正缓存明细规则或新增严格化。

### P2.S6b：两来源 Responses 流 usage 计数并轨

- 状态：已完成，计数与最终写入已复用 CanonicalUsage，9 个原 usage 契约及本阶段全量 2655 个测试通过。
- 单元：`SseStreamConverter.Parsing.cs`、本文，共 2 个文件。
- 实现：Chat/Messages 计数读取后进入 CanonicalUsage 并共用 Responses 写入；SSE input/output details 覆盖按原规则保留，不新增公共模型或无意义包装。
- 冻结：总数、缓存计入、字符串数字、零/负明细、原始 fallback details 和 reasoning details 不变；采集状态与其他四方向 usage 仍继续核对。

### P2.S7a：两来源 Chat 流 usage 契约

- 状态：已完成，4 个只计数与零值输出契约在迁移前全部通过，与另外 9 个明细契约共同复验通过。
- 单元：`CanonicalStreamUsageTests.cs`、本文，共 2 个文件。
- 目标：固定 Messages/Responses 到 Chat 不添加缓存明细、原输入/输出计数、总数求和、include_usage 与零计数输出差异及 Done。
- 后续：终帧计数复用 CanonicalUsage/Chat 写入，来源采集、缓存和输出条件不变。

### P2.S7b：两来源 Chat 流 usage 计数并轨

- 状态：已完成，终帧计数已接入 CanonicalUsage，13 个原 usage 契约、469 个 SSE/usage/协议回归及后端全量 2655 个测试通过。
- 单元：`SseStreamConverter.Parsing.cs`、`SseStreamConverter.MessagesToChat.cs`、`SseStreamConverter.ResponsesToChat.cs`，共 3 个生产文件。
- 实现：来源计数共用原 token 字段/数字规则，Chat 终帧共用 Canonical 写入；不补缓存明细，不改变 Messages include_usage 或 Responses 零值省略条件。
- 边界：Messages 目标的单独 output_tokens 已是类型计数及必要 wire 结构，无稳定复杂重复需共享，不为统一而机械增加封装；完整流状态/来源终态仍继续核验。

### 2026-12-11：Canonical 流 usage 阶段回归

- 修改：两来源 Responses usage 和两来源 Chat usage 计数进入 CanonicalUsage/共享写入；SSE details 保留来源明细与引用，原零值/缓存条件不变，各实施单元最多 3 个文件。
- 测试：新增 13 个用例（Responses 细节 9、Chat 计数/输出条件 4），接入前基线通过；469 个 SSE/usage/协议回归、后端全量 2655 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：SSE 总数求和、Messages 缓存计入输入、数字字符串、零/负缓存明细、原始 fallback details、reasoning details、Chat 不补缓存和零计数输出差异均保持。
- 时序观察：未修改的慢读者 HTTP 断开用例曾失败，单独 196 ms、整组和全量复验均通过，未调超时/断言或修改队列/传输；风险继续记录，不断言已消除。
- 潜在问题：来源终态恢复、raw 修改、局部字段适配和测试图最终退役及完整 Canonical SSE 仍待核验；其他极端明细/内部快照组合有缺口，不标记完整方案完成。
- 推荐继续测试：usage-only、多工具/思考与终态交错、unknown details/分配预算、取消/缺终态、真实传输背压及断开；其余模块仍按原方案范围与门禁推进。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证，原有 Chat→Messages UpstreamCompleted 缺口仍保持；原有警告保留，未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.30a：同协议 Raw 字段变化契约

- 状态：已完成，6 个三协议完整快照/身份修改用例在迁移前全部通过。
- 单元：新增 `CanonicalRawComparisonTests.cs`、本文，共 2 个文件。
- 目标：固定未修改 Raw 的完整保留、Id/Model 编辑只覆盖对应字段、未知内容/usage 明细/扩展和输入不变性。
- 后续：变化检测复用字段投影，删除比较时的完整响应图；修改生成的兼容图随后独立退役，不收紧无损修改规则。

### P2.4.30b：Raw 变化检测的响应图退役

- 状态：已完成，比较已接入有序字段投影，6 个原 Raw 身份契约及本阶段全量 2661 个测试通过。
- 单元：`CanonicalModelMapper.cs`、本文，共 2 个文件。
- 实现：旧图与 Raw 比较共用同一字段映射，保持 baseline/current 字段读取顺序；比较不再生成两份完整响应图。
- 过渡：仅在 changed 字段存在且需要生成输出时投影 current 兼容图；下一单元独立接入直接类型写入，不能据比较图退出标为全部辅助图退役。

### P2.4.30c：Raw 修改生成的响应图退役

- 状态：已完成，Raw 修改生成已直接接入类型写入，6 个原 Raw 身份契约、743 个相关回归及后端全量 2661 个测试通过。
- 单元：`CanonicalModelMapper.cs`、本文，共 2 个文件。
- 实现：changed 字段通过共享类型响应写入生成目标数据，不再构造 current 兼容图；保留无损 Raw 字段/文本/usage 投影和状态校验。
- 边界：必要的字段序列化与原始快照仍保留，其他旧测试图适配未删除；下一步完整回归验证所有已确认编辑契约。

### 2026-12-11：Raw 变化检测与修改生成阶段回归

- 修改：旧图与变化检测共享有序字段投影，baseline/current 比较不构造完整响应图；修改生成直接调用类型响应写入，不投影 current 兼容图。无损 Raw 字段/文本/usage/状态投影规则未改，各单元最多 3 个文件。
- 测试：新增 6 个三协议未修改/身份编辑完整 Raw 用例，在接入前固定；743 个相关回归、后端全量 2661 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：完整快照、未知内容/usage 明细/扩展、Id/Model 编辑与输入不变性保持；原结构编辑拒绝、文本聚合限制、Responses 状态校验和缓存细节规则仍由既有回归保护。
- 潜在问题：字段级 JSON 比较与原始协议快照仍是必要边界，极端内部 WireIdentity/metadata 组合需继续验证；完整 SSE、局部适配、旧测试图入口最终退役及其他模块未完成，不标记总方案完成。
- 推荐继续测试：多内容块/structured raw 编辑、failed/incomplete/status/error、usage 缓存明细与精度、内部 wire 值和超大未知扩展分配；后续依然执行所有范围内模块门禁。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证，原有警告和传输时序风险保留；未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.31a：响应错误路径辅助图退役契约

- 状态：已完成，14 个字符串/枚举错误边界与字段优先级用例在迁移前全部通过。
- 单元：新增 `CanonicalResponseErrorBoundaryTests.cs`、本文，共 2 个文件。
- 目标：固定公开/owned 无效 upstream、无效 client、未知同协议透传、Facade 无效枚举参数名、Raw source 和字段投影先于目标错误。
- 后续：删除错误分支中无业务作用的响应图构造，保留有序字段验证，不提前改变错误顺序或公开签名。

### P2.4.31b：生产无效 upstream 响应图退役

- 状态：已完成，生产错误分支已直接返回原错误，14 个原错误契约及 757 个相关回归用例通过。
- 单元：`ProtocolConverter.cs`、本文，共 2 个文件。
- 实现：无效 upstream 不生成旧响应图，不改变有效来源、client 错误、同协议短路或输入所有权；公开签名保持原状。
- 后续：Facade/Raw 无效枚举路径保留原字段验证后删除辅助图，测试兼容入口继续逐步退役。

### P2.4.31c：Facade/Raw 枚举错误的辅助图退役

- 状态：已完成，无效枚举已直接报告原错误，14 个原错误契约及本阶段全量 2675 个测试通过。
- 单元：`ProtocolConversionFacade.cs`、`CanonicalModelMapper.cs`、本文，共 3 个文件。
- 实现：无效 source/Raw source 直接保留原 protocol 参数错误；无效 target 仍先读取有序响应字段再报错，不构造完整响应图。
- 冻结：字段验证/枚举优先级、错误参数名、原始快照检查、有效三协议与公开签名不变。
- 后续：扫描确认旧请求/响应图仅余测试消费者，按测试边界迁移后删除定义，不能据生产退役标记全部旧图已删。

### P2.4.32a：删除无消费者响应图入站/Mapper 入口

- 状态：已完成，无消费者定义已删除，本阶段全量 2675 个测试通过。
- 单元：`ProtocolConverter.Responses.cs`、`CanonicalModelMapper.cs`、本文，共 3 个文件。
- 证据：全生产/测试扫描确认内部 ToCanonicalResponse、Mapper FromResponseGraph/ToResponseGraph 只剩互相依赖的定义，无外部消费者；公开 Facade 同名接口保留。
- 实现：删除孤立响应图入站与双向 Mapper，必要 Raw 有序字段读取保留；旧出站图仍有测试消费者，继续逐单元迁移，不删除覆盖。

### P2.4.32b：孤立响应图读取 helper 清理

- 状态：已完成，四个无消费者读取 helper 已删除，757 个相关回归及后端全量 2675 个测试通过。
- 单元：`CanonicalModelMapper.cs`、本文，共 2 个文件。
- 证据：入口退役后 ReadToolCalls/ReadToolResults/ReadAnnotations/ReadUsage 仅剩定义，生产/测试没有调用；必要字段投影的 Write helper 保留。
- 实现：删除死代码，不改状态、精度、权限或公开接口；旧出站/请求图测试入口仍需迁移，未据此标记全部旧图退役。

### 2026-12-11：响应错误路径与孤立辅助图清理阶段回归

- 修改：生产无效 upstream 直接返回旧错误，Facade/Raw 无效枚举保持原 protocol 参数名，目标错误前仍读取有序字段；删除无消费者内部响应图入站、Mapper From/ToResponseGraph 及四个孤立读取 helper。公开同名 Facade 接口及必要 Raw 字段投影保留，各单元最多 3 个文件。
- 测试：新增 14 个错误/所有权/参数名/字段优先级契约，在生产修改前通过；757 个相关回归、全量 2675 个通过，0 失败、0 跳过；`git diff --check` 通过。
- 行为证据：公开/owned upstream/client 错误、未知同协议短路、输入不变性、Raw source/target 参数名与字段校验先于无效枚举均保持；没有新增默认成功、容错或公开签名破坏。
- 编译记录：新测试初始缺少必填 FinishReason，已补正常基线 stop 后运行旧实现契约；未更改生产模型必填要求或断言来绕过验证。
- 潜在问题：旧出站/请求图仍有测试消费者，必须先迁移再删除；完整 SSE/局部适配/测试图最终退役以及其他模块未完成，不能据响应入站图删除标记全部 Canonical 或方案完成。
- 推荐继续测试：旧出站/请求图的原始值/精度/分配、source/target 错误先后、同协议 Raw 保留、MCP/custom/namespace 和极端字段组合；后续范围内模块仍执行原门禁。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、数据库/Redis 多实例或桌面验证，原有警告与传输时序风险保留；未提交、部署或修改 AGENTS.md，完整目标继续 active。

### P2.4.33a：Chat 旧图测试迁移到类型出站

- 状态：已完成，29 个 Chat/wire/同协议相关用例通过。
- 单元：`CanonicalResponse.cs`、`ProtocolConverter.CanonicalChatResponse.cs`、`CanonicalLegacyChatProjectionTests.cs`，共 3 个文件。
- 实现：测试直接构造类型响应，复用 WireIdentity/WireId/WireArguments；内部 WireText 表达旧入口非字符串正文，Chat 写入保留原真值与引用规则。
- 冻结：生产读取器不设置 WireText，公开 Text/序列化与生产转换不变；数值身份、decimal 参数引用、空/false/0/空字符串/数组正文原断言保留。
- 边界：WireText 是内部出站值，不扩展公开 Canonical 正文契约；旧图定义须待所有测试消费者迁移后删除。

### P2.4.33b：Messages/Responses 旧图测试迁移

- 状态：已完成，43 个两目标出站/MCP 相关用例通过。
- 单元：`CanonicalLegacyMessagesProjectionTests.cs`、`CanonicalLegacyResponsesProjectionTests.cs`、本文，共 3 个文件。
- 实现：直接构造类型响应及工具调用/结果，复用现有 wire 原值字段，不通过测试包装保留生产旧图算法。
- 冻结：数值/字符串 ID 区分、首个 MCP 结果、空 ID 关联、MCP 自动 ID、decimal 引用与精度、参数回退、输出顺序、failed/incomplete details 和非流式思考块范围，全部原断言保留。

### P2.4.33c：usage 与响应参数分配测试迁移

- 状态：已完成，85 个旧契约/usage/参数分配用例通过。
- 单元：`CanonicalUsageWriterTests.cs`、`CanonicalLegacyArgumentAllocationTests.cs`、本文，共 3 个文件。
- 实现：数字字符串从实际 Chat 类型读取器进入目标写入；响应长参数直接构造类型模型，不再消费旧响应图。
- 冻结：原 usage 预期结构不变，缓存字符串通过 Chat 实际 details 字段读取；50 万字符参数的分配预算、引用与 Messages 必要解析断言不变。
- 边界：参数分配测试的请求图消费者仍待单独迁移；本单元不删测试或放宽预算。

### P2.4.33d：旧响应出站图最终退役

- 状态：已完成，删除后 757 个相关用例及后端全量 2679 个测试通过。
- 单元：`ProtocolConverter.Responses.cs`、`SseStreamConverter.ChatToMessages.cs`、本文，共 3 个文件。
- 证据：生产与测试全部 FromCanonicalResponse 调用已接入类型响应，旧字典重载和三个私有目标适配只剩定义及相互调用。
- 实现：删除旧重载、投影状态、三目标图适配与输出补回；保留生产类型入口、CanonicalToolCallMappings 和 server tool-search 检查；修正过期 SSE 注释。
- 边界：原有外部错误与目标写入行为不变，不新增兜底；请求图、局部字段边界和完整 SSE 仍独立审计，不能据响应出站退役标记总方案完成。

### C3.1a：Catalog 导入导出职责迁移

- 状态：已完成，迁移前后 117 个 Catalog/同步/代理目录测试通过。
- 单元：`ModelCatalogService.cs`、新增 `ModelCatalogService.ImportExport.cs`、本文，共 3 个文件。
- 方案：服务改为 partial，将导入导出入口、版本、专用 transfer/校验/比较/计数/定价替换辅助方法移入同名职责文件；同一类继续持有仓库和事务，不新增 DI、接口或等价服务包装。
- 风险：原有导入错误聚合、placeholder、dry-run、增量/覆盖、定价为空、事务及缓存版本顺序均为冻结契约；迁移保持方法体原文，中文注释仅解释意图，不借此严格化。
- 验证：迁移前后逐段比对方法原文；复跑现有 ModelCatalog/同步/代理目录测试及后端全量，不因纯迁移重复新增测试包装。

### C3.3a：代理模型目录组装职责迁移

- 状态：已完成，迁移前后 117 个 Catalog/同步/代理目录测试通过。
- 单元：`ModelCatalogService.cs`、新增 `ModelCatalogService.ProxyCatalog.cs`、本文，共 3 个文件。
- 方案：将 BuildProxyModelCatalog、BuildProxyModelEntry、ApplyProxyCatalogDefaults 和专用条目状态移入同类 partial；跨业务使用的 JSON 值工具与模型匹配保持原位置，不新增等价 Builder 层或 DI。
- 冻结：访问 Key 可见路由、首次去重、全局/渠道覆盖优先级、展示名称消歧、能力与默认字段、输出顺序和原始目录隔离均保持。
- 验证：机械迁移逐段原文比对，现有代理目录和 Catalog 测试复验，随后后端全量回归；不调整 SQL、价格或缓存策略。

### C1.1a：渠道更新字段的 HTTP 特征测试

- 状态：已完成，4 个新 HTTP 用例在原赋值实现全部通过。
- 单元：`RouteTests.cs`、本文，共 2 个文件。
- 方案：单渠道更新/批量导入 × 显式/省略分组，共 4 个实际 HTTP 用例；核对实体全部共有配置字段、JSON、模型映射，以及 ID/owner/创建时间/位置不变。
- 风险：测试使用隔离 SQLite 及现有认证/HTTP 工具，不绕过 ConfigNormalizer/Validator；发现差异先记录，不能以合并字段为由改业务。
- 后续单元：`ChannelService.cs`、本文，共 2 个文件，仅收敛两个已有渠道更新路径的已校验字段赋值；新建路径的默认优先级/容量/身份仍保留，随后单独核验。

### C1.1b：已有渠道更新字段的唯一赋值落点

- 状态：已完成，68 个渠道/路由/诊断用例及后端全量 2679 个测试通过。
- 单元：`ChannelService.cs`、本文，共 2 个文件。
- 实现：单渠道更新和合并导入共同使用 ApplyValidatedChannelToEntity，统一已校验配置字段的赋值与 JSON 写入；权限、名称冲突、仓库更新、模型映射及缓存失效仍由各入口负责。
- 冻结：省略分组/优先级/容量时保留已有规则，身份/名称/创建信息不由映射改写；新建实体仍使用原优先级/容量/位置与 ID，未经验证不统一。
- 风险与后续：现有错误返回和外部校验不变，不新增内部兜底；新建路径的映射收敛仍需独立特征测试与单元，不能将本次已有渠道合并当作完整 C1 验收。

### 2026-12-11：旧响应图退役与 Core 职责迁移阶段回归

- 修改：旧响应出站测试全部改走类型读写，保留原始标量、数组正文、decimal 参数/引用、MCP 关联、输出顺序、failed/incomplete 及长参数分配预算；删除无消费者旧响应字典重载和三个目标投影/补回算法。内部 WireText 仅承接旧测试的非字符串正文，生产读取和公开 Text 契约不变。
- Core 修改：导入导出及专用 helper 迁移到同类 ImportExport partial，代理目录组装和条目状态迁移到 ProxyCatalog partial；两次机械迁移均验证方法原文可逐字节还原，随后仅补中文注释及新文件缩进。单渠道更新和合并导入已有渠道的字段赋值共用现有服务内的一个映射方法，创建/权限/仓库/缓存边界保持。
- 测试：新增 4 个真实 HTTP 渠道特征用例，生产合并前全部通过；Chat 29、两响应目标 43、旧契约/usage/分配 85、协议相关 757、Catalog/同步/代理目录 117、渠道/路由/诊断 68 个相关用例通过。后端全量 2679 个通过，0 失败、0 跳过；`git diff --check` 通过。各组有重叠，不累计为测试总数。
- 退役证据：全生产与测试扫描未找到旧响应字典重载、三目标图适配、LegacyResponsesToolProjection、ProjectLegacyResponsesResponse 或 RestoreLegacyResponsesWire；必要的类型写入、工具映射与 wire/Raw 边界保留。
- 编译修正：Catalog 新 partial 初次缺少 OpenCodex.Core.Domain 引用，编译已明确复现；补回原实体命名空间后相关和全量测试通过，不改实体、断言或导入行为。相邻阶梯校验注释在迁移检查中放回原方法，避免归属错误。
- 潜在问题：Catalog partial 只是职责位置收敛，长导入流程、计价及 CRUD 尚未全部完成；渠道新建路径仍有独立赋值；请求测试图、完整 Canonical SSE 及其他原方案模块继续实施。保留既有容错，不把 placeholder、失败返回、缓存或导入规则严格化。
- 推荐继续测试：渠道新建/合并新建的身份与位置、默认值、省略字段、冲突及失败不写入；Catalog 增量/覆盖、dry-run、定价为空、峰谷精度、目录名称消歧；六方向流终态和真实传输取消/背压。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、PostgreSQL/Redis 多实例或桌面验证；既有包/可空/xUnit 警告和此前传输时序风险继续记录，原有 Chat→Messages UpstreamCompleted 缺口不顺手修复。未提交、部署或修改 AGENTS.md，完整目标继续 active。

### C1.1c：渠道创建与失败写入的 HTTP 特征测试

- 状态：已完成，新增 4 个用例在原创建映射全部通过。
- 单元：`RouteTests.cs`、本文，共 2 个文件。
- 目标：固定单独创建保留请求 ID/位置 15，批量新建生成 ID/接续已有最大位置，优先级按各自归一化序列、缺省分组/认证/重试/JSON、创建时间与模型映射；容量校验失败时两种入口都不写入实体，批量合法项不提前写入。
- 风险：不把两种创建入口身份和位置机械统一；不改归一化、校验、缓存或失败返回。
- 后续单元：`ChannelService.cs`、本文，共 2 个文件，创建实体仅初始化各入口持有的身份/位置/默认值，再接入共用字段映射。

### C1.1d：渠道创建与更新字段完整收敛

- 状态：已完成，72 个渠道/路由/诊断用例及后端全量 2683 个通过。
- 单元：`ChannelService.cs`、本文，共 2 个文件。
- 实现：单独创建、单独更新、导入新建、导入更新均使用 ApplyValidatedChannelToEntity；创建入口仅初始化身份、owner、位置、名称、创建时间及原优先级/容量默认值。
- 冻结：单独创建仍保留有效请求 ID/位置 15/容量默认 3；导入新建仍生成 ID、递增位置和沿用默认容量 0；输入归一化优先级、字段默认、模型同步、权限及缓存失效原样保留。
- 风险：CapacityValue 的已有容量字典始终传 null，创建时使用实体 ID 替代旧空 ID 不参与查找；不新增默认实体或校验兜底。4 个创建/失败和 4 个更新 HTTP 用例共同保护字段与身份差异，其他现有渠道回归仍需执行。

### C3.2a：Catalog 计价计算与快照职责迁移

- 状态：已完成，迁移前后 136 个 Catalog/代理目录/计价回归通过。
- 单元：`ModelCatalogService.cs`、新增 `ModelCatalogService.PricingCalculation.cs`、本文，共 3 个文件。
- 方案：移出 CalculateCostAsync、计数/规则金额/上下文档位计算、空计价结果和快照时间及 PricingTier；仍属同一服务，不新增计算服务/DI 或复制缓存 DTO。
- 冻结：每请求峰谷判定、输入扣除缓存、金额精度、档位排序/选档、空计划结果、JSON 档位解析容错及快照字段保持；缓存/模型匹配/规则选择暂留原位置，不改缓存或计费策略。
- 验证：机械迁移逐段确认方法体原文，可还原原文件；只补中文意图注释及新文件缩进，复跑已有计价边界测试。
- 清理证据：生产/测试 Quantity 调用只使用 CachedPricingRule，实体 ModelPricingRule 重载及反射消费者不存在；删除该孤立重载，不改变实际计价规则或容错。

### C3.2b：Catalog 定价缓存读取与版本职责迁移

- 状态：已完成，迁移前后 136 个相关回归通过。
- 单元：`ModelCatalogService.cs`、新增 `ModelCatalogService.PricingCache.cs`、本文，共 3 个文件。
- 方案：缓存读取/版本读取与更新/扁平 DTO 生成及类型定义归入同一 partial；服务注入、规则选择、计算和 CRUD 分离，不新增缓存服务或第二套状态。
- 冻结：PricingContext key、60 秒 TTL、全局静态版本、Redis 错误容忍、待补版本标志、单调本地观察及原失效时机均不变；不是缓存治理或多实例策略改造。
- 验证：逐段原文迁移和还原检查，现有缓存/计价回归复验，原可空警告不借移动修正。

### C3.2c：Catalog 定价计划选择职责归位

- 状态：已完成，迁移前后 136 个相关回归通过。
- 单元：`ModelCatalogService.cs`、`ModelCatalogService.PricingCalculation.cs`、本文，共 3 个文件。
- 方案：ResolvePricing、两种 FindPlan 及 PricingResolution 与计价入口放在同一职责文件；通用模型匹配不并入定价，缓存仍持有独立 DTO 和版本。
- 冻结：渠道计划优先、请求/上游回退、最新有效计划、匹配原因与模式/表达式、无模型结果及状态所有权保持，不改查询和计价。
- 验证：逐段方法原文迁移并还原，现有渠道覆盖、匹配、峰谷/缓存及目录用例复验。

### C3.4a：Catalog 供应商 CRUD 与投影职责迁移

- 状态：已完成，迁移前后 136 个相关回归通过。
- 单元：`ModelCatalogService.cs`、新增 `ModelCatalogService.Providers.cs`、本文，共 3 个文件。
- 方案：供应商 CRUD、供应商标识规范化、查找/排序、共享投影与错误结果归入同一 partial；原仓库、服务接口和依赖注入保持。
- 冻结：启用筛选/排序、标识唯一性、关联模型删除限制、创建/更新默认值及缓存失效行为不变，不顺手新增原先没有的失效。
- 验证：逐段方法原文迁移并还原，供应商/模型/Catalog 回归复验；共用私有投影不变，不新增适配层。

### C3.4b：Catalog 全局模型 CRUD 与批处理职责迁移

- 状态：已完成，迁移前后 136 个相关回归通过。
- 单元：`ModelCatalogService.cs`、新增 `ModelCatalogService.GlobalModels.cs`、本文，共 3 个文件。
- 方案：全局模型列表/选项/CRUD/批处理及专用响应和唯一性辅助方法移入同类 partial；共用定价/供应商/匹配工具保持其职责位置。
- 冻结：列表过滤/排序、全局范围、字段映射、模型唯一性、批处理事务和错误、定价删除及缓存版本顺序不变，不修改查询/计费/接口。
- 验证：逐段原文迁移并还原；现有 CRUD、批处理、定价和同步用例复验，不为纯迁移新增重复包装测试。

### C3.4c：Catalog 渠道模型 CRUD 与映射职责迁移

- 状态：已完成，迁移前后 136 个相关回归通过。
- 单元：`ModelCatalogService.cs`、新增 `ModelCatalogService.ChannelModels.cs`、本文，共 3 个文件。
- 方案：渠道模型列表/覆盖 CRUD、owner 范围、请求映射恢复及专用赋值/投影移入同类 partial；全局模型和共享匹配仍独立。
- 冻结：权限范围、数据库/历史 JSON 映射、覆盖优先级、请求模型恢复、字段及定价替换/删除与缓存版本顺序保持。
- 验证：逐段原文迁移并还原，现有渠道模型/权限/匹配/定价/Catalog 回归复验，不改失败或容错。

### C3.2d：Catalog 通用模型匹配与能力职责迁移

- 状态：已完成，迁移前后 136 个相关回归通过。
- 单元：`ModelCatalogService.cs`、新增 `ModelCatalogService.Matching.cs`、本文，共 3 个文件。
- 方案：全局/渠道匹配、请求/上游回退、模式规范化与读写、能力查询和匹配状态归入同类 partial；目录/渠道/计价继续共享同一规则，不再让匹配散落于 CRUD 之间。
- 冻结：精确/前后缀/包含打分、最长表达式、供应商/更新时刻/ID 排序、历史上游模型匹配、有效模型范围、未知模式/表达式容错不变。
- 验证：逐段原文迁移并还原，现有匹配、渠道覆盖、图像/多代理能力及代理目录回归复验。

### C3.2e：Catalog 定价计划读写与校验职责迁移

- 状态：已完成，迁移前后 136 个相关回归通过。
- 单元：`ModelCatalogService.cs`、新增 `ModelCatalogService.PricingPlans.cs`、本文，共 3 个文件。
- 方案：定价替换/删除、批量管理查询/投影、规则规范化与峰谷/价格校验移入同类 partial；计费计划选择和每请求计算继续独立。
- 冻结：全局/渠道计划作用域、管理与计费不同启用筛选、最新计划/规则排序、仓库写入顺序、批量分页及字段精度/校验/容错不变。
- 验证：逐段原文迁移并还原，现有定价 CRUD、峰谷/阶梯、导入和批处理回归复验；主文件保留装配与真正通用的 JSON/字段工具。

### C3.5a：Catalog 装配与注释核对

- 状态：已完成，后端全量 2683 个测试通过，公开入口签名与基线一致。
- 单元：`ModelCatalogService.cs`、`ModelCatalogService.GlobalModels.cs`、本文，共 3 个文件。
- 实现：主服务仅保留依赖装配与共用 JSON/字段工具，补中文职责/隔离/历史解析注释，清理已迁走职责的 using；修正新增读取和删除注释，明确既有 ID 查询不加 scope、启用模型先停用。
- 冻结：无运行逻辑改动，不创建额外实例/事务/缓存，不收紧历史 JSON 或空值；原失败返回及软/硬删除差异不变。
- 验证：新增注释逐项对照实现，全部 Catalog/计价回归已保护迁移，随后后端全量及 diff 检查作为阶段门禁。

### 2026-12-11：渠道映射完成与 Catalog 职责迁移阶段回归

- 修改：渠道单独创建/更新和导入新建/更新共同使用已校验字段映射，各入口保留 ID/owner/位置/创建时间及原默认值。新增 4 个创建/失败 HTTP 特征用例，接入前全部通过，与上一阶段 4 个更新用例共同固定配置、模型同步及失败不写入。
- Catalog 修改：计价计算与计划选择、定价缓存与版本、供应商 CRUD、全局模型 CRUD/批处理、渠道模型 CRUD/映射、共享匹配/能力和计划读写/校验各自移入同类 partial；与已完成的 ImportExport、ProxyCatalog 共同覆盖方案的主要职责拆分。共用仓库和服务实例，不新增服务/DI、状态副本、缓存策略或公开接口。
- 清理与注释：删除无消费者的实体版 Quantity，仅保留实际计价的 CachedPricingRule 版本；补中文状态/排序/权限/事务/隔离边界注释。核对读取模型不额外限制 scope、删除启用模型先停用的原行为，修正新增注释而不修改代码逻辑。
- 测试：新增 4 个创建/失败用例在原实现通过；接入后渠道/路由/诊断 72 个、每个 Catalog 迁移单元前后相关 Catalog/目录/计价 136 个用例通过；后端全量 2683 个通过，0 失败、0 跳过。`git diff --check` 通过，各相关组有重叠，不累计为总数。
- 结构证据：各次迁移脚本核对方法原文并还原主文件；原方法体、私有字段状态、查询及仓库操作顺序保留。当前 24 个公开服务入口签名与 HEAD 基线完全一致，主文件 344 行；ImportExport 809 行、Matching 550 行仍是职责内长文件，不为行数指标继续机械切分。
- 编译修正：PricingCalculation 初次缺少 Core.Domain 常量引用，ChannelModels 初次缺少 CoreBase.Abstractions 的 JsonDictionaryValue 引用，均由编译错误明确复现，补回原命名空间后相关及全量测试通过；未改实体/常量/断言或业务行为。
- 潜在问题：partial 拆分降低职责查找成本，不代表导入长流程、历史容错或数据访问已治理；既有空 catch、JSON 回退、导入 placeholder、缓存错误容忍和可空警告没有借迁移严格化。Proxy、Observability、完整 Canonical SSE、前端和 MultiAgent 等原范围仍未完成。
- 推荐继续测试：渠道 owner/ID/名称冲突、缺省字段和历史容量；Catalog 软/硬删除、导入增量/覆盖/预览、峰谷窗口与精度、匹配排序/渠道覆盖、缓存版本并发及目录隔离；后续 Proxy 需覆盖 failover/取消/容量释放/attempt 日志。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、PostgreSQL/Redis 多实例或桌面验证；全量未复发此前传输时序失败，但不据此声称风险消除。原有 Chat→Messages UpstreamCompleted 缺口继续保持。未提交、部署或修改 AGENTS.md，完整目标继续 active。

### C2.3a：日志完成与直接写入的字段契约

- 状态：已完成，新增 4 个用例在原实现全部通过。
- 单元：`ProxyLogServiceTests.cs`、本文，共 2 个文件。
- 方案：完成排队/直接写入 × 成功/失败，固定 owner/API Key、模型/渠道、attempt 父子关系、usage/计价、终态、会话索引及正文；完成排队须保留创建/处理时间，直接写入负责自身时刻。
- 风险：不同生命周期不能机械拉平，计费仍使用原创建时刻；正文句柄、审计预算和 OCR 认领保持原流程。
- 后续单元：`ProxyLogService.cs`、本文，共 2 个文件，收敛公共完成字段，退役仅内部使用的 Record DTO 往返，保留时间和仓库职责。

### C2.3b：日志完成字段与 OCR 认领收敛

- 状态：已完成，133 个日志/正文/计价/代理/审计相关用例通过。
- 单元：`ProxyLogService.cs`、本文，共 2 个文件。
- 实现：完成排队和直接写入共用 ApplyCompletedFields；直接创建完成实体，删除私有 RequestLogWriteDto 往返；重复 OCR 认领共用原服务内的一个方法。
- 冻结：原 owner 解析/计费顺序，创建/处理/完成时刻、请求 ID、Model 空值保留、完成更新列清单、正文槽位、OCR 认领条件/顺序、事件与句柄释放保持；共享 DTO 定义不删除。
- 风险：共用字段不能改写排队日志的创建/处理时间，OCR 按传入请求 ID 认领，不能用可能不同的历史实体 RequestId 替代；仍需全量审计与资源回归。

### C0.2a：Observability 七端点真实 HTTP 绑定契约

- 状态：已完成，25 个 HTTP 用例在原控制器绑定通过，包括未知 Pascal 名称及 filters 前缀忽略。
- 单元：`ObservabilityControllerTests.cs`、本文，共 2 个文件。
- 方案：4 个原直接调用用例迁移到真实 HTTP，新增七端点完整 snake_case/字符串值、默认值/未知名称、认证门禁共 21 个用例；查询服务和 MVC 流程保留，只替换底层查询为明确捕获失败。
- 冻结：日志接受 CreatedFrom/To/Parent，自动补全接受 CreatedFrom/To 且排除当前字段，统计不接受三项日志导航字段；页码/数值/布尔保持字符串，默认值与权限不变。
- 后续单元：控制器、API 层 IObservabilityQueryService.cs 中 DTO、本文，共 3 个文件；显式 FromQuery 名称和端点 Bind 字段范围，不能把 MVC 元数据加入 CoreBase 或扩大统计过滤。

### C0.2b：Observability 显式 query 绑定收敛

- 状态：已完成，47 个观测相关用例及后端全量 2710 个通过，其中 25 个真实 HTTP 绑定/权限用例。
- 单元：`ObservabilityController.cs`、API 层 `IObservabilityQueryService.cs`、本文，共 3 个文件。
- 实现：API DTO 明确 snake_case 名称，七个端点直接接入同一字符串筛选模型；Bind 白名单分别限定统计/自动补全字段，显式空模型前缀避免接受原来忽略的 filters.request_id。
- 冻结：日志字段、统计排除、当前补全字段排除、页码/时间/数值字符串、默认值、路由和认证不变；DTO 不移动到 CoreBase，不新增解析或绑定兜底。
- 风险：MVC 复杂模型的属性名称、作用域与前缀必须由真实 HTTP 验证，不能仅凭直接方法测试或常量推断绑定正确；旧 CLR 参数签名仅内部测试已迁移，线上 query 不改。

### C2.2a：Proxy attempt 日志事实所有权收敛

- 状态：已完成，178 个初始相关用例及最终阶段相关 180 个、全量 2710 个通过。
- 单元：`ProxyEndpointService.cs`、本文，共 2 个文件。
- 实现：每次 attempt 使用同一 ChannelAttemptLogState 持有固定请求/路由身份、序号及起点，准备阶段补上游请求/模型/协议和排队日志 ID；五个完成/失败调用共用原 WriteChannelAttemptLogAsync，不重复传递整组身份字段。
- 冻结：日志父子关系、准备失败空字段、queued 完成/直接写入、错误正文、重试序号及两次独立 duration 读取保持；状态仅借用载荷/路由，不复制或扩大缓冲。
- 风险：这只是日志事实所有权，尚未完成 attempt 内核提取；failover/stream 已写/内置工具执行/容量和熔断条件不动，现有多方向、取消、准备失败和父子日志测试需复验。

### C2.3c：日志公共入口元数据映射收敛

- 状态：已完成，最终阶段相关 180 个及后端全量 2710 个通过。
- 单元：`ProxyLogService.cs`、本文，共 2 个文件。
- 实现：两个公共入口共用 CreateRequestLogContext 的实际字段映射，不增加额外 DTO/服务；保留原聚合 usage、正文句柄优先级和借用载荷。
- 冻结：创建预算、调用完成/写入、finally 释放及异常顺序保持，不把释放移入映射方法，不复制正文或改变计费时刻。
- 验证：已有元数据、会话、usage、正文句柄和失败回归保护，最终全量执行。

### C0.3a：Proxy 缩进与本阶段中文边界注释

- 状态：已完成，阶段相关 180 个及后端全量 2710 个通过。
- 单元：`ProxyEndpointService.cs`、`ObservabilityController.cs`、本文，共 3 个文件。
- 实现：仅对 Proxy 文件执行 whitespace 格式整理，补请求预算/候选/流错误/日志引用中文注释；观测端点明确绑定、权限和字段边界。
- 冻结：不改条件、顺序、异常或资源释放，格式不是 attempt 内核提取；格式与注释变更不作为性能改进。
- 验证：查看 diff 区分已有 C2.2 逻辑与本单元纯格式/注释，随后完整后端回归。

### C2.3d：日志缺省模型与历史请求 ID 契约

- 状态：已完成，6 个公共字段用例及后端全量 2710 个通过，原 4 个成功/失败及新增 2 个缺省/历史身份用例保留。
- 单元：`ProxyLogServiceTests.cs`、本文，共 2 个文件。
- 方案：扩展公共完成字段用例，缺省 RequestModel 时完成排队保留原模型，直接创建保持空模型；完成流程不覆盖历史实体 RequestId，计价仍从请求/上游模型选择。
- 冻结：不改生产代码，不用非空模型或伪默认掩盖缺省字段；原 4 个成功/失败用例继续保留全部断言。

### C2.2b：Proxy 失败决策与日志调用收敛

- 状态：已完成，180 个代理/日志/审计/观测/计价相关用例及后端全量 2710 个通过。
- 单元：`ProxyEndpointService.cs`、本文，共 2 个文件。
- 实现：流失败先更新已写标志，两种请求随后共用 failover 判断、attempt 日志及继续/抛出流程；复用现有 ProxyFailoverPolicy，不新增等价策略包装。
- 冻结：有效流输出、内置工具已执行、存储容量失败和 policy 原条件保持，非流式不依赖流标志；原错误正文、日志顺序、熔断记录、容量租约及最终错误传播不变。
- 验证：现有流首帧/有效输出、不可重试错误、内置工具、存储容量、取消及父子日志用例复验，不借合并修复其他失败策略。

### 2026-12-11：Proxy 日志/失败分支与 Observability query 阶段回归

- 修改：日志完成/直接写入共用业务字段及请求元数据映射，移除私有 Record DTO 往返，OCR 认领共用同一服务内方法；创建/处理/完成时间、owner/计费顺序、历史请求 ID、完成更新列清单、正文槽位和句柄释放保持。每次 attempt 的固定身份、上游准备字段与 queued ID 归入同一状态，五个日志调用不重复传递整组字段；流/非流失败合并原 policy/日志/继续或抛出流程。
- 观测修改：API 层筛选 DTO 明确 FromQuery 名称，七端点直接使用同一模型；统计/自动补全白名单保留原字段范围，显式空前缀忽略 filters.request_id。页码、布尔/数值、时间仍传字符串，不扩展 CoreBase 或增加绑定兜底；实际查询和统计口径未改。
- 注释/格式：Proxy 文件只执行 whitespace 整理，补预算/候选/流错误/正文引用中文意图；观测端点及日志入口说明绑定、字段、生命周期和句柄所有权。
- 测试：新增 6 个日志字段/生命周期用例，其中 4 个成功/失败用例在原实现通过，2 个缺省模型/历史身份用例完成后补验；原 4 个观测用例迁移真实 HTTP 并保留断言，新增 21 个七端点绑定/默认值/认证用例，25 个全部在原绑定通过。单阶段日志/代理/审计/计价 133、观测 47、合并相关初次 178/最终 180 个通过；后端最终全量 2710 个通过，0 失败、0 跳过，`git diff --check` 通过。相关组重叠，不累计为总数。
- 行为证据：排队日志保留创建/处理时间与历史 RequestId，直接日志缺省模型保持 null；MCP/图像正文、聚合 usage、峰谷计价、会话/父子索引、OCR 认领与句柄/审计回归保持。query 保留完整 snake_case 字符串、页码/范围默认值，统计不转发 CreatedFrom/To/Parent，补全不转发 Parent 并排除当前字段，未知 Pascal/filters 前缀被忽略；认证先于服务调用。
- 编译修正：MVC using 初次被补丁插入 DTO 文件末尾，编译明确复现后放回文件头；相关及全量测试通过，不调整绑定断言或业务返回。
- 潜在问题：attempt 日志状态与失败分支收敛不是 C2.1 内核提取完成，请求级预算/审计状态仍在长编排方法；观测聚合、其他 Core、Canonical 请求测试图/完整 SSE、前端与 MultiAgent 均继续原范围实施。
- 推荐继续测试：单次 attempt 的准备失败/多工具/视觉转移/取消/容量与熔断释放，日志错误与审计错误组合；重复 query 值、大小写、空值和更多会话字段组合；观测聚合需 SQL/口径回归，不顺手改变统计。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、PostgreSQL/Redis 多实例或桌面验证；此前传输时序风险及 Chat→Messages UpstreamCompleted 缺口保持，原包/可空/xUnit 警告未治理。未提交、部署或修改 AGENTS.md，完整目标继续 active。

### C2.1a：Proxy 请求级执行事实显式归属

- 状态：已完成，迁移前后 180 个相关用例及本阶段最终全量 2712 个通过。
- 单元：`ProxyEndpointService.cs`、新增 `ProxyEndpointService.Execution.cs`、本文，共 3 个文件。
- 方案：原请求级元数据、上游请求/模型/渠道、审计收尾/已写流/模型调用标志和主失败放入同一请求状态，按原时点更新；有效载荷仅归本次 attempt。
- 冻结：预算/容量生命周期、原字段初值、失败时最后已赋值信息、日志和异常顺序不变；状态只持有原引用，不复制请求或构造默认响应。
- 后续：C2.1b 使用明确输入、该请求状态及单次日志状态提取执行内核；C2.1c 把请求编排/候选排序归入 Execution 文件，每次仍只涉及两个生产文件和本文。

### C2.1a.1：后续准备失败的请求/attempt 状态契约

- 状态：已完成，新增 2 个用例在未提取的执行内核通过。
- 单元：`ProxyEndpointServiceTests.cs`、本文，共 2 个文件。
- 目标：流/非流前一候选上游失败后，后一候选准备失败保持主日志最后已准备请求，而单次日志上游请求仍为 null；同时固定渠道/模型、父子日志、failover 条件、客户端输入不变和两渠道容量释放。
- 风险：不能因状态对象初始化或提取方法而清空请求级已有字段，也不能用上一候选字段补齐后一条 attempt；不修改业务实现或既有失败规则。
- 复现记录：新用例初次失败因原替身仅捕获 attempt 完成日志；新增独立 CompletedMainLogs 观察主日志，不改变原 WrittenLogs 集合或生产实现，随后重跑。

### C2.1b：Proxy 单次 attempt 内核提取

- 状态：已完成，提取后 182 个相关用例及本阶段全量 2712 个通过。
- 单元：`ProxyEndpointService.cs`、新增 `ProxyEndpointService.Attempts.cs`、本文，共 3 个文件。
- 方案：单次准备/转换/上游/成功及失败处理移入 ExecuteRouteAttemptAsync，同一服务 partial 继续使用原依赖，不新增 DI/公开接口。固定请求输入借用原身份/预算/帧/失败视觉路由集，动态请求事实继续由 Execution 状态持有。
- 结果：成功或允许切换以两个明确类型返回，其他错误保留原抛出；请求循环仍持有容量租约、候选顺序和最后可切换异常，最终 HTTP/审计/预算释放仍在请求入口。
- 冻结：原请求准备顺序、错误/内置工具/已写流/存储容量条件、熔断记录/半开探测释放、attempt 身份与正文句柄保持；不复制载荷/预算/缓冲，不以 null 伪成功代替失败。
- 验证：机械迁移原执行块、日志方法和状态定义，逐段还原检查；再明确接入结果分支，原协议/工具/容量/取消/审计与新增后续准备失败用例复验。

### C2.1c：Proxy 请求编排与候选职责归位

- 状态：已完成，迁移后 182 个相关用例及本阶段全量 2712 个通过。
- 单元：`ProxyEndpointService.cs`、`ProxyEndpointService.Execution.cs`、本文，共 3 个文件。
- 方案：原 ProxyAsync、候选排序和候选类型移入 Execution 文件，与请求级状态同处；主文件保留依赖装配及共同头部/值工具，Attempts 文件持有单次执行、日志和单次状态。
- 冻结：原方法/公开签名/依赖注入不变；预算、容量租约、最后失败、HTTP 错误、最终审计及释放仍由请求入口持有，候选打分和顺序不变。
- 验证：完整方法原文机械迁移与还原，原相关矩阵及全量回归，不以分文件或行数代替业务证据。

### C2.1d：Proxy 职责文件格式与阶段回归

- 状态：已完成，格式后全量 2712 个测试通过，公开/内部签名与 diff 检查通过。
- 单元：`ProxyEndpointService.Execution.cs`、`ProxyEndpointService.Attempts.cs`、本文，共 3 个文件。
- 实现：仅整理两个职责文件的 whitespace，保留输入/状态/结果类型及原调用顺序；请求入口、预算/容量及最终收尾在 Execution，单次准备/转换/调用/日志在 Attempts。
- 风险：可读性提取增加少量固定状态/结果对象，不增加正文复制、DOM 或静态状态；不承诺性能提升，预算/协议/审计与真实传输回归仍需最终检查。
- 验证：相关 182 个已通过，随后完整后端、公开签名、输入/状态所有权和 diff 检查；不能据 C2.1 完成缩小总目标。

### 2026-12-11：Proxy 单次 attempt 内核与请求编排阶段回归

- 修改：请求级元数据、上游/渠道事实、审计/已写流/模型调用标志与主失败归入同一状态，保持原更新时点；单次 ExecuteRouteAttemptAsync 接收明确输入及请求/日志状态，持有准备/转换/上游/错误处理，返回成功或允许切换结果，其他错误原样传播。请求入口持有候选、容量租约、最后失败、HTTP 错误、最终日志和预算释放。
- 结构：Execution 放置 ProxyAsync、候选排序和请求状态，Attempts 放置执行内核、单次日志和状态，主文件保留依赖装配及共同头部/值工具。未新增 DI 服务或公开接口，不复制载荷、预算、帧或失败视觉路由集。
- 测试：迁移前/请求状态接入后 180 个相关用例通过；新增 2 个后续准备失败用例在未提取的执行块通过；提取及职责迁移后 182 个相关用例通过。最后编译及后端全量 2712 个通过，0 失败、0 跳过；`git diff --check` 通过，两个新增职责文件的 no-index whitespace 检查无诊断。
- 结构证据：请求字段引用替换及完整执行/日志/状态/请求方法机械迁移均验证可还原原片段，随后只明确连接成功/切换结果和输入参数；3 个公开/内部入口签名与 HEAD 基线一致。当前主文件/Execution/Attempts 为 327/292/469 行，仅作结构观察，不作为性能或完成替代。
- 行为证据：后续准备失败主日志保留最后已准备请求，单次日志上游仍为 null；客户端图不变，父子关系、渠道/模型、失败条件及容量释放保持。既有多方向工具、流式输出/切换、内置工具、取消、存储/审计、熔断/半开及日志回归通过；最终错误转换仍归请求入口。
- 修正记录：新状态初次缺少 CoreBase.Abstractions 的元数据引用，编译已复现并补回；新增状态用例初次失败因替身未保存主日志，补独立 CompletedMainLogs 集合，不改变原 WrittenLogs 或生产实现。提取脚本最初锚点不唯一，在任何写入前失败；改为完整行锚点后原片段还原检查通过。
- 潜在问题：提取增加少量固定输入/状态/结果对象，未量化吞吐改进，不扩大正文或 DOM 缓冲；极端失败组合与真实上游仍有验证缺口。观测聚合、诊断、MultiAgent、前端和 Canonical 残余范围继续实施，总方案未完成。
- 推荐继续测试：多候选连续准备/上游失败，半开与容量并发、失败日志/最终审计异常组合，视觉转移失败去重和工具轮次，取消/客户端断连与缺终态；其余模块继续执行原门禁。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、PostgreSQL/Redis 多实例或桌面验证；保留原包/可空/xUnit 警告、此前传输时序风险及 Chat→Messages UpstreamCompleted 既有缺口。未提交、部署或修改 AGENTS.md，完整目标继续 active。

### C5.1a：Observability 统计职责迁移

- 状态：已完成，迁移前后 71 个观测/诊断用例及本阶段全量 2719 个通过。
- 单元：`ObservabilityService.cs`、新增 `ObservabilityService.Statistics.cs`、本文，共 3 个文件。
- 方案：统计入口、聚合/时间序列/分布、范围解析及专用范围状态移入同类 partial；共用过滤/owner 范围和通用时间值工具仍保留原位置，不新增服务/DI。
- 冻结：查询顺序、SQL 表达式、统计默认排除、精度/币种折算、空桶/空摘要、范围和非法值兼容保持；不修复 attempt 统计或数据访问问题。
- 验证：逐段原文机械迁移及还原，原统计/SQL/owner/诊断筛选回归复验；后续单元仅收敛稳定的重复时间窗查询。

### C5.1a.1：五个统计入口的窗口与范围契约

- 状态：已完成，新增 4 个用例在独立时间窗构造上通过。
- 单元：`ObservabilityServiceTests.cs`、本文，共 2 个文件。
- 目标：固定起点包含/终点排除、模型筛选、普通用户 owner 强制范围、默认排除 attempt/diagnostic 与显式诊断口径；比较完整响应与四个独立聚合，原输入筛选不变。
- 风险：使用实际 SQLite 查询，不用字符串 SQL 推断统计结果；数据位于固定自定义窗口，近期/最新窗口不会随运行时刻改变。

### C5.1b：统计时间窗查询唯一构造点

- 状态：已完成，接入后 75 个观测/诊断相关用例及本阶段全量 2719 个通过。
- 单元：`ObservabilityService.Statistics.cs`、本文，共 2 个文件。
- 实现：五个统计查询共用 CreateStatsQuery，以已解析窗口和已注入 owner 的筛选构造同一半开 Where/原 ApplyLogFilters。
- 冻结：各入口 CurrentScope/范围解析/ScopedFilters 顺序保持，特别保留完整统计与独立聚合的原顺序差异；不增加 owner 查询、提前解析或改变默认 request_type、SQL、币种/精度和空值行为。
- 验证：4 个新窗口/owner/诊断用例接入前已通过，接入后复验既有 SQL 聚合、空桶、范围/过滤及 API 绑定。

### C5.2a：诊断草稿值方法并入输入职责

- 状态：已完成，迁移后 75 个观测/诊断相关用例及本阶段全量 2719 个通过。
- 单元：`ChannelDiagnosticsService.ChannelDraft.cs`、删除 `ChannelDiagnosticsService.Values.cs`、本文，共 3 个文件。
- 实现：三个原数值/容器复制方法并入草稿处理，保持完整方法体，不再单独维护过小 Values partial；补草稿归一化及协议探活输入中文意图。
- 冻结：原标量转换/默认、字典与列表复制、平铺字段选择、协议输入和未知扩展不变；Guard 仍承担独立外部安全边界，限制/环境占位符/DNS 策略不改。
- 验证：私有消费者仍调用同一方法，接口/注入不变，原诊断输入、上限、模型发现、日志与权限用例复验。

### C5.2a.1：诊断完成事件字段与次数契约

- 状态：已完成，完成事件重构前 9 个诊断日志用例通过，新增 2 个协议成功及 1 个配置失败用例。
- 单元：`ChannelDiagnosticsLogTests.cs`、本文，共 2 个文件。
- 方案：原 Responses 成功用例扩展到 Chat/Messages，保留原断言并用既有 SSE 解析器确认单个完整完成事件及状态/模型/上游/脱敏；新增保存配置失效用例，缺失渠道与上游错误继续保留原结果。
- 冻结：Responses 原 Done 顺序断言保留，不推断三协议线上顺序完全相同；错误/完成顺序、真实错误码及诊断日志不改。
- 验证：增强用例先运行原完成事件生成，再接入唯一字段生成点；不把取消/未知异常改成成功完成。
- 复现记录：三协议扩展初次 Chat/Messages 失败，因原测试渠道分别配置 gpt-4o-2024-08-06 / claude-sonnet-upstream 映射；改为各自固定输入期望，Responses 原预期不变，不修改生产模型映射。

### C5.2b：诊断完成事件唯一字段生成

- 状态：已完成，接入后 78 个观测/诊断相关用例及本阶段全量 2719 个通过。
- 单元：`ChannelDiagnosticsService.cs`、本文，共 2 个文件。
- 实现：正常输出回调、ConfigException 和 ProxyException 共用本次诊断事实的完成事件生成；保持捕获、错误和流写入顺序，补模型发现/诊断/追加事件中文边界注释。
- 冻结：正常捕获完成仍先于事件生成，错误仍先输出 error 再 completed；取消和未知异常不追加成功终态，finally 只按原流程补捕获与日志。事件名、真实状态、敏感值处理及原始上游结构不变。
- 验证：重构前 9 个诊断日志用例通过，其中三协议完成事件各一次，配置/缺失渠道/上游错误保留原状态与顺序；之后复验 guard/日志/捕获和 SQL 筛选。

### C5.1c：统计职责文件格式与阶段门禁

- 状态：已完成，格式后全量 2719 个测试通过，公开签名与 diff 检查通过。
- 单元：`ObservabilityService.Statistics.cs`、本文，共 2 个文件。
- 实现：仅整理新统计文件的 whitespace，不改变查询、过滤、范围解析或指标计算；格式不是 SQL 或性能优化。
- 验证：78 个观测/诊断用例已通过，随后核对公开签名、方法归属、完整后端及 diff；其余总目标范围继续实施。

### C5.2c：诊断职责文件格式与阶段门禁

- 状态：已完成，格式后全量 2719 个测试通过，公开签名与 diff 检查通过。
- 单元：`ChannelDiagnosticsService.cs`、`ChannelDiagnosticsService.ChannelDraft.cs`、本文，共 3 个文件。
- 实现：仅整理本阶段触及的诊断/草稿文件 whitespace，保留完成事件、值复制、限制与异常行为；Guard 保留原外部边界。
- 验证：78 个观测/诊断用例已通过，随后核对接口及完整后端，不以成功流用例覆盖取消和所有极端组合。

### 2026-12-11：观测聚合与诊断职责阶段回归

- 修改：统计入口、聚合、分布与范围状态归入 Statistics partial，五种查询共用原半开时间窗构造；owner/范围处理顺序、SQL 表达式及查询顺序、币种/精度、空桶/空摘要和显式 request_type 保持。原 Values 三方法并入 ChannelDraft，保留数字转换和容器复制；Guard 不合并，继续承担原安全边界。
- 诊断修改：当前诊断事实的完成事件字段在成功回调、配置错误和代理错误处共用生成，捕获、错误先行、终态、日志及取消/未知异常流程不变；没有在 finally 中生成伪成功完成。
- 测试：新增 4 个真实 SQLite 统计窗口/owner/诊断用例，在独立查询构造上通过；原 Responses 完成用例扩展三协议，新增 2 个协议成功和 1 个已保存配置失败用例，用既有 SSE 解析器确认单个完整完成事件及字段，完成事件调整前 9 个日志用例通过。迁移前 71、窗口接入/值方法迁移后 75、最终观测/诊断 78 个相关用例通过；后端全量 2719 个通过，0 失败、0 跳过。
- 结构证据：统计方法/范围/状态迁移验证可还原原文；Observability 12 个、ChannelDiagnostics 3 个公开入口签名与 HEAD 基线一致。`git diff --check` 通过，新增统计文件 no-index whitespace 检查无诊断；原服务接口、注入和库依赖不变。
- 行为证据：统计包含起点、排除终点，普通用户不能用 owner 筛选越权，默认排除 attempt/diagnostic 且显式诊断筛选保持，完整统计与独立聚合 JSON 一致；三协议原上游结构和真实上游模型映射保留，诊断配置/404/401 错误仍先 error 后 completed，敏感值及日志范围保持。
- 复现记录：Chat/Messages 增强用例初次失败，源于原测试渠道使用不同的固定上游模型；读取既有创建数据后将各自输入期望列入 InlineData，Responses 原断言不变，不修改生产映射或弱化事件断言。
- 潜在问题：职责迁移不是统计口径、SQL 性能或缓存治理；原数字/范围/空数据容错继续保持。安全 Guard 的域名不做 DNS 解析策略不改，未将诊断与普通代理的终态和错误语义拉平。MultiAgent、前端及 Canonical 残余范围仍未完成。
- 推荐继续测试：统计未知/空范围、多币种、大桶 TTFT 与过滤组合、日志/诊断默认范围；诊断取消、断开、缺上游终态与异常组合、超长内容/敏感字段、权限和模型发现；SQL 需真实 provider 验证，不能只凭查询字符串声称多实例已验收。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、PostgreSQL/Redis 多实例或桌面验证；现有 PostgreSQL SQL 翻译测试不连接真实实例。保留原包/可空/xUnit 警告、此前传输时序风险及 Chat→Messages UpstreamCompleted 缺口。未提交、部署或修改 AGENTS.md，完整目标继续 active。

### C4.1a：MultiAgent 协调器准备与调度阶段

- 状态：已完成，迁移前后 442 个相关用例及本阶段全量 2721 个通过。
- 单元：`MultiAgentRuntime.cs`、新增 `MultiAgentRuntime.Coordinator.cs`、本文，共 3 个文件。
- 方案：准备输入/恢复根任务、模型事件、注入、到期等待及 ready 调度形成命名阶段，继续由同一运行时协调器持有原状态；不增加运行状态或 DI。
- 冻结：准备仍在原 try 外，指令/工具接收、保存/创建事件顺序、遍历快照、并发限制、压缩次数、载荷复制、代次/轮次及取消源保持。
- 状态评估：Status 直接参与线上/磁盘字符串格式，本单元不引入 enum、转换包装或第二状态来源；先缩短主循环理解路径，保持 D9 已确认边界。
- 验证：原多代理/原生客户端/流式/工具/生命周期用例复验；后续单元继续拆空闲/活动等待和清理，每次最多两个生产文件加本文。

### C4.1a.1：注入租约和取消契约

- 状态：已完成，新增 2 个用例在等待/清理未提取前通过。
- 单元：`MultiAgentLifecycleTests.cs`、本文，共 2 个文件。
- 方案：有效/无效响应 ID 均只释放一次注入租约；有效工具结果仅接受一次并恢复模型，无效注入不启动模型、保留 pending 和取消传播。
- 风险：使用确定性 response.created 回调排队，不靠 sleep；超时仅为测试失控上限，不改生产取消、模型或保存规则。

### C4.1b：MultiAgent 空闲/活动等待与清理阶段

- 状态：已完成，提取后 444 个相关用例及本阶段全量 2721 个通过。
- 单元：`MultiAgentRuntime.cs`、`MultiAgentRuntime.Coordinator.cs`、本文，共 3 个文件。
- 方案：空闲等待返回继续/交回控制，活动等待只处理已完成模型，最终清理形成明确阶段；主循环保留取消检查、完整响应与根失败处理。
- 冻结：HTTP 工具暂停、等待时刻/定时粒度、重放最终答案、模型移除/结果处理/保存、子代理失败隔离、取消源释放及原清理容错不变；不改变 Status 字符串或持久化格式。
- 验证：2 个新注入租约用例接入前通过，原重放、工具暂停、失败/中断、并发子代理、流式和原生客户端回归复验。

### C4.1c：MultiAgent 输入与注入协议职责迁移

- 状态：已完成，迁移后 444 个相关用例及本阶段全量 2721 个通过。
- 单元：`MultiAgentRuntime.cs`、新增 `MultiAgentRuntime.Input.cs`、本文，共 3 个文件。
- 方案：Inject/AcceptInput 原方法移入输入职责，协调器只调度其接收阶段；主文件保留公开入口、模型轮次处理和共同输出工具。
- 冻结：响应 ID/调用 ID 验证、继承工具结果、输入去重、历史插入、客户端回调、邮箱/新任务和保存/注入事件顺序保持；不改字符串状态或持久化数据。
- 验证：完整方法原文机械迁移及还原，新注入与原客户端/历史/重复结果回归复验；无新解析器、字段包装或 DI。

### C4.1d：MultiAgent 生命周期意图注释

- 状态：已完成，本阶段全量 2721 个通过，公开签名一致。
- 单元：`MultiAgentRuntime.Lifecycle.cs`、本文，共 2 个文件。
- 实现：说明后代未完成、任务预占/代次、排队、压缩原片段、完成提交和子代理失败通知；只补中文注释，不修改状态和流程。
- 冻结：字符串序列化、待工具/等待状态、历史范围和任务顺序保持，未引入 enum、策略包装或内部兜底。
- 验证：原生命周期/重放/父子代理回归已保护，随后全量与签名/格式检查。

### C4.1e：MultiAgent 协调器与输入格式

- 状态：已完成，格式后全量 2721 个通过，公开签名和 diff 检查通过。
- 单元：`MultiAgentRuntime.Coordinator.cs`、`MultiAgentRuntime.Input.cs`、本文，共 3 个文件。
- 实现：仅整理两个新职责文件 whitespace，保持事件、等待、任务与接收方法顺序和行为。
- 验证：444 个相关用例已通过，随后完整后端及新增文件格式检查；C4.2/C4.3 和其他总范围仍继续实施。

### C4.1f：MultiAgent 主入口与生命周期格式

- 状态：已完成，格式后全量 2721 个通过，公开签名和 diff 检查通过。
- 单元：`MultiAgentRuntime.cs`、`MultiAgentRuntime.Lifecycle.cs`、本文，共 3 个文件。
- 实现：仅整理本阶段触及的主入口/生命周期 whitespace，不顺手修复原清理 catch、状态或取消语义。
- 验证：完整后端、公开构造/Execute 签名和 diff 检查作为阶段门禁。

### 2026-12-11：MultiAgent 运行时协调器阶段回归

- 修改：ExecuteAsync 保留完整响应/根失败处理和取消检查，其准备、模型事件/外部注入、等待唤醒、ready 调度、空闲/活动等待与最终清理归入 Coordinator 命名阶段；Inject/AcceptInput 原文移入 Input partial。生命周期说明任务预占、代次、压缩原片段、提交及失败通知，原状态字符串、持久化格式和全部公开签名不变。
- 边界：同一协调器推进状态，模型仍通过原委托与独立取消源并发；准备位于原 try 外，HTTP 工具暂停、最终答案重放、子代理失败隔离、保存/事件顺序及原清理容错保持。未新增 enum、状态包装、DI、锁或模型/存储策略。
- 测试：新增 2 个有效/无效响应注入用例，在等待/清理提取前通过，固定租约释放一次、工具结果去重、无效输入不启动模型及取消传播。迁移前/第一阶段 442 个、等待/输入迁移后 444 个 MultiAgent/NativeClient 相关用例通过；格式后后端全量 2721 个通过，0 失败、0 跳过。
- 结构证据：输入完整方法迁移可还原原文，准备/调度/等待/处理/清理保留原主体和顺序；两种构造及 ExecuteAsync 共 3 个公开入口签名与 HEAD 基线一致。`git diff --check` 通过，两个新增职责文件 no-index whitespace 检查无诊断。
- 状态决策：Status 直接写入运行/会话数据且被已有消费者按字符串使用；本次评估后保留原表示，不为枚举化扩大格式风险。命名阶段减少理解路径，不引入第二套状态事实或将失败当作完成。
- 潜在问题：新增私有异步阶段存在少量固定调用开销，未承诺吞吐提升；极端等待/注入/取消及清理异常组合仍有缺口。C4.2 WebSocket 会话、C4.3 存储锁和其他总范围尚未完成，不能据运行时回归或已有会话测试通过标记全部 MultiAgent 完成。
- 推荐继续测试：模型事件与工具注入交错、超时/中断与迟到 delta、父子任务/邮箱并发、HTTP 工具暂停及重复结果、已提交答案重试；WebSocket 创建/注入/中断/断连、锁顺序/并发读写及损坏 manifest 需后续单元验证。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、PostgreSQL/Redis 多实例或桌面验证；原包/可空/xUnit 警告和既有传输时序风险保持，未调整超时或弱化原断言。未提交、部署或修改 AGENTS.md，完整目标继续 active。

### C4.2a：WebSocket 连接状态显式归属

- 状态：已完成，迁移前后 104 个相关用例及本阶段全量 2723 个通过。
- 单元：`MultiAgentResponseService.WebSocket.cs`、新增 `MultiAgentResponseService.WebSocketSession.cs`、本文，共 3 个文件。
- 方案：活动任务/取消源/响应身份、终态、注入、运行/绑定/会话、已知 ID、身份预留、待注入字节与序号由一个连接状态持有，先保留原收发/执行闭包。
- 冻结：原初值、资源创建/释放位置、单活动响应、身份注册、配额计数及终态顺序不变；不新增状态兜底或 DI。
- 工具：临时工具使用 SDK 自带 Roslyn 替换表达式，检查普通字符串及插值文本 token 不变，不向仓库增加包/工具或修改 AGENTS.md。
- 后续：分别迁移发送/执行/接收循环到会话职责，每单元不超过两个生产文件加本文；不能只搬闭包就宣布 C4.2 完成。

### C4.2b：WebSocket 发送与终态登记归位

- 状态：已完成，迁移后 104 个相关用例及本阶段全量 2723 个通过。
- 单元：`MultiAgentResponseService.WebSocket.cs`、`MultiAgentResponseService.WebSocketSession.cs`、本文，共 3 个文件。
- 方案：Send/SendFrame/ErrorAndClose/InjectionFailed 从本地函数转为会话方法，继续借用原状态、socket、stop、发送门与 token；接收/执行暂留入口。
- 冻结：发送串行化、事件大小检查、身份预留、序号、终态去重、错误关闭和失败注入格式保持；不改变 socket/取消源/发送门生命周期，不新增发送重试或错误兜底。
- 验证：Roslyn 保留方法主体和字面文本，迁移引用后原 WebSocket 事件/队列/身份/终态用例复验。

### C4.2c：WebSocket 单响应执行与清理归位

- 状态：已完成，迁移后 104 个相关用例及本阶段全量 2723 个通过。
- 单元：`MultiAgentResponseService.WebSocket.cs`、`MultiAgentResponseService.WebSocketSession.cs`、本文，共 3 个文件。
- 方案：Execute 本地函数成为会话执行方法，借用原服务私有执行能力、store、元数据和 logger，不新增 DI；使用同一发送与连接状态。
- 冻结：原运行租约获取位置、原生生成/预热/旧代理路径、失败终态/不持久化登记、注入完成/排空及资源释放顺序保持，身份登记仍只由发送负责。
- 验证：Roslyn 保留原执行主体和字面文本，仅接入同一实例的方法/服务引用；原客户端/中断/失败/存储用例复验。

### C4.2d：WebSocket 接收循环与连接清理归位

- 状态：已完成，迁移后 104 个相关用例及本阶段全量 2723 个通过。
- 单元：`MultiAgentResponseService.WebSocket.cs`、`MultiAgentResponseService.WebSocketSession.cs`、本文，共 3 个文件。
- 方案：接收、create/interrupt/inject 分派和连接清理进入会话方法；入口保留非 WS 检查、认证/元数据、socket/stop/sendGate using 和原限额校验。
- 冻结：通用服务回退、原生绑定/预热、会话模型约束、身份预留、注入配额、异常/断连及 active/预留/knownIds 清理顺序保持；借用原依赖，不新增 DI 或重试。
- 后续：按消息命令进一步命名处理，明确收发、单响应和连接状态归属，不能只依据迁移通过声明完成。

### C4.2e：WebSocket 三类命令职责拆解

- 状态：已完成，拆解后 104 个相关用例及本阶段全量 2723 个通过。
- 单元：`MultiAgentResponseService.WebSocketSession.cs`、本文，共 2 个文件。
- 方案：create/interrupt/inject 分支成为命令处理方法，接收循环只分派与退出；create/inject 的继续/关闭以 bool 返回，interrupt 保持原返回控制，不新增公开状态。
- 冻结：原条件、分支主体、单活动响应、原生/通用回退、身份重置、注入校验/配额和中断逻辑保持；字面/插值文本由 Roslyn 核对，不改变错误码和响应。
- 验证：原命令、身份、失败、队列、断连和客户端回归复验，再补必要连接转换边界测试。

### C4.2e.1：拒绝中断不破坏连接状态

- 状态：已完成，新增 2 个连接边界用例通过。
- 单元：`MultiAgentWebSocketTests.cs`、本文，共 2 个文件。
- 方案：无效 mode/未知 response_id 返回 interrupt.failed，但不关闭连接、不取消当前模型；随后有效 interrupt 仍得到 accepted 与单个 interrupted/incomplete，释放模型。
- 风险：只用模型启动/取消信号与消息同步，不使用 sleep；不修改生产中断策略或弱化原事件断言。

### C4.2f：WebSocket 会话方法归属与格式

- 状态：已完成，完整 MultiAgent/NativeClient 446 个相关用例及最终全量 2723 个通过。
- 单元：`MultiAgentResponseService.WebSocket.cs`、`MultiAgentResponseService.WebSocketSession.cs`、本文，共 3 个文件。
- 实现：中断响应、注入计重/租约归入会话，入口只保留认证/限额/资源 using；借用原依赖，不新增 DI。命令仅由 KnownIds 已初始化的循环调用，明确原契约以消除跨方法空引用分析警告，不添加 null 兜底。
- 冻结：关闭/取消、身份/终态、字节计数、收发门和租约顺序保持；仅整理 whitespace 与中文意图，公共入口签名不变。
- 验证：104 个既有及 2 个新拒绝中断用例已通过，随后完整 MultiAgent/NativeClient、后端全量及签名/格式检查。

### C4.2g：WebSocket 会话格式与阶段门禁

- 状态：已完成，最终全量 2723 个通过，原文本/公开签名/diff 检查通过。
- 单元：`MultiAgentResponseService.WebSocket.cs`、`MultiAgentResponseService.WebSocketSession.cs`、本文，共 3 个文件。
- 实现：只整理入口/会话 whitespace 和中文意图，入口保持原限额/认证/using，会话分离收发、单响应、命令及状态；不增加异常兜底或默认响应。
- 验证：446 个相关用例已通过，随后完整后端、公开入口签名、字面文本/原条件/释放边界和新增文件 diff 检查。
- 范围：C4.3 存储锁、前端及 Canonical 余项继续实施，不能据本单元或已有存储测试绿色标记总方案完成。

### C4.2h：终态故障注入观察路径迁移

- 状态：已完成，原终态故障类 12 个用例及最终全量 2723 个通过。
- 单元：`WsTerminalContractRegressionTests.cs`、本文，共 2 个文件。
- 复现：全量发现 4 个终态/资源用例失败，3 个在旧 root 状态机的 active 字段查询失败，1 个身份捕获失败导致 IO 门控未触发并达到原超时；终态/释放业务断言尚未执行。
- 实现：只让固定 .NET 10 测试捕获路径跟踪 awaited 状态机、显式会话/连接状态，读取其 Active/IdentityReservation 属性；仍对边界唯一性和属性缺失明确失败。
- 冻结：原门控、故障注入、超时、模型/终态/快照/租约断言全部保留，不新增生产钩子，不跳过或回退；随后完整原测试类及全量验证。

### 2026-12-12：MultiAgent WebSocket 会话阶段回归

- 修改：连接的活动响应/取消、终态、注入、运行/原生绑定、会话、已知 ID、身份预留、配额和序号归入显式状态。会话负责发送门、身份/终态登记、单响应执行与清理、接收/连接清理及 create/interrupt/inject 命令；入口只持有认证、原限额及 socket/stop/sendGate using，未新增 DI 或重试。
- 保持：原生生成/预热/旧代理/通用回退、单活动响应、请求模型约束、错误文本与关闭、中断、注入重量/租约、身份预留/失败不持久化登记及全部资源释放顺序保持。状态和会话只借用原依赖/资源，不复制请求/帧或扩大正文缓冲。
- 工具证据：使用临时 SDK Roslyn 工具按语法节点替换、提取原函数/分支/成员，普通字符串及插值文本核对不变；最终原 WebSocket 字面文本池及公开入口签名与 HEAD 基线一致。工具不加入仓库或库依赖。
- 测试：每次迁移后的 WebSocket/响应服务/NativeClient 104 个相关用例通过；新增 2 个拒绝中断用例确认无效 mode/未知 ID 不关闭连接或取消模型，随后有效中断正常完成；完整 MultiAgent/NativeClient 446 个通过。最终后端全量 2723 个通过，0 失败、0 跳过，`git diff --check` 通过，新增会话文件 no-index whitespace 检查无诊断。
- 全量复现与修正：首次全量发现 4 个 WsTerminal 故障用例失败，3 个尚停在旧 root 状态机 active 字段捕获，1 个身份捕获失败导致 IO 门控未触发、达到原超时。只更新测试观察路径，跟踪 awaited 状态机和显式会话/连接状态的 Active/IdentityReservation 属性；原 12 个终态类用例随后全部通过，超时、故障门控、终态/快照/租约断言不改，无生产钩子或跳过。
- 编译记录：新状态的 SnapshotReservation 和接收方法的 JsonException 缺少原命名空间，编译明确复现后补回；跨方法 KnownIds 初始化契约明确后新增分析警告消失，不加空值兜底。
- 潜在问题：新增会话/状态有少量固定对象和私有异步调用开销，未量化吞吐提升；极端多响应/注入/失败并发组合及真实客户端仍有验证缺口。C4.3 存储锁、前端、Canonical 余项和其他总范围继续实施，未标记总目标完成。
- 推荐继续测试：连续 create/未知或过期注入、中断与终态竞态、原生/旧代理/通用回退、身份/marker IO 失败、队列配额及断连排空；存储专项核对 index/session/group 锁顺序、缓存发布与损坏 manifest。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、PostgreSQL/Redis 多实例或桌面验证；保留原包/可空/xUnit 警告和既有传输时序风险。未提交、部署或修改 AGENTS.md，完整目标继续 active。

### C4.3a：Native store 缓存发布与 index 边界契约

- 状态：已完成，新增 2 个用例在原锁实现通过，迁移前相关 458 个通过。
- 单元：`NativeClientRedisTestDoubles.cs`、`NativeClientStateCacheTests.cs`、本文，共 3 个文件。
- 方案：测试替身在真实 SetAsync 边界提供门控/故障回调，固定缓存等待发生在 index 解锁后，发布失败保持错误传播但不阻塞后续会话读取。
- 冻结：不修改生产缓存/锁/回退，使用确定性门控而非 sleep，原 Redis 测试替身默认行为保持。
- 后续：引入值类型 index 租约，发布入口仍显式先取发布列表/解锁、再发布；其他 index 范围用 using 表达，不动 session/group 顺序。

### C4.3b：Native store 请求与发布 index 锁租约

- 状态：已完成，接入后 460 个相关用例及本阶段全量 2729 个通过。
- 单元：`NativeClientSessionStore.cs`、新增 `NativeClientSessionStore.Index.cs`、本文，共 3 个文件。
- 方案：值类型 IndexScope 统一异步获取/释放；Resolve/TryGet 保留原异常捕获、finally 排空发布列表并释放、随后发布/抛错；请求接收/投影/提交使用有界 using。
- 冻结：获取位置、变量初始化、发布/错误顺序、session Gate/ActivityLock/ChildModels 次序、请求引用计数和原提交 IO 不变；不引入锁缓存、幂等兜底或状态包装。
- 验证：2 个发布/index 用例接入前通过，原等待/取消/并发/缓存/重启/资源及终态回归复验；资源管理的同步/非阻塞锁下个单元独立接入。

### C4.3c：Native store 资源管理 index 锁租约

- 状态：已完成，接入后 460 个相关用例及本阶段全量 2729 个通过。
- 单元：`NativeClientSessionStore.Resources.cs`、`NativeClientSessionStore.Index.cs`、本文，共 3 个文件。
- 方案：引用释放/Dispose 保留同步等待，Cleanup/ResourceUsage 保留异步等待，定时 sweep 保留 Wait(0) 非阻塞获取；全部由同一值类型租约释放。
- 冻结：weak-reference timer、sweep/TTL、引用/组回收、资源统计、disposed 状态及缓存发布不变，未获取时不释放、不产生默认有效租约。
- 验证：资源 pinning/等待取消/重启/失败写入与定时回收用例复验，随后检查 index 直接获取/释放只剩租约实现。

### C4.3c.1：组清单未命中的磁盘恢复契约

- 状态：已完成，新增 4 个用例在原 manifest 读取上通过。
- 单元：`NativeClientSessionStoreTests.cs`、本文，共 2 个文件。
- 方案：缺失/坏 JSON/错误版本/错误 owner 清单仍恢复磁盘身份、已提交响应与可用请求租约；用标准 JSON API 修改测试清单，不用字符串替换。
- 冻结：不修复或收紧生产 manifest 行为；保持原未命中/恢复路径、owner 校验和响应记录格式。
- 后续：组清单 IO、回退和原子写职责单独归位，完整方法原文保持，失败语义通过注释说明。

### C4.3d：Native store manifest IO 与失败语义归位

- 状态：已完成，迁移后 464 个相关用例及本阶段全量 2729 个通过。
- 单元：`NativeClientSessionStore.cs`、新增 `NativeClientSessionStore.Manifest.cs`、本文，共 3 个文件。
- 方案：组清单路径、读写/原回滚、清单类型及共享原子写归入同类 partial，原方法体机械迁移与还原；主流程继续负责恢复/绑定/提交。
- 冻结：缺文件、既定 JSON/identity 验证失败仍返回 null 触发原恢复路径；其他 IO/权限异常不拓宽捕获，回滚仍保持原最佳努力边界，格式、代次、Flush/Move/临时文件清理顺序不变。
- 验证：4 个清单未命中恢复用例先通过，迁移后复验原缓存/重启/损坏身份/响应记录与资源用例；不改磁盘/缓存策略。

### C4.3e：Native store index/manifest 格式与意图

- 状态：已完成，格式后全量 2729 个通过，公开/内部签名及 diff 检查通过。
- 单元：`NativeClientSessionStore.Index.cs`、`NativeClientSessionStore.Manifest.cs`、本文，共 3 个文件。
- 实现：整理新职责 whitespace，明确 index 与发布/session/child permit 顺序及 manifest 原未命中/IO 边界；仅注释/格式，无新兜底。
- 验证：464 个相关用例已通过，随后公开/内部签名、直接锁操作归属、完整后端与 diff 检查。

### C4.3f：Native store 主流程/资源格式与门禁

- 状态：已完成，格式后全量 2729 个通过，公开/内部签名及 diff 检查通过。
- 单元：`NativeClientSessionStore.cs`、`NativeClientSessionStore.Resources.cs`、本文，共 3 个文件。
- 实现：只整理本阶段触及的主流程/资源 whitespace，保留发布异常传播和同步/非阻塞/异步差异。
- 验证：完整后端及 index 操作检查；不得据局部资源统计测试声称真实 Redis 多实例或全部前端已验收。

### 2026-12-12：Native client store index 与 manifest 阶段回归

- 修改：异步、同步、非阻塞 index 获取统一返回值类型锁租约；请求接收/投影/提交和资源路径以 using 释放，Resolve/TryGet 仍显式在 finally 排空缓存发布列表并释放，之后发布并传播原错误。session Gate、ActivityLock、ChildModels、请求引用与 group 回收顺序保持；没有新幂等或空值兜底。
- manifest 修改：组清单路径、读写/原回滚、类型和原子写移入同类 Manifest partial，原片段机械迁移可还原；既定未命中继续原磁盘身份/响应恢复，其他 IO/权限异常继续传播。临时文件、Flush/Move/清理、版本/代次和响应记录格式不变。
- 测试：新增 2 个缓存发布用例在原 index 实现通过，固定发布门控时查询可进入、发布失败后会话仍可读；新增 4 个缺失/坏 JSON/错误版本/错误 owner manifest 用例在原读取实现通过，固定磁盘身份/重放/租约恢复。迁移前 458、租约接入后 460、manifest 迁移后 464 个相关用例通过；最后后端全量 2729 个通过，0 失败、0 跳过。
- 结构证据：10 个公开/内部签名与 HEAD 基线一致，index 直接 Wait/WaitAsync/Wait(0) 只保留在 Index partial，释放由 IndexScope 负责；原方法与状态类型未更改。`git diff --check` 通过，两个新增职责文件 no-index whitespace 检查无诊断。
- 行为证据：缓存发布在 index 外，失败保持原错误传播与已落盘身份；请求等待取消、引用 pinning、子代理许可、缓存丢失/重启、group 身份和原终态/快照故障回归通过。manifest 兼容恢复与正常错误传播保持不同边界，未将坏清单自动当作新空成功会话。
- 潜在问题：租约是私有值类型，新增少量获取方法调用，不量化性能提升；双重 Dispose 不增加掩盖错误的保护，调用方只释放已获取范围一次。原最佳努力回滚和缓存容错不严格化；极端同步/定时器/等待/发布组合及多实例仍需真实环境验证。
- 推荐继续测试：index 与 session/group 活动引用交错、定时 sweep/Dispose/取消、缓存发布和原业务错误同时失败、恢复与身份冲突、原子写/清单回滚失败；前端及 Canonical 余项继续原门禁。
- 未覆盖：本阶段未重跑前端、Playwright、真实上游、PostgreSQL/Redis 多实例或桌面验证；测试 Redis 为确定性替身，不代表真实实例验收。保留原包/可空/xUnit 警告和既有传输时序风险。未提交、部署或修改 AGENTS.md，完整目标继续 active。

### F1.1a：未保存草稿确认唯一入口

- 状态：已完成，共享保护 8 个用例通过，前端原 npm run check 全部门禁通过。
- 单元：`useUnsavedChanges.ts`、`useUnsavedChanges.spec.ts`、本文，共 3 个文件。
- 方案：confirmDiscardDraft 保留原放弃文案/按钮/返回，已有注销确认接入同一函数；不新增脏状态注册表或路由守卫。
- 冻结：无草稿不提示，注销脏状态原判定/错误容忍、取消/关闭返回 false、公开导航放行、路由离开按钮不变。
- 验证：新增共享确认配置与取消/同步关闭用例，原守卫/注销/beforeunload 回归复验；随后逐页替换重复确认，不调整草稿/提交/关闭状态。

### F1.1b：Channels 四处关闭适配共用

- 状态：已完成，接入后 Channels/共享保护 102 个相关用例通过，完整门禁随阶段执行。
- 单元：`useUnsavedChanges.ts`、`ChannelsView.vue`、本文，共 3 个文件。
- 方案：删除页面重复确认函数，取消按钮继续调用同一确认别名；四处相同 before-close 使用 bindDirtyBeforeClose，页面仍负责 dirty、关闭、快照与 submitting。
- 冻结：干净时同步 close/done，脏时确认后 close/done，取消不关闭；不增加注册表、提交保护或异步代次行为，不改主要视觉/请求/草稿。
- 验证：新增绑定控制流用例作为后续独立测试单元，现有 Channels/共享保护与 E2E 未保存场景复验。

### F1.1b.1：关闭绑定控制流契约

- 状态：已完成，共享保护 12 个用例通过，新增 4 个绑定控制流用例保留。
- 单元：`useUnsavedChanges.spec.ts`、本文，共 2 个文件。
- 方案：固定干净时同步 close/done、脏时等待确认、取消不关闭及调用时读取当前 dirty；不新增去重/提交/代次策略，不修改业务实现。
- 验证：使用确认 Promise 门控和现有 happy-dom/Vue 宿主，不使用 sleep；原守卫/注销/beforeunload 和 Channels 用例继续保留。

### F1.2a：Access Keys 共享放弃确认

- 状态：已完成，完整前端门禁及 16 个 E2E 通过；该页独立草稿流程仍列为补测建议。
- 单元：`AccessKeysView.vue`、本文，共 2 个文件。
- 实现：删除页面重复确认函数和仅用于该函数的 MessageBox 引用，使用共享确认同名别名；dirty、close/done、closed 快照清理保持。
- 风险与验证：不改创建 Key 展示/草稿/权限/提示，相关组件及未保存 E2E 复验。

### F1.2b：Users 共享放弃确认

- 状态：已完成，完整前端门禁及 16 个 E2E 通过，含原用户草稿关闭/路由离开场景。
- 单元：`UsersView.vue`、本文，共 2 个文件。
- 实现：创建/重置密码关闭继续使用同一确认别名，删除页面重复 MessageBox 函数；两弹窗脏判定、提交/关闭与权限保持。
- 风险与验证：不改用户动作、登录注销或重置密码，相关组件及未保存 E2E 复验。

### F1.2c：Web Search 共享放弃确认

- 状态：已完成，完整前端门禁及 16 个 E2E 通过；该页独立草稿流程仍列为补测建议。
- 单元：`WebSearchView.vue`、本文，共 2 个文件。
- 实现：Key 抽屉取消/before-close 使用共享确认别名，删除重复函数；关闭动作仍由页面调用原 composable 清理。
- 风险与验证：不改提交中禁止关闭、Key 草稿、探活/API 或提示时机，相关组件和未保存 E2E 复验。

### F1.2d：Model Catalog 共享放弃确认

- 状态：已完成，完整前端门禁及 16 个 E2E 通过；该页独立草稿/覆盖导入组合仍列为补测建议。
- 单元：`ModelCatalogView.vue`、本文，共 2 个文件。
- 实现：模型/供应商关闭使用共享确认别名；覆盖导入确认仍保留 MessageBox 原边界，删除的仅重复放弃草稿函数。
- 风险与验证：不改导入、编辑草稿、提交和提示，相关组件及未保存 E2E 复验。

### F0.2：前端 Query 架构文档现状修正

- 状态：已完成，实际生产 useQuery 扫描仅命中 dashboard。
- 单元：`frontend/ARCHITECTURE.md`、本文，共 2 个文件。
- 实现：按 D3=A 明确渐进现状，Query 仅管理已接入模块，其余数据 composable 保持已提交快照；同一模块不建立双份事实来源。
- 冻结：不修改请求、状态、Query 配置或账号清理，不强推 Logs/Channels/目录接入；历史测试基线日期/数字仍保留原口径。
- 验证：核对实际 import/调用及数据模块，文档不作为所有前端单元已迁移证明。

### F2.4a：渠道原始列表展示归位

- 状态：已完成，7 个组件用例、前端完整门禁及 16 个 E2E 通过，桌面/移动已核验。
- 单元：新增 `ChannelRawList.vue`、`ChannelsView.vue`、本文，共 3 个文件。
- 实现：原始桌面表格与移动卡片按原模板迁移，列表只展示并发出动作；数据加载、运行时更新、选择、列可见规则和业务命令仍归父页。
- 冻结：公开内部 tableRef 给父页恢复选择，移动时仍无桌面表格引用；行 key、索引、权限、loading、空态、图片诊断限制与重置条件不变，不新增状态缓存或异常兜底。
- 样式：原始列表所需 scoped 规则随组件迁移，父页归并/其他卡片共用规则保留；先捕获两条代表渠道的桌面/移动基线，再比对迁移后截图。
- 风险与验证：重点检查跨布局/刷新选择恢复、动作参数及 scoped 样式，测试单独作为后续 2 文件单元。

### F2.4b：原始列表父子动作契约

- 状态：已完成，新增 7 个组件用例及完整前端门禁通过。
- 单元：新增 `ChannelRawList.spec.ts`、本文，共 2 个文件。
- 方案：使用真实 Element Plus 组件固定桌面选择接口和布局切换、列/权限、移动全选/单选/启停/编辑/诊断/菜单参数，以及空态与禁用状态。
- 冻结：不修改请求或父页状态，不把子组件的事件转发当作完整后端业务验证；使用 Vue flush 而非 sleep，浏览器核验另行执行。

### F2.4c：列表选择页面级回归

- 状态：已完成，专项通过，完整 E2E 16 个通过。
- 单元：`admin-smoke.spec.ts`、本文，共 2 个文件。
- 方案：拦截本地 mock 渠道列表提供聊天/图片代表数据，通过真实 label 点击、视口切换、视图切换和刷新，核验父子选择恢复与清理、窄屏 owner 列、图片批量诊断禁用。
- 冻结：测试只替换列表读响应，不改生产服务器或请求策略；保留原未保存草稿、认证和菜单回归，控制台错误断言不放宽。

### F2.5a：渠道归并列表展示归位

- 状态：已完成，6 个组件用例、前端完整门禁及 16 个 E2E 通过，桌面/移动已核验。
- 单元：新增 `ChannelGroupedList.vue`、`ChannelsView.vue`、本文，共 3 个文件。
- 实现：分组/Base URL 统计、桌面表与移动卡片按原模板迁移，动作事件对齐原始列表；父页仍负责分组计算、跨组选择合并和全局索引查找。
- 冻结：lazy tab、分组排序/key、计数、loading/空态、权限与图片诊断/健康重置条件不变；不复制数据状态，不新增异常兜底。
- 样式：归并 scoped 规则随组件迁移，父页移除两个列表已退役的专用选择器，保留模型映射等弹窗仍在使用的动作网格及共用卡片样式。
- 风险与验证：重点检查各组 selection-change 的原组数据、全局动作索引、运行时统计更新与布局；原始列表已通过页面级选择回归，新增归并契约单独实施。

### F2.5b：归并列表选择与索引契约

- 状态：已完成，新增 6 个组件用例及完整前端门禁通过。
- 单元：新增 `ChannelGroupedList.spec.ts`、本文，共 2 个文件。
- 方案：真实 Element Plus 表格固定组数据/单组选择事件；源数组与展示排序故意不同，固定桌面/移动全局索引、全选/单选/诊断、运行时统计和空态/loading。
- 冻结：不把跨组选择合并移入子组件，不新增展示缓存；数据分组算法仍由原 state 用例保护，父页页面级选择与完整 E2E 同时复验。

### 2026-12-12：共享草稿确认与渠道列表阶段回归

- 修改：共享放弃确认/关闭绑定，五个页面接入；两个类型列表组件保留原模板和 scoped 样式，父页保留事实状态与业务命令；Query 文档按渐进现状修正。未新增防御兜底、数据缓存、服务端变更或 UI 重设计。
- 测试：共享保护 12 个、新增列表组件 13 个用例；最新完整前端 110 个 Node、486 个 Vitest 通过，lint、vue-tsc、E2E 类型与 build 通过。完整浏览器 16 个通过，控制台错误断言保持。
- 核验：使用本地 mock/API 拦截的代表渠道，原始列表桌面/390px 移动前后截图已查看，移动截图哈希一致；归并桌面/移动已查看，基线捕获了标签入场动画，最终截图关闭动画后布局/内容正常，不作严格像素一致声明。
- 复现记录：lint 明确指出提取后无用导入，typecheck 指出模板参数及测试清理集合循环类型，均按编译诊断收敛；初版组件测试误认销毁引用为 undefined、点击 Fragment 而非菜单 li，E2E 初版 has 内重复带外层 scope，分别先失败后修正观察路径，业务断言未删。未发现需要修改业务规则的缺陷。
- 潜在问题：子组件新增少量 props/事件转发及 scoped 样式体积；原始与归并的移动卡片仍有呈现重复，后续仅在能减少真实复杂度时收敛，不为减少行数增加状态层。原构建依赖 PURE 注解提示保留。
- 推荐测试：多 Base URL 跨组选取、刷新/删除/运行时排序后选择、连续布局切换；Access Keys/Web Search/Model Catalog 各种脏草稿、提交中关闭、覆盖导入组合；窄屏长名称/URL及大量渠道。
- 未覆盖：本轮未重新运行后端（生产改动限前端），真实上游/数据库、真实桌面壳与多实例未验收；其他前端单元和 Canonical/SSE 余项仍待实施，完整目标保持 active。未提交、部署或修改 AGENTS.md。

### F2.6a：渠道列定义与可见规则

- 状态：已完成，4 个纯规则用例及完整前端门禁通过。
- 单元：新增 `channelColumns.ts`、`channelColumns.spec.ts`、本文，共 3 个文件。
- 方案：保留原定义/默认顺序/存储键，以纯函数表达未勾选隐藏、窄桌面暂时隐藏所属用户；父页尚未接入。
- 冻结：权限仍由列选项过滤与桌面模板共同决定，未知 key 继续原 includes 语义，不新增清理/重排/旧配置修复；4 个用例固定字段、标签、默认与宽度恢复。

### F2.6b：渠道列持久化生命周期归位

- 状态：已完成，13 个持久化用例、完整前端门禁及 16 个 E2E 通过，浏览器列操作已核验。
- 单元：新增 `useChannelColumns.ts`、`ChannelsView.vue`、本文，共 3 个文件。
- 实现：原读取、深 watch 写入、权限选项过滤与恢复默认归入页面级 composable，父页使用同名 ref/方法绑定模板。
- 冻结：同一 localStorage key，合法数组原样使用（含空数组/未知项），非数组/坏 JSON/读取异常仍按原默认列，不新增校验或修复；原写入失败继续只影响持久化，不改变当页选择。中文注释说明既有容错，并非新增防御代码。
- 风险与验证：重点检查状态隔离、权限/宽度变化不写入、恢复默认及存储不可用；后续独立测试单元和原页面级选择/owner 列回归。

### F2.6c：列设置持久化兼容契约

- 状态：已完成，13 个用例通过，随后完整前端 511 个 Vitest 用例通过。
- 单元：新增 `useChannelColumns.spec.ts`、本文，共 2 个文件。
- 方案：固定原默认/空数组/未知项与坏 JSON/非数组、读写失败、初始化不写、深 watch/恢复默认、权限/宽度不写及 scope 释放；使用真实本地 Storage 和 Vue effectScope。
- 冻结：测试兼容边界，不借异常用例收紧生产输入或增加兜底；页面级 owner 列与选择恢复继续原 E2E，真实浏览器持久化操作另核验。

### F2.7a：渠道选择事实与组内合并

- 状态：已完成，8 个用例及接入后完整前端门禁通过。
- 单元：新增 `useChannelSelection.ts`、`useChannelSelection.spec.ts`、本文，共 3 个文件。
- 实现：原选择 ref/ID 派生、移动全选/单选、桌面替换、跨组合并及按 ID 重新关联当前数据归位，8 个用例固定顺序、对象引用、空组和原无 ID 行为。
- 冻结：不新增自动清空/布局 watch/存储、选择注册表或异常兜底，原 Array.isArray 与无 ID 无操作保留；父页仍负责刷新/视图/删除时机和桌面表格恢复。
- 风险与验证：列表回调发生在列表方法执行时，接入须保持先建立状态再触发加载；布局与页面级选择 E2E 保留。

### F2.7b：渠道页面选择状态接入

- 状态：已完成，完整前端门禁与 16 个 E2E 通过。
- 单元：`ChannelsView.vue`、本文，共 2 个文件。
- 实现：页面绑定同名选择 ref/函数，删除原重复实现；列表变更回调延迟读取已建立的选择状态，setup 不执行列表请求。
- 冻结：刷新/视图切换/删除仍在原位置清理，移动转桌面的 nextTick/clear/toggle 顺序保持，图片批量诊断条件仍由页面计算；不新增布局副作用或自动选择。
- 风险与验证：回调初始化和父页的 ref 操作是关键契约，8 个纯状态用例、列表 13 个组件用例及页面级恢复用例共同复验。

### 2026-12-12：渠道列与选择状态阶段回归

- 修改：列定义与窄桌面可见规则归入 state，持久化/权限/恢复默认归入 composable；单选/全选/组内合并/数据重新关联归入选择 composable。页面加载、运行时、清理时机、图片批量诊断与桌面恢复顺序不变，未建立第二份渠道数据或额外选择缓存。
- 测试：列 4 个纯规则 + 13 个持久化用例、选择 8 个用例通过；最新完整前端 110 个 Node、511 个 Vitest 通过，lint、两个类型检查和 build 通过；完整 E2E 16 个通过，原页面级选择/owner 列/草稿/认证断言保持。
- 浏览器：真实点击取消优先级列、检查存储、刷新后仍隐藏、恢复默认后重新显示通过；320/390/768/900/1440px 页面无横向溢出，320 与 1440px 最终截图已捕获，320px 已人工检查。检查基于本地 mock，不是线上数据验证。
- 差异：已跟踪文件 `git diff --check` 通过，本轮 10 个新增前端文件与本文的 no-index whitespace 检查无诊断；文档最终检查标题只保留一处，不触及其他既有工作树变更。
- 复现与修正：完整门禁首次发现读取失败 spy 泄漏到下个用例；happy-dom localStorage Proxy 实例 spy 的恢复不是预期原型行为，先保留失败证据，再将测试 spy 放到 Storage.prototype，原 17 个列用例和完整门禁通过。只修测试隔离，未增加生产重试、存储修复或错误吞噬。
- 潜在问题：旧存储数组中的未知/非字符串项继续保持原读取语义，列设置不跨标签同步；跨组选择传入数组仍按原事件契约使用，不校验或自动修复。页面仍有编辑/诊断/定价生命周期热点，后续继续按所有权拆分。
- 推荐测试：多组取消与重复选择、运行时重新排序/删除/启停后对象关联、连续布局切换；浏览器存储配额/权限受限、空列设置、切换账号与长 URL/名称、大列表滚动。
- 未覆盖：真实桌面壳、浏览器多标签同步、极大渠道列表与线上后端未验收；本阶段不重跑无生产改动的后端。总方案其余前端与 Canonical/SSE 核验未完成，目标保持 active，未提交、部署或修改 AGENTS.md。

### F2.2a.0：诊断详情类型契约

- 状态：已完成，相关 10 个用例与完整前端门禁通过。
- 单元：`channelDiagnostics.ts`、`channelDiagnostics.spec.ts`、本文，共 3 个文件。
- 实现：详情判断声明为结果类型谓词，原函数体不变；补 3 个用例固定无结果/无详情、空详情对象、只有原始事件的原显示条件。
- 冻结：不新增空值判断或改变详情可见性，服务端、结果状态机和 SSE 生命周期不变；为类型模板提供原真值所保证的非空事实。

### F2.2a：单项诊断展示边界

- 状态：已完成，7 个组件用例、完整前端门禁及 26 个 E2E 通过，桌面/移动已核验。
- 单元：新增 `ChannelTestDialog.vue`、`ChannelsView.vue`、本文，共 3 个文件。
- 实现：原诊断摘要、表单、结果、详情和 footer 按原模板迁移；输入通过字段事件写回父页原 form，建议筛选使用原纯函数。无独立草稿或请求状态。
- 冻结：visible 模型、关闭按钮与 closed 事件仍调用父页原取消方法，点击遮罩/ESC 的取消阶段不提前；原全局诊断样式和移动弹窗样式保留，测试请求、结果代次和错误文案不变。
- 风险与验证：重点检查字段事件、详情条件、开始/关闭事件及移动全屏；已捕获诊断桌面/移动基线，组件测试独立作为 2 文件单元，页面级 SSE 回归后续补充。

### F2.2a.1：单项诊断组件契约

- 状态：已完成，7 个组件用例及完整前端门禁通过。
- 单元：新增 `ChannelTestDialog.spec.ts`、本文，共 2 个文件。
- 方案：真实 Element Plus 组件固定摘要/全屏、字段不修改入参、模型建议、测试/关闭/visible/closed 分离、无结果与结果/详情原文。
- 冻结：不把组件动作转发当作 SSE 取消验证，父页请求载荷/取消由后续页面级用例保护；使用 Vue flush，不增加 sleep 或生产钩子。

### F2.2a.2：单项诊断页面级 SSE 回归

- 状态：已完成，4 个浏览器专项及完整 26 个 E2E 通过。
- 单元：新增 `channel-diagnostics.spec.ts`、本文，共 2 个文件。
- 方案：模拟既有诊断命名事件，真实填写模型/提示词并断言原 POST 载荷、成功详情和移动错误原文；以响应门控固定 footer/header 关闭后实际请求 ERR_ABORTED，重开无旧结果。
- 冻结：测试只拦截本地列表/诊断响应，无生产钩子、延迟 sleep 或业务错误改写；保持原 closed 阶段取消，控制台错误断言不放宽。

### F2.2b：批量诊断展示边界

- 状态：已完成，8 个组件用例、完整前端门禁及 26 个 E2E 通过，桌面/移动已核验。
- 单元：新增 `ChannelBulkTestDialog.vue`、`ChannelsView.vue`、本文，共 3 个文件。
- 实现：原批量表单/汇总、桌面表/移动卡片及 footer 按原模板迁移；form patch/行模型事件写回父页原对象，动作直接绑定原 bulk composable，删除 3 个纯透传包装。
- 冻结：原并发 worker、运行/取消/close、before-close 先取消再 done、运行中禁止遮罩关闭、行 key 和选择模型条件保持；无新草稿/worker/状态副本，数字清空继续原输入事件语义。
- 样式与风险：批量卡片 scoped 规则随组件迁移，全局诊断/移动弹窗规则保留；重点验证运行中按钮与关闭策略、行对象和字段回写、双形态输出。已捕获桌面/移动基线。

### F2.2b.1：批量诊断组件契约

- 状态：已完成，8 个组件用例及完整前端门禁通过。
- 单元：新增 `ChannelBulkTestDialog.spec.ts`、本文，共 2 个文件。
- 方案：真实 Element Plus 固定桌面/移动、form patch/数值清空、原行模型事件、运行中遮罩和父页 before-close、动作及结果/汇总/空态。
- 冻结：不复制 worker 或补默认值，组件不修改传入 form/row；页面实际取消与并发由原 composable 和后续浏览器用例保护。

### F2.2b.2：批量诊断页面级请求与取消

- 状态：已完成，4 个浏览器专项及完整 26 个 E2E 通过。
- 单元：`channel-diagnostics.spec.ts`、本文，共 2 个文件。
- 方案：真实编辑提示词、数字和行模型并断言原 POST，切换移动仍展示同一成功结果；门控在途响应，固定运行中遮罩不关闭，取消测试保持弹窗、footer/header 关闭隐藏并实际 ERR_ABORTED，重开无旧结果。
- 冻结：不扩大生产 API、worker/取消/可见性边界，不新增 sleep；原并发与失败组合仍由既有 composable 用例保护，控制台错误断言保留。

### F2.2c：真实 SSE 正文读取取消

- 状态：已完成，2 个浏览器用例、完整前端门禁及 26 个 E2E 通过。
- 单元：`channel-diagnostics.spec.ts`、本文，共 2 个文件。
- 方案：临时本地 HTTP server 发送首段 SSE 后保持响应不结束，浏览器显示流中输出后触发单项关闭/批量取消，用服务端 response close 证明实际断开，finally 关闭所有连接与服务器。
- 冻结：不修改开发 mock/server 或生产 SSE，不用 sleep，不把响应前 AbortSignal 测试替代已开始读取正文的验证；仍保留原请求/关闭门控和结果断言。

### 2026-12-12：渠道诊断展示阶段回归

- 修改：单项/批量原模板归入类型 Dialog，单项字段、批量 form patch 和行模型事件写回父页原对象。展示不持有请求、worker 或新草稿，原代次/取消/资源释放保持；批量 3 个纯透传包装删除，按钮直接使用原 composable。详情判断只改类型谓词签名，函数体不变。中文注释说明事实与生命周期归属。
- 行为：原成功/错误/详情/原始事件文案、模型建议、数字清空、运行中遮罩禁用、取消保持弹窗和 footer/header 关闭保持。单项关闭按钮先取消，遮罩/ESC/标题关闭仍在原 closed 阶段取消；批量 before-close 仍先取消再 done。未新增兜底或默认值，不重设计 UI。
- 测试：新增 3 个详情规则、15 个组件用例；最终完整前端 110 个 Node、529 个 Vitest 全部通过，lint、两个类型检查及 build 通过。完整浏览器 26 个全部通过，含新增诊断 10 个和原认证/草稿/列表回归，控制台错误断言保留。
- SSE 证据：5 个响应前取消入口固定实际请求 ERR_ABORTED 与重开无旧结果；批量运行中遮罩保持打开。另 2 个临时 Node HTTP 流先发送正文增量，浏览器显示文本后单项关闭/批量取消触发服务端 response close，证明已开始读取正文时实际断开；finally 释放连接与服务器。仅本地传输，不据此声称真实上游会终止计费。
- 视觉：单项/批量桌面与 390px 移动截图迁移前后均已查看，摘要、输入、表格/卡片、footer 与全屏布局保持，无重叠；手工浏览器 console error 为 0。hover/focus 和动画取样不同，不声称所有截图严格像素一致。
- 差异：已跟踪文件 `git diff --check` 通过，当前 15 个新增前端文件与本文的 no-index whitespace 检查无诊断；未触及其他后端或用户既有工作树变更。
- 复现记录：单项测试定位了 autocomplete 包装与 textarea 子输入、原始事件重复包含 JSON 的严格匹配；批量测试的 Teleport 替身导致 ElSelect 递归更新，真实浏览器正常，移除替身后原 8 个用例通过。批量 E2E 原定位误选隐藏定价遮罩、并误认为 select input 是 combobox 子元素，按失败快照修正定位；未改生产控件/取消逻辑或削弱断言。
- 潜在问题：组件新增少量事件/props 与 scoped CSS，未量化吞吐或渲染提升；诊断资源仍由原父页与 composable 管理，不引入额外生命周期层。真实上游中止、极端并发/海量行/慢网络与复杂事件交错仍需环境验证，既有构建依赖 PURE 注解提示保留。
- 推荐测试：连续切换诊断对象、并发多行取消/重试、部分成功和失败交错、原始事件大正文与长模型名、数字输入清空、ESC 与卸载取消、多个弹窗连续切换。编辑抽屉、定价、Logs、Catalog 与 Canonical/SSE 余项继续按原方案推进。
- 未覆盖：本轮未重跑无生产改动的后端，真实上游/数据库/桌面壳/多实例未验收；临时 HTTP server 不替代线上 SSE 与计费验证。总目标保持 active，未提交、部署或修改 AGENTS.md。

### F2.1a：渠道编辑抽屉展示归位

- 状态：已完成，8 个组件用例、完整前端门禁与 36 个 E2E 通过，桌面/移动首尾已核验。
- 单元：新增 `ChannelEditorDrawer.vue`、`ChannelsView.vue`、本文，共 3 个文件。
- 所有权：抽屉借用原响应式 draft/compat 编辑，headers 和 visible 为模型绑定；父页仍创建草稿、维护快照/dirty、校验/API/提示、确认与关闭、模型发现和批量编辑，保持现有共享模型表单模式，不复制草稿或引入第二事实来源。
- 实现：原字段/模型映射/兼容规则/footer 按模板迁移，类型切换/发现/批量/取消/保存发出动作；思考历史提示属于纯展示，随组件归位。
- 冻结：原字段与输入条件、模型映射 push/splice、类型切换时序和 before-close 不变；无提交中新增关闭保护、存储、默认值或异常兜底。
- 样式与风险：抽屉移动全局规则及模型映射 scoped 规则随组件迁移，其他弹窗使用的空态保留；先捕获桌面/移动首尾基线，再核验字段回写、dirty、类型契约和保存载荷。

### F2.1b：编辑抽屉借用草稿与动作契约

- 状态：已完成，8 个组件用例及完整前端门禁通过。
- 单元：新增 `ChannelEditorDrawer.spec.ts`、本文，共 2 个文件。
- 方案：真实 Element Plus 固定标题/尺寸/before-close、原对象编辑、类型写回后父页契约、双形态映射增删、headers 模型、数字清空、提示条件与四个命令。
- 冻结：不使用 Teleport 替身，不将组件事件断言替代页面 dirty/保存/API 验证；父页所有权、原输入默认/校验与关闭策略不改。

### F2.1c：编辑抽屉页面级行为

- 状态：已完成，6 个浏览器专项及完整 36 个 E2E 通过。
- 单元：新增 `channel-editor.spec.ts`、本文，共 2 个文件。
- 方案：本地渠道读写夹具记录真实 POST/PUT，固定新建/编辑身份与载荷/刷新、headers/映射/compat、图片移动契约、打开未改与 dirty 取消/路由/X、请求头错误不写入及修正、发现/批量映射读取与写回未保存草稿。
- 冻结：不修改生产 API/校验/默认值/关闭策略，不新增 sleep 或生产钩子；模拟列表提交后返回当前事实，控制台错误断言保留。

### F2.3a：渠道模型定价列表展示

- 状态：已完成，6 个组件用例、完整前端门禁与 36 个 E2E 通过，桌面/移动已核验。
- 单元：新增 `ChannelPricingDialog.vue`、`ChannelsView.vue`、本文，共 3 个文件。
- 实现：原桌面表/移动模型卡片、价格/上下文/Catalog 来源、恢复确认与 footer 迁移；编辑/恢复/刷新发出动作，关闭仍更新同一 visible，父页原 watch 负责取消。
- 冻结：使用原 effective/格式函数、行 key、继承/覆盖与 override ID 条件、loading 和空态，不引入模型副本或新的定价状态；原定价 composable 与共享模型编辑器不变。
- 样式与风险：私有模型卡片/动作网格 scoped 规则随组件迁移，发现模型空态与公共移动 Dialog 规则保留；桌面/移动基线已捕获，重点验证事件对象、关闭取消与继承/覆盖显示。

### F2.3b：渠道模型定价编辑展示

- 状态：已完成，3 个组件用例、完整前端门禁与 36 个 E2E 通过，桌面/移动已核验。
- 单元：新增 `ChannelPricingEditorDialog.vue`、`ChannelsView.vue`、本文，共 3 个文件。
- 实现：原共享 ModelEditorForm 和 footer 迁移，借用同一 draft/providers、Catalog/visible 模型；取消和保存发出动作，父页继续使用原 dirty/确认/before-close/API/提示。
- 冻结：append-to-body、宽度/全屏/class 和 ModelEditorForm 的 channel 模式保持，不复制 pricing/峰谷草稿，不改变表单 timer、挂载/关闭或存储时序。
- 风险与验证：共享模型编辑器仍是既有 JS 模块，草稿类型复用其工厂 ReturnType，不重定义跨模块模型；重点验证 Catalog、dirty 关闭、覆盖提交和恢复后的重新加载。

### F2.3c：定价展示与共享编辑器契约

- 状态：已完成，9 个组件用例及完整前端门禁通过。
- 单元：新增 `ChannelPricingDialog.spec.ts`、`ChannelPricingEditorDialog.spec.ts`、本文，共 3 个文件。
- 方案：列表固定行 key、继承/覆盖/Catalog/上下文/峰谷、恢复事件和 loading/新 props/空态；编辑器固定同一草稿/供应商/channel、尺寸/append-to-body/before-close、Catalog 原文及命令。
- 冻结：真实 Element Plus 与 ModelEditorForm，无 Teleport 替身；不复制价格或修改共享表单逻辑，页面级保存/dirty/恢复由后续用例保护。

### F2.3d：定价覆盖、恢复与关闭回归

- 状态：已完成，4 个浏览器专项及完整 36 个 E2E 通过。
- 单元：新增 `channel-pricing.spec.ts`、本文，共 2 个文件。
- 方案：本地模型信息夹具固定继承/覆盖双布局、恢复 DELETE 与重新加载、PUT 覆盖时模型关系/Catalog/峰谷保持、打开未改/非法 Catalog/dirty 关闭、关闭列表实际中止刷新并可重开。
- 冻结：不更改共享 ModelEditorForm、定价 API 或峰谷算法；真实 UI 输入与请求门控，不新增 sleep/生产钩子，控制台错误断言保留。

### 2026-12-12：渠道编辑与定价展示阶段回归

- 修改：渠道编辑抽屉、定价列表和定价编辑分别成为类型组件，模板/私有 scoped 样式与抽屉移动规则归位；抽屉借用原 draft/compat，headers 模型绑定，定价借用原 draft/providers/Catalog，未建立第二草稿或缓存。所有校验、快照/dirty、请求、确认、取消和提示仍在原页面/composable，共享 ModelEditorForm 与峰谷逻辑不变。
- 编辑证据：8 个组件用例固定原对象编辑、类型写回与图片契约、模型增删、headers/数字输入、提示及动作；6 个页面用例固定新建 POST 和编辑 PUT/身份/刷新、请求头/compat/映射、未改不脏与 dirty 取消/路由/X、错误不写入、移动图片方言、发现/批量映射写回未保存草稿。
- 定价证据：9 个组件用例固定继承/覆盖/Catalog/上下文/峰谷、恢复条件与原行事件、原 key/尺寸/loading、共享编辑器对象和挂载/关闭绑定；4 个页面用例固定恢复 DELETE/重载、覆盖 PUT 时模型关系/Catalog/峰谷 days/time_zone/价格保留、非法 Catalog 不写入、dirty 确认，以及关闭列表实际中止在途刷新后重开。
- 最终回归：完整前端 110 个 Node、546 个 Vitest 全部通过，lint、两个类型检查与 build 通过；完整浏览器 36 个通过，含原诊断/SSE/认证/草稿/列表回归。测试数据与 API 为本地夹具，不作为真实后端集成验收。
- 视觉：编辑抽屉桌面/390px 移动首尾前后截图已查看，移动首屏哈希一致；定价列表与模型编辑桌面/移动前后截图已查看，输入、继承/覆盖、模型卡片、footer 与全屏保持，无重叠。背景选择、hover/focus 和动画采样不同，不作所有截图严格像素一致声明。
- 差异与运行：`git diff --check` 通过，当前 23 个新增前端文件与本文的 no-index whitespace 检查无诊断；定价桌面最终截图在编辑弹窗完全关闭后重采样并查看，手工浏览器 console error 为 0。本地 Vite/mock 环境继续可用。
- 复现与修正：编辑 E2E 发现确认框退场旧 DOM、非过滤 select 输入被显示标签覆盖，以及发现默认全选被再次点击取消，依据原流程修正可见定位和操作。定价 E2E 的同名侧栏/渠道菜单导致误导航，限定渠道下拉；峰谷夹具错误使用 weekdays，原 normalize 明确接受 days，修正夹具并继续固定 days 保留。无生产 bug 修复、兜底或断言弱化。
- 潜在问题：新组件有少量 props/事件及 CSS 体积，未量化渲染收益；借用可变草稿沿既有表单模式，F2.8 仍需明确集中生命周期，F2.9 View 仍是 JS。共享模型编辑器的 timer 与原关闭后挂载策略保持，没有顺手调整资源策略。
- 推荐测试：连续新建/编辑/复制/保存失败再试、导入后编辑、模型发现取消/重试与多模型、大量定价行/长名称、多窗口与 tiered 峰谷组合、编辑/定价弹窗交错和路由离开；后续编辑生命周期迁移须复验相同门禁。
- 未覆盖：真实上游、真实数据库与桌面壳、多实例/复杂计价和极端并发尚未验收；本轮未重跑无生产改动的后端。剩余 Channels 状态/TS、Logs、Catalog/toast 和 Canonical/SSE 余项继续实施，总目标保持 active，未提交、部署或修改 AGENTS.md。

### F2.8a.0：默认草稿输入类型契约

- 状态：已完成，相关 15 个用例及完整前端门禁通过。
- 单元：`channelDraft.ts`、`channelDraft.spec.ts`、本文，共 3 个文件。
- 实现：toChannelDraft 参数类型明确允许原 ChannelDraft 工厂结果，原函数体不变；补默认值/优先级原样转换用例，避免状态迁移为了类型新增复制或运行时检查。
- 冻结：仍按原字段读取与归一化，API 请求、扩展处理和业务错误不变，不增加防御兜底或默认修复。

### F2.8a：渠道编辑生命周期与保存事实

- 状态：已完成，新增 14 个用例与接入后完整前端门禁通过。
- 单元：新增 `useChannelEditor.ts`、`useChannelEditor.spec.ts`、本文，共 3 个文件。
- 所有权：编辑状态持有唯一草稿/compat/headers、索引、快照/dirty、打开/关闭/复制与保存构建；persist 使用原渠道列表 API。页面仍先校验提示，成功关闭后提示并刷新；发现模型与诊断取消作用域保持原层。
- 冻结：原默认优先级/归一化后快照、关闭时重建快照、脏确认、before-close 同步/异步差异、JSON 复制 ID 与 POST/PUT/失败不关闭保持；不增加可见性 dirty 门控、提交锁或异步代次保护。
- 验证：14 个用例固定状态/对象/输入、原保存顺序/错误传播/重试、关闭和复制，使用 Promise 门控与原确认函数，不新增 sleep 或生产钩子。

### F2.8b：渠道页面编辑状态接入

- 状态：已完成，10 个编辑/定价专项与完整 36 个 E2E 通过，前端完整门禁通过。
- 单元：`ChannelsView.vue`、本文，共 2 个文件。
- 实现：页面使用同名编辑 ref/动作别名，删除原重复草稿/快照/打开/关闭/类型/复制实现；保存入口仍在 try 外先校验，try 内等待原持久化/关闭，然后提示并刷新。
- 冻结：未保存组合仍读取同一 dirty，抽屉/模型发现仍借用同一草稿；列表 API/加载和发现/诊断取消作用域不动，不新增状态副本或关闭策略。
- 风险与验证：多一个私有异步调用边界，不量化性能收益；29 个相关状态用例已通过，原新建/编辑/dirty/图片/发现/定价 E2E 及完整前端继续复验。

### F2.9a：Channels View 类型迁移

- 状态：已完成，类型检查与完整前端门禁通过，原 36 个 E2E 通过。
- 单元：`ChannelsView.vue`、本文，共 2 个文件；共享契约确需调整时另拆不超过 3 文件的单元。
- 方案：开启 lang=ts，明确组件/table 引用、渠道/发现模型与输入事件、回调及原错误字段；保持原业务分支、格式、API 和关闭/取消策略，不为类型通过新增兜底或错误转换。
- 风险与验证：JS 模型编辑工厂的动态字段与 Element Plus 宽泛事件类型须按实际事实处理；原 36 个浏览器及编辑/选择/诊断/定价状态门禁复验，未完成前不标记 View TS 完成。

### F2.9b：定价草稿动态关系字段声明

- 状态：已完成，新增关系字段用例及完整前端门禁通过。
- 单元：`useChannelPricing.ts`、`useChannelPricing.spec.ts`、本文，共 3 个文件。
- 实现：在原模型工厂 ReturnType 上声明可选 request_model/upstream_model，reactive 使用该类型；新增用例固定初始化缺失、打开后填入与快照不脏。
- 冻结：没有给缺失字段补空值，没有改工厂/JSON/快照/价格或保存流程；仅明确原运行时事实，避免 View 用断言掩盖字段契约。

### F2.9c：渠道开关值类型与严格启用语义

- 状态：已完成，新增 4 个严格 true 用例及完整前端门禁通过。
- 单元：`useChannelList.ts`、`useChannelList.spec.ts`、本文，共 3 个文件。
- 实现：启停入口参数声明为原 Switch 事件值集合 string/number/boolean，方法体不变；4 个用例固定仅严格 true 启用，其他值仍写入 false 并单条刷新。
- 冻结：不做 Boolean/String 转换、不增加校验或默认值；原乐观排序、失败回滚、保存键与服务端刷新保持。消除 View 与事件类型不一致而不改变运行时输入解释。

### 2026-12-12：编辑生命周期与 View TS 阶段回归

- 修改：useChannelEditor 集中唯一草稿/compat/headers、索引/快照/dirty、打开/关闭/确认/before-close、复制和保存构建。persist 借用原 channelList.saveChannel，页面仍先校验提示、等待成功关闭，再提示和刷新；原保存失败与模型发现/诊断取消作用域不变。没有通用弹窗框架或第二状态。
- 类型：View 明确原渠道/模型映射、表格/组件引用、发现模型行、事件/回调与快照，移动选择改为同参数的直接事件调用。catch 仅声明原 API/parser 的 Error.message 字段读取，保留原导入错误 fallback，不引入转换或新增捕获。默认草稿允许原工厂类型；定价关系字段可选、开关输入为 string/number/boolean，全部方法体与值解释保持。
- 测试：新增 14 个编辑状态、1 个默认草稿、1 个动态定价字段、4 个严格 true 用例；4 组相关 52 个通过。编辑持久化 Promise 门控固定成功才关闭、错误原样传播、失败可重试、确认顺序与 JSON 复制；原 10 个编辑/定价 E2E 先通过，最后完整 36 个 E2E 通过。
- 最终门禁：串行完整前端 lint、两个类型检查、110 个 Node、566 个 Vitest 及 build 全部通过。首次与浏览器同时运行时真实模型编辑器一个旧用例触及原 5 秒超时；单独原 3 个与串行全量随后通过，未改超时、断言、生产逻辑或测试替身。
- 编译复现：首次 TS 诊断集中在空 ref 的 never、回调参数、unknown catch 与 JS 动态字段，按实际契约修正。确认 mock 使用库声明导致 Action/输入数据交叉类型错误，测试改为自身的完成/拒绝契约并模拟原确认动作，不依赖不可满足的返回类型；生产确认函数不动。
- 视觉与操作：1440px 桌面和 390px 移动编辑首尾截图已捕获并查看，未发现重叠/页面横向溢出；真实点击取消并放弃草稿后关闭正常。没有修改视觉/文本或输入默认值。
- 差异：`git diff --check` 通过，当前 25 个新增前端文件与本文的 no-index whitespace 检查无诊断，手工浏览器 console error 为 0。本地 Vite/mock 继续可用，未触及其他既有工作树变更。
- 潜在问题：增加少量私有异步调用边界，不量化性能收益；原关闭后继续改草稿仍可变脏、提交/确认与重新打开交错的保护策略不新增，保持 D6 冻结。Model Catalog 工厂仍是 JS，View TS 不代表所有共享字段已全面类型化。重型 UI 测试在资源竞争时有超时风险，优先分开执行门禁而非改业务或断言。
- 推荐测试：保存失败与重试/复制、确认与重开交错、卸载期间保存、发现模型与批量映射的晚到结果、非布尔开关值、定价关系缺失与额外模型元数据；下一步收敛剩余发现/批量状态与展示并复验同门禁。
- 未覆盖：本轮未重跑无生产改动的后端；真实上游、数据库、桌面壳、多实例/极端并发仍未验收。1327 行 View 仍有编排热点，不能宣布 Channels 或全部前端已完成；Logs、Catalog/toast、Canonical/SSE 余项继续实施，总目标保持 active，未提交、部署或修改 AGENTS.md。

### F2.8c：保存前模型发现状态

- 状态：已完成，12 个状态用例、完整前端静态/单元门禁及原页面模型发现回归通过。
- 单元：新增 `useChannelModelDiscovery.ts`、`useChannelModelDiscovery.spec.ts`、本文，共 3 个文件。
- 实现：借用原 draft/compat/headers 与表格选择接口，持有原请求 scope/代次、结果/选择、默认选择和映射写回；页面提供 empty/error/added 提示回调，保留原提示与 loading/关闭时机。
- 冻结：重复请求/卸载取消与代次判断、原模型/上游存在判定、桌面/移动选择及 JSON 构建不变；隐藏弹窗不额外取消、dispose 不额外重置 UI，不合并编辑/诊断取消作用域。
- 验证：12 个用例固定保存前载荷、默认选择、空/错/取消/迟到、写回对象和回调顺序；Promise 门控，无新增 sleep、状态兜底或生产钩子。

### F2.8d：模型发现页面接入

- 状态：已完成，实际页面已接入同一发现状态，类型检查及原页面发现/编辑/路由回归通过。
- 单元：`ChannelsView.vue`、本文，共 2 个文件。
- 实现：页面组合发现状态并提供原提示回调，删除重复请求/结果/选择/写回方法；表格 ref 与只读可选条件仍在原展示，编辑草稿不复制。
- 冻结：onBeforeUnmount 仍在 runtime/list 释放后调用原 abort→代次失效；关闭、添加、空/错提示与 loading 顺序保持，不增加弹窗隐藏取消或自动状态重置。
- 验证：12 个状态用例已通过，原默认全选/映射写回与编辑/路由回归复验；随后独立提取发现 Dialog 并保留表格控制接口。

### F2.8e：批量模型映射文本状态

- 状态：已完成，9 个状态用例及完整前端门禁通过，页面已接入。
- 单元：新增 `useChannelModelMapping.ts`、`useChannelModelMapping.spec.ts`、本文，共 3 个文件。
- 实现：持有原文本/打开时快照/dirty 与关闭，借用原编辑草稿，按首个逗号解析；错误行通过页面回调在原位置提示，应用后替换整个模型数组并关闭，返回原计数供页面成功提示。
- 冻结：预填不脏、空上游回落、错误/空行跳过、无有效行仍清空、回调错误传播和确认/before-close 时序不变；不换 CSV 解析器、不增加默认或拒绝条件。
- 验证：9 个用例固定文本语法、引用替换、警告顺序、关闭/重开和原编辑 dirty 联动；无新增 sleep/保护策略。

### F2.8f：批量映射页面接入

- 状态：已完成，类型检查及原发现/批量文本写回页面回归通过。
- 单元：`ChannelsView.vue`、本文，共 2 个文件。
- 实现：页面组合原文本、dirty、打开/取消/before-close，提供原错误行提示回调；应用入口等待同步解析/替换/关闭后，发出原计数成功提示。
- 冻结：原语法/跳过/数组替换和根编辑 dirty 保持，不新增校验/默认值；9 个状态用例已通过，原模型发现和批量映射页面用例继续复验。

### F2.1d：发现模型展示与表格接口

- 状态：已完成，6 个组件契约、发现写回与跨布局默认选择回归通过，当前桌面/移动截图已查看。
- 单元：新增 `ChannelDiscoverModelsDialog.vue`、`ChannelsView.vue`、本文，共 3 个文件。
- 实现：原桌面表/移动列表和 footer 迁移，行/选择/添加事件仍由发现状态处理，visible 保持同一模型；暴露原 tableRef 供默认全选与布局恢复，不持有请求状态。
- 冻结：行 key、已存在禁选、空态/尺寸/全屏与隐藏策略保持，scoped 发现样式随组件归位；原公共移动 Dialog 样式暂保留页面，桌面/移动基线已捕获。
- 风险与验证：重点核验 nextTick 后表格可用、桌面默认选择和移动选择一致性；不新增重试/延迟或额外选择缓存。

### F2.1e：批量模型映射展示

- 状态：已完成，3 个组件契约、原文本写回与跨布局预填回归通过，当前桌面/移动截图已查看。
- 单元：新增 `ChannelModelMappingDialog.vue`、`ChannelsView.vue`、本文，共 3 个文件。
- 实现：原 textarea/footer 迁移，text/visible 模型绑定同一状态，取消/应用命令及 before-close 保持原入口。
- 冻结：标题、提示文本、rows/尺寸/全屏和确认逻辑不变，不复制文本或额外解析；桌面/移动基线已捕获，公共移动样式暂保留原页。

### F2.1f：发现与映射展示契约

- 状态：已完成，6 个发现与 3 个映射组件用例、21 个状态用例和原页面回归通过，完整前端门禁通过。
- 单元：新增 `ChannelDiscoverModelsDialog.spec.ts`、`ChannelModelMappingDialog.spec.ts`、本文，共 3 个文件。
- 方案：真实 Element Plus 固定 tableRef/选择、存在禁选、移动状态/尺寸/空态、添加与 visible；映射固定文本原文、尺寸/before-close、取消与应用命令。
- 冻结：不使用 Teleport 替身，不以事件转发替代请求与写回回归；状态 21 个用例及原编辑 E2E 保留。

### F2.1g：批量渠道编辑展示

- 状态：已完成，4 个组件契约及 2 个页面回归通过，当前桌面/移动尺寸、字段与 footer 截图已查看。
- 单元：新增 `ChannelBulkEditDialog.vue`、`ChannelsView.vue`、本文，共 3 个文件。
- 实现：原字段勾选、公共值草稿、告知/提交/footer 和私有 scoped 样式迁移，借用原 fields/draft；取消/应用与 before-close 仍交给页面/列表状态。
- 冻结：图片禁用重试、字段未勾选禁用、数字约束、尺寸/全屏、loading 和脏关闭不变；不增加批量状态层或接口条件。桌面/移动基线已捕获。

### F2.1h：批量渠道编辑组件契约

- 状态：已完成，4 个组件契约用例及完整前端门禁通过，原 2 个批量编辑浏览器用例通过。
- 单元：新增 `ChannelBulkEditDialog.spec.ts`、本文，共 2 个文件。
- 方案：真实 Element Plus 固定尺寸/计数/before-close、字段禁用与原对象输入、图片重试、loading/应用/取消命令。
- 冻结：不替代 PATCH/dirty/选择回归，不增加表单校验或关闭保护；原数字和未勾选提交语义保留。

### F2.1i：批量渠道编辑页面回归

- 状态：已完成，2 个浏览器专项、完整 41 个 E2E 及截图修订后 11 个相关 E2E 通过，完整前端门禁通过。
- 单元：新增 `channel-bulk-edit.spec.ts`、本文，共 2 个文件。
- 方案：记录真实 PATCH 载荷，固定勾选字段/图片禁用重试、成功刷新/清空选择及原计数提示；未勾选不写入、勾选即脏、取消/X 确认和取消保留选择。
- 冻结：本地夹具只替换渠道 API，不改生产 patch/dirty/排序或确认策略，控制台错误断言保留。
- 复现：首轮 7 个相关页面用例通过，优先级 fill 因残留 aria-disabled 失败；快照显示勾选已成功。实际 DOM 原生 disabled=false、步进可改到 9，库源码只在挂载写 ARIA、更新只写值。本轮沿原步进按钮验证数值和相同 PATCH，不改依赖或强制操作，库的可访问性问题单列风险。

### F2.1j：渠道共用移动 Dialog 样式

- 状态：已完成，4 个结构用例、完整前端和浏览器门禁通过；发现/映射/批量编辑当前桌面及移动样式截图已查看。
- 单元：新增 `styles/channelDialogs.css`、`ChannelsView.vue`、本文，共 3 个文件。
- 实现：11 条既有 :global Dialog 规则用 SFC/PostCSS/selector parser 归位为模块共享 CSS，由 View 懒加载；原类名、767px 断点、媒体参数、声明和顺序保持。删除 View 无直接消费者的 advanced-collapse，共享模型表单自身规则不动。
- 冻结：不扩大全局 styles/index 的断点集合或改变导入级联，页面私有布局与各弹窗私有样式保留，不改视觉/布局值。
- 风险与验证：重点核对拆出弹窗的移动全屏、footer/输入尺寸、原样式结构测试与桌面/移动截图；工具只作机械迁移，不加入项目依赖。

### F2.1k：模块共用样式结构契约

- 状态：已完成，4 个结构用例、完整 Node/Vitest、静态与构建门禁通过；视觉验收归 F2.V1。
- 单元：新增 `styles/channelDialogs.test.js`、本文，共 2 个文件。
- 方案：使用 SFC/TS/CSS 解析器固定模块静态导入、scoped 原规则退役、11 条领域选择器/767px 断点、全屏/正文/footer/安全区以及标题/输入/按钮/诊断溢出声明。
- 冻结：原全局 styles/index 的导入、断点和失效规则测试不改，不以结构检查代替真实移动截图和交互。

### F3.0：Logs 已核实纯透传清理

- 状态：已完成，日志相关 113 个用例、完整前端门禁与列表查询/chip/重置/刷新/页码浏览器回归通过。
- 单元：`LogsView.vue`、本文，共 2 个文件。
- 实现：刷新、重置、筛选 chip 关闭、页码和详情重置直接调用原状态入口；相关日志导航直接调用原详情关闭，不新增别名或状态。
- 冻结：保留自定义时间范围校验与 `false` 返回、页大小 `Number(size)`、自动补全 field/scope 及详情打开的 `void` 调用，不改 URL/请求代次/原子提交或提示。
- 风险与验证：纯异步包装的内部入口已确认自身返回 Promise；复验日志状态、详情取消和完整页面回归，不能用页面可挂载代替全部筛选交互验收。

### F3.1a：日志详情展示归位

- 状态：已完成，7 个组件用例、3 个页面用例及完整前端门禁通过，桌面/移动首尾截图已查看。
- 单元：新增 `LogDetailDialog.vue`、`LogsView.vue`、本文，共 3 个文件。
- 实现：详情字段、父/子日志动作、七个原 JSON tabs 和专用移动样式迁入类型组件；页面继续持有 useLogDetail、请求/取消、closed reset、关联筛选和复制提示。
- 冻结：900px/移动全屏、字段顺序/格式、原禁用条件、JSON 深度与加载/错误分支保持；不增加关闭时提前释放、第二份 selected 或内容快照。
- 风险与验证：JSONDataType 仅声明原字符串存储字段解析后的展示类型；动态错误与关闭/父日志加载必须复验，不能用事件转发代替请求取消。

### F3.1b：详情展示组件契约

- 状态：已完成，7 个新增用例和完整 619 个 Vitest 用例通过，页面请求/取消同步复验。
- 单元：新增 `LogDetailDialog.spec.ts`、本文，共 2 个文件。
- 方案：真实 Element Plus 与 JSON 展示固定原对象/尺寸、字段/速度/attempt、七段 JSON、父日志/关联/复制载荷、加载与错误分支和 closed 事件。
- 冻结：不使用 Teleport 或 JSON 替身；组件契约不替代页面请求、URL 和关闭取消的端到端验收。

### F3.1c：Logs 筛选与详情页面回归

- 状态：已完成，3 个新增浏览器用例、完整 41 个 E2E 及最终 11 个相关 E2E 通过。
- 单元：新增 `log-workflows.spec.ts`、本文，共 2 个文件。
- 方案：记录真实列表 query/URL，固定查询、chip 关闭、重置、刷新与页码；详情固定七段 JSON、父日志和 attempt 筛选，移动全屏及退场中止/重开，捕获桌面/390px 截图。
- 冻结：夹具只替代本地日志 API，不改生产筛选/详情取消/关闭时机；使用 Promise 门控，不增加 sleep 或弱化控制台错误断言。
- 复现记录：首轮组件速度断言误用 `t/s`，原格式明确为 `tok/s`，按原格式修正新增断言，未改生产格式或计算。

### F3.5a：TPS 测试发现迁移

- 状态：已完成，原 10 个与新增 2 个用例全部通过，完整前端门禁确认测试仍被发现。
- 单元：`logTps.test.js` → `logTps.spec.ts`（旧/新路径）、本文，共 3 个文件。
- 实现：原 10 个用例及所有输入/期望值保留，使用 Vitest 的 strictEqual 保持原严格等值断言，由 Vitest 发现；无扩展名导入在本准备单元暂仍解析原 JS，增加空字符串/非有限数/布尔与转换异常边界。
- 冻结：不改速度计算、输出单位、数值转换及异常传播；先迁测试，避免源码改名后 Node 用例消失或环境无法加载 TS。

### F3.5b：TPS 消费入口准备

- 状态：已完成，类型迁移后两个生产消费者使用同一 TS 实现，完整前端门禁及页面速度显示通过。
- 单元：`LogsView.vue`、`LogDetailDialog.vue`、本文，共 3 个文件。
- 实现：两个生产消费者仅将 TPS import 改为无扩展名，仍解析当前同一 JS 实现；原 12 个 TPS 及日志相关 113 个用例通过。
- 冻结：无运行时适配层、双轨实现或计算修改；全部 JS 消费者已扫描，无跨模块冻结导出消费者。

### F3.5c：TPS 类型实现迁移

- 状态：已完成，12 个 TPS 用例及完整前端门禁通过，原输出/TTFT/异常边界保持。
- 单元：`logTps.js` → `logTps.ts`（旧/新路径）、本文，共 3 个文件。
- 实现：原函数体不变，仅声明可选数值输入与明确返回类型；字段保留 unknown，允许原数字字符串、布尔和 Number 转换异常，不新增归一化或运行时校验。
- 冻结：五个导出与原精度、空值、总耗时/TTFT 及 `tok/s` 保持；原 10 个测试和 2 个新增边界仍由 Vitest 执行，不留下 JS 转发。

### F2.V1：发现、映射和批量编辑当前视觉验收

- 状态：已完成，完整 41 个与修订后 11 个 E2E 通过，三类展示桌面/390px 当前截图已查看。
- 单元：`channel-editor.spec.ts`、`channel-bulk-edit.spec.ts`、本文，共 3 个文件。
- 方案：沿原成功流程捕获桌面/390px 的发现、映射和批量编辑截图；发现固定默认选择在桌面→移动→桌面保留，映射固定预填文本和移动全屏，批量保持同一选中计数。
- 冻结：不增加生产钩子或 sleep，不改原接口/写回/选择/确认断言；截图禁用动画仅用于稳定采样，不据此声明逐像素一致。
- 采样修订：原添加成功 toast 在移动截图时短暂覆盖映射标题，等待可见提示退场后重采，不改消息时机；Logs 移动截图改用视口避免 fullPage 对 fixed overlay 的坐标采样影响，并补 JSON 区域滚动截图。

### 2026-12-12：Channels 待验收收尾与 Logs 详情/TPS 阶段回归

- 授权与范围：用户本轮明确批准所有既定单元，按最多 3 文件说明后实施；保留当前工作树，不修改 AGENTS.md、后端业务、依赖、数据库或线上状态，未提交、部署。
- 修改：核验并完成 Channels 发现/映射状态、展示、批量编辑和共用移动样式记录，补跨布局选择/文本/计数与截图；Logs 删除核实纯透传、详情展示归入类型组件，页面仍拥有请求/取消/提示；TPS 原函数体只补类型，旧 Node 用例迁 Vitest 后保留所有输入和严格断言。
- 测试：新增 7 个详情组件与 3 个页面用例、2 个 TPS 转换边界；原 10 个 TPS 用例迁移后全部保留。最终串行 `npm run check` 的 lint、两个类型检查、104 个 Node、619 个 Vitest 和 build 全通过；完整 41 个 E2E 通过，截图修订后 11 个相关 E2E 再次通过。无 sleep、断言放宽、生产钩子或 UI/API 替身绕过关键取消。
- 可见行为：浏览器记录真实列表 query/URL 固定查询、chip、重置、刷新、页码；父日志重新读取、attempt 用数据库 id 筛选、移动关闭退场取消在途请求及重开没有旧结果通过。字段/JSON/七段 tabs/复制载荷由真实组件固定，未做剪贴板权限的真实系统验收。
- 复现与修正：新增测试误写 TPS 单位、移动按钮名和 fullscreen 所属 DOM，分别按原格式与实际快照修正；Node assert 的类型不属于前端配置，改用 Vitest strictEqual，原输入/期望值与异常对象身份保留。移除提取后未使用的 import。上述均为迁移/测试问题，没有据此修改原业务逻辑或依赖。
- 视觉：当前三类 Channels 展示桌面/390px、Logs 桌面与移动首尾截图已查看，标题/字段/输入/footer/JSON 无新重叠；移动 Logs 的 390×844 Dialog 几何由用例固定。有限动画禁用仅稳定采样，映射等待原 toast 退场，未作前后严格像素一致声明。
- 差异：`git diff --check` 通过，当前 44 个未跟踪前端/文档路径的 no-index whitespace 检查无诊断。保留 VueUse/Rollup 注释警告；本地 mock 未专门覆盖模型自动补全 select-list，沿原通用只读夹具，无浏览器 console error，但不视为自动补全真实接口验收。
- 潜在问题：新增组件有 props/事件和渲染边界，未量化性能收益；原异步确认交错、隐藏发现弹窗不取消、关闭后才 reset、InputNumber 旧 ARIA 等行为未改变。TPS 的 unknown 数值字段只描述外部转换，不等于严格输入验证。
- 推荐测试：超大/长名称发现结果、桌面/移动反复切换、批量失败重试/取消、主/子日志缺 ID、非法/巨大 JSON、详情加载失败与晚到、连续父日志跳转、筛选统计失败及前进后退。后续 F3.2/3/4 必须延续 query/原子快照/关闭与页码回归。
- 未覆盖：真实上游、真实数据库/Redis、多实例、桌面壳与系统剪贴板仍未验收；本阶段未重跑无生产改动的后端。Logs 筛选和双形态列表、Catalog 展示/toast/共享编辑器 TS、Canonical 请求测试图与局部字段适配/完整 SSE、Core 最终核验继续实施，总目标 active，未宣称总体完成。

### F3.2.0：筛选展示迁移前页面契约

- 状态：已完成，新增 3 个迁移前用例通过，拆分后含 X 重开草稿及最终 45 个 E2E 回归通过。
- 单元：`log-workflows.spec.ts`、本文，共 2 个文件。
- 方案：固定草稿不立即查询、X 隐藏后重开保留草稿、成功才关闭/提交 URL、统计业务错误保留旧列表/URL 与草稿并可重试、无效自定义时间提示且不请求；捕获拆分前桌面与 390px 筛选截图。
- 冻结：使用原页面和 API 夹具，不提前改变展示或校验；统计错误用 HTTP 400 与既有失败信封，明确只允许该次 400 的浏览器资源错误，其余未捕获异常/console error 必须为零。

### F3.R1：恢复移动请求 ID 复制图标

- 状态：已完成，先失败复现，恢复导入后原移动用例及最终 45 个 E2E 通过，列表组件固定 SVG。
- 单元：`LogsView.vue`、`log-workflows.spec.ts`、本文，共 3 个文件。
- 复现：移动列表有请求 ID 时复制按钮存在，但 SVG 数量为 0，新增浏览器断言在修复前失败。HEAD 原有 CopyDocument 导入，前次详情提取误删其移动列表消费者所需的同一导入。
- 修复：只恢复 CopyDocument 导入；原 aria-label、点击参数、复制/权限和布局均不变，不借复现修改其他历史图标问题。

### F3.2a：快捷筛选与已应用提示展示

- 状态：已完成，6 个组件用例、7 个日志页面用例及完整前端门禁通过，筛选区域前后像素一致。
- 单元：新增 `LogFilterPanel.vue`、`LogsView.vue`、本文，共 3 个文件。
- 实现：快捷表单、chip/dirty/高级计数归入类型展示组件，直接借用原草稿/选项/请求回调，三项 model 仍绑定页面同一 ref/computed；页面保留 submit 校验、查询与抽屉开关。
- 冻结：字段/选项/顺序、300ms 自动补全、Enter stop/prevent、native submit、固定 channel_id 回调、提示/URL 与原全局样式不变；不新增草稿副本或 composable。

### F3.2b：高级筛选抽屉展示

- 状态：已完成，9 个组件用例、7 个日志页面用例及最终 45 个 E2E 通过，桌面抽屉区域和移动整屏像素一致。
- 单元：新增 `LogAdvancedFilterDrawer.vue`、`LogsView.vue`、本文，共 3 个文件。
- 实现：日期/五个关联字段/请求属性/权限/计数与 footer 归入类型展示；按原顺序描述五字段，字段名仍传给同一控制器，退役页面五个固定字段适配；只发出 apply/clear，借用原草稿/选项与 visible。
- 冻结：520px/100vw、label/字段互斥、300ms/Enter、status_code 字符串转换与 owner 权限保持；页面仍校验日期、等待列表+统计并决定关闭，不新增状态或错误兜底。

### F3.2c：快捷与高级筛选组件契约

- 状态：已完成，15 个新增组件用例及完整 643 个 Vitest 用例通过。
- 单元：新增 `LogFilterPanel.spec.ts`、`LogAdvancedFilterDrawer.spec.ts`、本文，共 3 个文件。
- 方案：真实 Element Plus 固定同一草稿/选项、三项 model、native/Enter 命令、原回调/300ms、chip/dirty/计数，五个互斥字段及父日志特殊值、日期/权限/状态码与 apply/clear 不自行关闭。
- 冻结：不使用 Teleport 或输入替身；6 个原/新增页面用例继续固定日期校验、统计失败和成功关闭，组件事件测试不替代请求/URL 回归。

### F3.3.0：桌面/移动列表迁移前页面契约

- 状态：已完成，迁移前列表用例通过，拆分后全部列/跨布局/页大小断言及完整 45 个 E2E 通过。
- 单元：`log-workflows.spec.ts`、本文，共 2 个文件。
- 方案：固定默认隐藏 request_id、列显隐/上移边界/恢复默认、桌面→移动→桌面同一日志与复制图标、100 条页大小和页码请求；捕获原列表桌面/移动截图。
- 冻结：原列状态不持久化，测试不新增 localStorage 或排序 API，截图沿现有夹具和真实组件。

### F3.3a：双形态列表共用布局样式

- 状态：已完成，3 个结构用例、完整门禁与桌面/移动列表前后截图一致通过。
- 单元：新增 `styles/logList.css`、`LogsView.vue`、本文，共 3 个文件。
- 实现：六条原 cell-stack/token-cell 声明原值迁移，由页面静态导入；选择器限定 `.log-table` 与 `.log-mobile-list`，避免全局 token-cell 外溢，两类列表共用一个事实来源。
- 冻结：原 flex/gap/line-height/溢出值不变，不迁移全局 styles 入口、媒体查询或分页样式；当前仍由原页面列表实际消费，未添加孤立样式。

### F3.3b：桌面日志表格展示

- 状态：已完成，4 个组件用例、列显隐/顺序/默认/页大小与详情页面回归通过，完整门禁通过。
- 单元：新增 `LogTable.vue`、`LogsView.vue`、本文，共 3 个文件。
- 实现：原桌面 table 与动态可见列/各格式分支/固定操作列迁入类型组件，只接收原 rows/columns/loading 并发出同一行 detail；列状态、分页、API 与详情仍在页面。
- 冻结：不新增 row-key/sort/本地分页，列宽/tooltip/空态/格式及 loading 保持，公共单元格样式继续由页面导入。

### F3.4a：移动日志列表展示

- 状态：已完成，5 个组件用例、跨布局/详情/复制图标页面回归及完整门禁通过，最终前后截图哈希一致。
- 单元：新增 `LogMobileList.vue`、`LogsView.vue`、本文，共 3 个文件。
- 实现：原移动 article/字段/复制与详情命令、专属 scoped 样式迁入类型组件，借用原 logs/loading；页面继续分页、复制与详情状态。明确已有 request_log_id key 字段类型，不改变回落表达式。
- 冻结：原空态/loading、模型/渠道/成本/速度、44px 按钮、key/尺寸与溢出保持，不读取 API、缓存行或修改列表。

### F3.3c：桌面与移动列表组件契约

- 状态：已完成，9 个新增组件用例及完整 643 个 Vitest 用例通过，原 key DOM 复用与行身份固定。
- 单元：新增 `LogTable.spec.ts`、`LogMobileList.spec.ts`、本文，共 3 个文件。
- 方案：真实 Element Plus 固定原行/动态列/固定操作列与所有格式、空态/加载、复制 SVG/载荷、详情行以及三类原 key 重排 DOM 复用；列与分页仍由页面持有。
- 冻结：不替代原查询/列设置/跨布局/详情浏览器回归，不改数据或制造本地分页；共用样式另外用结构测试和截图验证。

### F3.3d：列表共用样式结构契约

- 状态：已完成，3 个结构用例、完整 107 个 Node 用例及桌面/移动截图回归通过。
- 单元：新增 `styles/logList.test.js`、本文，共 2 个文件。
- 方案：使用 SFC/JS/CSS/模板解析器固定静态导入、六条原声明及双根限定、旧 scoped 重复退役和两类实际展示消费者；不使用字符串猜测 JSX 或引入项目依赖。
- 冻结：结构测试不替代视觉；原全局 styles/index 入口及断点测试不改。

### F3.0b：退役选项格式纯透传

- 状态：已完成，最终完整前端与 45 个 E2E 门禁通过。
- 单元：`LogsView.vue`、本文，共 2 个文件。
- 实现：展示组件已直接使用原格式函数，页面 chip formatter 也直接调用 readOptionValue/格式函数，删除四个无职责包装；增加缺失选项保持原 ID 的中文意图注释。
- 冻结：选项匹配、字符串转换与缺失回落不变；自动补全的动态快捷 field 和固定 model 适配仍保留，不删除有语义的适配。

### F3.R2：恢复移动上游箭头原空白

- 状态：已完成，新增 textContent 断言先失败，恢复原空白后完整 643 个 Vitest 和 45 个 E2E 通过，移动列表前后截图哈希一致。
- 单元：`LogMobileList.vue`、`LogMobileList.spec.ts`、本文，共 3 个文件。
- 复现：移动列表前后截图显示箭头前空白丢失；HEAD 原模板编译结果为 `" → " + upstream_model`。新增 textContent 断言修复前收到 `"→ upstream"`，明确失败。
- 修复：恢复原多行 span 形式，只保留原先由 Vue 编译形成的一个前导空格，不改变条件、模型字段、布局或样式。

### 2026-12-12：Logs 筛选与双形态列表阶段回归

- 修改：快捷筛选、高级抽屉、桌面表格和移动列表归入四个类型展示组件；页面继续组合原草稿/已应用快照、下拉取消/代次、列表与统计、详情、SSE、并发与列状态，7 个原 composable 不扩增。固定字段适配归展示、chip 格式纯透传退役，共用 cell/token 六条声明只有模块 CSS 一份。
- 单元与范围：各执行单元按以上最多 3 文件说明实施，保留现有授权、原 query/权限/校验/取消与提示，不改业务 API、依赖、Query、后台、数据库或 AGENTS.md。页面现 654 行是观察值，不是完成或性能证明。
- 测试：新增 24 个真实 Element Plus 筛选/列表组件、3 个 CSS/SFC/模板结构、4 个列表/高级筛选浏览器用例；最终串行 `npm run check` 的 lint、两个类型检查、107 个 Node、643 个 Vitest 与 build 全通过，最终完整 45 个 E2E 全通过。
- 页面契约：列显隐、上移边界/恢复、跨布局同一日志及 page_size/page query，未提交草稿不查询、X 隐藏后重开保留、成功才提交 URL/关闭、统计失败保持旧列表/URL与草稿并可重试、无效自定义时间不请求，原详情父子导航/取消继续通过。
- 错误夹具：统计错误使用 HTTP 400 与原失败信封，专门断言恰好一次已预期的浏览器 400 资源错误、pageerror 为零，不过滤其他 console error。200 失败信封在当前客户端只解包、不产生异常，未借夹具错误改变其历史行为；其他用例继续要求所有 console error 为零。
- 先复现后修正：前次详情提取误删移动 CopyDocument 导入，先用真实浏览器证明 SVG=0，再恢复导入，后续移动组件固定图标。此次列表压缩模板丢失箭头前空格，先比截图、核对 HEAD 编译结果并写失败 textContent 断言，再恢复原多行 span。没有把视觉回归当作允许改变功能/文本的理由。
- 测试修订：Drawer 自身就是 dialog、Select 输入被可见外壳覆盖，定位按实际 DOM 修正；VTU 的 Autocomplete props 推导为 never，测试使用组件库 AutocompleteProps 声明。TableColumn 未指定宽/最小宽默认空字符串、tooltip 默认 undefined，固定列静态 width 为字符串 `"90"`；按库源码与原模板固定断言，生产列配置不动。
- 视觉证据：桌面快捷区域 `[305,174,1090,148]`、桌面高级抽屉 `[920,0,520,1000]` 前后像素差为 0；移动高级整屏、桌面列表整屏及修复后的移动卡片前后 PNG 哈希一致，最终截图已查看。快捷整页的背景 fixed-column 阴影采样不同，不声明所有整页或交互状态逐像素一致。
- 差异门禁：`git diff --check` 通过，当前 54 个未跟踪前端/文档路径的 no-index whitespace 检查无诊断，既有 VueUse/Rollup 注释警告保留。
- 潜在问题：展示组件新增 props/事件边界，未量化性能收益；原高级抽屉隐藏不丢弃草稿、选项异步/分页/详情关闭策略及历史未知字段回落保持。HEAD 既有实时更新按钮 Lightning 未导入问题只记录，不借重构改变其历史视觉；模型自动补全的真实 select-list 仍未在 mock 全面覆盖。
- 推荐测试：多字段快速切换与迟到建议、渠道/用户/Key 选项上下文变化、统计失败后新动作/前进后退、custom 日期边界、无 ID/旧 key/长模型与巨大日志页、移动抽屉滚动/安全区、复制权限失败和详情跨请求跳转。
- 未覆盖：真实后端/数据库/Redis、多实例、桌面壳、系统剪贴板仍未验收；本阶段未重跑无生产改动的后端。Catalog F4 展示、五类提示边界与共享编辑器 TS，Canonical 请求测试图/局部适配/完整 SSE 及 Core 最终核验继续实施，总目标保持 active，未提交或部署。

### F0.1b / F4.0：Catalog 过期说明与删除别名清理

- 状态：已完成，Catalog 特征、单条停用/删除及完整前端和 54 个浏览器回归通过。
- 单元：`ModelCatalogView.vue`、本文，共 2 个文件。
- 实现：核对当前路由无 api prop 注入，删除过期说明；两个删除确认入口直接调用原 removeModel，删除纯别名。
- 冻结：确认文案/权限、参数、同步返回原 Promise 和删除/停用语义不变，不改变错误处理或重载。

### F4.2：五类提示边界的执行拆分

- 状态：五个既定业务 composable 的提示/确认迁移已完成，实际页面与完整门禁通过；共享 ModelEditorForm 的既有两条 UI 折扣反馈不属于 composable，未借本单元修改冻结 props/emits，F4.4 继续核验。
- 已获总体授权；逐单元将现有提示替换为页面回调，不改变调用位置、次数、捕获、取消或状态推进。暂不提取通用消息服务。
- 每个编码单元最多 3 个文件：对应 composable、`ModelCatalogView.vue`、对应 spec；涉及 batch/Providers/Models/Editor/Import 五步各自可编译/可测。对应状态记录由独立文档单元只修改本文，全部路径按实际计数，不以临时默认消息包装/孤立代码绕过预算。
- 高风险先补特征测试：batch 提示/清空/刷新及确认/取消顺序，其他单元补成功/失败/迟到/卸载提示。页面回归统一验证原实际提示与确认文案。
- 排除：不统一不同模块的容错或返回值，不修改接口、选项解析、导入 reducer、路由取消/并发或计价。

### F4.2.0：batch 提示与确认迁移前契约

- 状态：已完成，9 个新增迁移前用例及迁移后完整门禁通过。
- 单元：新增 `useModelCatalogBatch.spec.ts`、本文，共 2 个文件。
- 方案：固定空/忙动作不提交、成功/部分错误提示→清空→刷新、删除启用限制/原确认文案/ID快照、取消/AbortError、失败重试与刷新失败后的原提示顺序。
- 冻结：先测试原实现，不借提示迁移去重、收紧返回值或改变并发/选择。

### F4.2.0a：供应商与模型提示特征

- 状态：已完成，8 个新增特征用例及迁移后完整门禁通过。
- 单元：`useModelCatalogProviders.spec.ts`、`useModelCatalogModels.spec.ts`、本文，共 3 个文件。
- 方案：固定加载错误的 loading/列表/选择、旧错误/卸载不提示、供应商成功关闭→重载→提示与重载失败不成功、删除失败/取消；模型删除后重载失败仍按原顺序发错误与成功，不借重构修复该历史差异。
- 冻结：生产代码不动，现有断言与作用域模式保留；Promise 门控不新增 sleep。

### F4.2.0b：编辑与导入提示特征

- 状态：已完成，8 个新增特征用例及迁移后完整门禁通过。
- 单元：`useModelCatalogEditor.spec.ts`、`useModelCatalogImport.spec.ts`、本文，共 3 个文件。
- 方案：固定供应商加载/失败门控、保存后刷新失败与卸载成功/失败的原提示差异；同步无新增先关闭再 info、导出失败/AbortError、坏文件输入清理、预览错误只写 reducer，以及 busy 关闭警告。
- 冻结：生产代码不动，不新增 disposed catch 守卫或预览 toast，不改变文件解析/提交/关闭。

### F4.2a：batch 提示与删除确认页面化

- 状态：已完成，9 个特征用例、实际确认文案/取消/提示页面及完整门禁通过。
- 编码单元：`useModelCatalogBatch.ts`、`ModelCatalogView.vue`、`useModelCatalogBatch.spec.ts`，共 3 个文件；本记录为独立文档归档单元，仅修改本文。
- 实现：success/warning/error 和删除计数确认以必需页面回调替换原消息组件；原调用位置/参数、catch、ID 快照、清空与刷新、默认 action 和提示次数保持。确认文字/按钮迁到页面原位适配，不引入通用消息服务或默认兜底。
- 验证：原消息特征断言保留，测试不再 mock 消息组件，确认从原 UI 参数转为原计数契约；页面回归仍需固定原确认文案，不能用回调计数替代 UI 验收。

### F4.2b：供应商提示页面化

- 状态：已完成，11 个特征用例、供应商新增/编辑/删除/校验页面及完整门禁通过。
- 编码单元：`useModelCatalogProviders.ts`、`ModelCatalogView.vue`、`useModelCatalogProviders.spec.ts`，共 3 个文件；本记录独立归档，仅修改本文。
- 实现：原五处 success/error 只改为必需页面回调；载荷/重载/代次/disposed/关闭与失败返回不动，不新增兜底。测试不再 mock 消息组件，原断言通过。

### F4.2c：模型列表提示页面化

- 状态：已完成，13 个特征用例、实际失败重试/停用/删除页面及完整门禁通过。
- 编码单元：`useModelCatalogModels.ts`、`ModelCatalogView.vue`、`useModelCatalogModels.spec.ts`，共 3 个文件；本记录独立归档，仅修改本文。
- 实现：原三处提示只改为必需页面回调，路由/筛选/分页/选择/数据与移除行为保持。删除后 load=false 仍先错误再成功，未借迁移修复历史差异。

### F4.2d：编辑提示页面化

- 状态：已完成，18 个特征用例、保存/非法 Catalog 页面及完整门禁通过。
- 编码单元：`useModelCatalogEditor.ts`、`ModelCatalogView.vue`、`useModelCatalogEditor.spec.ts`，共 3 个文件；本记录独立归档，仅修改本文。
- 实现：原六处四类提示只改为页面回调，字段构建/dialogToken/回填/关闭/刷新和捕获不动；卸载后成功无提示、非 Abort 失败仍提示的既有不对称保持。

### F4.2e：导入/导出/同步提示页面化

- 状态：已完成，7 个特征用例、坏文件/无新增/busy 关闭与实际 JSON 下载页面及完整门禁通过。
- 编码单元：`useModelCatalogImport.ts`、`ModelCatalogView.vue`、`useModelCatalogImport.spec.ts`，共 3 个文件；本记录独立归档，仅修改本文。
- 实现：原四处 warning/error/info 改为页面回调，解析/输入清理、两个 scope/代次、reducer 与 busy/关闭不动；预览/提交错误仍写 reducer，不增加 toast。
- 静态证据：五类共 23 个原消息调用与 HEAD 用 TS AST/打印器逐个对照，参数与出现顺序一致；五类实现不直接依赖消息组件。batch 的原确认 UI 字符串另在页面和浏览器核验。

### F4.2f：五类提示页面回归

- 状态：已完成，9 个新增页面用例及最终完整 54 个 E2E 通过。
- 单元：新增 `model-catalog-workflows.spec.ts`、本文，共 2 个文件。
- 方案：记录真实 batch/供应商/模型载荷，验证单条停用/删除原入口、部分成功提示、确认取消/文案、启用限制、供应商校验/新增/编辑/删除、模型成功/非法 Catalog、列表失败/重试、坏文件/同步无新增/busy 警告与 JSON 下载。各可见提示必须仅一次。
- 冻结：本地 Catalog API 夹具，不操作真实上游/数据库；预期的一个 HTTP 400 资源错误单独精确断言，其余 console/pageerror 为零。同步使用 Promise 门控和 finally 释放，不新增 sleep。

### 2026-12-12 至 2026-12-13：Catalog 五类业务提示边界阶段回归

- 修改：batch、providers、models、editor、import 原 23 处消息调用改为必需页面回调，batch 删除确认文案归页面；原五类职责仍各自持有状态/API/捕获。删除 Catalog 错误路由注入说明和 deleteModel 纯别名，模板直接调用原 removeModel。
- 单元预算：先补 batch 和两组提示特征；五个生产接入单元各自只修改 composable、View、spec 三个文件，分别测试/类型检查。记录由独立文档单元仅修改本文，不为文件预算留下未接入参数/默认消息包装或引入通用消息服务。
- 行为证据：TS AST/打印器对照 HEAD，五类消息参数与出现顺序逐一一致（5/5/3/6/4，共23）。保留成功→部分错误→清空→刷新、删除确认 ID 快照、加载/保存的 generation/disposed/draft、供应商重载失败不成功、模型删除重载失败仍先错误再成功、编辑卸载成功不提示而失败仍 catch 提示、预览错误只写 reducer 等既有差异。
- 测试：新增 9 个 batch 和 16 个提示特征，五组共 58 个状态用例；消息组件 mock 已退役，使用明确页面回调 spy。新增 9 个真实页面用例固定单条停用/删除、批量结果/启用限制/确认取消、供应商校验/新增/编辑/删除、模型保存/非法 JSON、列表失败重试与选择、同步/文件/下载。
- 最终门禁：串行 `npm run check` 的 lint、两个类型检查、107 个 Node、668 个 Vitest 和 build 全通过；最终完整 54 个 E2E 全通过，含全部旧 Channels/Logs/认证/未保存草稿回归，未新增 sleep、生产钩子或放宽未知控制台错误。
- 差异：`git diff --check` 通过，当前 56 个未跟踪前端/文档路径的 no-index whitespace 检查无诊断；既有 VueUse/Rollup 注释警告保留。
- 页面与下载：可见业务提示均按单条 DOM 固定为一次，删除确认文字与取消按钮保持；下载用真实浏览器事件与流读取验证原文件名、model_catalog/version 及内容。仅本地夹具，不视为真实 Catalog 导入/计价或操作系统保存验收。
- 测试修订：E2E 直接导入业务 API 类型会引入依赖 Vite ImportMeta 的客户端，改用自包含夹具，不扩展编译配置；hover 切换时旧菜单退场被定位，按实际 trigger id/aria-labelledby 关联菜单，原交互保留，不强制点击或增加延迟。首轮7个页面通过，修正定位并补单条入口后9个及完整54个通过，无生产行为修复。
- 范围与风险：五类业务 composable 不再直接依赖消息组件；共享 ModelEditorForm 仍有原有两条折扣输入 UI 提示，其 props/emits 冻结，本轮未修改，不声称全模块所有提示只在 View。回调有少量固定调用边界，无性能收益承诺；已有捕获/刷新失败后的成功消息等已知差异不自动严格化。
- 推荐测试：确认期间选择变化、保存/关闭/重开与卸载交错、列表/供应商加载失败后的新动作、空/缺字段批量结果、预览替代/覆盖确认/提交失败、导出权限/网络失败、多页选择及移动弹窗。后续展示与 TS 迁移必须复用同一页面门禁和共享编辑器消费者。
- 未覆盖：真实上游/数据库/Redis、多实例、桌面壳、操作系统下载保存与系统剪贴板仍未验收，本阶段未重跑无生产改动的后端；F4.1/3 展示、F4.4 共享编辑器 TS、Canonical 请求测试图/局部适配/完整 SSE 与 Core 最终核验继续实施，总目标 active，未提交/部署/修改 AGENTS.md。

### F4.4.0：共享编辑草稿能力类型契约

- 状态：已完成，6 个类型事实用例、类型检查及完整前端门禁通过。
- 单元：`types.ts`、新增 `modelEditorDraft.spec.ts`、本文，共 3 个文件。
- 实现：capabilities 只声明原工厂已生成的 supports_image:boolean/context_window:number，未知扩展仍为 Record；不改冻结 JS 工厂、输入、JSON 或算法。
- 冻结与验证：默认窗口、严格 true、Catalog 优先/Number 转换、扩展深复制、零值回落及 NaN 保留均测试；类型准备不授权新增默认值或校验。

### F4.4.0a：共享模型编辑器迁移前契约

- 状态：已完成，原 8 个组件用例及后续清空用例共 9 个通过，迁移后完整回归通过。
- 单元：新增 `ModelEditorForm.spec.ts`、本文，共 2 个文件。
- 方案：固定原 props/default、同一草稿/规则/窗口、渠道只读字段与 Agent、匹配语法、Catalog 文本模型、原 UI 折扣消息以及 30 秒时钟/卸载清理。
- 冻结：真实 Element Plus，不改组件、JS 工厂、props/emits 或关闭策略；时钟用注册/清理 spy，不增加 sleep 或生产钩子，UI 消息仅 spy 其原服务方法。

### F4.V0：Catalog 展示与共享编辑器迁移前基线

- 状态：已完成，迁移前基线与前后截图已采集，完整 58 个 E2E 及最终跨布局专项通过。
- 单元：`model-catalog-workflows.spec.ts`、本文，共 2 个文件。
- 方案：固定桌面→移动→桌面选择保留、共享编辑表单原草稿/全屏/取消与同步预览，采集页面、共享编辑器首尾和预览桌面/390px截图。
- 冻结：只使用原 UI 与既有 Catalog 夹具，不修改生产组件、事件、请求、关闭或样式；无 sleep/强制点击，截图禁用动画仅稳定采样。

### F4.4.0b：编辑数字清空状态类型

- 状态：已完成，原 JS 清空用例与 TS 迁移后全部 9 个组件用例、完整门禁通过。
- 单元：`ModelEditorForm.spec.ts`、`types.ts`、本文，共 3 个文件。
- 实现：原 InputNumber 的默认 valueOnClear 为 null，真实输入固定上下文/单价/谷价/档位单价清空后的 null；对应草稿声明允许 number|null，不改工厂输出或保存算法。
- 冻结：不写回 0、undefined 或新默认值，不新增清空事件/校验；初始化工厂仍保持 number 事实，草稿完整生命周期允许原空态。

### F4.4a：共享模型编辑器 TypeScript 迁移

- 状态：已完成，类型检查、共享 Form/渠道消费者相关 28 个组件用例、原全局/渠道保存/关闭/定价页面及完整门禁通过。
- 单元：`ModelEditorForm.vue`、`ModelEditorForm.spec.ts`、本文，共 3 个文件。
- 实现：仅开启 lang=ts，声明原 draft/provider 与辅助函数类型；原 Object/Array validator、默认值、catalogText 模型、UI 折扣消息、时钟、方法体与样式保持。
- 冻结：不改冻结 JS 文件/导出、props/emits、不改 defineModel 用法/草稿借用/关闭/timer；全局和渠道消费者共同复验。价格/窗口的原 null 编辑状态通过前置用例与类型契约保留。
- 类型修订：渠道供应商 code/name 可缺失，props 用原可选契约，不新增默认字段；测试 DOMWrapper 的组件查询类型不明确，改从有类型的根组件查询并按原 DOM 祖先限定范围，断言保持。

### F4.1.0：Toolbar 文件输入 ref 页面契约

- 状态：已完成，原与迁移后真实 filechooser/坏文件/清空/隐藏，以及本地预览提交页面回归通过。
- 单元：`model-catalog-workflows.spec.ts`、本文，共 2 个文件。
- 方案：通过原导入菜单真实触发 filechooser，再选择坏文件，固定隐藏 input/清空/解析提示/不预览；不再仅直接 setInputFiles 绕过原 DOM ref。
- 冻结：原输入和控制器不变；Toolbar 拆分将以同步原生 ref 回调交回页面同一 Ref，挂载/卸载不新增状态或 watch 代次。

### F4.1a：Catalog Toolbar 展示

- 状态：已完成，5 个组件用例、类型/命令/文件 ref 与完整页面回归通过，桌面与移动布局已查看。
- 单元：新增 `ModelCatalogToolbar.vue`、`ModelCatalogView.vue`、本文，共 3 个文件。
- 实现：原筛选/批量/命令按钮/文件 input 与专属 scoped 样式归 Toolbar，直接借用 filters/count/loading；原 file Ref 仍由页面导入状态持有，通过稳定同步 ref 回调处理实际 input 挂载/卸载。
- 冻结：原文字/图标/按钮条件/767px 断点/选择/loading/文件 accept 和命令参数保持；不创建状态副本、watch 或上传层，真实 filechooser 用例已复验。

### F4.1.0b：Table 分页与全选迁移前契约

- 状态：已完成，60 行原基线与迁移后全选/切片/页大小/URL 回归通过，无新请求。
- 单元：`model-catalog-workflows.spec.ts`、本文，共 2 个文件。
- 方案：固定全量 60 模型全选、清空选择、翻页/页大小客户端切片和 URL，同步时不重新请求；原两行夹具与其他页面用例保留。
- 冻结：不新增服务端分页、缓存/持久化、过滤规则或 Page 状态；Table 拆分只绑定原 page/pageSize。

### F4.1b：Catalog 双形态列表与分页展示

- 状态：已完成，26 条样式解析器对照、5 个组件用例、类型/13 个 Catalog 页面与完整回归通过。
- 单元：新增 `ModelCatalogTable.vue`、`ModelCatalogView.vue`、本文，共 3 个文件。
- 实现：桌面列/移动卡片/分页归类型展示，rows/selection/total 与 page/pageSize 仍来自页面；原格式函数用 import 别名，命令发回原页面方法。
- 冻结：row-key/卡片 key、全量全选、原 checkbox 值（仅作默认布尔类型声明）、固定操作列/文案、空态/loading、页大小/URL 与 API保持；不创建分页/选择副本，不转换事件值。私有 CSS 以解析器按原声明迁入子组件。

### F4.3.0：导入/覆盖提交迁移前页面契约

- 状态：已完成，迁移前与迁移后 2 个请求/写回基线通过，完整 58 个 E2E 通过。
- 单元：`model-catalog-workflows.spec.ts`、本文，共 2 个文件。
- 方案：本地文件真实选择→dryRun=true 预检不刷新→确认 dryRun=false 后刷新/done；移动 overwrite 模式需显式勾选且提交前只预检。夹具准确区分原 dryRun 并刷新本地模型，不变更生产状态。
- 冻结：原 Dialog/reducer/scope/确认文案和取消不动，原两行/60行/坏文件/无新增用例保留，不用事件转发替代请求和写回。

### F4.3a：Catalog 导入 Dialog 展示

- 状态：已完成，15 条样式对照、6 个组件用例、类型/原请求/覆盖/关闭/写回与完整回归通过。
- 单元：新增 `ModelCatalogImportDialog.vue`、`ModelCatalogView.vue`、本文，共 3 个文件。
- 实现：原 confirm/loading/preview/done/error 展示和 footer 归类型组件，借用原 state/title/busy/flags/before-close；visible/syncOverwrite 两项 model 仍连接原控制器，命令交回页面。
- 冻结：原 620px/移动全屏、字段/文字/20条键列表、overwrite确认/按钮条件、错误fallback、取消/关闭/预览/提交scope保持，不创建 reducer、代次或状态副本。原私有 CSS按声明机械迁移。

### F4.1c：Toolbar 与 Table 展示契约

- 状态：已完成，10 个组件用例及完整 699 个 Vitest、58 个浏览器回归通过。
- 单元：新增 `ModelCatalogToolbar.spec.ts`、`ModelCatalogTable.spec.ts`、本文，共 3 个文件。
- 方案：真实 Element Plus 固定原筛选/行/选择引用、按钮/command/参数/loading、input ref 挂载卸载/change、列/row-key/文案/格式、两项分页 model/全量 total、移动/空态与原行事件。
- 冻结：不使用 Teleport/数据或输入替身，不替代原 filechooser、60行分页、确认/写回与跨布局页面回归；不新增 API 或状态。

### F4.3b：Import 展示与跨文件结构契约

- 状态：已完成，6 个组件与 3 个结构用例、完整前端/页面门禁通过。
- 单元：新增 `ModelCatalogImportDialog.spec.ts`、`catalogStructure.test.js`、本文，共 3 个文件。
- 方案：真实 Element Plus 固定原状态/函数/尺寸、预览20条/计数/文件分支、覆盖勾选、syncOverwrite model、命令不自动推进与原生close不重复、busy/错误fallback；解析器固定 Form运行时props/default/单一model/冻结JS路径及迁移样式的归属/声明/断点。
- 冻结：不模拟 API 替代页面，原请求/写回/取消/快照回归保留；结构检查不代替截图。

### F4.V1：展示采样与 DOM 几何核验

- 状态：已完成，几何/可见/展开与统一静止状态最终专项通过，当前截图已查看。
- 单元：`model-catalog-workflows.spec.ts`、本文，共 2 个文件。
- 方案：核对桌面选择后的真实 scrollLeft/首列宽，等可见导入键标签、折叠面板实际展开完成再采样。Widget 桌面/移动首屏与移动导入整屏前后哈希已一致，其他差异先取证，不按像素猜测修业务。
- 冻结：不新增生产钩子、sleep、强制点击或自动滚动策略，不修改 UI 代码；采样条件只等待原 DOM 的可见/展开事实。
- 核验结果：实际 scrollLeft=0、首列 width=48，布局稳定后列位置对齐，剩余 hover/滚动条采样；改为断言几何并将鼠标移开，等待原静止状态，不强制修改滚动值。导入键标签可见后桌面预览整页哈希与原图一致；表单底部原图采到展开动画早期，最终图另做可见/展开核验，不声称所有采样严格一致。

### 2026-12-13：Catalog 展示与共享编辑器 TS 阶段回归

- 修改：Catalog Toolbar、双形态 Table/分页与 Import Dialog 归为三个类型展示组件；View 继续组合原五个业务 composable、草稿/选择/URL/API/确认/取消和提示。共享 ModelEditorForm lang=ts，仅补类型，保留原 Object/Array/default、单一 catalogText、UI 折扣反馈、时钟及 JS 工厂/导出。
- 单元与预算：各编码单元按以上最多 3 个文件说明后实施；先补工厂/组件/filechooser/60行/文件提交/移动覆盖基线。组件私有样式按 SFC/PostCSS/selector parser 机械归位，26 条 Table 与15 条 Import 的选择器/媒体/全部声明在写入前逐一相等，无新依赖或框架。
- 类型契约：工厂 supports_image 仅严格 true 开启、context_window 的 Number/Catalog 优先/未知扩展深复制/NaN 保留；编辑后的真实 InputNumber 清空为 null，草稿对应四类数字字段允许 number|null，不修复为 0。渠道供应商 code/name 可缺失，声明原可选字段，不补默认值；原 props/emits/路径冻结。
- 测试：新增 6 个草稿、9 个共享 Form、10 个 Toolbar/Table、6 个 Import 用例（31 个 Vitest），3 个结构用例（Node），4 个页面基线。实际 input ref 挂载/卸载/change 与 filechooser、全量 60 行全选/本地分页/URL 无请求、文件 dryRun 预览/提交、移动 overwrite 显式勾选与写回/刷新、原 batch/供应商/模型/坏文件/下载均回归。
- 完整门禁：串行 `npm run check` 的 lint、两个类型检查、110 个 Node、699 个 Vitest 与 build 全通过；完整 58 个 E2E 全通过。最终仅采样条件改动后 E2E 类型检查与 1 个跨布局专项再次通过，生产代码未改变；原 Channels/Logs/定价/SSE取消/认证/未保存保护全部保留。
- 差异：`git diff --check` 通过，当前 65 个未跟踪前端/文档路径的 no-index whitespace 检查无诊断；既有 VueUse/Rollup 注释警告保留。
- 采样与证据：七组前后截图已采集并查看当前桌面/390px 页面、共享 Form首尾与导入。统一静止状态后桌面页面、桌面/移动 Import 与共享 Form移动首屏 PNG哈希一致；共享 Form桌面 Dialog `[280,24,880,952]` 前后像素差为0。移动页面有少量绘制差异，Widget底部原图采到展开早期，最终另等待完整展开并查看，不声明所有整页/hover/focus状态严格像素一致。
- 采样修订：原首轮列表截图采到未稳定列布局，DOM确认 scrollLeft=0/首列48；等待原几何、移开鼠标并等 hover/滚动条退场后重采，不强制改滚动值或生产策略。导入键标题先可见而tag尚在入场，增加原tag可见条件后整页一致；表单按真实 clientHeight/scrollHeight 等展开再采样，没有 sleep 或强制点击。
- 实现修订：SFC默认忽略空style块，工具未写入时失败；核对 ignoreEmpty:false 后解析器转移并断言全部原声明。组件测试沿库契约、真实 Element Plus，不用 Teleport/数据替身替代页面请求；类型错误按原可选字段与有类型组件查询修正，无运行时兜底/严格化。
- 风险与推荐：新增有限 props/命令边界，没有性能承诺；Root新组件可能影响浏览器初始布局/hover采样，静止几何和主要布局已验证，极端长文本/大目录/窄于380px、键盘focus/拖动滚动、连续目录提交/重开/卸载、下载权限及所有平台草稿关闭仍建议补验。原输入 null/NaN、隐藏后状态和异步/取消差异继续保持。
- 未覆盖：真实上游、真实 PostgreSQL/Redis/多实例、桌面壳、操作系统保存/剪贴板仍未验收；本阶段没有后端生产改动，未重跑后端。前端原定 F0/F1/F2/F3/F4 单元完成不等于总方案完成；Tools/旧请求图测试迁移/局部字段适配/SSE/其他 Core与总体验收继续推进，目标 active，未提交、部署或修改 AGENTS.md。

### P2.4.34a：Chat 旧请求图测试迁移与完整读取快照

- 状态：已完成，19个相关用例、固定快照旧/新对照及最终完整回归通过；生产旧入口随后退役。
- 单元：`CanonicalLegacyChatRequestTests.cs`、`CanonicalRequestReaderTests.cs`、本文，共 3 个文件。
- 实现：Chat 兼容用实际 wire 读取的 CanonicalRequest 验证最终输出，退役整请求图夹具/包装对照；完整原目标 JSON、模型/角色标量、null/空调用、MCP/error/参数精度与生产 ConvertRequest 断言保留。读取矩阵先用完整固定快照对照旧入口，后续删除时不弱化覆盖。
- 冻结：只迁测试，不改读取/写入、公开入口或原行为；不同目标的默认值/系统形态以完整快照固定。

### P2.4.34b：Responses/Messages 兼容测试 wire 化

- 状态：已完成，17个相关用例及最终完整回归通过。
- 单元：`CanonicalLegacyResponsesRequestTests.cs`、`CanonicalLegacyMessagesRequestTests.cs`、本文，共 3 个文件。
- 实现：原消息/工具 wire 夹具直接读取 CanonicalRequest，参数平铺原输入，退役整请求图/Mapper包装及同核镜像对照；所有原字段断言保留并增加完整目标 wire 快照。
- 冻结：数字/空角色/模型、未完整调用与非对象忽略、MCP/server/错误truthiness/原标记、thinking顺序预算、参数优先级/精度/保留/过滤保持，不更改容错、公开 Facade 或业务代码。

### P2.4.34c：请求读取矩阵与 Chat 输出测试退役旧图

- 状态：已完成，完整目标快照/字段/错误/引用及 Canonical 582、全量2733回归通过。
- 单元：`CanonicalRequestReaderTests.cs`、`CanonicalChatOutputTests.cs`、本文，共 3 个文件。
- 实现：完整三目标快照已在旧入口/类型入口对照通过（19 项），矩阵直接用固定快照；系统顺序、消息形态和精度检查移到最终 wire，错误文字保留。Chat opaque function/未知扩展/引用保持仍用实际 wire 读取。
- 冻结：原预期和类型/字段/引用断言不弱化；前置快照修正依据原结果的 schema required=[] 与 Responses 原始缺失 description，不修改生产。

### P2.4.34d：Responses/Messages 输出测试直接类型读取

- 状态：已完成，原字段/精度/不变引用/目标差异及最终回归通过。
- 单元：`CanonicalResponsesOutputTests.cs`、`CanonicalMessagesOutputTests.cs`、本文，共 3 个文件。
- 实现：opaque/generic function 与 flat/nested 回落改用实际 wire 的直接类型读取，退役整图 Mapper 包装；原标量/精度/未知字段/SortedDictionary 未修改与不同目标差异断言保留。
- 冻结：测试输入仍是必要的真实 wire，非内部请求图；不新增解析/投影算法或修改生产容错。

### P2.4.34e：请求投影分配测试从 Canonical 起点

- 状态：已完成，原预算/引用/值回归通过，未放宽任何阈值。
- 单元：`CanonicalLegacyArgumentAllocationTests.cs`、本文，共 2 个文件。
- 实现：直接生成 CanonicalRequest/消息/调用与现有类型声明工厂，退役测试整请求图与 Mapper 包装；warmup/500KB输入/64KB及Messages一次解析预算和引用/值断言原样保留。
- 冻结：只测既定已归一化类型输入之后的投影，不加预算、不复制大字符串，不将另一阶段的 wire 解析混入该预算，也不修改生产。

### P2.4.34f：退役内部旧请求整图入口

- 状态：已完成，旧入口/组装/历史包装删除后原全量2729通过，最终新增等价用例后2733通过。
- 单元：`ProtocolConverter.Requests.cs`、`ProtocolConverter.CanonicalRequestReader.cs`、本文，共 3 个文件。
- 实现：全部测试调用已迁移，删除内部 To/FromCanonicalRequest、三个旧整图组装方法及两个无消费者 Messages/Responses 历史投影包装；保留真实 Chat wire/公开严格边界与类型历史读取。
- 冻结：公开 Facade 同名强类型入口/生产 ConvertRequest/签名/参数/容错/错误顺序均不动；不删除必要局部 wire 字段读取或原始快照。

### P2.4.34g：退役内部 Mapper 请求整图包装

- 状态：已完成，扫描无定义/调用残留，完整后端与 Canonical 回归通过。
- 单元：`CanonicalModelMapper.cs`、本文，共 2 个文件。
- 实现：扫描 FromRequestGraph 仅余定义，Mapper 类为 internal；删除其整图包装，FromRequestFields/真实 wire/严格公开字段边界与扩展规则保持。
- 冻结：不更改任何公开 Facade/Converter SDK 签名，不以删除整图为由删除必要局部读取、深复制或预算。

### P0.T：C# partial 职责机械移动准备

- 状态：已执行，8+4方法成员移动均经语法/全部成员token校验，无生产依赖变更。
- 单元：`.tmp/readability-member-mover/MemberMover.csproj`、`Program.cs`、本文，共 3 个文件；工具/生成产物留在已忽略的临时目录，不纳入产品。
- 方案：使用已安装 SDK Roslyn 解析真实方法成员，按方法名整体移动，写入前检查语法和所有原成员 token 相等；不按行数切割、不手改业务体、不覆盖已有新文件。
- 边界：生产各次旧文件/新partial/本文仍最多3路径；原 imports/namespace/publicstaticpartial 和字段初始化留原类，不引入 DI/服务/参数/行为变化。后端旧请求图退役后全量2729项已通过。

### P0.1a2：Tools 孤立旧图默认包装

- 状态：已完成，编译误判经P0.1R1用类型准备纠正，四种等价及完整回归通过。
- 单元：`ProtocolConverter.Tools.cs`、本文，共 2 个文件。
- 实现：类型声明主链保留，私有 Dictionary 身份默认包装无消费者；List<object> 名称规划包装初步按名扫描误判，随后编译定位其唯一生产局部往返并由 P0.1R1 类型准备替代，最终两包装退役。
- 冻结：保留必要 payload/类型声明入口和三字段身份规则，等价回归验证命名/别名/映射/默认/错误保持，公开 SDK 不变。
- 编译核验修订：按名扫描不足以判断重载实际消费，Facade规范化的 declarations 实际为 List<object>。P0.1R1 已用原编译错误复现，并在已纳入的局部适配范围以既有类型准备替换该生产往返；不以错误结论直接删除必要行为。

### P0.1b：工具 wire 名称与声明身份职责

- 状态：已完成，8方法移动/成员token校验与最终完整回归通过。
- 单元：`ProtocolConverter.Tools.cs`、新增 `ProtocolConverter.ToolWireNames.cs`、本文，共 3 个文件。
- 实现：规划入口/类型计划、metadata/别名/精确身份、choice 名称解析与描述约束归同一 partial；原字段初始化留 Tools。Roslyn 保留全部原成员/方法体，仅补非平凡边界中文 XML。
- 冻结：同类/private/internal签名、namespace、原算法/默认值/错误/别名/描述与映射不变，不引入服务/DI/接口或额外兜底。

### P0.1c：工具 choice 职责独立

- 状态：已完成，4方法移动/成员token校验与最终完整回归通过。
- 单元：`ProtocolConverter.Tools.cs`、新增 `ProtocolConverter.ToolChoice.cs`、本文，共 3 个文件。
- 实现：Chat/Responses/Messages choice 与 apply_patch choice 判断归同类 partial；名称解析仍复用 ToolWireNames 原边界，全部原方法体/成员 token 保持，只补非平凡入口中文 XML。
- 冻结：default/auto/any/allowed_tools、指定身份、MCP/未知值/深复制/原错误不变，不新建服务或增加等价包装。

### P0.1d：声明职责文件命名归位

- 状态：已完成，重命名后类型/Tools/完整后端回归通过。
- 单元：`ProtocolConverter.Tools.cs` → `ProtocolConverter.ToolDefinitions.cs`（旧/新路径）、本文，共 3 个文件。
- 实现：剩余声明读取/规范化/写出与原字段留同类 partial，名称/choice 已各有清晰文件；仅补职责说明，不按行数再造薄服务或无业务步骤。
- 冻结：方法体/签名/字段/namespace/静态类保持，csproj 默认编译收录，不改 DI/包依赖/业务或声明形态。

### P0.1R1：Facade 声明规划局部往返退役

- 状态：已完成，先编译CS1503复现，既有类型准备修正后四种等价、全量2733及Canonical582回归通过。
- 单元：`ProtocolConverter.CanonicalFacadeRequestNormalization.cs`、`CanonicalToolOutputFieldsTests.cs`、本文，共 3 个文件。
- 实现：原 WriteTools→ReadTools→名称规划改为既有 PrepareFacadeToolDefinition 类型准备，保留原字段读取/命名/metadata/执行位置；不恢复旧图默认包装。
- 验证：新增 function/custom、公开/原始wire四种输入，以原字段往返对照完整输出/Name/Namespace/NativeType/WireName和schema引用；该旧适配只在测试做基线，不新增生产算法或行为严格化。

### 2026-12-13：旧请求整图退役与 Tools 职责阶段回归

- 修改：迁移旧请求测试到实际 wire/类型起点，保留完整目标预期、精度/null/角色/字段存在性/MCP/未知function/引用与预算；删除内部 To/FromCanonicalRequest、三种旧整图组装、两个孤立历史投影包装和内部 Mapper.FromRequestGraph。公开 Facade/Converter、真实 wire/严格局部字段边界保持。
- 测试保护：读取矩阵完整固定目标快照先与旧入口/新类型入口对照通过，再退役旧调用；schema required=[]、原Responses声明缺失description据旧结果固定，不修改生产行为。各原field断言保留，旧同核镜像比较改为独立完整wire快照，分配起点为已归一化Canonical，500KB/64KB/一次必要解析与引用断言均保持。
- Tools：按命名/choice/声明职责归三份同类partial；8+4方法由SDK Roslyn解析成员整体移动，写入前语法及全部原成员token相等，原方法体/字段/namespace/可见性/签名保留。只增加简短中文XML意图，不引入服务、DI、包或行为兜底，声明文件行数不作为机械拆分依据。
- 先复现后修正：按名扫描误认为List<object>规划包装无消费者，编译CS1503指出Facade声明规划仍使用局部工具图；不恢复旧图包装，改用既有PrepareFacadeToolDefinition。四种function/custom、公开/wire输入对照原字段往返，完整输出/身份/namespace/nativeType/WireName/原schema引用均通过，生产不再作该往返。
- 门禁：迁移前Canonical578通过；Chat/读取19、Responses/Messages17及迁移后Canonical578通过，旧整图入口删除后全量2729通过。新声明等价四例加入后最终完整2733通过（0失败/0跳过），其后仅清理3份spec无用using，再编译Canonical582通过。
- 差异：`git diff --check` 通过，当前155个未跟踪源码/测试/文档路径的no-index whitespace检查无诊断，SDK包裁剪/可空引用/xUnit既有警告保留，不为静态告警修改无关模块。
- 波动记录：Tools/Canonical相关1069项一次旧WebSocket工具注入用例失败；原用例单独原样重跑通过，最终全量2733通过。未改其生产代码/门控/断言/超时，TRX保存于`.tmp/readability-tests/protocol-readability.trx`，不以单测重跑代替全量；极端并发仍建议后续复验。
- 独立单元：每次测试迁移、生产删除和partial移动均按最多3文件说明实施，工具准备2个临时文件+本文为独立单元；临时工具只引用已安装SDK Roslyn，不改产品项目或长期规则。普通测试修订/回归记录不写AGENTS.md。
- 保持与风险：不改变路由、协议参数/default/容错/错误顺序/重试/计费/公开SDK；Raw与局部wire字段并非第二业务内核，必要公开严格边界仍保留。新privatepartial没有新运行层，类型准备消除局部往返但不作吞吐收益承诺；移动仅改变查找路径/调试行号。
- 推荐测试：工具元数据/namespace精确叶名与分隔符、公开Canonical修改/无效枚举错误顺序、未知/标量参数/原始function容器、高精度/巨大schema与调用、MCP结果原错误标记、六方向流工具/usage/终态与取消。现有迭代不替代SSE最终矩阵。
- 未覆盖：三类工具声明/NativeMcp测试仍消费测试专用投影，局部严格字段适配与完整SSE核验、Core/总体验收未完成；真实上游/PostgreSQL/Redis多实例/桌面壳/系统保存未验收。本阶段未改前端，沿此前110Node/699Vitest/58E2E证据，不声称本阶段重跑。目标active，未提交/部署/修改AGENTS.md。

### P2.4.35a：Chat 工具测试直接检查类型声明

- 状态：已完成，14个Chat用例与最终全量2737回归通过。
- 单元：新增 `CanonicalToolAssertions.cs`、`CanonicalChatToolDefinitionTests.cs`、本文，共 3 个文件。
- 实现：Chat 工具测试直接读取 CanonicalToolDefinition；helper 只检查完整原键集合及wire/metadata字段，不构造实际工具图。原JSON预期、原输入不变、apply_patch提示/compat隔离、schema引用和数字精度断言保持。
- 冻结：测试迁移不改生成/解析/提示/参数/命名算法；缺失与扩展键同样检查，不以只比较部分属性弱化原完整形态。

### P2.4.35b：Responses/Messages 工具字段测试类型化

- 状态：已完成，三类共44个完整字段用例与最终全量回归通过。
- 单元：`CanonicalResponsesToolDefinitionTests.cs`、`CanonicalMessagesToolDefinitionTests.cs`、本文，共 3 个文件。
- 实现：直接读取类型声明并检查原完整JSON键/值；错误文字、nativeShell schema、原始声明隔离、参数引用/精度、MCP配置/last-value/ordinal匹配均按原值检查，退役对测试专用图包装的依赖。
- 冻结：不修改生产读取/metadata/容错或原预期，不生成另一份实际工具图；三类共用的 helper 仅是字段断言。

### P2.4.35c：NativeMcp 测试直接类型/生产写出

- 状态：已完成，NativeMcp/Canonical共586项及最终全量回归通过。
- 单元：`NativeMcpProtocolTests.cs`、本文，共 2 个文件。
- 实现：服务器补全直接读取类型声明/原metadata并生成服务器；原native/非legacy身份改为实际type/kind/namespace/name字段断言。缺URL测试走真实Responses工具写出，不再调用测试专用图guard。
- 冻结：原serverLabel/url/authorization/type/name/错误文字与公开ConvertRequest拒绝/写出断言保持；不改MCP请求、权限或容错。

### P2.4.35d：退役工具测试专用图入口

- 状态：已完成，扫描无外部消费者后清理，相关590项与全量2737回归通过。
- 单元：`ProtocolConverter.ToolDefinitions.cs`、`ProtocolConverter.Mcp.cs`、本文，共 3 个文件。
- 实现：三类工具包装/ProjectCanonicalToolDefinition及三个MCP图guard的测试消费者均迁移，扫描仅定义/相互调用；删除死包装，保留真实类型读取、最终服务器/工具metadata写出与错误规则。
- 冻结：不删实际 TryCanonicalMcpToolToResponses/Anthropic 或公共 API，先44/586相关用例验证，再清理；原完整JSON预期/原字段/引用/精度保持。

### P2.4.36a：strict 类型工具局部往返契约

- 状态：已完成，新增四种特征/相关68项先在原实现通过，再在直接类型准备与全量回归通过。
- 单元：`CanonicalToolOutputFieldsTests.cs`、本文，共 2 个文件。
- 方案：function/custom、公开/wire输入先对照当前 ReadTools(typed,false) 与原局部字段往返，固定完整公开JSON/输出字段、namespace/叶名/未知metadata与严格读取后wire为空。
- 冻结：先测试原实现，不修改字段权威性、public JSON数值转换、Raw规则或容错；后续仅替换生产冗余WriteTools→ReadTools，不新增另一算法。

### P2.4.36b：strict 类型工具直接准备

- 状态：已完成，相关590项与完整2737项回归通过。
- 编码单元：`CanonicalModelMapper.cs`、`ProtocolConverter.CanonicalFacadeRequestConversion.cs`、`ProtocolConverter.CanonicalFacadeRequestNormalization.cs`，共3个文件；本记录为独立文档单元，仅修改本文。
- 实现：既有 PrepareFacadeToolDefinition 增加明确读取模式，ReadTools(typed,false) 直接准备，不生成工具图；两个method-group改为显式原wire模式，保留原顺序/数据。
- 冻结：不新增默认包装/算法，保留类型权限/原public JSON数值转换/Raw/namespace/未知metadata，四种特征以原字段边界对照验证；内部helper参数不影响公开SDK。

### 2026-12-13：工具测试图退役与 strict 工具准备阶段回归

- 修改：三类工具完整JSON预期转为类型声明wire/metadata全部键值检查，新增helper仅做断言，不构造实际工具图。原输入不变、schema引用/隔离/precision、apply_patch/compat、MCP匹配配置/last-value/ordinal均保持；NativeMcp URL拒绝走真实Responses写出，服务器补全直接检查类型/metadata。
- 生产清理：删除三类测试专用工具包装与ProjectCanonicalToolDefinition，三个MCP图guard仅互相/测试调用亦删除；保留实际类型工具读取、MCP转换/服务器构造与公开API，原错误/权限不变。
- 局部适配：typed,false 原WriteTools→ReadTools改为既有字段准备读取模式；4种function/custom、公开/wire特征先在原路径通过，再验证直接路径的完整public JSON/输出字段、叶名/namespace/metadata/wire清空与InputSchema。旧字段对照仅留测试作基线，生产不再使用该往返。
- 预算/边界：测试迁移、清理各单元最多3文件，strict生产接入3文件后独立文档归档1文件，不加薄服务/默认工具包装/兜底或依赖。保留JSON和Raw的必要公开严格边界，不借优化改变数字转换或错误行为。
- 验证：Chat14、三类完整44、NativeMcp/Canonical586、原strict/字段相关68、直接准备后相关590项均通过；最后完整后端2737项通过（0失败/0跳过），新增4个strict特征，无原用例发现范围删减或预算放宽。TRX为`.tmp/readability-tests/tool-fields-readability.trx`。
- 差异：退役工具包装/图guard/typed,false往返后扫描无定义或调用残留；`git diff --check`通过，当前156个未跟踪源码/测试/文档路径no-index whitespace检查无诊断，既有SDK/可空/xUnit告警保持。
- 工具修订：删除包装的apply_patch首次上下文不匹配未写入，按实际默认参数/变量核对后正常删除；没有根据不完整片段修复业务。新的strict模式改变method-group形状，两个生产调用显式原参数，不新增等价重载。
- 保持与风险：wire名称/metadata和原公共转换签名保留；完整字段assertion核对未知键，不只看主要属性。type preparation仍用原CreateRequestToolDefinition，只删中间结构，不作吞吐/分配收益承诺；严格消息局部字段投影仍需单独核验，不能由工具直读推出全部中介/流式完成。
- 推荐测试：未知/标量schema与MCP服务器字段、raw覆盖/namespace含分隔符、公有Canonical手工修改/错误顺序、超大schema/arguments/metadata、六方向tool/usage/部分帧/取消/终态，重复工具/重试与多实例。
- 未覆盖：真实上游/PostgreSQL/Redis/多实例/桌面壳/系统保存未验收；前端无改动沿此前110Node/699Vitest/58E2E及采样专项证据，不声称本阶段重跑。严格消息边界/SSE/Core与总体最终核验继续推进，目标active，未提交/部署/修改AGENTS.md。

### P2.B1：必要严格消息 wire 边界核验

- 状态：已完成，4 种新增边界特征及最终全量 2767 项回归通过。
- 单元：`CanonicalModelMapper.cs`、`CanonicalRequestFieldReaderTests.cs`、本文，共 3 个文件。
- 方案：固定wire/扩展覆盖、未知字段/缺失mask、整批调用验证先于早先无效role、最终无calls字段仍验证、缺role默认与被mask的坏name。仅添加中文意图说明，不改算法。
- 原则：该局部投影是已冻结的公开严格字段/错误顺序边界，不是第二转换内核；不能用普通类型复制绕过wire/扩展覆盖或改为逐消息验证。保留必要边界符合原方案，不以减少Dictionary为验收目标。

### P2.S8a：六方向 Frames 边界矩阵

- 状态：已完成，新增 26 项先在原文件名下通过，流专项 580 项及最终全量通过。
- 单元：新增 `CanonicalStreamBoundaryTests.cs`、本文，共 2 个文件。
- 方案：六方向生产Frames单内核验证Unicode文本/模型/终帧/原生响应形态、普通坏帧/心跳容忍、来源失败无成功终帧、取消传递并释放在途source；另固定两种来源Messages跳过start仍输出text/stop。
- 冻结：不改已验收状态机/完成标记/坏帧策略；四个非Responses目标的孤立UpstreamCompleted字段仍保持原false，生产外部capture另负责来源完成校验。Channel/TCS控制取消，不新增sleep或生产钩子；原工具/usage/序号/索引/错误/HTTP矩阵继续复验。

### P2.S8b：Chat→Responses 文件与状态意图

- 状态：已完成，流专项 580 项及最终全量通过。
- 单元：`SseStreamConverter.Chat.cs`→`SseStreamConverter.ChatToResponses.cs`（旧/新路径）、本文，共 3 个文件。
- 实现：文件名明确来源与目标，补兼容行入口/类型Frames状态所有权中文XML，方法体/签名/默认值保持；扫描无旧路径构建/测试依赖。
- 冻结：不删除必要公开默认/解析/序列化入口，不更改工具/usage/序号/索引/完成/取消或缓冲。26项方向边界已在重命名前通过。

### P2.S8c：Messages→Responses 文件与状态意图

- 状态：已完成，流专项 580 项及最终全量通过。
- 单元：`SseStreamConverter.Messages.cs`→`SseStreamConverter.MessagesToResponses.cs`（旧/新路径）、本文，共 3 个文件。
- 实现：明确方向文件名，补行兼容/类型block/emitter职责中文XML；方法体、默认/可见性/签名保持，无旧路径构建/测试依赖。
- 冻结：不统一重复start/工具/thinking/MCP/完成语义，保留捕获/预算/取消及公开必要重载。

### P2.S8d：Chat/Messages 交叉目标状态说明

- 状态：已完成，流专项 580 项及最终全量通过。
- 单元：`SseStreamConverter.ChatToMessages.cs`、`SseStreamConverter.MessagesToChat.cs`、本文，共 3 个文件。
- 实现：补Frames状态所有权/目标索引与关闭/重复start/usage/兼容入口职责中文XML，不改变任何方法体、参数、捕获/缓存或帧顺序。
- 冻结：原孤立完成标记差异、来源block与目标生命周期不机械统一，公开必要入口保留。

### P2.S8e：Responses 来源两目标状态说明

- 状态：已完成，流专项 580 项及最终全量通过。
- 单元：`SseStreamConverter.ResponsesToChat.cs`、`SseStreamConverter.ResponsesToMessages.cs`、本文，共 3 个文件。
- 实现：补共同类型工具事实与各目标delta/block/恢复/MCP语义中文XML；原代码与参数/原始片段/响应快照不动。
- 冻结：Chat拒绝native MCP与Messages use-result不统一，finish/status/终帧/输出索引/来源格式保持，必要兼容入口保留。

### P2.S8f：生产流方向与完成证据说明

- 状态：已完成，流专项及最终完整后端通过，生产 capture/方向装配随 Core 回归验证。
- 单元：`SseStreamConverter.cs`、`ProxyStreamService.Conversion.cs`、本文，共 3 个文件。
- 实现：只补ConvertedStreamResult完成标记、capture校验与六方向调度中文XML；客户/上游元组方向明确，生产直接调用Frames并包装原错误。
- 冻结：原完成标记未填充、capture终帧拒绝、skip/续接/usage/预算/取消装配保持，不改Core业务或插入新状态/兼容字符串层。

### P1.3：响应方向与公开兼容说明

- 状态：已完成，参数注释经 P1.3R 纠正，命名参数六方向及最终全量通过。
- 单元：`ProtocolConverter.cs`、`ProtocolConversionFacade.cs`、本文，共 3 个文件。
- 实现：中文XML明确旧 `ProtocolConverter.ConvertResponse` 的 `sourceProtocol=客户`、`targetProtocol=上游`，参数沿请求方向保留；强类型 Facade 的 `sourceProtocol=上游`、`targetProtocol=客户` 按响应流向命名。原模型/结构化输出/工具映射以及通用deep-copy/owned浅根所有权保持。
- 修订与冻结：D10保留公开参数名/顺序/签名，不自动重命名破坏仓外命名调用；角色通过文档明确，不改变方法体、Raw/错误/模型恢复语义或任何调用。

### P1.3R：旧响应入口参数注释纠正

- 状态：已完成，命名参数六方向契约先通过，注释纠正后完整后端 2767 项再次通过。
- 单元：`CanonicalMigrationContractTests.cs`、`ProtocolConverter.cs`、本文，共 3 个文件。
- 最小复现：旧入口 `ConvertResponseCore` 按 `targetProtocol` 读取上游，按 `sourceProtocol` 写出客户；新增注释却写成相反方向。现有六方向响应契约改为命名参数调用，全部 6 项在修正前通过，确认应修正文案而非业务。
- 实现：仅修改两个 XML 参数说明，保留 Facade 正确的响应流向注释；测试原输入、完整输出、usage、工具和隔离断言不变。
- 风险与推荐：两种公开入口的命名约定不同，后续调用仍须区分；建议保留六方向命名调用和同协议/owned 契约。不改公开签名，不修改 `AGENTS.md`。

### V1：Core 与总体范围最终核验

- 状态：已完成；本收尾单元仅更新本文 1 个文件，不再改动生产代码。
- 目标：按原 C/P/F 编号核对实际落点及冻结契约，归档最后的严格消息、流方向和响应参数说明；不以行数、文件存在或单方向测试代替总体验收。
- 风险：仓内测试无法证明真实上游、真实数据库、分布式租约或桌面壳全部行为；这些明确列为验证缺口，不扩大实施授权。

| 原范围 | 最终落点与结论 | 验收证据 |
|---|---|---|
| C0 / F0 | 诊断兼容薄层删除；七端点 API query 显式绑定；纯清理及前端 Query 现状修订 | 真实 HTTP 绑定、诊断日志、前端门禁 |
| C1 | 创建/更新/合并导入共用已校验字段赋值，身份和初始化保留各入口 | 8 项 HTTP 特征及渠道/路由回归 |
| C2 | Execution 请求编排与 Attempts 单次执行分离；attempt 事实及完成/直接日志字段收敛 | Proxy/Failover/日志/流/容量/预算/取消，全量复验 |
| C3 | Catalog 导入导出、计价、缓存、计划、目录、CRUD 按同类 partial 职责归位 | Catalog/同步/计价/导入回归；事务与缓存策略不变 |
| C4 | Runtime 命名阶段、WebSocket 显式会话和命令、Native index 租约与 manifest IO | 生命周期、流、注入、中断、存储和故障注入回归；原状态字符串/磁盘格式保留 |
| C5 | Statistics 聚合职责与窗口构造收敛；Diagnostics 值输入和完成事件收敛 | SQLite 窗口/范围、诊断真实状态/次数、观测回归 |
| P0 | Tools 名称/声明/choice 职责归位；Responses 出站 Emitter 唯一；反向 JSON 规则共享 | 工具完整字段、序号/索引、启动/停止、JSON 特征 |
| P1 / P2 非流式 | 三协议直接读写 Canonical；旧整图、历史算法、工具测试专用图退役；公开/owned/Raw 必要适配保留 | 六跨协议/三同协议、工具/多模态/usage、精度/引用/分配、错误顺序及命名参数契约 |
| P2 流式 | 六方向生产 Frames 使用类型状态/工具事实；来源规则与目标生命周期独立 | 流专项 580 项、新增26项正常/坏帧/失败/取消/skip-start边界及全量 |
| F1 | 五页面共享草稿放弃确认，页面仍持有 dirty/提交和关闭动作 | 单元、组件、路由/注销/401 E2E |
| F2 | Channels 展示拆分、列/选择/编辑/发现/映射状态归位，计划内 TS 完成 | 状态/组件、POST/PUT/DELETE/诊断SSE/定价/批量编辑 E2E及跨布局采样 |
| F3 | Logs 详情/筛选/双形态列表展示归位，核实纯透传退役，TPS迁 TS/Vitest | 原筛选/URL/代次/详情、TPS、桌面/移动 E2E |
| F4 | Catalog Toolbar/Table/Import 展示归位，共享编辑器 TS，五类业务提示交页面 | 两消费者共享编辑器、完整字段/草稿、分页/全选/导入/提示 E2E |

原候选类名和行数只是职责示意，未据此制造额外服务、DI、万能流状态机或全站 Query；P0.4 仅共享已证实相同的 JSON 规则，来源完成/MCP/捕获差异继续独立。必要公开 Events/默认/解析入口沿 D10 保留，不视为第二转换内核。C4 状态字符串评估后保持原格式，未将类型迁移扩大为协议变更。

### 2026-12-13：最终回归与完成记录

- 修改：收尾新增 4 种严格消息特征和 26 项六方向流特征；两个 SSE 文件按来源/目标命名，六方向状态/兼容入口/生产 capture 补中文说明；响应参数方向说明经既有六方向命名调用验证后纠正。其他 C/P/F 单元按上述矩阵及此前独立记录验收。
- 后端：`dotnet test opencodex_proxy/tests/OpenCodex.Api.Tests/OpenCodex.Api.Tests.csproj` 完整 2767 项通过，0 失败、0 跳过；注释修正前后各跑一次完整项目，最后结果保存在 `.tmp/readability-tests/final-readability.trx`。流专项 `.tmp/readability-tests/sse-readability.trx` 为 580/580；命名参数专项 `.tmp/readability-tests/response-direction-readability.trx` 为 6/6。
- 前端：重新运行 `npm run check:frontend`，lint、应用/e2e 类型、Node 110/110、Vitest 699/699、生产构建全部通过；重新运行 `npm --prefix frontend run test:e2e` 为 58/58，无失败，无重试放宽。报告在 `.tmp/playwright/report/index.html`。
- 视觉：最终 E2E 更新 Channels 批量/发现/映射、Logs 列表/筛选/详情、Catalog 页/编辑器/导入的桌面与移动截图。再次查看 Catalog 桌面页和移动导入、Logs 移动日志、Channels 移动批量编辑，采样未见文字/操作重叠；不据此声称所有 viewport 已人工检查。截图保留在 `output/playwright/`，不作为产品源码。
- 差异：`git diff --check` 通过；159 个当前未跟踪的源码/测试/文档文件逐个 no-index whitespace 检查通过。旧整图/工具包装/旧 SSE 文件路径/旧 TPS JS 路径扫描无生产或测试残留。原 SDK 包引用、可空、xUnit 和 Rollup 注释警告保留，不改无关模块。
- 行为与潜在问题：未改变公开签名、路由/query、权限、排序、预算、failover、计价/缓存、导入、SSE 终态或状态持久化格式；原有容错及两个响应入口的命名差异保留。重构降低职责查找成本，不承诺吞吐改善，不将剩余长方法/未知扩展极端组合视为已消除。
- 推荐测试：发布前重点复验六方向并行工具/大参数/usage/重复终帧、已输出后异常及取消、WebSocket 注入与断连、Native store 并发和磁盘损坏、旧版覆盖导入/峰谷计价、共享编辑器两消费者与脏关闭。
- 未覆盖边界：真实上游、真实 PostgreSQL/Redis、多实例/分布式租约、真实桌面 Tauri 关闭、操作系统剪贴板/保存和极端大负载并发没有验收；仓内 SQLite/mock/临时 HTTP 流不能替代这些。它们作为平台验证建议或原排除专项保留，不自动部署、连接线上或修改数据。
- 完成结论：本轮已批准的行为保持型可读性调整及必要仓内回归、中文注释、文档更新均已完成，无既定单元待实施；目标可标为 complete。没有自动提交、发布、部署或修改 `AGENTS.md`，用户原有工作树变更保留。

## 本次文档化的检查与边界

本节记录最初保存方案时的检查，不代表后续实施未运行测试；实施状态和结果以“实施记录”为准。

### 已完成的文档工作

- 保存原方案六册结构、C/P/F 编号、目标、波次和五个原始待决策问题。
- 补充主要代码路径、职责边界、测试入口、完成定义和单元模板。
- 明确审阅修订：Logs 非纯透传、query 绑定、现有 attempt 日志入口、文件预算、toast 与类型迁移契约。
- 区分已核实事实、原方案历史估算、建议目标和待确认事项。

### 潜在问题

- 本文是指定提交的快照；仓库继续变化后，行号、文件数和调用链需在开工前重新核对。
- 新类、组件和方法名是候选，不代表必须创建，不能据此制造无意义抽象。
- 现有未实施事项文档包含其他业务缺陷；本方案不能覆盖或替代那些决策。

### 推荐的文档检查

- 检查相对链接、已存在文件路径、任务编号和测试脚本是否准确。
- 检查原方案所有单元均有落点，没有将建议误标为已批准或已实施。
- 开工前检查最新 git diff、对应实现与现有测试，重新确认实际文件清单。

### 尚未覆盖的验证

- 本次未执行后端或前端测试、构建、Playwright、线上验证、数据库访问。
- 未复算全库源文件数量、注释覆盖率或所有方法长度，未进行逐文件全库审计。
- 未证明所有候选重复逻辑都完全等价；实际提取前仍需读实现并比较测试。
- 未确认任一重构单元的最终设计、全部文件预算、工期或发布计划。

**本轮已批准范围已实施并完成仓内验收；后续平台验证与排除专项不因本轮完成自动获得实施授权。**

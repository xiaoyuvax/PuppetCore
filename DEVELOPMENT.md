# Puppet.Core 开发指南（供 AI Agent 阅读）

> 本指南的阅读对象是 **AI Agent**，不是人类开发者。所有原则、边界、规范都以"Agent 如何高效、安全地使用并迭代此框架来调试宿主工程"为准绳。开始使用前先通读全篇。

> **说明**：下文所有接口、代码与工具链描述均**以 C# / .NET 环境为例**。移植到其他语言时，请将相应概念替换为你所用语言的等价物（如反射→内省、`PuppetHttpServer`→本语言 HTTP 栈、WinForms 控件树→对应 GUI 工具包）；移植方也可直接更新本指南。

> **English abstract (non-normative)** — This is the canonical, Chinese-language guide for AI agents using and iterating Puppet.Core. It covers integration modes, runtime endpoints, the Actionize paradigm, multi-agent coordination, security, and field-tested pitfalls. Porting to another language is intentionally free-form: this document is a reference example, not a frozen spec; the interface and examples use C#/.NET, and porters should substitute their own language's equivalents and may update this guide. See [README.en.md](README.en.md) for an English overview.

## 库概述

* 名称：Puppet.Core

* 目标框架：net9.0 / net10.0

* 用途：为宿主应用的任意类型/对象提供 Agent 可操控的 WebApi 接口——自动生成能力描述，支持运行时状态查询与方法调用。在 .NET 实现中即任意 .NET 类型（含 WinForm 窗体），能力描述经反射生成。

* 定位：**这是 agent 的工具，不是给开发者用的库**。代码不追求开发者友好性，只追求 agent 友好性。Agent 在使用中根据需要主动维护与迭代本框架。

## 子项目

* Puppet.Core：通用核心（接口、序列化、描述、注册表、Web 端点、内建 Web 服务器、使用日志、Console 进程诊断）

* Puppet.Core.WinForms：WinForm 专用（控件树遍历、控件操作 Click/Text/Select）

Console 诊断扩展位于 `Puppet.Core/Extentions/ConsolePuppetExtensions.cs`，使用 `Puppet.Core.Extentions` 命名空间；仅描述进程状态，不提供 stdin/stdout 交互或环境变量枚举。

## 核心接口

### IPuppet

* `string AgentAccessKey { get; }` — Agent 访问密钥

* `Common.Logging.ILog AgentLog { get; }` — 宿主实例日志（WimaLogger 实现 ILog，可直接返回）

* `string AgentInstanceName { get; }` — 实例唯一名

### 特性

* `[PuppetIgnore]` — 不暴露给 Agent 的成员（密钥/句柄/内部状态等）

* `[PuppetExpose]`（可加 `Reason = "理由"`）— 把非 public 成员（方法/属性/字段/事件）列入 `/agent/describe` 的广告清单（可见度/焦点，非访问授权）

* `[PuppetDescription("描述")]` — 补充/覆盖描述

> 成员可访问规则：`public` 优先，`non-public` 同样可访问（属性/字段/方法一致），仅 `[PuppetIgnore]` 排除——Agent 知道成员名/路径即可读/写/调用，无需标注。可见度规则与之解耦：`/agent/describe` 仅广告 `public` + `[PuppetExpose]` 成员，避免内部成员噪声。`[PuppetIgnore]` 优先级最高：既不广告、也不可访问。

### 枚举

* `DescribeFormat` — Json / Markdown

* `InfoSource` — Reflection / HumanSummary / PuppetDescription（描述信息可靠性）

## 集成模式

### 模式 A：极简注入（宿主已有 PuppetHttpServer 子类）—— 推荐

1. 实现 IPuppet（3 属性）
2. 构造时 `this.Register()`，关闭时 `this.Unregister()`
3. 重写 `ProcessWebRequest` 并在其中注入 `PuppetWebHandler.TryHandle(ref req)`

```csharp
public override WebResponse ProcessWebRequest(WebRequest req)
{
    base.ProcessWebRequest(req);
    if (PuppetWebHandler.TryHandle(ref req)) { req.Response.OutputCompressed(); return req.Response; }
    // ... 原有端点处理
    return req.Response;
}
```

### 模式 B：内建服务器（宿主无 Web 服务器）

```csharp
PuppetKeyVault.SetKey("your-secret");
new PuppetWebServer().Start("0.0.0.0:9090");
```

**端口冲突自动顺延**：`Start` 先独占试绑目标端口，被占用就顺延到下一个（最多 10 个）；实际监听地址读 `server.Endpoint`，全部被占用返回 `false`。重复调用 `Start` 会先停掉上一次监听。外部工具以实际端口为准（`/appagent/*` 发现档案记录的是真实 endpoint）。

WinForm 宿主需 `/agent/control` 控件端点时，用 WinForms 包扩展挂接：

```csharp
new PuppetWebServer().UseFormControls().Start("0.0.0.0:9090");
```

`/agent/control` 覆盖 **Control 树 + ToolStripItem**：工具栏按钮、菜单项、下拉子项都不是 `Control`，纯控件树遍历不到（1.4.x 起一并进 `GET /agent/control` 的 `controls` 列表，可 `action=click`/`gettext`；`[PuppetIgnore]` 对条目同样生效）。控件名即 Designer 字段名。

**辅助 UI 根节点**：脱离 Form 控件树的 surface（如托盘 `NotifyIcon.ContextMenuStrip`）可由宿主显式注册，关闭时释放注册句柄：

```csharp
IDisposable trayMenuRoot = form.RegisterAuxiliaryUiRoot("trayMenu", notifyIcon.ContextMenuStrip);
```

- `GET /agent/control/roots?name=<Form>` 列出已注册根节点及可见状态/边界。
- `GET /agent/control?name=<Form>&root=trayMenu` 描述该根与其 Control / ToolStripItem 子项；加 `ctrl=<name>` 读取单项。
- `POST /agent/control?name=<Form>&root=trayMenu&ctrl=<name>&action=click` 操作具名子项；省略 `ctrl` 指向根本身。
- `GET /agent/control/capture?name=<Form>&root=trayMenu` 用 WinForms `DrawToBitmap` 返回该根自身 PNG，不读取桌面。

注册是显式且按 owner Form 隔离的；不改变既有控件树枚举，也不自动扫描任意弹窗。ToolStripItem 若要通过 `ctrl` 稳定操作，宿主应设置唯一 `Name`。

`PropertyGrid` 额外支持 `POST /agent/control?...&ctrl=<网格>&action=rows`：按行导出 `label`/`property`/`type`/`value`/`display`/`standardValues`，其中 `display` 与 `standardValues` 走 `GridEntry.GetPropertyTextValue`，与下拉列表实际显示的文本同源——用于验证"这个属性可调哪些值"，无需真实点开列表（`PropertyGridView.PopupEditor` 会进 `DoModalLoop` 模态循环，且列表是独立顶层窗口，`CaptureAction` 的 `DrawToBitmap` 截不到）。

其他自定义端点用 `UseHandler(req => myHandler.TryHandle(ref req))` 挂接（先于内建 `/agent/*` 执行）。

### 模式 C：双服务器（端口隔离）

```csharp
PuppetKeyVault.SetKey("your-secret");
var host = new MyServer(); host.Start("0.0.0.0:80");
new PuppetWebServer().Start("0.0.0.0:9090");
```

## 运行时端点

请求头一律：`Authorization: Bearer <key>`

JSON 响应统一带 `Content-Type: application/json; charset=utf-8`（A 面 `/agent/*`、B 面 `/appagent/*`、`/mcp` 与 WinForms `/agent/control` 一致），客户端可直接按 UTF-8 解码。

### 核心端点（需实例密钥或全局密钥）

| 端点                   | 方法   | 说明                                                                    |
| -------------------- | ---- | --------------------------------------------------------------------- |
| `/agent/registry`    | GET  | 条件查询实例列表（仅全局密钥；type/tags/includeInternal/activeWithin/keyword/offset/limit） |
| `/agent/state`       | GET  | JSONPath 查询运行时状态（`path`/`include`/`exclude`）                          |
| `/agent/get`         | GET  | 按点分路径读单属性（`path`，如 `SelectedStateName`）——优先使用；批量用 `paths=A,B,C`（逗号分隔）一次取多个 → `{ok,results:[...]}`；属性名写错时返回 `candidates`（该类型的可读成员名，最多 12 个），直接据此纠正 |
| `/agent/set`         | POST | 按点分路径写属性，触发对应 UI 事件（body: `{path,value}`）                             |
| `/agent/describe`    | GET  | 获取实例 schema（`format=md\|json`；`section=methods\|properties\|fields\|hints\|state` 精简体积；`own=1` 只列本类型声明成员，滤掉 WinForms 基类继承属性/字段；`values=1` 为属性附加当前值，仅简单类型，读失败留空） |
| `/agent/invoke`      | POST | 调用方法：`?name=X&method=Y`，body = JSON 数组 args\[]                        |
| `/agent/logs`        | GET  | 读取 logger 缓冲（`name` 可不填列出全部 logger 名）                                 |

### 元端点（仅全局密钥）

| 端点                   | 方法   | 说明                                                                    |
| -------------------- | ---- | --------------------------------------------------------------------- |
| `/agent/usage`       | GET  | 使用率摘要：各功能类别调用次数 + error 数（供优化/清理由）                                    |
| `/agent/docs`        | GET  | 读取内嵌的 DEVELOPMENT.md（与运行中程序集版本一致）                                      |
| `/agent/key/refresh` | POST | 刷新全局密钥                                                                |

### 多 Agent 协调端点（仅全局密钥）

| 端点                       | 方法   | 说明                                                                    |
| ----------------------- | ---- | --------------------------------------------------------------------- |
| `/agent/book`           | GET  | 查询所有 Agent 状态（`includeStale=true` 包含超时未心跳者）；响应另含 `chat`（对话概况：条数、参与人数、首末时间、最后一条） |
| `/agent/book/heartbeat` | POST | 显式心跳，Body: `{id, purpose?, op?, waitEst?, site?, lockMode?, note?, say?, sayTo?}`（`help`/`helpTo` 为旧名别名） |
| `/agent/book/release`   | POST | 正常关闭前检查/等待，Body: `{id, waitForOthers?, timeoutSec?}` → `{canShutdown}` |
| `/agent/chat`           | GET  | 本次应用启动以来的对话历史；`tail=N`（默认 20，0=全部）、`since`/`until`（`yyyy-MM-dd HH:mm:ss` 或 ISO）、`q=<关键字>`、`from=<agentId>`、`to=<agentId>` |
| `/agent/lock/acquire`   | POST | 获取建议性锁，Body: `{site, mode:"Read|Write", timeoutMs?, agentId?}`    |
| `/agent/lock/release`   | POST | 释放锁，Body: `{site, agentId?}`                                         |
| `/agent/lock/status`    | GET  | 查询锁状态，`?site=*` 返回全部，`?site=Form1.btnSave` 返回单个；每条含自然语言 `lock`，单个响应另含 `lockText`（数字 `Mode` 仅向后兼容） |

### 运行时元信息端点

| 端点                   | 方法   | 说明                                                                    |
| -------------------- | ---- | --------------------------------------------------------------------- |
| `/agent/capabilities`| GET  | 查询当前 PuppetCore 运行时能力（版本、源码/NuGet、功能支持矩阵）                 |
| `/agent/hints`       | GET  | 查询 `[PuppetHint]` 提示，`?name=X` 查单实例，不填查所有实例                           |

### 调用约定（重要）

* `/agent/invoke` 的 `name`、`method` 是**查询参数**（中文方法名需 URL 编码），`args` 放 body 的 JSON 数组。

* 优先用 `/agent/get?path=<member>` 读单个值，而非序列化整对象（见「踩坑」）。一次要读多个值时用 `paths=A,B,C`（逗号分隔），返回 `{ok:true,results:[...]}`，顺序与入参一致；只给 `path` 则维持单值旧契约。

* 复杂对象的返回形状是 `value:null` + `type` 非空（**判据看 `type`，不要看 `value`**），`note` 会告诉下一步查哪里。**ListView 条目（`ListViewItem`）的 `note` 专门点名**：`.Text` 是按列宽截断的显示值，真数据在 `.Tag`（实测曾把截断文本当真数据用）。

* `/agent/set` 设控件值即模拟真实用户操作（会触发对应事件），用于测试现场。

* async 方法：invoke 会阻塞等待 Task；无返回值时返回 `null`。

### 透传参数（所有 `/agent/*` 端点均支持，可选，向后兼容）

| 参数 | 类型 | 说明 |
|------|------|------|
| `agentId` | string | Agent 唯一标识（建议 GUID） |
| `agentPurpose` | string | 目的简述（如 "debug login flow"） |
| `agentOp` | string | 当前操作描述 |
| `agentWaitEst` | int | 预估还需等待秒数 |
| `site` | string | 操作站点路径（如 `"Form1.txtName.Text"`、`"Form1.*"`、`"*"` 整实例） |
| `lockMode` | string | `"Read"`/`"Write"`/`"None"` |
| `agentNote` | string | 给其他 Agent 的注意事项（如「不要关闭宿主」「不要操作某 site」）；`agentNote=`（空值）清除 |
| `agentSay` | string | 对话内容（自由文本，任意内容）；`agentSay=`（空值）清除自己最后一条。旧名 `agentHelp` 仍可用 |
| `agentSayTo` | string | 对话目标 Agent Id；省略 = 保留原目标，`agentSayTo=`（空值）= 广播。旧名 `agentHelpTo` 仍可用 |
| `agentDone` | bool | `true` 表示本次是最后一次调用，响应后立即将从 AgentBook 移除（`1` 亦兼容） |

> 每次调用自动更新 AgentBook 心跳，无需额外请求。
>
> **在场同伴自动提示**：AgentBook 里存在其他 Agent 或对话历史时，`/agent/*`（以及 `/appagent/*`）的每个响应都会附带摘要（JSON 对象响应加 `peers` / `peersHint` / `chat` / `chatHint` 字段；Markdown/文本响应追加同内容区块）。每个同伴含：`id`、`instance`、`site`、`doing`、`purpose`、`idleSeconds`、`lastActive`、`estimatedWaitSeconds`、`shuttingDown`、`lock`、`note`、`lastMessage`、`lastMessageAt`、`messageTo`，外加一句话 `summary`（自然语言）；`chat` 只给概况：`messages`、`agents`、`firstAt`、`lastAt`、`last`（最后一条：`seq`/`agentId`/`text`/`to`/`at`）、`summary`。无同伴且无对话时响应不变。想进一步了解详情：`GET /agent/book`（完整会话、注意事项与对话概况）、`GET /agent/chat`（按 `tail`/时间/关键字/收发方查询历史）、`GET /agent/lock/status?site=*`（已持有的锁，含自然语言 `lock`）、必要时先 `POST /agent/lock/acquire`。`lock` 是 Agent **自报**的锁状态（文案为 “reports holding …”），可能与 SiteLock 实际持有状态不同；以 `/agent/lock/status` 为准。对话用任意请求的 `agentSay=<内容>`（可加 `agentSayTo=<agentId>` 定向）；对方会在 `lastMessage`/`messageTo` 看到，历史保留到本次应用退出（内存上限 500 条）。完事用 `agentDone=true` 或 `POST /agent/book/release` 清除自己在场状态（对话历史仍保留）。`/agent/book`、`/agent/chat`、`/agent/lock/status`、`/agent/registry` 等协调/轮询端点未显式给 `agentOp` 时保留上一次真实操作，不会把 `doing` 覆盖成轮询路径（显式 `agentOp` 仍优先）。
>
> **跨版本互通原则（自然语言 + 数学）**：同伴信息里允许数值字段，但字段名必须自解释、可由对方直接计算（如 `idleSeconds`、`estimatedWaitSeconds`）；状态语义用自然语言句子表达（如 `lock: "holds a write lock"`、`summary`）。**禁止**把预定义枚举/数字码当作跨版本契约（如 `status: 1` 表示 Active、`lockMode: 2` 表示 Write）——这类“私有知识”不同版本的 Puppet 未必共享；自然语言与数学才是共享语言。`/agent/book` 里的旧枚举/数字字段仅为向后兼容保留，新调用方不要依赖其具体取值。

## Agent 使用与迭代原则（必读）

1. **框架为 agent 而生**：它服务于 Agent 自动调试，不考虑人类开发者友好性。代码/文档都面向 Agent 高效理解。
2. **Agent 负责维护与迭代本框架**：在宿主工程开发过程中，Agent 按调试需要随时优化框架，确保调试顺利、高效、安全。**防止框架臃肿**——定期用 `/agent/usage` 分析功能利用率，对未使用或低价值的能力予以清理。
3. **操作与观测的分野（两类接口，目的不同）**

   * **操作类接口**：负责模拟用户操作流程以实施调试/测试（同时具备观测能力）。

   * **日志类接口**：负责客观观测。

   * 日志中**与用户共享**的部分保留在代码里；**不与用户共享**的部分在测试完成后清理。

   * 操作类的去留：最终交付时由用户确认后才决定清理或保留（保留便于后续跟踪探测，但必须强化安全性——如密钥设计）。

   * 两类接口都可能贯穿"开发到成果"全周期，管好各自的**时间节点**（引入、稳定、交付清理）。
4. **操作类接口的测试路径原则**：首先不要在宿主工程内部编写/暴露专门的调试代码或方法（如 `XxxForTest()`）。尽可能只通过调用**用户工程本身已有的、面向用户的代码/方法/接口**来模拟用户操作流程，到达测试现场并进行测试。若有**确切的证据**表明此路径无法完成测试，则可考虑撰写专用于测试的“钩子”来实现调试和测试目标，直至任务达成。测试完成后，相关“钩子”应适时清理；所有相关“钩子”成员**必须标注 `[PuppetTest]`**。`PuppetTestAttribute` 仅作标记，没有具体功能代码，不改变成员的暴露或调用规则。
5. **接口暴露原则**：Agent 可直接访问成员（含非 public，唯 `[PuppetIgnore]` 排除），无需用户授权；`[PuppetExpose]` 仅用于把成员加入 `/agent/describe` 广告清单以提高可见度。**前提**：不改变宿主原定设计行为或表现。`[PuppetExpose]` 与 `[PuppetHint]` 可长期保留供后续使用，无需清理，直至统一清理节点或用户显式要求清理。
6. **遇到调试能力上限时的处置**：Puppet 的能力边界不是终点——先看宿主是怎么引用本框架的：

   * **宿主以源码/项目引用（`ProjectReference`）引用 Puppet**：Agent 应评估能否**直接扩展 Puppet 的能力**来打通调试（新增/调整 `/agent/*` 能力、`/agent/control` 控件动作、`CaptureAction` 之外的观测手段、UI 基础 action 等），而不是在宿主里堆调试钩子；新增能力要保持通用（不绑定具体宿主），并补齐测试、按本仓库流程升版与提交。
   * **宿主以 NuGet 包引用 Puppet**：本地改框架宿主也拿不到，应向 **PuppetCore 的 GitHub Issue 页**（<https://github.com/xiaoyuvax/PuppetCore/issues>）提交问题，写明宿主平台、触发场景、期望能力与现有替代方案的不足，由框架侧评估实现后随版本发布。
   * 判定方式：检查宿主工程文件里是否出现对本仓库项目的 `ProjectReference`。有即可改源码；没有（只有 `PackageReference`）即按 Issue 通道处理。
   * 扩展前先确认"点开/操作 UI"是否真的必要：部分交互（模态循环、独立顶层窗口、GPU 画面）本身不可截图或会阻塞调用，此时**读取同一数据源**（如控件/网格的候选值、模型的转换器输出）往往比模拟点击更可靠，也应优先做成通用能力。

## 安全

* 密钥由源码端控制，可运行时刷新（`PuppetKeyVault`）。**不要把密钥写进日志**。

* `[PuppetIgnore]` 显式屏蔽敏感成员（密钥、句柄、内部状态）。

* 内部后台实例注册时标记 `internalOnly: true`，默认不进入查询结果（显式 `includeInternal=true` 才可见）。

* 强化密钥设计（含日志接口的鉴权）。交付时若保留操作类/日志类，务必复核安全性。

## 模态框包裹范式（ModalPlan，1.4.1）

`Puppet.Core.AppAgent.ModalPlan<TResult>` 把「一次模态调用」整体收进一个对象，用一份代码同时覆盖人工与 Agent 两种上下文——宿主包裹**任意**模态框（文件选择器、输入框、自定义窗体）的标准写法：

```csharp
var plan = new ModalPlan<string>
{
    Title = "选择文件",            // = 预置匹配键（与 DialogPreset.Title 精确匹配，区分大小写）
    SafeDefaultAnswer = null,      // Agent 未预置时的安全默认（按该框语义给，如「取消」→ null）
    Show = () => { using var d = new OpenFileDialog();           // 人工上下文：原样真弹窗
                   return d.ShowDialog() == DialogResult.OK ? d.FileName : null; },
    Synthesize = answer => IsCancel(answer) ? null : answer,     // Agent 上下文：答案串 → 本框结果
};
var file = plan.Run();
```

* `Run()` 语义：`DialogBroker.IsActive == false` → `Show()`（与未接入前行为完全一致）；为 `true` → `DialogBroker.Resolve(Title, SafeDefaultAnswer)` 取答案（B 通道 `dialogPresets` 按 `Title` 精确匹配，未预置回落 `SafeDefaultAnswer`）→ `Synthesize(答案)`，**永不弹窗**，HTTP 调用不会因模态框阻塞。
* 答案串是**不透明载荷**：按钮名、文件路径、颜色 hex、`k=v` 都行，宿主认得即可；已应答记入 `DialogBroker.AnsweredSnapshot()`（`dialogsAnswered`）。
* 每种框给一个 `Synthesize`（取消词判定、`|` 分隔解析……），映射逻辑收在计划里，别散进业务代码。
* 覆盖点选一即可，不必全包：文件对话框这类「Agent 走不到 UI 层」的仍可按「宿主工程约束」的 UI/业务分层处理；ModalPlan 适用于**业务层也需要该结果**、且希望 Agent 能按 Title 预置答案的场景。
* 参考实现：VeniceMan `FormMan.PromptForFileName` / `ChooseFiles` / `ChooseFolder`（一个计划覆盖十余个调用点），回归测试 `VeniceMan.Tests/ModalFileDialogTests.cs`。

## 非标第三方控件的调试（通用办法）

自绘/非标控件（自绘按钮、图表、富文本、自定义下拉等）没有标准窗口控件的交互语义：`/agent/control` 点不到、下拉与右键菜单不在主窗体控件树里、截图也未必能看到弹层。通用解法是**用控件自己的 API 走它自己的代码路径**，不模拟全局鼠标键盘：

* **先分类**：原生控件用 `/agent/control`；其余按本节处理。
* **定位**：遍历已打开窗体 + 递归控件树，导出「路径 | 类型 | 名字 | 文本 | 坐标 | 可见/可用」清单；取目标时先按 `Name`、再按可见文本。控件缺 `Name` 时按文本找，有歧义时补 `Name`，不要为测试改业务语义。
* **动作**：优先调用控件公开的点击/选中/赋值 API（`PerformClick` 类方法、`SelectedIndex`/`SelectedValue`、`Text`/`EnterText` 类方法），让事件照常触发；没有公开动作时，反射调用受保护的 `OnClick`/`OnMouseWheel` 等事件入口。受保护成员是非公开契约，升级后需复测。
* **键盘**：不要用全局键盘模拟（抢焦点、不可靠）。把按键消息**定向投递到控件自己的窗口句柄**（Win32：`PostMessage(hwnd, WM_KEYDOWN/WM_KEYUP, ...)`）。只覆盖命名键（Enter/Escape/Tab/方向键等），不产生字符输入；填文字走属性/输入方法。修饰键组合不可靠，不要依赖。
* **滚轮 / 拖拽**：滚轮可从控件自己的事件入口驱动；拖拽仅在确实存在拖拽业务时才模拟按下/移动/抬起，否则直接用属性设目标值（分隔条位置、列宽）更可靠。
* **模态窗口**：调用打开模态框的入口会让本次调用阻塞到窗口关闭。做法是**排队执行点击并立即返回** → 轮询控件树直到窗口出现 → 用同一套动作操作窗口内部 → 关闭（从已打开窗体集合取该窗体后 `Close()`，或点它的取消/确定）。若业务只需要对话框的**结果**、不需要操作界面，优先用上文「模态框包裹范式（ModalPlan）」，一份代码同时覆盖人工与 Agent。
* **弹层类 UI**（下拉列表、右键菜单、提示气泡）：通常是独立窗口，不在宿主控件树里。用控件自己的「展开/选中」状态验证；要验证弹层内容，让宿主把可读内容暴露成属性/方法，不要依赖截图。
* **收尾**：这些只是调试面，不改变业务语义；按「宿主工程约束」优先走既有用户路径，测试钩子仍用 `[PuppetTest]` 标记并在完成后清理。

## 宿主工程约束（Agent 必须遵守）

* **优先通过既有宿主代码路径完成调试和测试**，首先不要编写/暴露专门的调试代码或方法。仅在有确切证据表明既有路径无法完成测试时，才可考虑撰写测试专用“钩子”直至任务达成；相关成员必须标注 `[PuppetTest]`（纯标记，无功能代码），并在测试完成后适时清理。

* 带模态框（OpenFileDialog/SaveFileDialog/InputBox）的事件处理器必须拆分为 UI 层（`_Click`）与业务层（`XxxAsync/Xxx`，标 `[PuppetExpose]`）。UI 层只留对话框交互、光标、错误提示；业务层含完整逻辑，Agent 直接调业务层绕过模态框。业务层本身需要该框的结果（如文件路径）且希望 Agent 可按 Title 预置答案时，用上文「模态框包裹范式（ModalPlan）」。

* 涉及 UI 的状态变更，异步事件完成后需**轮询就绪标志**（如 `/agent/get?path=IsReady`）再走下一步。

* 暴露新成员无需用户授权，前提是不改变宿主原定设计行为或表现；`[PuppetExpose]` 与 `[PuppetHint]` 可长期保留，无需清理。

## 使用日志（观测与分析）

* 框架引入 `WimaLogger` 作为日志体系（`PuppetUsage`）。

* 自动记录：端点命中（`endpoint`）、方法调用（`invoke::<method>`）、实例注册（`registration`）、实例解析（`resolve`）、意外/异常（`error`）。

* 读取明细：`/agent/logs?name=Puppet`（内存缓冲）；同时落盘 `logs/Puppet_*.log`。

* 读取结构化统计：`/agent/usage` → 各功能调用次数 + error 数，据此判断哪些能力该清理/保留。

* 日志只记元信息（类别/调用方/次数），**绝不记密钥与参数值**。

* 该日志是框架级观测，独立于各宿主实例的 `AgentLog`。

## 自进化流程（usage 驱动的能力取舍）

框架的使用率数据（`PuppetUsage` → `logs/Puppet_*.log`）是**长周期被动积累**的持久层，self-test 是**主动验证门**，两者互补。本节定义 Agent 如何据此自主决定接口取舍。

### 接口二分法（评估边界）

| 性质 | 范围 | 判据 | 处置 |
|---|---|---|---|
| **保守性** | `Puppet.Core.dll` 本体：协议层 `Web/*`、生命周期 `PuppetRegistry/AgentBook/SiteLock/PuppetKeyVault`、标注体系（`PuppetIgnore/PuppetExpose/PuppetHint/PuppetDescription/PuppetTest`）、发现 `ActionizePolicy/Describe/*/PuppetCoreCapabilities`、基础件 `PLog/PuppetUsage/AgentContractResolver/IPuppet/OperationResult`、B 面 `AppAgent/*`、`PuppetUiActions` 基类 | 程序集 + 命名空间，机器可判 | **永不进评估**；新增基础件时同步登记进本清单 |
| **功能性** | ① 适配层具体能力（`Puppet.Core.WinForms` 的 action、`Puppet.Core.Wpf` 捕获等）② `Puppet.Core\Extentions\` 便利方法（保守清单唯一例外）③ 宿主暴露面（`[PuppetExpose]`/public 业务成员） | 同上 | 进 usage 评估，按判据取舍 |

### usage 数据链路

1. **采集**：框架自动埋点——`endpoint`（每请求）、`invoke::{类型名}.{方法名}`（每次调用）、`registration`、`resolve`、`error`。
2. **持久化**：**不新增存储**。`logs/Puppet_*.log` 即持久层，每工程独立目录（各宿主视为独立工程）；`Reset()` 仅清内存计数，长周期不清零；要开新观测窗口就删对应日志文件。
3. **聚合**（self-test 结尾自动执行）：glob 本工程 `logs/Puppet_*.log` → 按 `[category]` 聚合 → 长周期累计 counts + error 率；对 describe 全集做差集 → unused。
4. **输出**（self-test 报告末尾固定三段）：
   * `framework usage`：累计调用次数 + error 占比（按次数降序）
   * `unused 候选`：describe 有、counts 无（已过滤保守性清单）
   * `host surface`：宿主暴露成员各自调用情况
5. **判据**：零用且代码无引用 → 打 `[PuppetIgnore]` 试运行一个周期 → 仍无人用则删；低用高 error → 修；高用 → 保。

### 三种部署模式的闭环

| 模式 | 适用范围 | Agent 获取能力的方式 | 演化权限 |
|------|----------|---------------------|----------|
| **源码持有模式** | 单项目、需深度定制框架 | 直接阅读框架源码 + `DEVELOPMENT.md` | 完全自主：可改框架源码、重编译、推演进化 |
| **SKILL.md 统一接入模式** | 团队/组织多项目标准化 | 安装仓库根目录 `SKILL.md`，Agent 自动加载技能 | 仅使用：不改框架、不继承框架类；问题反馈至源码持有方 |
| **NuGet 包模式** | 无源码依赖、稳定版本锁定 | 阅读 NuGet 包内嵌的 `DEVELOPMENT.md` | 仅使用：同 SKILL 模式，框架缺陷需回源码仓修复 |

#### 源码持有模式（Agent 全自主）

* 触发：self-test 报告出现 unused/error 异常，或用户指令「分析使用率」。
* 流程：读报告 → grep 宿主 + 框架源码交叉验证引用 → 决策 → 改 Puppet 源码 → `dotnet build` → TestGround `--self-test` 验证 → 真实宿主复测。若裁掉/新增基础件，同步更新二分法表。
* 定位：TestGround 仅为 demo 与验证平台，**不作为决策依据**；进化主战场是用户真实项目；决策实施后在 TestGround 测试与调整。

#### SKILL.md 统一接入模式（团队标准化）

* 适用：多仓库、多项目需统一 Puppet.Core 接入规范与最佳实践。
* 方式：将仓库根目录 `SKILL.md` 作为技能分发给团队内所有 Agent（如 opencode、Cursor 等客户端的 skill/mcp 配置）。
* Agent 行为：自动加载 skill，按统一约定集成（端口、密钥获取、端点调用约定、自检流程），不持有框架源码、不修改框架行为。
* 反馈回路：宿主 Agent 产出标准化 self-test 报告（usage 三段 + 能力缺口），交源码持有方 Agent 吸纳并决定框架演进。

#### NuGet 包模式（报告交接）

* 宿主 Agent 只有权清理**宿主暴露面** + 识别重复造轮子（该用框架能力却自写的）；不改框架行为、不继承框架类——框架缺陷必须回源码改。
* 框架反馈 = 宿主 self-test 自动产出**标准化报告**（上述三段 + 能力缺口段：宿主 Agent 调试中绕道自实现的地方），交源码持有方 Agent 吸纳。fork 模式同理：源码持有方决定进化，包适用方只能文档反馈。

> **MCP 端点（面向 B 的应用操控）**：上述三种模式均可启用 `/mcp` 端点（JSON-RPC 2.0 Streamable HTTP），将宿主应用暴露为 Agent-ready 服务。此模式**不适合 A 面（Agent 自调试）**，因宿主已编译发布、源码不可改、运行时只读；核心价值是让终端用户的个人 Agent 通过自然语言代理操作应用——**这是 Puppet 让应用变成 Agent-ready 的关键路径**。

### self-test 执行语义

`--self-test` 是**启动参数**，不是运行中事件：`宿主.exe --self-test` → 进程启动 → 跑完自检 → 关闭退出。正常启动（无参数）的宿主完全不受影响。它是「验证门」而非「监控器」；usage 长周期统计靠日志被动积累，验证靠 self-test 主动跑。

## 外接 Web 服务器注意事项

本框架默认使用**内建 Web 服务器**（`PuppetHttpServer`/`PuppetWebServer`，底层 Kestrel 引擎），端点入口参数类型（`WebRequest`/`WebResponse`）由本库自带的 `Puppet.Core.Web` 命名空间提供，不再依赖外部库。
若宿主改用**外部 Web 服务器**（如 Kestrel/ASP.NET），外部框架的请求对象与本框架的 `WebRequest` 类型不同，**必须做对应的类型包装**才能交给框架内的处理过程（`PuppetWebHandler.TryHandle`）。否则端点无法正常读取 `Path`/`Queries`/`Headers`/`InputStream`。

### 从 Wima.Web.Engine 迁移

`PuppetWebServer` 现在继承自本库自带的 `PuppetHttpServer`（`Puppet.Core.Web`），不再继承外部库 `Wima.Web.Engine.WebServerBase`。原来从 `WebServerBase` 得到的成员分两类：

**已保留（PuppetHttpServer 提供）**
- Kestrel 引擎生命周期：`StartWebEngine` / `StopWebEngine` / `WebEngine` / `IsRunning` / `StatusText` / `LastWebServerActiveTime`
- 公共响应头与开关：`AllowCompression` / `AllowCrossDomain` / `AllowHealthCheckPing`（`UseCompression()` / `UseCrossDomain()` / `UseHealthCheckPing()`）
- 请求瀑布入口 `ProcessWebRequest`：补公共头、压缩、跨域预检（OPTIONS→204）、健康检查（`/ping`→200）
- 命名与日志：`InstanceName`、`LogMan`、`UpdateActiveTime()`

**原 Wima.Web.Engine 的能力 —— 未移植**
- 静态文件服务：`WWWRoot`、`AllowDefaultIndex`、`ProcessFileRequest`（默认页 / 目录索引 / 文件输出）
- HTTPS：`WebServerUseHttps`（证书配置、TLS 监听）
- 响应体打包：`WebApiResponseBuilder`、NHttp / MemoryPack 响应体
- `Puppet` 内建服务器只服务 `/agent/*`、`/appagent/*`、`/mcp` 与 `/ping`，**不提供静态文件 / 默认页 / HTTPS**。

宿主若需要静态文件、默认页或 HTTPS，**请自行保留原来对 `Wima.Web.Engine.WebServerBase` 的子类**（静态文件等能力留在子类里），只在它的 `ProcessWebRequest` 里注入 `PuppetWebHandler.TryHandle`（模式 A）或 `PuppetWebServer.UseHandler` 挂到内建服务器，不要把静态文件需求指望在 `PuppetWebServer` 上。

## 多 Agent 协调机制

### 三大注册表职责对比

| 机制 | 管理对象 | 生命周期 | 核心目的 |
|------|----------|----------|----------|
| **PuppetRegistry** | `IPuppet` 实例（窗体、WebServer 等） | 宿主进程存活期 | "被调试的东西在哪/是谁" |
| **AgentBook** | Agent 会话（调用方身份） | Agent 连接期（心跳 5 分钟超时清理） | "谁在调试/他们想干什么/正常关闭握手" |
| **SiteLock** | 站点锁（字符串路径） | 显式 Acquire/Release | "多 Agent 同区域写操作不冲突" |

> **关键**：Puppet.Core 运行在宿主进程内，宿主崩溃 → 所有静态表失效。崩溃重启协商靠外部守护进程/用户，**不在本框架范围**。

### 跨版本互通原则（自然语言 + 数学）

多 Agent / 多 Puppet 版本共存时，**只有自然语言与数学是共享知识**：

- **允许**数值字段，但字段名必须自解释、对方能直接计算——如 `idleSeconds`（距上次调用秒数）、`estimatedWaitSeconds`（对方自己声明的预计剩余秒数）。
- **允许**自然语言描述语义——如 `lock: "holds a write lock"`、`summary` 整句。
- **禁止**把预定义枚举 / 数字码当作跨版本契约——如 `status: 1` 表示 Active、`lockMode: 2` 表示 Write。这类映射是当前版本的**私有知识**，别的版本未必知道；一旦版本升级或字段复用，对方会静默误读。
- 旧接口若已发布数字/枚举字段，保留它们只为向后兼容；新字段与新调用方一律使用自解释名称 + 自然语言。

### PLog —— 极简日志转发

宿主已有日志系统（log4net/Serilog/NLog/自研）时，Agent 想同步一份到 Puppet 端观测，**零侵入、零依赖传播**：

```csharp
// 引用 Puppet.Core
using Puppet.Core;

// 原有日志调用点包一层，返回原字符串，inline 语法
UserLogger.Debug(PLog.Fwd(LogLevel.Debug, "login user={0}", userName));
// 等价于：UserLogger.Debug("login user=zhangsan");  // 宿主日志照常
// 同时 Puppet.Core 的 "Puppet.Forwarded" logger 也收到一条 Debug 日志
```

* `PLog.Fwd(LogLevel, string, loggerName?)` —— 返回原 message，不破坏原有格式
* 调试期临时插入，调试完删掉包装即可，业务代码零污染
* 绕过宿主日志级别过滤（宿主设 Info，Agent 仍能收 Debug）

### AgentBook —— Agent 会话注册表

**自动心跳**：所有 `/agent/*` 调用自动更新（透传参数见上表），无需显式调用。

**显式端点**：
- `GET /agent/book?includeStale=true` — 查询在场 Agent
- `POST /agent/book/heartbeat` — 显式心跳（长轮询场景）
- `POST /agent/book/release` — 正常关闭前检查：
  ```json
  { "id": "agent-guid", "waitForOthers": true, "timeoutSec": 30 }
  ```
  返回 `{ "canShutdown": true }` 表示无其他活跃 Agent，可安全关闭进程；`false` 则建议不关或继续等待。

**AgentInfo 字段**：`Id`、`Purpose`、`Operation`、`EstimatedWaitSeconds`、`Status(Active/Idle/ShuttingDown)`、`RegisteredAt`、`LastHeartbeatAt`、`PuppetInstanceName`、`CurrentSite`、`CurrentLockMode`、`Note`、`LastMessage`、`LastMessageAt`、`MessageTo`。`GET /agent/book` 另为每个 Agent 附自解释字段 `idleSeconds`、`lastActive`、`shuttingDown`、`lock`、`lastMessage`、`lastMessageAt`、`messageTo`（旧名 `seeksHelp`/`helpUpdatedAt`/`helpTo` 仍输出，等价于这三个），并返回 `chat` 对话概况（最后一条 + 条数/参与人数/首末时间；完整历史用 `GET /agent/chat`）。对话历史只存在内存中，本次应用启动后保留，上限 500 条、单条 4000 字符。`lock` 为 Agent 自报状态（“reports holding …”），实际锁以 `/agent/lock/status` 的 SiteLock 派生结果为准；数字/枚举字段仅为向后兼容保留，新调用方请读这些自解释字段，跨版本更稳。

**在场同伴提示**：`/agent/*` 与 `/appagent/*` 的响应会自动附带其他 Agent 的摘要（详见「透传参数」与「跨版本互通原则」）。`Note` 用于跨 Agent 留言（「不要关闭宿主」等），`LastMessage` 用于对话；两者随每次调用保留，直到被新值覆盖或分别用 `agentNote=` / `agentSay=` 清空。会话结束调用 `agentDone=true`（任意端点）或 `POST /agent/book/release`，其状态立即从所有后续响应中消失（对话历史不随之删除）。

### SiteLock —— 建议性读写锁

**站点** = 字符串路径，示例：
- `"Form1.txtName.Text"` — 单控件属性
- `"Form1.*"` — 整个窗体所有控件
- `"*"` — 整个 Puppet 实例独占

**模式**：
- `Read` — 共享锁，多 Agent 可同时持有（适合 `/agent/get`、`/agent/state` 等只读）
- `Write` — 独占锁，仅单 Agent 持有（适合 `/agent/set`、`/agent/invoke` 非幂等写操作）
- `None` — 无锁（默认）

**协议（约定俗成，不强制拦截）**：
```mermaid
sequenceDiagram
    Agent A->>Puppet: POST /agent/lock/acquire {site:"Form1.btnSave", mode:"Write"}
    Puppet-->>Agent A: {ok:true}
    Agent A->>Puppet: POST /agent/invoke {method:"ClickSave"}
    Puppet-->>Agent A: result
    Agent A->>Puppet: POST /agent/lock/release {site:"Form1.btnSave"}
```

* **建议性**：框架不拦截未加锁的调用，Agent 自愿遵守
* **获取超时**：Acquire 默认等待 5s，超时返回 `{ok:false}`（不自动释放已持有的锁）；释放须显式 `/agent/lock/release`。心跳超时（5 分钟）仅清理 AgentBook 会话，**不**自动释放其持有的锁——长任务请自行释放
* **重入**：同一 Agent 对同一站点 Write 可重入

### PuppetHintAttribute —— 运行时提示

允许 Agent 给类型及其成员添加可查询的提示（避坑、提示、Todo 等），随 `/agent/describe` 返回或单独查 `/agent/hints`。

```csharp
using Puppet.Core;

[PuppetHint("Warning", "此属性修改会触发重绘，频繁调用会卡 UI")]
public string StatusText { get; set; }

[PuppetHint("Gotcha", "调用前必须先 CheckReady()，否则抛异常")]
[PuppetHint("Todo", "后续改为异步版本")]
public void RefreshData() { ... }
```

**特性参数**：
- `category`：分类（`Tip`/`Warning`/`Gotcha`/`Todo`/`Info` 等）
- `text`：注释内容
- `AgentId`（可选）：作者 Agent ID
- `CreatedAt`（可选）：自动填充 ISO8601 时间

**查询方式**：
- `GET /agent/hints?name=MyForm` — 单实例所有提示
- `GET /agent/hints` — 所有实例提示
- `/agent/describe` 的 `Hints` 字段也包含注释

**用途**：Agent 发现坑点/约束时即时标记，后续 Agent 复用，避免重复踩坑。

### PuppetCoreCapabilities —— 运行时能力探测

不同宿主可能引用不同版本/构建的 PuppetCore（NuGet 包 vs 源码引用），Agent 需知晓当前实例具备哪些能力。

**端点**：`GET /agent/capabilities`（仅全局密钥）

**返回示例**（Newtonsoft 默认，PascalCase 属性名）：
```json
{
  "Version": "1.2.5",
  "InformationalVersion": "1.2.5+abc1234",
  "AssemblyPath": "D:\\app\\Puppet.Core.dll",
  "IsSourceReference": true,
  "IsNuGetPackage": false,
  "TargetFramework": ".NETCoreApp,Version=v10.0",
  "BuildConfiguration": "Release",
  "SupportsPuppetHint": true,
  "SupportsAgentBook": true,
  "SupportsSiteLock": true,
  "SupportsLogForwarder": true,
  "SupportsMultiAgent": true,
  "SupportsAppAgent": true
}
```

**关键字段**：
| 字段 | 含义 |
|------|------|
| `IsSourceReference` | `true` = 源码引用，Agent 可修改 PuppetCore 源码并重新编译；`false` = NuGet 包，不可改源码 |
| `IsNuGetPackage` | 互斥标识 |
| `SupportsPuppetHint` | 是否支持 `[PuppetHint]` 与 `/agent/hints` |
| `SupportsAgentBook` | 是否支持多 Agent 协调 |
| `SupportsSiteLock` | 是否支持建议性锁 |
| `SupportsLogForwarder` | 是否支持 `PLog.Fwd()` |
| `SupportsMultiAgent` | 是否支持多 Agent 共存 |
| `SupportsAppAgent` | 是否支持面向 B（`/appagent/*`；是否启用由宿主 `UseAppAgent` 决定） |

**Agent 决策示例**：
- `IsSourceReference=true` → 发现缺功能可直接在 PuppetCore 源码加端点/修复 Bug → 重新编译宿主
- `IsSourceReference=false` → 只能用现有端点，或通过宿主侧扩展 `UseHandler` 注入自定义端点
- `SupportsPuppetHint=false` → 不要尝试写/读 `/agent/hints`

## 实战踩坑记录

* **A 通道原生模态挂死（已框架级根修，1.2.8）**：`/agent/*`（invoke/set/control）在 UI 线程执行宿主代码，若宿主代码路径上存在 `PuppetDialog.Ask`（含经由业务方法间接触发的确认框，如"退出未保存""保存后验验"），旧版因 A 通道无 `DialogBroker` 上下文而走原生模态——挂死 UI 线程与 Web 调用线程。现 `PuppetWebHandler.HandleCore` 已统一 `DialogBroker.Push(null)`：Agent 经 A 通道触发的模态按安全默认（Cancel/No）自动应答，永不阻塞；AsyncLocal 作用域随 `RunOnUi` 的 UI 线程编组流动，请求结束即还原。**人工界面操作不走 `/agent/*`，原生模态行为不变**。真机实弹：脏工程窗体 Close 确认框 0.17s 返回（修复前同路径挂死至 HTTP 超时）。同类排查结论：`MessageBox.Show` 宿主迁移后应为 0 命中；`ShowDialog` 存量若为文件选择器（OpenFileDialog/SaveFileDialog）属交互专属边界——无安全默认可替，Agent 不得触达，宿主仍须按上文拆分 UI 层/业务层。

* **`/agent/state`** **整对象序列化可致进程崩溃**：对含 WebView2/Form/事件处理器的复杂对象，在 web 线程整对象序列化会触发跨线程异常或访问已释放资源。请用 `/agent/get?path=<single>` 或 `path=a.b.c` 加深层路径；`GetProperty` 对复杂对象只返回 `{type,note}`，不会序列化对象图，可安全探测 null vs 非 null。

* **invoke 的 name/method 是 URL 查询参数**，中文方法名须 `UrlEncode`；args 在 body（JSON 数组）。

* **PowerShell 调用注意**：外部命令传含引号参数会丢引号。用 `Invoke-RestMethod -Body` 或 `curl.exe --data-binary @file`，避免 `curl -d` 双引号丢失。

* **UI 线程切换**：框架已通过 `PuppetUiContext` 自动把跨线程调用切回 UI 线程（覆盖控件句柄未创建时 `InvokeRequired` 恒为 false 的误判）。

* **异步就绪判定**：涉及异步 UI 流程时，调用后轮询就绪标志，不要立即读后续状态。

* **注册时机**：窗体在显示后（WinForms `OnShown` / WPF `Loaded`）注册到注册表，关闭时 `Unregister`。查询可用实例先 `/agent/registry`。

## 面向 B：用户 Agent 操作接口（/appagent/*）

Puppet.Core 双面向：**A. Agent 自调试**（`/agent/*`，上述全部章节）与 **B. 用户 Agent 操作接口**（`/appagent/*`，本节）——一套内核，两个门面，按需启用。A 面向开发期调试（Agent 拥有源码）；B 面向成品应用（终端用户的个人 Agent 经授权代理操作，应用已编译发布，Agent 不可能改代码）。**不启用 B 时零代码路径、零行为差异。**

### 启用与端点

```csharp
// WinForms（自动挂接 L1 UI 文案桥）：
new PuppetWebServer().UseFormControls().UseAppAgentWithUiText(o =>
{
    o.ProductName = "小步看板";
    o.BlockAgentEndpoints = true;  // B-only 成品建议开启（Paranoid，/agent/* 一律 404）
}).Start("127.0.0.1:9090");
```

**动态实例绑定**（`o.DynamicBinding = true`，默认关）：编辑器类 WinForms 宿主的窗体多在运行期创建
（启动快照必然缺失）。开启后新注册的 IPuppet 实例自动进绑定表（按名去重替换），注销自动移除；
manifest 内容仍由编译期范式形状唯一决定（提案 §3.5 opt-in 修订）。开发期宿主建议开启。

| 端点 | 凭证 | 说明 |
|------|------|------|
| `GET /appagent/probe` | 无 | 探针：`{puppet, protocol, auth, authHint, help}` 最小披露 |
| `GET /appagent/help` | 无 | 自描述手册（CLI `--help` 等价物） |
| `GET /appagent/manifest` | **Bearer** | 能力目录：app/actions/state/uiTexts/concurrency |
| `POST /appagent/actions/{name}` | **Bearer** | 执行动作，body `{"args":{按名传参},"callId":"uuid"}` |
| `GET /appagent/state/{key}` | **Bearer** | 简单类型状态直读（文本聊天视图） |
| `GET /appagent/assets/{id}` | **Bearer** | 产物下载（内存态模拟磁盘文件） |

**发现（三级，零手动配置）**：L0 枚举 `%LOCALAPPDATA%\Puppet.AppAgents\*.json`（{app, endpoint, key, protocol, pid, registeredAt}，用户档案 ACL 隔离——RDP 其他用户/远程读不到即拒绝，OS 用户隔离代行授权）；L1 扫描端口 + probe；L2 读 help。用户只需说“访问本地 9090 端口了解详情”。

**多 Agent 协调（与 A 面同语义）**：`/appagent/*` 同样识别 `agentId`/`agentPurpose`/`agentOp`/`agentWaitEst`/`site`/`lockMode`/`agentNote`/`agentSay`/`agentDone` 透传参数，自动写 AgentBook 心跳（未给 `site` 时按 `actions/<name>` / `state/<key>` 推断）；存在其他 Agent 或对话时 JSON 响应自动附带 `peers`/`peersHint`/`chat`/`chatHint`。同伴字段遵循「自然语言 + 数学」原则：数值字段名自解释（`idleSeconds` 等），语义用自然语言（`lock`/`summary`），不使用预定义枚举码。二进制产物（`/appagent/assets/*`）与 4xx/5xx 响应不附加，避免污染字节或泄露他人会话。

### Actionize 范式（无需逐个标注）

动作方法自动收录 = **正面形状**（public 实例方法、DeclaredOnly、非 special name/override/static/泛型）+ **语义锚点**（返回 `bool` / `OperationResult` / `Task<bool>` / `Task<OperationResult>`——成败可观察）+ **负面排除**（`[PuppetIgnore]` 永远赢 / out·ref 参数 / `Is`·`Can`·`Has`·`Should` 谓词前缀）。状态属性自动收录 = public + 简单类型（基本类型/字符串/枚举/日期/Guid）。范式外成员用覆盖特性补漏：`[PuppetAction("name", Desc="…")]`、`[PuppetState("key", Desc="…")]`、`[PuppetParam(Desc="…", Sensitive=true)]`、`[PuppetAppInfo("name", Version="…", Vendor="…")]`（类或程序集级）。

**文案三层同源**（优先级递减）：① `[PuppetAction(Desc=…)]` 显式；② L1 UI 同源——WinForms 桥扫描控件树取 AccessibleName > Text（剥离 & 助记符），manifest 的 `uiTexts` 为原始控件文案图；③ L3 方法名拆词（Inferred）。**避免在特性里重写 UI 已有的文案。**

### 面向 B 实施要点（宿主 Agent 须知）

> **Actionize 范围**：Agent 应先了解用户期望的 actionize 范围（例如直接询问用户）。**默认**是尽可能全面、彻底地 actionize——覆盖所有用户界面操作与核心能力。其中部分核心能力并不直接面向用户，但可通过 B 面向暴露；是否纳入由 Agent 与用户征询确定。

1. **提炼者与实施者 = 开发期 Agent**（即你），人类审定：① 从源码 + A 端点运行时走查归纳**流程树**（含界面未暴露但用户可自然语言要求的内部动作）；② 按需等效重构——事件处理器内联逻辑落为谓词方法（public + bool 返回即自动 Actionize，方法名对应自然语言动作）；**不启用 B 则完全不重构**；③ 范式外的真动作用 `[PuppetAction]` 补漏；④ 验证闭环——走 B 通道黑盒试运行每条 action；⑤ 本节即 spec，随包分发；⑥ **覆盖度扫描**（找出"未覆盖的用户操作"，含死菜单/未提炼/反向不对称三类缺口）见下节《Actionize 覆盖度扫描》。
2. **契约**：参数严格按名绑定（未知/缺必填 400）；同名重载需 `[PuppetAction("name")]` 区分；动作在**实例级强制串行**下执行（busy 时 409 `{code:"instance-busy",retryAfterMs}`）；`Task<T>` 自动解包；响应结果形状——bool→ok、`OperationResult`→ok/message/data、**范式外成员（`[PuppetAction]` 收录）返回 null → `ok:false`**（未产出结果，如重名守卫 return null；纯 `Task` 与已提取产物除外）、标量返回值（计数/名称等）进 `data` 供 Agent 核对、复杂类型不序列化；action 返回 `PuppetArtifact(fileName, contentType, bytes)` 时响应携带 `asset` URL，Agent 应**立即下载**（默认 TTL 10 分钟、总量 256MB、单条目 100MB，`AssetTtlMs/AssetTotalBytes/AssetMaxEntryBytes` 可配）；所有错误统一 `{ok:false, code, err, hint, retryAfterMs?}`，按 hint 行动。
3. **并发协调**：单动作无需加锁（强制串行兜底）；多步原子序列用 A 面向的 SiteLock（协议一致）。
4. **安全**：本地免交互授权（与 CLI 同信任域，OS 隔离代行）；远程授权（AllowRemote）与审计列二期；B-only 成品发布前检查——`BlockAgentEndpoints=true`、代码中无 `PuppetKeyVault.SetKey("字面量")` 残留、无遗留 `Register()`（防字符串常量被反编译提取）。
5. 能力探测：`/agent/capabilities` 返回 `SupportsAppAgent: true`。

参考实现：`TestGround.Winform`（双面向并存演示：范式自动收录 + `[PuppetAction]` 补漏 + 产物下载 + SelfTest 锁定 A/B 行为）；设计全录见仓库 `DUAL-ASPECT-PROPOSAL.md`（v1.0）。

### UI 基础 action（跨平台能力抽象；仅 GUI 默认 Actionize）

「移动 / 缩放 / 最大化 / 最小化 / 还原 / 置顶 / 标题 / 透明度 / 激活 / 聚焦 / 关闭」这类**仅 GUI 才存在**的基础操作，由框架自动 Actionize，**宿主无需逐窗体声明**。它与 UI 平台无关（WinForms / WPF / Web 均适用），故在核心库定义**能力抽象**，平台包注入适配器：

- `IPuppetUiElement`：`X/Y/Width/Height` + `Visible` / `Enabled` + `Move` / `Resize` / `SetBounds` / `Focus`
  → `MoveAction` / `ResizeAction` / `SetBoundsAction` / `SetVisibleAction` / `SetEnabledAction` / `FocusAction`
- `IPuppetWindow : IPuppetUiElement`：`WindowState`(Normal/Maximized/Minimized) / `TopMost` / `Title` / `Opacity` / `Activate` / `Close`
  → 追加 `SetWindowStateAction(state: max|min|normal)` / `SetTopMostAction(on)` / `SetTitleAction(title)` / `SetOpacityAction(opacity)` / `ActivateAction` / `CloseWindowAction(confirm?)`
- `IPuppetUiDpi`（可选）：`MoveDip` / `ResizeDip` / `SetBoundsDip`
  → 追加 `MoveDipAction(x,y,screen?)` / `ResizeDipAction(width,height)` / `SetBoundsDipAction(x,y,width,height,screen?)`（跨屏 DPI 不同时用目标屏系数，见下）

**屏幕环境（多屏感知）**：UI 能力实例自动带两个只读 state（`ScreensProvider` 注入时）——
- `ScreenCount`（integer）：显示器数量（1=单屏，>1=多屏）
- `Screens`（string）：各屏 `[索引] 设备名 scale=缩放比 bounds=x,y,w×h work=x,y,w×h primary?`；Agent 按需读 `/appagent/state/Screens`，据此把窗口摆到指定屏幕。该 state 随 **GUI 型 appagent 实例**的 B 面 catalog 提供；A 面经 `/agent/state?name=<GUI实例>&path=Screens`（或 `ScreenCount`）读取（1.3.1 起）。

**DIP 几何（跨屏不同 DPI 的通用解法，1.8.0）**：`MoveAction`/`ResizeAction`/`SetBoundsAction` 收的是**适配器坐标单位**（WinForms 为物理像素）。Agent 按 DIP 传参会偏（主屏 250% 时小 2.5 倍），且多屏缩放比不同时**不能**用一个全局系数换算。框架因此提供可选能力接口 `IPuppetUiDpi`：

- 适配器实现 `MoveDip(x,y,screen)` / `ResizeDip(width,height)` / `SetBoundsDip(x,y,width,height,screen)`：窗口语义 = 坐标相对**目标屏工作区左上角**、宽高按**目标屏**缩放比换算；控件语义 = 相对父容器、用控件自身 DPI（`screen` 忽略）。
- `UiElementResolver` 返回的对象实现该接口时，框架自动发布 `MoveDipAction(x,y,screen?)` / `ResizeDipAction(width,height)` / `SetBoundsDipAction(x,y,width,height,screen?)`；未实现则**不发布**（不发布兑现不了的能力，A 面 describe 同理）。
- 逐屏缩放比走 `PuppetScreen.Scale`（96 DPI = 1.0），随 `Screens` state 输出 `scale=2.5`；`screen` 参数的索引与该 state 一致，省略/-1 = 当前屏。
- WinForms 适配（`Puppet.Core.WinForms`）已实现：系统感知（SystemAware）进程直接调 `GetDpiForMonitor` 只会拿到系统 DPI，故临时 `SetThreadDpiAwarenessContext(PerMonitorV2)` 取完立刻还原；窗口位置会钳进工作区（标题栏留一截），返回**实际**矩形，被窗体最小尺寸钳制时在 message 里注明。
- 边界：宿主进程若是 SystemAware，窗口矩形按目标屏换算正确，但内容仍按系统 DPI 渲染（跨 DPI 屏由 DWM 呈缩放画面）；要内容也逐屏正确，需宿主自己改 PerMonitorV2 并逐屏验证布局（框架不替宿主做这个决定）。

接入（平台包设置解析器：实例 → 能力，返回 null 表示该实例无 UI 能力）：
- `PuppetUiActions.UiElementResolver` / `WindowResolver` / `Confirm`（关闭确认，未注入按安全默认拒绝）/ `ScreensProvider`（屏幕枚举）/ `CaptureResolver`（内部截屏：实例 → `IPuppetCapture`，返回 null = 该实例无此能力）。
- WinForms 包：`UseFormControls()` 自动调用 `WinFormsPuppetUiActions.UsePuppetUiActions()`，把 `Form` / `Control` 适配为上述能力并注入 `Screen.AllScreens`。WPF 包 `Puppet.Core.Wpf`：宿主 `new PuppetWebServer().UseWpfCapture()` 注入 `RenderTargetBitmap` 适配（`Window` / `FrameworkElement`）。WinUI 3 包 `Puppet.Core.WinUI`：宿主 `new PuppetWebServer().UseWinUiCapture(() => hwnd)` 注入 `PrintWindow`（`PW_RENDERFULLCONTENT`）适配——先截整窗再按客户区裁切，坐标是物理像素、相对客户区左上角；窗口句柄延迟取，注册时窗口还没创建也可以。同一进程只有一个 `CaptureResolver` 插槽。Web 包照此提供适配器（DOM rect / CSS display / fullscreen）。

**内部截屏 `CaptureAction`（A 面合成方法，1.3.0）**：截屏**刻意不进 B 面 manifest**，只作为 A 面合成方法暴露，避免与用户共享操作流程。框架没有通用的"A 面合成 action"机制——`/agent/describe`（`CapabilityDescriber.Describe`）与 `/agent/invoke`（`PuppetExtensions.Invoke`）各自独立反射，故必须两处同步注入：`PuppetUiActions.DescribeSynthetic()` 补进方法目录、`IsSynthetic()` 先于反射分派、`InvokeSynthetic()` 执行并把 `PuppetArtifact`（PNG 字节）以 base64 内联进 `result`（A 面无 asset store 通道，故意如此）。describe 与 invoke 共用同一份 `CaptureParams` 位置表：`[x, y, width, height]`，四个参数全可选，`width/height <= 0` 或省略 = 整个元素；执行包在 `Invoke` 既有的 `RunOnUi` 编组内（UI 线程）。`CaptureResolver` 未注入时 describe 不出现该方法、invoke 返回 `method not found`。1.3.1 起，A 面合成方法同时覆盖该实例适用的全部 UI 基础 action（与 B 面同一份 `ForInstance` 参数表、按位置绑定，返回 `OperationResult`）；`CaptureAction` 仍返回产物。

规则：
- `ActionizePolicy.Scan(type, instance)` 在 `instance` 具备 UI 能力时追加这些基础 action 与屏幕 state；**宿主已声明的同名成员优先**（不重复）。
- **无界面类型不受影响**：Actionize（业务 action + state）对**所有** IPuppet 类型都适用且完整；UI 基础 action 只是 GUI 类型的**增量**。
- 坐标语义由适配器定义：WinForms `Form.Bounds` 为屏幕坐标、`Control.Bounds` 为父容器坐标；`SetWindowStateAction` 会先还原 `Normal` 再改几何（最大化/最小化下改 Bounds 无效）。
- 关闭属破坏性操作：`confirm=null` 走 `PuppetUiActions.Confirm`（Agent 上下文由 DialogBroker 按安全默认 No 自动应答，永不因模态框挂死）。
- **模态自动应答双通道对称（1.2.8）**：A 通道（`/agent/*`）与 B 通道（`/appagent/*`）现在都在入口统一 `DialogBroker.Push`——A 推 `null`（无预答，纯安全默认），B 推动作调用预置的 `dialogPresets`。宿主侧 `PuppetDialog.Ask` 垫片无感知，两通道行为一致：Agent 上下文中模态永不阻塞。

已实测（`TestGround.Winform`）：`MoveAction` / `SetBoundsAction` / `SetWindowStateAction` / `SetVisibleAction` / `SetEnabledAction` / `SetTopMostAction` / `SetTitleAction` / `SetOpacityAction` / `ActivateAction` / `CloseWindowAction(confirm:false)` 均生效；多屏下 `ScreenCount` / `Screens` 返回各屏几何。已实测（`TestGround.Wpf` + `Puppet.Core.Wpf`）：`CaptureAction` 全窗与区域截屏均生效，describe / invoke 两端点一致，产物为合法 PNG。DIP 几何在混合 DPI 多屏真机（1.5x / 1.75x / 2.5x 三屏）上核对了逐屏换算、钳制与 A/B 两面一致性；`TestGround` 侧尚未加对应 SelfTest 用例。


### Actionize 覆盖度扫描（找出"未覆盖的用户操作"）

> B 通道要求"用户能做的都能被 Agent 做"。但 **Actionize 不是穷举 UI，而是扫描已存在的 public 业务方法**——两者之间有一条缝。本节给出可复现的扫描流程，用于把缝里的缺口找出来。**只做只读扫描，不改宿主行为。**

#### 1. 扫描器的可见范围（先理解为什么会漏）

`ActionizePolicy.Scan(type)` 的输入是**已写好的方法**，不是 UI 控件：

```csharp
BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly   // 只扫本类 public 实例方法
    .Where(m => !m.IsSpecialName)                                        // 排除属性访问器
// 排除：static / 泛型 / override / out|ref 参数 / Is|Can|Has|Should 前缀
// 要求返回 bool / OperationResult / Task<bool> / Task<OperationResult>，否则须 [PuppetAction] 收录
// [PuppetIgnore] 永远优先
```

| 盲区 | 后果 |
|------|------|
| 只扫 `public` | 逻辑写在 `private void xxx_Click` → 完全不可见 |
| 只认成败返回类型 | `void` / `string` / 纯 `Task` 等须手工挂 `[PuppetAction]`，漏挂即漏 |
| `DeclaredOnly` | 基类（如 `frmRealtimeEditorBase`）上的业务方法不进子类 manifest |
| 谓词前缀 / `out`·`ref` / 泛型 / override | 命名或签名不合范式的方法被静默丢弃 |
| `[PuppetIgnore]` | 有意排除（如模态入口） |

**结论**：范式扫描保证"**已写好的** public 业务方法不漏进 manifest"，**不保证**"UI 上所有可点操作**都已写成** public 业务方法"。后者只能靠下面的扫描流程。

#### 2. 缺口的三种形态

| 形态 | 特征 | 处置 |
|------|------|------|
| **A 未提炼** | 功能已实现，但只活在 `private *_Click` 里 | 提炼为 `public` + 成败返回（自动收录）；UI handler 只留对话框/通知/光标 |
| **B 未实现** | UI 有菜单项/按钮，但**根本没有 handler**（死菜单） | 决策：补实现（并 actionize）或删菜单 |
| **C 反向不对称** | 有 action 但 UI 失效；或 UI 有但 action 缺失 | 对齐两侧 |

#### 3. 扫描流程（可复现）

**Step 1 · 枚举 UI 入口**：Designer 里"有 `Text` 但无 `Click`"的叶子控件 = 候选缺口（容器/状态栏标签除外）。

```powershell
$f = '<项目>\frmXxx.Designer.cs'
$decl  = (Select-String $f -Pattern '^\s*(\w+)\.Text = '  -AllMatches) | % { $_.Matches[0].Groups[1].Value }
$wired = (Select-String $f -Pattern '^\s*(\w+)\.Click \+=' -AllMatches) | % { $_.Matches[0].Groups[1].Value }
$decl | ? { $wired -notcontains $_ } | Sort-Object -Unique
```

> 白名单（天然无 `Click`，非缺口）：`menuStrip*`、`kryptonToolStrip*`、`statusStrip*`、`tssl*` / `toolStripStatusLabel*`，以及**带子项的下拉父项**（如 `tsmiSceneID`、`tsmiL3DDiff`）。

**Step 2 · 确认候选是否真死**（`.Click +=` 也可能写在 `.cs` 构造函数/`AddRange` 之后，不在 Designer）：

```powershell
# 必须限定到该窗体的 .cs + .Designer.cs，避免同名 handler 在别的窗体造成假阳性
$files = @('<项目>\frmXxx.cs','<项目>\frmXxx.Designer.cs')
Select-String -LiteralPath $files -Pattern 'tsmiDelScene'        # 看有无 Click 接线
Select-String -LiteralPath $files -Pattern 'void\s+tsmiDelScene' # 看有无 handler 方法
```

**Step 3 · 枚举已收录动作**（运行期为准）：

```powershell
$key = (Get-Content "$env:LOCALAPPDATA\Puppet.AppAgents\<app>.<pid>.json" -Raw | ConvertFrom-Json).key
(Invoke-RestMethod "http://127.0.0.1:8000/appagent/manifest?name=frmXxx" `
    -Headers @{Authorization="Bearer $key"}).actions.name
```

编译期对照：满足第 1 节范式形状的 public 方法 + 带 `[PuppetAction]` 的方法。

**Step 4 · 差分并逐项决策**：
- UI 有 / action 无 → 形态 A（提炼）或 B（补实现）
- action 有 / UI 死 → 形态 C（修 UI 或删菜单）
- 两侧都无但"用户会自然语言要求" → 新增业务方法

**Step 5 · 验证闭环**：每条 action 走 B 通道黑盒试跑（`POST /appagent/actions/{name}`）。注意：`[PuppetAction]` 收录的**范式外成员返回 null → `ok:false`**（语义是"未产出结果"，如重名守卫 `return null`，不是异常）。

#### 4. 扫描时的已知陷阱

- **搜索域必须限定窗体**：同一控件名在不同窗体接线情况可能相反（如 `tsmiDelScene` 在目标编辑器有接线、在 L3D 编辑器没有）；跨文件全仓搜索会给出假阳性计数。
- **`DeclaredOnly` 盲区**：基类若新增业务方法，子类 manifest 不会出现；扫描时需额外检查基类。
- **中文参数编码**：B 通道 body 由服务端按 **UTF-8** 解码；PowerShell 5.1 默认按 Latin-1 编码字符串，含中文的 `args` 必须 `-Body ([Text.Encoding]::UTF8.GetBytes($json))`，否则参数值被破坏（表现为"查无此名"返回 `null`）。
- **密钥分域**：`/appagent/*` 用 B 密钥（`%LOCALAPPDATA%\Puppet.AppAgents\*.json`）；`/agent/*` 用全局/实例密钥（`PuppetKeyVault`）。两者不可混用。
- **实例名**：`?name=<AgentInstanceName>`，未注册的窗体（窗口未打开）返回 404，不是"动作缺失"。

#### 5. 为什么"要求完整"仍需扫描

范式扫描 + `[PuppetAction]` 只覆盖"**方法层**"，**没有任何编译期/CI 断言把"UI 控件 ↔ action"绑定起来**。所以"完整 actionize"目前是**目标**而非**已验证状态**。要真正闭环，需引入完备性门禁：遍历控件树断言"每个有 `Text` 的叶子控件，要么有 `Click`，要么有同名/对应 action"，并纳入 DEBUG 自检或 CI。

## ActionHub：进程内调用面（A/B 两面共用一条瀑布）

`ProcessWebRequest(WebRequest)` 是 Puppet 的**能力瀑布/路由内核**，而不是 HTTP 服务器的附属物。WebEngine（Kestrel / NHttp）只是它的一个 transport adapter：把 socket 包成 `WebRequest`、调用瀑布、再把 `WebResponse.Buffer` 写回连接。因此能力层天然有两个入口，**同一条瀑布、同一套语义**：

| 入口 | 形态 | 适用 |
|------|------|------|
| 内部 `server.Hub` | 直接调用 `ProcessWebRequest`，无 socket | 内嵌 Agent、宿主业务服务、单测 |
| 外部 `WebEngine` | HTTP → `ProcessWebRequest` | 用户 Agent、CLI、跨进程 |

```csharp
var server = new PuppetWebServer().UseFormControls().UseAppAgentWithUiText(o => o.ProductName = "…");
var hub = server.Hub;   // 不需要 Start / Bind

var reg = await hub.GetAsync("/agent/registry");                              // A 面
var man = await hub.GetAsync("/appagent/manifest", new { name = "MainForm" }); // B 面
var run = await hub.ActionAsync("GenerateImageAction", "ImageGen#1", new { prompt = "…" });
```

`HubResponse` 与 HTTP 响应逐字同构：`Status`（200/400/401/404/409/500）、`Body`（JSON）、`ContentType`。

**语义保证（因为它就是同一条瀑布）**

- **鉴权照常**：Hub 自动注入本地凭证（`/appagent/*` 用进程内档案 key，其余用全局 key），不是"本地免鉴权"——显式传错 `bearerKey` 仍返回 401 `credential-invalid`。
- **无第二套执行器**：实例解析、按名严格绑定、实例级串行（busy 409）、`Task` 解包、产物提取全部由 `AppAgentExecutor` 完成。
- **模态框语义不变**：`DialogBroker` 预答机制照常；未预置的对话框按安全默认（Cancel / No）自动应答。**本地调用不等于跳过用户确认。**
- **action 名区分大小写**：`/appagent/actions/{Name}` 从 `PathCaseSensitive` 取，Hub 原样传 path，调用方不要自行小写化。
- **审计可分**：内部调用带 `X-Puppet-Hub: 1` 请求头，`/agent/usage` 中单独计为 `hub-local`（该头不参与鉴权，外部伪造只影响统计标签）。

**不依赖 `Start`/`Bind`**：实例绑定与本地凭证在 `AppAgentRuntime` 构造时即就绪。因此端口被占、回环被策略禁用、档案文件不可读时，内嵌 Agent 仍可用；`Stop` 之后也能继续用 Hub 做收尾动作。`InstanceNames` 的启动快照语义不变（运行期新建窗体仍需 `DynamicBinding = true`）。

**必须 async**：`AppAgentExecutor` 对 `Task` 返回值同步等待，在 UI 线程同步调用 Hub 会死锁；`PuppetHub` 内部统一切到线程池执行，调用方 `await` 即可。

**边界**：Hub 引用 = 进程内全权限，不要暴露给脚本/插件宿主；外部 Agent 仍走 HTTP——跨进程才是真实的安全边界。

### 内嵌 Agent 的 InProcess 接法（推荐）

宿主自带 Agent（同进程、同 UI 线程模型）时，**不要让 Agent 层再走 HTTP 回环**：工具/技能层直接接 `server.Hub`，由它调用同一条 `ProcessWebRequest` 瀑布。能力、鉴权、实例级串行、DialogBroker、审计与外部调用完全一致，只少了 socket 与 HTTP 客户端这一跳。

**为什么**：端口占用/顺延、回环被安全软件或系统代理劫持、防火墙、密钥分发与档案文件不可读、连接超时与半开连接——这些外部通讯故障对内嵌 Agent 全部消失；顺带省掉 TCP + HTTP 解析开销（响应体仍是同一份 JSON，序列化成本不变）。

**最小接法**

1. 宿主只保留**一个** `PuppetWebServer` 实例（与外部通道同一套配置），把 Hub 暴露为宿主属性：
   ```csharp
   public PuppetHub AgentHub => _server?.Hub;   // 引擎重建后自动指向新实例
   ```
2. 工具层每次调用**现取** Hub，不要构造时缓存：
   ```csharp
   private static PuppetHub Hub => Host.Instance?.AgentHub;
   ```
3. 用一层薄封装统一收口：`GET/POST` → `hub.GetAsync/PostAsync`；`200/204` 视为成功，其余按 `Status + Body` 生成可读失败，异常也转成失败结果，大响应截断后再交给模型。
4. 路径段（实例名、action 名、属性路径）先 `Uri.EscapeDataString`；action 名保留原大小写；`args` 原样传对象，不要预序列化成字符串。

**边界与陷阱**

- **进程内 ≠ 免确认**：未预置的模态框按 `DialogBroker` 安全默认（Cancel/No）自动应答。破坏性 action 若依赖动作内部的确认框，宿主应在调用前弹真实确认，再把答案作为参数注入；否则会"静默未执行"。
- **重启/探测放 `Task.Run`**：这类操作会 marshal 回 UI 线程，与在 UI 线程续延的 Agent 循环互等死锁（同上文 async 约束）。
- **外部通道仍需 HTTP**：健康探测、重启验证、对外提供的地址与密钥照旧；Hub 可用不代表监听正常，反之亦然。
- **收窄暴露面**：宿主已有原生技能覆盖的 action，可在 `manifest` 结果里过滤、并在调用入口直接拒绝，避免模型在两条路径间摇摆（仅影响内嵌 Agent，外部 Agent 不受影响）。

## TestGround 参考工程（仅源码引用模式可用）

> ⚠️ **NuGet 包部署模式下不可用**：TestGround 项目是源码级参考实现，**不随 NuGet 包分发**。NuGet 模式下 Agent 无法直接阅读这些项目源码。
> Agent 在 NuGet 模式下应依赖：`/agent/docs`（嵌入的本指南）、`/agent/capabilities`、`/agent/describe`、宿主自身源码（Agent 即宿主开发方）。

以下项目位于仓库 `TestGround.*` 目录，仅在**源码引用部署**（本仓库直接 ProjectReference）时可供 Agent 参考：

| 项目 | 集成模式 | 关键演示点 |
|------|----------|------------|
| `TestGround.Wpf` | 模式 B（内建服务器） | WPF 模型实现 `IPuppet`，`PuppetWebServer().UseAppAgent()`，`Register/Unregister`，public 业务方法自动 Actionize，`[PuppetIgnore]` 基础设施 |
| `TestGround.AspNetCore` | 模式 C（双服务器） | Kestrel 业务 API + 独立 `PuppetWebServer`，`UseHandler` 限流，`Inventory` 以 `[PuppetExpose]` 暴露业务方法 |
| `TestGround.Winform` | 模式 B（内建服务器） | `PuppetWebServer().UseFormControls()`，WinForms 控件树遍历与操作端点 `/agent/control`，`UseAppAgentWithUiText` |
| `TestGround.Console` | 模式 B（内建服务器） | `ExpenseLedger` 实现 `IPuppet`，`PuppetWebServer` 内建服务器，`[PuppetAction]` 补漏与 B-only（`BlockAgentEndpoints`）演示 |

**参考方式**：Agent 以宿主开发方身份已拥有完整宿主源码，TestGround 仅作集成模式对照。需对照某模式时，阅读对应 `Program.cs` 与 `IPuppet` 实现类。

## 移植到其他语言

本框架不绑定 .NET，也不要求移植者复刻本指南的端点/鉴权/响应形状——本指南只是一个"想法"的范例。需要其他语言版本时，新建对应语言项目（如 `Puppet.Py`、`Puppet.Java`、`Puppet.Go` 等等），将本指南放入该项目，由 Agent 自由发挥，或对照随本指南一并开源的 Puppet.Core C# 源码参考。语言、内部设计、甚至协议细节均由实现者自主决定。移植方可将本指南中的 C#/.NET 描述与示例替换为自己语言的等价物，并更新本指南。

## DEBUG 工作流

1. 通读本指南，确认集成模式（优先模式 A）与密钥。
2. `/agent/registry` 确认目标实例已注册。
3. `/agent/describe?name=X&format=md` 查看能力，规划操作序列。
4. 优先用 `/agent/get` 读状态、`/agent/set` 与 `/agent/invoke` 模拟用户操作，逐步推进到测试现场。
5. 遇到异常用 `/agent/logs` 与 `/agent/usage` 观测，必要时据此迭代框架本身。
6. 所有临时观测日志在完成后清理；与用户共享的日志保留。


# 非平台来源：ATS 发现与统一线索模型

> 状态：第一版已实现（Greenhouse、Lever），已在 2026-12-14 实测通过。
> 相关代码：`Job/Discovery/`，入口命令：`resume-cli jobs discover`。

## 目标与边界

平台（智联、BOSS、51job）之外的岗位，绝大多数落在两类地方：**公司官网接的 ATS** 和 **HR 邮箱**。这一版只做第一类的**发现**：

- 拉取公开岗位板，产出统一线索（`JobLead`），带公司、标题、地点、链接、JD 全文和去重指纹。
- **不投递**。ATS 表单提交、邮箱投递都还没有接入 `application.*` 工作流；任何"已投递"的说法都不能来自这里。
- 不依赖 WPF、浏览器和登录态：纯 HTTP，离线可跑。

## 为什么先做这两家

| 来源 | 端点 | 特点 |
|---|---|---|
| Greenhouse | `GET https://boards-api.greenhouse.io/v1/boards/{token}/jobs?content=true` | 免 key，返回 JD HTML 全文；`{token}` 从 `boards.greenhouse.io/{token}` 反推 |
| Lever | `GET https://api.lever.co/v0/postings/{token}?mode=json` | 免 key，`descriptionPlain` + `lists[]` 可直接拼成纯文本 |

这两家覆盖大量中大型科技公司与外企中国分部，接口稳定、字段齐全，是最不容易做成爬虫烂摊子的入口。
Ashby / SmartRecruiters 结构类似，属于同一套模型下的后续扩展。

## 统一模型

`JobLead` 只描述"看到了什么"，不表达"能不能投"：

| 字段 | 语义 |
|---|---|
| `sourceId` | 命名空间化标识，如 `greenhouse:gitlab`、`lever:acme`。**不要**再加枚举值 |
| `sourceKind` | 当前为 `ats`，后续扩展 `company`、`mail` |
| `boardToken` / `externalId` | 来源内的定位信息 |
| `company` / `title` / `location` / `remote` | 展示与筛选字段；`remote` 为 `null` 表示来源没声明，不是"非远程" |
| `postedAt` + `timestampKind` | 时间语义见下 |
| `url` | 原始链接，**弱信号**：追踪参数和重发会让它不稳定 |
| `descriptionText` | 纯文本 JD（HTML 已剥标签、已解码） |
| `fingerprint` | `公司 + 标题 + 地点` 的稳定哈希，跨轮去重 |
| `contentHash` | 正文哈希，用于发现"同一岗位改过 JD"，**不参与去重** |

### 时间语义

`timestampKind` 必须读，否则会误判"新岗位"：

- `created`：真实发布时间（Lever 的 `createdAt`）。
- `updated`：**最近更新时间**（Greenhouse 只给 `updated_at`）。用它做"最近 N 天"筛选只能当粗筛，命令会附一条 warning。
- `unknown`：来源没给。

### 去重策略与局限

跨 board 合并时按 `fingerprint` 去重，保留第一条，输出 `totalFound`（合并前）与 `duplicatesCollapsed`（合并掉的条数）。

局限要说清楚：同公司 + 同标题 + 同地点但**确实是两个不同岗位**时，会被合并掉一条。当前接受的取舍是"宁可少一条，也不重复投递"。如果后续要做精确区分，正确方向是把 `postedAt` 时间窗和 JD shingle 相似度引入指纹，而不是加 URL。

## 命令契约

```powershell
resume-cli jobs discover --source greenhouse --board gitlab --limit 10
resume-cli jobs discover --source lever --board leverdemo --limit 5 --full
resume-cli jobs discover --source greenhouse --board gitlab,hashicorp --max-age-days 30 --out .\leads.json
```

标准输出默认只给摘要（`descriptionChars`），避免把几万字 JD 灌进模型上下文；`--full` 才带正文（每条上限 6000 字），`--out` 写全量到文件。
失败语义按 `failures[]` 返回：`BOARD_NOT_FOUND`、`RATE_LIMITED`（带 `retryAfterSeconds`）、`TIMEOUT`、`NETWORK_FAILED`、`HTTP_<code>`、`INVALID_RESPONSE`、`UNSUPPORTED_SOURCE`。

## 已知限制

1. **公司名**：Greenhouse 通过 `/v1/boards/{token}` 取真实名称（失败时回落 token）；Lever 的 postings 接口不返回公司名，暂用 `boardToken`。
2. **SPA 官网**：本版不做官网抓取。纯 HTTP 拿不到渲染后内容，需要浏览器渲染，属于 `CompanySource` 阶段的事。
3. **限流**：串行拉取、单 board 一次；没有并发和缓存（`ETag`/`Last-Modified` 待补）。
4. **合规**：尊重 `robots.txt` 与使用条款；聚合类来源（RemoteOK 等）要求带链接回链。

## 下一步

1. **CompanySource 白名单**：先接 Ashby / SmartRecruiters，再用 schema.org `JobPosting` JSON-LD 兜底官网页面，抽不出核心字段就丢弃。
2. **MailSource**：`mail.send` / `mail.status`，模板 + 附件 + 退信处理。国内中小企业大量用邮箱收简历，这条比点 ATS 表单更稳。
3. **来源协议改造**：`sourceId` 全面改命名空间字符串、`capabilities` 按 `sourceKind` 报能力、接口拆成 `DiscoverySource`（搜索/详情）与 `SubmitChannel`（提交/回执）。
4. **线索入库**：把 `JobLead` 落到本地 workflow store，才能和投递记录、黑名单、指纹去重打通。

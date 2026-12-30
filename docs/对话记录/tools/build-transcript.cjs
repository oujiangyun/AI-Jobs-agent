'use strict'
// Build a readable Markdown transcript from a DSH session JSONL log.
// Usage: node build-transcript.cjs <session.jsonl> <out.md> <sessionId>
const fs = require('node:fs')

const [, , srcPath, outPath, sessionId] = process.argv

function fmtTime(ms) {
  if (typeof ms !== 'number') return ''
  const d = new Date(ms + 8 * 3600 * 1000)
  const iso = d.toISOString()
  return iso.slice(5, 10).replace('-', '/') + ' ' + iso.slice(11, 16)
}

const lines = fs.readFileSync(srcPath, 'utf8').split('\n').filter(l => l.trim().length)
const records = []
for (const line of lines) {
  try { records.push(JSON.parse(line)) } catch { /* skip malformed */ }
}

function textParts(content, kinds) {
  const out = []
  if (!Array.isArray(content)) return out
  for (const part of content) {
    if (part && part.type === 'text' && typeof part.text === 'string') out.push({ kind: 'text', text: part.text })
    else if (part && kinds && kinds.includes(part.type)) out.push({ kind: part.type, text: part.text ?? '' })
  }
  return out
}

const userManifest = []
let assistantText = []
let assistantTools = []
let lastAssistantTime = 0
let turn = 0
const body = []

function flushAssistant() {
  if (assistantText.length === 0 && assistantTools.length === 0) return
  const text = assistantText.join('\n\n').trim()
  const uniq = []
  for (const name of assistantTools) if (!uniq.includes(name)) uniq.push(name)
  body.push('')
  body.push('### 助手' + (lastAssistantTime ? `　<sub>${fmtTime(lastAssistantTime)}</sub>` : ''))
  body.push('')
  if (text) body.push(text)
  if (uniq.length > 0) body.push('', `> 🔧 工具：${uniq.map(n => '`' + n + '`').join('、')}（共 ${assistantTools.length} 次调用）`)
  body.push('')
  assistantText = []
  assistantTools = []
}

for (const rec of records) {
  const data = rec.data ?? {}
  if (rec.type === 'user/message') {
    if (data.source?.kind !== 'user') continue
    const parts = textParts(data.content)
    const text = parts.filter(p => p.kind === 'text').map(p => p.text).join('\n\n').trim()
    if (!text || text.startsWith('<system-reminder>')) continue
    flushAssistant()
    turn += 1
    userManifest.push({ turn, time: rec.time, preview: text.slice(0, 80).replace(/\s+/g, ' ') })
    body.push('')
    body.push(`## ${turn}. 用户　<sub>${fmtTime(rec.time)}</sub>`)
    body.push('')
    body.push(text)
    body.push('')
    continue
  }
  if (rec.type === 'assistant/message') {
    const content = data.message?.content
    for (const part of textParts(content, [])) assistantText.push(part.text)
    if (Array.isArray(content)) {
      for (const part of content) {
        if (part && part.type === 'tool-call' && part.name) assistantTools.push(part.name)
      }
    }
    lastAssistantTime = rec.time
  }
}
flushAssistant()

const startedAt = records.find(r => r.type === 'session')?.createdAt
const endedAt = records.length ? records[records.length - 1].time : undefined
const model = records.find(r => r.type === 'assistant/message')?.data?.message?.source?.model ?? 'unknown'

const summary = [
  '## 摘要（自动生成，供后续会话快速回顾）',
  '',
  '- `ai-jobs-agent` 技能已安装到用户级目录 `C:\\Users\\admin\\.dsh\\skills\\ai-jobs-agent`（SKILL.md + references/cli.md + 两个 PowerShell 脚本），CLI 路径已登记到 `%LOCALAPPDATA%\\AIJobsAgent\\cli.path`。',
  '- 智联链路跑通：复用已保存登录态登录，搜索「技术经理」返回 10 条，AI 自筛后 3 条强匹配。',
  '- 2026-12-14 01:00–01:02 真实投递 3 份并全部 `SUBMITTED`：纳诺科技（AI智能体开发技术经理）、中铁物资集团华南（技术经理）、江苏云鹏信息科技（汽车养护后市场系统技术经理，外包）。',
  '- 投递使用智联账号默认在线简历，不是本地 PDF；本地简历文件尚未自动上传或绑定（README 已声明该限制）。',
  '- 踩坑记录：连续 prepare 三个岗位会让浏览器停在最后一个详情页，此时提交前面的岗位会返回 `PAGE_CHANGED` 并把该申请置为 `NEEDS_HUMAN`，需要重新 `jobs.detail` 回到对应页面再提交，或重新 prepare + 审批。',
  '- DSH「插件市场」是用户自配索引机制（`dsh-plugin-market`，`indexes` 支持 https JSON 或 git 仓库），不是官方审核商店；可行路径是 npm 包 + 自建 index.json + `upstream-skills` 下发技能。',
  '- 公开岗位来源实测结论：Greenhouse / Lever / Ashby / SmartRecruiters / Arbeitnow / RemoteOK / Remotive / HN(Algolia) 免 key 可用；Adzuna、USAJOBS、Jooble 需 key；智联、BOSS、51job 无公开搜索 API。',
  '- 待办方向：`sourceId` 改命名空间字符串、拆分 `DiscoverySource` / `SubmitChannel`、增加 MailSource、按 ATS 白名单做 CompanySource、用 schema.org `JobPosting` JSON-LD 兜底官网抓取。',
  '',
]

const header = [
  `# 会话记录：AI-Jobs-agent 技能安装 → 首次真实投递 → 产品路线讨论`,
  '',
  `- 会话 ID：\`${sessionId}\``,
  `- 时间：2026/${fmtTime(startedAt)} — 2026/${fmtTime(endedAt)}（Asia/Shanghai）`,
  `- 工作目录：\`F:\\简历\``,
  `- 模型：\`${model}\``,
  `- 轮次：${turn} 轮用户输入，${records.length} 条原始日志`,
  '',
  '> 说明：本文由 DSH 会话日志自动整理，保留用户提问与助手可见回复；助手的内部推理过程（reasoning）与工具原始输出未收录，只保留工具名称与调用次数。需要完整逐条事件（含每次工具调用的入参与返回）时，见同目录 `raw/` 下的原始 JSONL。',
  '',
  ...summary,
]
fs.writeFileSync(outPath, header.concat(body).join('\n') + '\n\n> 本会话仍在进行中，最后一条用户消息之后的助手回复未收录。\n', 'utf8')

console.log('user messages:')
for (const m of userManifest) console.log(`  [${m.turn}] ${fmtTime(m.time)}  ${m.preview}`)
console.log('wrote', outPath, fs.statSync(outPath).size, 'bytes,', turn, 'turns')

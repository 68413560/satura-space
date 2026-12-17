import { pasteSequence, submitDelayMs, SUBMIT_KEY, type ExecSnapshot } from '@shared/agent-exec'
import type { AgentActivity } from '@shared/api'
import { agentExecService, rendererCall } from '../agent-exec'
import { defineHandle, sleep, type HandleCtx } from './registry'
import { agentActivityOf, agentAttentionSnapshot, agentNotifications, focusAgentPane } from '../agent-hooks/attention'
import { claudeTranscriptTail } from '../claude-sessions/transcripts'
import { getLocalPtyProvider, ownedPtyIds, ptyOwnerWebContentsId, writePtyInput } from '../ipc/pty'
import { getLiveWindowSession } from '../session-registry'
import { getManagedWindow, listWindows } from '../window/window-manager'
import { KEYS } from './terminal'

const SHELL_SETTLE_MS = 1500

defineHandle({
  name: 'agent.spawn',
  side: 'main',
  description:
    'Starts a Claude Code agent on Haiku as a child of a terminal and types prompt into it. Only Haiku is allowed, to keep test runs cheap. from is the parent terminal (ptyId, or its first 8 characters); without it the call spawns from its own terminal, or opens a plain terminal first. placement is attached (inside the parent\'s tab), tab, right or down. Returns the new agent id and ptyId, label and placement, plus the workspace agent list.',
  params: { prompt: 'Say hi in one short sentence, then stop.', label: '', placement: 'attached', model: 'haiku', from: '' },
  async run(p, ctx) {
    if (String(p.model ?? 'haiku').toLowerCase() !== 'haiku') throw new Error('agent.spawn only runs Haiku.')
    let caller = p.from ? await fullPty(ctx, String(p.from)) : ctx.paneKey
    if (!caller) {
      const opened = (await ctx.renderer('layout.open', { kind: 'terminal' })) as { tab?: { ptyId?: string } } | null
      caller = opened?.tab?.ptyId ?? ''
      if (!caller) throw new Error('Could not open a terminal to spawn the agent from.')
      await sleep(SHELL_SETTLE_MS, ctx.signal)
    }
    const service = agentExecService()
    const args = { agent: 'claude', model: 'haiku', prompt: String(p.prompt ?? ''), placement: String(p.placement ?? 'attached'), ...(p.label ? { label: String(p.label) } : {}) }
    const res = await service.handle({ command: 'spawn', args, paneKey: caller, projectRoot: ctx.projectRoot })
    if (!res.ok) throw new Error(String(res.error ?? 'The spawn failed.'))
    const status = await service.handle({ command: 'status', args: {}, paneKey: caller, projectRoot: ctx.projectRoot })
    const { ok: _ok, ...spawned } = res
    return { ...spawned, ptyId: await fullPty(ctx, String(res.id)), from: caller.slice(0, 8), agents: status.agents ?? [] }
  }
})

async function fullPty(ctx: HandleCtx, ref: string): Promise<string> {
  const rows = (await ctx.renderer('terminal.reports', {})) as { ptyId: string }[] | null
  const hit = (rows ?? []).find((r) => r.ptyId === ref || r.ptyId.startsWith(ref))
  if (!hit) throw new Error(`No terminal ${ref} in this workspace.`)
  return hit.ptyId
}

defineHandle({
  name: 'agent.close',
  side: 'main',
  released: true,
  agentOnly: true,
  description: 'Closes agent id (ptyId or its first 8 characters) in any window, tab and process. With from, the parent terminal, it closes a child the way its parent does with agents.close(id) and returns the workspace agent list. Returns the closed ids.',
  params: { id: '', from: '' },
  async run(p, ctx) {
    if (!p.from) {
      const a = await findAgent(String(p.id ?? ''))
      const done = (await rendererCall(a.wcId, { kind: 'close', payload: { ptyIds: [a.ptyId] } })) as { closed?: string[] } | null
      const closed = (done?.closed ?? []).map((id) => id.slice(0, 8))
      if (!closed.length) throw new Error(`The window did not close ${a.ptyId.slice(0, 8)}.`)
      ctx.log(`closed ${closed.join(', ')}`)
      return { closed }
    }
    const caller = await fullPty(ctx, String(p.from ?? ''))
    const service = agentExecService()
    const res = await service.handle({ command: 'close', args: { id: String(p.id ?? '') }, paneKey: caller, projectRoot: ctx.projectRoot })
    if (!res.ok) throw new Error(String(res.error ?? 'The close failed.'))
    const status = await service.handle({ command: 'status', args: {}, paneKey: caller, projectRoot: ctx.projectRoot })
    return { closed: res.closed, agents: status.agents ?? [] }
  }
})

defineHandle({
  name: 'agent.status',
  side: 'main',
  description: 'Lists the agents and their terminals in the project workspace: id, label, agent, status (working, finished, attention, exited) and parent. Returns the workspace name and that list.',
  params: {},
  async run(_p, ctx) {
    const res = await agentExecService().handle({ command: 'status', args: {}, paneKey: ctx.paneKey || undefined, projectRoot: ctx.projectRoot })
    if (!res.ok) throw new Error(String(res.error ?? 'The status call failed.'))
    const { ok: _ok, ...rest } = res
    return rest
  }
})

defineHandle({
  name: 'agents.attention',
  side: 'main',
  description:
    "Reads the agent state machine the app keeps for every terminal: per pane its agent, state (working, waiting, done, idle), since when, whether hooks drive it or only the terminal title, the open wait (permission, question or input, with tool and subagent), the reason for the last change, and what the window reported about the pane (agent, label, workspace, visible) plus whether its window is focused. Also the last 40 transitions with their reason and source (hook, input, title). Returns { panes, transitions }.",
  params: {},
  async run() {
    return agentAttentionSnapshot()
  }
})

defineHandle({
  name: 'notifications.recent',
  side: 'main',
  description:
    "Lists the agent notifications the app decided on, oldest first: kind (finished or needs-you), whether it was shown, the reason it was shown or suppressed (turned off in Settings, tab visible in the focused window, repeat within 5 s, not an agent terminal, the agent started again), and the title, subtitle and body. clear: true empties the list after reading. focus: 'focused' or 'blurred' makes the visibility check treat every window as focused or not, for testing without stealing focus; 'real' goes back to the real window focus. Returns { focus, supported, records }.",
  params: { clear: false, focus: '' },
  async run(p) {
    return agentNotifications({ clear: p.clear === true, focus: String(p.focus ?? '') })
  }
})

defineHandle({
  name: 'notifications.click',
  side: 'main',
  description:
    'Does what clicking an agent notification does for the pane ptyId: brings its window forward and focuses that terminal tab. raise: false skips bringing the window forward, so a test does not take focus from the person at the Mac. Returns whether a window took it.',
  params: { ptyId: '', raise: true },
  async run(p) {
    const ptyId = String(p.ptyId ?? '').trim()
    if (!ptyId) throw new Error('Pass ptyId: agents.attention lists the panes.')
    return { ptyId, focused: focusAgentPane(ptyId, p.raise !== false) }
  }
})

interface FoundAgent {
  ptyId: string
  wcId: number
  workspace: string
  term: ExecSnapshot['terminals'][number] | null
}

async function allAgents(): Promise<FoundAgent[]> {
  const out: FoundAgent[] = []
  const seen = new Set<string>()
  for (const w of listWindows()) {
    const wcId = getManagedWindow(w.id)?.webContents.id
    if (wcId === undefined) continue
    for (const ws of getLiveWindowSession(w.id)?.workspace?.workspaces ?? []) {
      const folder = ws.worktreePath || ws.folderPath || ''
      if (!folder) continue
      const snap = (await rendererCall(wcId, { kind: 'snapshot', payload: { projectRoot: folder } }, 3000).catch(() => null)) as ExecSnapshot | null
      for (const term of snap?.terminals ?? []) {
        if (seen.has(term.ptyId)) continue
        seen.add(term.ptyId)
        out.push({ ptyId: term.ptyId, wcId, workspace: snap?.workspace ?? '', term })
      }
    }
  }
  for (const ptyId of ownedPtyIds()) {
    const wcId = ptyOwnerWebContentsId(ptyId)
    if (seen.has(ptyId) || wcId === undefined) continue
    const snap = (await rendererCall(wcId, { kind: 'snapshot', payload: { ptyId } }, 3000).catch(() => null)) as ExecSnapshot | null
    for (const term of snap?.terminals ?? []) {
      if (seen.has(term.ptyId)) continue
      seen.add(term.ptyId)
      out.push({ ptyId: term.ptyId, wcId, workspace: snap?.workspace ?? '', term })
    }
  }
  return out
}

async function findAgent(ref: string): Promise<FoundAgent> {
  const want = ref.trim()
  if (!want) throw new Error('Pass id: an agent id from satura agents (the first 8 characters are enough).')
  const hits = (await allAgents()).filter((a) => a.ptyId === want || a.ptyId.startsWith(want))
  if (!hits.length) throw new Error(`No terminal ${want} is open in Satura Space. satura agents lists them.`)
  if (hits.length > 1) throw new Error(`${want} matches ${hits.length} terminals: ${hits.map((h) => h.ptyId.slice(0, 8)).join(', ')}. Pass more characters.`)
  return hits[0]
}

async function stillOpen(a: FoundAgent): Promise<boolean> {
  const snap = (await rendererCall(a.wcId, { kind: 'snapshot', payload: { ptyId: a.ptyId } }, 3000).catch(() => null)) as ExecSnapshot | null
  return !!snap?.terminals.some((t) => t.ptyId === a.ptyId)
}

function ago(ms: number): string {
  const s = Math.max(0, Math.round(ms / 1000))
  if (s < 60) return `${s}s`
  const m = Math.floor(s / 60)
  return m < 60 ? `${m}m${String(s % 60).padStart(2, '0')}s` : `${Math.floor(m / 60)}h${String(m % 60).padStart(2, '0')}m`
}

const RUN_STATE: Record<string, AgentActivity['state']> = { working: 'working', 'needs-input': 'waiting', finished: 'done', exited: 'idle' }

function stateOf(a: FoundAgent, act: AgentActivity | null): AgentActivity['state'] {
  if (act && act.since) return act.state
  return RUN_STATE[a.term?.status ?? ''] ?? 'idle'
}

function brief(a: FoundAgent, act: AgentActivity | null): Record<string, unknown> {
  const now = Date.now()
  const state = stateOf(a, act)
  const tool = act?.active.filter((t) => !t.child).pop() ?? act?.active[act.active.length - 1]
  const doing = act?.todos.find((t) => t.status === 'in_progress')
  const done = act?.todos.filter((t) => t.status === 'completed').length ?? 0
  return {
    id: a.ptyId.slice(0, 8),
    agent: a.term?.agentId ?? null,
    label: (a.term?.label ?? '').replace(/^[^\p{L}\p{N}]+\s*/u, ''),
    project: a.workspace,
    folder: a.term?.cwd ?? '',
    state,
    for: act?.since ? ago(now - act.since) : '',
    wait: act?.wait ? [act.wait.label, act.wait.detail].filter(Boolean).join(': ') : null,
    step: tool ? [tool.label, tool.detail].filter(Boolean).join(': ') + ` (${ago(now - tool.at)})` : null,
    todos: act?.todos.length ? `${done}/${act.todos.length}${doing ? `, now: ${doing.text}` : ''}` : null,
    outcome: state === 'working' ? null : act?.outcome ?? null
  }
}

async function readAgent(a: FoundAgent, messages: number, screen: number): Promise<Record<string, unknown>> {
  const act = agentActivityOf(a.ptyId)
  const out: Record<string, unknown> = { ...brief(a, act), prompt: act?.prompt || null }
  const tail = a.term?.sessionId && a.term.cwd && messages > 0 ? await claudeTranscriptTail(a.term.cwd, a.term.sessionId, messages).catch(() => null) : null
  if (tail?.length) out.messages = tail.map((m) => ({ ...m, text: clip(m.text, 1500) }))
  else if (act?.lastMessage) out.messages = [{ role: 'assistant', at: act.stopAt ? new Date(act.stopAt).toISOString() : '', text: act.lastMessage }]
  if (screen > 0 || !out.messages || out.state === 'waiting') {
    const shown = (await rendererCall(a.wcId, { kind: 'handle', payload: { name: 'terminal.text', params: { ptyId: a.ptyId, lines: screen || 15 }, workspaceId: null, projectRoot: '' } }).catch(() => null)) as { ok?: boolean; value?: { lines?: string[] } } | null
    if (shown?.ok && shown.value?.lines) out.screen = shown.value.lines.map((l) => l.replace(/([─━═-])\1{7,}/g, '$1$1$1').replace(/ {8,}/g, '   '))
  }
  return out
}

async function typeInto(ptyId: string, text: string, signal: AbortSignal): Promise<'sent' | 'shell'> {
  const provider = getLocalPtyProvider()
  if (!provider || !(await provider.hasChildProcesses(ptyId).catch(() => false))) return 'shell'
  writePtyInput(ptyId, pasteSequence(text))
  await sleep(submitDelayMs(text), signal)
  writePtyInput(ptyId, SUBMIT_KEY)
  return 'sent'
}

function clip(s: string, n: number): string {
  return s.length > n ? `${s.slice(0, n - 1)}…` : s
}

defineHandle({
  name: 'agent.list',
  side: 'main',
  released: true,
  description:
    'Lists every agent terminal open in Satura Space, in all windows and projects: id (first 8 characters of its ptyId), agent, label, project, folder, state (working, waiting for you, done, idle) and for how long, what it waits for, its current step (the tool running now) and todo progress. Returns { agents }.',
  params: {},
  async run() {
    const rows = (await allAgents())
      .filter((a) => a.term?.agentId)
      .map((a) => ({ ...brief(a, agentActivityOf(a.ptyId)), parent: a.term?.parentPtyId ? a.term.parentPtyId.slice(0, 8) : null }))
    return { agents: rows }
  }
})

defineHandle({
  name: 'agent.read',
  side: 'main',
  released: true,
  description:
    "Reads one agent in short, in any window: id (ptyId or its first 8 characters), state and for how long, what it waits for (permission, question, input), its current step and todo progress, the last prompt, and its last messages (messages: how many, from the Claude transcript, or the last reply its Stop hook gave). screen: how many lines of its terminal screen to add; agents without a transcript always get 15. Returns that summary.",
  params: { id: '', messages: 2, screen: 0 },
  async run(p) {
    return readAgent(await findAgent(String(p.id ?? '')), Math.max(0, Number(p.messages ?? 2)), Math.max(0, Number(p.screen ?? 0)))
  }
})

defineHandle({
  name: 'agent.send',
  side: 'main',
  released: true,
  agentOnly: true,
  description:
    "Types into agent id (ptyId or its first 8 characters) in any window. text is pasted and submitted with Enter, like agents.send. keys are sent one at a time after it, each a key name (enter, esc, ctrl-c, tab, up, down) or literal characters such as '1' to answer a permission or question prompt. Fails when only a shell runs in that terminal. Returns id and at, the send time in ms, for agent.wait after.",
  params: { id: '', text: '', keys: [] as string[] },
  async run(p, ctx) {
    const a = await findAgent(String(p.id ?? ''))
    const at = Date.now()
    const text = String(p.text ?? '')
    if (text.trim()) {
      const r = ptyOwnerWebContentsId(a.ptyId) !== undefined ? await agentExecService().tell(a.ptyId, text) : await typeInto(a.ptyId, text, ctx.signal)
      if (r === 'gone') throw new Error(`Terminal ${a.ptyId.slice(0, 8)} closed.`)
      if (r === 'shell') throw new Error(`No agent is running in terminal ${a.ptyId.slice(0, 8)}, only its shell, so nothing was typed.`)
    }
    const keys = Array.isArray(p.keys) ? p.keys.map(String) : []
    for (const key of keys) {
      await sleep(300, ctx.signal)
      writePtyInput(a.ptyId, KEYS[key.toLowerCase()] ?? key)
    }
    ctx.log(`sent to ${a.ptyId.slice(0, 8)}: ${clip(text.replace(/\s+/g, ' '), 80)}${keys.length ? ` keys ${keys.join(' ')}` : ''}`)
    return { id: a.ptyId.slice(0, 8), at }
  }
})

defineHandle({
  name: 'agent.wait',
  side: 'main',
  released: true,
  description:
    "Waits until agent id stops working: its turn ended (done or idle), it waits for you (permission, question, input), or its terminal closed. after (ms, as agent.send returns): only a turn that started at or after this time counts, so a wait right after a send does not return on the previous turn. seconds is the deadline. Returns agent.read's summary plus timedOut, or closed when the terminal went away.",
  params: { id: '', seconds: 600, after: 0, messages: 1 },
  async run(p, ctx) {
    const a = await findAgent(String(p.id ?? ''))
    const after = Number(p.after) || 0
    const deadline = Date.now() + Math.max(1, Number(p.seconds) || 600) * 1000
    let started = after === 0
    for (let n = 0; ; n++) {
      if (n % 5 === 0 && !(await stillOpen(a))) return { id: a.ptyId.slice(0, 8), closed: true }
      const act = agentActivityOf(a.ptyId)
      const state = stateOf(a, act)
      if (state === 'working' || (act?.turnAt ?? 0) >= after) started = true
      if (started && state !== 'working') return { ...(await readAgent(a, Math.max(0, Number(p.messages ?? 1)), 0)), timedOut: false }
      if (Date.now() >= deadline || ctx.signal.aborted) return { ...(await readAgent(a, Math.max(0, Number(p.messages ?? 1)), 0)), timedOut: true }
      await sleep(1000, ctx.signal)
    }
  }
})

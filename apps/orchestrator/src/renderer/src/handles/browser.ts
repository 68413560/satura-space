import { useAppStore } from '../store'
import { openInBrowserTab } from '../lib/browser/open-link'
import { defineHandle, type RendererCtx } from './registry'

interface WebviewEl extends HTMLElement {
  executeJavaScript(code: string, userGesture?: boolean): Promise<unknown>
  getURL(): string
  getTitle(): string
  isLoading(): boolean
}

function browserTabs(workspaceId: string): { id: string; url: string }[] {
  return (useAppStore.getState().tabsByWorkspace[workspaceId] ?? []).filter((t) => t.contentType === 'browser').map((t) => ({ id: t.id, url: (t as { url?: string }).url ?? '' }))
}

function webviewOf(workspaceId: string, tab: string): { tabId: string; view: WebviewEl } {
  const tabs = browserTabs(workspaceId)
  const pick = tab ? tabs.find((t) => t.id === tab) : tabs[tabs.length - 1]
  if (!pick) throw new Error(tab ? `No Browser tab ${tab} in this project.` : 'This project has no Browser tab: open one with browser.open.')
  const view = document.querySelector(`[data-browser-tab="${CSS.escape(pick.id)}"] webview`) as WebviewEl | null
  if (!view) throw new Error(`Browser tab ${pick.id} is not shown, so its page is not loaded: show it with app.switchTab.`)
  return { tabId: pick.id, view }
}

async function settled(view: WebviewEl, ms: number): Promise<void> {
  const until = Date.now() + ms
  while (Date.now() < until) {
    try {
      if (!view.isLoading()) return
    } catch {
    }
    await new Promise((r) => setTimeout(r, 200))
  }
}

defineHandle({
  name: 'browser.open',
  side: 'renderer',
  released: true,
  agentOnly: true,
  description:
    "Opens url in a Browser tab of the project, beside the game, like a terminal link opened in Satura Space: in the tab group that already holds a Browser tab, else beside the active group. The window keeps showing whichever project it shows. Waits up to 15 s for the page to load. Returns tabId, url and title.",
  params: { url: '' },
  async run(p, ctx: RendererCtx) {
    const url = String(p.url ?? '').trim()
    if (!/^https?:\/\//i.test(url)) throw new Error('url must start with http:// or https://')
    const tabId = openInBrowserTab(url, undefined, ctx.workspaceId)
    if (!tabId) throw new Error('No project workspace to open the Browser tab in.')
    let view: WebviewEl | null = null
    for (let i = 0; i < 50 && !view; i++) {
      await new Promise((r) => setTimeout(r, 100))
      view = document.querySelector(`[data-browser-tab="${CSS.escape(tabId)}"] webview`) as WebviewEl | null
    }
    if (!view) return { tabId, url, title: null }
    await new Promise<void>((r) => {
      const done = (): void => r()
      view!.addEventListener('dom-ready', done, { once: true })
      setTimeout(done, 15000)
    })
    await settled(view, 15000)
    return { tabId, url: view.getURL(), title: view.getTitle() }
  }
})

defineHandle({
  name: 'browser.eval',
  side: 'renderer',
  released: true,
  agentOnly: true,
  description:
    "Runs js inside the page of a Browser tab of the project (tab: its id from browser.open, default the newest) and returns its value; an expression or an async IIFE, the value must be JSON. Reads and drives the page the way a person sees it: document.title, querySelector(...).click(), filling inputs. The tab must be shown. Returns { tabId, url, title, value }.",
  params: { js: '', tab: '' },
  async run(p, ctx: RendererCtx) {
    const { tabId, view } = webviewOf(ctx.workspaceId, String(p.tab ?? ''))
    const value = await view.executeJavaScript(String(p.js ?? ''), true)
    await settled(view, 5000)
    return { tabId, url: view.getURL(), title: view.getTitle(), value: value === undefined ? null : value }
  }
})

import { useCallback, useEffect, useRef, useState } from 'react'
import * as Y from 'yjs'
import { Awareness, applyAwarenessUpdate, encodeAwarenessUpdate, removeAwarenessStates } from 'y-protocols/awareness'
import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr'
import { isAxiosError } from 'axios'
import { CSRF_HEADER } from '@/api/identity'
import { compactLive, joinLive, pullLive, pushLive, sendAwareness, type LiveUpdate } from '@/api/pages'
import { seedUpdate } from './liveDoc'

const REMOTE = 'remote'
const COLORS = ['#c0392b', '#2471a3', '#1e8449', '#b9770e', '#7d3c98', '#117a65', '#a04000', '#2e4053']

const toB64 = (u: Uint8Array) => {
  let s = ''
  for (let i = 0; i < u.length; i += 0x8000) s += String.fromCharCode(...u.subarray(i, i + 0x8000))
  return btoa(s)
}
const fromB64 = (b: string) => Uint8Array.from(atob(b), (c) => c.charCodeAt(0))
const is409 = (e: unknown) => isAxiosError(e) && e.response?.status === 409

export interface LivePerson {
  clientId: number
  name: string
  color: string
  /** The web part or section this person has selected. */
  selection?: string | null
}

export interface LiveSession {
  doc: Y.Doc
  awareness: Awareness
  epoch: number
  /** Every update up to this number is in the document (sent with each auto-save). */
  applied: () => number
  me: { name: string; color: string }
}

interface LiveEvents {
  session: (s: LiveSession) => void
  people: (p: LivePerson[]) => void
  error: (e: unknown) => void
  restarted: (by: string | null) => void
}

/** One generation of the session: its document, presence and what is still to send or to receive. */
class Generation {
  readonly doc = new Y.Doc()
  readonly awareness = new Awareness(this.doc)
  applied = 0
  readonly seen = new Set<number>()
  pending: Uint8Array[] = []
  sending = false
  pulling = false
  closed = false
  readonly epoch: number
  constructor(epoch: number) {
    this.epoch = epoch
  }

  take(updates: LiveUpdate[]) {
    Y.transact(this.doc, () => updates.forEach((u) => Y.applyUpdate(this.doc, fromB64(u.data), REMOTE)), REMOTE)
    updates.forEach((u) => this.seen.add(u.seq))
    this.advance()
  }

  advance() {
    while (this.seen.has(this.applied + 1)) this.seen.delete(++this.applied)
  }
}

/**
 * The live editing session of a page (BlueSite Phase 11). Joins over HTTP (the log so far, or the working copy to build the first state
 * from), sends this editor's changes as Yjs updates, receives the others' through /hubs/notifications (fetching what the realtime message
 * did not carry or what was missed), shares presence (y-protocols awareness), and starts again with a fresh document when the session
 * restarts (someone discarded the changes or restored a version).
 */
class LiveConnection {
  private gen: Generation | null = null
  private readonly tab = Math.random().toString(36).slice(2, 14)
  readonly color = COLORS[Math.floor(Math.random() * COLORS.length)]!
  private readonly hub: HubConnection
  private readonly started: Promise<unknown>
  private poll: number | undefined
  private awarenessTimer: number | undefined
  private stopped = false
  private readonly pageId: string
  private readonly user: { id?: string; name: string }
  private readonly events: LiveEvents

  constructor(pageId: string, user: { id?: string; name: string }, events: LiveEvents) {
    this.pageId = pageId
    this.user = user
    this.events = events
    this.hub = new HubConnectionBuilder()
      .withUrl('/hubs/notifications', { headers: { [CSRF_HEADER]: '1' } })
      .withAutomaticReconnect([0, 2_000, 5_000, 10_000, 30_000])
      .configureLogging(LogLevel.Warning)
      .build()
    this.hub.on('pageUpdate', (e: { pageId: string; epoch: number; seq: number; data: string | null; origin: string | null }) => {
      const g = this.gen
      if (e.pageId !== pageId || !g) return
      if (e.epoch !== g.epoch) {
        if (e.epoch > g.epoch) void this.restart(null)
        return
      }
      if (e.origin === this.tab || e.seq <= g.applied) return
      if (e.data) g.take([{ seq: e.seq, data: e.data }])
      if (!e.data || g.seen.size > 0) void this.pull()
    })
    this.hub.on('pageAwareness', (e: { pageId: string; epoch: number; data: string; origin: string | null }) => {
      if (e.pageId === pageId && e.origin !== this.tab && this.gen) applyAwarenessUpdate(this.gen.awareness, fromB64(e.data), REMOTE)
    })
    this.hub.on('pageReset', (e: { pageId: string; epoch: number; by: string | null }) => {
      if (e.pageId === pageId && this.gen && e.epoch > this.gen.epoch) void this.restart(e.by)
    })
    const join = () => this.hub.invoke('JoinPage', pageId).then(() => this.pull()).catch(() => undefined)
    this.hub.onreconnected(() => void join())
    this.started = this.hub.start().then(join).catch(() => undefined)
    // Safety net when the realtime connection is down: catch up every 15 s.
    this.poll = window.setInterval(() => void this.pull(), 15_000)
    this.start().catch((e: unknown) => events.error(e))
  }

  private async start() {
    const state = await joinLive(this.pageId)
    if (this.stopped) return
    this.closeGeneration()
    const g = new Generation(state.epoch)
    g.awareness.setLocalStateField('user', { name: this.user.name, color: this.color, id: this.user.id })
    // The log starts after a compacted state numbered like its last update: count from the first one present.
    if (state.updates.length > 0) g.applied = state.updates[0]!.seq - 1
    g.take(state.updates)
    g.doc.on('update', (update: Uint8Array, origin: unknown) => {
      if (origin === REMOTE || g.closed) return
      g.pending.push(update)
      void this.flush()
    })
    // A new session: build the first state from the working copy (the same bytes in every browser) and send it.
    if (state.updates.length === 0) Y.applyUpdate(g.doc, seedUpdate(state.content, state.title), 'seed')
    g.awareness.on('change', ({ added, updated, removed }: { added: number[]; updated: number[]; removed: number[] }, origin: unknown) => {
      // Someone new: tell them who is already here.
      if (origin === REMOTE && added.some((c) => c !== g.doc.clientID)) this.shareAwareness()
      if (added.length + updated.length + removed.length > 0) this.events.people(this.peopleOf(g))
    })
    g.awareness.on('update', ({ updated }: { updated: number[] }, origin: unknown) => {
      if (origin !== REMOTE && updated.includes(g.doc.clientID)) this.shareAwareness()
    })
    this.gen = g
    this.events.session({ doc: g.doc, awareness: g.awareness, epoch: g.epoch, applied: () => g.applied, me: { name: this.user.name, color: this.color } })
    this.events.people([])
    this.shareAwareness()
    void this.flush()
  }

  private peopleOf(g: Generation): LivePerson[] {
    return [...g.awareness.getStates().entries()]
      .filter(([c, st]) => c !== g.doc.clientID && st.user)
      .map(([c, st]) => ({ clientId: c, name: String(st.user.name), color: String(st.user.color), selection: (st.selection as string | null | undefined) ?? null }))
  }

  private shareAwareness() {
    window.clearTimeout(this.awarenessTimer)
    this.awarenessTimer = window.setTimeout(() => {
      const g = this.gen
      if (!g) return
      const data = toB64(encodeAwarenessUpdate(g.awareness, [g.doc.clientID]))
      void sendAwareness(this.pageId, { epoch: g.epoch, data, origin: this.tab }).catch(() => undefined)
    }, 120)
  }

  private async restart(by: string | null) {
    try {
      await this.start()
      this.events.restarted(by)
    } catch (e) {
      this.events.error(e)
    }
  }

  /** Fetches what is missing (a gap in the numbers, a change too large for the realtime message, a missed message). */
  private async pull() {
    const g = this.gen
    if (!g || g.pulling) return
    g.pulling = true
    try {
      const updates = await pullLive(this.pageId, g.epoch, g.applied)
      if (this.gen === g) g.take(updates)
    } catch (e) {
      if (is409(e) && this.gen === g) void this.restart(null)
    } finally {
      g.pulling = false
    }
  }

  /** Sends this editor's changes one batch at a time (all changes made while a batch travels go together in the next one). */
  async flush(): Promise<void> {
    const g = this.gen
    if (!g || g.sending || g.pending.length === 0) return
    g.sending = true
    const batch = Y.mergeUpdates(g.pending)
    g.pending = []
    try {
      const r = await pushLive(this.pageId, { epoch: g.epoch, data: toB64(batch), origin: this.tab })
      g.seen.add(r.seq)
      g.advance()
      if (r.compact && g.seen.size === 0)
        void compactLive(this.pageId, { epoch: g.epoch, upTo: g.applied, data: toB64(Y.encodeStateAsUpdate(g.doc)) }).catch(() => undefined)
    } catch (e) {
      if (is409(e)) {
        // The session started again: what was not sent yet goes with the old document (the others restart too).
        if (this.gen === g) void this.restart(null)
        return
      }
      g.pending.unshift(batch)
      await new Promise((r) => window.setTimeout(r, 2_000))
    } finally {
      g.sending = false
    }
    if (this.gen === g && g.pending.length > 0) void this.flush()
  }

  /** Waits until what this editor changed has been sent (before saving a version or leaving). */
  async drain() {
    for (let i = 0; i < 30 && this.gen && (this.gen.pending.length > 0 || this.gen.sending); i++) {
      await this.flush()
      await new Promise((r) => window.setTimeout(r, 100))
    }
  }

  select(id: string | null) {
    this.gen?.awareness.setLocalStateField('selection', id)
  }

  private closeGeneration() {
    const g = this.gen
    if (!g) return
    g.closed = true
    removeAwarenessStates(g.awareness, [g.doc.clientID], 'leave')
    void sendAwareness(this.pageId, { epoch: g.epoch, data: toB64(encodeAwarenessUpdate(g.awareness, [g.doc.clientID])), origin: this.tab }).catch(() => undefined)
    g.awareness.destroy()
    this.gen = null
  }

  stop() {
    this.stopped = true
    window.clearInterval(this.poll)
    window.clearTimeout(this.awarenessTimer)
    void this.flush()
    this.closeGeneration()
    void this.started.finally(() => {
      if (this.hub.state === HubConnectionState.Connected) void this.hub.invoke('LeavePage', this.pageId).catch(() => undefined).finally(() => void this.hub.stop())
      else void this.hub.stop()
    })
  }
}

/** React side of the live session: the current document, who else is here, and the session's errors and restarts. */
export function useLiveSession(pageId: string, user: { id?: string; name: string }, onRestart: (by: string | null) => void) {
  const [session, setSession] = useState<LiveSession | null>(null)
  const [error, setError] = useState<unknown>(null)
  const [people, setPeople] = useState<LivePerson[]>([])
  const connection = useRef<LiveConnection | null>(null)
  const restarted = useRef(onRestart)
  const { id: userId, name } = user

  useEffect(() => {
    restarted.current = onRestart
  }, [onRestart])

  useEffect(() => {
    const c = new LiveConnection(pageId, { id: userId, name }, { session: setSession, people: setPeople, error: setError, restarted: (by) => restarted.current(by) })
    connection.current = c
    return () => {
      c.stop()
      connection.current = null
    }
  }, [pageId, userId, name])

  const select = useCallback((id: string | null) => connection.current?.select(id), [])
  const flush = useCallback(async () => {
    await connection.current?.drain()
  }, [])
  return { session, error, people, select, flush }
}

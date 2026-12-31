import { api } from './client'
import type { FeedbackArea } from './feedback'

/** Whether to show the recommendation survey now. A yes counts as asked: the server says no for the next 90 days. */
export async function askNps(): Promise<boolean> {
  const { data } = await api.post<{ ask?: boolean }>('/feedback/nps/ask')
  return data.ask === true
}

export async function answerNps(body: { score: number; area: FeedbackArea | null; comment: string | null }): Promise<void> {
  await api.post('/feedback/nps', body)
}

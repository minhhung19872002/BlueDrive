import { api } from './client'

export type FeedbackKind = 'praise' | 'problem' | 'suggestion'
export const FEEDBACK_AREAS = ['files', 'sharing', 'office', 'sync', 'sites', 'search', 'mobile', 'admin', 'other'] as const
export type FeedbackArea = (typeof FEEDBACK_AREAS)[number]

export interface FeedbackRequest {
  kind: FeedbackKind
  rating: number | null
  text: string
  area: FeedbackArea
  platform: 'web'
  appVersion: string | null
  /** Without it the server keeps no sender with the feedback. */
  contactAllowed: boolean
}

/** Feedback about the product; administrators read it in BlueAdmin (Health › Product feedback). */
export async function sendFeedback(body: FeedbackRequest): Promise<void> {
  await api.post('/feedback', body)
}

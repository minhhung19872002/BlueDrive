/** A property of a web part as its pane edits it (the server checks the same property against the type's JSON Schema). */
export interface Field {
  key: string
  label: string
  kind: 'text' | 'textarea' | 'number' | 'switch' | 'select' | 'image' | 'file' | 'library' | 'tags' | 'list' | 'siteList' | 'listView' | 'listColumns' | 'sites' | 'person' | 'people' | 'datetime' | 'customWebPart' | 'customProps' | 'news'
  options?: string[]
  /** select: several values. */
  multiple?: boolean
  min?: number
  max?: number
  rows?: number
  accept?: string
  hint?: string
  /** list: the fields of each item, its label, the new item's values, the maximum count. */
  fields?: Field[]
  itemLabel?: string
  newItem?: Record<string, unknown>
  maxItems?: number
}

export const CODE_LANGUAGES = [
  'plaintext', 'csharp', 'javascript', 'typescript', 'python', 'java', 'sql', 'json', 'xml', 'html', 'css', 'bash', 'powershell', 'go', 'rust', 'cpp', 'yaml', 'markdown',
]

/**
 * Prints one image or text file through a hidden frame (OD-134), so only the content is printed — not the viewer around it.
 * Text is fetched and put in a <pre>; an image is waited for before the print dialog opens.
 */
export async function printContent(kind: 'image' | 'text', url: string, title: string): Promise<void> {
  const frame = document.createElement('iframe')
  frame.setAttribute('aria-hidden', 'true')
  frame.style.cssText = 'position:fixed;right:0;bottom:0;width:0;height:0;border:0;visibility:hidden'
  document.body.appendChild(frame)
  const remove = () => setTimeout(() => frame.remove(), 1000)
  try {
    const doc = frame.contentDocument
    const win = frame.contentWindow
    if (!doc || !win) return
    doc.title = title
    const style = doc.createElement('style')
    style.textContent =
      '@page{margin:12mm}body{margin:0}img{display:block;max-width:100%;max-height:100vh;margin:0 auto;object-fit:contain}' +
      'pre{white-space:pre-wrap;word-break:break-word;font:12px/1.45 ui-monospace,Consolas,monospace;margin:0}'
    doc.head.appendChild(style)
    if (kind === 'image') {
      const img = doc.createElement('img')
      img.alt = title
      await new Promise<void>((resolve, reject) => {
        img.onload = () => resolve()
        img.onerror = () => reject(new Error('image'))
        img.src = url
      })
      doc.body.appendChild(img)
    } else {
      const res = await fetch(url, { credentials: 'include' })
      if (!res.ok) throw new Error(`HTTP ${res.status}`)
      const pre = doc.createElement('pre')
      pre.textContent = await res.text()
      doc.body.appendChild(pre)
    }
    win.addEventListener('afterprint', remove, { once: true })
    win.focus()
    win.print()
  } finally {
    remove()
  }
}

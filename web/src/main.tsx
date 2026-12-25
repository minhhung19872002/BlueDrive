import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { isInDesktopEditors } from '@/features/office/ooDesktop'
import { App as AntApp } from 'antd'
import { QueryClientProvider } from '@tanstack/react-query'
import { BrowserRouter } from 'react-router-dom'
import 'antd/dist/reset.css'
import './styles/global.css'
import './styles/print.css'
import './styles/sites.css'
import './styles/pages.css'
import './styles/lists.css'
import 'highlight.js/styles/github.css'
import './i18n'
import { watchIconNames } from './a11y/iconNames'
import { hostKind, loadIdentity, movedTo } from './api/identity'
import AntdAppBridge from './components/AntdAppBridge'
import LocaleRoot from './components/LocaleRoot'
import { queryClient } from './queryClient'
import AppRoutes from './routes'

// Inside ONLYOFFICE Desktop Editors the app header is hidden (the desktop app has its own tabs and sign-out).
if (isInDesktopEditors()) document.documentElement.classList.add('bd-oo-desktop')
// Screen readers: no English icon names before the labels of buttons, links and menu items.
watchIconNames()

// Tokens of the former built-in sign-in, left in the browser by an older version.
localStorage.removeItem('bluedrive-auth')

/** Addresses that only lead elsewhere: BlueSite's common one (sign in, then the organisation's own) and a name that was changed. */
function leaves(): boolean {
  const { pathname, search, hash } = window.location
  if (hostKind() === 'moved' && movedTo()) window.location.replace(`${movedTo()}${pathname}${search}${hash}`)
  else if (hostKind() === 'root' && pathname !== '/login') window.location.replace(`/api/v1/auth/signin?${new URLSearchParams({ returnUrl: pathname + search }).toString()}`)
  else return false
  return true
}

void loadIdentity().then(() => {
  if (leaves()) return
  if (hostKind() !== 'drive') {
    document.title = 'BlueSite'
    document.querySelector('link[rel="icon"]')?.setAttribute('href', '/bluesite.svg')
  }
  createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <LocaleRoot>
      <AntApp>
        <AntdAppBridge />
        <QueryClientProvider client={queryClient}>
          <BrowserRouter>
            <AppRoutes />
          </BrowserRouter>
        </QueryClientProvider>
      </AntApp>
    </LocaleRoot>
  </StrictMode>,
  )
})

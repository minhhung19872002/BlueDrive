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
import { loadIdentityMode } from './api/identity'
import AntdAppBridge from './components/AntdAppBridge'
import LocaleRoot from './components/LocaleRoot'
import { queryClient } from './queryClient'
import AppRoutes from './routes'

// Inside ONLYOFFICE Desktop Editors the app header is hidden (the desktop app has its own tabs and sign-out).
if (isInDesktopEditors()) document.documentElement.classList.add('bd-oo-desktop')
// Screen readers: no English icon names before the labels of buttons, links and menu items.
watchIconNames()

// BlueID (BFF) or built-in sign-in: known before the first screen renders.
void loadIdentityMode().then(() => createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <LocaleRoot>
      <AntApp>
        <AntdAppBridge />
        <QueryClientProvider client={queryClient}>
          <BrowserRouter future={{ v7_startTransition: true, v7_relativeSplatPath: true }}>
            <AppRoutes />
          </BrowserRouter>
        </QueryClientProvider>
      </AntApp>
    </LocaleRoot>
  </StrictMode>,
))

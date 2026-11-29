import { QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { queryClient } from './api/queries.ts'
import { App } from './App.tsx'
import { SessionProvider } from './auth/session.tsx'
import './index.css'
import { initTheme } from './ui/theme.ts'
import { ToastProvider } from './ui/Toast.tsx'

const root = document.getElementById('root')
if (!root) {
  throw new Error('Element #root is missing in index.html.')
}

initTheme()

createRoot(root).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <SessionProvider>
        <ToastProvider>
          <App />
        </ToastProvider>
      </SessionProvider>
    </QueryClientProvider>
  </StrictMode>,
)

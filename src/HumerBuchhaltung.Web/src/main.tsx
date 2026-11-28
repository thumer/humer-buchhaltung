import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { App } from './App.tsx'
import { SessionProvider } from './auth/session.tsx'
import './index.css'

const root = document.getElementById('root')
if (!root) {
  throw new Error('Element #root is missing in index.html.')
}

createRoot(root).render(
  <StrictMode>
    <SessionProvider>
      <App />
    </SessionProvider>
  </StrictMode>,
)

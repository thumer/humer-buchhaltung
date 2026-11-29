// Worker for detection and straightening, so that the camera view and the page stay smooth.
// Loaded from the own address as a separate file (script-src 'self' covers it).

import { handleWork, type WorkRequest } from './work.ts'

// The project's TypeScript setup knows the window, not the worker; this is the part used here.
const scope = self as unknown as {
  onmessage: ((event: MessageEvent<WorkRequest>) => void) | null
  postMessage(message: unknown, transfer: Transferable[]): void
}

scope.onmessage = (event) => {
  const { response, transfer } = handleWork(event.data)
  scope.postMessage(response, transfer)
}

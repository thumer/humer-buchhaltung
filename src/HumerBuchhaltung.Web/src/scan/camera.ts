// The live camera: started while `active`, stopped when the view closes, the page is left or
// the tab goes to the background (iOS takes the camera away then anyway), restarted when the
// tab comes back.

import { useCallback, useEffect, useMemo, useRef, useState } from 'react'

export type CameraFailure = 'unsupported' | 'denied' | 'notfound' | 'error'

export type CameraState =
  | { status: 'starting' }
  | { status: 'live'; width: number; height: number; torch: boolean | null; label: string }
  | { status: 'failed'; reason: CameraFailure; detail: string }

/** Only in a secure context (HTTPS or localhost) does the browser offer the camera at all. */
export function liveCameraSupported(): boolean {
  return typeof window !== 'undefined' && window.isSecureContext && typeof navigator.mediaDevices?.getUserMedia === 'function'
}

/**
 * The back camera at the highest resolution it offers up to 4K. Safari on the iPhone chooses
 * the nearest format it supports; the diagnostics show which one it was.
 */
const constraints: MediaStreamConstraints = {
  audio: false,
  video: { facingMode: { ideal: 'environment' }, width: { ideal: 3840 }, height: { ideal: 2160 } },
}

export function useCamera(active: boolean) {
  const videoRef = useRef<HTMLVideoElement | null>(null)
  const streamRef = useRef<MediaStream | null>(null)
  const [visible, setVisible] = useState(() => document.visibilityState === 'visible')
  // Counts the starts; an answer of an earlier start (before the tab was hidden) no longer counts.
  const [run, setRun] = useState(0)
  const [result, setResult] = useState<{ run: number; state: CameraState } | null>(null)
  const supported = liveCameraSupported()

  // One object per change, so that effects depending on the state do not run on every render.
  const state = useMemo<CameraState>(
    () =>
      !supported
        ? { status: 'failed', reason: 'unsupported', detail: window.isSecureContext ? 'no getUserMedia' : 'not a secure context' }
        : result && result.run === run
          ? result.state
          : { status: 'starting' },
    [supported, result, run],
  )

  useEffect(() => {
    const onVisibility = () => {
      const now = document.visibilityState === 'visible'
      setVisible(now)
      if (now) setRun((n) => n + 1)
    }
    document.addEventListener('visibilitychange', onVisibility)
    return () => document.removeEventListener('visibilitychange', onVisibility)
  }, [])

  /**
   * Ref for the video element. A callback, because the element may appear after the stream
   * (a full-screen view mounts its content a moment later) or before it.
   */
  const attachVideo = useCallback((element: HTMLVideoElement | null) => {
    videoRef.current = element
    const stream = streamRef.current
    if (element && stream && element.srcObject !== stream) {
      element.srcObject = stream
      void element.play().catch(() => undefined)
    }
  }, [])

  useEffect(() => {
    if (!active || !visible || !supported) return
    let cancelled = false
    const setState = (next: CameraState) => setResult({ run, state: next })
    navigator.mediaDevices
      .getUserMedia(constraints)
      .then((stream) => {
        if (cancelled) {
          stopStream(stream)
          return
        }
        streamRef.current = stream
        attachVideo(videoRef.current)
        const track = stream.getVideoTracks()[0]
        const settings = track?.getSettings() ?? {}
        const capabilities = (track?.getCapabilities?.() ?? {}) as MediaTrackCapabilities & { torch?: boolean }
        setState({
          status: 'live',
          width: settings.width ?? 0,
          height: settings.height ?? 0,
          torch: capabilities.torch ? false : null,
          label: track?.label ?? '',
        })
      })
      .catch((error: unknown) => {
        if (cancelled) return
        const name = error instanceof DOMException ? error.name : ''
        const reason: CameraFailure =
          name === 'NotAllowedError' || name === 'SecurityError' ? 'denied' : name === 'NotFoundError' || name === 'OverconstrainedError' ? 'notfound' : 'error'
        setState({ status: 'failed', reason, detail: name || String(error) })
      })

    return () => {
      cancelled = true
      if (streamRef.current) stopStream(streamRef.current)
      streamRef.current = null
    }
  }, [active, visible, supported, run, attachVideo])

  /** Switches the lamp, where the camera offers one (not every browser does). */
  const setTorch = useCallback(async (on: boolean) => {
    const track = streamRef.current?.getVideoTracks()[0]
    if (!track) return
    const torch = (value: boolean | null) =>
      setResult((current) => (current?.state.status === 'live' ? { ...current, state: { ...current.state, torch: value } } : current))
    try {
      await track.applyConstraints({ advanced: [{ torch: on } as MediaTrackConstraintSet] })
      torch(on)
    } catch {
      torch(null)
    }
  }, [])

  return { videoRef, attachVideo, state, setTorch }
}

function stopStream(stream: MediaStream) {
  for (const track of stream.getTracks()) track.stop()
}

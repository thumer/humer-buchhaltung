// Settings that both the page and the heavy work (in the worker) need. Kept apart so that the
// page does not pull the detection code into its own bundle.

/** Below this score an outline is too doubtful to be offered. Chosen with `npm run scan:benchmark`. */
export const FOUND_THRESHOLD = 0.22

export type ScanFilter = 'original' | 'farbe' | 'graustufen' | 'schwarzweiss'

export const SCAN_FILTERS: readonly { value: ScanFilter; label: string }[] = [
  { value: 'original', label: 'Original' },
  { value: 'farbe', label: 'Farbe' },
  { value: 'graustufen', label: 'Graustufen' },
  { value: 'schwarzweiss', label: 'Schwarz-Weiß' },
]

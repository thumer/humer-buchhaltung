import { useBlocker } from '@tanstack/react-router'

/**
 * Warns before scanned pages would be lost: only while `active`, which a screen sets when it
 * holds pages that the browser does not keep (see DraftPersistence). Covers leaving through the
 * application's own links and reloading or closing the tab.
 */
export function useLeaveWarning(active: boolean) {
  useBlocker({
    shouldBlockFn: () => !window.confirm('Die gescannten Seiten sind noch nicht abgelegt und gehen verloren. Trotzdem weggehen?'),
    enableBeforeUnload: () => active,
    disabled: !active,
  })
}

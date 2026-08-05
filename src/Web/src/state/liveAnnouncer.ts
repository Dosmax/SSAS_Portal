// A single polite live region shared by the whole workspace shell.
// Contract: docs/ux/ACCESSIBILITY.md "Announcements" - query/command/error/stale
// outcomes are announced without moving focus.

import { useCallback, useRef, useState } from "react"

export interface LiveAnnouncer {
  readonly message: string
  readonly announce: (text: string) => void
}

export function useLiveAnnouncer(): LiveAnnouncer {
  const [message, setMessage] = useState("")
  // Repeating the same message needs a forced change so assistive tech re-announces it;
  // a trailing zero-width space toggled per call is a common accessible workaround.
  const toggleRef = useRef(false)

  const announce = useCallback((text: string) => {
    toggleRef.current = !toggleRef.current
    setMessage(text + (toggleRef.current ? "\u200b" : ""))
  }, [])

  return { message, announce }
}

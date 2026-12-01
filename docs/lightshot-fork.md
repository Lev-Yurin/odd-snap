# Lightshot-style capture (experimental)

- Rectangle capture keeps the selected region after mouse release. Original dedicated OCR and other capture hotkeys are unchanged.
- Right/left contextual annotation bar and bottom action bar. Drag inside in rectangle mode; drag edges in any mode. Ctrl+C or Enter copies, Ctrl+S saves PNG, Esc cancels.
- OCR copies text directly; Translate opens the existing result window and starts its configured translator. Install a local translation model or configure an API first.
- Lens attempts a direct Google browser form upload through a one-use localhost page; clipboard/manual upload remains the fallback. This web endpoint is not a guaranteed public API. Google AI Mode still opens the browser with the image in the clipboard. No third-party image host is used.
- This experimental workflow bypasses the existing capture history/output notification when using direct image copy/save. Existing non-rectangle capture modes remain available.
- Native controls, screen edge layout, high DPI and mixed monitor geometry need Windows testing. Context toolbar size is configurable from 100% to 250%, default 200%, with a screen-height cap.

- The experimental toolbar layout has geometry tests for fullscreen and secondary-monitor capture. These have not yet been executed.

- Fork update URLs point to the fork, not upstream. Preview version 0.8.51. Quit original OddSnap before running this portable build; they still share the single-instance lock and hotkeys.

- Fresh settings default to Russian UI and Russian translation target (existing user settings are respected). Last-region tracking now works for held-region actions. Existing dedicated AI redirect retains its immediate-capture behavior. The regular region hotkey remains configurable; defaults to Alt+backtick to avoid automatically taking Print Screen from other apps.

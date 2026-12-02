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

## 0.8.52 — compact panels and Google uploads

- Both panels use square 32 px buttons by default and compact icons with tooltips. Size is configurable from 75% to 175%; the previous oversized setting is deliberately reset by the new settings field.
- Copy is the only image action that writes to the clipboard. Lens submits the selected PNG in the browser directly to Google's v3 upload endpoint. Google AI Mode uses Playwright to attach the image to the actual Google composer, without submitting a question. It opens a dedicated Chrome profile, falling back to Edge; login may be needed once. The existing personal browser profile is not accessed. On failure the user can save the image for manual attachment. Live Google behavior and account/region availability remain external dependencies.

## 0.8.53 — fast frozen selection

- Rectangle workflow captures the desktop once and reuses a native 32-bit memory surface. Native GDI BitBlt draws frozen pixels; mouse movement invalidates old/new outline strips and a compact size label instead of repainting the selection interior. No delayed selection timer, live window hover detection, magnifier or crosshair in this initial stage. Window detection on click remains available. Outside dimming and tools appear after release. Dedicated capture modes retain their existing behavior. The user can choose current-screen capture in settings to reduce memory on multi-monitor setups.
- Held-region layout cached until geometry changes; hover and drag invalidate only affected areas; clip-aware drawing avoids repainting both panels on each annotation movement.
- Performance telemetry: `perf.capture.overlay-first-paint` and `perf.capture.fast-rectangle` report first paint and average/max paint duration. Native surface cleanup is tied to overlay disposal. Actual input latency needs measurement on the user's display.
- Fixed previous Google AI dynamic-menu test failure (unsupported .NET regex flag in Playwright). Google live availability still not verified.

## 0.8.54

- Unified square button size, 4 px padding, 2 px internal spacing and 6 px selection gap for both panels. Both shrink together on small displays.
- Hardware-only Direct2D renderer for initial rectangle selection and moving/resizing an unannotated held rectangle. Both panel textures stay cached on the GPU and are regenerated only for changed size/hover/color/theme. A CPU DIB is allocated only when needed. Native GDI fallback on hardware/device failure. Annotation editing remains GDI/GDI+. Cropping reuses the original or committed bitmap instead of making a duplicate full-desktop bitmap. Logs identify the active backend. Windows GPU and input latency require real-device verification.
- Portable preview publishes multiple files to retain Playwright's driver and verifies it before artifact upload.

## 0.8.55 — stale overlay fixes

- Capture magnifier restored before/during initial selection (existing setting, default enabled); sampling capped at roughly 31 updates/sec. GPU uploads a small lens texture, not the desktop. On selection completion the lens and guides are closed, pending timer work is cancelled, and held mode cannot activate either again. Dedicated color picker remains available separately.
- Direct2D selection uses whole-window invalidation; GDI+ fallback uses a continuous dirty rectangle covering both selections, handles and panel shadows, with full reconciliation on mouse release. Buffered editor no longer mixes native HDC blits with managed clipping. Magnifier clip intersects the existing paint clip. Panel geometry unchanged.

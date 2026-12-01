# Lightshot-style capture (experimental)

- Rectangle capture keeps the selected region after mouse release. Original dedicated OCR and other capture hotkeys are unchanged.
- Right/left contextual annotation bar and bottom action bar. Drag inside in rectangle mode; drag edges in any mode. Ctrl+C or Enter copies, Ctrl+S saves PNG, Esc cancels.
- OCR copies text directly; Translate opens the existing result window and starts its configured translator. Install a local translation model or configure an API first.
- Lens and Google AI open the browser and copy the image locally. The user must paste/upload it; no undocumented automatic upload is implemented.
- This experimental workflow bypasses the existing capture history/output notification when using direct image copy/save. Existing non-rectangle capture modes remain available.
- Native controls, screen edge layout, high DPI and mixed monitor geometry need Windows testing. Icon size uses existing UI scale with a screen-height cap.

- The experimental toolbar layout has geometry tests for fullscreen and secondary-monitor capture. These have not yet been executed.

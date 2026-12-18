# ADR 0001: Overlay window strategy

- Status: accepted, pending validation on Windows (see "Validation")
- Date: 2026-12-17

## Context

The island must be borderless, transparent outside its shape, topmost, absent from the taskbar and Alt+Tab,
never steal focus during passive states, accept clicks only on its shape, animate its size smoothly, and work
with per-monitor DPI. WinUI 3 has no first-class "overlay" window: transparency needs a custom backdrop,
click-through has no built-in API, and resizing an HWND every frame lags behind DirectComposition content.

## Options considered

1. **Resize the HWND every frame to the island's size.** Simple hit-testing, but WinUI content presents a frame
   after the window rectangle changes, which shows as edge wobble during fast springs.
2. **Full-screen transparent window + `WS_EX_LAYERED | WS_EX_TRANSPARENT` toggled by cursor position.**
   True per-pixel click-through, but layered styles conflict with WinUI's swap chain, and toggling requires
   polling the cursor continuously, which costs idle CPU.
3. **Fixed-size envelope + window region (chosen).** The window is sized once to the largest island plus a margin
   and moved only when the anchor moves. The island animates inside it. `SetWindowRgn` with a rounded
   rectangle matching the island is updated per frame (skipped when unchanged at pixel precision).
   Pixels outside the region are neither painted nor hit-tested, so clicks fall through to other apps.
4. **WPF or raw Win32/DirectComposition.** Viable fallback (WPF's `AllowsTransparency` gives per-pixel
   hit-testing), but loses WinUI controls and Fluent styling for the expanded view.

## Decision

Option 3, with these details:

- Styles: `WS_POPUP`, no caption/frame; `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST`;
  `AppWindow.IsShownInSwitchers = false`; Windows 11 corner rounding disabled on the envelope.
- `WM_MOUSEACTIVATE` returns `MA_NOACTIVATE` unless the current state allows focus (expanded).
- `WinUIEx.TransparentTintBackdrop` makes the envelope transparent so antialiased corners blend.
- The region is the island rectangle inflated by 2 DIPs so the antialiased edge is not clipped.
  An empty region hides and disables the window entirely (Hidden and Suspended states).

## Consequences

- Region edges are aliased at the pixel level; the 2-DIP slop keeps the visible (antialiased) edge inside it.
- Shadows outside the region are clipped. The current themes therefore use a 1-px stroke rather than an
  outer drop shadow. A soft shadow would need option 2 or 4.
- Clicks within 2 DIPs outside the visible edge still hit the island.

## Validation (to do on Windows)

1. Island never appears in the taskbar or Alt+Tab; typing in another app continues while clicking the island.
2. Clicks just outside the shape reach the window underneath, at 100%, 150% and 200% scaling.
3. Expanding and collapsing at 60 Hz and 144 Hz shows no edge lag or flicker; `SetWindowRgn` cost < 0.2 ms/frame.
4. Transparent envelope renders correctly with and without the backdrop on Windows 10 and 11.

If 2 or 3 fail, prototype option 4 (WPF host for the island only) before changing anything else, and record
the result here.

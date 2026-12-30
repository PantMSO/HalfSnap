<p align="center"><img src="HalfSnap-logo.png" width="160" alt="HalfSnap logo"></p>

# HalfSnap

**Two "fullscreens" side by side on one ultrawide, plus a picture-in-picture for any window.**

HalfSnap is a small Windows tray app built for 32:9 super-ultrawide monitors such as 5120×1440. It's like a
focused FancyZones: snap any window to the left or right half, make it borderless so it looks fullscreen,
or shrink it into an always-on-top picture-in-picture box.

Its main feature is **fake fullscreen**. When an app goes fullscreen (YouTube, Plex, a game, F11 in a browser), it
**stays in its half, its PiP box, or the window shape it already had**. It doesn't take over the whole monitor.
So you can have a video "fullscreen" on one half and work on the other.

It also comes with a **Stream Deck plugin** that has a key for every action.

## Features

- **Half snapping:** exact left and right halves of the work area. HalfSnap allows for Windows' invisible borders, so the edges line up pixel for pixel.
- **Borderless fill:** removes the title bar and frame so a window fills its half like a fullscreen app.
- **Picture-in-picture for any window:** small, borderless and always on top.
  - Move it between 4 spots along the top or bottom with the arrow keys.
  - Resize it, cycle its opacity (100 / 85 / 65 / 45 %), or make it click-through.
- **Fake fullscreen** (on by default; toggle it with Ctrl+Win+Alt+F or from the tray menu):
  - Fullscreen apps stay inside their window.
  - Video sites lay themselves out at the real window size, even when the window isn't focused (see [How fake fullscreen works](#how-fake-fullscreen-works)).
- **Reset all** puts every window HalfSnap changed back the way it was, and HalfSnap also does this when it exits.
- **Start with Windows** from the tray menu.
- **No install and no dependencies:** a single exe built on the .NET Framework that ships with Windows.

## Hotkeys

Hold **Ctrl + Win + Alt**, then press:

| Key | Action |
|---|---|
| ← / → | Snap the active window to the left / right half (in PiP: move the PiP) |
| ↑ | Toggle borderless fill of its half (in PiP: move the PiP to the top) |
| ↓ | Restore the window (in PiP: move the PiP to the bottom) |
| P | Picture-in-picture on/off |
| + / − | PiP bigger / smaller |
| O | Cycle PiP opacity |
| T | PiP click-through on/off |
| F | Fake fullscreen on/off |
| Backspace | Reset every window HalfSnap has changed |

## Install

1. Download `HalfSnap.exe` from [Releases](../../releases) and run it. It sits in the system tray.
2. Optional: tick **Start with Windows** in the tray menu.

### Stream Deck

1. Download `HalfSnap.streamDeckPlugin` from [Releases](../../releases) and double-click it.
2. Find the **HalfSnap** category in the Stream Deck app and drag keys onto your deck.

The plugin includes its own copy of HalfSnap and starts it for you, so you don't need to install the exe separately.
Installing a newer plugin version hands over from the old one cleanly. The fake fullscreen key shows whether the feature is on or off.

`StreamDeck Key Icons/` holds the key images as plain PNGs, if you'd rather set up your keys by hand.

## Command line

`HalfSnap.exe <command>` sends a command to the copy that's already running, which is useful for macros and other launchers:

`left`, `right`, `fill`, `restore`, `pip`, `pipleft`, `pipright`, `piptop`, `pipbottom`, `bigger`, `smaller`,
`opacity`, `clickthrough`, `fakefs`, `resetall`

To act on a specific window instead of the active one, add `@<window handle>`, for example `right@1512746`.
`--debug` writes a log of fake-fullscreen decisions to `%TEMP%\halfsnap-debug.log`.

## Build from source

Requirements: Windows 10 or 11. Nothing to install, because it uses the C# compiler that ships with the .NET Framework 4.x.

```powershell
powershell -ExecutionPolicy Bypass -File streamdeck\build.ps1
```

This draws all the icons and builds `HalfSnap.exe` and `HalfSnapDeck.exe` (the Stream Deck plugin).
It then packages `HalfSnap.streamDeckPlugin`. Output lands in the repository root.

## How fake fullscreen works

HalfSnap watches for windows that cover their whole monitor without a title bar, using `SetWinEventHook` for
show, foreground and location-change events. When one does, it moves that window back into its zone:
its half, its PiP box, or the last normal shape it had.

Chrome (and other Chromium apps) made this harder than it sounds. Here's what testing turned up:

1. **Chrome vetoes resizes while fullscreen.** It rewrites any move or resize in `WM_WINDOWPOSCHANGING`.
   Resizing with `SWP_NOSENDCHANGING` gets around that.
2. **The page can keep its full-monitor layout.** Even when the window has shrunk, the page may still lay itself
   out for 5120 px. The video ends up off-centre and cropped.
3. **Background windows ignore resizes.** When a fullscreen Chrome window loses focus, it shrinks itself to
   1 px short of the monitor height (a workaround in Chromium for a taskbar bug). In that state it ignores
   `SWP_NOSENDCHANGING` resizes when laying out the page.
4. **Extra resizes start a fight.** Small follow-up resizes can make Chrome snap back to full monitor, over and over.

What works is **two `SetWindowPos` calls back to back**:

- First, a normal call. Chrome may rewrite it, but the call knocks Chrome out of its background state.
- Then the same call with `SWP_NOSENDCHANGING`.

Because of the first call, the page then lays itself out at the real window size, whether Chrome is focused or not.
HalfSnap also counts a borderless window within 2 px of full screen as fullscreen.
If an app keeps forcing itself back to real fullscreen, HalfSnap pauses for 10 seconds and then checks again.

Tested with YouTube and Plex Web in Chrome on a 5120×1440 monitor at 150 % scaling.

## License

[MIT](LICENSE)

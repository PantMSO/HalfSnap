// HalfSnap - split an ultrawide monitor into two "fullscreen" halves,
// plus a customizable picture-in-picture mode for any window.
//
// All hotkeys: hold Ctrl + Win + Alt, then press:
//   Left / Right   snap window to the left / right half
//   Up             toggle borderless "fullscreen" in its half
//   Down           put the window back how it was
//   P              toggle picture-in-picture (small, borderless, always on top)
//     while PiP:   arrows move it (4 spots across the screen, top or bottom)
//   + / -          PiP bigger / smaller
//   O              cycle PiP opacity (100 / 85 / 65 / 45 %)
//   T              toggle PiP click-through (mouse goes "through" it)
//   F              fake fullscreen on/off: apps that go fullscreen stay inside their
//                  half, PiP box, or current window shape
//   Backspace      reset every window HalfSnap has changed
//
// Build: C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /platform:x64 /out:HalfSnap.exe HalfSnap.cs

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HalfSnap
{
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    static class Native
    {
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr hmon, ref MONITORINFO mi);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr h, int idx);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr h, int idx, IntPtr v);
        [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr GetShellWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l);

        public delegate void WinEventDelegate(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint evMin, uint evMax, IntPtr hmod, WinEventDelegate proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
        public delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);

        public const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B, EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        public const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

        public const int WM_COPYDATA = 0x004A;
        public const string IpcTitle = "HalfSnap_IPC_Window";

        // Send a text command (e.g. "left") to the running HalfSnap. Returns false if it isn't running.
        public static bool SendCommand(string cmd)
        {
            IntPtr target = FindWindow(null, IpcTitle);
            if (target == IntPtr.Zero) return false;
            IntPtr buf = Marshal.StringToHGlobalUni(cmd);
            try
            {
                var cds = new COPYDATASTRUCT { dwData = new IntPtr(0x48534E50), cbData = (cmd.Length + 1) * 2, lpData = buf };
                SendMessage(target, WM_COPYDATA, IntPtr.Zero, ref cds);
                return true;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
        public const long WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000,
                          WS_MINIMIZEBOX = 0x00020000, WS_MAXIMIZEBOX = 0x00010000;
        public const long WS_EX_DLGMODALFRAME = 0x1, WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20,
                          WS_EX_WINDOWEDGE = 0x100, WS_EX_CLIENTEDGE = 0x200,
                          WS_EX_STATICEDGE = 0x20000, WS_EX_LAYERED = 0x80000;
        public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10,
                          SWP_FRAMECHANGED = 0x20, SWP_SHOWWINDOW = 0x40;
        public const int SW_MAXIMIZE = 3, SW_RESTORE = 9;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_NOTOPMOST = new IntPtr(-2);
    }

    class SavedState
    {
        public RECT Rect;
        public IntPtr Style, ExStyle;
        public bool WasMaximized;
        public bool Borderless;

        // Picture-in-picture
        public bool Pip;
        public int PipX = 3;          // 0 = far left, 1 = left half's inner edge, 2 = right half's inner edge, 3 = far right
        public bool PipTop = false;   // top or bottom
        public double PipScale = 0.35; // width as a fraction of half the screen
        public int OpacityIdx = 0;
        public bool ClickThrough;
        public bool TouchedLayered;

        // Where this window's "fullscreen" should go (its half, its PiP box, or where the user put it).
        public bool HasZone;
        public RECT Zone;
    }

    class Snapper
    {
        public static readonly byte[] Opacities = { 255, 217, 166, 115 }; // 100/85/65/45 %
        readonly Dictionary<IntPtr, SavedState> saved = new Dictionary<IntPtr, SavedState>();
        IntPtr lastPip = IntPtr.Zero;

        static readonly HashSet<string> IgnoredClasses = new HashSet<string> {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd"
        };

        public static bool IsUsable(IntPtr h)
        {
            if (h == IntPtr.Zero || !Native.IsWindow(h) || h == Native.GetShellWindow()) return false;
            var sb = new StringBuilder(256);
            Native.GetClassName(h, sb, sb.Capacity);
            if (IgnoredClasses.Contains(sb.ToString())) return false;
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            return pid != (uint)Process.GetCurrentProcess().Id;
        }

        public static IntPtr ActiveWindow()
        {
            IntPtr h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero) return IntPtr.Zero;
            h = Native.GetAncestor(h, 2); // GA_ROOT
            return IsUsable(h) ? h : IntPtr.Zero;
        }

        // ---------- Zones for fake fullscreen ----------

        public bool TryGetZone(IntPtr hwnd, out RECT zone, out bool topmost)
        {
            SavedState s;
            zone = new RECT(); topmost = false;
            if (!saved.TryGetValue(hwnd, out s) || !s.HasZone) return false;
            zone = s.Zone; topmost = s.Pip;
            return true;
        }

        static void SetZone(SavedState s, RECT r) { s.HasZone = true; s.Zone = r; }

        // After an app leaves fullscreen it often puts its own title bar back. For PiP and
        // borderless-half windows, take it off again and snap back into place.
        public void Reassert(IntPtr hwnd)
        {
            SavedState s;
            if (!saved.TryGetValue(hwnd, out s) || !(s.Pip || s.Borderless) || !s.HasZone) return;
            // Only act when the title bar actually came back. Never "tidy" a frameless window:
            // a normal resize on a fullscreen Chrome makes it jump back to full size, which
            // starts a resize tug-of-war (and stutters video).
            long st = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE).ToInt64();
            if ((st & Native.WS_CAPTION) != Native.WS_CAPTION) return;
            StripFrame(hwnd, s);
            if (s.Pip) ApplyPip(hwnd, s);
            else PlaceExact(hwnd, s.Zone);
        }

        // The user dragged/resized a managed window: its new shape becomes its zone.
        public void UserMoved(IntPtr hwnd)
        {
            SavedState s;
            if (!saved.TryGetValue(hwnd, out s) || s.Pip || !s.HasZone) return;
            if (FullscreenGuard.IsFullscreen(hwnd)) return;
            SetZone(s, FrameRect(hwnd));
        }

        // The visible window rectangle (without Windows 10/11's invisible resize borders).
        public static RECT FrameRect(IntPtr hwnd)
        {
            RECT r;
            if (Native.DwmGetWindowAttribute(hwnd, 9, out r, Marshal.SizeOf(typeof(RECT))) == 0) return r;
            Native.GetWindowRect(hwnd, out r);
            return r;
        }

        public static MONITORINFO Monitor(IntPtr hwnd)
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            Native.GetMonitorInfo(Native.MonitorFromWindow(hwnd, 2 /* NEAREST */), ref mi);
            return mi;
        }

        static RECT HalfOf(RECT area, int side) // 0 = left, 1 = right
        {
            int mid = area.Left + (area.Right - area.Left) / 2;
            return side == 0
                ? new RECT { Left = area.Left, Top = area.Top, Right = mid, Bottom = area.Bottom }
                : new RECT { Left = mid, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
        }

        static int CurrentSide(IntPtr hwnd)
        {
            RECT r; Native.GetWindowRect(hwnd, out r);
            RECT area = Monitor(hwnd).rcWork;
            int center = (r.Left + r.Right) / 2;
            return center < area.Left + (area.Right - area.Left) / 2 ? 0 : 1;
        }

        SavedState Remember(IntPtr hwnd)
        {
            SavedState s;
            if (saved.TryGetValue(hwnd, out s)) return s;
            s = new SavedState {
                Style = Native.GetWindowLongPtr(hwnd, Native.GWL_STYLE),
                ExStyle = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE),
                WasMaximized = Native.IsZoomed(hwnd)
            };
            if (s.WasMaximized || Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
            Native.GetWindowRect(hwnd, out s.Rect);
            saved[hwnd] = s;
            return s;
        }

        void Prune()
        {
            var dead = new List<IntPtr>();
            foreach (var k in saved.Keys) if (!Native.IsWindow(k)) dead.Add(k);
            foreach (var k in dead) saved.Remove(k);
        }

        static void StripFrame(IntPtr hwnd, SavedState s)
        {
            long style = s.Style.ToInt64() & ~(Native.WS_CAPTION | Native.WS_THICKFRAME | Native.WS_MINIMIZEBOX | Native.WS_MAXIMIZEBOX);
            long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64()
                      & ~(Native.WS_EX_DLGMODALFRAME | Native.WS_EX_WINDOWEDGE | Native.WS_EX_CLIENTEDGE | Native.WS_EX_STATICEDGE);
            Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE, new IntPtr(style));
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
        }

        public bool IsPip(IntPtr hwnd)
        {
            SavedState s;
            return hwnd != IntPtr.Zero && saved.TryGetValue(hwnd, out s) && s.Pip;
        }

        // The window PiP controls act on: the active window if it's a PiP, else the last PiP.
        public IntPtr PipTarget(IntPtr active)
        {
            if (IsPip(active)) return active;
            if (Native.IsWindow(lastPip) && IsPip(lastPip)) return lastPip;
            return IntPtr.Zero;
        }

        // ---------- Half snapping ----------

        public void Snap(IntPtr hwnd, int side)
        {
            Prune();
            var s = Remember(hwnd);
            if (Native.IsZoomed(hwnd) || Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
            RECT target = HalfOf(Monitor(hwnd).rcWork, side);
            SetZone(s, target);
            if (s.Borderless) PlaceExact(hwnd, target);
            else PlaceFramed(hwnd, target);
        }

        public void ToggleBorderless(IntPtr hwnd)
        {
            Prune();
            var s = Remember(hwnd);
            int side = CurrentSide(hwnd);
            if (Native.IsZoomed(hwnd) || Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
            RECT target = HalfOf(Monitor(hwnd).rcWork, side);
            SetZone(s, target);

            if (!s.Borderless)
            {
                StripFrame(hwnd, s);
                s.Borderless = true;
                PlaceExact(hwnd, target);
            }
            else
            {
                Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE, s.Style);
                Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, s.ExStyle);
                s.Borderless = false;
                PlaceExact(hwnd, target);
                PlaceFramed(hwnd, target);
            }
        }

        // ---------- Picture-in-picture ----------

        public void TogglePip(IntPtr hwnd)
        {
            Prune();
            if (IsPip(hwnd)) { Restore(hwnd); return; }
            var s = Remember(hwnd);
            if (Native.IsZoomed(hwnd) || Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
            StripFrame(hwnd, s);
            s.Pip = true;
            s.Borderless = false;
            lastPip = hwnd;
            ApplyPip(hwnd, s);
        }

        public void MovePip(IntPtr hwnd, int dx, int dy)
        {
            SavedState s;
            if (!saved.TryGetValue(hwnd, out s) || !s.Pip) return;
            s.PipX = Math.Max(0, Math.Min(3, s.PipX + dx));
            if (dy < 0) s.PipTop = true;
            if (dy > 0) s.PipTop = false;
            ApplyPip(hwnd, s);
        }

        public void ResizePip(IntPtr hwnd, double factor)
        {
            SavedState s;
            if (!saved.TryGetValue(hwnd, out s) || !s.Pip) return;
            s.PipScale = Math.Max(0.15, Math.Min(0.95, s.PipScale * factor));
            ApplyPip(hwnd, s);
        }

        public void CycleOpacity(IntPtr hwnd)
        {
            SavedState s;
            if (!saved.TryGetValue(hwnd, out s) || !s.Pip) return;
            s.OpacityIdx = (s.OpacityIdx + 1) % Opacities.Length;
            ApplyLayering(hwnd, s);
        }

        public void SetOpacity(IntPtr hwnd, int idx)
        {
            SavedState s;
            if (!saved.TryGetValue(hwnd, out s) || !s.Pip) return;
            s.OpacityIdx = idx;
            ApplyLayering(hwnd, s);
        }

        // Returns the new click-through state.
        public bool ToggleClickThrough(IntPtr hwnd)
        {
            SavedState s;
            if (!saved.TryGetValue(hwnd, out s) || !s.Pip) return false;
            s.ClickThrough = !s.ClickThrough;
            ApplyLayering(hwnd, s);
            return s.ClickThrough;
        }

        static void ApplyPip(IntPtr hwnd, SavedState s)
        {
            RECT a = Monitor(hwnd).rcWork;
            int width = a.Right - a.Left, halfW = width / 2;
            int w = (int)(halfW * s.PipScale);
            int h = w * 9 / 16;
            uint dpi = 96;
            try { dpi = Native.GetDpiForWindow(hwnd); if (dpi == 0) dpi = 96; } catch { }
            int m = (int)(20 * dpi / 96);

            int x;
            switch (s.PipX)
            {
                case 0: x = a.Left + m; break;
                case 1: x = a.Left + halfW - m - w; break;
                case 2: x = a.Left + halfW + m; break;
                default: x = a.Right - m - w; break;
            }
            int y = s.PipTop ? a.Top + m : a.Bottom - m - h;
            SetZone(s, new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h });

            Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, x, y, w, h,
                Native.SWP_FRAMECHANGED | Native.SWP_SHOWWINDOW | Native.SWP_NOACTIVATE);
        }

        static void ApplyLayering(IntPtr hwnd, SavedState s)
        {
            long ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
            ex |= Native.WS_EX_LAYERED;
            if (s.ClickThrough) ex |= Native.WS_EX_TRANSPARENT;
            else ex &= ~Native.WS_EX_TRANSPARENT;
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
            Native.SetLayeredWindowAttributes(hwnd, 0, Opacities[s.OpacityIdx], 2 /* LWA_ALPHA */);
            s.TouchedLayered = true;
        }

        // ---------- Restore ----------

        public void Restore(IntPtr hwnd)
        {
            Prune();
            SavedState s;
            if (!saved.TryGetValue(hwnd, out s)) return;
            if (s.TouchedLayered) Native.SetLayeredWindowAttributes(hwnd, 0, 255, 2);
            Native.SetWindowLongPtr(hwnd, Native.GWL_STYLE, s.Style);
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, s.ExStyle);
            bool wasTopmost = (s.ExStyle.ToInt64() & Native.WS_EX_TOPMOST) != 0;
            var r = s.Rect;
            Native.SetWindowPos(hwnd, wasTopmost ? Native.HWND_TOPMOST : Native.HWND_NOTOPMOST,
                r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, Native.SWP_FRAMECHANGED);
            if (s.WasMaximized) Native.ShowWindow(hwnd, Native.SW_MAXIMIZE);
            saved.Remove(hwnd);
            if (lastPip == hwnd) lastPip = IntPtr.Zero;
        }

        public void RestoreAll()
        {
            foreach (var h in new List<IntPtr>(saved.Keys))
                try { Restore(h); } catch { }
        }

        static void PlaceExact(IntPtr hwnd, RECT t)
        {
            Native.SetWindowPos(hwnd, IntPtr.Zero, t.Left, t.Top, t.Right - t.Left, t.Bottom - t.Top,
                Native.SWP_NOZORDER | Native.SWP_FRAMECHANGED | Native.SWP_SHOWWINDOW);
        }

        // Windows 10/11 windows have invisible resize borders; compensate so the
        // visible edge lands exactly on the half's edge with no gaps.
        static void PlaceFramed(IntPtr hwnd, RECT t)
        {
            RECT wr, fr;
            Native.GetWindowRect(hwnd, out wr);
            int dl = 0, dt = 0, dr = 0, db = 0;
            if (Native.DwmGetWindowAttribute(hwnd, 9 /* EXTENDED_FRAME_BOUNDS */, out fr, Marshal.SizeOf(typeof(RECT))) == 0)
            {
                dl = fr.Left - wr.Left; dt = fr.Top - wr.Top;
                dr = wr.Right - fr.Right; db = wr.Bottom - fr.Bottom;
            }
            Native.SetWindowPos(hwnd, IntPtr.Zero,
                t.Left - dl, t.Top - dt,
                (t.Right - t.Left) + dl + dr, (t.Bottom - t.Top) + dt + db,
                Native.SWP_NOZORDER | Native.SWP_FRAMECHANGED);
        }
    }

    // Fake fullscreen: when an app goes fullscreen (F11, a video's fullscreen button, a
    // borderless game), squeeze it back into its zone so it "fullscreens" inside its half,
    // its PiP box, or simply the size and shape the window already was.
    class FullscreenGuard : IDisposable
    {
        readonly Snapper snapper;
        public bool AllWindows = true; // false = only windows HalfSnap snapped / PiP'd

        readonly Dictionary<IntPtr, RECT> lastNormal = new Dictionary<IntPtr, RECT>();
        readonly HashSet<IntPtr> pending = new HashSet<IntPtr>();
        readonly Dictionary<IntPtr, List<DateTime>> corrections = new Dictionary<IntPtr, List<DateTime>>();
        readonly Dictionary<IntPtr, DateTime> backOff = new Dictionary<IntPtr, DateTime>();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 30 };
        readonly System.Windows.Forms.Timer pruneTimer = new System.Windows.Forms.Timer { Interval = 30000 };
        readonly Native.WinEventDelegate proc; // keep a reference so it isn't garbage collected
        IntPtr hookLoc, hookMove;

        public static bool Debug;
        static void Log(string m)
        {
            if (!Debug) return;
            try { System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "halfsnap-debug.log"), DateTime.Now.ToString("HH:mm:ss.fff ") + m + Environment.NewLine); } catch { }
        }

        public FullscreenGuard(Snapper s)
        {
            snapper = s;
            proc = OnEvent;
            timer.Tick += (o, e) => Flush();
            nudgeTimer.Tick += (o, e) => RunNudges();
            pruneTimer.Tick += (o, e) => Prune();
        }

        public void Start()
        {
            uint flags = Native.WINEVENT_SKIPOWNPROCESS; // out-of-context, delivered on this UI thread
            // 0x8002..0x800B: window shown ... location changed. 0x0003..0x000B: foreground ... move/size end.
            hookLoc = Native.SetWinEventHook(0x8002, Native.EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, proc, 0, 0, flags);
            hookMove = Native.SetWinEventHook(0x0003, Native.EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, proc, 0, 0, flags);
            Log("hooks: " + hookLoc + " " + hookMove);
            // Remember the current shape of every window that's already open.
            Native.EnumWindows((h, l) => { Remember(h); return true; }, IntPtr.Zero);
            pruneTimer.Start();
        }

        public static bool IsFullscreen(IntPtr h)
        {
            RECT r; Native.GetWindowRect(h, out r);
            if (!Covers(r, Snapper.Monitor(h).rcMonitor)) return false;
            long st = Native.GetWindowLongPtr(h, Native.GWL_STYLE).ToInt64();
            return (st & Native.WS_CAPTION) != Native.WS_CAPTION; // maximized windows keep their title bar
        }

        // "Covers the monitor", allowing a couple of pixels short on any edge: Chrome sometimes
        // comes back from fullscreen bounds 1px short, and that must still count.
        static bool Covers(RECT r, RECT m)
        {
            const int slack = 2;
            return r.Left <= m.Left + slack && r.Top <= m.Top + slack && r.Right >= m.Right - slack && r.Bottom >= m.Bottom - slack;
        }

        static bool Candidate(IntPtr h)
        {
            return h != IntPtr.Zero && Native.IsWindowVisible(h) && !Native.IsIconic(h)
                && Native.GetAncestor(h, 2) == h && Snapper.IsUsable(h);
        }

        void Remember(IntPtr h)
        {
            if (!Candidate(h)) return;
            RECT fr = Snapper.FrameRect(h);
            if (Covers(fr, Snapper.Monitor(h).rcMonitor)) return; // never remember a whole-screen shape
            lastNormal[h] = fr;
        }

        void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0 || idChild != 0 || hwnd == IntPtr.Zero) return;
            if (Debug && Native.GetAncestor(hwnd, 2) == hwnd) Log("event " + ev.ToString("X") + " " + hwnd);
            if (ev == Native.EVENT_SYSTEM_MOVESIZEEND) { try { snapper.UserMoved(hwnd); } catch { } }
            pending.Add(hwnd);
            if (!timer.Enabled) timer.Start();
        }

        void Flush()
        {
            timer.Stop();
            var list = new List<IntPtr>(pending);
            pending.Clear();
            foreach (var h in list)
                try { Check(h); } catch { }
        }

        void Check(IntPtr h)
        {
            if (!Candidate(h)) return;
            bool fs = IsFullscreen(h);
            if (Debug) { RECT r; Native.GetWindowRect(h, out r); Log("check " + h + " fs=" + fs + " rect=" + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom); }
            if (!fs)
            {
                if (!nudges.ContainsKey(h)) Remember(h); // don't remember the 1px-shorter nudge shape
                // Title bar back = the app really left fullscreen; next time it may get a nudge again.
                if ((Native.GetWindowLongPtr(h, Native.GWL_STYLE).ToInt64() & Native.WS_CAPTION) == Native.WS_CAPTION) lastConfine.Remove(h);
                snapper.Reassert(h);
                return;
            }

            RECT zone; bool topmost;
            if (!snapper.TryGetZone(h, out zone, out topmost))
            {
                if (!AllWindows || !lastNormal.TryGetValue(h, out zone)) { Log("  no zone (all=" + AllWindows + ")"); return; }
                topmost = false;
            }
            if (Covers(zone, Snapper.Monitor(h).rcMonitor)) { Log("  zone covers monitor"); return; }
            if (Fighting(h)) { Log("  backing off"); return; }
            Log("  -> confine to " + zone.Left + "," + zone.Top + "," + zone.Right + "," + zone.Bottom);

            // Two calls, back to back (found by testing Chrome with YouTube and Plex):
            //  1. A normal SetWindowPos. Chrome may veto it and rewrite it to the full monitor,
            //     but it also knocks Chrome out of its "background fullscreen" state (the 1px-short
            //     5120x1439 shape it takes when it loses focus), in which it ignores resizes.
            //  2. The same with SWP_NOSENDCHANGING, so Chrome can't veto it. Because of step 1 the
            //     page now lays itself out at the real window size, focused or not.
            // No follow-up nudges: extra resizes are what made Chrome fight back in a loop.
            IntPtr after = topmost ? Native.HWND_TOPMOST : IntPtr.Zero;
            uint f = Native.SWP_NOACTIVATE | (topmost ? 0 : Native.SWP_NOZORDER);
            int zw = zone.Right - zone.Left, zh = zone.Bottom - zone.Top;
            Native.SetWindowPos(h, after, zone.Left, zone.Top, zw, zh, f);
            Native.SetWindowPos(h, after, zone.Left, zone.Top, zw, zh, f | 0x0400);
            lastConfine[h] = DateTime.UtcNow;
        }

        readonly Dictionary<IntPtr, DateTime> lastConfine = new Dictionary<IntPtr, DateTime>();

        // Nudges are no longer used (kept so the timer wiring stays simple).
        class Nudge { public RECT Zone; public DateTime Due; public int Left; public bool Shrunk; }
        readonly Dictionary<IntPtr, Nudge> nudges = new Dictionary<IntPtr, Nudge>();
        readonly System.Windows.Forms.Timer nudgeTimer = new System.Windows.Forms.Timer { Interval = 60 };
        void RunNudges() { nudges.Clear(); nudgeTimer.Stop(); }

        // If an app keeps forcing itself back to real fullscreen, give up on it for a bit.
        bool Fighting(IntPtr h)
        {
            DateTime now = DateTime.UtcNow, until;
            if (backOff.TryGetValue(h, out until))
            {
                if (now < until) return true;
                backOff.Remove(h);
            }
            List<DateTime> times;
            if (!corrections.TryGetValue(h, out times)) corrections[h] = times = new List<DateTime>();
            times.RemoveAll(t => (now - t).TotalSeconds > 3);
            times.Add(now);
            if (times.Count > 8)
            {
                backOff[h] = now.AddSeconds(10); times.Clear();
                // When the pause ends, look again: a window left big would otherwise stay big,
                // because nothing about it changes to trigger another check.
                var rt = new System.Windows.Forms.Timer { Interval = 10200 };
                rt.Tick += (o, e) => { rt.Stop(); rt.Dispose(); Log("  backoff over, rechecking " + h); try { Check(h); } catch { } };
                rt.Start();
                return true;
            }
            return false;
        }

        void Prune()
        {
            foreach (var k in new List<IntPtr>(lastNormal.Keys)) if (!Native.IsWindow(k)) lastNormal.Remove(k);
            foreach (var k in new List<IntPtr>(corrections.Keys)) if (!Native.IsWindow(k)) corrections.Remove(k);
            foreach (var k in new List<IntPtr>(backOff.Keys)) if (!Native.IsWindow(k)) backOff.Remove(k);
            foreach (var k in new List<IntPtr>(lastConfine.Keys)) if (!Native.IsWindow(k)) lastConfine.Remove(k);
        }

        public void Dispose()
        {
            if (hookLoc != IntPtr.Zero) Native.UnhookWinEvent(hookLoc);
            if (hookMove != IntPtr.Zero) Native.UnhookWinEvent(hookMove);
            timer.Dispose(); pruneTimer.Dispose(); nudgeTimer.Dispose();
        }
    }

    // Shared actions used by both hotkeys and the tray menu.
    class Actions
    {
        public readonly Snapper S = new Snapper();
        public NotifyIcon Tray;

        void Guard(Action a) { try { a(); } catch { } }

        void Notify(string msg)
        {
            if (Tray != null) Tray.ShowBalloonTip(2500, "HalfSnap", msg, ToolTipIcon.Info);
        }

        public void Left(IntPtr w)  { if (w == IntPtr.Zero) return; Guard(() => { if (S.IsPip(w)) S.MovePip(w, -1, 0); else S.Snap(w, 0); }); }
        public void Right(IntPtr w) { if (w == IntPtr.Zero) return; Guard(() => { if (S.IsPip(w)) S.MovePip(w, 1, 0); else S.Snap(w, 1); }); }
        public void Up(IntPtr w)    { if (w == IntPtr.Zero) return; Guard(() => { if (S.IsPip(w)) S.MovePip(w, 0, -1); else S.ToggleBorderless(w); }); }
        public void Down(IntPtr w)  { if (w == IntPtr.Zero) return; Guard(() => { if (S.IsPip(w)) S.MovePip(w, 0, 1); else S.Restore(w); }); }
        public void Pip(IntPtr w)   { if (w == IntPtr.Zero) return; Guard(() => S.TogglePip(w)); }
        public void Bigger(IntPtr active)  { var p = S.PipTarget(active); if (p != IntPtr.Zero) Guard(() => S.ResizePip(p, 1.15)); }
        public void Smaller(IntPtr active) { var p = S.PipTarget(active); if (p != IntPtr.Zero) Guard(() => S.ResizePip(p, 1 / 1.15)); }
        public void Opacity(IntPtr active) { var p = S.PipTarget(active); if (p != IntPtr.Zero) Guard(() => S.CycleOpacity(p)); }
        public void SetOpacity(IntPtr active, int idx) { var p = S.PipTarget(active); if (p != IntPtr.Zero) Guard(() => S.SetOpacity(p, idx)); }
        public void ClickThrough(IntPtr active)
        {
            var p = S.PipTarget(active);
            if (p == IntPtr.Zero) return;
            bool on = false;
            Guard(() => on = S.ToggleClickThrough(p));
            Notify(on ? "Click-through ON. Press Ctrl+Win+Alt+T again to turn it off." : "Click-through OFF.");
        }
        public void ResetAll() { Guard(() => S.RestoreAll()); Notify("All windows reset."); }
        public void PipMove(IntPtr active, int dx, int dy) { var p = S.PipTarget(active); if (p != IntPtr.Zero) Guard(() => S.MovePip(p, dx, dy)); }

        // Text commands from the Stream Deck plugin or the command line.
        // A Stream Deck press doesn't steal focus, but fall back to the last used window just in case.
        public Func<IntPtr> LastUsed = () => IntPtr.Zero;

        // ---------- Fake fullscreen ----------
        public FullscreenGuard Fs;
        public const int StatusOff = 2, StatusOn = 3;
        const string SettingsKey = @"Software\HalfSnap";

        public void LoadSettings()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(SettingsKey))
                    if (k != null && k.GetValue("FakeFullscreen") is int) Fs.AllWindows = (int)k.GetValue("FakeFullscreen") != 0;
            }
            catch { }
        }

        public int FakeFsStatus() { return Fs != null && Fs.AllWindows ? StatusOn : StatusOff; }

        public int ToggleFakeFs()
        {
            Fs.AllWindows = !Fs.AllWindows;
            try { using (var k = Registry.CurrentUser.CreateSubKey(SettingsKey)) k.SetValue("FakeFullscreen", Fs.AllWindows ? 1 : 0, RegistryValueKind.DWord); }
            catch { }
            Notify(Fs.AllWindows
                ? "Fake fullscreen ON: apps going fullscreen stay inside their window."
                : "Fake fullscreen OFF for normal windows. Snapped and PiP windows still keep fullscreen in their spot.");
            return FakeFsStatus();
        }

        // Returns a status code to the sender (used by the Stream Deck key to show ON/OFF).
        public int Command(string cmd)
        {
            IntPtr w = Snapper.ActiveWindow();
            if (w == IntPtr.Zero) w = LastUsed();
            // Optional target: "right@123456" acts on that window handle instead of the active one.
            int at = (cmd ?? "").IndexOf('@');
            if (at > 0)
            {
                long hv;
                if (long.TryParse(cmd.Substring(at + 1), out hv) && Native.IsWindow(new IntPtr(hv)) && Snapper.IsUsable(new IntPtr(hv)))
                    w = new IntPtr(hv);
                cmd = cmd.Substring(0, at);
            }
            switch ((cmd ?? "").Trim().ToLowerInvariant())
            {
                // Used by the Stream Deck plugin to hand over to a newer HalfSnap.
                case "version?": return 1000 + Program.Build;
                case "quit": Program.KeepWindowsOnExit = true; Application.Exit(); return 1;
                case "fakefs": return ToggleFakeFs();
                case "fakefs?": return FakeFsStatus();
                case "left": if (w != IntPtr.Zero) Guard(() => S.Snap(w, 0)); break;
                case "right": if (w != IntPtr.Zero) Guard(() => S.Snap(w, 1)); break;
                case "fill": if (w != IntPtr.Zero && !S.IsPip(w)) Guard(() => S.ToggleBorderless(w)); break;
                case "restore": if (w != IntPtr.Zero) Guard(() => S.Restore(w)); break;
                case "pip": Pip(w); break;
                case "pipleft": PipMove(w, -1, 0); break;
                case "pipright": PipMove(w, 1, 0); break;
                case "piptop": PipMove(w, 0, -1); break;
                case "pipbottom": PipMove(w, 0, 1); break;
                case "bigger": Bigger(w); break;
                case "smaller": Smaller(w); break;
                case "opacity": Opacity(w); break;
                case "clickthrough": ClickThrough(w); break;
                case "resetall": ResetAll(); break;
            }
            return 1;
        }
    }

    class HotkeyWindow : NativeWindow, IDisposable
    {
        const int WM_HOTKEY = 0x0312;
        const uint MODS = 0x1 /*Alt*/ | 0x2 /*Ctrl*/ | 0x8 /*Win*/ | 0x4000 /*NoRepeat*/;
        readonly Actions act;
        readonly Dictionary<int, Action<IntPtr>> handlers = new Dictionary<int, Action<IntPtr>>();
        public readonly List<string> Failed = new List<string>();
        int nextId = 1;

        public HotkeyWindow(Actions a)
        {
            act = a;
            CreateHandle(new CreateParams { Caption = Native.IpcTitle });
            Reg(Keys.Left, "Left", act.Left);
            Reg(Keys.Right, "Right", act.Right);
            Reg(Keys.Up, "Up", act.Up);
            Reg(Keys.Down, "Down", act.Down);
            Reg(Keys.P, "P", act.Pip);
            Reg(Keys.Oemplus, "+", act.Bigger);
            Reg(Keys.Add, null, act.Bigger);        // numpad +
            Reg(Keys.OemMinus, "-", act.Smaller);
            Reg(Keys.Subtract, null, act.Smaller);  // numpad -
            Reg(Keys.O, "O", act.Opacity);
            Reg(Keys.T, "T", act.ClickThrough);
            Reg(Keys.Back, "Backspace", w => act.ResetAll());
            Reg(Keys.F, "F", w => act.ToggleFakeFs());
        }

        void Reg(Keys k, string name, Action<IntPtr> handler)
        {
            int id = nextId++;
            if (Native.RegisterHotKey(Handle, id, MODS, (uint)k)) handlers[id] = handler;
            else if (name != null) Failed.Add(name);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                Action<IntPtr> h;
                if (handlers.TryGetValue(m.WParam.ToInt32(), out h)) h(Snapper.ActiveWindow());
            }
            else if (m.Msg == Native.WM_COPYDATA)
            {
                int result = 1;
                try
                {
                    var cds = (COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(COPYDATASTRUCT));
                    if (cds.dwData.ToInt64() == 0x48534E50 && cds.cbData > 0 && cds.cbData < 512)
                    {
                        string cmd = Marshal.PtrToStringUni(cds.lpData, cds.cbData / 2).TrimEnd('\0');
                        result = act.Command(cmd);
                    }
                }
                catch { }
                m.Result = new IntPtr(result);
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            foreach (var id in handlers.Keys) Native.UnregisterHotKey(Handle, id);
            DestroyHandle();
        }
    }

    static class Program
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AppName = "HalfSnap";
        public const int Build = 16; // v1.6 - keep in step with HalfSnapDeck.cs
        public static bool KeepWindowsOnExit; // set when handing over to a newer copy
        static IntPtr lastExternal = IntPtr.Zero; // last window the user used (for the tray menu)

        [STAThread]
        static void Main(string[] args)
        {
            try { Native.SetProcessDpiAwarenessContext(new IntPtr(-4)); } // per-monitor v2
            catch { try { Native.SetProcessDPIAware(); } catch { } }

            bool quiet = false;
            string command = null;
            foreach (var a in args)
            {
                if (a.Equals("--quiet", StringComparison.OrdinalIgnoreCase)) quiet = true;
                else if (a.Equals("--debug", StringComparison.OrdinalIgnoreCase)) FullscreenGuard.Debug = true;
                else command = a;
            }

            bool isNew;
            using (var mutex = new Mutex(true, "HalfSnap_SingleInstance", out isNew))
            {
                if (!isNew)
                {
                    // Already running: pass the command along (e.g. "HalfSnap.exe left") and exit.
                    if (command != null) Native.SendCommand(command);
                    else if (!quiet) MessageBox.Show("HalfSnap is already running (check the system tray).", AppName);
                    return;
                }

                Application.EnableVisualStyles();
                var act = new Actions();
                act.LastUsed = () => Target();
                using (var fs = new FullscreenGuard(act.S))
                using (var hk = new HotkeyWindow(act))
                using (var tray = new NotifyIcon())
                using (var timer = new System.Windows.Forms.Timer { Interval = 250 })
                {
                    act.Tray = tray;
                    act.Fs = fs;
                    act.LoadSettings();
                    fs.Start();
                    tray.Icon = MakeIcon();
                    tray.Text = "HalfSnap - Ctrl+Win+Alt + keys";

                    // Remember the last real window the user had focused, so tray actions apply to it.
                    timer.Tick += (s, e) => { var w = Snapper.ActiveWindow(); if (w != IntPtr.Zero) lastExternal = w; };
                    timer.Start();

                    tray.ContextMenuStrip = BuildMenu(act);
                    tray.DoubleClick += (s, e) => ShowHelp();
                    tray.Visible = true;

                    if (hk.Failed.Count > 0)
                        tray.ShowBalloonTip(5000, AppName,
                            "These hotkeys are taken by another app: Ctrl+Win+Alt+" + string.Join(", ", hk.Failed), ToolTipIcon.Warning);
                    else if (!quiet)
                        tray.ShowBalloonTip(3000, AppName, "Running. Ctrl+Win+Alt + arrows to snap, P for picture-in-picture.", ToolTipIcon.Info);

                    if (command != null) act.Command(command);

                    Application.Run();
                    // Never leave windows stuck borderless/on-top when quitting,
                    // unless a newer HalfSnap is taking over (then keep the layout as it is).
                    if (!KeepWindowsOnExit) act.S.RestoreAll();
                    tray.Visible = false;
                }
            }
        }

        static IntPtr Target() { return Native.IsWindow(lastExternal) ? lastExternal : IntPtr.Zero; }

        static ContextMenuStrip BuildMenu(Actions act)
        {
            var menu = new ContextMenuStrip();
            Func<string, Action, ToolStripMenuItem> item = (text, a) => {
                var i = new ToolStripMenuItem(text); i.Click += (s, e) => a(); return i;
            };

            var title = new ToolStripMenuItem("Acts on the last window you used") { Enabled = false };
            menu.Items.Add(title);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(item("Snap left half", () => act.Left(Target())));
            menu.Items.Add(item("Snap right half", () => act.Right(Target())));
            menu.Items.Add(item("Borderless fullscreen in half", () => act.Up(Target())));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(item("Picture-in-picture on/off", () => act.Pip(Target())));

            var pip = new ToolStripMenuItem("PiP settings");
            pip.DropDownItems.Add(item("Bigger", () => act.Bigger(Target())));
            pip.DropDownItems.Add(item("Smaller", () => act.Smaller(Target())));
            var op = new ToolStripMenuItem("Opacity");
            string[] labels = { "100%", "85%", "65%", "45%" };
            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                op.DropDownItems.Add(item(labels[i], () => act.SetOpacity(Target(), idx)));
            }
            pip.DropDownItems.Add(op);
            pip.DropDownItems.Add(item("Click-through on/off", () => act.ClickThrough(Target())));
            menu.Items.Add(pip);

            menu.Items.Add(new ToolStripSeparator());
            var fake = new ToolStripMenuItem("Fake fullscreen (stay inside the window)");
            fake.Click += (s, e) => act.ToggleFakeFs();
            menu.Items.Add(fake);
            menu.Opening += (s, e) => fake.Checked = act.FakeFsStatus() == Actions.StatusOn;

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(item("Put window back", () => act.Down(Target())));
            menu.Items.Add(item("Reset all windows", () => act.ResetAll()));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(item("How to use...", ShowHelp));
            var startup = new ToolStripMenuItem("Start with Windows") { CheckOnClick = true, Checked = IsStartupEnabled() };
            startup.Click += (s, e) => SetStartup(startup.Checked);
            menu.Items.Add(startup);
            menu.Items.Add(item("Exit", Application.Exit));
            return menu;
        }

        static void ShowHelp()
        {
            MessageBox.Show(
                "Hold Ctrl + Win + Alt and press:\n\n" +
                "HALVES\n" +
                "  Left / Right   Snap window to the left / right half\n" +
                "  Up             Borderless \"fullscreen\" in its half (toggle)\n" +
                "  Down           Put the window back how it was\n\n" +
                "PICTURE-IN-PICTURE\n" +
                "  P              PiP on/off (small, borderless, always on top)\n" +
                "  Arrows         While a PiP is active: move it around\n" +
                "                 (4 spots across, top or bottom)\n" +
                "  + / -          Bigger / smaller\n" +
                "  O              Cycle opacity 100 / 85 / 65 / 45 %\n" +
                "  T              Click-through on/off\n\n" +
                "FAKE FULLSCREEN\n" +
                "  F              On/off. When an app goes fullscreen (F11, a video's\n" +
                "                 fullscreen button, a borderless game) it stays inside\n" +
                "                 its window: its half, its PiP box, or the exact size\n" +
                "                 and shape it already was. Snapped and PiP windows\n" +
                "                 always keep fullscreen in their spot.\n\n" +
                "  Backspace      Reset every window\n\n" +
                "The tray menu does all of this too, on the last window you used.\n\n" +
                "Tips:\n" +
                " - For games, set the game to Borderless/Windowed mode first.\n" +
                "   Exclusive fullscreen takes over the whole display and can't be faked.\n" +
                " - Windows running as administrator can only be controlled if\n" +
                "   HalfSnap is also run as administrator.\n" +
                " - Quitting HalfSnap puts every window back to normal.",
                AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        static bool IsStartupEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue(AppName) != null;
        }

        static void SetStartup(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue(AppName, false);
            }
        }

        // Tray icon: a monitor split into two halves with a small PiP box.
        static Icon MakeIcon()
        {
            // Prefer the embedded HalfSnap logo, picking the frame that fits the tray at this DPI.
            try
            {
                using (var s = typeof(Program).Assembly.GetManifestResourceStream("HalfSnap.ico"))
                    if (s != null) return new Icon(s, SystemInformation.SmallIconSize);
            }
            catch { }

            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                using (var b1 = new SolidBrush(Color.FromArgb(0, 120, 215)))
                using (var b2 = new SolidBrush(Color.FromArgb(0, 170, 140)))
                using (var b3 = new SolidBrush(Color.FromArgb(255, 200, 0)))
                using (var pen = new Pen(Color.White, 2))
                {
                    g.FillRectangle(b1, 1, 8, 15, 16);
                    g.FillRectangle(b2, 16, 8, 15, 16);
                    g.DrawRectangle(pen, 1, 8, 29, 16);
                    g.DrawLine(pen, 16, 8, 16, 24);
                    g.FillRectangle(b3, 21, 17, 8, 6);
                }
                IntPtr h = bmp.GetHicon();
                Icon icon = (Icon)Icon.FromHandle(h).Clone();
                Native.DestroyIcon(h);
                return icon;
            }
        }
    }
}

// HalfSnapDeck - Stream Deck plugin that forwards key presses to HalfSnap.
// Stream Deck launches this with: -port N -pluginUUID X -registerEvent Y -info {...}
//
// Build: csc /target:winexe /platform:x64 /out:HalfSnapDeck.exe /r:System.Web.Extensions.dll HalfSnapDeck.cs

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace HalfSnapDeck
{
    [StructLayout(LayoutKind.Sequential)]
    struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }

    static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        const string ActionPrefix = "com.halfsnap.controls.";
        static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;
        static readonly string HalfSnapExe = Path.Combine(Dir, "HalfSnap.exe");
        static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        static ClientWebSocket ws;
        static readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);

        static void Log(string msg)
        {
            try { File.AppendAllText(Path.Combine(Dir, "plugin.log"), DateTime.Now.ToString("s") + " " + msg + Environment.NewLine); } catch { }
        }

        static int Main(string[] args)
        {
            var a = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i + 1 < args.Length; i += 2) a[args[i].TrimStart('-')] = args[i + 1];
            string port, uuid, registerEvent;
            if (!a.TryGetValue("port", out port) || !a.TryGetValue("pluginUUID", out uuid) || !a.TryGetValue("registerEvent", out registerEvent))
            {
                Log("Started without Stream Deck arguments; exiting.");
                return 1;
            }

            EnsureHalfSnap(false);
            try { Run(port, uuid, registerEvent).GetAwaiter().GetResult(); }
            catch (Exception e) { Log("Fatal: " + e.Message); return 2; }
            return 0;
        }

        static async Task Run(string port, string uuid, string registerEvent)
        {
            ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri("ws://127.0.0.1:" + port), CancellationToken.None);
            await Send(new Dictionary<string, object> { { "event", registerEvent }, { "uuid", uuid } });
            Log("Connected to Stream Deck on port " + port);

            var buffer = new byte[64 * 1024];
            var sb = new StringBuilder();
            while (ws.State == WebSocketState.Open)
            {
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close) break;
                sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                if (!result.EndOfMessage) continue;
                string msg = sb.ToString();
                sb.Clear();
                try { Handle(msg); } catch (Exception e) { Log("Handle error: " + e.Message); }
            }
        }

        static void Handle(string msg)
        {
            var obj = Json.Deserialize<Dictionary<string, object>>(msg);
            object ev, action, context;
            obj.TryGetValue("event", out ev);
            obj.TryGetValue("action", out action);
            obj.TryGetValue("context", out context);
            string evName = ev as string;
            string act = action as string ?? "";
            if (!act.StartsWith(ActionPrefix)) return;
            string cmd = act.Substring(ActionPrefix.Length);

            // The Fake Fullscreen key shows ON/OFF: sync it when it appears on the deck.
            if (evName == "willAppear" && cmd == "fakefs")
            {
                int st = SendCommand("fakefs?");
                if (st == 0 && EnsureHalfSnap(true)) st = SendCommand("fakefs?");
                SetFakeFsState(context, st);
                return;
            }
            if (evName != "keyDown") return;

            int result = SendCommand(cmd);
            if (result == 0)
            {
                // HalfSnap isn't running: start it and pass the command along.
                if (EnsureHalfSnap(true)) result = SendCommand(cmd);
                if (result == 0)
                {
                    Log("Could not reach HalfSnap for '" + cmd + "'");
                    var _ = Send(new Dictionary<string, object> { { "event", "showAlert" }, { "context", context } });
                    return;
                }
            }
            if (cmd == "fakefs") SetFakeFsState(context, result);
        }

        // HalfSnap answers 3 = ON, 2 = OFF. Key state 0 = ON image, 1 = OFF image.
        static void SetFakeFsState(object context, int status)
        {
            if (status != 2 && status != 3) return;
            var _ = Send(new Dictionary<string, object> {
                { "event", "setState" }, { "context", context },
                { "payload", new Dictionary<string, object> { { "state", status == 3 ? 0 : 1 } } }
            });
        }

        // Must match Program.Build in HalfSnap.cs.
        const int Build = 16;

        // HalfSnap runs from its own copy outside the plugin folder, so it never locks the
        // plugin's files and Stream Deck can always update or remove the plugin.
        static readonly string RunDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HalfSnap", "build" + Build);
        static readonly string RunExe = Path.Combine(RunDir, "HalfSnap.exe");

        static bool PrepareRunCopy()
        {
            try
            {
                Directory.CreateDirectory(RunDir);
                var src = new FileInfo(HalfSnapExe);
                var dst = new FileInfo(RunExe);
                if (!dst.Exists || dst.Length != src.Length || dst.LastWriteTimeUtc != src.LastWriteTimeUtc)
                    File.Copy(HalfSnapExe, RunExe, true);
                return true;
            }
            catch (Exception e)
            {
                Log("Copy HalfSnap failed: " + e.Message);
                return File.Exists(RunExe);
            }
        }

        static bool WaitForIpc(bool present, int ms)
        {
            for (int i = 0; i < ms / 100; i++)
            {
                if ((FindWindow(null, "HalfSnap_IPC_Window") != IntPtr.Zero) == present) return true;
                Thread.Sleep(100);
            }
            return (FindWindow(null, "HalfSnap_IPC_Window") != IntPtr.Zero) == present;
        }

        // A different HalfSnap is running (older version, or started from somewhere else).
        // Ask it to step aside without touching your windows; force it if it's too old to know how.
        static void ReplaceRunningHalfSnap(int reply)
        {
            Log("Replacing running HalfSnap (reply " + reply + ")");
            Process old = null;
            try
            {
                uint pid;
                GetWindowThreadProcessId(FindWindow(null, "HalfSnap_IPC_Window"), out pid);
                if (pid != 0) old = Process.GetProcessById((int)pid);
            }
            catch { }

            if (reply >= 1000) SendCommand("quit");      // 1.3+: exits and keeps your layout
            bool gone = old != null && reply >= 1000 && old.WaitForExit(4000);
            if (!gone)
            {
                // Too old to know "quit" (or stuck): stop it. Your windows stay where they are.
                foreach (var p in Process.GetProcessesByName("HalfSnap"))
                    try { p.Kill(); p.WaitForExit(3000); } catch { }
            }
            WaitForIpc(false, 2000);
        }

        static bool EnsureHalfSnap(bool wait)
        {
            if (FindWindow(null, "HalfSnap_IPC_Window") != IntPtr.Zero)
            {
                int reply = SendCommand("version?");
                if (reply == 1000 + Build) return true;
                ReplaceRunningHalfSnap(reply);
            }
            if (!File.Exists(HalfSnapExe)) { Log("HalfSnap.exe missing next to plugin"); return false; }
            if (!PrepareRunCopy()) return false;
            try { Process.Start(new ProcessStartInfo(RunExe, "--quiet") { UseShellExecute = false, WorkingDirectory = RunDir }); }
            catch (Exception e) { Log("Start HalfSnap failed: " + e.Message); return false; }
            if (!wait) return true;
            for (int i = 0; i < 40; i++)
            {
                Thread.Sleep(100);
                if (FindWindow(null, "HalfSnap_IPC_Window") != IntPtr.Zero) return true;
            }
            return false;
        }

        // Returns HalfSnap's reply (1 = done, 2/3 = fake fullscreen off/on), or 0 if it isn't running.
        static int SendCommand(string cmd)
        {
            IntPtr target = FindWindow(null, "HalfSnap_IPC_Window");
            if (target == IntPtr.Zero) return 0;
            IntPtr buf = Marshal.StringToHGlobalUni(cmd);
            try
            {
                var cds = new COPYDATASTRUCT { dwData = new IntPtr(0x48534E50), cbData = (cmd.Length + 1) * 2, lpData = buf };
                int r = SendMessage(target, 0x004A, IntPtr.Zero, ref cds).ToInt32();
                return r == 0 ? 1 : r;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        static async Task Send(object payload)
        {
            var bytes = Encoding.UTF8.GetBytes(Json.Serialize(payload));
            await sendLock.WaitAsync();
            try { await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None); }
            finally { sendLock.Release(); }
        }
    }
}

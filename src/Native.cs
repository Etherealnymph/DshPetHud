using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DshPetHud
{
    internal static class Native
    {
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TOPMOST = 0x00000008;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        public const int SWP_NOSIZE = 0x0001;
        public const int SWP_NOMOVE = 0x0002;
        public const int SWP_NOACTIVATE = 0x0010;
        public const int SWP_NOZORDER = 0x0004;
        public const int SWP_FRAMECHANGED = 0x0020;
        public const int SW_RESTORE = 9;

        public const int ULW_ALPHA = 0x00000002;
        public const byte AC_SRC_OVER = 0x00;
        public const byte AC_SRC_ALPHA = 0x01;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE { public int cx, cy; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int index, int value);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);
        [DllImport("user32.dll")] public static extern void SwitchToThisWindow(IntPtr hWnd, bool altTab);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, int flags);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
        [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(int access, bool inherit, uint pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        private const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        /// <summary>Per-monitor-v2 DPI awareness, with a fallback for older Windows.</summary>
        public static void EnableDpiAwareness()
        {
            try
            {
                // -4 == DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
                if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    SetProcessDPIAware();
            }
            catch (Exception)
            {
                try { SetProcessDPIAware(); } catch (Exception) { }
            }
        }

        public static string ProcessPath(uint pid)
        {
            IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return null;
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                int size = sb.Capacity;
                if (!QueryFullProcessImageName(handle, 0, sb, ref size)) return null;
                return sb.ToString(0, size);
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        public static string WindowTitle(IntPtr hwnd)
        {
            int len = GetWindowTextLength(hwnd);
            if (len <= 0) return "";
            StringBuilder sb = new StringBuilder(len + 2);
            GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string WindowClass(IntPtr hwnd)
        {
            StringBuilder sb = new StringBuilder(256);
            GetClassName(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }
    }

    /// <summary>一个候选窗口。</summary>
    internal sealed class PetWindow
    {
        public IntPtr Handle;
        public uint Pid;
        public string Title = "";
        public string Class = "";
        public string ExePath = "";
        public Native.RECT Rect;
        public int Width { get { return Rect.Right - Rect.Left; } }
        public int Height { get { return Rect.Bottom - Rect.Top; } }
        public bool Layered;
        public bool TopMost;
        public bool ToolWindow;

        public string Describe()
        {
            return string.Format("{0}  [{1} · {2}×{3}]", Title, Class, Width, Height);
        }
    }

    /// <summary>
    /// 找到桌宠窗口。策略从"最稳"到"最松"：
    ///   1. 进程可执行文件位于用户选择的桌宠文件夹内（改名/升级都不影响）；
    ///   2. 若配置了标题关键字，也接受标题匹配的窗口；
    ///   3. 在候选中优先选 分层窗口(WS_EX_LAYERED) + 置顶 + 面积最大的那个。
    /// 这样桌宠换皮、换版本、换 exe 名字都还能找得到。
    /// </summary>
    internal sealed class PetWatcher
    {
        private readonly List<PetWindow> _scratch = new List<PetWindow>();

        public List<PetWindow> DescribeCandidates()
        {
            _scratch.Clear();
            Collect(_scratch);
            return _scratch;
        }

        private void Collect(List<PetWindow> into)
        {
            Native.EnumWindows(delegate(IntPtr hwnd, IntPtr lparam)
            {
                if (!Native.IsWindowVisible(hwnd)) return true;
                Native.RECT rect;
                if (!Native.GetWindowRect(hwnd, out rect)) return true;
                int w = rect.Right - rect.Left;
                int h = rect.Bottom - rect.Top;
                if (w < 40 || h < 40) return true;

                uint pid;
                Native.GetWindowThreadProcessId(hwnd, out pid);
                int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);

                PetWindow info = new PetWindow();
                info.Handle = hwnd;
                info.Pid = pid;
                info.Rect = rect;
                info.Title = Native.WindowTitle(hwnd);
                info.Class = Native.WindowClass(hwnd);
                info.ExePath = Native.ProcessPath(pid) ?? "";
                info.Layered = (ex & Native.WS_EX_LAYERED) != 0;
                info.TopMost = (ex & Native.WS_EX_TOPMOST) != 0;
                info.ToolWindow = (ex & Native.WS_EX_TOOLWINDOW) != 0;
                into.Add(info);
                return true;
            }, IntPtr.Zero);
        }

        /// <summary>按配置挑一个最像桌宠的窗口，找不到返回 null。</summary>
        public PetWindow Find(string folder, string titleHint)
        {
            List<PetWindow> all = DescribeCandidates();
            PetWindow best = null;
            int bestScore = int.MinValue;
            string normalizedFolder = NormalizeFolder(folder);

            foreach (PetWindow w in all)
            {
                int score = -1;
                bool inFolder = normalizedFolder.Length > 0 && PathInside(w.ExePath, normalizedFolder);
                bool titleHit = !string.IsNullOrEmpty(titleHint) &&
                                w.Title.IndexOf(titleHint, StringComparison.OrdinalIgnoreCase) >= 0;

                if (!inFolder && !titleHit) continue;

                score = 100;
                if (inFolder) score += 100;                       // 目录匹配是最强信号
                if (w.Layered) score += 40;                       // 桌宠几乎都是分层透明窗口
                if (w.TopMost) score += 25;
                if (w.ToolWindow) score += 10;
                if (w.Title == "设置" || w.Title.IndexOf("Settings", StringComparison.OrdinalIgnoreCase) >= 0 || w.Title.IndexOf("设置", StringComparison.Ordinal) >= 0) score -= 80;
                int area = w.Width * w.Height;
                score += Math.Min(area / 2000, 40);               // 大一点更像是主体
                if (w.Height > w.Width * 6 || w.Width > w.Height * 6) score -= 20;  // 细长条不像

                if (score > bestScore)
                {
                    bestScore = score;
                    best = w;
                }
            }
            return best;
        }

        /// <summary>
        /// 把一个后台窗口真正切到前台。Windows 会拦截非前台进程的 SetForegroundWindow，
        /// 所以先 AttachThreadInput 到当前前台线程，再 BringWindowToTop / SwitchToThisWindow。
        /// </summary>
        public static bool ActivateWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd)) return false;
            try
            {
                if (Native.IsIconic(hwnd)) Native.ShowWindow(hwnd, Native.SW_RESTORE);
                Native.ShowWindow(hwnd, 5 /* SW_SHOW */);

                uint dummy;
                IntPtr fg = Native.GetForegroundWindow();
                uint fgThread = fg == IntPtr.Zero ? 0 : Native.GetWindowThreadProcessId(fg, out dummy);
                uint myThread = Native.GetCurrentThreadId();
                bool attached = false;
                if (fgThread != 0 && fgThread != myThread)
                    attached = Native.AttachThreadInput(myThread, fgThread, true);
                try
                {
                    // 先敲一下 ALT：系统对“刚有输入”的进程才允许抢前台
                    Native.keybd_event(0x12, 0, 0, UIntPtr.Zero);
                    Native.keybd_event(0x12, 0, 2, UIntPtr.Zero);
                    Native.BringWindowToTop(hwnd);
                    Native.SetForegroundWindow(hwnd);
                    Native.SwitchToThisWindow(hwnd, true);
                    if (Native.GetForegroundWindow() != hwnd)
                    {
                        // 再来一次，有些环境第一次会被吞
                        Native.keybd_event(0x12, 0, 0, UIntPtr.Zero);
                        Native.keybd_event(0x12, 0, 2, UIntPtr.Zero);
                        Native.SetForegroundWindow(hwnd);
                    }
                    if (Native.GetForegroundWindow() != hwnd)
                    {
                        // 最后一招：最小化再还原（对后台进程抢前台比较有效）
                        Native.ShowWindow(hwnd, 6 /* SW_MINIMIZE */);
                        System.Threading.Thread.Sleep(80);
                        Native.ShowWindow(hwnd, Native.SW_RESTORE);
                        Native.SetForegroundWindow(hwnd);
                    }
                }
                finally
                {
                    if (attached) Native.AttachThreadInput(myThread, fgThread, false);
                }
                return Native.GetForegroundWindow() == hwnd;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static IntPtr _lastDshWindow = IntPtr.Zero;

        /// <summary>找 DSH 网页窗口（浏览器），点气泡时把它叫到前台。</summary>
        public static IntPtr FindDshWindow()
        {
            // 浏览器标题跟着当前标签页变，所以优先用上次记住的窗口
            if (_lastDshWindow != IntPtr.Zero && Native.IsWindow(_lastDshWindow) && Native.IsWindowVisible(_lastDshWindow))
                return _lastDshWindow;

            IntPtr best = IntPtr.Zero;
            int bestScore = 0;
            Native.EnumWindows(delegate(IntPtr hwnd, IntPtr lparam)
            {
                if (!Native.IsWindowVisible(hwnd)) return true;
                string title = Native.WindowTitle(hwnd);
                if (title.Length == 0) return true;
                Native.RECT r;
                if (!Native.GetWindowRect(hwnd, out r)) return true;
                // 最小化的窗口 rect 是 -32000 之类，不能因此排除它
                if (!Native.IsIconic(hwnd) && (r.Right - r.Left < 400 || r.Bottom - r.Top < 300)) return true;

                // 只认“浏览器”窗口：VS Code / Slack 这类 Electron 应用也是 Chrome_WidgetWin_1，
                // 光看窗口类会认错，所以必须看进程名。
                uint pid;
                Native.GetWindowThreadProcessId(hwnd, out pid);
                string exe = "";
                string full = Native.ProcessPath(pid);
                if (!string.IsNullOrEmpty(full))
                {
                    int slash = full.LastIndexOf(System.IO.Path.DirectorySeparatorChar);
                    exe = (slash >= 0 ? full.Substring(slash + 1) : full).ToLowerInvariant();
                }
                bool browser = exe == "msedge.exe" || exe == "chrome.exe" || exe == "firefox.exe"
                    || exe == "brave.exe" || exe == "vivaldi.exe" || exe == "opera.exe" || exe == "360se.exe";

                int score = 0;
                if (title.IndexOf("DeepSeek Harness", StringComparison.OrdinalIgnoreCase) >= 0) score = 120;
                else if (browser && (title.IndexOf("Edge", StringComparison.OrdinalIgnoreCase) >= 0
                        || title.IndexOf("Chrome", StringComparison.OrdinalIgnoreCase) >= 0
                        || title.IndexOf("Firefox", StringComparison.OrdinalIgnoreCase) >= 0)) score = 60;
                else if (browser) score = 40;
                if (score > bestScore) { bestScore = score; best = hwnd; }
                return true;
            }, IntPtr.Zero);
            if (best != IntPtr.Zero) _lastDshWindow = best;
            return best;
        }

        public static string NormalizeFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return "";
            string s = folder.Trim().Trim('"');
            if (s.Length == 0) return "";
            try { s = System.IO.Path.GetFullPath(s); } catch (Exception) { }
            s = s.TrimEnd('\\', '/');
            return s;
        }

        private static bool PathInside(string exePath, string folder)
        {
            if (string.IsNullOrEmpty(exePath) || folder.Length == 0) return false;
            string p = exePath.Replace('/', '\\');
            string f = folder.Replace('/', '\\');
            if (p.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            // 符号链接/短路径兜底：比较 exe 所在目录
            try
            {
                string dir = System.IO.Path.GetDirectoryName(p);
                return dir != null && string.Equals(dir.TrimEnd('\\'), f, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }
    }
}

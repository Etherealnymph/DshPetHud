using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyVersion("1.1.3.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.1.3.0")]
[assembly: System.Reflection.AssemblyMetadata("Released-1.1.3", "2026-12-26")]
[assembly: System.Reflection.AssemblyProduct("DshPetHud")]
[assembly: System.Reflection.AssemblyCompany("Etherealnymph")]
[assembly: System.Reflection.AssemblyTitle("DshPetHud")]

namespace DshPetHud
{
    internal sealed class HudApp : ApplicationContext
    {
        public Config Cfg;
        public BubbleForm Bubble;
        public BridgeClient Bridge;
        public HudState LastState;

        private NotifyIcon _tray;
        private Font _trayFont;
        private int _lastRaised;
        private bool _closing;
        public bool Closing { get { return _closing; } }
        private SettingsForm _settings;
        private readonly PetWatcher _watcher = new PetWatcher();
        private System.Windows.Forms.Timer _tick;
        private IntPtr _hwnd = IntPtr.Zero;
        private Native.RECT _rect;
        private bool _hasWindow;
        private bool _bubbleEnabled = true;
        private int _lastDetectTick;
        private int _lastSettingsSync;
        private string _lastTitle = "";
        private int _lastValidStateTick;
        private bool _loggedFirstState;
        private bool _noticeShown;
        private readonly int _startedTick = Environment.TickCount;
        private PetButtonForm _button;
        private bool _petSeen;
        private int _petGoneSince;
        private int _startingUntil;
        private int _launchAt;
        private bool _launchPending;

        public HudApp()
        {
            Cfg = Config.Load();
            Log.Write("DSH v1.1.3");

            Bubble = new BubbleForm(Cfg);
            Bubble.OpenDshRequested += delegate { OpenDshWindow(); };
            Bubble.Show();
            Bubble.SetVisibleTarget(true);

            _button = new PetButtonForm(Cfg);
            _button.Clicked += delegate { OnButtonClicked(); };
            _button.Show();
            _button.SetVisibleTarget(true);

            BuildTray();
            RefreshAppearance();
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;

            string script = ResolveBridgeScript();
            Bridge = new BridgeClient();
            Bridge.StateArrived += OnStateArrived;
            Bridge.Start(script, Cfg.DshPort);

            _tick = new System.Windows.Forms.Timer();
            _tick.Interval = 60;
            _tick.Tick += delegate { OnTick(); };
            _tick.Start();

            Redetect();

            // 第一次运行（还没选过桌宠目录）或带 --settings 参数时，直接把设置窗口弹出来
            bool wantSettings = false;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length; i++)
                    if (string.Equals(args[i], "--settings", StringComparison.OrdinalIgnoreCase)) wantSettings = true;
            }
            catch (Exception) { }
            if (string.IsNullOrEmpty(Cfg.PetFolder) || wantSettings) OpenSettings();
        }

        private static string ResolveBridgeScript()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new string[]
            {
                Path.Combine(baseDir, "bridge", "bridge.js"),
                Path.Combine(baseDir, "bridge.js"),
                Path.Combine(baseDir, "..", "bridge", "bridge.js")
            };
            foreach (string c in candidates)
            {
                try { if (File.Exists(c)) return Path.GetFullPath(c); } catch (Exception) { }
            }
            return Path.Combine(baseDir, "bridge", "bridge.js");
        }

        // ------------------------------------------------------------ tray
        private void BuildTray()
        {
            _tray = new NotifyIcon();
            _tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            _tray.Text = "DshPetHud";
            _tray.Visible = true;

            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem showItem = new ToolStripMenuItem("显示气泡");
            showItem.Checked = true;
            showItem.CheckOnClick = true;
            showItem.Click += delegate(object s, EventArgs e)
            {
                _bubbleEnabled = showItem.Checked;
                Bubble.SetVisibleTarget(_bubbleEnabled);
            };
            menu.Items.Add(showItem);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem setItem = new ToolStripMenuItem("设置…");
            setItem.Click += delegate { OpenSettings(); };
            menu.Items.Add(setItem);

            ToolStripMenuItem redetect = new ToolStripMenuItem("重新检测桌宠窗口");
            redetect.Click += delegate { Redetect(); };
            menu.Items.Add(redetect);

            ToolStripMenuItem openCfg = new ToolStripMenuItem("打开配置文件夹");
            openCfg.Click += delegate
            {
                try { System.Diagnostics.Process.Start("explorer.exe", Path.GetDirectoryName(Config.FilePath)); } catch (Exception) { }
            };
            menu.Items.Add(openCfg);

            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem exit = new ToolStripMenuItem("退出");
            exit.Click += delegate { ExitThread(); };
            menu.Items.Add(exit);

            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += delegate { OpenSettings(); };
        }

        private void OnDisplayChanged(object sender, EventArgs e)
        {
            PostRefresh();
        }

        private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (Cfg.Theme == "system") PostRefresh();
        }

        private void PostRefresh()
        {
            try
            {
                if (!_closing && !Bubble.IsDisposed) Bubble.BeginInvoke((MethodInvoker)delegate {
                    if (!_closing) RefreshAppearance();
                });
            }
            catch (InvalidOperationException) { }
        }

        public void RefreshAppearance()
        {
            if (_closing) return;
            Cfg.RefreshTheme();
            ContextMenuStrip menu = _tray.ContextMenuStrip;
            Font previous = _trayFont;
            _trayFont = new Font("Microsoft YaHei UI", Cfg.TextSize * 0.75f, GraphicsUnit.Point);
            menu.Font = _trayFont;
            if (previous != null) previous.Dispose();
            menu.Renderer = new HudMenuRenderer(Cfg.Dark);
            menu.BackColor = HudPalette.Surface(Cfg.Dark);
            menu.ForeColor = HudPalette.Ink(Cfg.Dark);
            foreach (ToolStripItem item in menu.Items) item.ForeColor = menu.ForeColor;
            if (_settings != null && !_settings.IsDisposed) _settings.RefreshAppearance();
            ApplyConfigLive();
        }

        // ------------------------------------------------------------ state
        private void OnStateArrived(HudState st)
        {
            try
            {
                if (Bubble.IsDisposed) return;
                Bubble.BeginInvoke((MethodInvoker)delegate
                {
                    bool same = Object.ReferenceEquals(LastState, st) && !_noticeShown;
                    LastState = st;
                    if (st.Valid)
                    {
                        _lastValidStateTick = Environment.TickCount;
                        _noticeShown = false;
                    }
                    if (same) return;
                    Bubble.SetState(st);
                    UpdateTrayText();
                    if (st.Valid && !_loggedFirstState)
                    {
                        _loggedFirstState = true;
                        Log.Write("state: first data ok, sessions=" + st.Sessions + " running=" + st.Running + " pending=" + st.PendingTotal);
                    }
                });
            }
            catch (Exception) { }
        }

        private void UpdateTrayText()
        {
            HudState st = LastState;
            string text;
            if (st == null || !st.Valid)
                text = "DshPetHud · 等待数据";
            else
                text = string.Format("对话 {0} · 进行 {1} · 待答 {2}", st.Sessions, st.Running, st.PendingTotal);
            if (text.Length > 60) text = text.Substring(0, 60);
            try { if (_tray.Text != text) _tray.Text = text; } catch (Exception) { }
        }

        // ------------------------------------------------------------ tick
        private void OnTick()
        {
            try
            {
                EnsurePetWindow(false);

                // 长时间拿不到数据：在气泡上提示，而不是默默隐身
                int sinceValid = _loggedFirstState ? Environment.TickCount - _lastValidStateTick : Environment.TickCount - _startedTick;
                if (sinceValid > 8000 && !_noticeShown)
                {
                    _noticeShown = true;
                    Bubble.SetState(HudState.NoticeState("数据桥没响应 · 托盘→设置"));
                    Log.Write("state: no data for 8s (" + Bridge.Status + ")");
                }

                bool dshFresh = LastState != null && LastState.Valid;
                bool dshAlive = (dshFresh && LastState.Online)
                    || ((_launchPending || (_hasWindow && Cfg.ShowButton)) && DshProcess.CachedRunning());
                int interval = _hasWindow ? 60 : 250;
                if (_tick.Interval != interval) _tick.Interval = interval;

                // 跟着桌宠走：桌宠窗口消失 15 秒就退出（DSH 开没开不影响）
                if (_hasWindow) { _petSeen = true; _petGoneSince = 0; }
                else if (_petSeen)
                {
                    if (_petGoneSince == 0) _petGoneSince = Environment.TickCount;
                    else if (Environment.TickCount - _petGoneSince > 15000)
                    {
                        Log.Write("pet gone for 15s -> exit hud");
                        ExitThread();
                        return;
                    }
                }
                // 启动监督：只观察，绝不重复启动（重复启动会撞上正在写入的 cordis.yml，
                // DSH 冷启动要十几秒，抢跑反而会报 EPERM）
                if (_launchPending)
                {
                    bool up = dshAlive;
                    if (up)
                    {
                        _launchPending = false;
                        Log.Write("launcher: dsh is up");
                    }
                    else if (Environment.TickCount - _launchAt > 45000)
                    {
                        _launchPending = false;
                        Log.Write("launcher: still no dsh after 45s -> allow retry");
                        Bubble.SetDemo(HudState.NoticeState("DSH 没起来 · 看下控制台，稍后可再点一次"), 15000);
                    }
                }

                Bubble.SetPetWindow(_hwnd, _rect, _hasWindow && _bubbleEnabled);
                if (_hasWindow && unchecked((uint)(Environment.TickCount - _lastRaised)) >= 550)
                {
                    _lastRaised = Environment.TickCount;
                    if (_bubbleEnabled) Bubble.RaiseZOrder();
                    if (Cfg.ShowButton) _button.RaiseZOrder();
                }
                UpdateButton(dshAlive);
                Bubble.Repaint();

                if (_settings != null && !_settings.IsDisposed && Environment.TickCount - _lastSettingsSync > 1000)
                {
                    _lastSettingsSync = Environment.TickCount;
                    _settings.UpdateStatus();
                }
            }
            catch (Exception) { }
        }

        private void UpdateButton(bool online)
        {
            if (_button == null || _button.IsDisposed) return;
            bool show = _hasWindow && Cfg.ShowButton;
            _button.SetPetWindow(_hwnd, _rect, show);
            _button.SetState(online, Environment.TickCount < _startingUntil);
            _button.SetVisibleTarget(show);
            _button.Repaint();
        }

        private void OnButtonClicked()
        {
            if (_launchPending)
            {
                Log.Write("button: clicked, dsh is still starting - ignored");
                Bubble.SetDemo(HudState.NoticeState("DSH 正在启动中，请稍候…"), 4000);
                return;
            }
            bool online = (LastState != null && LastState.Valid && LastState.Online) || DshProcess.Running();
            Log.Write("button: clicked, dsh alive=" + online);
            if (online) OpenDshWindow();
            else StartDsh();
        }

        /// <summary>cordis.yml 正被别人打开着（说明有 DSH 正在启动或运行）。</summary>
        private static bool ProfileLocked()
        {
            try
            {
                string home = Environment.GetEnvironmentVariable("DSH_HOME");
                if (string.IsNullOrEmpty(home))
                    home = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh");
                string file = System.IO.Path.Combine(home, "profiles", "web", "cordis.yml");
                if (!System.IO.File.Exists(file)) return false;
                using (System.IO.FileStream fs = System.IO.File.Open(file, System.IO.FileMode.Open,
                    System.IO.FileAccess.Write, System.IO.FileShare.Read))
                {
                    return false;
                }
            }
            catch (System.IO.IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
            catch (Exception) { return false; }
        }

        /// <summary>启动 DSH：跑 deepseek-harness.bat（会开一个控制台窗口）。</summary>
        private void StartDsh()
        {
            try
            {
                string bat = Cfg.DshLauncher;
                if (string.IsNullOrEmpty(bat) || !System.IO.File.Exists(bat))
                {
                    Bubble.SetDemo(HudState.NoticeState("请先在设置中选择启动脚本"), 5000);
                    return;
                }
                // 和“在资源管理器里双击这个 bat”完全等价（ShellExecute）
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = bat;
                psi.UseShellExecute = true;
                psi.WorkingDirectory = System.IO.Path.GetDirectoryName(bat);

                _startingUntil = Environment.TickCount + 60000;
                _launchAt = Environment.TickCount;
                _launchPending = true;

                // 等上一个实例把 cordis.yml 放开再启动（最多 20 秒），
                // 避免新实例写配置时撞上 EPERM；等不到也照常启动，让用户看到 DSH 自己的报错。
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    int waited = 0;
                    for (int i = 0; i < 20; i++)
                    {
                        if (!ProfileLocked()) break;
                        System.Threading.Thread.Sleep(1000);
                        waited++;
                    }
                    if (waited > 0) Log.Write("launcher: waited " + waited + "s for cordis.yml to be released");
                    try
                    {
                        Process.Start(psi);
                        Log.Write("launcher: started " + bat);
                    }
                    catch (Exception ex)
                    {
                        Log.Write("launcher: start FAILED " + ex.Message);
                    }
                });
            }
            catch (Exception ex)
            {
                Log.Write("launcher failed: " + ex.Message);
            }
        }

        private void EnsurePetWindow(bool force)
        {
            if (!force && _hwnd != IntPtr.Zero && Native.IsWindow(_hwnd) && Native.IsWindowVisible(_hwnd) && !Native.IsIconic(_hwnd))
            {
                Native.RECT r;
                if (Native.GetWindowRect(_hwnd, out r) && r.Right - r.Left > 30 && r.Bottom - r.Top > 30)
                {
                    _rect = r;
                    _hasWindow = true;
                    return;
                }
            }

            if (!force && Environment.TickCount - _lastDetectTick < 800) return;
            _lastDetectTick = Environment.TickCount;

            PetWindow w = _watcher.Find(Cfg.PetFolder, Cfg.TitleHint);
            if (w != null)
            {
                if (!_hasWindow || _hwnd != w.Handle)
                    Log.Write("pet: found");
                _hwnd = w.Handle;
                _rect = w.Rect;
                _hasWindow = true;
                _lastTitle = w.Title;
            }
            else
            {
                if (_hasWindow) Log.Write("pet: window lost");
                if (_hwnd != IntPtr.Zero && !Native.IsWindow(_hwnd)) _hwnd = IntPtr.Zero;
                _hasWindow = false;
            }
        }

        public void Redetect()
        {
            _lastDetectTick = 0;
            EnsurePetWindow(true);
        }

        public string DescribePetWindow()
        {
            if (_hasWindow && _hwnd != IntPtr.Zero)
            {
                return string.Format("已找到：{0}（{1}×{2} @ {3},{4}）", _lastTitle,
                    _rect.Right - _rect.Left, _rect.Bottom - _rect.Top, _rect.Left, _rect.Top);
            }
            if (string.IsNullOrEmpty(Cfg.PetFolder))
                return "还没选桌宠文件夹";
            return "未找到桌宠窗口（请先启动桌宠，或手动填写窗口标题）";
        }

        public string DescribeBridge()
        {
            HudState st = LastState;
            string extra = st != null && st.Valid
                ? string.Format("日志 v{0} · {1} 个会话文件 · {2}", st.LogVersion, st.Sessions, st.Health)
                : "无数据";
            return Bridge.Status + " · " + extra;
        }

        public void ShowDemo()
        {
            Bubble.SetDemo(HudState.Demo(), 10000);
        }

        /// <summary>点气泡：把 DSH 网页窗口叫到前台，让用户去回答。</summary>
        public void OpenDshWindow()
        {
            try
            {
                IntPtr hwnd = PetWatcher.FindDshWindow();
                if (hwnd != IntPtr.Zero)
                {
                    bool ok = PetWatcher.ActivateWindow(hwnd);
                    IntPtr fg = Native.GetForegroundWindow();
                    Log.Write("open-dsh: target=" + Native.WindowTitle(hwnd) + " ok=" + ok
                        + " foreground=" + Native.WindowTitle(fg));
                }
                else
                {
                    Log.Write("open-dsh: no DSH window found");
                }
            }
            catch (Exception ex)
            {
                Log.Write("open-dsh failed: " + ex.Message);
            }
        }

        public void ApplyConfigLive()
        {
            Bubble.ApplyConfig(Cfg);
            _button.ApplyConfig(Cfg);
        }

        public bool ApplyAutoStart()
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", true);
                if (key == null) return false;
                if (Cfg.AutoStart)
                    key.SetValue("DshPetHud", "\"" + exe + "\"");
                else
                    key.DeleteValue("DshPetHud", false);
                key.Close();
                return true;
            }
            catch (Exception) { return false; }
        }

        public void OpenSettings()
        {
            if (_settings != null && !_settings.IsDisposed)
            {
                _settings.Activate();
                return;
            }
            float k = 1f;
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f;
            }
            catch (Exception) { }
            _settings = new SettingsForm(this, Cfg, k);
            _settings.Show();
            _settings.UpdateStatus();
        }

        protected override void ExitThreadCore()
        {
            _closing = true;
            if (_tray != null) _tray.Visible = false;
            SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            if (_tick != null) { _tick.Stop(); _tick.Dispose(); }
            if (_settings != null && !_settings.IsDisposed) _settings.Close();
            if (_tray.ContextMenuStrip != null) _tray.ContextMenuStrip.Dispose();
            if (_trayFont != null) _trayFont.Dispose();
            if (_tray.Icon != null && _tray.Icon != SystemIcons.Application) _tray.Icon.Dispose();
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch (Exception) { }
            try { if (Bridge != null) Bridge.Dispose(); } catch (Exception) { }
            try { if (_button != null && !_button.IsDisposed) _button.Close(); } catch (Exception) { }
            try { if (Bubble != null && !Bubble.IsDisposed) Bubble.Close(); } catch (Exception) { }
            base.ExitThreadCore();
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Log.Write("main: enter");
            Native.EnableDpiAwareness();

            bool created;
            Mutex mutex = new Mutex(true, "Global\\DshPetHud.SingleInstance", out created);
            if (!created)
            {
                MessageBox.Show("DshPetHud已经在运行了（看托盘图标）。", "DshPetHud",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                // 不要因为一次绘制异常就死掉
                Console.Error.WriteLine(e.Exception.ToString());
            };

            HudApp app = new HudApp();
            Application.Run(app);

            GC.KeepAlive(mutex);
        }
    }
}

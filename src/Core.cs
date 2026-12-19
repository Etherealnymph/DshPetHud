using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace DshPetHud
{
    /// <summary>轻量日志：诊断“找不到窗口/桥没起来”这类问题。</summary>
    internal static class Log
    {
        private static readonly object Gate = new object();
        private static string _path;

        public static string Path_
        {
            get
            {
                if (_path == null) _path = System.IO.Path.Combine(Config.Dir, "hud.log");
                return _path;
            }
        }

        public static void Write(string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine;
            lock (Gate)
            {
                string[] targets = new string[]
                {
                    Path_,
                    System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hud.log")
                };
                for (int i = 0; i < targets.Length; i++)
                {
                    try
                    {
                        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(targets[i]));
                        FileInfo log = new FileInfo(targets[i]);
                        if (log.Exists && log.Length > 256 * 1024)
                            File.WriteAllText(targets[i], line, new UTF8Encoding(true));
                        else File.AppendAllText(targets[i], line, new UTF8Encoding(true));
                        return;
                    }
                    catch (Exception ex)
                    {
                        if (i == targets.Length - 1)
                        {
                            try { Console.Error.WriteLine("log write failed: " + targets[i] + " : " + ex.Message); } catch (Exception) { }
                        }
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ config
    internal sealed class Config
    {
        public int Version = 1;
        public string Theme = "system";
        public int TextSize = 14;
        public int WindowSize = 1;
        public bool Dark { get; private set; }

        public Config Copy() { return (Config)MemberwiseClone(); }

        public void RefreshTheme()
        {
            Dark = Theme == "dark";
            if (Theme != "system") return;
            try
            {
                object light = Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1);
                Dark = light != null && Convert.ToInt32(light) == 0;
            }
            catch (Exception) { Dark = false; }
        }

        public string PetFolder = "";
        public string TitleHint = "";
        public double AnchorX = 0.50;
        public double AnchorY = 0.96;
        public bool Below = true;
        public bool ShowButton = true;
        public bool ButtonRight = false;
        public double ButtonAnchorY = 0.62;
        public int ButtonOffsetX = 0;
        public double ButtonScale = 1.0;
        public string DshLauncher = "";
        public int OffsetX = 0;
        public int OffsetY = 0;
        public double Scale = 1.0;
        public bool HideWhenIdle = false;
        public int DshPort = 3080;
        public bool AutoStart = false;

        public static string Dir
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(local, "DshPetHud");
            }
        }

        private static string _resolvedPath;

        /// <summary>
        /// 配置路径：读和写永远用同一个文件。
        /// 能写 %LOCALAPPDATA% 就用它；不能写（绿色版/无权限）就整个切到程序目录。
        /// </summary>
        public static string FilePath
        {
            get
            {
                if (_resolvedPath != null) return _resolvedPath;
                _resolvedPath = ResolvePath();
                return _resolvedPath;
            }
        }

        private static string ResolvePath()
        {
            string primary = Path.Combine(Dir, "config.json");
            string portable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");

            // 规则（保持稳定，别来回切）：
            //   1. 程序目录已有 config.json 且可写  -> 就用它（便携模式）
            //   2. 否则 %LOCALAPPDATA% 可写         -> 用它（已有配置时保留原值）
            //   3. 都不行                            -> 兜底用程序目录
            if (File.Exists(portable) && CanWriteDir(AppDomain.CurrentDomain.BaseDirectory))
                return portable;

            if (CanWriteDir(Dir))
            {
                try
                {
                    if (File.Exists(portable) && !File.Exists(primary)) File.Copy(portable, primary);
                }
                catch (Exception) { }
                return primary;
            }

            try
            {
                if (File.Exists(primary) && !File.Exists(portable))
                    File.Copy(primary, portable);
            }
            catch (Exception) { }
            return portable;
        }

        private static bool CanWriteDir(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, Path.GetRandomFileName());
                using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static Config Load()
        {
            Config cfg = new Config();
            cfg.RefreshTheme();
            try
            {
                if (!File.Exists(FilePath)) return cfg;
                object root = Json.Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                if (root == null) return cfg;
                cfg.Theme = Json.Str(root, "theme", "system");
                cfg.TextSize = (int)Json.Num(root, "textSize", 14);
                cfg.WindowSize = (int)Json.Num(root, "windowSize", 1);
                cfg.Version = (int)Json.Num(root, "version", 1);
                cfg.PetFolder = Json.Str(root, "petFolder", "");
                cfg.TitleHint = Json.Str(root, "titleHint", "");
                cfg.AnchorX = Json.Num(root, "anchorX", 0.50);
                cfg.AnchorY = Json.Num(root, "anchorY", 0.96);
                cfg.OffsetX = (int)Json.Num(root, "offsetX", 0);
                cfg.OffsetY = (int)Json.Num(root, "offsetY", 0);
                cfg.Scale = Json.Num(root, "scale", 1.0);
                cfg.Below = Json.Bool(root, "below", true);
                cfg.ShowButton = Json.Bool(root, "showButton", true);
                cfg.ButtonRight = Json.Bool(root, "buttonRight", false);
                cfg.ButtonAnchorY = Json.Num(root, "buttonAnchorY", 0.62);
                cfg.ButtonOffsetX = (int)Json.Num(root, "buttonOffsetX", 0);
                cfg.ButtonScale = Json.Num(root, "buttonScale", 1.0);
                cfg.DshLauncher = Json.Str(root, "dshLauncher", cfg.DshLauncher);
                cfg.HideWhenIdle = Json.Bool(root, "hideWhenIdle", false);
                cfg.DshPort = (int)Json.Num(root, "dshPort", 3080);
                cfg.AutoStart = Json.Bool(root, "autostart", false);
            }
            catch (Exception)
            {
                // 配置损坏就当作默认值，绝不因为配置问题启动失败
            }
            cfg.Normalize();
            cfg.RefreshTheme();
            return cfg;
        }

        public void Normalize()
        {
            if (Theme != "light" && Theme != "dark") Theme = "system";
            if (TextSize != 12 && TextSize != 16) TextSize = 14;
            if (WindowSize < 0 || WindowSize > 2) WindowSize = 1;
            if (AnchorX < 0.05 || AnchorX > 0.95) AnchorX = 0.50;
            if (AnchorY < 0.10 || AnchorY > 0.99) AnchorY = Below ? 0.96 : 0.46;
            if (Scale < 0.6 || Scale > 2.0) Scale = 1.0;
            if (ButtonAnchorY < 0.0 || ButtonAnchorY > 1.0) ButtonAnchorY = 0.62;
            if (ButtonScale < 0.4 || ButtonScale > 2.0) ButtonScale = 1.0;
            if (ButtonOffsetX < -400 || ButtonOffsetX > 400) ButtonOffsetX = 0;
            if (DshPort <= 0 || DshPort > 65535) DshPort = 3080;
            if (PetFolder == null) PetFolder = "";
            if (TitleHint == null) TitleHint = "";
        }

        public bool Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"theme\": ").Append(Json.Quote(Theme)).Append(",\n");
                sb.Append("  \"textSize\": ").Append(TextSize).Append(",\n");
                sb.Append("  \"windowSize\": ").Append(WindowSize).Append(",\n");
                sb.Append("  \"version\": ").Append(Version).Append(",\n");
                sb.Append("  \"petFolder\": ").Append(Json.Quote(PetFolder)).Append(",\n");
                sb.Append("  \"titleHint\": ").Append(Json.Quote(TitleHint)).Append(",\n");
                sb.Append("  \"anchorX\": ").Append(AnchorX.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"anchorY\": ").Append(AnchorY.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"offsetX\": ").Append(OffsetX).Append(",\n");
                sb.Append("  \"offsetY\": ").Append(OffsetY).Append(",\n");
                sb.Append("  \"scale\": ").Append(Scale.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"below\": ").Append(Below ? "true" : "false").Append(",\n");
                sb.Append("  \"hideWhenIdle\": ").Append(HideWhenIdle ? "true" : "false").Append(",\n");
                sb.Append("  \"dshPort\": ").Append(DshPort).Append(",\n");
                sb.Append("  \"autostart\": ").Append(AutoStart ? "true" : "false").Append(",\n");
                sb.Append("  \"showButton\": ").Append(ShowButton ? "true" : "false").Append(",\n");
                sb.Append("  \"buttonRight\": ").Append(ButtonRight ? "true" : "false").Append(",\n");
                sb.Append("  \"buttonAnchorY\": ").Append(ButtonAnchorY.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"buttonOffsetX\": ").Append(ButtonOffsetX).Append(",\n");
                sb.Append("  \"buttonScale\": ").Append(ButtonScale.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append(",\n");
                sb.Append("  \"dshLauncher\": ").Append(Json.Quote(DshLauncher)).Append("\n");
                sb.Append("}\n");
                string next = FilePath + ".tmp";
                File.WriteAllText(next, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(next, FilePath, null);
                else File.Move(next, FilePath);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>判断 DSH 的 web 进程是否还活着（不依赖端口，端口可能被改）。</summary>
    internal static class DshProcess
    {
        private static volatile bool _cached;
        private static int _checking;
        private static int _scheduled;

        // Never run WMI on the overlay timer. Clicks still get a fresh check.
        public static bool CachedRunning()
        {
            int now = Environment.TickCount;
            if ((_scheduled == 0 || unchecked((uint)(now - _scheduled)) >= 3000)
                && Interlocked.CompareExchange(ref _checking, 1, 0) == 0)
            {
                _scheduled = now;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { Running(); }
                    finally { Interlocked.Exchange(ref _checking, 0); }
                });
            }
            return _cached;
        }
        private static int _cachedAt;
        private static readonly object Gate = new object();

        public static bool Running()
        {
            lock (Gate)
            {
                int now = Environment.TickCount;
                if (_cachedAt != 0 && now - _cachedAt < 3000 && now > _cachedAt) return _cached;
                bool found = Probe();
                _cached = found;
                _cachedAt = now;
                return found;
            }
        }

        private static bool Probe()
        {
            try
            {
                using (System.Management.ManagementObjectSearcher searcher =
                    new System.Management.ManagementObjectSearcher(
                        "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='node.exe'"))
                {
                    using (System.Management.ManagementObjectCollection results = searcher.Get())
                    foreach (System.Management.ManagementBaseObject row in results)
                    using (row)
                    {
                        string cmd = row["CommandLine"] as string;
                        if (cmd == null) continue;
                        if (cmd.IndexOf("bin.js", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (cmd.IndexOf("dsh", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (cmd.IndexOf(" web", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        return true;
                    }
                }
            }
            catch (Exception) { }
            return false;
        }
    }

    // ------------------------------------------------------------------ state
    internal sealed class HudState
    {
        public bool Valid;
        public string Error = "";
        public bool Online;
        public string Health = "ok";
        public int LogVersion;
        public int Sessions;
        public int Turns;
        public int Jobs;
        public int PendingQuestions;
        public int PendingApprovals;
        public string Notice = "";
        public bool ApprovalFirst;

        public int Running { get { return Turns + Jobs; } }
        public int PendingTotal { get { return PendingQuestions + PendingApprovals; } }

        public static HudState FromJson(string text)
        {
            HudState st = new HudState();
            try
            {
                object root = Json.Parse(text);
                if (root == null) throw new FormatException("empty");
                st.Valid = true;
                st.ApprovalFirst = Json.Bool(root, "approvalFirst", false);
                st.Online = Json.Bool(Json.Get(root, "dsh"), "online", false);
                object src = Json.Get(root, "source");
                st.Health = Json.Str(src, "health", "ok");
                st.LogVersion = (int)Json.Num(src, "logVersion", 0);
                object counts = Json.Get(root, "counts");
                st.Sessions = (int)Json.Num(counts, "sessions", 0);
                st.Turns = (int)Json.Num(counts, "turns", 0);
                st.Jobs = (int)Json.Num(counts, "jobs", 0);
                st.PendingQuestions = (int)Json.Num(counts, "pendingQuestions", 0);
                st.PendingApprovals = (int)Json.Num(counts, "pendingApprovals", 0);

            }
            catch (Exception ex)
            {
                st.Valid = false;
                st.Error = ex.Message;
            }
            return st;
        }

        public static HudState Offline(string why)
        {
            HudState st = new HudState();
            st.Valid = false;
            st.Error = why;
            return st;
        }

        /// <summary>一条提示（例如数据桥没连上），气泡上只显示这一行。</summary>
        public static HudState NoticeState(string message)
        {
            HudState st = new HudState();
            st.Valid = true;
            st.Online = false;
            st.Notice = message;
            return st;
        }

        /// <summary>设置界面里的“测试气泡”用的假数据。</summary>
        public static HudState Demo()
        {
            HudState st = new HudState();
            st.Valid = true;
            st.Online = true;
            st.Sessions = 48;
            st.Turns = 2;
            st.Jobs = 1;
            st.PendingQuestions = 1;
            st.PendingApprovals = 0;
            return st;
        }
    }

    // ------------------------------------------------------------------ bridge
    /// <summary>
    /// 订阅 bridge.js 子进程通过标准输出推送的状态摘要。
    /// bridge 退出会自动重启；连续失败会短暂退避，避免打爆 CPU。
    /// </summary>
    internal sealed class BridgeClient : IDisposable
    {
        private Process _proc;
        private Thread _thread;
        private string _script = "";
        private int _dshPort = 3080;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();

        public event Action<HudState> StateArrived;
        public volatile string Status = "未启动";

        public static string FindNode()
        {
            string[] candidates = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"nodejs\node.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"nodejs\node.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\nodejs\node.exe")
            };
            foreach (string c in candidates)
            {
                try
                {
                    if (File.Exists(c)) return c;
                }
                catch (Exception) { }
            }
            foreach (string folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    string dir = folder.Trim().Trim('"');
                    if (!Path.IsPathRooted(dir)) continue;
                    string file = Path.Combine(dir, "node.exe");
                    if (File.Exists(file)) return file;
                }
                catch (Exception) { }
            }
            return null;
        }

        public void Start(string scriptPath, int dshPort)
        {
            _script = scriptPath;
            _dshPort = dshPort;
            Status = "正在连接…";
            _thread = new Thread(StreamLoop);
            _thread.IsBackground = true;
            _thread.Name = "bridge-stream";
            _thread.Start();
        }

        private bool Launch()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = FindNode();
                if (String.IsNullOrEmpty(psi.FileName))
                {
                    Status = "请安装 Node.js 24 或更高版本";
                    return false;
                }
                psi.Arguments = "\"" + _script + "\" --stream --web-port " + _dshPort;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardInput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                psi.WorkingDirectory = Path.GetDirectoryName(_script) ?? "";

                _proc = Process.Start(psi);
                if (_proc == null) { Status = "无法启动 node"; return false; }

                _proc.BeginErrorReadLine();
                Status = "正在读取会话…";
                return true;
            }
            catch (Exception ex)
            {
                Status = "启动 bridge 失败: " + ex.Message;
                Log.Write("bridge: launch FAILED " + ex);
                return false;
            }
        }

        private void StreamLoop()
        {
            CancellationToken token = _stop.Token;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (Launch()) ReadStates(token);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    Status = "连接已中断，正在重试";
                    Log.Write("bridge: " + ex.Message);
                    if (StateArrived != null) StateArrived(HudState.Offline(Status));
                }
                finally { StopBridge(); }
                if (token.WaitHandle.WaitOne(3000)) break;
            }
        }

        private void ReadStates(CancellationToken token)
        {
            string previous = null;
            HudState state = null;
            while (!token.IsCancellationRequested)
            {
                var next = _proc.StandardOutput.ReadLineAsync();
                if (!next.Wait(15000, token)) throw new TimeoutException("bridge timeout");
                string line = next.Result;
                if (line == null) throw new EndOfStreamException("bridge exited");
                if (line != previous)
                {
                    state = HudState.FromJson(line);
                    if (!state.Valid) throw new InvalidDataException("invalid bridge message");
                    previous = line;
                    Status = "已连接 · 本地数据流";
                }
                if (StateArrived != null) StateArrived(state);
            }
        }

        // The worker owns the process. Closing stdin gives the bridge a chance
        // to flush its cache and close its watcher on a normal exit.
        private void StopBridge()
        {
            Process child = _proc;
            _proc = null;
            if (child == null) return;
            try
            {
                if (!child.HasExited)
                {
                    child.StandardInput.Close();
                    if (!child.WaitForExit(1200)) child.Kill();
                }
            }
            catch (Exception) { }
            finally { child.Dispose(); }
        }

        public void Dispose()
        {
            _stop.Cancel();
            if (_thread == null || _thread.Join(1700)) _stop.Dispose();
        }
    }
}

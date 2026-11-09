using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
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
                        File.AppendAllText(targets[i], line, new UTF8Encoding(true));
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
            //   2. 否则 %LOCALAPPDATA% 可写         -> 用它（有更新的一份就从便携搬过来）
            //   3. 都不行                            -> 兜底用程序目录
            if (File.Exists(portable) && CanWriteDir(AppDomain.CurrentDomain.BaseDirectory))
                return portable;

            if (CanWriteDir(Dir))
            {
                try
                {
                    if (File.Exists(portable))
                    {
                        bool takePortable = !File.Exists(primary)
                            || File.GetLastWriteTimeUtc(portable) > File.GetLastWriteTimeUtc(primary);
                        if (takePortable) File.Copy(portable, primary, true);
                    }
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
                string probe = Path.Combine(dir, ".writetest");
                File.WriteAllText(probe, "1");
                File.Delete(probe);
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
            try
            {
                if (!File.Exists(FilePath)) return cfg;
                object root = Json.Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                if (root == null) return cfg;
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
            return cfg;
        }

        public void Normalize()
        {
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

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                StringBuilder sb = new StringBuilder();
                sb.Append("{\n");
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
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
                Log.Write("cfg: saved -> " + FilePath);
            }
            catch (Exception)
            {
                // 保存失败不影响运行
            }
        }
    }

    /// <summary>判断 DSH 的 web 进程是否还活着（不依赖端口，端口可能被改）。</summary>
    internal static class DshProcess
    {
        private static bool _cached;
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
                    foreach (System.Management.ManagementBaseObject row in searcher.Get())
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
    internal sealed class PendingItem
    {
        public string Kind = "";
        public string Header = "";
        public string Question = "";
        public int OptionCount;
        public int QuestionCount;
        public bool MultiSelect;
        public bool AllowCustom = true;
        public List<string> Options = new List<string>();
        public string SessionTitle = "";
        public double Since;
    }

    internal sealed class HudState
    {
        public bool Valid;
        public string Error = "";
        public double Ts;
        public bool Online;
        public string Health = "ok";
        public int LogVersion;
        public int Sessions;
        public int Turns;
        public int Jobs;
        public int PendingQuestions;
        public int PendingApprovals;
        public string Notice = "";
        public List<PendingItem> Pending = new List<PendingItem>();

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
                st.Ts = Json.Num(root, "ts", 0);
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

                List<object> items = Json.AsArray(Json.Get(root, "pending"));
                if (items != null)
                {
                    foreach (object raw in items)
                    {
                        PendingItem p = new PendingItem();
                        p.Kind = Json.Str(raw, "kind", "");
                        p.Header = Json.Str(raw, "header", "");
                        p.Question = Json.Str(raw, "question", "");
                        p.OptionCount = (int)Json.Num(raw, "optionCount", 0);
                        p.QuestionCount = (int)Json.Num(raw, "questionCount", 0);
                        p.SessionTitle = Json.Str(raw, "sessionTitle", "");
                        p.Since = Json.Num(raw, "since", 0);
                        p.MultiSelect = Json.Bool(raw, "multiSelect", false);
                        p.AllowCustom = Json.Bool(raw, "allowCustom", true);
                        List<object> opts = Json.AsArray(Json.Get(raw, "optionLabels"));
                        if (opts != null)
                        {
                            foreach (object o in opts)
                            {
                                string s = o as string;
                                if (s != null && s.Length > 0) p.Options.Add(s);
                            }
                        }
                        st.Pending.Add(p);
                    }
                }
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
            PendingItem p = new PendingItem();
            p.Kind = "question";
            p.Header = "写入权限";
            p.Question = "D 盘写入被沙箱拦截。你希望怎么处理？";
            p.OptionCount = 3;
            p.QuestionCount = 1;
            p.SessionTitle = "示例会话";
            p.AllowCustom = true;
            p.Options.Add("我做好后申请一次升级，直接写入 D 盘原目录（推荐）");
            p.Options.Add("全部产出放在当前工作区，我自己拷过去");
            p.Options.Add("先改会话文件策略为完全访问");
            st.Pending.Add(p);
            return st;
        }
    }

    // ------------------------------------------------------------------ bridge
    /// <summary>
    /// 管理 node bridge.js 子进程，并轮询 http://127.0.0.1:port/state。
    /// bridge 退出会自动重启；连续失败会短暂退避，避免打爆 CPU。
    /// </summary>
    internal sealed class BridgeClient : IDisposable
    {
        private Process _proc;
        private int _port;
        private Thread _thread;
        private volatile bool _running;
        private string _script = "";
        private int _dshPort = 3080;
        private int _generation;

        public event Action<HudState> StateArrived;
        public string Status = "未启动";
        public bool Started { get { return _port > 0; } }

        public static string FindNode()
        {
            string[] candidates = new string[]
            {
                "node.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"nodejs\node.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"nodejs\node.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\nodejs\node.exe"),
                @"C:\Program Files\nodejs\node.exe"
            };
            foreach (string c in candidates)
            {
                try
                {
                    if (c == "node.exe") return c;
                    if (File.Exists(c)) return c;
                }
                catch (Exception) { }
            }
            return "node.exe";
        }

        public bool Start(string scriptPath, int dshPort)
        {
            _script = scriptPath;
            _dshPort = dshPort;
            if (!Launch()) return false;
            _running = true;
            _thread = new Thread(PollLoop);
            _thread.IsBackground = true;
            _thread.Name = "bridge-poll";
            _thread.Start();
            return true;
        }

        private bool Launch()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = FindNode();
                Log.Write("bridge: launching " + psi.FileName + " \"" + _script + "\" (dshPort=" + _dshPort + ")");
                psi.Arguments = "\"" + _script + "\" --port 0 --web-port " + _dshPort;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                psi.WorkingDirectory = Path.GetDirectoryName(_script) ?? "";

                _proc = Process.Start(psi);
                if (_proc == null) { Status = "无法启动 node"; return false; }

                string line = _proc.StandardOutput.ReadLine();
                if (line == null)
                {
                    Status = "bridge 无输出（node 是否可用？）";
                    return false;
                }
                object info = Json.Parse(line);
                int port = (int)Json.Num(info, "port", 0);
                if (port <= 0)
                {
                    Status = "bridge 端口解析失败";
                    return false;
                }
                _port = port;
                Status = "已连接 127.0.0.1:" + port;
                Log.Write("bridge: listening on " + port);
                return true;
            }
            catch (Exception ex)
            {
                Status = "启动 bridge 失败: " + ex.Message;
                Log.Write("bridge: launch FAILED " + ex);
                return false;
            }
        }

        private void PollLoop()
        {
            int failures = 0;
            while (_running)
            {
                try
                {
                    string text = Fetch("/state");
                    HudState st = HudState.FromJson(text);
                    if (st.Valid)
                    {
                        if (failures > 0) Log.Write("bridge: recovered after " + failures + " failures");
                        failures = 0;
                        if (StateArrived != null) StateArrived(st);
                    }
                    else
                    {
                        failures++;
                    }
                }
                catch (Exception ex)
                {
                    failures++;
                    if (failures == 1) Log.Write("bridge: poll failed " + ex.Message);
                    if (StateArrived != null) StateArrived(HudState.Offline(ex.Message));
                }

                if (failures >= 8 && _running)
                {
                    // bridge 挂了：重启一个新的
                    failures = 0;
                    Restart();
                }
                Thread.Sleep(700);
            }
        }

        private void Restart()
        {
            try { if (_proc != null && !_proc.HasExited) _proc.Kill(); } catch (Exception) { }
            try { if (_proc != null) _proc.Dispose(); } catch (Exception) { }
            _proc = null;
            Thread.Sleep(500);
            _generation++;
            if (!Launch()) Status = "bridge 重启失败";
        }

        private string Fetch(string path)
        {
            int port = _port;
            if (port <= 0) throw new InvalidOperationException("bridge 未就绪");
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + path);
            req.Proxy = null;
            req.KeepAlive = false;
            req.Timeout = 12000;
            req.ReadWriteTimeout = 15000;
            using (WebResponse resp = req.GetResponse())
            using (Stream stream = resp.GetResponseStream())
            using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        public void Dispose()
        {
            _running = false;
            try { if (_thread != null) _thread.Join(500); } catch (Exception) { }
            try { if (_proc != null && !_proc.HasExited) _proc.Kill(); } catch (Exception) { }
            try { if (_proc != null) _proc.Dispose(); } catch (Exception) { }
            _proc = null;
        }
    }
}

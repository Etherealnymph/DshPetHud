using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DshPetHud
{
    internal static class HudPalette
    {
        public static Color Background(bool dark) { return dark ? Color.FromArgb(13, 20, 36) : Color.FromArgb(241, 245, 252); }
        public static Color Surface(bool dark) { return dark ? Color.FromArgb(24, 39, 62) : Color.White; }
        public static Color Tile(bool dark) { return dark ? Color.FromArgb(35, 56, 86) : Color.FromArgb(231, 240, 255); }
        public static Color Ink(bool dark) { return dark ? Color.FromArgb(237, 244, 255) : Color.FromArgb(20, 39, 68); }
        public static Color Muted(bool dark) { return dark ? Color.FromArgb(181, 201, 232) : Color.FromArgb(72, 93, 125); }
        public static Color Accent(bool dark) { return dark ? Color.FromArgb(139, 201, 255) : Color.FromArgb(32, 86, 168); }
    }

    internal sealed class HudMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly bool _dark;
        public HudMenuRenderer(bool dark) { _dark = dark; RoundedEdges = false; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            e.Graphics.Clear(HudPalette.Surface(_dark));
        }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            using (Brush fill = new SolidBrush(HudPalette.Tile(_dark)))
                e.Graphics.FillRectangle(fill, 2, 1, e.Item.Width - 4, e.Item.Height - 2);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = HudPalette.Ink(_dark);
            base.OnRenderItemText(e);
        }
    }

    internal sealed class SettingsForm : Form
    {
        private readonly HudApp _app;
        private readonly Config _cfg;
        private Config _saved;
        private readonly float _dpi;
        private readonly Panel[] _pages = new Panel[3];
        private readonly Button[] _tabs = new Button[3];
        private readonly Label _summary = new Label(), _feedback = new Label();
        private Label _detect, _bridge;
        private TextBox _folder, _title, _launcher;
        private CheckBox _autorun;
        private Font _body, _bold, _heading;
        private int _active;
        private bool _closing;
        private readonly ToolTip _tip = new ToolTip();
        private readonly PictureBox _logo = new PictureBox();

        private int Px(float value) { return (int)Math.Round(value * _dpi); }

        public SettingsForm(HudApp app, Config config, float dpi)
        {
            _app = app;
            _cfg = config;
            _saved = config.Copy();
            _dpi = dpi;
            BackColor = HudPalette.Background(_cfg.Dark);
            ForeColor = HudPalette.Ink(_cfg.Dark);
            Text = "DshPetHud · 设置";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            MinimumSize = new Size(Px(500), Px(474));
            Size work = Screen.FromPoint(Cursor.Position).WorkingArea.Size;
            int[] widths = { 540, 620, 740 }, heights = { 556, 660, 736 };
            ClientSize = new Size(Math.Min(Px(widths[config.WindowSize]), work.Width - Px(32)),
                Math.Min(Px(heights[config.WindowSize]), work.Height - Px(72)));
            SuspendLayout();
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int pad = Px(22);
            string iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icon.ico");
            try
            {
                using (Icon large = new Icon(iconPath, new Size(128, 128))) _logo.Image = large.ToBitmap();
            }
            catch (Exception) { _logo.Image = Icon.ToBitmap(); }
            _logo.SizeMode = PictureBoxSizeMode.Zoom;
            Add(this, _logo, pad, Px(17), Px(44), Px(44));
            Label title = Caption(this, "DshPetHud", Px(78), Px(12), w - Px(319), Px(30), "heading");
            var author = ActionButton(this, "作者  Etherealnymph  ↗", w - Px(225), Px(10), Px(203), Px(33), delegate
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                        "https://etherealnymph.github.io/web-projects/index.html") { UseShellExecute = true });
                }
                catch (System.ComponentModel.Win32Exception) { _feedback.Text = "请先设置默认浏览器"; }
                catch (InvalidOperationException) { _feedback.Text = "无法打开浏览器"; }
            });
            author.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            title.Anchor |= AnchorStyles.Right;
            _summary.Tag = "muted";
            _summary.TextAlign = ContentAlignment.MiddleLeft;
            _summary.AutoEllipsis = true;
            Add(this, _summary, Px(79), Px(43), w - Px(112), Px(24));
            _summary.Anchor |= AnchorStyles.Right;
            string[] captions = { "连接", "位置", "外观" };
            for (int i = 0; i < _pages.Length; i++)
            {
                int index = i;
                _tabs[i] = ActionButton(this, captions[i], pad + Px(i * 105), Px(81), Px(99), Px(36),
                    delegate { SelectPage(index); });
                Panel page = new Panel { AutoScroll = true, AccessibleName = captions[i], Tag = "surface" };
                Add(this, page, pad, Px(128), w - 2 * pad, h - Px(208));
                page.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom;
                _pages[i] = page;
            }
            var updates = ActionButton(this, "检查更新", w - Px(134), Px(81), Px(112), Px(36),
                delegate { UpdateLauncher.Open("DshPetHud"); });
            updates.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            updates.Name = "CheckForUpdates";
            BuildConnection(_pages[0]);
            BuildPosition(_pages[1]);
            BuildAppearance(_pages[2]);
            int footer = h - Px(60);
            var test = ActionButton(this, "测试气泡", pad, footer, Px(98), Px(39),
                delegate { if (_app != null) _app.ShowDemo(); });
            test.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            _feedback.Tag = "muted";
            _feedback.TextAlign = ContentAlignment.MiddleLeft;
            _feedback.AutoEllipsis = true;
            Add(this, _feedback, Px(130), footer, w - Px(392), Px(39));
            _feedback.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
            var cancel = ActionButton(this, "关闭", w - Px(242), footer, Px(88), Px(39), Close);
            cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            CancelButton = cancel;
            var save = ActionButton(this, "保存并应用", w - Px(142), footer, Px(120), Px(39), SaveAndApply);
            save.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            save.Tag = "primary";
            AcceptButton = save;
            SelectPage(0);
            UpdateStatus();
            RefreshAppearance();
            ResumeLayout(true);
        }

        private static void Add(Control parent, Control c, int left, int top, int width, int height)
        {
            c.SetBounds(left, top, width, height);
            parent.Controls.Add(c);
        }

        private Label Caption(Control parent, string text, int x, int y, int width, int height, string role)
        {
            var label = new Label { Text = text, Tag = role, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            Add(parent, label, x, y, width, height);
            label.Anchor |= AnchorStyles.Right;
            return label;
        }

        private Button ActionButton(Control parent, string text, int x, int y, int w, int h, Action click)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Tag = "button" };
            b.FlatAppearance.BorderSize = 0;
            Add(parent, b, x, y, w, h);
            b.Click += delegate { click(); };
            return b;
        }

        private Label Line(Panel p, string text, int y, string role)
        {
            return Caption(p, text, Px(20), Px(y), p.ClientSize.Width - Px(56), Px(28), role);
        }

        private TextBox Field(Panel p, string title, string value, int y, bool browse)
        {
            Line(p, title, y, "bold");
            var edit = new TextBox { Text = value, BorderStyle = BorderStyle.FixedSingle, AccessibleName = title };
            Add(p, edit, Px(20), Px(y + 32), p.ClientSize.Width - Px(browse ? 145 : 56), Px(30));
            edit.Anchor |= AnchorStyles.Right;
            edit.TextChanged += delegate { Changed(); };
            if (browse)
            {
                var open = ActionButton(p, "浏览…", p.ClientSize.Width - Px(116), Px(y + 28), Px(80), Px(32), delegate
                {
                    using (var picker = new FolderBrowserDialog { Description = "选择桌宠程序所在的文件夹", ShowNewFolderButton = false })
                    {
                        if (Directory.Exists(edit.Text)) picker.SelectedPath = edit.Text;
                        if (picker.ShowDialog(this) == DialogResult.OK) edit.Text = picker.SelectedPath;
                    }
                });
                open.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            }
            return edit;
        }

        private CheckBox Check(Panel p, string text, bool value, int x, int y, Action<bool> change)
        {
            var check = new CheckBox { Text = text, Checked = value, AutoSize = true };
            Add(p, check, Px(x), Px(y), Px(190), Px(30));
            check.CheckedChanged += delegate { change(check.Checked); Changed(); };
            return check;
        }

        private void BuildConnection(Panel p)
        {
            _folder = Field(p, "桌宠程序所在文件夹", _cfg.PetFolder, 14, true);
            _title = Field(p, "窗口标题关键词（可选）", _cfg.TitleHint, 90, false);
            _launcher = Field(p, "DSH 启动脚本路径（可选）", _cfg.DshLauncher, 166, false);
            ActionButton(p, "重新检测", Px(20), Px(248), Px(108), Px(36), delegate
            {
                if (_app == null) return;
                _cfg.PetFolder = CleanPath(_folder.Text);
                _cfg.TitleHint = _title.Text.Trim();
                _app.Redetect();
                UpdateStatus();
            });
            _detect = Caption(p, "", Px(142), Px(249), p.ClientSize.Width - Px(178), Px(34), "muted");
            Line(p, "数据连接", 302, "bold");
            _bridge = Line(p, "", 332, "muted");
            _autorun = Check(p, "登录 Windows 时启动", _cfg.AutoStart, 20, 383, delegate { });
            p.AutoScrollMinSize = new Size(0, Px(431));
        }

        private void Slider(Panel p, string title, int y, int min, int max, int initial, string unit, Action<int> change)
        {
            var label = Caption(p, title, Px(20), Px(y), Px(94), Px(32), "normal");
            label.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            var value = Caption(p, "", p.ClientSize.Width - Px(135), Px(y), Px(98), Px(32), "accent");
            value.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            value.TextAlign = ContentAlignment.MiddleRight;
            var track = new TrackBar { AutoSize = false, Minimum = min, Maximum = max,
                Value = Math.Max(min, Math.Min(max, initial)), TickStyle = TickStyle.None, AccessibleName = title };
            Add(p, track, Px(104), Px(y + 4), p.ClientSize.Width - Px(234), Px(28));
            track.Anchor |= AnchorStyles.Right;
            value.Text = track.Value + unit;
            track.ValueChanged += delegate
            {
                value.Text = track.Value + unit;
                change(track.Value);
                Changed();
                if (_app != null) _app.ApplyConfigLive();
            };
        }

        private void BuildPosition(Panel p)
        {
            Line(p, "气泡位置", 12, "bold");
            Check(p, "放在桌宠下方", _cfg.Below, 20, 50, v => { _cfg.Below = v; Preview(); });
            Check(p, "空闲时收起", _cfg.HideWhenIdle, 207, 50, v => { _cfg.HideWhenIdle = v; Preview(); });
            Slider(p, "垂直锚点", 84, 10, 99, (int)Math.Round(_cfg.AnchorY * 100), "%", v => _cfg.AnchorY = v / 100.0);
            Slider(p, "左右偏移", 122, -400, 400, _cfg.OffsetX, " px", v => _cfg.OffsetX = v);
            Slider(p, "上下偏移", 160, -400, 400, _cfg.OffsetY, " px", v => _cfg.OffsetY = v);
            Slider(p, "整体缩放", 198, 60, 200, (int)Math.Round(_cfg.Scale * 100), "%", v => _cfg.Scale = v / 100.0);
            Line(p, "快捷按钮", 249, "bold");
            Check(p, "显示按钮", _cfg.ShowButton, 20, 286, v => { _cfg.ShowButton = v; Preview(); });
            Check(p, "放在桌宠右侧", _cfg.ButtonRight, 207, 286, v => { _cfg.ButtonRight = v; Preview(); });
            Slider(p, "垂直锚点", 318, 0, 100, (int)Math.Round(_cfg.ButtonAnchorY * 100), "%", v => _cfg.ButtonAnchorY = v / 100.0);
            Slider(p, "左右偏移", 356, -400, 400, _cfg.ButtonOffsetX, " px", v => _cfg.ButtonOffsetX = v);
            Slider(p, "按钮缩放", 394, 40, 200, (int)Math.Round(_cfg.ButtonScale * 100), "%", v => _cfg.ButtonScale = v / 100.0);
            p.AutoScrollMinSize = new Size(0, Px(444));
        }

        private void Choice(Panel p, string heading, int y, string[] labels, int selected, Action<int> change)
        {
            Line(p, heading, y, "bold");
            Button[] group = new Button[3];
            for (int i = 0; i < 3; i++)
            {
                int index = i;
                Button button = ActionButton(p, labels[i], Px(20 + i * 132), Px(y + 40), Px(124), Px(42), delegate
                {
                    for (int j = 0; j < group.Length; j++) group[j].Tag = j == index ? "primary" : "button";
                    change(index);
                    Changed();
                    _cfg.RefreshTheme();
                    if (_app != null) _app.RefreshAppearance();
                    else RefreshAppearance();
                });
                button.Tag = selected == i ? "primary" : "button";
                button.AccessibleName = heading + "，" + labels[i];
                group[i] = button;
            }
        }

        private void BuildAppearance(Panel p)
        {
            string[] modes = { "system", "light", "dark" };
            Choice(p, "主题", 18, new[] { "跟随系统", "日间", "夜间" },
                Array.IndexOf(modes, _cfg.Theme), v => _cfg.Theme = modes[v]);
            Choice(p, "字体大小", 138, new[] { "小 · 12", "标准 · 14", "大 · 16" },
                (_cfg.TextSize - 12) / 2, v => _cfg.TextSize = 12 + v * 2);
            Choice(p, "默认窗口大小", 258, new[] { "紧凑", "标准", "宽屏" },
                _cfg.WindowSize, v => _cfg.WindowSize = v);
            Line(p, "窗口大小将在下次打开设置时生效。", 358, "muted");
            var assembly = typeof(SettingsForm).Assembly;
            string version = assembly.GetName().Version.ToString(3);
            string date = "待确认";
            foreach (System.Reflection.AssemblyMetadataAttribute field in assembly.GetCustomAttributes(
                    typeof(System.Reflection.AssemblyMetadataAttribute), false))
                if (field.Key == "Released-" + version) date = field.Value;
            Line(p, "版本号  " + version + "     更新日期  " + date, 396, "muted");
            p.AutoScrollMinSize = new Size(0, Px(448));
        }

        private void Preview() { if (_app != null) _app.ApplyConfigLive(); }
        private void Changed() { _feedback.Text = "尚未保存"; }
        private static string CleanPath(string path) { return path.Trim().Trim('"'); }

        private void SelectPage(int index)
        {
            _active = index;
            for (int i = 0; i < _pages.Length; i++)
            {
                _pages[i].Visible = i == index;
                _tabs[i].Tag = i == index ? "primary" : "button";
                if (_body != null) Style(_tabs[i]);
            }
            UpdateStatus();
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr handle, int key, ref int value, int size);

        private void StyleTitleBar()
        {
            if (!IsHandleCreated) return;
            int dark = _cfg.Dark ? 1 : 0;
            try { DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)); }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            StyleTitleBar();
        }

        public void RefreshAppearance()
        {
            if (_closing || IsDisposed) return;
            StyleTitleBar();
            SuspendLayout();
            Font old = _body, oldBold = _bold, oldHeading = _heading;
            float px = _cfg.TextSize * _dpi;
            _body = new Font("Microsoft YaHei UI", px, FontStyle.Regular, GraphicsUnit.Pixel);
            _bold = new Font("Microsoft YaHei UI", px, FontStyle.Bold, GraphicsUnit.Pixel);
            _heading = new Font("Microsoft YaHei UI", px + Px(6), FontStyle.Bold, GraphicsUnit.Pixel);
            BackColor = HudPalette.Background(_cfg.Dark);
            ForeColor = HudPalette.Ink(_cfg.Dark);
            foreach (Control c in Controls) Style(c);
            if (old != null) { old.Dispose(); oldBold.Dispose(); oldHeading.Dispose(); }
            ResumeLayout(true);
            Invalidate(true);
        }

        private void Style(Control c)
        {
            string role = c.Tag as string;
            bool dark = _cfg.Dark;
            c.Font = role == "heading" ? _heading : role == "bold" || role == "primary" ? _bold : _body;
            c.ForeColor = role == "muted" ? HudPalette.Muted(dark) : role == "accent"
                ? HudPalette.Accent(dark) : HudPalette.Ink(dark);
            c.BackColor = role == "surface" ? HudPalette.Surface(dark) : c.Parent.BackColor;
            if (c is TextBox) c.BackColor = HudPalette.Background(dark);
            if (c is Button)
            {
                bool primary = role == "primary";
                var b = (Button)c;
                b.BackColor = primary ? HudPalette.Accent(dark) : HudPalette.Tile(dark);
                b.ForeColor = primary ? HudPalette.Surface(dark) : HudPalette.Ink(dark);
                b.FlatAppearance.MouseOverBackColor = primary
                    ? (dark ? Color.FromArgb(181, 224, 255) : Color.FromArgb(34, 107, 196))
                    : dark ? Color.FromArgb(49, 77, 110) : Color.FromArgb(211, 227, 253);
                b.FlatAppearance.MouseDownBackColor = b.FlatAppearance.MouseOverBackColor;
            }
            foreach (Control child in c.Controls) Style(child);
        }

        private void SaveAndApply()
        {
            if (_app == null) return;
            _cfg.PetFolder = CleanPath(_folder.Text);
            _cfg.DshLauncher = CleanPath(_launcher.Text);
            _cfg.TitleHint = _title.Text.Trim();
            _cfg.AutoStart = _autorun.Checked;
            _cfg.Normalize();
            if (!_cfg.Save()) { _feedback.Text = "无法写入配置"; return; }
            if (_saved.AutoStart != _cfg.AutoStart && !_app.ApplyAutoStart())
            {
                _cfg.AutoStart = _saved.AutoStart;
                _autorun.Checked = _cfg.AutoStart;
                _cfg.Save();
                _feedback.Text = "启动项未更新";
            }
            else _feedback.Text = "已保存";
            _saved = _cfg.Copy();
            _app.Redetect();
            UpdateStatus();
        }

        private void UpdateLine(Label label, string value)
        {
            if (label.Text == value) return;
            label.Text = value;
            _tip.SetToolTip(label, value);
        }

        public void UpdateStatus()
        {
            if (IsDisposed || _closing) return;
            HudState st = _app == null ? null : _app.LastState;
            UpdateLine(_summary, st == null || !st.Valid ? "正在等待 DSH 连接" :
                string.Format("对话 {0}    进行中 {1}    待处理 {2}", st.Sessions, st.Running, st.PendingTotal));
            if (_active != 0) return;
            UpdateLine(_detect, _app == null ? "尚未选择桌宠" : _app.DescribePetWindow());
            UpdateLine(_bridge, _app == null ? "等待本地数据" : _app.DescribeBridge());
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _closing = true;
            if (_app != null && !_app.Closing)
            {
                _app.Cfg = _saved;
                _app.RefreshAppearance();
                _app.Redetect();
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _tip.Dispose();
                if (_logo.Image != null) { _logo.Image.Dispose(); _logo.Image = null; }
                if (_body != null) { _body.Dispose(); _bold.Dispose(); _heading.Dispose(); _body = null; }
            }
            base.Dispose(disposing);
        }
    }
}

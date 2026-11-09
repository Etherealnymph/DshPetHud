using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DshPetHud
{
    /// <summary>设置窗口：选桌宠目录、校准气泡位置、看数据源状态。</summary>
    internal sealed class SettingsForm : Form
    {
        private readonly HudApp _app;
        private readonly Config _cfg;
        private readonly float _k;

        private TextBox _txtFolder;
        private TextBox _txtTitleHint;
        private Label _lblDetect;
        private Label _lblBridge;
        private Label _lblPreview;
        private TrackBar _tbAnchorY;
        private TrackBar _tbOffsetX;
        private TrackBar _tbOffsetY;
        private TrackBar _tbScale;
        private Label _valAnchorY;
        private Label _valOffsetX;
        private Label _valOffsetY;
        private Label _valScale;
        private CheckBox _chkHideIdle;
        private CheckBox _chkBelow;
        private CheckBox _chkBtnRight;
        private TrackBar _tbBtnY;
        private TrackBar _tbBtnX;
        private TrackBar _tbBtnScale;
        private Label _valBtnY;
        private Label _valBtnX;
        private Label _valBtnScale;
        private CheckBox _chkAutoStart;

        private Font _fontNormal;
        private Font _fontBold;
        private Font _fontSmall;
        private bool _loading;   // 同步配置期间屏蔽控件事件回写

        public SettingsForm(HudApp app, Config cfg, float dpiScale)
        {
            _app = app;
            _cfg = cfg;
            _k = dpiScale;

            _fontNormal = new Font("Microsoft YaHei UI", 12.5f * _k, GraphicsUnit.Pixel);
            _fontBold = new Font("Microsoft YaHei UI", 13.5f * _k, FontStyle.Bold, GraphicsUnit.Pixel);
            _fontSmall = new Font("Microsoft YaHei UI", 11f * _k, GraphicsUnit.Pixel);

            Text = "DSH 桌宠气泡 · 设置";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            Font = _fontNormal;
            BackColor = Color.FromArgb(246, 247, 251);
            ClientSize = new Size(I(560), I(618));

            BuildUi();
            SyncFromConfig();
        }

        private int I(float v) { return (int)Math.Round(v * _k); }

        private void Place(Control c, float x, float y, float w, float h)
        {
            c.Location = new Point(I(x), I(y));
            c.Size = new Size(I(w), I(h));
            c.Font = _fontNormal;
        }

        private Label Section(string text, float x, float y)
        {
            Label l = new Label();
            l.Text = text;
            l.ForeColor = Color.FromArgb(90, 100, 125);
            l.Font = _fontBold;
            Place(l, x, y, 300, 20);
            Controls.Add(l);
            return l;
        }

        private void BuildUi()
        {
            float pad = 16;
            float y = 12;

            Label title = new Label();
            title.Text = "把 DSH 的对话状态挂到桌宠脑门上";
            title.Font = new Font("Microsoft YaHei UI", 16f * _k, FontStyle.Bold, GraphicsUnit.Pixel);
            title.ForeColor = Color.FromArgb(28, 34, 52);
            Place(title, pad, y, 520, 26);
            Controls.Add(title);
            y += 34;

            // ---- 桌宠文件夹
            Section("① 桌宠文件夹", pad, y);
            y += 22;

            _txtFolder = new TextBox();
            Place(_txtFolder, pad, y, 410, 26);
            Controls.Add(_txtFolder);

            Button btnBrowse = new Button();
            btnBrowse.Text = "浏览…";
            Place(btnBrowse, 434, y, 106, 26);
            btnBrowse.Click += delegate { BrowseFolder(); };
            Controls.Add(btnBrowse);
            y += 32;

            Button btnDetect = new Button();
            btnDetect.Text = "重新检测窗口";
            Place(btnDetect, pad, y, 120, 26);
            btnDetect.Click += delegate { _app.Redetect(); UpdateStatus(); };
            Controls.Add(btnDetect);

            _lblDetect = new Label();
            _lblDetect.ForeColor = Color.FromArgb(90, 100, 125);
            _lblDetect.Font = _fontSmall;
            _lblDetect.AutoEllipsis = true;
            Place(_lblDetect, 146, y + 2, 394, 22);
            Controls.Add(_lblDetect);
            y += 30;

            Label hint = new Label();
            hint.Text = "可选：窗口标题包含（目录检测不到时兜底，例如填 大肥鱼）";
            hint.ForeColor = Color.FromArgb(120, 128, 148);
            hint.Font = _fontSmall;
            Place(hint, pad, y, 500, 18);
            Controls.Add(hint);
            y += 20;

            _txtTitleHint = new TextBox();
            Place(_txtTitleHint, pad, y, 300, 26);
            Controls.Add(_txtTitleHint);
            y += 34;

            // ---- 位置校准
            Section("② 气泡位置（尾巴尖的位置）", pad, y);
            _chkBelow = new CheckBox();
            _chkBelow.Text = "放在脚下（尾巴朝上）";
            _chkBelow.Font = _fontSmall;
            Place(_chkBelow, 300, y - 3, 240, 22);
            _chkBelow.CheckedChanged += delegate { OnSliderChanged(); };
            Controls.Add(_chkBelow);
            y += 24;

            _tbAnchorY = MakeTrack(pad, y, 300, 10, 95, 63);
            _valAnchorY = MakeValue(pad + 310, y);
            _tbAnchorY.Scroll += delegate { OnSliderChanged(); };
            y += 30;

            _tbOffsetX = MakeTrack(pad, y, 300, -100, 100, 0);
            _valOffsetX = MakeValue(pad + 310, y);
            _tbOffsetX.Scroll += delegate { OnSliderChanged(); };
            y += 30;

            _tbOffsetY = MakeTrack(pad, y, 300, -80, 80, 0);
            _valOffsetY = MakeValue(pad + 310, y);
            _tbOffsetY.Scroll += delegate { OnSliderChanged(); };
            y += 30;

            _tbScale = MakeTrack(pad, y, 300, 70, 170, 100);
            _valScale = MakeValue(pad + 310, y);
            _tbScale.Scroll += delegate { OnSliderChanged(); };
            y += 32;

            _chkHideIdle = new CheckBox();
            _chkHideIdle.Text = "空闲时收起气泡（有待回答/进行中时自动出现）";
            _chkHideIdle.Font = _fontSmall;
            Place(_chkHideIdle, pad, y, 380, 22);
            _chkHideIdle.CheckedChanged += delegate { OnSliderChanged(); };
            Controls.Add(_chkHideIdle);

            _chkAutoStart = new CheckBox();
            _chkAutoStart.Text = "开机自启";
            _chkAutoStart.Font = _fontSmall;
            Place(_chkAutoStart, 400, y, 130, 22);
            _chkAutoStart.CheckedChanged += delegate { OnSliderChanged(); };
            Controls.Add(_chkAutoStart);
            y += 32;

            // ---- 启动按钮位置
            Section("③ 启动按钮（桌宠旁边的小圆钮）", pad, y);
            y += 24;

            _tbBtnY = MakeTrack(pad, y, 300, 0, 100, 62);
            _valBtnY = MakeValue(pad + 310, y);
            _tbBtnY.Scroll += delegate { OnSliderChanged(); };
            y += 30;

            _tbBtnX = MakeTrack(pad, y, 300, -120, 120, 0);
            _valBtnX = MakeValue(pad + 310, y);
            _tbBtnX.Scroll += delegate { OnSliderChanged(); };
            y += 30;

            _tbBtnScale = MakeTrack(pad, y, 300, 60, 160, 100);
            _valBtnScale = MakeValue(pad + 310, y);
            _tbBtnScale.Scroll += delegate { OnSliderChanged(); };
            y += 30;

            _chkBtnRight = new CheckBox();
            _chkBtnRight.Text = "放在桌宠右边（默认在左边）";
            _chkBtnRight.Font = _fontSmall;
            Place(_chkBtnRight, pad, y, 380, 22);
            _chkBtnRight.CheckedChanged += delegate { OnSliderChanged(); };
            Controls.Add(_chkBtnRight);
            y += 32;

            // ---- 状态
            Section("④ 数据源", pad, y);
            y += 22;

            _lblBridge = new Label();
            _lblBridge.ForeColor = Color.FromArgb(90, 100, 125);
            _lblBridge.Font = _fontSmall;
            Place(_lblBridge, pad, y, 520, 20);
            Controls.Add(_lblBridge);
            y += 22;

            _lblPreview = new Label();
            _lblPreview.ForeColor = Color.FromArgb(90, 100, 125);
            _lblPreview.Font = _fontSmall;
            Place(_lblPreview, pad, y, 520, 20);
            Controls.Add(_lblPreview);
            y += 26;

            Button btnTest = new Button();
            btnTest.Text = "测试气泡";
            Place(btnTest, pad, y, 100, 26);
            btnTest.Click += delegate { _app.ShowDemo(); };
            Controls.Add(btnTest);

            Button btnSave = new Button();
            btnSave.Text = "保存并应用";
            Place(btnSave, 300, y, 116, 26);
            btnSave.Click += delegate { SaveAndApply(); };
            Controls.Add(btnSave);

            Button btnClose = new Button();
            btnClose.Text = "关闭";
            Place(btnClose, 424, y, 116, 26);
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnClose);
        }

        private TrackBar MakeTrack(float x, float y, float w, int min, int max, int value)
        {
            TrackBar tb = new TrackBar();
            tb.Minimum = min;
            tb.Maximum = max;
            tb.Value = value;
            tb.TickStyle = TickStyle.None;
            tb.AutoSize = false;
            tb.SmallChange = 1;
            tb.LargeChange = 5;
            Place(tb, x, y, w, 24);
            Controls.Add(tb);
            return tb;
        }

        private Label MakeValue(float x, float y)
        {
            Label l = new Label();
            l.ForeColor = Color.FromArgb(60, 70, 95);
            l.Font = _fontSmall;
            Place(l, x, y, 120, 20);
            Controls.Add(l);
            return l;
        }

        private void BrowseFolder()
        {
            FolderBrowserDialog dlg = new FolderBrowserDialog();
            dlg.Description = "选择桌面宠物所在的文件夹（例如 D:\\Project\\MicroAPP\\Deepseek-Pet）";
            dlg.ShowNewFolderButton = false;
            string cur = _txtFolder.Text.Trim();
            if (cur.Length > 0 && Directory.Exists(cur)) dlg.SelectedPath = cur;
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _txtFolder.Text = dlg.SelectedPath;
                SaveAndApply();
            }
        }

        private void SyncFromConfig()
        {
            _loading = true;
            try
            {
            _txtFolder.Text = _cfg.PetFolder;
            _txtTitleHint.Text = _cfg.TitleHint;
            _tbAnchorY.Value = Clamp((int)Math.Round(_cfg.AnchorY * 100), _tbAnchorY.Minimum, _tbAnchorY.Maximum);
            _tbOffsetX.Value = Clamp(_cfg.OffsetX, _tbOffsetX.Minimum, _tbOffsetX.Maximum);
            _tbOffsetY.Value = Clamp(_cfg.OffsetY, _tbOffsetY.Minimum, _tbOffsetY.Maximum);
            _tbScale.Value = Clamp((int)Math.Round(_cfg.Scale * 100), _tbScale.Minimum, _tbScale.Maximum);
            _chkHideIdle.Checked = _cfg.HideWhenIdle;
            _chkBelow.Checked = _cfg.Below;
            _tbBtnY.Value = Clamp((int)Math.Round(_cfg.ButtonAnchorY * 100), _tbBtnY.Minimum, _tbBtnY.Maximum);
            _tbBtnX.Value = Clamp(_cfg.ButtonOffsetX, _tbBtnX.Minimum, _tbBtnX.Maximum);
            _tbBtnScale.Value = Clamp((int)Math.Round(_cfg.ButtonScale * 100), _tbBtnScale.Minimum, _tbBtnScale.Maximum);
            _chkBtnRight.Checked = _cfg.ButtonRight;
            _chkAutoStart.Checked = _cfg.AutoStart;
                UpdateValueLabels();
                UpdateStatus();
            }
            finally
            {
                _loading = false;
            }
        }

        private static int Clamp(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }

        private void OnSliderChanged()
        {
            if (_loading) return;
            _cfg.AnchorY = _tbAnchorY.Value / 100.0;
            _cfg.OffsetX = _tbOffsetX.Value;
            _cfg.OffsetY = _tbOffsetY.Value;
            _cfg.Scale = _tbScale.Value / 100.0;
            _cfg.HideWhenIdle = _chkHideIdle.Checked;
            _cfg.Below = _chkBelow.Checked;
            _cfg.ButtonAnchorY = _tbBtnY.Value / 100.0;
            _cfg.ButtonOffsetX = _tbBtnX.Value;
            _cfg.ButtonScale = _tbBtnScale.Value / 100.0;
            _cfg.ButtonRight = _chkBtnRight.Checked;
            _cfg.AutoStart = _chkAutoStart.Checked;
            _cfg.Normalize();
            UpdateValueLabels();
            _app.ApplyConfigLive();
        }

        private void UpdateValueLabels()
        {
            _valAnchorY.Text = "垂直 " + (_cfg.AnchorY * 100).ToString("0") + "%";
            _valOffsetX.Text = "左右 " + (_cfg.OffsetX > 0 ? "+" : "") + _cfg.OffsetX + " px";
            _valOffsetY.Text = "上下 " + (_cfg.OffsetY > 0 ? "+" : "") + _cfg.OffsetY + " px";
            _valScale.Text = "大小 " + (_cfg.Scale * 100).ToString("0") + "%";
            if (_valBtnY != null)
            {
                _valBtnY.Text = "上下 " + (_cfg.ButtonAnchorY * 100).ToString("0") + "%";
                _valBtnX.Text = "左右 " + (_cfg.ButtonOffsetX > 0 ? "+" : "") + _cfg.ButtonOffsetX + " px";
                _valBtnScale.Text = "大小 " + (_cfg.ButtonScale * 100).ToString("0") + "%";
            }
        }

        private void SaveAndApply()
        {
            _cfg.PetFolder = _txtFolder.Text.Trim().Trim('"');
            _cfg.TitleHint = _txtTitleHint.Text.Trim();
            OnSliderChanged();
            _cfg.Save();
            _app.ApplyAutoStart();
            _app.Redetect();
            UpdateStatus();
        }

        public void UpdateStatus()
        {
            if (IsDisposed) return;
            _lblDetect.Text = _app.DescribePetWindow();
            _lblBridge.Text = _app.DescribeBridge();

            HudState st = _app.LastState;
            if (st == null || !st.Valid)
                _lblPreview.Text = "尚无数据（启动 DSH 并对话后自动出现）";
            else
                _lblPreview.Text = string.Format("对话 {0} · 进行中 {1} · 待你处理 {2}（提问 {3} / 审批 {4}）",
                    st.Sessions, st.Running, st.PendingTotal, st.PendingQuestions, st.PendingApprovals);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _cfg.Save();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_fontNormal != null) _fontNormal.Dispose();
                if (_fontBold != null) _fontBold.Dispose();
                if (_fontSmall != null) _fontSmall.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

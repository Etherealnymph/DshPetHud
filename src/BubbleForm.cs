using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace DshPetHud
{
    /// <summary>
    /// 桌宠“脑门”上的对话气泡：per-pixel 透明、置顶、默认鼠标穿透。
    /// 有待回答时展开：显示具体问题、选项、填空框，并临时变成可点击（点一下跳到 DSH 去回答）。
    /// </summary>
    internal sealed class BubbleForm : Form
    {
        private sealed class Row
        {
            public int Kind;          // 0=指标 5=操作
            public string Label = "";
            public string Value = "";
            public int Index;
            public Color Dot = Color.White;
            public float Height;
            public float GapBefore;
        }

        private Config _cfg;
        private HudState _state;
        private HudState _demo;
        private int _demoUntil;

        private IntPtr _petHwnd = IntPtr.Zero;
        private Native.RECT _petRect;
        private bool _hasPet;
        private int _dpi = 96;

        private float _opacity;
        private float _targetOpacity;
        private float _pulse;
        private int _flashUntil;
        private bool _flashing;
        private bool _dirty = true, _moved = true;
        private int _lastW = -1, _lastH, _lastX, _lastY;
        private bool _loggedPaint;
        private bool _interactive;
        private bool _hover;

        private Font _fLabel, _fNumber, _fPending;
        private float _fontsForScale = -1f;

        public event Action OpenDshRequested;

        public BubbleForm(Config cfg)
        {
            _cfg = cfg;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Magenta;
            Text = "DshPetHud";
            SetStyle(ControlStyles.Opaque, true);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        // ------------------------------------------------------------ public API
        public void ApplyConfig(Config cfg)
        {
            _cfg = cfg;
            _dirty = _moved = true;
        }

        private static bool Approval(HudState state)
        {
            return state.ApprovalFirst;
        }

        public void SetState(HudState st)
        {
            if (st == null) return;
            HudState before = _state;
            if (ReferenceEquals(before, st)) return;
            _state = st;
            if (before == null || before.Valid != st.Valid || before.Online != st.Online ||
                before.Sessions != st.Sessions || before.Running != st.Running ||
                before.PendingTotal != st.PendingTotal || before.Notice != st.Notice ||
                Approval(before) != Approval(st))
                _dirty = true;
            if ((before == null || before.PendingTotal == 0) && st.PendingTotal > 0)
                Flash();
        }

        private void Flash()
        {
            _flashUntil = unchecked(Environment.TickCount + 2400);
            _flashing = true;
            _dirty = true;
        }

        public void SetDemo(HudState demo, int milliseconds)
        {
            _demo = demo;
            _demoUntil = unchecked(Environment.TickCount + milliseconds);
            Flash();
        }

        public void SetPetWindow(IntPtr hwnd, Native.RECT rect, bool found)
        {
            if (hwnd == _petHwnd && found == _hasPet && rect.Left == _petRect.Left
                && rect.Top == _petRect.Top && rect.Right == _petRect.Right
                && rect.Bottom == _petRect.Bottom && !_dirty) return;
            _moved = true;
            _petHwnd = hwnd;
            _petRect = rect;
            _hasPet = found;
            if (found)
            {
                uint dpi = Native.GetDpiForWindow(hwnd);
                if (dpi >= 72 && dpi <= 480 && dpi != _dpi) { _dpi = (int)dpi; _dirty = true; }
            }
        }

        public void SetVisibleTarget(bool visible)
        {
            _targetOpacity = visible ? 1f : 0f;
        }

        public HudState EffectiveState()
        {
            if (_demo != null)
            {
                if (unchecked(_demoUntil - Environment.TickCount) > 0) return _demo;
                _demo = null;
                _dirty = true;
            }
            return _state;
        }

        /// <summary>桌宠会周期性把自己顶到最前，所以外部要高频调用这个把气泡压回去。</summary>
        public void RaiseZOrder()
        {
            if (!IsHandleCreated || !_hasPet || IsDisposed) return;
            try
            {
                Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            catch (Exception) { }
        }

        private float SFactor
        {
            get { return (float)(_cfg.Scale * (_dpi / 96.0) * _cfg.TextSize / 14.0); }
        }

        // ------------------------------------------------------------ interaction
        private void SetInteractive(bool on)
        {
            if (_interactive == on || !IsHandleCreated) return;
            _interactive = on;
            try
            {
                int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
                if (on) ex &= ~Native.WS_EX_TRANSPARENT;
                else ex |= Native.WS_EX_TRANSPARENT;
                Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex);
                Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_FRAMECHANGED);
            }
            catch (Exception) { }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_LBUTTONUP = 0x0202;
            const int WM_MOUSEMOVE = 0x0200;
            const int WM_MOUSELEAVE = 0x02A3;
            if (m.Msg == WM_LBUTTONUP)
            {
                // 异步执行：消息处理里直接调 SetForegroundWindow/AttachThreadInput
                // 可能和发消息的线程互相卡住（真正的鼠标点击不会，但稳妥起见还是异步）。
                if (OpenDshRequested != null)
                {
                    Action handler = OpenDshRequested;
                    BeginInvoke(handler);
                }
                return;
            }
            if (m.Msg == WM_MOUSEMOVE)
            {
                if (!_hover)
                {
                    _hover = true;
                    _dirty = true;
                }
            }
            else if (m.Msg == WM_MOUSELEAVE)
            {
                if (_hover)
                {
                    _hover = false;
                    _dirty = true;
                }
            }
            base.WndProc(ref m);
        }

        // ------------------------------------------------------------ painting
        public void Repaint()
        {
            if (IsDisposed || !IsHandleCreated) return;
            HudState st = EffectiveState();
            bool hasData = st != null && st.Valid;
            float target = _hasPet ? _targetOpacity : 0f;
            if (!hasData) target *= 0.45f;
            if (_cfg.HideWhenIdle && hasData && st.PendingTotal == 0 && st.Running == 0
                && _demo == null && String.IsNullOrEmpty(st.Notice)) target = 0f;
            if (_opacity != target)
            {
                _opacity += (target - _opacity) * 0.35f;
                if (!_hasPet || Math.Abs(target - _opacity) < 0.01f) _opacity = target;
                _dirty = true;
            }
            if (_opacity < 0.02f || !_hasPet)
            {
                if (_lastW >= 0) { _lastW = -1; HideLayer(); }
                return;
            }
            if (_flashing)
            {
                int remaining = unchecked(_flashUntil - Environment.TickCount);
                _flashing = remaining > 0 && hasData && st.PendingTotal > 0;
                _pulse = _flashing ? (float)(0.5 - 0.5 * Math.Cos(remaining * Math.PI / 600)) : 0f;
                _dirty = true;
            }
            if (!_dirty && _lastW >= 0)
            {
                if (_moved)
                {
                    Point pos = PositionFor(_lastW, _lastH);
                    if (pos.X != _lastX || pos.Y != _lastY)
                    {
                        if (!Native.SetWindowPos(Handle, IntPtr.Zero, pos.X, pos.Y, 0, 0,
                            Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOZORDER)) return;
                        _lastX = pos.X;
                        _lastY = pos.Y;
                    }
                    _moved = false;
                }
                return;
            }
            SetInteractive(true);
            PaintLayer(st);
        }

        private List<Row> BuildRows(HudState st, float s, Graphics pg, TextFormatFlags mf)
        {
            List<Row> rows = new List<Row>();
            bool valid = st != null && st.Valid;
            bool pending = valid && st.PendingTotal > 0;

            Color accent = HudPalette.Accent(_cfg.Dark);
            Color okColor = valid && st.Running > 0 ? Color.FromArgb(96, 208, 244) : Color.FromArgb(120, 132, 158);
            Color warn = pending ? Color.FromArgb(132, 174, 255) : Color.FromArgb(130, 138, 160);

            // 指标行：用三个“小圆点 + 文字”拼在一行里（Kind=0 且 Index 区分）
            if (valid && st.Notice.Length > 0)
            {
                rows.Add(new Row { Kind = 0, Label = st.Notice, Dot = Color.FromArgb(230, 130, 140, 165), Height = 18f * s });
            }
            else if (valid)
            {
                rows.Add(new Row { Kind = 0, Label = "对话", Value = st.Sessions.ToString(), Dot = accent, Index = 0, Height = 18f * s });
                rows.Add(new Row { Kind = 0, Label = "进行", Value = st.Running.ToString(), Dot = okColor, Index = 1 });
                rows.Add(new Row { Kind = 0, Label = "待答", Value = st.PendingTotal.ToString(), Dot = warn, Index = 2 });
            }
            else
            {
                rows.Add(new Row { Kind = 0, Label = "等待 DSH 数据…", Dot = Color.FromArgb(150, 140, 150, 170), Height = 18f * s });
            }

            if (!pending) return rows;

            // 只保留一个“切到网页”的按钮，问题/选项不再展开
            string label = st.PendingTotal > 1
                ? "切到 DSH 网页处理（" + st.PendingTotal + " 项待办）"
                : (Approval(st) ? "切到 DSH 网页去授权" : "切到 DSH 网页去回答");
            rows.Add(new Row
            {
                Kind = 5,
                Label = label,
                Height = 26f * s,
                GapBefore = 6f * s
            });
            return rows;
        }

        private void PaintLayer(HudState st)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (!_hasPet) { HideLayer(); return; }

            float s = SFactor;
            EnsureFonts(s);

            bool valid = st != null && st.Valid;
            bool pending = valid && st.PendingTotal > 0;
            bool offline = valid && !st.Online && st.Notice.Length == 0;

            float padX = 14f * s, padY = 9f * s, gap = 5f * s, tailH = 8f * s, radius = 12f * s;
            float dotR = 2.7f * s;

            TextFormatFlags mf = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            TextFormatFlags df = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
                                 TextFormatFlags.VerticalCenter | TextFormatFlags.Left;

            float width;
            float height;
            List<Row> rows;

            using (Bitmap probe = new Bitmap(4, 4))
            using (Graphics pg = Graphics.FromImage(probe))
            {
                rows = BuildRows(st, s, pg, mf);

                float widthMax = 0;
                int metricsCount = 0;
                for (int i = 0; i < rows.Count; i++) if (rows[i].Kind == 0) metricsCount++;

                if (metricsCount == 3)
                {
                    // 指标行：三个指标横向排布，单独算宽度
                    float row1W = 0;
                    int idx = 0;
                    for (int i = 0; i < rows.Count; i++)
                    {
                        if (rows[i].Kind != 0) continue;
                        if (idx > 0) row1W += 10f * s;
                        row1W += dotR * 2 + 4f * s;
                        row1W += TextRenderer.MeasureText(pg, rows[i].Label, _fLabel, new Size(int.MaxValue, int.MaxValue), mf).Width;
                        if (rows[i].Value.Length > 0)
                            row1W += 4f * s + TextRenderer.MeasureText(pg, rows[i].Value, _fNumber, new Size(int.MaxValue, int.MaxValue), mf).Width;
                        idx++;
                    }
                    if (offline) row1W += 30f * s;
                    widthMax = Math.Max(widthMax, row1W);
                }
                else
                {
                    for (int i = 0; i < rows.Count; i++)
                    {
                        if (rows[i].Kind != 0) continue;
                        widthMax = Math.Max(widthMax, dotR * 2 + 4f * s +
                            TextRenderer.MeasureText(pg, rows[i].Label, _fLabel, new Size(int.MaxValue, int.MaxValue), mf).Width);
                    }
                }

                for (int i = 0; i < rows.Count; i++)
                {
                    Row r = rows[i];
                    if (r.Kind == 5)
                    {
                        float wBtn = 28f * s + TextRenderer.MeasureText(pg, r.Label, _fPending, new Size(int.MaxValue, int.MaxValue), mf).Width + 16f * s;
                        widthMax = Math.Max(widthMax, wBtn);
                    }
                }

                float maxW = 460f * s;
                width = Math.Min(Math.Max(widthMax, 120f * s) + padX * 2f, maxW);

                height = padY * 2f + tailH;
                for (int i = 0; i < rows.Count; i++) height += rows[i].GapBefore + rows[i].Height;
            }

            int w = (int)Math.Ceiling(width);
            int h = (int)Math.Ceiling(height);

            Point position = PositionFor(w, h);
            int left = position.X, top = position.Y;
            bool below = _cfg.Below;

            PaintBitmap(st, rows, w, h, s, padX, padY, tailH, radius, dotR,
                pending, offline, left, top, df, mf, below);
        }

        private Point PositionFor(int w, int h)
        {
            // ---- 锚点：尾巴尖落在“脑门”上
            float petW = _petRect.Right - _petRect.Left;
            float petH = _petRect.Bottom - _petRect.Top;
            float ax = _petRect.Left + petW * (float)_cfg.AnchorX + _cfg.OffsetX;
            float ay = _petRect.Top + petH * (float)_cfg.AnchorY + _cfg.OffsetY;

            bool below = _cfg.Below;
            int left = (int)Math.Round(ax - w / 2f);
            int top = below ? (int)Math.Round(ay) : (int)Math.Round(ay - h);

            Rectangle screen = Screen.FromHandle(_petHwnd != IntPtr.Zero ? _petHwnd : Handle).WorkingArea;
            if (left < screen.Left + 2) left = screen.Left + 2;
            if (left + w > screen.Right - 2) left = screen.Right - 2 - w;
            if (top < screen.Top + 2) top = screen.Top + 2;
            if (top + h > screen.Bottom - 2) top = screen.Bottom - 2 - h;

            return new Point(left, top);
        }

        private void PaintBitmap(HudState st, List<Row> rows, int w, int h, float s, float padX, float padY,
            float tailH, float radius, float dotR, bool pending, bool offline, int screenLeft, int screenTop,
            TextFormatFlags df, TextFormatFlags mf, bool below)
        {
            Bitmap bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            Graphics g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.Transparent);

            // 气泡在脚下时尾巴朝上，在头顶时尾巴朝下
            RectangleF body = below
                ? new RectangleF(1f, tailH + 0.5f, w - 2f, h - tailH - 1.5f)
                : new RectangleF(1f, 1f, w - 2f, h - tailH - 1.5f);
            float cx = w / 2f;
            float bodyEdge = below ? body.Top : body.Bottom;

            Color border = pending
                ? Color.FromArgb(235, 118, 166, 255)
                : (offline ? Color.FromArgb(150, 140, 150, 170) : Color.FromArgb(135, 128, 170, 255));
            if (_hover && pending) border = Color.FromArgb(255, 168, 206, 255);

            // ---- 阴影
            using (GraphicsPath sp = CombinedPath(body, cx, bodyEdge, h, tailH, radius, below))
            {
                g.TranslateTransform(0, 2.6f * s);
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(48, 0, 0, 0))) g.FillPath(sb, sp);
                g.TranslateTransform(0, -1.4f * s);
                using (SolidBrush sb2 = new SolidBrush(Color.FromArgb(32, 0, 0, 0))) g.FillPath(sb2, sp);
                g.TranslateTransform(0, -1.2f * s);
                // 常驻一层很淡的辉光；待答时呼吸变强
                using (Pen halo = new Pen(Color.FromArgb(pending ? (int)(20 + 46 * _pulse) : 16, 120, 165, 255), 5f * s))
                {
                    halo.LineJoin = LineJoin.Round;
                    g.DrawPath(halo, sp);
                }
                if (pending)
                {
                    using (Pen glow = new Pen(Color.FromArgb((int)(30 + 45 * _pulse), 130, 175, 255), 2.2f * s))
                    {
                        glow.LineJoin = LineJoin.Round;
                        g.DrawPath(glow, sp);
                    }
                }
            }

            // ---- 主体
            using (GraphicsPath bodyPath = RoundRect(body, radius))
            using (LinearGradientBrush brush = new LinearGradientBrush(
                new RectangleF(0, 0, w, h + 1), HudPalette.Tile(_cfg.Dark), HudPalette.Surface(_cfg.Dark), 90f))
            {
                g.FillPath(brush, bodyPath);
            }
            using (GraphicsPath tail = TailPath(cx, bodyEdge, h, tailH, below))
            using (SolidBrush tb = new SolidBrush(HudPalette.Surface(_cfg.Dark)))
            {
                g.FillPath(tb, tail);
            }

            // ---- 描边
            using (GraphicsPath bodyPath = RoundRect(body, radius))
            using (Pen pen = new Pen(border, 1.35f * s))
            {
                g.DrawPath(pen, bodyPath);
            }
            using (GraphicsPath edges = TailEdges(cx, bodyEdge, h, tailH, below))
            using (Pen pen = new Pen(border, 1.35f * s))
            {
                g.DrawPath(pen, edges);
            }

            using (GraphicsPath hi = RoundRect(new RectangleF(body.Left + radius * 0.5f, body.Top + 0.9f * s, body.Width - radius, 1f * s), 0.5f * s))
            using (SolidBrush hb = new SolidBrush(Color.FromArgb(26, 255, 255, 255)))
            {
                g.FillPath(hb, hi);
            }

            // ---- 逐行绘制
            Color textMain = HudPalette.Ink(_cfg.Dark);
            Color textMuted = HudPalette.Muted(_cfg.Dark);
            Color textBody = HudPalette.Ink(_cfg.Dark);

            float y = (below ? tailH : 0f) + padY;
            float contentLeft = padX;
            float contentRight = body.Right - padX;
            bool notice = st != null && st.Valid && st.Notice.Length > 0;

            // 指标行横向排布
            int metricIndex = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                Row r = rows[i];
                float hRow = r.Height;
                if (r.Kind == 0 && i > 0) continue;    // 三个指标共享第一行
                y += r.GapBefore;

                if (r.Kind == 0)
                {
                    if (i > 0) continue;   // 三个指标共享同一行，下面统一画
                    float x = contentLeft;
                    float cy = y + hRow / 2f;
                    int idx = 0;
                    for (int j = 0; j < rows.Count; j++)
                    {
                        if (rows[j].Kind != 0) continue;
                        Row m = rows[j];
                        if (idx > 0) x += 10f * s;
                        using (SolidBrush b = new SolidBrush(m.Dot))
                        {
                            g.FillEllipse(b, x, cy - dotR, dotR * 2, dotR * 2);
                        }
                        x += dotR * 2 + 4f * s;
                        Size ls = TextRenderer.MeasureText(g, m.Label, _fLabel, new Size(int.MaxValue, int.MaxValue), mf);
                        Rectangle lr = new Rectangle((int)x, (int)y, ls.Width + 4, (int)hRow);
                        TextRenderer.DrawText(g, m.Label, _fLabel, lr, notice ? textBody : textMuted, df);
                        x += ls.Width;
                        if (m.Value.Length > 0)
                        {
                            x += 4f * s;
                            Size vs = TextRenderer.MeasureText(g, m.Value, _fNumber, new Size(int.MaxValue, int.MaxValue), mf);
                            Rectangle vr = new Rectangle((int)x, (int)y, vs.Width + 4, (int)hRow);
                            TextRenderer.DrawText(g, m.Value, _fNumber, vr, textMain, df);
                            x += vs.Width;
                        }
                        idx++;
                    }
                    if (offline)
                    {
                        string off = "离线";
                        Size os = TextRenderer.MeasureText(g, off, _fLabel, new Size(int.MaxValue, int.MaxValue), mf);
                        Rectangle orr = new Rectangle((int)(contentRight - os.Width), (int)y, os.Width + 2, (int)hRow);
                        TextRenderer.DrawText(g, off, _fLabel, orr, HudPalette.Muted(_cfg.Dark), df);
                    }
                    metricIndex = idx;
                    y += hRow;
                    continue;
                }

                if (r.Kind == 5)
                {
                    // 蓝色“切到网页”按钮
                    RectangleF pill = new RectangleF(contentLeft, y + 1f * s, contentRight - contentLeft, hRow - 2f * s);
                    using (GraphicsPath pp = RoundRect(pill, pill.Height / 2f))
                    using (SolidBrush b = new SolidBrush(_hover ? Color.FromArgb(80, 92, 152, 255) : Color.FromArgb(52, 82, 140, 255)))
                    {
                        g.FillPath(b, pp);
                    }
                    using (GraphicsPath pp = RoundRect(pill, pill.Height / 2f))
                    using (Pen pen = new Pen(Color.FromArgb(205, 124, 172, 255), 1.1f * s))
                    {
                        g.DrawPath(pen, pp);
                    }
                    Size ts = TextRenderer.MeasureText(g, r.Label, _fPending, new Size(int.MaxValue, int.MaxValue), mf);
                    float textX = pill.Left + Math.Max(8f * s, (pill.Width - ts.Width - 10f * s) / 2f);
                    TextRenderer.DrawText(g, r.Label, _fPending,
                        new Rectangle((int)textX, (int)y, ts.Width + 2, (int)hRow),
                        HudPalette.Ink(_cfg.Dark), df);
                    float ax2 = textX + ts.Width + 5f * s;
                    float midY = y + hRow / 2f;
                    using (Pen pen = new Pen(HudPalette.Accent(_cfg.Dark), 1.6f * s))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawLine(pen, ax2, midY - 4f * s, ax2 + 5f * s, midY);
                        g.DrawLine(pen, ax2 + 5f * s, midY, ax2, midY + 4f * s);
                    }
                    y += hRow;
                    continue;
                }
            }

            g.Dispose();

            // ---- blit
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            IntPtr memDc = Native.CreateCompatibleDC(screenDc);
            IntPtr hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
            IntPtr oldBitmap = Native.SelectObject(memDc, hBitmap);
            try
            {
                Native.POINT dst = new Native.POINT();
                dst.X = screenLeft;
                dst.Y = screenTop;
                Native.SIZE size = new Native.SIZE();
                size.cx = w;
                size.cy = h;
                Native.POINT src = new Native.POINT();
                src.X = 0;
                src.Y = 0;
                Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
                blend.BlendOp = Native.AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = (byte)Math.Max(0, Math.Min(255, (int)(255 * _opacity)));
                blend.AlphaFormat = Native.AC_SRC_ALPHA;
                bool ok = Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
                if (ok)
                {
                    _lastW = w; _lastH = h;
                    _lastX = screenLeft; _lastY = screenTop;
                    _dirty = _moved = false;
                }
                if (!_loggedPaint)
                {
                    _loggedPaint = true;
                    Log.Write("paint: ulw=" + ok + " size=" + w + "x" + h + " at=" + screenLeft + "," + screenTop
                        + " dpi=" + _dpi + " opacity=" + _opacity.ToString("0.00"));
                }
                Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            finally
            {
                Native.SelectObject(memDc, oldBitmap);
                Native.DeleteObject(hBitmap);
                Native.DeleteDC(memDc);
                Native.ReleaseDC(IntPtr.Zero, screenDc);
                bmp.Dispose();
            }
        }

        private void HideLayer()
        {
            if (!IsHandleCreated) return;
            try
            {
                using (Bitmap bmp = new Bitmap(1, 1))
                {
                    IntPtr screenDc = Native.GetDC(IntPtr.Zero);
                    IntPtr memDc = Native.CreateCompatibleDC(screenDc);
                    IntPtr hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                    IntPtr old = Native.SelectObject(memDc, hBitmap);
                    Native.POINT dst = new Native.POINT();
                    Native.SIZE size = new Native.SIZE();
                    size.cx = 1; size.cy = 1;
                    Native.POINT src = new Native.POINT();
                    Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
                    blend.BlendOp = Native.AC_SRC_OVER;
                    blend.AlphaFormat = Native.AC_SRC_ALPHA;
                    blend.SourceConstantAlpha = 0;
                    Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
                    Native.SelectObject(memDc, old);
                    Native.DeleteObject(hBitmap);
                    Native.DeleteDC(memDc);
                    Native.ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------ 字体
        private void EnsureFonts(float s)
        {
            if (_fontsForScale == s && _fLabel != null) return;
            DisposeFonts();
            _fLabel = MakeFont(12.5f * s, FontStyle.Regular);
            _fNumber = MakeFont(14.5f * s, FontStyle.Bold);
            _fPending = MakeFont(12.5f * s, FontStyle.Regular);
            _fontsForScale = s;
        }

        private void DisposeFonts()
        {
            if (_fLabel != null) { _fLabel.Dispose(); _fLabel = null; }
            if (_fNumber != null) { _fNumber.Dispose(); _fNumber = null; }
            if (_fPending != null) { _fPending.Dispose(); _fPending = null; }
        }

        private static Font MakeFont(float px, FontStyle style)
        {
            string[] families = new string[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI", "Tahoma" };
            foreach (string fam in families)
            {
                try
                {
                    Font f = new Font(fam, px, style, GraphicsUnit.Pixel);
                    if (string.Equals(f.Name, fam, StringComparison.OrdinalIgnoreCase)) return f;
                    f.Dispose();
                }
                catch (Exception) { }
            }
            return new Font(FontFamily.GenericSansSerif, px, style, GraphicsUnit.Pixel);
        }

        // ------------------------------------------------------------ 几何
        private static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Max(1f, radius * 2f);
            if (d > r.Height) d = r.Height;
            if (d > r.Width) d = r.Width;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private static float TailHalfWidth(float tailH)
        {
            return Math.Max(5f, tailH * 0.95f);
        }

        private static GraphicsPath TailPath(float cx, float edge, float h, float tailH, bool below)
        {
            float halfW = TailHalfWidth(tailH);
            float dir = below ? -1f : 1f;
            float tip = below ? 0.5f : h - 0.5f;
            float shoulder = edge + dir * tailH * 0.78f;
            GraphicsPath p = new GraphicsPath();
            p.AddLine(cx - halfW, edge, cx - halfW * 0.30f, shoulder);
            p.AddBezier(cx - halfW * 0.30f, shoulder, cx - halfW * 0.12f, tip, cx + halfW * 0.12f, tip, cx + halfW * 0.30f, shoulder);
            p.AddLine(cx + halfW * 0.30f, shoulder, cx + halfW, edge);
            p.CloseFigure();
            return p;
        }

        private static GraphicsPath TailEdges(float cx, float edge, float h, float tailH, bool below)
        {
            float halfW = TailHalfWidth(tailH);
            float dir = below ? -1f : 1f;
            float tip = below ? 0.5f : h - 0.5f;
            float shoulder = edge + dir * tailH * 0.78f;
            GraphicsPath p = new GraphicsPath();
            p.AddLine(cx - halfW, edge, cx - halfW * 0.30f, shoulder);
            p.AddBezier(cx - halfW * 0.30f, shoulder, cx - halfW * 0.12f, tip, cx + halfW * 0.12f, tip, cx + halfW * 0.30f, shoulder);
            p.AddLine(cx + halfW * 0.30f, shoulder, cx + halfW, edge);
            return p;
        }

        private static GraphicsPath CombinedPath(RectangleF body, float cx, float edge, float h, float tailH, float radius, bool below)
        {
            GraphicsPath p = RoundRect(body, radius);
            GraphicsPath t = TailPath(cx, edge, h, tailH, below);
            p.AddPath(t, false);
            t.Dispose();
            return p;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) DisposeFonts();
            base.Dispose(disposing);
        }
    }
}

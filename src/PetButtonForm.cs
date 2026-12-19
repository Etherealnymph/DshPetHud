using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DshPetHud
{
    /// <summary>
    /// 桌宠旁边的小圆按钮：DSH 没开时点它启动（运行 deepseek-harness.bat），
    /// DSH 已经开着时点它把网页切到前台。
    /// </summary>
    internal sealed class PetButtonForm : Form
    {
        private Config _cfg;
        private Native.RECT _petRect;
        private bool _hasPet;
        private int _dpi = 96;
        private bool _online;
        private bool _starting;
        private bool _hover;
        private float _pulse;
        private float _opacity;
        private float _targetOpacity;
        private bool _dirty = true, _moved = true;
        private IntPtr _petHwnd;
        private int _lastX, _lastY;
        private bool _loggedPaint;

        public event Action Clicked;

        public PetButtonForm(Config cfg)
        {
            _cfg = cfg;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Magenta;
            Text = "DshPetHudButton";
            SetStyle(ControlStyles.Opaque, true);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                // 注意：这里不放 WS_EX_TRANSPARENT —— 按钮要能点
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        public void ApplyConfig(Config cfg)
        {
            _cfg = cfg;
            _dirty = _moved = true;
        }

        public void SetPetWindow(IntPtr hwnd, Native.RECT rect, bool found)
        {
            if (!_dirty && hwnd == _petHwnd && found == _hasPet && rect.Left == _petRect.Left &&
                rect.Top == _petRect.Top && rect.Right == _petRect.Right && rect.Bottom == _petRect.Bottom) return;
            _petHwnd = hwnd;
            _moved = true;
            _petRect = rect;
            _hasPet = found;
            if (found)
            {
                uint dpi = Native.GetDpiForWindow(hwnd);
                if (dpi >= 72 && dpi <= 480 && dpi != _dpi) { _dpi = (int)dpi; _dirty = true; }
            }
        }

        public void SetState(bool online, bool starting)
        {
            if (_online != online || _starting != starting) _dirty = true;
            _online = online;
            _starting = starting;
        }

        public void SetVisibleTarget(bool visible)
        {
            _targetOpacity = visible ? 1f : 0f;
        }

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

        protected override void WndProc(ref Message m)
        {
            const int WM_LBUTTONUP = 0x0202;
            const int WM_MOUSEMOVE = 0x0200;
            const int WM_MOUSELEAVE = 0x02A3;
            if (m.Msg == WM_LBUTTONUP)
            {
                if (Clicked != null)
                {
                    Action h = Clicked;
                    BeginInvoke(h);
                }
                return;
            }
            if (m.Msg == WM_MOUSEMOVE && !_hover) { _hover = true; _dirty = true; }
            else if (m.Msg == WM_MOUSELEAVE && _hover) { _hover = false; _dirty = true; }
            base.WndProc(ref m);
        }

        public void Repaint()
        {
            if (IsDisposed) return;
            if (!_hasPet) { if (_opacity > 0.01f) { _opacity = 0f; HideLayer(); } return; }

            if (_targetOpacity != _opacity) _dirty = true;
            if (!_dirty && !_moved && !_starting) return;
            _opacity += (_targetOpacity - _opacity) * 0.35f;
            if (Math.Abs(_targetOpacity - _opacity) < 0.01f) _opacity = _targetOpacity;
            if (_opacity < 0.02f) { HideLayer(); return; }

            float s = (float)(_dpi / 96.0) * (float)_cfg.ButtonScale;
            int size = (int)Math.Round(46 * s);

            float petH = _petRect.Bottom - _petRect.Top;
            int left = _cfg.ButtonRight
                ? _petRect.Right + (int)Math.Round(8 * s) + _cfg.ButtonOffsetX
                : _petRect.Left - size - (int)Math.Round(8 * s) + _cfg.ButtonOffsetX;
            int top = _petRect.Top + (int)Math.Round(petH * _cfg.ButtonAnchorY) - size / 2;

            Rectangle screen = Screen.FromHandle(_petHwnd != IntPtr.Zero ? _petHwnd : Handle).WorkingArea;
            if (left < screen.Left + 2) left = screen.Left + 2;
            if (left + size > screen.Right - 2) left = screen.Right - 2 - size;
            if (top < screen.Top + 2) top = screen.Top + 2;
            if (top + size > screen.Bottom - 2) top = screen.Bottom - 2 - size;

            if (_starting)
            {
                double phase = (Environment.TickCount % 1200) / 1200.0;
                _pulse = (float)(0.5 + 0.5 * Math.Sin(phase * Math.PI * 2));
            }
            else _pulse = 0f;

            if (!_dirty && !_starting)
            {
                if ((left == _lastX && top == _lastY) || Native.SetWindowPos(Handle, IntPtr.Zero,
                    left, top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOZORDER))
                {
                    _lastX = left; _lastY = top; _moved = false;
                }
                return;
            }
            PaintButton(size, left, top, s);
            _lastX = left;
            _lastY = top;
            _dirty = _moved = false;
            if (!_loggedPaint)
            {
                _loggedPaint = true;
                Log.Write("button: painted size=" + size + " at=" + left + "," + top + " online=" + _online);
            }
        }

        private void PaintButton(int size, int left, int top, float s)
        {
            using (Bitmap bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                RectangleF circle = new RectangleF(2f, 2f, size - 4f, size - 4f);
                Color fillTop = _hover ? Color.FromArgb(252, 86, 126, 198) : Color.FromArgb(248, 62, 92, 150);
                Color fillBottom = _hover ? Color.FromArgb(250, 50, 76, 132) : Color.FromArgb(246, 32, 46, 78);
                Color ring = _starting ? Color.FromArgb((int)(150 + 100 * _pulse), 140, 195, 255)
                    : (_online ? Color.FromArgb(215, 140, 190, 255) : Color.FromArgb(245, 120, 180, 255));

                if (!_cfg.Dark)
                {
                    fillTop = Color.White;
                    fillBottom = _hover ? Color.FromArgb(203, 225, 255) : Color.FromArgb(230, 240, 255);
                    if (!_starting) ring = Color.FromArgb(112, 156, 225);
                }
                // 外发光
                using (Pen halo = new Pen(Color.FromArgb(_hover ? 70 : 45, 110, 160, 255), 5f * s))
                {
                    g.DrawEllipse(halo, circle);
                }
                using (LinearGradientBrush br = new LinearGradientBrush(circle, fillTop, fillBottom, 90f))
                {
                    g.FillEllipse(br, circle);
                }
                using (Pen pen = new Pen(ring, 2f * s))
                {
                    g.DrawEllipse(pen, circle);
                }

                // 图标：没开就画“播放”，开着就画“箭头”
                float cx = size / 2f, cy = size / 2f;
                using (SolidBrush ink = new SolidBrush(HudPalette.Accent(_cfg.Dark)))
                {
                    if (_online)
                    {
                        using (Pen p = new Pen(ink.Color, 2.2f * s))
                        {
                            p.StartCap = LineCap.Round;
                            p.EndCap = LineCap.Round;
                            g.DrawLine(p, cx - 7 * s, cy + 7 * s, cx + 7 * s, cy - 7 * s);
                            g.DrawLine(p, cx - 1 * s, cy - 7 * s, cx + 7 * s, cy - 7 * s);
                            g.DrawLine(p, cx + 7 * s, cy - 7 * s, cx + 7 * s, cy + 1 * s);
                        }
                    }
                    else
                    {
                        PointF[] tri = new PointF[]
                        {
                            new PointF(cx - 5 * s, cy - 8 * s),
                            new PointF(cx + 9 * s, cy),
                            new PointF(cx - 5 * s, cy + 8 * s)
                        };
                        g.FillPolygon(ink, tri);
                    }
                }

                IntPtr screenDc = Native.GetDC(IntPtr.Zero);
                IntPtr memDc = Native.CreateCompatibleDC(screenDc);
                IntPtr hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                IntPtr old = Native.SelectObject(memDc, hBitmap);
                try
                {
                    Native.POINT dst = new Native.POINT();
                    dst.X = left;
                    dst.Y = top;
                    Native.SIZE sz = new Native.SIZE();
                    sz.cx = size;
                    sz.cy = size;
                    Native.POINT src = new Native.POINT();
                    Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
                    blend.BlendOp = Native.AC_SRC_OVER;
                    blend.AlphaFormat = Native.AC_SRC_ALPHA;
                    blend.SourceConstantAlpha = (byte)Math.Max(0, Math.Min(255, (int)(255 * _opacity)));
                    Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref sz, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
                    Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                }
                finally
                {
                    Native.SelectObject(memDc, old);
                    Native.DeleteObject(hBitmap);
                    Native.DeleteDC(memDc);
                    Native.ReleaseDC(IntPtr.Zero, screenDc);
                }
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
                    Native.SIZE sz = new Native.SIZE();
                    sz.cx = 1; sz.cy = 1;
                    Native.POINT src = new Native.POINT();
                    Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
                    blend.BlendOp = Native.AC_SRC_OVER;
                    blend.AlphaFormat = Native.AC_SRC_ALPHA;
                    Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref sz, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
                    Native.SelectObject(memDc, old);
                    Native.DeleteObject(hBitmap);
                    Native.DeleteDC(memDc);
                    Native.ReleaseDC(IntPtr.Zero, screenDc);
                }
            }
            catch (Exception) { }
        }
    }
}

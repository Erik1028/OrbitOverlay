using System;
using System.Drawing;
using System.Windows.Forms;
using Vortice.Direct2D1;
using Vortice.DXGI;

namespace Orbit;

// Desktop settings window: a DXGI swap chain that the shared SettingsView draws into.
// Closing it only hides it (Orbit keeps running in the tray).
public sealed class SettingsWindow : Form
{
    readonly Gpu _g;
    readonly Painter _p;
    readonly Ui _ui;
    public readonly SettingsView View;
    readonly Action _beforeDraw;
    readonly PointerState _ptr = new();
    IDXGISwapChain1 _swap;
    ID2D1Bitmap1 _target;
    public bool Dirty = true;
    public bool AllowClose;
    double _nextRefresh;        // when the page is next asked whether it shows anything new (SettingsView.LiveSig)
    double _wake = double.PositiveInfinity;    // a style's animation wants its next frame then (AnimWake.cs)
    int _liveSig;
    public double LastShown;    // when it was last on screen (hidden a minute after: its page's kept textures let go - OrbitApp.GpuSweep)

    public SettingsWindow(Gpu g, Painter p, SettingsView view, Action beforeDraw, Icon icon)
    {
        _g = g; _p = p; View = view; _beforeDraw = beforeDraw;
        _ui = new Ui(p);
        View.OnClose95 = Hide;
        View.OnMinimize = () => WindowState = FormWindowState.Minimized;      // the Cyber header's own button (no Windows frame there)
        View.AskFile = (save, name, then) => BeginInvoke(new Action(() => AskFileDialog(save, name, then)));     // the watch editor's Share
        View.AskText = (title, prompt, text, then) => BeginInvoke(new Action(() => AskTextDialog(title, prompt, text, then)));     // the weather's place
        View.AskAccount = then => BeginInvoke(new Action(() => AskAccountDialog(then)));     // the bulb's Tapo account ("Go direct")
        View.AskPrinter = (ip, serial, has, then) => BeginInvoke(new Action(() => AskPrinterDialog(ip, serial, has, then)));     // the printer's access code
        Text = "OrbitOverlay";
        Icon = icon;
        FormBorderStyle = FormBorderStyle.None;      // every style draws its own frame (ApplyStyle)
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(0x15, 0x17, 0x1C);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
        float s = DeviceDpi / 96f;
        ClientSize = new Size((int)(SettingsView.W * s), (int)(SettingsView.H * s));
    }

    float DpiScale => DeviceDpi / 96f;

    // ---- no Windows 11 frame in any style (Erik, 10-16: "the window frame breaks the design"): the 95 family draws its own caption,
    // which drags the window; Modern and Cyber their header, with their own minimise / close ----
    bool _classic;      // the style the window is laid out for
    bool _cyber;
    new bool StyleChanged => _classic != Theme.Classic || _cyber != (Theme.Cyber && !Theme.Classic);
    int _k = 1;         // whole-pixel enlargement of the 750 x 480 sheet

    int Scale95()
    {
        var wa = Screen.FromControl(this).WorkingArea;
        int k = Math.Max(1, (int)MathF.Floor(DpiScale + 0.5f));    // 100-125 %: 1995 size; 150-225 %: 2 x ...
        while (k > 1 && (SettingsView.W95W * k > wa.Width || SettingsView.W95H * k > wa.Height)) k--;
        return k;
    }

    void ApplyStyle()
    {
        _classic = Theme.Classic;
        _cyber = Theme.Cyber && !_classic;
        var centre = new Point(Left + Width / 2, Top + Height / 2);
        if (_classic)
        {
            _k = Scale95();
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(SettingsView.W95W * _k, SettingsView.H95() * _k);
            int round = 1;      // DWMWCP_DONOTROUND: 1995 had square corners
            Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
        }
        else
        {
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size((int)(SettingsView.W * DpiScale), (int)(SettingsView.H * DpiScale));
            int round = _cyber ? 1 : 2;      // Cyber: square (its frame cuts its own corners); Modern: Windows 11's round ones
            Native.DwmSetWindowAttribute(Handle, 33, ref round, 4);
        }
        if (Visible && WindowState == FormWindowState.Normal)
        {
            // same centre, but never past the screen's edges (a taller Modern frame could hide its title bar)
            var wa = Screen.FromPoint(centre).WorkingArea;
            int x = Math.Clamp(centre.X - Width / 2, wa.Left, Math.Max(wa.Left, wa.Right - Width));
            int y = Math.Clamp(centre.Y - Height / 2, wa.Top, Math.Max(wa.Top, wa.Bottom - Height));
            Location = new Point(x, y);
        }
        Dirty = true;
    }

    float InputScale => _classic ? _k : DpiScale;

    // runs inside the first Show, before anything is on screen: start with the right frame and size
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ApplyStyle();       // the frame's corners too (Modern's are not set before)
    }

    // without a Windows frame (95, Cyber) the taskbar button still minimises / restores it
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style |= 0x00020000 | 0x00080000;     // WS_MINIMIZEBOX | WS_SYSMENU
            cp.Style &= ~0x00010000;                // no WS_MAXIMIZEBOX: a double click on the header must not blow the sheet up to the screen
            return cp;
        }
    }

    const int WM_NCHITTEST = 0x84, HTCLIENT = 1, HTCAPTION = 2;
    const int WM_TIMER = 0x113, WM_ENTERMENULOOP = 0x211, WM_EXITMENULOOP = 0x212, WM_ENTERSIZEMOVE = 0x231, WM_EXITSIZEMOVE = 0x232;
    static readonly IntPtr ModalTimer = 0x4F52;

    // One frame of the app's loop. Moving this window by its title bar (or its system menu) runs Windows' own modal loop,
    // and the app's loop stops until the button is let go - in VR the laser lets it go from that loop, so everything froze
    // for good. A timer keeps the frames coming meanwhile.
    public Action ModalTick;

    // The watch editor's export / import: a Save / Open dialog. Asked from inside a frame (the view is drawing then), so it runs a
    // moment later from the message loop, outside the frame; the modal timer keeps VR's frames coming while it is up (ModalTick).
    void AskFileDialog(bool save, string name, Action<string> then)
    {
        string path = null;
        Native.SetTimer(Handle, ModalTimer, 10, IntPtr.Zero);
        try
        {
            try { System.IO.Directory.CreateDirectory(FaceShare.Folder); } catch { }
            using FileDialog d = save ? new SaveFileDialog { FileName = name, OverwritePrompt = true, DefaultExt = "json", Title = Lang.T("Export the watch page") }
                : new OpenFileDialog { CheckFileExists = true, Title = Lang.T("Import a watch page") };
            d.Filter = Lang.T("Watch page (*.json)|*.json|All files (*.*)|*.*");
            d.InitialDirectory = FaceShare.Folder;
            if (d.ShowDialog(this) == DialogResult.OK) path = d.FileName;
        }
        catch (Exception e) { Log.Warn("file dialog: " + e.Message); }
        finally { Native.KillTimer(Handle, ModalTimer); }
        try { then(path); } catch (Exception e) { Log.Warn("file dialog: " + e.Message); }
        Dirty = true;
    }

    // A text the settings ask for (the weather's place: the settings have no text box of their own) - a small Windows dialog, a moment
    // later from the message loop like the file dialogs, the modal timer keeping VR's frames coming. then(null): cancelled.
    void AskTextDialog(string title, string prompt, string text, Action<string> then)
    {
        string result = null;
        Native.SetTimer(Handle, ModalTimer, 10, IntPtr.Zero);
        try
        {
            using var font = new Font("Segoe UI", 9f);
            using var f = new Form
            {
                Text = Lang.T(title), FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96),
                ClientSize = new Size(420, 132), Font = font,
            };
            var label = new Label { Text = Lang.T(prompt), Left = 12, Top = 10, Width = 396, Height = 36 };
            var box = new TextBox { Text = text ?? "", Left = 12, Top = 52, Width = 396 };
            var ok = new Button { Text = Lang.T("OK"), DialogResult = DialogResult.OK, Left = 252, Top = 92, Width = 75, Height = 26 };
            var cancel = new Button { Text = Lang.T("Cancel"), DialogResult = DialogResult.Cancel, Left = 333, Top = 92, Width = 75, Height = 26 };
            f.Controls.AddRange(new Control[] { label, box, ok, cancel });
            f.AcceptButton = ok;
            f.CancelButton = cancel;
            if (f.ShowDialog(this) == DialogResult.OK) result = box.Text;
        }
        catch (Exception e) { Log.Warn("text dialog: " + e.Message); }
        finally { Native.KillTimer(Handle, ModalTimer); }
        try { then(result); } catch (Exception e) { Log.Warn("text dialog: " + e.Message); }
        Dirty = true;
    }

    // The Tapo account typed ("Go direct" with no account in Hexpad or Lumos): an e-mail box and a password box, read from the boxes' own
    // windows into char arrays as OK is clicked (TextBox.Text would make them strings), the bulb's key made at once and protected
    // (TapoAccount.FromTyped), the arrays and the boxes cleared - only the protected key leaves here.
    void AskAccountDialog(Action<string> then)
    {
        string kept = null;
        Native.SetTimer(Handle, ModalTimer, 10, IntPtr.Zero);
        try
        {
            using var font = new Font("Segoe UI", 9f);
            using var f = new Form
            {
                Text = Lang.T("Tapo account"), FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96),
                ClientSize = new Size(420, 178), Font = font,
            };
            var label = new Label { Text = Lang.T("The account of the Tapo app. OrbitOverlay keeps only the bulb's key made from it, protected for this Windows user - never the e-mail or the password."), Left = 12, Top = 10, Width = 396, Height = 48 };
            var userLabel = new Label { Text = Lang.T("E-mail:"), Left = 12, Top = 69, Width = 80 };
            var user = new TextBox { Left = 96, Top = 66, Width = 312 };
            var passLabel = new Label { Text = Lang.T("Password:"), Left = 12, Top = 101, Width = 80 };
            var pass = new TextBox { Left = 96, Top = 98, Width = 312, UseSystemPasswordChar = true };
            var ok = new Button { Text = Lang.T("OK"), DialogResult = DialogResult.OK, Left = 252, Top = 140, Width = 75, Height = 26 };
            var cancel = new Button { Text = Lang.T("Cancel"), DialogResult = DialogResult.Cancel, Left = 333, Top = 140, Width = 75, Height = 26 };
            ok.Click += (_, _) => kept = KeyFromBoxes(user, pass);
            f.Controls.AddRange(new Control[] { label, userLabel, user, passLabel, pass, ok, cancel });
            f.AcceptButton = ok;
            f.CancelButton = cancel;
            f.ShowDialog(this);
            user.Clear();
            pass.Clear();
        }
        catch (Exception e) { Log.Warn("account dialog: " + e.GetType().Name); kept = null; }
        finally { Native.KillTimer(Handle, ModalTimer); }
        try { then(kept); } catch (Exception e) { Log.Warn("account dialog: " + e.GetType().Name); }
        Dirty = true;
    }

    // The printer's access code (the printer widget's row in the watch editor): its address and serial (filled in from the printer's own
    // announcement), the code in a password box - read from the box's own window into a char array as OK is clicked (TextBox.Text would
    // make it a string), protected at once (BambuLink.Protect), the array and the box cleared: only the protected code leaves here.
    // Empty with a code kept: that one stays. OK checks what was typed and says what is wrong under the code.
    void AskPrinterDialog(string ip, string serial, bool has, Action<SettingsView.PrinterAnswer> then)
    {
        SettingsView.PrinterAnswer answer = null;
        Native.SetTimer(Handle, ModalTimer, 10, IntPtr.Zero);
        try
        {
            using var font = new Font("Segoe UI", 9f);
            using var f = new Form
            {
                Text = Lang.T("Bambu Lab printer"), FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
                StartPosition = FormStartPosition.CenterParent, AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96),
                ClientSize = new Size(420, 256), Font = font,
            };
            var label = new Label { Text = Lang.T("The printer's access code is on its screen: Settings > Network. The serial number can stay empty: the printer tells it. OrbitOverlay keeps the code protected for this Windows user, and only reads the printer's status - it never sends it a command."), Left = 12, Top = 10, Width = 396, Height = 62 };
            var ipLabel = new Label { Text = Lang.T("IP address:"), Left = 12, Top = 87, Width = 100 };
            var ipBox = new TextBox { Text = ip ?? "", Left = 116, Top = 84, Width = 292 };
            var snLabel = new Label { Text = Lang.T("Serial number:"), Left = 12, Top = 119, Width = 100 };
            var snBox = new TextBox { Text = serial ?? "", Left = 116, Top = 116, Width = 292 };
            var codeLabel = new Label { Text = Lang.T("Access code:"), Left = 12, Top = 151, Width = 100 };
            var code = new TextBox { Left = 116, Top = 148, Width = 292, UseSystemPasswordChar = true, MaxLength = 32 };
            var note = new Label { Text = has ? Lang.T("Leave it empty to keep the code set.") : "", Left = 116, Top = 176, Width = 292, Height = 30, ForeColor = SystemColors.GrayText };
            var ok = new Button { Text = Lang.T("OK"), Left = 252, Top = 218, Width = 75, Height = 26 };
            var cancel = new Button { Text = Lang.T("Cancel"), DialogResult = DialogResult.Cancel, Left = 333, Top = 218, Width = 75, Height = 26 };
            void Say(string s) { note.Text = Lang.T(s); note.ForeColor = Color.Firebrick; }
            ok.Click += (_, _) =>
            {
                string a = ipBox.Text.Trim(), s = snBox.Text.Trim().ToUpperInvariant();
                if (!System.Net.IPAddress.TryParse(a, out var addr) || addr.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || a.Split('.').Length != 4)
                { Say("That is not an IP address (like 192.168.1.105)."); return; }
                bool snOk = s.Length == 0 || s.Length is >= 6 and <= 32;          // (empty: the printer's certificate tells it)
                foreach (char ch in s) snOk &= char.IsAsciiLetterOrDigit(ch);
                if (!snOk) { Say("The serial number: its letters and digits, as the printer shows it - or empty."); return; }
                var (c, n) = BoxChars(code);
                try
                {
                    if (n == 0 && !has) { Say("Type the access code."); return; }
                    if (n > 0 && !BambuLink.CodeOk(c.AsSpan(0, n))) { Say("The access code: the characters the printer shows (8 of them)."); return; }
                    string kept = null;
                    if (n > 0)
                    {
                        var bytes = new byte[n];
                        for (int i = 0; i < n; i++) bytes[i] = (byte)c[i];
                        try { kept = BambuLink.Protect(bytes); }
                        finally { Array.Clear(bytes); }
                    }
                    answer = new SettingsView.PrinterAnswer(addr.ToString(), s.Length == 0 ? null : s, kept);
                    f.DialogResult = DialogResult.OK;
                }
                finally { Array.Clear(c); }
            };
            f.Controls.AddRange(new Control[] { label, ipLabel, ipBox, snLabel, snBox, codeLabel, code, note, ok, cancel });
            f.AcceptButton = ok;
            f.CancelButton = cancel;
            f.ShowDialog(this);
            code.Clear();
        }
        catch (Exception e) { Log.Warn("printer dialog: " + e.GetType().Name); answer = null; }
        finally { Native.KillTimer(Handle, ModalTimer); }
        if (answer != null)
            try { then(answer); } catch (Exception e) { Log.Warn("printer dialog: " + e.GetType().Name); }
        Dirty = true;
    }

    static string KeyFromBoxes(TextBox user, TextBox pass)
    {
        var (u, ul) = BoxChars(user);
        var (p, pl) = BoxChars(pass);
        try { return TapoAccount.FromTyped(u.AsSpan(0, ul), p.AsSpan(0, pl)); }
        finally { Array.Clear(u); Array.Clear(p); }
    }

    static (char[] chars, int length) BoxChars(TextBox box)
    {
        int n = GetWindowTextLengthW(box.Handle);
        var c = new char[n + 1];
        int got = n > 0 ? GetWindowTextW(box.Handle, c, c.Length) : 0;
        return (c, Math.Clamp(got, 0, n));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int GetWindowTextLengthW(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int GetWindowTextW(IntPtr hwnd, char[] text, int max);

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_ENTERSIZEMOVE or WM_ENTERMENULOOP: Native.SetTimer(Handle, ModalTimer, 10, IntPtr.Zero); break;
            case WM_EXITSIZEMOVE or WM_EXITMENULOOP: Native.KillTimer(Handle, ModalTimer); break;
            case WM_TIMER when m.WParam == ModalTimer: ModalTick?.Invoke(); return;
        }
        base.WndProc(ref m);
        // the 95 caption bar moves the window like a real one (but not over its ? and X boxes)
        if (m.Msg == WM_NCHITTEST && _classic && (int)m.Result == HTCLIENT)
        {
            var pt = PointToClient(new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF)));
            float x = pt.X / (float)_k, y = pt.Y / (float)_k;
            if (y >= 3 && y < 21 && x >= 3 && x < SettingsView.W95W - 5 - 16 - 2 - 16) m.Result = HTCAPTION;
        }
        // Modern / Cyber: the header drags the window wherever no control is
        else if (m.Msg == WM_NCHITTEST && !_classic && (int)m.Result == HTCLIENT)
        {
            var pt = PointToClient(new Point((short)((long)m.LParam & 0xFFFF), (short)(((long)m.LParam >> 16) & 0xFFFF)));
            float x = pt.X / DpiScale, y = pt.Y / DpiScale;
            if (y < SettingsView.CaptionH && !_ui.OverWidget(x, y)) m.Result = HTCAPTION;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4);   // DWMWA_USE_IMMERSIVE_DARK_MODE
        CreateSwapChain();
    }

    // a style change can make WinForms re-create the window: its swap chain goes with it
    protected override void OnHandleDestroyed(EventArgs e)
    {
        _target?.Dispose(); _target = null;
        _swap?.Dispose(); _swap = null;
        base.OnHandleDestroyed(e);
    }

    void CreateSwapChain()
    {
        _target?.Dispose(); _target = null;
        _swap?.Dispose(); _swap = null;
        var desc = new SwapChainDescription1
        {
            Width = (uint)Math.Max(1, ClientSize.Width), Height = (uint)Math.Max(1, ClientSize.Height),
            Format = Format.B8G8R8A8_UNorm, SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput, BufferCount = 2,
            SwapEffect = SwapEffect.FlipDiscard, Scaling = Scaling.Stretch, AlphaMode = Vortice.DXGI.AlphaMode.Ignore,
        };
        _swap = _g.Dxgi.CreateSwapChainForHwnd(_g.Device, Handle, desc, null, null);
        _g.Dxgi.MakeWindowAssociation(Handle, WindowAssociationFlags.IgnoreAll);
    }

    void EnsureTarget()
    {
        if (_target != null) return;
        using var surf = _swap.GetBuffer<IDXGISurface>(0);
        _target = _g.CreateTargetBitmap(surf, false);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        if (_classic) ApplyStyle();
        else ClientSize = new Size((int)(SettingsView.W * DpiScale), (int)(SettingsView.H * DpiScale));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_swap == null || ClientSize.Width < 1 || ClientSize.Height < 1) return;
        _target?.Dispose(); _target = null;
        _swap.ResizeBuffers(2, (uint)ClientSize.Width, (uint)ClientSize.Height, Format.B8G8R8A8_UNorm, SwapChainFlags.None);
        Dirty = true;
    }

    protected override void OnPaint(PaintEventArgs e) { Dirty = true; }
    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_ptr.Down && (e.Button & MouseButtons.Left) == 0) CancelDrag();     // the up was never delivered
        _ptr.Move(e.X, e.Y);
        if (_ui.NeedsRedrawForMove(_ptr, InputScale)) Dirty = true;
    }

    // Alt+Tab / another window taking the mouse mid-drag: no MouseUp comes, so the slider would stay
    // grabbed. Drop the press without a click.
    void CancelDrag()
    {
        _ptr.Down = false;
        _ptr.PressedLatch = false;
        Dirty = true;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (_ptr.Down && !Capture) CancelDrag();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (_ptr.Down) CancelDrag();
    }
    protected override void OnMouseLeave(EventArgs e) { if (!_ptr.Down) _ptr.Inside = false; Dirty = true; }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _ptr.Move(e.X, e.Y); _ptr.Press(); Capture = true; Dirty = true;
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        _ptr.Move(e.X, e.Y); _ptr.Release(); Capture = false; Dirty = true;
    }
    protected override void OnMouseWheel(MouseEventArgs e) { _ptr.Wheel += e.Delta / 120f; Dirty = true; }
    // typing in the window: the watch editor's palette search (SettingsView.TypeKey)
    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        if (View.TypeKey(e.KeyChar)) { e.Handled = true; Dirty = true; }
        else base.OnKeyPress(e);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!AllowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    public void ShowAndFocus()
    {
        if (StyleChanged) ApplyStyle();      // the right frame before it appears
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        Dirty = true;
    }

    // Called from the main loop. Redraws on input, when a style's animation asks, and otherwise twice a second - only when a live
    // value shows differently (SettingsView.LiveSig; it drew and presented on every beat whatever it showed).
    public void Tick(double now)
    {
        if (!Visible || WindowState == FormWindowState.Minimized || _swap == null) return;
        LastShown = now;
        if (StyleChanged) ApplyStyle();
        // 95: busy in the background (the updater) - the cursor is the arrow with the hourglass, as 1995's was. Set on every tick,
        // not only after a draw: a page that does not show the updater is not drawn again when it starts or finishes
        var cur = _classic && View.Busy95 ? Cursors.AppStarting : Cursors.Default;
        if (Cursor != cur) Cursor = cur;
        bool draw = Dirty || now >= _wake;
        if (!draw && now >= _nextRefresh)
        {
            _nextRefresh = now + 0.5;
            draw = View.LiveSig() != _liveSig;
        }
        if (!draw) return;
        Dirty = false;
        _nextRefresh = now + 0.5;
        int sig = View.LiveSig();            // asked before the draw: a value moving while it draws is drawn on the next beat (SettingsPanel.Update)
        _beforeDraw?.Invoke();
        AnimWake.Take();             // the previews' asks (the watch, the keyboard) are their own panels', not this window's
        EnsureTarget();
        if (_classic) View.Render95(_ui, _ptr, _target, _k, 0, 0, Theme.W95Teal);
        else
        {
            _ui.Begin(_ptr, DpiScale);
            _p.Begin(_target, Theme.Bg, DpiScale);
            View.Draw(_ui);
            _p.End();
            _ui.End();
        }
        _swap.Present(0, PresentFlags.None);
        _liveSig = sig;
        _wake = AnimWake.Take();                                       // a style's animation wants its next frame (AnimWake.cs)
        if (_ui.Interacting || _ui.Changed || _ui.Animating || _ui.Pressed || _ui.Released) Dirty = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _target?.Dispose(); _swap?.Dispose(); View.Dispose95(); }
        base.Dispose(disposing);
    }
}

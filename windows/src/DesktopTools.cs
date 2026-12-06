using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace LocalAI
{
    public static class DesktopTools
    {
        // --- Win32 Interop ---
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern short VkKeyScan(char ch);

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        private const int SW_SHOW = 5;
        private const int SW_RESTORE = 9;

        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;

        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        private const uint MOUSEEVENTF_WHEEL = 0x0800;

        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        public class WindowInfo
        {
            public IntPtr Handle;
            public uint Pid;
            public string ProcessName;
            public string Title;
            public RECT Rect;
            public bool IsForeground;
        }

        public static void EnsureDpiAware()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
                SetProcessDpiAwarenessContext((IntPtr)(-4));
            }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        public static List<WindowInfo> GetVisibleWindows()
        {
            var list = new List<WindowInfo>();
            IntPtr fg = GetForegroundWindow();
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd)) return true;
                int len = GetWindowTextLength(hWnd);
                if (len <= 0) return true;
                var sb = new StringBuilder(len + 1);
                GetWindowText(hWnd, sb, sb.Capacity);
                string title = sb.ToString().Trim();
                if (string.IsNullOrEmpty(title)) return true;

                RECT r;
                if (!GetWindowRect(hWnd, out r)) return true;
                int w = r.Right - r.Left;
                int h = r.Bottom - r.Top;
                if (w < 60 || h < 40) return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                string pname = "";
                try { pname = Process.GetProcessById((int)pid).ProcessName; } catch { }
                if (string.Equals(pname, "TextInputHost", StringComparison.OrdinalIgnoreCase)) return true;

                list.Add(new WindowInfo
                {
                    Handle = hWnd,
                    Pid = pid,
                    ProcessName = pname,
                    Title = title,
                    Rect = r,
                    IsForeground = (hWnd == fg)
                });
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public static void ForceForegroundWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return;
            try
            {
                if (IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);
                else ShowWindow(hWnd, SW_SHOW);

                IntPtr fg = GetForegroundWindow();
                uint fgPid;
                uint fgThread = GetWindowThreadProcessId(fg, out fgPid);
                uint curThread = GetCurrentThreadId();
                bool attached = false;
                if (fgThread != 0 && fgThread != curThread)
                {
                    attached = AttachThreadInput(curThread, fgThread, true);
                }
                BringWindowToTop(hWnd);
                SetForegroundWindow(hWnd);
                if (attached)
                {
                    AttachThreadInput(curThread, fgThread, false);
                }
            }
            catch { }
        }

        public static void EnsureWindowOnPrimaryScreen(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return;
            RECT r;
            if (!GetWindowRect(hWnd, out r)) return;
            Rectangle prim = Screen.PrimaryScreen.WorkingArea;
            Rectangle winRect = new Rectangle(r.Left, r.Top, Math.Max(100, r.Right - r.Left), Math.Max(100, r.Bottom - r.Top));
            Rectangle inter = Rectangle.Intersect(prim, winRect);
            if (inter.Width < 120 || inter.Height < 80)
            {
                int w = Math.Min(winRect.Width, prim.Width - 60);
                int h = Math.Min(winRect.Height, prim.Height - 60);
                int x = prim.Left + Math.Max(20, (prim.Width - w) / 2);
                int y = prim.Top + Math.Max(20, (prim.Height - h) / 2);
                MoveWindow(hWnd, x, y, w, h, true);
            }
        }

        public static bool IsFailsafeTriggered()
        {
            if (Paths.CurrentConfig != null && !Paths.CurrentConfig.failsafeEnabled) return false;
            try
            {
                if ((GetAsyncKeyState(0x1B) & 0x8000) != 0) return true; // Esc pressed
                POINT cur;
                if (GetCursorPos(out cur) && cur.X <= 4 && cur.Y <= 4) return true; // Top-left corner failsafe
            }
            catch { }
            return false;
        }

        public static Dictionary<string, object> ScreenCapture(string mode, bool includeUi, int maxWidth)
        {
            if (maxWidth <= 0)
                maxWidth = (Paths.CurrentConfig != null && Paths.CurrentConfig.screenshotMaxWidth >= 320) ? Paths.CurrentConfig.screenshotMaxWidth : 1024;
            Rectangle capRect;
            if (string.Equals(mode, "all", StringComparison.OrdinalIgnoreCase))
            {
                capRect = SystemInformation.VirtualScreen;
            }
            else if (string.Equals(mode, "secondary", StringComparison.OrdinalIgnoreCase))
            {
                Screen sec = null;
                foreach (var scr in Screen.AllScreens)
                    if (!scr.Primary) { sec = scr; break; }
                capRect = sec != null ? sec.Bounds : Screen.PrimaryScreen.Bounds;
            }
            else if (string.Equals(mode, "active", StringComparison.OrdinalIgnoreCase))
            {
                IntPtr fg = GetForegroundWindow();
                RECT r;
                if (fg != IntPtr.Zero && GetWindowRect(fg, out r) && (r.Right - r.Left) > 50 && (r.Bottom - r.Top) > 50)
                {
                    capRect = new Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
                }
                else
                {
                    capRect = Screen.PrimaryScreen.Bounds;
                }
            }
            else
            {
                capRect = Screen.PrimaryScreen.Bounds;
            }

            POINT cur;
            GetCursorPos(out cur);

            string dataUrl = "";
            string captureWarning = "";
            int outW = capRect.Width;
            int outH = capRect.Height;

            try
            {
                using (Bitmap raw = new Bitmap(capRect.Width, capRect.Height, PixelFormat.Format24bppRgb))
                {
                    using (Graphics g = Graphics.FromImage(raw))
                    {
                        g.CopyFromScreen(capRect.Left, capRect.Top, 0, 0, capRect.Size, CopyPixelOperation.SourceCopy);

                        // Draw cursor crosshair in real screen pixels
                        int cx = cur.X - capRect.Left;
                        int cy = cur.Y - capRect.Top;
                        if (cx >= 0 && cy >= 0 && cx < capRect.Width && cy < capRect.Height)
                        {
                            using (Pen pOuter = new Pen(Color.Black, 4f))
                            using (Pen pInner = new Pen(Color.Lime, 2f))
                            {
                                g.DrawEllipse(pOuter, cx - 10, cy - 10, 20, 20);
                                g.DrawEllipse(pInner, cx - 10, cy - 10, 20, 20);
                                g.DrawLine(pInner, cx - 16, cy, cx + 16, cy);
                                g.DrawLine(pInner, cx, cy - 16, cx, cy + 16);
                            }
                        }

                        // Subtle pixel coordinate ruler along top/left edges so Vision knows exact screen coords
                        using (Font f = new Font("Consolas", 11f, FontStyle.Bold))
                        using (Brush bg = new SolidBrush(Color.FromArgb(165, 16, 16, 18)))
                        using (Brush fg = new SolidBrush(Color.Yellow))
                        {
                            for (int x = 200; x < capRect.Width; x += 200)
                            {
                                string lbl = (capRect.Left + x).ToString();
                                g.FillRectangle(bg, x - 20, 0, 44, 18);
                                g.DrawString(lbl, f, fg, x - 18, 1);
                            }
                            for (int y = 200; y < capRect.Height; y += 200)
                            {
                                string lbl = (capRect.Top + y).ToString();
                                g.FillRectangle(bg, 0, y - 9, 44, 18);
                                g.DrawString(lbl, f, fg, 2, y - 8);
                            }
                        }
                    }

                    Bitmap finalBmp = raw;
                    bool disposeFinal = false;
                    if (raw.Width > maxWidth)
                    {
                        double ratio = (double)maxWidth / raw.Width;
                        outW = maxWidth;
                        outH = Math.Max(1, (int)Math.Round(raw.Height * ratio));
                        finalBmp = new Bitmap(outW, outH);
                        disposeFinal = true;
                        using (Graphics gs = Graphics.FromImage(finalBmp))
                        {
                            gs.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            gs.DrawImage(raw, 0, 0, outW, outH);
                        }
                    }

                    try
                    {
                        using (MemoryStream ms = new MemoryStream())
                        {
                            ImageCodecInfo jpg = GetJpegCodec();
                            if (jpg != null)
                            {
                                using (EncoderParameters ep = new EncoderParameters(1))
                                {
                                    long q = (Paths.CurrentConfig != null && Paths.CurrentConfig.screenshotQuality >= 30 && Paths.CurrentConfig.screenshotQuality <= 100)
                                        ? Paths.CurrentConfig.screenshotQuality
                                        : 75L;
                                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, q);
                                    finalBmp.Save(ms, jpg, ep);
                                }
                            }
                            else
                            {
                                finalBmp.Save(ms, ImageFormat.Jpeg);
                            }
                            dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(ms.ToArray());
                        }
                    }
                    finally
                    {
                        if (disposeFinal) finalBmp.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                captureWarning = "WARNING: Bitmap screen capture failed (" + ex.Message + " — screen may be locked or running in an isolated desktop). Returning window & UI list.";
            }

            var sbText = new StringBuilder();
            if (!string.IsNullOrEmpty(captureWarning)) sbText.AppendLine(captureWarning);
            sbText.AppendFormat("Screen captured ({0}): origin=({1},{2}), real_size={3}x{4}, cursor=({5},{6}).\n",
                string.IsNullOrEmpty(mode) ? "primary" : mode,
                capRect.Left, capRect.Top, capRect.Width, capRect.Height, cur.X, cur.Y);
            sbText.AppendLine("Use real screen pixel coordinates shown on the yellow edge rulers for desktop_action(x, y).");

            var wins = GetVisibleWindows();
            sbText.AppendLine("Open Windows:");
            int shownWins = 0;
            foreach (var w in wins)
            {
                if (shownWins >= 12) break;
                sbText.AppendFormat("  {0}[{1}] \"{2}\" rect=({3},{4},{5}x{6})\n",
                    w.IsForeground ? "*ACTIVE* " : "",
                    w.ProcessName,
                    w.Title.Length > 60 ? w.Title.Substring(0, 60) : w.Title,
                    w.Rect.Left, w.Rect.Top, w.Rect.Right - w.Rect.Left, w.Rect.Bottom - w.Rect.Top);
                shownWins++;
            }

            if (includeUi)
            {
                string uiSummary = TryGetForegroundUiSummary();
                if (!string.IsNullOrEmpty(uiSummary))
                {
                    sbText.AppendLine("Active Window Interactive UI Elements (center cx, cy):");
                    sbText.AppendLine(uiSummary);
                }
            }

            return new Dictionary<string, object>
            {
                { "output", sbText.ToString() },
                { "imageDataUrl", dataUrl },
                { "screenWidth", capRect.Width },
                { "screenHeight", capRect.Height },
                { "originX", capRect.Left },
                { "originY", capRect.Top }
            };
        }

        private static string TryGetForegroundUiSummary()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return "";
            string result = "";
            var th = new Thread(delegate()
            {
                try
                {
                    AutomationElement root = AutomationElement.FromHandle(fg);
                    if (root == null) return;
                    var cond = new OrCondition(
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem),
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.CheckBox),
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ComboBox)
                    );
                    AutomationElementCollection items = root.FindAll(TreeScope.Descendants, cond);
                    var sb = new StringBuilder();
                    int count = 0;
                    foreach (AutomationElement el in items)
                    {
                        if (count >= 40) break;
                        try
                        {
                            if (el.Current.IsOffscreen) continue;
                            System.Windows.Rect rect = el.Current.BoundingRectangle;
                            if (rect.IsEmpty || rect.Width < 5 || rect.Height < 5) continue;
                            string name = (el.Current.Name ?? "").Trim();
                            if (string.IsNullOrEmpty(name) && el.Current.ControlType != ControlType.Edit) continue;
                            int cx = (int)Math.Round(rect.Left + rect.Width / 2.0);
                            int cy = (int)Math.Round(rect.Top + rect.Height / 2.0);
                            string ctype = el.Current.ControlType.ProgrammaticName.Replace("ControlType.", "");
                            sb.AppendFormat("  [{0}] \"{1}\" center=({2},{3}) size={4}x{5}\n",
                                ctype, name.Length > 45 ? name.Substring(0, 45) : name,
                                cx, cy, (int)rect.Width, (int)rect.Height);
                            count++;
                        }
                        catch { }
                    }
                    result = sb.ToString();
                }
                catch { }
            });
            th.IsBackground = true;
            th.SetApartmentState(ApartmentState.MTA);
            th.Start();
            if (!th.Join(500))
            {
                try { th.Abort(); } catch { }
                return "";
            }
            return result;
        }

        private static ImageCodecInfo GetJpegCodec()
        {
            foreach (ImageCodecInfo c in ImageCodecInfo.GetImageEncoders())
                if (c.FormatID == ImageFormat.Jpeg.Guid) return c;
            return null;
        }

        // --- Computer Use Actions ---
        public static string DesktopAction(Dictionary<string, object> args)
        {
            if (IsFailsafeTriggered())
                return "ABORTED: Failsafe сработал (курсор в углу 0,0 или нажата клавиша Esc).";

            string action = GetStr(args, "action").ToLowerInvariant().Trim();
            int x = GetInt(args, "x", int.MinValue);
            int y = GetInt(args, "y", int.MinValue);
            int x2 = GetInt(args, "x2", int.MinValue);
            int y2 = GetInt(args, "y2", int.MinValue);
            int delta = GetInt(args, "delta", 0);
            string text = GetStr(args, "text");
            string keys = GetStr(args, "keys");
            string window = GetStr(args, "window");

            switch (action)
            {
                case "move":
                    if (x == int.MinValue || y == int.MinValue) return "ERROR: move requires x and y";
                    SetCursorPos(x, y);
                    ShowActionOverlay(string.Format("Move ({0}, {1})", x, y), x, y, 0, 0, false);
                    return string.Format("OK: Cursor moved to ({0}, {1})", x, y);

                case "click":
                case "left_click":
                    if (x != int.MinValue && y != int.MinValue) SetCursorPos(x, y);
                    ShowActionOverlay(string.Format("Click ({0}, {1})", x, y), x, y, 0, 0, false);
                    Thread.Sleep(15);
                    SendMouseFlag(MOUSEEVENTF_LEFTDOWN);
                    Thread.Sleep(15);
                    SendMouseFlag(MOUSEEVENTF_LEFTUP);
                    Thread.Sleep(45);
                    return FormatActionResult("Left clicked", x, y);

                case "double_click":
                    if (x != int.MinValue && y != int.MinValue) SetCursorPos(x, y);
                    ShowActionOverlay(string.Format("Double Click ({0}, {1})", x, y), x, y, 0, 0, false);
                    Thread.Sleep(15);
                    SendMouseFlag(MOUSEEVENTF_LEFTDOWN);
                    Thread.Sleep(15);
                    SendMouseFlag(MOUSEEVENTF_LEFTUP);
                    Thread.Sleep(35);
                    SendMouseFlag(MOUSEEVENTF_LEFTDOWN);
                    Thread.Sleep(15);
                    SendMouseFlag(MOUSEEVENTF_LEFTUP);
                    Thread.Sleep(50);
                    return FormatActionResult("Double clicked", x, y);

                case "triple_click":
                    if (x != int.MinValue && y != int.MinValue) SetCursorPos(x, y);
                    ShowActionOverlay(string.Format("Triple Click ({0}, {1})", x, y), x, y, 0, 0, false);
                    Thread.Sleep(15);
                    for (int tc = 0; tc < 3; tc++)
                    {
                        if (IsFailsafeTriggered()) return "ABORTED: Failsafe.";
                        SendMouseFlag(MOUSEEVENTF_LEFTDOWN);
                        Thread.Sleep(14);
                        SendMouseFlag(MOUSEEVENTF_LEFTUP);
                        if (tc < 2) Thread.Sleep(30);
                    }
                    Thread.Sleep(50);
                    return FormatActionResult("Triple clicked", x, y);

                case "right_click":
                    if (x != int.MinValue && y != int.MinValue) SetCursorPos(x, y);
                    ShowActionOverlay(string.Format("Right Click ({0}, {1})", x, y), x, y, 0, 0, false);
                    Thread.Sleep(15);
                    SendMouseFlag(MOUSEEVENTF_RIGHTDOWN);
                    Thread.Sleep(15);
                    SendMouseFlag(MOUSEEVENTF_RIGHTUP);
                    Thread.Sleep(55);
                    return FormatActionResult("Right clicked", x, y);

                case "middle_click":
                    if (x != int.MinValue && y != int.MinValue) SetCursorPos(x, y);
                    ShowActionOverlay(string.Format("Middle Click ({0}, {1})", x, y), x, y, 0, 0, false);
                    Thread.Sleep(15);
                    SendMouseFlag(MOUSEEVENTF_MIDDLEDOWN);
                    Thread.Sleep(15);
                    SendMouseFlag(MOUSEEVENTF_MIDDLEUP);
                    Thread.Sleep(45);
                    return FormatActionResult("Middle clicked", x, y);

                case "click_text":
                {
                    string q = !string.IsNullOrEmpty(text) ? text : window;
                    if (string.IsNullOrEmpty(q)) return "ERROR: click_text requires text";
                    int fx, fy; string matched;
                    if (TryFindUiElementCenter(q, out fx, out fy, out matched))
                    {
                        SetCursorPos(fx, fy);
                        ShowActionOverlay(string.Format("Click \"{0}\" ({1}, {2})", matched, fx, fy), fx, fy, 0, 0, false);
                        Thread.Sleep(15);
                        SendMouseFlag(MOUSEEVENTF_LEFTDOWN);
                        Thread.Sleep(15);
                        SendMouseFlag(MOUSEEVENTF_LEFTUP);
                        Thread.Sleep(55);
                        return string.Format("OK: Clicked UI element \"{0}\" at ({1}, {2})", matched, fx, fy);
                    }
                    return "ERROR: UI element not found matching: " + q;
                }

                case "drag":
                case "right_drag":
                case "middle_drag":
                {
                    if (x == int.MinValue || y == int.MinValue || x2 == int.MinValue || y2 == int.MinValue)
                        return "ERROR: drag requires x, y, x2, y2";
                    ShowActionOverlay(string.Format("{0} ({1},{2}) → ({3},{4})", action, x, y, x2, y2), x, y, x2, y2, true);
                    uint downF = action == "right_drag" ? MOUSEEVENTF_RIGHTDOWN : (action == "middle_drag" ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_LEFTDOWN);
                    uint upF = action == "right_drag" ? MOUSEEVENTF_RIGHTUP : (action == "middle_drag" ? MOUSEEVENTF_MIDDLEUP : MOUSEEVENTF_LEFTUP);
                    SetCursorPos(x, y);
                    Thread.Sleep(20);
                    SendMouseFlag(downF);
                    for (int step = 1; step <= 10; step++)
                    {
                        if (IsFailsafeTriggered()) { SendMouseFlag(upF); return "ABORTED: Failsafe."; }
                        int ix = x + (int)Math.Round((x2 - x) * (step / 10.0));
                        int iy = y + (int)Math.Round((y2 - y) * (step / 10.0));
                        SetCursorPos(ix, iy);
                        Thread.Sleep(8);
                    }
                    SendMouseFlag(upF);
                    Thread.Sleep(45);
                    return string.Format("OK: {0} from ({1},{2}) to ({3},{4})", action, x, y, x2, y2);
                }

                case "scroll":
                    if (x != int.MinValue && y != int.MinValue) SetCursorPos(x, y);
                    ShowActionOverlay(string.Format("Scroll ({0})", delta == 0 ? -3 : delta), x, y, 0, 0, false);
                    Thread.Sleep(12);
                    if (delta == 0) delta = -3;
                    SendMouseWheel(delta * 120);
                    return string.Format("OK: Scrolled delta={0}", delta);

                case "type":
                    if (string.IsNullOrEmpty(text)) return "ERROR: type requires non-empty text";
                    if (x != int.MinValue && y != int.MinValue)
                    {
                        SetCursorPos(x, y);
                        Thread.Sleep(15);
                        SendMouseFlag(MOUSEEVENTF_LEFTDOWN);
                        Thread.Sleep(15);
                        SendMouseFlag(MOUSEEVENTF_LEFTUP);
                        Thread.Sleep(35);
                    }
                    ShowActionOverlay("Type: " + (text.Length > 24 ? text.Substring(0, 24) + "..." : text), x, y, 0, 0, false);
                    TypeUnicodeText(text);
                    if (args != null && args.ContainsKey("enter") && Convert.ToBoolean(args["enter"]))
                    {
                        Thread.Sleep(20);
                        SendHotkey("enter");
                    }
                    Thread.Sleep(45);
                    return string.Format("OK: Typed {0} characters", text.Length);

                case "hotkey":
                case "key":
                    if (string.IsNullOrEmpty(keys)) return "ERROR: hotkey requires keys (e.g. ctrl+s, enter)";
                    ShowActionOverlay("Hotkey: " + keys, int.MinValue, int.MinValue, 0, 0, false);
                    SendHotkey(keys);
                    Thread.Sleep(50);
                    return "OK: Sent hotkey " + keys;

                case "focus_window":
                    if (string.IsNullOrEmpty(window)) return "ERROR: focus_window requires window title substring";
                    foreach (var w in GetVisibleWindows())
                    {
                        if (w.Title.IndexOf(window, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            w.ProcessName.IndexOf(window, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            ForceForegroundWindow(w.Handle);
                            EnsureWindowOnPrimaryScreen(w.Handle);
                            return string.Format("OK: Focused \"{0}\" [{1}]", w.Title, w.ProcessName);
                        }
                    }
                    return "ERROR: No visible window matching: " + window;

                case "wait":
                    int ms = delta > 0 ? Math.Min(10000, delta) : 1000;
                    Thread.Sleep(ms);
                    return string.Format("OK: Waited {0} ms", ms);

                default:
                    return "ERROR: Unknown desktop_action: " + action;
            }
        }

        private sealed class ActionHudForm : Form
        {
            private string _label = "";
            private int _ax, _ay, _bx, _by;
            private bool _isDrag;
            private readonly System.Windows.Forms.Timer _hideTimer;

            public ActionHudForm()
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                BackColor = Color.FromArgb(255, 0, 255);
                TransparencyKey = Color.FromArgb(255, 0, 255);
                DoubleBuffered = true;
                Rectangle vs = SystemInformation.VirtualScreen;
                Bounds = vs;
                _hideTimer = new System.Windows.Forms.Timer { Interval = 550 };
                _hideTimer.Tick += delegate { _hideTimer.Stop(); Hide(); };
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x08000000; // WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                    return cp;
                }
            }

            public void Flash(string label, int x, int y, int x2, int y2, bool isDrag)
            {
                _label = label ?? "";
                _ax = x; _ay = y; _bx = x2; _by = y2; _isDrag = isDrag;
                if (!Visible) Show();
                Invalidate();
                _hideTimer.Stop();
                _hideTimer.Start();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle vs = SystemInformation.VirtualScreen;

                if (_ax != int.MinValue && _ay != int.MinValue)
                {
                    int px = _ax - vs.Left;
                    int py = _ay - vs.Top;
                    using (Pen pOuter = new Pen(Color.FromArgb(16, 163, 127), 3f))
                    using (Pen pInner = new Pen(Color.White, 1.5f))
                    {
                        g.DrawEllipse(pOuter, px - 16, py - 16, 32, 32);
                        g.DrawEllipse(pInner, px - 6, py - 6, 12, 12);
                    }
                    if (_isDrag && _bx != int.MinValue && _by != int.MinValue)
                    {
                        int px2 = _bx - vs.Left;
                        int py2 = _by - vs.Top;
                        using (Pen pLine = new Pen(Color.FromArgb(16, 163, 127), 2.5f))
                        {
                            pLine.DashStyle = DashStyle.Dash;
                            g.DrawLine(pLine, px, py, px2, py2);
                            g.DrawEllipse(pLine, px2 - 12, py2 - 12, 24, 24);
                        }
                    }
                }

                // Bottom-center HUD pill on primary screen
                Rectangle prim = Screen.PrimaryScreen.Bounds;
                string txt = "⚡ AI: " + _label + "   (Esc — стоп)";
                using (Font f = new Font("Segoe UI", 10.5f, FontStyle.Bold))
                {
                    SizeF sz = g.MeasureString(txt, f);
                    int pw = (int)sz.Width + 28;
                    int ph = 34;
                    int rx = (prim.Left - vs.Left) + (prim.Width - pw) / 2;
                    int ry = (prim.Bottom - vs.Top) - 62;
                    using (SolidBrush bg = new SolidBrush(Color.FromArgb(24, 24, 29)))
                    using (Pen brd = new Pen(Color.FromArgb(16, 163, 127), 1.5f))
                    using (SolidBrush fg = new SolidBrush(Color.White))
                    {
                        g.FillRectangle(bg, rx, ry, pw, ph);
                        g.DrawRectangle(brd, rx, ry, pw, ph);
                        g.DrawString(txt, f, fg, rx + 14, ry + 7);
                    }
                }
            }
        }

        private static ActionHudForm _hudForm;
        private static readonly object _hudLock = new object();

        private static void ShowActionOverlay(string label, int x, int y, int x2, int y2, bool isDrag)
        {
            try
            {
                lock (_hudLock)
                {
                    if (_hudForm == null)
                    {
                        var ready = new ManualResetEventSlim(false);
                        var t = new Thread(delegate()
                        {
                            _hudForm = new ActionHudForm();
                            var h = _hudForm.Handle;
                            ready.Set();
                            Application.Run();
                        });
                        t.IsBackground = true;
                        t.SetApartmentState(ApartmentState.STA);
                        t.Start();
                        ready.Wait(600);
                    }
                }
                if (_hudForm != null && _hudForm.IsHandleCreated)
                {
                    _hudForm.BeginInvoke(new Action(delegate() { _hudForm.Flash(label, x, y, x2, y2, isDrag); }));
                }
            }
            catch { }
        }

        private static string FormatActionResult(string verb, int x, int y)
        {
            POINT cur;
            int cx = x, cy = y;
            if (GetCursorPos(out cur)) { cx = cur.X; cy = cur.Y; }
            string fgTitle = "";
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero)
                {
                    StringBuilder sb = new StringBuilder(256);
                    GetWindowText(fg, sb, 256);
                    fgTitle = sb.ToString().Trim();
                }
            }
            catch { }
            return string.IsNullOrEmpty(fgTitle)
                ? string.Format("OK: {0} at ({1}, {2})", verb, cx, cy)
                : string.Format("OK: {0} at ({1}, {2}) [active_window=\"{3}\"]", verb, cx, cy, fgTitle);
        }

        private static bool TryFindUiElementCenter(string query, out int cx, out int cy, out string matchedName)
        {
            cx = 0; cy = 0; matchedName = "";
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            int outX = 0, outY = 0;
            string outName = "";
            bool found = false;
            var th = new Thread(delegate()
            {
                try
                {
                    AutomationElement root = AutomationElement.FromHandle(fg);
                    if (root == null) return;
                    AutomationElementCollection all = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                    foreach (AutomationElement el in all)
                    {
                        try
                        {
                            if (el.Current.IsOffscreen) continue;
                            string nm = (el.Current.Name ?? "").Trim();
                            if (string.IsNullOrEmpty(nm)) continue;
                            if (nm.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                System.Windows.Rect r = el.Current.BoundingRectangle;
                                if (r.IsEmpty || r.Width < 4 || r.Height < 4) continue;
                                outX = (int)Math.Round(r.Left + r.Width / 2.0);
                                outY = (int)Math.Round(r.Top + r.Height / 2.0);
                                outName = nm;
                                found = true;
                                break;
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            });
            th.IsBackground = true;
            th.SetApartmentState(ApartmentState.MTA);
            th.Start();
            if (!th.Join(1400)) { try { th.Abort(); } catch { } }
            cx = outX; cy = outY; matchedName = outName;
            return found;
        }

        private static void SendMouseFlag(uint flags)
        {
            INPUT[] inp = new INPUT[1];
            inp[0].type = INPUT_MOUSE;
            inp[0].U.mi.dwFlags = flags;
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendMouseWheel(int wheelDelta)
        {
            INPUT[] inp = new INPUT[1];
            inp[0].type = INPUT_MOUSE;
            inp[0].U.mi.dwFlags = MOUSEEVENTF_WHEEL;
            inp[0].U.mi.mouseData = unchecked((uint)wheelDelta);
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void TypeUnicodeText(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r') continue;
                if (ch == '\n')
                {
                    SendVk(0x0D, false);
                    SendVk(0x0D, true);
                    continue;
                }
                if (ch == '\t')
                {
                    SendVk(0x09, false);
                    SendVk(0x09, true);
                    continue;
                }
                INPUT[] seq = new INPUT[2];
                seq[0].type = INPUT_KEYBOARD;
                seq[0].U.ki.wVk = 0;
                seq[0].U.ki.wScan = ch;
                seq[0].U.ki.dwFlags = KEYEVENTF_UNICODE;

                seq[1].type = INPUT_KEYBOARD;
                seq[1].U.ki.wVk = 0;
                seq[1].U.ki.wScan = ch;
                seq[1].U.ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;

                SendInput(2, seq, Marshal.SizeOf(typeof(INPUT)));
                Thread.Sleep(4);
            }
        }

        private static void SendVk(ushort vk, bool keyUp)
        {
            INPUT[] inp = new INPUT[1];
            inp[0].type = INPUT_KEYBOARD;
            inp[0].U.ki.wVk = vk;
            inp[0].U.ki.dwFlags = keyUp ? KEYEVENTF_KEYUP : 0u;
            if (vk == 0x25 || vk == 0x26 || vk == 0x27 || vk == 0x28 ||
                vk == 0x2D || vk == 0x2E || vk == 0x24 || vk == 0x23 ||
                vk == 0x21 || vk == 0x22)
            {
                inp[0].U.ki.dwFlags |= KEYEVENTF_EXTENDEDKEY;
            }
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        private static void SendHotkey(string keys)
        {
            string[] parts = keys.Split(new char[] { '+', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var vks = new List<ushort>();
            foreach (string raw in parts)
            {
                ushort vk = ParseVirtualKey(raw.Trim().ToLowerInvariant());
                if (vk != 0) vks.Add(vk);
            }
            if (vks.Count == 0) return;
            foreach (ushort vk in vks) { SendVk(vk, false); Thread.Sleep(15); }
            Thread.Sleep(35);
            for (int i = vks.Count - 1; i >= 0; i--) { SendVk(vks[i], true); Thread.Sleep(15); }
        }

        private static ushort ParseVirtualKey(string k)
        {
            switch (k)
            {
                case "ctrl": case "control": return 0x11;
                case "shift": return 0x10;
                case "alt": return 0x12;
                case "win": case "lwin": return 0x5B;
                case "enter": case "return": return 0x0D;
                case "esc": case "escape": return 0x1B;
                case "tab": return 0x09;
                case "space": return 0x20;
                case "backspace": case "bs": return 0x08;
                case "del": case "delete": return 0x2E;
                case "ins": case "insert": return 0x2D;
                case "home": return 0x24;
                case "end": return 0x23;
                case "pgup": case "pageup": return 0x21;
                case "pgdn": case "pagedown": return 0x22;
                case "left": return 0x25;
                case "up": return 0x26;
                case "right": return 0x27;
                case "down": return 0x28;
                case "f1": return 0x70; case "f2": return 0x71; case "f3": return 0x72; case "f4": return 0x73;
                case "f5": return 0x74; case "f6": return 0x75; case "f7": return 0x76; case "f8": return 0x77;
                case "f9": return 0x78; case "f10": return 0x79; case "f11": return 0x7A; case "f12": return 0x7B;
            }
            if (k.Length == 1)
            {
                char c = k[0];
                if (c >= 'a' && c <= 'z') return (ushort)(c - 'a' + 0x41);
                if (c >= '0' && c <= '9') return (ushort)c;
                short res = VkKeyScan(c);
                if (res != -1) return (ushort)(res & 0xFF);
            }
            return 0;
        }

        // --- Visible GUI App Launching (#7) ---
        public static string ResolveKnownApp(string target, string cwd)
        {
            if (string.IsNullOrEmpty(target)) return target;
            if (!string.IsNullOrEmpty(cwd))
            {
                string inCwd = Path.Combine(cwd, target);
                if (File.Exists(inCwd) || Directory.Exists(inCwd)) return inCwd;
            }
            string low = target.ToLowerInvariant().Trim();
            if (low == "blender" || low == "blender.exe")
            {
                string steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    @"Steam\steamapps\common\Blender\blender.exe");
                if (File.Exists(steam)) return steam;
                string blenderRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Blender Foundation");
                if (Directory.Exists(blenderRoot))
                {
                    string[] installs = Directory.GetDirectories(blenderRoot);
                    Array.Sort(installs, StringComparer.OrdinalIgnoreCase);
                    for (int i = installs.Length - 1; i >= 0; i--)
                    {
                        string candidate = Path.Combine(installs[i], "blender.exe");
                        if (File.Exists(candidate)) return candidate;
                    }
                }
            }
            return target;
        }

        public static string OpenAppVisibly(string target, string args, string cwd)
        {
            if (string.IsNullOrWhiteSpace(target)) return "ERROR: target is required";
            string resolved = ResolveKnownApp(target.Trim(), cwd);

            var before = new HashSet<IntPtr>();
            foreach (var w in GetVisibleWindows()) before.Add(w.Handle);

            var psi = new ProcessStartInfo();
            psi.FileName = resolved;
            psi.Arguments = args ?? "";
            if (!string.IsNullOrEmpty(cwd) && Directory.Exists(cwd)) psi.WorkingDirectory = cwd;
            psi.UseShellExecute = true;
            psi.WindowStyle = ProcessWindowStyle.Normal;

            Process p = Process.Start(psi);

            // Wait briefly for window to appear on user's primary desktop and pull it forward
            IntPtr foundHwnd = IntPtr.Zero;
            string foundTitle = "";
            for (int i = 0; i < 18; i++)
            {
                Thread.Sleep(200);
                if (p != null && !p.HasExited)
                {
                    try
                    {
                        p.Refresh();
                        if (p.MainWindowHandle != IntPtr.Zero)
                        {
                            foundHwnd = p.MainWindowHandle;
                            foundTitle = p.MainWindowTitle;
                            break;
                        }
                    }
                    catch { }
                }
                foreach (var w in GetVisibleWindows())
                {
                    if (!before.Contains(w.Handle))
                    {
                        foundHwnd = w.Handle;
                        foundTitle = w.Title;
                        break;
                    }
                }
                if (foundHwnd != IntPtr.Zero) break;
            }

            if (foundHwnd != IntPtr.Zero)
            {
                EnsureWindowOnPrimaryScreen(foundHwnd);
                ForceForegroundWindow(foundHwnd);
                return string.Format("OK: Launched \"{0}\" visibly on desktop (window: \"{1}\")", resolved, foundTitle);
            }
            return string.Format("OK: Launched \"{0}\" (UseShellExecute=true, Normal window)", resolved);
        }

        // --- Safe Command Runner (#3 & #7) ---
        public static string RunCommandSafe(string command, string cwd, int timeoutSec)
        {
            if (string.IsNullOrWhiteSpace(command)) return "ERROR: Empty command";
            if (timeoutSec <= 0) timeoutSec = 60;
            if (timeoutSec > 300) timeoutSec = 300;

            // Detect direct blocking GUI exe call (like bare "blender" without -b/--help/--version/Start-Process)
            string trimmed = command.Trim();
            string low = trimmed.ToLowerInvariant();
            if ((low.StartsWith("blender") || low.Contains("\\blender.exe")) &&
                !low.Contains("-b") && !low.Contains("--background") &&
                !low.Contains("--version") && !low.Contains("--help") &&
                !low.Contains("start-process"))
            {
                string resolved = ResolveKnownApp("blender", cwd);
                return OpenAppVisibly(resolved, "", cwd);
            }

            // Use UTF-8 and expose the locally installed Blender if it is outside PATH.
            string blenderPath = ResolveKnownApp("blender", cwd);
            string prelude =
                "$ProgressPreference = 'SilentlyContinue'\n" +
                "try { [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false); $OutputEncoding = [Console]::OutputEncoding } catch {}\n";
            if (Path.IsPathRooted(blenderPath) && File.Exists(blenderPath))
                prelude += "if (-not (Get-Command blender -ErrorAction SilentlyContinue)) { Set-Alias blender '" +
                    blenderPath.Replace("'", "''") + "' }\n";

            string fullScript = prelude + command;
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(fullScript));

            var psi = new ProcessStartInfo();
            psi.FileName = "powershell.exe";
            psi.Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            if (!string.IsNullOrEmpty(cwd) && Directory.Exists(cwd)) psi.WorkingDirectory = cwd;

            var sbOut = new StringBuilder();
            object outLock = new object();

            using (var proc = new Process())
            {
                proc.StartInfo = psi;
                proc.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (outLock) { if (sbOut.Length < 40000) sbOut.AppendLine(e.Data); }
                };
                proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (outLock) { if (sbOut.Length < 40000) sbOut.AppendLine(e.Data); }
                };

                proc.Start();
                try { proc.StandardInput.Close(); } catch { }
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                bool finished = proc.WaitForExit(timeoutSec * 1000);
                if (!finished)
                {
                    try { KillProcessTree(proc.Id); } catch { }
                    lock (outLock)
                    {
                        sbOut.AppendFormat("\n[TIMEOUT after {0}s — process terminated. Tip: for GUI apps use open_app, for long background jobs redirect output and return immediately.]", timeoutSec);
                    }
                }
                else
                {
                    proc.WaitForExit(); // flush async output buffers
                }
            }

            string res;
            lock (outLock) { res = sbOut.ToString(); }
            if (string.IsNullOrWhiteSpace(res)) res = "(no output)";
            if (res.Length > 12000) res = res.Substring(0, 12000) + "\n...(truncated)";
            return res;
        }

        public static void KillProcessTree(int pid)
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo
                {
                    FileName = "taskkill.exe",
                    Arguments = "/T /F /PID " + pid,
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                if (p != null) p.WaitForExit(3000);
            }
            catch { }
        }

        private static string GetStr(Dictionary<string, object> d, string k)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null) return v.ToString();
            return "";
        }

        private static int GetInt(Dictionary<string, object> d, string k, int def)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null)
            {
                int r;
                if (v is int) return (int)v;
                if (v is double) return (int)Math.Round((double)v);
                if (v is decimal) return (int)Math.Round((decimal)v);
                if (int.TryParse(v.ToString(), out r)) return r;
            }
            return def;
        }
    }
}

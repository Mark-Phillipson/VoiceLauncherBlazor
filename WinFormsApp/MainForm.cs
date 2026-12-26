using Blazored.Modal;
using Blazored.Toast;
using DataAccessLibrary.Models;
using DataAccessLibrary.Repositories;
using DataAccessLibrary.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebView.WindowsForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using RazorClassLibrary;
using RazorClassLibrary.Services;
using SampleApplication.Repositories;
using SampleApplication.Services;
using VoiceLauncher.Repositories;
using VoiceLauncher.Services;
using System.Runtime.Versioning;
using System.Threading;
using System.Diagnostics;
using System.IO;
using Microsoft.Web.WebView2.Core;
using Microsoft.Data.Sqlite;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Windows.Forms;
using System.IO.Pipes;
using System.Text;

namespace WinFormsApp
{
    [SupportedOSPlatform("windows")]
    public partial class MainForm : Form
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);
        private const int SW_RESTORE = 9;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SetActiveWindow(IntPtr hWnd);

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_SHOWWINDOW = 0x0040;

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private bool _reallyExit = false;
        private ContextMenuStrip contextMenu;
        private NotifyIcon notifyIcon;
        private bool launchSearchMode;
        private CancellationTokenSource _pipeServerCts = new();
        private string? _lastLaunchArgs;
        private ClipboardWindowForm? _clipboardWindow;
        private CalculatorWindowForm? _calculatorWindow;
        private AIChatWindowForm? _aiChatWindow;
        private SnippetsWindowForm? _snippetsWindow;
        private DisplayWindowForm? _displayWindow;
        private string? _displaySearchTerm;
        private TalonWindowForm? _talonWindow;
        private FolderWalkerWindowForm? _folderWalkerWindow;
        private SpeechFileSearchWindowForm? _speechFileSearchWindow;
        private string? _talonSearchTerm;
        private LauncherWindowForm? _launcherWindow;
        private GlobalWindowForm? _globalWindow;
        private string? _launcherLaunchArguments;
        private bool _startupClipboardLaunchHandled;

        public static event EventHandler<LaunchArgumentsEventArgs>? LaunchArgumentsReceived;

        public MainForm(bool launchSearchMode = false)
        {
            this.launchSearchMode = launchSearchMode;
            InitializeComponent();
            InitializeLaunchToolbarButtons();

            // Initialize NotifyIcon - prefer the MCP/branding image if available, then Microphone.ico, then embedded app icon
            Icon? trayIcon = null;
            try
            {
                var basePath = AppDomain.CurrentDomain.BaseDirectory ?? string.Empty;
                var mcpPath = Path.Combine(basePath, "wwwroot", "images", "MCP_Logo.png");
                var micPath = Path.Combine(basePath, "wwwroot", "images", "Microphone.ico");

                // Prefer the MCP logo PNG (convert to icon at runtime)
                if (File.Exists(mcpPath))
                {
                    try
                    {
                        using var bmp = new Bitmap(mcpPath);
                        IntPtr hIcon = bmp.GetHicon();
                        try
                        {
                            using var iconFromHandle = Icon.FromHandle(hIcon);
                            trayIcon = (Icon)iconFromHandle.Clone();
                            try { this.Icon = (Icon)trayIcon.Clone(); } catch { }
                        }
                        finally
                        {
                            DestroyIcon(hIcon);
                        }
                    }
                    catch { }
                }

                // Fall back to a dedicated .ico in wwwroot
                if (trayIcon == null && File.Exists(micPath))
                {
                    try
                    {
                        trayIcon = new Icon(micPath);
                        try { this.Icon = (Icon)trayIcon.Clone(); } catch { }
                    }
                    catch { }
                }

                // Embedded resource (project EmbeddedResource)
                if (trayIcon == null)
                {
                    try
                    {
                        var asm = Assembly.GetExecutingAssembly();
                        using var rs = asm.GetManifestResourceStream("WinFormsApp.TempestRising.ico");
                        if (rs != null)
                        {
                            trayIcon = new Icon(rs);
                            try { this.Icon = (Icon)trayIcon.Clone(); } catch { }
                        }
                    }
                    catch { }
                }

                // Final fallbacks
                if (trayIcon == null)
                {
                    try { trayIcon = this.Icon; } catch { }
                }
                if (trayIcon == null)
                {
                    try { trayIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                }

                notifyIcon = new NotifyIcon
                {
                    Icon = trayIcon ?? SystemIcons.Application,
                    Visible = true,
                    Text = "Blazor Hybrid Voice Admin"
                };
            }
            catch
            {
                // Ensure notify icon exists even if icon loading fails
                notifyIcon = new NotifyIcon
                {
                    Icon = SystemIcons.Application,
                    Visible = true,
                    Text = "Blazor Hybrid Voice Admin"
                };
            }
            notifyIcon.MouseClick += NotifyIcon_MouseClick!;
            notifyIcon.BalloonTipClicked += NotifyIcon_BalloonTipClicked!;

            // Initialize ContextMenu with icons (touch/eye-tracking friendly)
            contextMenu = new ContextMenuStrip();
            // Show images in the left margin so captions and icons line up vertically
            contextMenu.ShowImageMargin = true;
            contextMenu.ImageScalingSize = new Size(24, 24);
            contextMenu.Font = new Font("Segoe UI", 14F, FontStyle.Regular);
            contextMenu.RenderMode = ToolStripRenderMode.System;

            // Local helper to scale an Icon into a transparent Bitmap of the requested size
            Bitmap ScaleIconToBitmap(Icon icon, Size size)
            {
                var bmp = new Bitmap(size.Width, size.Height);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.DrawIcon(icon, new Rectangle(0, 0, size.Width, size.Height));
                }
                return bmp;
            }

            var imgSize = contextMenu.ImageScalingSize;
            // Reserve space for the image column (margin). Add a small gap for padding.
            int imgColumnWidth = contextMenu.ShowImageMargin ? imgSize.Width + 12 : imgSize.Width;
            Bitmap exitBmp = ScaleIconToBitmap(SystemIcons.Error, imgSize);

            // Helper to compute a touch-friendly width so text is visible
            int ComputeMenuItemWidth(string text, Font font, int imgWidth, Padding pad)
            {
                var textSize = TextRenderer.MeasureText(text, font);
                // extra space for margins and comfortable touch target
                return Math.Max(240, textSize.Width + imgWidth + pad.Left + pad.Right + 48);
            }

            var defaultPadding = new Padding(12, 4, 12, 4);
            int menuWidth = ComputeMenuItemWidth("Speech File Search", contextMenu.Font, imgColumnWidth, defaultPadding);
            int menuItemHeight = Math.Max(40, imgSize.Height + defaultPadding.Top + defaultPadding.Bottom);

            void AddWindowMenuItem(string text, Action openWindow)
            {
                var sourceButton = launchToolbar.Controls
                    .OfType<Button>()
                    .First(button => string.Equals(button.AccessibleName, text, StringComparison.Ordinal));
                var itemIcon = sourceButton.Image is null
                    ? null
                    : new Bitmap(sourceButton.Image);
                var item = new ToolStripMenuItem(text, itemIcon, (_, _) => openWindow())
                {
                    Padding = defaultPadding,
                    TextImageRelation = TextImageRelation.ImageBeforeText,
                    AutoSize = false,
                    Size = new Size(menuWidth, menuItemHeight),
                    TextAlign = ContentAlignment.MiddleLeft
                };
                item.ImageScaling = ToolStripItemImageScaling.None;
                item.ImageAlign = ContentAlignment.MiddleCenter;
                contextMenu.Items.Add(item);
            }

            AddWindowMenuItem("Folder Walker", ShowFolderWalkerWindow);
            AddWindowMenuItem("Speech File Search", () => ShowSpeechFileSearchWindow());
            AddWindowMenuItem("Global Search", ShowGlobalWindow);
            AddWindowMenuItem("Display Search", () => ShowDisplayWindow());
            AddWindowMenuItem("Talon Search", () => ShowTalonWindow());
            AddWindowMenuItem("Snippets", () => ShowSnippetsWindow());
            AddWindowMenuItem("Launcher", () => ShowLauncherWindow());
            AddWindowMenuItem("Clipboard", ShowClipboardWindow);
            AddWindowMenuItem("Calculator", ShowCalculatorWindow);
            AddWindowMenuItem("AI Chat", ShowAIChatWindow);

            var exitItem = new ToolStripMenuItem("Exit", exitBmp, (s, e) => ExitApplication())
            {
                Padding = defaultPadding,
                TextImageRelation = TextImageRelation.ImageBeforeText,
                AutoSize = false,
                Size = new Size(menuWidth, menuItemHeight),
                TextAlign = ContentAlignment.MiddleLeft
            };
            exitItem.ImageScaling = ToolStripItemImageScaling.None;
            exitItem.ImageAlign = ContentAlignment.MiddleCenter;
            contextMenu.Items.Insert(0, exitItem);
            contextMenu.Items.Insert(1, new ToolStripSeparator());
            notifyIcon.ContextMenuStrip = contextMenu;

            // Handle Form events
            this.FormClosing += MainForm_FormClosing!;
            this.Resize += MainForm_Resize!;
            InitializeServices();
        }

        private void InitializeLaunchToolbarButtons()
        {
            launchToolbar.Controls.AddRange(new Control[]
            {
                CreateToolButton("&Folder Walker", "Search and select folders on a drive", "folder", "F", ShowFolderWalkerWindow),
                CreateToolButton("&Speech File Search", "Search files by voice or text", "speech-search", "S", () => ShowSpeechFileSearchWindow()),
                CreateToolButton("&Global Search", "Open Global Search", "global-search", "G", ShowGlobalWindow),
                CreateToolButton("&Display Search", "Open Display Value Search", "display", "D", () => ShowDisplayWindow()),
                CreateToolButton("&Talon Search", "Search Talon voice commands", "talon", "T", () => ShowTalonWindow()),
                CreateToolButton("S&nippets", "Open Snippets", "snippets", "N", () => ShowSnippetsWindow()),
                CreateToolButton("&Launcher", "Open the application launcher", "launcher", "L", () => ShowLauncherWindow()),
                CreateToolButton("&Clipboard", "Open Clipboard History", "clipboard", "C", ShowClipboardWindow),
                CreateToolButton("C&alculator", "Open Calculator", "calculator", "A", ShowCalculatorWindow),
                CreateToolButton("AI C&hat", "Open AI Chat", "ai-chat", "H", ShowAIChatWindow)
            });
        }

        private static Bitmap CreateToolIcon(string iconKind)
        {
            var icon = new Bitmap(28, 28);
            using var graphics = Graphics.FromImage(icon);
            using var pen = new Pen(Color.FromArgb(173, 181, 189), 1.8F)
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Round
            };
            using var fill = new SolidBrush(Color.FromArgb(173, 181, 189));
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            void DrawLines(params Point[] points) => graphics.DrawLines(pen, points);
            void DrawLine(int x1, int y1, int x2, int y2) => graphics.DrawLine(pen, x1, y1, x2, y2);

            switch (iconKind)
            {
                case "folder":
                    DrawLines(new Point(3, 7), new Point(10, 7), new Point(12, 10), new Point(25, 10), new Point(23, 21), new Point(3, 21), new Point(3, 7));
                    DrawLine(3, 10, 25, 10);
                    break;
                case "speech-search":
                    DrawLines(new Point(4, 3), new Point(17, 3), new Point(20, 6), new Point(20, 12));
                    DrawLines(new Point(4, 3), new Point(4, 24), new Point(12, 24));
                    DrawLine(17, 3, 17, 7);
                    DrawLine(17, 7, 20, 7);
                    graphics.DrawEllipse(pen, 12, 12, 10, 10);
                    DrawLine(20, 20, 25, 25);
                    break;
                case "global-search":
                    graphics.DrawEllipse(pen, 2, 2, 18, 18);
                    graphics.DrawArc(pen, 7, 2, 8, 18, 90, 180);
                    graphics.DrawArc(pen, 7, 2, 8, 18, 270, 180);
                    DrawLine(3, 11, 19, 11);
                    graphics.DrawEllipse(pen, 17, 17, 7, 7);
                    DrawLine(22, 22, 26, 26);
                    break;
                case "display":
                    graphics.DrawRectangle(pen, 2, 4, 20, 14);
                    DrawLine(12, 18, 12, 23);
                    DrawLine(7, 24, 17, 24);
                    DrawLine(6, 8, 12, 8);
                    DrawLine(6, 12, 18, 12);
                    break;
                case "talon":
                    graphics.DrawEllipse(pen, 10, 2, 8, 15);
                    graphics.DrawArc(pen, 5, 6, 18, 16, 0, 180);
                    DrawLine(14, 22, 14, 25);
                    DrawLine(10, 25, 18, 25);
                    break;
                case "snippets":
                    using (var iconFont = new Font("Segoe UI", 17F, FontStyle.Bold, GraphicsUnit.Pixel))
                        graphics.DrawString("{ }", iconFont, fill, new PointF(1, 2));
                    break;
                case "launcher":
                    graphics.DrawRectangle(pen, 3, 3, 8, 8);
                    graphics.DrawRectangle(pen, 16, 3, 8, 8);
                    graphics.DrawRectangle(pen, 3, 16, 8, 8);
                    graphics.DrawRectangle(pen, 16, 16, 8, 8);
                    break;
                case "clipboard":
                    graphics.DrawRectangle(pen, 5, 5, 18, 20);
                    graphics.DrawRectangle(pen, 10, 2, 8, 6);
                    DrawLine(9, 11, 19, 11);
                    DrawLine(9, 15, 19, 15);
                    DrawLine(9, 19, 16, 19);
                    break;
                case "calculator":
                    graphics.DrawRectangle(pen, 5, 2, 18, 24);
                    graphics.DrawRectangle(pen, 8, 5, 12, 5);
                    for (var row = 0; row < 3; row++)
                    for (var column = 0; column < 2; column++)
                        graphics.FillRectangle(fill, 8 + column * 7, 13 + row * 4, 3, 2);
                    break;
                case "ai-chat":
                    DrawLines(new Point(3, 4), new Point(24, 4), new Point(24, 19), new Point(12, 19), new Point(6, 25), new Point(6, 19), new Point(3, 19), new Point(3, 4));
                    DrawLine(8, 10, 19, 10);
                    DrawLine(8, 14, 16, 14);
                    break;
            }

            return icon;
        }

        private Button CreateToolButton(string text, string description, string iconKind, string accelerator, Action openWindow)
        {
            var icon = CreateToolIcon(iconKind);
            var buttonFont = new Font("Segoe UI", 9F, FontStyle.Regular);
            var buttonText = text.Replace("&", "");
            var buttonWidth = Math.Max(112, TextRenderer.MeasureText(buttonText, buttonFont).Width + 16);
            var button = new Button
            {
                AccessibleName = buttonText,
                AccessibleDescription = description + ". Keyboard shortcut: Alt+" + accelerator + ".",
                AutoSize = false,
                BackColor = Color.FromArgb(33, 37, 41),
                FlatStyle = FlatStyle.Flat,
                Font = buttonFont,
                ForeColor = Color.FromArgb(173, 181, 189),
                Image = icon,
                ImageAlign = ContentAlignment.TopCenter,
                Margin = new Padding(3),
                Padding = new Padding(4, 4, 4, 4),
                Size = new Size(buttonWidth, 72),
                Text = text,
                TextAlign = ContentAlignment.BottomCenter,
                TextImageRelation = TextImageRelation.ImageAboveText,
                UseMnemonic = true,
                UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = Color.FromArgb(108, 117, 125);
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.MouseOverBackColor = Color.FromArgb(52, 58, 64);
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(73, 80, 87);
            button.Click += (_, _) =>
            {
                // Keep the launcher out of the way whenever a toolbar action is selected.
                // It can be reopened at any time using the voice command.
                Hide();
                openWindow();
            };
            button.Disposed += (_, _) =>
            {
                icon.Dispose();
                buttonFont.Dispose();
            };
            return button;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            if (_startupClipboardLaunchHandled)
                return;

            var startupArguments = string.Join("|", Environment.GetCommandLineArgs().Skip(1));
            var launchClipboard = IsClipboardLaunchRequest(startupArguments);
            var launchCalculator = IsCalculatorLaunchRequest(startupArguments);
            var launchAIChat = IsAIChatLaunchRequest(startupArguments);
            var launchSnippets = IsSnippetsLaunchRequest(startupArguments);
            var launchTalon = IsTalonLaunchRequest(startupArguments);
            var launchSpeechFileSearch = IsSpeechFileSearchLaunchRequest(startupArguments);
            var launchFolderWalker = IsFolderWalkerLaunchRequest(startupArguments);
            var launchLauncher = IsLauncherLaunchRequest(startupArguments);
            // The previous default view was Global Search, so preserve that startup behaviour
            // while hosting it in its own top-level window.
            var launchGlobal = string.IsNullOrWhiteSpace(startupArguments) || IsGlobalSearchLaunchRequest(startupArguments);
            var launchDisplay = !launchTalon && !launchLauncher && !launchGlobal && IsDisplaySearchRequest(startupArguments);
            if (!launchClipboard && !launchCalculator && !launchAIChat && !launchSnippets && !launchDisplay && !launchTalon && !launchSpeechFileSearch && !launchFolderWalker && !launchLauncher && !launchGlobal)
                return;

            _startupClipboardLaunchHandled = true;
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed || Disposing)
                    return;

                // Hide the launcher before activating a tool window so the
                // launching application remains behind it in the Alt+Tab order.
                Hide();
                if (launchClipboard)
                    ShowClipboardWindow();
                else if (launchCalculator)
                    ShowCalculatorWindow();
                else if (launchAIChat)
                    ShowAIChatWindow();
                else if (launchTalon)
                    ShowTalonWindow(startupArguments);
                else if (launchSpeechFileSearch)
                    ShowSpeechFileSearchWindow();
                else if (launchFolderWalker)
                    ShowFolderWalkerWindow();
                else if (launchLauncher)
                    ShowLauncherWindow(startupArguments);
                else if (launchGlobal)
                    ShowGlobalWindow();
                else if (launchDisplay)
                    ShowDisplayWindow(startupArguments);
                else
                    ShowSnippetsWindow(startupArguments);
            }));
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            var screen = Screen.PrimaryScreen;
            if (screen != null)
            {
                var workingArea = screen.WorkingArea;
                var width = Math.Min(1320, workingArea.Width);
                var toolbarSize = launchToolbar.GetPreferredSize(new Size(width, 0));

                ClientSize = new Size(width, Math.Max(58, toolbarSize.Height));
                Location = new Point(
                    workingArea.Left + (workingArea.Width - Width) / 2,
                    workingArea.Top + (workingArea.Height - Height) / 2);
            }

            // Start listening for launch arguments from other instances
            StartNamedPipeServer();
        }

        /// <summary>
        /// Opens the independent Clipboard History window, reusing it when already open.
        /// </summary>
        private static bool IsClipboardLaunchRequest(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return false;

            return launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').TrimStart('/').Trim())
                .Any(argument =>
                    argument.Equals("Clipboard", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("Clippy", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsAIChatLaunchRequest(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return false;

            return launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').Trim('\'').TrimStart('/').Trim())
                .Any(argument => argument.Equals("AIChat", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsCalculatorLaunchRequest(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return false;

            return launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').Trim('\'').TrimStart('/').Trim())
                .Any(argument => argument.Equals("Calculator", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsSnippetsLaunchRequest(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return false;

            return launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').Trim('\'').TrimStart('/').Trim())
                .Any(argument =>
                    argument.Equals("Snippets", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("SearchIntelliSense", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsTalonLaunchRequest(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return false;

            return launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').Trim('\'').TrimStart('/').Trim())
                .Any(argument => argument.Equals("Talon", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsFolderWalkerLaunchRequest(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return false;

            return launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').Trim('\'').TrimStart('/').Trim())
                .Any(argument =>
                    argument.Equals("FolderWalker", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("Folder Walker", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("FolderSearch", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("Folder Search", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsSpeechFileSearchLaunchRequest(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return false;

            return launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').Trim('\'').TrimStart('/').Trim())
                .Any(argument =>
                    argument.Equals("SpeechFileSearch", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("Speech File Search", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("SpeechFileManager", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("Speech File Manager", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("FileSearch", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("File Search", StringComparison.OrdinalIgnoreCase));
        }

        private static string GetTalonSearchTerm(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return string.Empty;

            var arguments = launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').Trim('\'').TrimStart('/').Trim())
                .ToArray();

            var talonIndex = Array.FindIndex(arguments,
                argument => argument.Equals("Talon", StringComparison.OrdinalIgnoreCase));

            return talonIndex >= 0 && talonIndex < arguments.Length - 1
                ? string.Join(" ", arguments.Skip(talonIndex + 1)).Replace("/", "").Trim()
                : string.Empty;
        }

        private static bool IsLauncherLaunchRequest(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return false;

            return launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').TrimStart('/').Trim())
                .Any(argument => argument.Equals("Launcher", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsGlobalSearchLaunchRequest(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return false;

            return launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').TrimStart('/').Trim())
                .Any(argument =>
                    argument.Equals("Global", StringComparison.OrdinalIgnoreCase) ||
                    argument.Equals("GlobalSearch", StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsDisplaySearchRequest(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return false;

            var arguments = launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').Trim('\'').TrimStart('/').Trim())
                .ToArray();

            if (arguments.Any(argument =>
                argument.Equals("Talon", StringComparison.OrdinalIgnoreCase)))
                return false;

            if (arguments.Any(argument =>
                argument.Equals("Display", StringComparison.OrdinalIgnoreCase) ||
                argument.Equals("DisplayValueSearch", StringComparison.OrdinalIgnoreCase)))
                return true;

            if (arguments.Length >= 2 &&
                arguments[0].Equals("search", StringComparison.OrdinalIgnoreCase))
                return true;

            return arguments.Length >= 3 &&
                arguments[1].Equals("search", StringComparison.OrdinalIgnoreCase) &&
                !arguments[0].Equals("SearchIntelliSense", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetDisplaySearchTerm(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return string.Empty;

            var arguments = launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').Trim('\'').TrimStart('/').Trim())
                .ToArray();

            var searchIndex = arguments.Length >= 2 &&
                arguments[0].Equals("search", StringComparison.OrdinalIgnoreCase)
                    ? 0
                    : arguments.Length >= 3 &&
                      arguments[1].Equals("search", StringComparison.OrdinalIgnoreCase) &&
                      !arguments[0].Equals("SearchIntelliSense", StringComparison.OrdinalIgnoreCase)
                        ? 1
                        : -1;

            return searchIndex >= 0
                ? string.Join(" ", arguments.Skip(searchIndex + 1))
                : string.Empty;
        }

        private static bool IsSnippetSearchRequest(string? launchArguments)
        {
            if (string.IsNullOrWhiteSpace(launchArguments))
                return false;

            return launchArguments
                .Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(argument => argument.Trim().Trim('"').Trim('\'').TrimStart('/').Trim())
                .Any(argument => argument.Equals("SearchIntelliSense", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Opens the independent Folder Walker window, reusing it while it remains open.
        /// </summary>
        public void ShowFolderWalkerWindow()
        {
            if (IsDisposed || Disposing)
                return;

            if (_folderWalkerWindow != null && !_folderWalkerWindow.IsDisposed)
            {
                if (_folderWalkerWindow.WindowState == FormWindowState.Minimized)
                    _folderWalkerWindow.WindowState = FormWindowState.Normal;

                if (!_folderWalkerWindow.Visible)
                    _folderWalkerWindow.Show();

                _folderWalkerWindow.BringToFront();
                _folderWalkerWindow.Activate();
                return;
            }

            var window = new FolderWalkerWindowForm();
            window.SearchFilesRequested += (_, args) => ShowSpeechFileSearchWindow(args.FolderPath);
            window.StartingLocationsRequested += (_, _) => ShowSnippetsWindow("SearchIntelliSense|Not Applicable|Folders");
            _folderWalkerWindow = window;
            window.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_folderWalkerWindow, window))
                    _folderWalkerWindow = null;
            };

            window.Show();
            window.BringToFront();
            window.Activate();
            AppendLog("Folder Walker window opened");
        }

        public void ShowSpeechFileSearchWindow(string? initialSearchRoot = null)
        {
            if (IsDisposed || Disposing)
                return;

            if (_speechFileSearchWindow != null && !_speechFileSearchWindow.IsDisposed)
            {
                if (!string.IsNullOrWhiteSpace(initialSearchRoot))
                {
                    _speechFileSearchWindow.Close();
                    _speechFileSearchWindow = null;
                }
                else
                {
                    if (_speechFileSearchWindow.WindowState == FormWindowState.Minimized)
                        _speechFileSearchWindow.WindowState = FormWindowState.Normal;

                    if (!_speechFileSearchWindow.Visible)
                        _speechFileSearchWindow.Show();

                    _speechFileSearchWindow.BringToFront();
                    _speechFileSearchWindow.Activate();
                    return;
                }
            }

            var window = new SpeechFileSearchWindowForm(initialSearchRoot);
            _speechFileSearchWindow = window;
            window.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_speechFileSearchWindow, window))
                    _speechFileSearchWindow = null;
            };

            window.Show();
            window.BringToFront();
            window.Activate();
            AppendLog("Speech File Search window opened");
        }

        public void ShowClipboardWindow()
        {
            if (IsDisposed || Disposing)
                return;

            // Keep the launcher out of the foreground/Alt+Tab order while a tool window is active.
            Hide();

            if (_clipboardWindow != null && !_clipboardWindow.IsDisposed)
            {
                if (_clipboardWindow.WindowState == FormWindowState.Minimized)
                    _clipboardWindow.WindowState = FormWindowState.Normal;

                if (!_clipboardWindow.Visible)
                    _clipboardWindow.Show();

                _clipboardWindow.BringToFront();
                _clipboardWindow.Activate();
                return;
            }

            var window = new ClipboardWindowForm();
            _clipboardWindow = window;
            window.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_clipboardWindow, window))
                    _clipboardWindow = null;
            };

            window.Show();
            window.BringToFront();
            window.Activate();
            AppendLog("Clipboard window opened");
        }

        /// <summary>
        /// Opens the independent Calculator window, reusing it when already open.
        /// </summary>
        public void ShowCalculatorWindow()
        {
            if (IsDisposed || Disposing)
                return;

            if (_calculatorWindow != null && !_calculatorWindow.IsDisposed)
            {
                if (_calculatorWindow.WindowState == FormWindowState.Minimized)
                    _calculatorWindow.WindowState = FormWindowState.Normal;

                if (!_calculatorWindow.Visible)
                    _calculatorWindow.Show();

                _calculatorWindow.BringToFront();
                _calculatorWindow.Activate();
                return;
            }

            var window = new CalculatorWindowForm();
            _calculatorWindow = window;
            window.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_calculatorWindow, window))
                    _calculatorWindow = null;
            };

            window.Show();
            window.BringToFront();
            window.Activate();
            AppendLog("Calculator window opened");
        }

        /// <summary>
        /// Opens the independent AI Chat window, reusing it when already open.
        /// </summary>
        public void ShowAIChatWindow()
        {
            if (IsDisposed || Disposing)
                return;

            if (_aiChatWindow != null && !_aiChatWindow.IsDisposed)
            {
                if (_aiChatWindow.WindowState == FormWindowState.Minimized)
                    _aiChatWindow.WindowState = FormWindowState.Normal;

                if (!_aiChatWindow.Visible)
                    _aiChatWindow.Show();

                _aiChatWindow.BringToFront();
                _aiChatWindow.Activate();
                return;
            }

            var window = new AIChatWindowForm();
            _aiChatWindow = window;
            window.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_aiChatWindow, window))
                    _aiChatWindow = null;
            };

            window.Show();
            window.BringToFront();
            window.Activate();
            AppendLog("AI Chat window opened");
        }

        /// <summary>
        /// Opens the independent Snippets window, reusing it when already open.
        /// </summary>
        public void ShowSnippetsWindow(string? launchArguments = null)
        {
            if (IsDisposed || Disposing)
                return;

            // Keep the launcher out of the foreground/Alt+Tab order while Snippets is active.
            Hide();

            if (_snippetsWindow != null && !_snippetsWindow.IsDisposed)
            {
                // A new voice search should replace the current snippet filter.
                // A plain Snippets launch simply reuses the existing window.
                if (IsSnippetSearchRequest(launchArguments))
                {
                    _snippetsWindow.Close();
                    _snippetsWindow = null;
                }
                else
                {
                    if (_snippetsWindow.WindowState == FormWindowState.Minimized)
                        _snippetsWindow.WindowState = FormWindowState.Normal;

                    if (!_snippetsWindow.Visible)
                        _snippetsWindow.Show();

                    _snippetsWindow.BringToFront();
                    _snippetsWindow.Activate();
                    return;
                }
            }

            var window = new SnippetsWindowForm(launchArguments);
            _snippetsWindow = window;
            window.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_snippetsWindow, window))
                    _snippetsWindow = null;
            };

            window.Show();
            window.BringToFront();
            window.Activate();
            AppendLog("Snippets window opened");
        }

        /// <summary>
        /// Opens Display Value Search in its own window, reusing it for ordinary launches.
        /// A new voice search replaces the existing filter.
        /// </summary>
        public void ShowDisplayWindow(string? launchArguments = null)
        {
            if (IsDisposed || Disposing)
                return;

            var isSearchRequest = IsDisplaySearchRequest(launchArguments);
            var searchTerm = isSearchRequest ? GetDisplaySearchTerm(launchArguments) : string.Empty;

            if (_displayWindow != null && !_displayWindow.IsDisposed)
            {
                // Reuse the current window for the same search, but replace it
                // when a new voice search supplies a different term.
                if (isSearchRequest &&
                    !string.Equals(_displaySearchTerm, searchTerm, StringComparison.OrdinalIgnoreCase))
                {
                    _displayWindow.Close();
                    _displayWindow = null;
                }
                else
                {
                    if (_displayWindow.WindowState == FormWindowState.Minimized)
                        _displayWindow.WindowState = FormWindowState.Normal;

                    if (!_displayWindow.Visible)
                        _displayWindow.Show();

                    _displayWindow.BringToFront();
                    _displayWindow.Activate();
                    return;
                }
            }

            var window = new DisplayWindowForm(searchTerm);
            _displayWindow = window;
            _displaySearchTerm = searchTerm;
            window.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_displayWindow, window))
                {
                    _displayWindow = null;
                    _displaySearchTerm = null;
                }
            };

            window.Show();
            window.BringToFront();
            window.Activate();
            AppendLog("Display Value Search window opened");
        }

        /// <summary>
        /// Opens Talon Voice Command Search in its own window, reusing it for repeated searches.
        /// </summary>
        public void ShowTalonWindow(string? launchArguments = null)
        {
            if (IsDisposed || Disposing)
                return;

            var searchTerm = GetTalonSearchTerm(launchArguments);

            if (_talonWindow != null && !_talonWindow.IsDisposed)
            {
                if (!string.IsNullOrWhiteSpace(searchTerm) &&
                    !string.Equals(_talonSearchTerm, searchTerm, StringComparison.OrdinalIgnoreCase))
                {
                    _talonWindow.Close();
                    _talonWindow = null;
                }
                else
                {
                    if (_talonWindow.WindowState == FormWindowState.Minimized)
                        _talonWindow.WindowState = FormWindowState.Normal;

                    if (!_talonWindow.Visible)
                        _talonWindow.Show();

                    _talonWindow.BringToFront();
                    _talonWindow.Activate();
                    return;
                }
            }

            var window = new TalonWindowForm(searchTerm);
            _talonWindow = window;
            _talonSearchTerm = searchTerm;
            window.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_talonWindow, window))
                {
                    _talonWindow = null;
                    _talonSearchTerm = null;
                }
            };

            window.Show();
            window.BringToFront();
            window.Activate();
            AppendLog("Talon Voice Command Search window opened");
        }


        /// <summary>
        /// Opens the Launcher in its own window, reusing it for the same category request.
        /// </summary>
        public void ShowLauncherWindow(string? launchArguments = null)
        {
            if (IsDisposed || Disposing)
                return;

            var normalizedArguments = launchArguments?.Trim() ?? string.Empty;

            if (_launcherWindow != null && !_launcherWindow.IsDisposed)
            {
                if (!string.IsNullOrWhiteSpace(normalizedArguments) &&
                    !string.Equals(_launcherLaunchArguments, normalizedArguments, StringComparison.OrdinalIgnoreCase))
                {
                    _launcherWindow.Close();
                    _launcherWindow = null;
                }
                else
                {
                    ShowAndActivateLauncherWindow(_launcherWindow);
                    return;
                }
            }

            var window = new LauncherWindowForm(normalizedArguments);
            _launcherWindow = window;
            _launcherLaunchArguments = normalizedArguments;
            window.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_launcherWindow, window))
                {
                    _launcherWindow = null;
                    _launcherLaunchArguments = null;
                }
            };

            ShowAndActivateLauncherWindow(window);
            AppendLog("Launcher window opened");
        }

        private static void ShowAndActivateLauncherWindow(LauncherWindowForm window)
        {
            if (window.IsDisposed || window.Disposing)
                return;

            if (window.WindowState == FormWindowState.Minimized)
                window.WindowState = FormWindowState.Normal;

            if (!window.Visible)
                window.Show();

            // Activate after the show operation has completed its current message
            // cycle. This gives WinForms/WebView2 a chance to restore the HWND first.
            window.BeginInvoke(new Action(() =>
            {
                if (window.IsDisposed || window.Disposing || !window.IsHandleCreated)
                    return;

                if (window.WindowState == FormWindowState.Minimized)
                    window.WindowState = FormWindowState.Normal;

                window.BringToFront();
                window.Activate();
            }));
        }

        /// <summary>
        /// Opens Global Search in its own window, reusing the existing window when available.
        /// </summary>
        public void ShowGlobalWindow()
        {
            if (IsDisposed || Disposing)
                return;

            if (_globalWindow != null && !_globalWindow.IsDisposed)
            {
                if (_globalWindow.WindowState == FormWindowState.Minimized)
                    _globalWindow.WindowState = FormWindowState.Normal;

                if (!_globalWindow.Visible)
                    _globalWindow.Show();

                _globalWindow.BringToFront();
                _globalWindow.Activate();
                return;
            }

            var window = new GlobalWindowForm();
            _globalWindow = window;
            window.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_globalWindow, window))
                    _globalWindow = null;
            };

            window.Show();
            window.BringToFront();
            window.Activate();
            AppendLog("Global Search window opened");
        }

        private void InitializeServices()
        {
            var services = new ServiceCollection();

            // Add core services first
            if (Program.Configuration != null)
            {
                services.AddSingleton<IConfiguration>(Program.Configuration);
            }
            services.AddMemoryCache();
            services.AddSingleton<ComponentCacheService>();
            services.AddSingleton<ApplicationMappingService>();
            // Windows integration service for hybrid Blazor
            services.AddSingleton<RazorClassLibrary.Services.IWindowsService, RazorClassLibrary.Services.WindowsService>();

            // Register this form for JSInterop
            services.AddSingleton<MainForm>(this);

            // Add database context
            var sqliteConnection = DataAccessLibrary.Configuration.DatabaseConfiguration.GetConnectionString();
            services.AddDbContextFactory<ApplicationDbContext>(options =>
                options.UseSqlite(sqliteConnection));

            // Add AutoMapper
            services.AddAutoMapper(cfg => { }, AppDomain.CurrentDomain.GetAssemblies());
            // Add repositories
            services.AddScoped<ILauncherRepository, LauncherRepository>();
            services.AddScoped<ICategoryRepository, CategoryRepository>();
            services.AddScoped<ILanguageRepository, LanguageRepository>();
            services.AddScoped<ICustomIntelliSenseRepository, CustomIntelliSenseRepository>();
            services.AddScoped<IPromptRepository, PromptRepository>();
            services.AddScoped<IQuickPromptRepository, QuickPromptRepository>();

            // Add core services
            services.AddScoped<ComputerService>();
            services.AddScoped<LanguageService>();
            services.AddScoped<ILanguageDataService, LanguageDataService>();
            services.AddScoped<CategoryService>();
            services.AddScoped<ICategoryDataService, CategoryDataService>();
            services.AddScoped<ILauncherDataService, LauncherDataService>();
            services.AddScoped<ICustomIntelliSenseDataService, CustomIntelliSenseDataService>();
            services.AddScoped<IPromptDataService, PromptDataService>();
            services.AddScoped<IQuickPromptDataService, QuickPromptDataService>();
            // Add additional services
            services.AddScoped<GeneralLookupService>();
            services.AddScoped<AdditionalCommandService>();
            services.AddScoped<CustomIntellisenseService>();
            services.AddScoped<LauncherMultipleLauncherBridgeDataService>();
            services.AddScoped<LauncherService>();
            services.AddScoped<DataAccessLibrary.Services.IValueToInsertDataService, ValueToInsertDataService>();
            services.AddScoped<IValueToInsertRepository, ValueToInsertRepository>();
            services.AddScoped<DataAccessLibrary.Services.ITalonVoiceCommandDataService, TalonVoiceCommandDataService>();
            // Register generic SQL data access and clipboard history service used by Razor components
            services.AddScoped<DataAccessLibrary.ISqlDataAccess, DataAccessLibrary.SqlDataAccess>();
            services.AddScoped<RazorClassLibrary.Services.IClipboardHistoryService>(sp =>
            {
                var cfg = sp.GetRequiredService<IConfiguration>();
                var db = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<DataAccessLibrary.SqlDataAccess>(sp);
                db.ConnectionStringName = "ClipboardHistory";
                return new RazorClassLibrary.Services.ClipboardHistoryService(db, cfg);
            });
            services.AddBlazoredModal();
            services.AddBlazoredToast();

            // Add Blazor services last
            services.AddWindowsFormsBlazorWebView();
#if DEBUG
            services.AddBlazorWebViewDeveloperTools();
#endif

            // Register HttpClient and IHttpClientFactory
            services.AddHttpClient();
            services.AddScoped(sp => sp.GetRequiredService<System.Net.Http.IHttpClientFactory>().CreateClient());

            var webview = blazorWebView1?.WebView;
            if (webview != null)
            {
                var currentWebView = webview;
                currentWebView.CoreWebView2InitializationCompleted += (s, e) =>
                {
                    if (e.IsSuccess && currentWebView.CoreWebView2 != null)
                    {
                        var settings = currentWebView.CoreWebView2.Settings;
                        settings.IsGeneralAutofillEnabled = true;
                        settings.AreDefaultContextMenusEnabled = true;
                        settings.IsStatusBarEnabled = false;

                        var profile = webview.CoreWebView2.Profile;
                        profile.PreferredTrackingPreventionLevel = CoreWebView2TrackingPreventionLevel.None;
                    }
                };
            }

            blazorWebView1!.HostPage = "wwwroot\\index.html";
            var serviceProvider = services.BuildServiceProvider();

            try
            {
                using (var scope = serviceProvider.CreateScope())
                {
                    var factory = scope.ServiceProvider.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<DataAccessLibrary.Models.ApplicationDbContext>>();
                    using (var ctx = factory.CreateDbContext())
                    {
                        var connStr = ctx.Database.GetDbConnection().ConnectionString;
                        Debug.WriteLine($"SQLite connection string: {connStr}");
                        var dbPath = DataAccessLibrary.Configuration.DatabaseConfiguration.GetDatabasePath();
                        Debug.WriteLine($"SQLite DB path: {dbPath}, exists: {File.Exists(dbPath)}");

                        ctx.Database.Migrate();

                        try
                        {
                            var launcherCount = ctx.Launcher.Count();
                            Debug.WriteLine($"Launcher rows: {launcherCount}");
                        }
                        catch (Exception exCount)
                        {
                            Debug.WriteLine($"Error counting rows: {exCount.Message}");
                        }
                    }
                }

                // Ensure ClipboardHistory table exists in the configured clipboard DB (SQLite).
                try
                {
                    var clipboardConnName = Program.Configuration?.GetConnectionString("ClipboardHistory");
                    var effectiveClipboardConn = DataAccessLibrary.Configuration.DatabaseConfiguration.GetConnectionString(clipboardConnName);
                    if (!string.IsNullOrWhiteSpace(effectiveClipboardConn) && effectiveClipboardConn.IndexOf("Data Source=", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        try
                        {
                            using var sqliteConn = new SqliteConnection(effectiveClipboardConn);
                            sqliteConn.Open();
                            using var cmd = sqliteConn.CreateCommand();
                            cmd.CommandText = @"CREATE TABLE IF NOT EXISTS ClipboardHistory (
                                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                                Content TEXT NOT NULL,
                                CreatedAt TEXT NOT NULL,
                                Type TEXT,
                                IsPinned INTEGER NOT NULL DEFAULT 0
                            );";
                            cmd.ExecuteNonQuery();

                            cmd.CommandText = @"SELECT COUNT(1) FROM pragma_table_info('ClipboardHistory') WHERE name = 'IsPinned';";
                            var hasPinned = Convert.ToInt32(cmd.ExecuteScalar() ?? 0) > 0;
                            if (!hasPinned)
                            {
                                cmd.CommandText = @"ALTER TABLE ClipboardHistory ADD COLUMN IsPinned INTEGER NOT NULL DEFAULT 0;";
                                cmd.ExecuteNonQuery();
                            }
                            Debug.WriteLine("Ensured ClipboardHistory table exists.");
                        }
                        catch (Exception exCreate)
                        {
                            Debug.WriteLine($"Error creating ClipboardHistory table: {exCreate.Message}");
                        }
                    }
                }
                catch (Exception exEnsure)
                {
                    Debug.WriteLine($"ClipboardHistory ensure error: {exEnsure.Message}");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Database diagnostic/migration error: {ex.Message}");
            }

            blazorWebView1.Services = serviceProvider;

            blazorWebView1.RootComponents.Add<Index>("#app",
             new Dictionary<string, object?>
             {
                  {"CloseWindowCallback", new EventCallback(null, ()=>{ this.Hide(); }) },
                  {"MaximizeWindowCallback", new EventCallback(null, ()=>{ WindowState = FormWindowState.Maximized; }) },
                  {"MinimizeWindowCallback", new EventCallback(null, ()=>{ WindowState = FormWindowState.Minimized; }) },
                  {"RestoreWindowCallback", new EventCallback(null, ()=>{ WindowState = FormWindowState.Normal; }) },
                  {"SetTitleCallback", new EventCallback<string>(null, ( string title)=>{ Text = title; })},
                  {"OpenClipboardWindowCallback", new EventCallback(null, ShowClipboardWindow)},
                  {"OpenCalculatorWindowCallback", new EventCallback(null, ShowCalculatorWindow)},
                  {"OpenAIChatWindowCallback", new EventCallback(null, ShowAIChatWindow)},
                  {"OpenSnippetsWindowCallback", new EventCallback(null, () => ShowSnippetsWindow())},
                  {"OpenDisplayWindowCallback", new EventCallback<string>(null, (string launchArguments) => ShowDisplayWindow(launchArguments))},
                  {"OpenTalonWindowCallback", new EventCallback<string>(null, (string launchArguments) => ShowTalonWindow(launchArguments))},
                  {"OpenLauncherWindowCallback", new EventCallback<string>(null, (string launchArguments) => ShowLauncherWindow(launchArguments))},
                  {"OpenGlobalWindowCallback", new EventCallback(null, ShowGlobalWindow)}
             });

            // Setup WebView2 logging, DevTools and console forwarding
#if DEBUG
            _ = SetupWebViewLoggingAsync();
#endif
        }

        private async Task ConfigureWebView2EnvironmentAsync()
        {
            try
            {
                var userDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VoiceAdminWebView2");
                Directory.CreateDirectory(userDataFolder);

                var env = await CoreWebView2Environment.CreateAsync(
                    userDataFolder: userDataFolder);

                var webview = blazorWebView1?.WebView;
                if (webview != null)
                {
                    await webview.EnsureCoreWebView2Async(env);

                    if (webview.CoreWebView2 != null)
                    {
                        var settings = webview.CoreWebView2.Settings;
                        settings.IsGeneralAutofillEnabled = true;
                        settings.AreDefaultContextMenusEnabled = true;
                        settings.IsStatusBarEnabled = false;

                        var profile = webview.CoreWebView2.Profile;
                        profile.PreferredTrackingPreventionLevel = CoreWebView2TrackingPreventionLevel.None;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"ConfigureWebView2EnvironmentAsync error: {ex.Message}");
            }
        }

        private Task SetupWebViewLoggingAsync()
        {
            try
            {
                var webview = blazorWebView1?.WebView;
                if (webview == null)
                {
                    Debug.WriteLine("WebView control not available for logging setup");
                    return Task.CompletedTask;
                }

                if (webview.CoreWebView2 != null)
                {
                    _ = InitializeCoreWebView2Async(webview.CoreWebView2);
                }
                else
                {
                    void Handler(object? s, CoreWebView2InitializationCompletedEventArgs e)
                    {
                        try
                        {
                            webview.CoreWebView2InitializationCompleted -= Handler;
                            if (e.IsSuccess && webview.CoreWebView2 != null)
                            {
                                _ = InitializeCoreWebView2Async(webview.CoreWebView2);
                            }
                            else
                            {
                                Debug.WriteLine("CoreWebView2 initialization failed or was not successful.");
                            }
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine("CoreWebView2 Initialization handler error: " + ex.Message);
                        }
                    }

                    webview.CoreWebView2InitializationCompleted += Handler;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("SetupWebViewLoggingAsync error: " + ex.Message);
            }
            return Task.CompletedTask;
        }

        private async Task InitializeCoreWebView2Async(CoreWebView2 core)
        {
            try
            {
                try { core.OpenDevToolsWindow(); } catch { }

                core.WebMessageReceived += (s, e) =>
                {
                    try
                    {
                        var msg = e.TryGetWebMessageAsString();
                        Debug.WriteLine("From JS via postMessage: " + msg);
                    }
                    catch { }
                };

                var script = @"(function(){
      const origLog = console.log;
      const origError = console.error;
      const origWarn = console.warn;
      function post(level, args){
        try { window.chrome.webview.postMessage(JSON.stringify({ level: level, args: args })); } catch(e){}
      }
      console.log = function(...args){ post('log', args); origLog.apply(console, args); };
      console.error = function(...args){ post('error', args); origError.apply(console, args); };
      console.warn = function(...args){ post('warn', args); origWarn.apply(console, args); };
    })();";

                try
                {
                    await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Failed to inject console-forwarding script: " + ex.Message);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("InitializeCoreWebView2Async error: " + ex.Message);
            }
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_reallyExit)
            {
                e.Cancel = true;
                this.Hide();
            }
            // otherwise allow the form to close and the process to exit
        }

        private void MainForm_Resize(object sender, EventArgs e)
        {
            // if (this.WindowState == FormWindowState.Minimized)
            // {
            //     this.Hide();
            //     notifyIcon.ShowBalloonTip(1000, "Blazor Hybrid App", "The application is still running in the system tray.", ToolTipIcon.Info);
            // }
        }

        private void NotifyIcon_MouseClick(object sender, MouseEventArgs e)
        {
            // Only activate on left-click to avoid interfering with right-click menu
            if (e.Button == MouseButtons.Left)
            {
                ShowMainForm();
            }
        }

        private void ShowMainForm()
        {
            try
            {
                AppendLog($"ShowMainForm: start Visible={this.Visible} WindowState={this.WindowState} Handle={this.Handle}");
                this.Show();
                this.WindowState = FormWindowState.Normal;
                this.BringToFront();
                this.Activate();
                ForceBringToFront();
                AppendLog($"ShowMainForm: done Visible={this.Visible} WindowState={this.WindowState} Handle={this.Handle}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"ShowMainForm error: {ex.Message}");
                AppendLog($"ShowMainForm error: {ex.Message}");
            }
        }

        private void ForceBringToFront()
        {
            try
            {
                var hWnd = this.Handle;
                AppendLog($"ForceBringToFront: start hWnd={hWnd}");
                if (hWnd == IntPtr.Zero)
                {
                    AppendLog("ForceBringToFront: handle is zero, aborting");
                    return;
                }

                IntPtr foreground = GetForegroundWindow();
                AppendLog($"ForceBringToFront: foreground={foreground}");
                if (foreground == IntPtr.Zero)
                {
                    // no foreground window, try simple set
                    AppendLog("ForceBringToFront: no foreground window, calling SetForegroundWindow");
                    SetForegroundWindow(hWnd);
                    return;
                }

                uint foregroundThread = GetWindowThreadProcessId(foreground, out _);
                uint currentThread = GetCurrentThreadId();
                AppendLog($"ForceBringToFront: foregroundThread={foregroundThread} currentThread={currentThread}");
                // Attach threads to allow setting foreground
                if (AttachThreadInput(currentThread, foregroundThread, true))
                {
                    AppendLog("ForceBringToFront: AttachThreadInput succeeded");
                    ShowWindow(hWnd, SW_RESTORE);
                    BringWindowToTop(hWnd);
                    SetActiveWindow(hWnd);
                    SetForegroundWindow(hWnd);
                    AttachThreadInput(currentThread, foregroundThread, false);
                }
                else
                {
                    // Improved fallback: try multiple strategies to force the window to front
                    AppendLog("ForceBringToFront: AttachThreadInput failed, using improved fallback");
                    const int maxRetries = 3;
                    const int retryDelayMs = 60;
                    for (int attempt = 1; attempt <= maxRetries; attempt++)
                    {
                        AppendLog($"ForceBringToFront: fallback attempt {attempt}");
                        try
                        {
                            ShowWindow(hWnd, SW_RESTORE);
                        }
                        catch { }

                        // Temporarily make topmost, then remove topmost to change Z-order
                        try
                        {
                            SetWindowPos(hWnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                            SetWindowPos(hWnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                        }
                        catch { }

                        try { BringWindowToTop(hWnd); } catch { }
                        try { SetActiveWindow(hWnd); } catch { }
                        try { SetForegroundWindow(hWnd); } catch { }

                        Thread.Sleep(retryDelayMs);

                        var nowFg = GetForegroundWindow();
                        if (nowFg == hWnd)
                        {
                            AppendLog("ForceBringToFront: success on fallback");
                            break;
                        }
                    }
                }
                AppendLog("ForceBringToFront: end");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"ForceBringToFront failed: {ex.Message}");
                AppendLog($"ForceBringToFront failed: {ex.Message}");
                // best-effort fallback
                try { SetForegroundWindow(this.Handle); } catch { }
            }
        }

        private void ShowTrayNotification(string title, string message, int timeoutMs = 5000)
        {
            try
            {
                if (notifyIcon == null)
                    return;
                notifyIcon.Visible = true;
                // Limit message length for balloon presentation
                var display = message?.Length > 240 ? message.Substring(0, 240) + "…" : message;
                notifyIcon.ShowBalloonTip(timeoutMs, title, display ?? string.Empty, ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"ShowTrayNotification failed: {ex.Message}");
            }
        }

        private void NotifyIcon_BalloonTipClicked(object? sender, EventArgs e)
        {
            try
            {
                if (IsClipboardLaunchRequest(_lastLaunchArgs))
                {
                    ShowClipboardWindow();
                    return;
                }

                if (IsCalculatorLaunchRequest(_lastLaunchArgs))
                {
                    ShowCalculatorWindow();
                    return;
                }

                if (IsAIChatLaunchRequest(_lastLaunchArgs))
                {
                    ShowAIChatWindow();
                    return;
                }

                if (IsSnippetsLaunchRequest(_lastLaunchArgs))
                {
                    ShowSnippetsWindow(_lastLaunchArgs);
                    return;
                }

                if (IsTalonLaunchRequest(_lastLaunchArgs))
                {
                    ShowTalonWindow(_lastLaunchArgs);
                    return;
                }

                if (IsSpeechFileSearchLaunchRequest(_lastLaunchArgs))
                {
                    ShowSpeechFileSearchWindow();
                    return;
                }

                if (IsFolderWalkerLaunchRequest(_lastLaunchArgs))
                {
                    ShowFolderWalkerWindow();
                    return;
                }

                if (IsLauncherLaunchRequest(_lastLaunchArgs))
                {
                    ShowLauncherWindow(_lastLaunchArgs);
                    return;
                }

                if (IsGlobalSearchLaunchRequest(_lastLaunchArgs))
                {
                    ShowGlobalWindow();
                    return;
                }

                if (IsDisplaySearchRequest(_lastLaunchArgs))
                {
                    ShowDisplayWindow(_lastLaunchArgs);
                    return;
                }

                ShowMainForm();
                // If there are stored args, re-raise them so UI can navigate
                if (!string.IsNullOrEmpty(_lastLaunchArgs))
                {
                    LaunchArgumentsReceived?.Invoke(this, new LaunchArgumentsEventArgs { Arguments = _lastLaunchArgs });
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"NotifyIcon_BalloonTipClicked error: {ex.Message}");
            }
        }

        private void AppendLog(string text)
        {
            try
            {
                var basePath = AppDomain.CurrentDomain.BaseDirectory ?? Environment.CurrentDirectory;
                var logDir = Path.Combine(basePath, "logs");
                Directory.CreateDirectory(logDir);
                var logFile = Path.Combine(logDir, "ipc.log");
                File.AppendAllText(logFile, $"{DateTime.Now:O} {text}{Environment.NewLine}");
            }
            catch { }
        }

        private void ExitApplication()
        {
            notifyIcon.Visible = false;
            _reallyExit = true;
            Application.Exit();
        }

        /// <summary>
        /// Starts listening for launch arguments on a named pipe.
        /// Called after the form is fully loaded.
        /// </summary>
        public void StartNamedPipeServer()
        {
            _ = Task.Run(async () =>
            {
                while (!_pipeServerCts.Token.IsCancellationRequested)
                {
                    try
                    {
                        using var server = new NamedPipeServerStream(
                            "VoiceLauncherBlazor_LaunchArgs",
                            PipeDirection.In,
                            NamedPipeServerStream.MaxAllowedServerInstances,
                            PipeTransmissionMode.Message);

                        await server.WaitForConnectionAsync(_pipeServerCts.Token);

                        using var reader = new StreamReader(server, Encoding.UTF8);
                        string? message = reader.ReadLine();

                        if (!string.IsNullOrEmpty(message))
                        {
                            Debug.WriteLine($"Received launch args from pipe: {message}");
                            AppendLog($"Received launch args from pipe: {message}");
                            // store the last args so balloon clicks can re-use them
                            _lastLaunchArgs = message;

                            Invoke(() =>
                            {
                                    // Clipboard is a separate top-level window. Do not activate the
                                    // main form first: doing so would make Alt+Tab from Copy return
                                    // to this application instead of the app the user came from.
                                    if (IsClipboardLaunchRequest(message))
                                    {
                                        AppendLog("IPC: routing directly to Clipboard window without activating MainForm");
                                        ShowClipboardWindow();
                                        AppendLog($"MainForm.HandledIPC: {message}");
                                        return;
                                    }

                                    if (IsCalculatorLaunchRequest(message))
                                    {
                                        AppendLog("IPC: routing directly to Calculator window without activating MainForm");
                                        ShowCalculatorWindow();
                                        AppendLog($"MainForm.HandledIPC: {message}");
                                        return;
                                    }

                                    if (IsAIChatLaunchRequest(message))
                                    {
                                        AppendLog("IPC: routing directly to AI Chat window without activating MainForm");
                                        ShowAIChatWindow();
                                        AppendLog($"MainForm.HandledIPC: {message}");
                                        return;
                                    }

                                    if (IsTalonLaunchRequest(message))
                                    {
                                        AppendLog("IPC: routing directly to Talon Search window without activating MainForm");
                                        ShowTalonWindow(message);
                                        AppendLog($"MainForm.HandledIPC: {message}");
                                        return;
                                    }

                                    if (IsSpeechFileSearchLaunchRequest(message))
                                    {
                                        AppendLog("IPC: routing directly to Speech File Search window without activating MainForm");
                                        ShowSpeechFileSearchWindow();
                                        AppendLog($"MainForm.HandledIPC: {message}");
                                        return;
                                    }

                                    if (IsFolderWalkerLaunchRequest(message))
                                    {
                                        AppendLog("IPC: routing directly to Folder Walker without activating MainForm");
                                        ShowFolderWalkerWindow();
                                        AppendLog($"MainForm.HandledIPC: {message}");
                                        return;
                                    }

                                    if (IsLauncherLaunchRequest(message))
                                    {
                                        AppendLog("IPC: routing directly to Launcher window with category arguments");
                                        ShowLauncherWindow(message);
                                        AppendLog($"MainForm.HandledIPC: {message}");
                                        return;
                                    }

                                    if (IsGlobalSearchLaunchRequest(message))
                                    {
                                        AppendLog("IPC: routing directly to Global Search window without activating MainForm");
                                        ShowGlobalWindow();
                                        AppendLog($"MainForm.HandledIPC: {message}");
                                        return;
                                    }

                                    if (IsDisplaySearchRequest(message))
                                    {
                                        AppendLog("IPC: routing directly to Display Value Search window without activating MainForm");
                                        ShowDisplayWindow(message);
                                        AppendLog($"MainForm.HandledIPC: {message}");
                                        return;
                                    }

                                    if (IsSnippetsLaunchRequest(message))
                                    {
                                        AppendLog("IPC: routing directly to Snippets window without activating MainForm");
                                        ShowSnippetsWindow(message);
                                        AppendLog($"MainForm.HandledIPC: {message}");
                                        return;
                                    }

                                    try
                                    {
                                        AppendLog($"IPC: pre-ShowMainForm Visible={this.Visible} WindowState={this.WindowState} Handle={this.Handle}");
                                    }
                                    catch { }

                                    try
                                    {
                                        ShowMainForm();
                                        AppendLog($"IPC: post-ShowMainForm Visible={this.Visible} WindowState={this.WindowState} Handle={this.Handle}");
                                    }
                                    catch (Exception ex)
                                    {
                                        Debug.WriteLine($"ShowMainForm invocation error: {ex.Message}");
                                        AppendLog($"ShowMainForm invocation error: {ex.Message}");
                                    }

                                    // Raise event so Index component can handle the category
                                    try
                                    {
                                        LaunchArgumentsReceived?.Invoke(this, new LaunchArgumentsEventArgs { Arguments = message });
                                    }
                                    catch (Exception ex)
                                    {
                                        Debug.WriteLine($"LaunchArgumentsReceived invocation error: {ex.Message}");
                                        AppendLog($"LaunchArgumentsReceived invocation error: {ex.Message}");
                                    }
                            });
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        // Expected when shutting down
                        Debug.WriteLine("Named pipe server shutting down (cancellation requested).");
                        break;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Named pipe server error: {ex.Message}");
                        AppendLog($"Named pipe server error: {ex.Message}");
                        // Wait briefly before retrying to avoid tight loop on repeated failures
                        await Task.Delay(500, _pipeServerCts.Token).ContinueWith(_ => { });
                    }
                }
            }, _pipeServerCts.Token);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _pipeServerCts.Cancel();
            base.OnFormClosing(e);
        }
    }

    /// <summary>
    /// Event args for when launch arguments are received from another instance.
    /// </summary>
    public class LaunchArgumentsEventArgs : EventArgs
    {
        public string? Arguments { get; set; }
    }
}

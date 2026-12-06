using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LocalAI
{
    public class AttachedItem
    {
        public string Name;
        public bool IsImage;
        public string DataUrl;
    }

    public class MainWindow : Window
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const int HOTKEY_ID = 9001;
        private System.Windows.Forms.NotifyIcon _trayIcon;
        private bool _forceExit = false;

        private readonly AgentEngine _engine = new AgentEngine();
        private readonly DispatcherTimer _statusTimer = new DispatcherTimer();

        private string _currentChatFile = "";
        private ProjectEntry _currentProject = null;
        private List<ProjectEntry> _projects = new List<ProjectEntry>();
        private List<Dictionary<string, object>> _messages = new List<Dictionary<string, object>>();
        private List<AttachedItem> _attachments = new List<AttachedItem>();

        private string _effort = "default";
        private string _permMode = "review";
        private bool _turboSession;
        private string _perfMode = "fast";
        private int _maxCtx = 32768;
        private bool _visionSupported = false;
        private bool _isGenerating = false;
        private CancellationTokenSource _genCts = null;
        private DateTime _lastSaveTime = DateTime.MinValue;
        private bool _chatSaveFailed;

        private string _activeModelShort = "Qwen4";
        private string _activeModelTag = "35B";
        private int _totPrompt = 0, _totGen = 0, _lastPrompt = 0, _lastGen = 0;
        private double _lastSpeed = 0;

        // UI Controls
        private StackPanel _projectsPanel;
        private StackPanel _chatsPanel;
        private StackPanel _messagesPanel;
        private ScrollViewer _chatScroll;
        private TextBox _inputBox;
        private Button _sendBtn;
        private Button _permBtn;
        private Button _perfBtn;
        private Button _modelBtn;
        private Button _ctxBtn;
        private Button _blenderWarnBtn;
        private TextBlock _srvStatusText;
        private Ellipse _srvDot;
        private TextBlock _projBarText;
        private Button _projExitBtn;
        private TextBlock _visionBadge;
        private TextBlock _vramBadge;
        private Border _attachBar;
        private TextBlock _attachText;
        private TextBox _chatSearchBox;
        private System.Windows.Controls.Primitives.Popup _ctxPopup;
        private TextBlock _ctxCountTxt, _ctxRemainTxt, _ctxTotPromptTxt, _ctxTotGenTxt, _ctxLastPromptTxt, _ctxLastGenTxt, _ctxKvTotalTxt, _ctxSpeedTxt;
        private Border _ctxBarFill;

        // Telemetry Monitor & Sidebar Toggle
        private ColumnDefinition _sidebarCol;
        private Border _sideBorder;
        private bool _sidebarVisible = true;
        private ColumnDefinition _monitorCol;
        private Border _monitorPanel;
        private bool _monitorVisible = false;
        private TextBlock _monModelName, _monModelSpec, _monSpeedVal, _monGenStats;
        private TextBlock _monGpuName, _monGpuVal, _monVramVal, _monPowerVal, _monTempVal;
        private TextBlock _monCpuName, _monCpuVal, _monRamVal;
        private Border _monGpuBar, _monVramBar, _monCpuBar, _monRamBar;
        private System.Windows.Shapes.Polyline _monSparkline;
        private readonly List<double> _monSpeedSamples = new List<double>();
        private TextBox _monLogBox;
        private string _lastLogSnap = "";

        // Palette
        private static readonly Brush BgMain = MakeBrush(23, 23, 23);
        private static readonly Brush BgSide = MakeBrush(18, 18, 18);
        private static readonly Brush BgTop = MakeBrush(20, 20, 20);
        private static readonly Brush BgCard = MakeBrush(33, 33, 33);
        private static readonly Brush BgUserBubble = MakeBrush(42, 42, 42);
        private static readonly Brush BgHover = MakeBrush(38, 38, 42);
        private static readonly Brush BorderSubtle = MakeBrush(46, 46, 50);
        private static readonly Brush TextPrimary = MakeBrush(236, 236, 236);
        private static readonly Brush TextMuted = MakeBrush(142, 142, 147);
        private static readonly Brush AccentGreen = MakeBrush(34, 197, 94);
        private static readonly Brush AccentAmber = MakeBrush(245, 158, 11);

        public MainWindow()
        {
            Title = "Local AI Agent";
            Width = 1280;
            Height = 840;
            MinWidth = 900;
            MinHeight = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BgMain;
            Foreground = TextPrimary;
            AllowDrop = true;
            Icon = CreateAppBitmapSource();

            ApplyDarkStyles();
            BuildLayout();

            SourceInitialized += delegate(object s, EventArgs e)
            {
                try
                {
                    IntPtr hwnd = new WindowInteropHelper(this).Handle;
                    int dark = 1;
                    if (DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)) != 0)
                        DwmSetWindowAttribute(hwnd, 19, ref dark, sizeof(int));

                    if (Paths.CurrentConfig != null && Paths.CurrentConfig.globalHotkeyEnabled)
                        RegisterHotKey(hwnd, HOTKEY_ID, 0x0001, 0x20); // Alt + Space
                    HwndSource src = HwndSource.FromHwnd(hwnd);
                    if (src != null)
                    {
                        src.AddHook(delegate(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
                        {
                            if (msg == 0x0312 && wParam.ToInt32() == HOTKEY_ID)
                            {
                                ToggleFromTray();
                                handled = true;
                            }
                            return IntPtr.Zero;
                        });
                    }
                    SetupTrayIcon();
                }
                catch { }
            };

            Drop += OnFilesDrop;
            Closing += OnWindowClosing;

            Loaded += delegate(object s, RoutedEventArgs e)
            {
                InitAppState();
                _engine.EnsureLlamaStartedAsync();
                _statusTimer.Interval = TimeSpan.FromSeconds(1.5);
                _statusTimer.Tick += delegate { PollEngineStatus(); };
                _statusTimer.Start();
                PollEngineStatus();
            };
        }

        private static Brush MakeBrush(byte r, byte g, byte b)
        {
            var sb = new SolidColorBrush(Color.FromRgb(r, g, b));
            sb.Freeze();
            return sb;
        }

        private static Brush B(string hex)
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var sb = new SolidColorBrush(c);
            sb.Freeze();
            return sb;
        }

        private void ApplyDarkStyles()
        {
            var btnStyle = new Style(typeof(Button));
            btnStyle.Setters.Add(new Setter(ForegroundProperty, TextPrimary));
            btnStyle.Setters.Add(new Setter(BackgroundProperty, Brushes.Transparent));
            btnStyle.Setters.Add(new Setter(BorderThicknessProperty, new Thickness(0)));
            btnStyle.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
            btnStyle.Setters.Add(new Setter(FocusVisualStyleProperty, null));

            var template = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border), "bd");
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty));
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, new TemplateBindingExtension(VerticalContentAlignmentProperty));
            bd.AppendChild(cp);
            template.VisualTree = bd;

            var trig = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            trig.Setters.Add(new Setter(Border.BackgroundProperty, BgHover, "bd"));
            template.Triggers.Add(trig);

            btnStyle.Setters.Add(new Setter(TemplateProperty, template));
            Resources[typeof(Button)] = btnStyle;

            // Liquid Glass ContextMenu + MenuItem style (eliminates white WPF icon bracket)
            var cmStyle = new Style(typeof(ContextMenu));
            cmStyle.Setters.Add(new Setter(ForegroundProperty, TextPrimary));
            var cmTpl = new ControlTemplate(typeof(ContextMenu));
            var cmBd = new FrameworkElementFactory(typeof(Border));
            cmBd.SetValue(Border.BackgroundProperty, B("#EC16161B"));
            cmBd.SetValue(Border.BorderBrushProperty, B("#32FFFFFF"));
            cmBd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            cmBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            cmBd.SetValue(Border.PaddingProperty, new Thickness(5));
            var cmItems = new FrameworkElementFactory(typeof(StackPanel));
            cmItems.SetValue(Panel.IsItemsHostProperty, true);
            cmBd.AppendChild(cmItems);
            cmTpl.VisualTree = cmBd;
            cmStyle.Setters.Add(new Setter(TemplateProperty, cmTpl));
            Resources[typeof(ContextMenu)] = cmStyle;

            var miStyle = new Style(typeof(MenuItem));
            miStyle.Setters.Add(new Setter(ForegroundProperty, TextPrimary));
            miStyle.Setters.Add(new Setter(FontSizeProperty, 12.5));
            miStyle.Setters.Add(new Setter(CursorProperty, Cursors.Hand));
            var miTpl = new ControlTemplate(typeof(MenuItem));
            var miBd = new FrameworkElementFactory(typeof(Border), "mibd");
            miBd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            miBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            miBd.SetValue(Border.PaddingProperty, new Thickness(8, 6, 12, 6));
            miBd.SetValue(Border.MarginProperty, new Thickness(0, 1, 0, 1));
            var miGrid = new FrameworkElementFactory(typeof(Grid));
            var mc1 = new FrameworkElementFactory(typeof(ColumnDefinition)); mc1.SetValue(ColumnDefinition.WidthProperty, new GridLength(18));
            var mc2 = new FrameworkElementFactory(typeof(ColumnDefinition)); mc2.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            miGrid.AppendChild(mc1); miGrid.AppendChild(mc2);
            var chkTxt = new FrameworkElementFactory(typeof(TextBlock), "mchk");
            chkTxt.SetValue(TextBlock.TextProperty, "✓");
            chkTxt.SetValue(TextBlock.ForegroundProperty, B("#34d399"));
            chkTxt.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            chkTxt.SetValue(TextBlock.FontSizeProperty, 12.0);
            chkTxt.SetValue(FrameworkElement.VisibilityProperty, Visibility.Hidden);
            chkTxt.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            chkTxt.SetValue(Grid.ColumnProperty, 0);
            miGrid.AppendChild(chkTxt);
            var hdrCp = new FrameworkElementFactory(typeof(ContentPresenter));
            hdrCp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            hdrCp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            hdrCp.SetValue(Grid.ColumnProperty, 1);
            miGrid.AppendChild(hdrCp);
            miBd.AppendChild(miGrid);
            miTpl.VisualTree = miBd;
            var miHov = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            miHov.Setters.Add(new Setter(Border.BackgroundProperty, B("#24FFFFFF"), "mibd"));
            miTpl.Triggers.Add(miHov);
            var miChk = new Trigger { Property = MenuItem.IsCheckedProperty, Value = true };
            miChk.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "mchk"));
            miTpl.Triggers.Add(miChk);
            miStyle.Setters.Add(new Setter(TemplateProperty, miTpl));
            Resources[typeof(MenuItem)] = miStyle;

            var sepStyle = new Style(typeof(Separator));
            var sepTpl = new ControlTemplate(typeof(Separator));
            var sepBd = new FrameworkElementFactory(typeof(Border));
            sepBd.SetValue(FrameworkElement.HeightProperty, 1.0);
            sepBd.SetValue(Border.BackgroundProperty, B("#20FFFFFF"));
            sepBd.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 4, 6, 4));
            sepTpl.VisualTree = sepBd;
            sepStyle.Setters.Add(new Setter(TemplateProperty, sepTpl));
            Resources[typeof(Separator)] = sepStyle;

            // Dark Expander foreground
            var expStyle = new Style(typeof(Expander));
            expStyle.Setters.Add(new Setter(ForegroundProperty, TextMuted));
            Resources[typeof(Expander)] = expStyle;

            // Sleek dark slim ScrollBar style via XamlReader
            try
            {
                string sbXaml =
                    "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollBar'>" +
                    "  <Setter Property='Width' Value='7'/>" +
                    "  <Setter Property='MinWidth' Value='7'/>" +
                    "  <Setter Property='Background' Value='Transparent'/>" +
                    "  <Setter Property='Template'>" +
                    "    <Setter.Value>" +
                    "      <ControlTemplate TargetType='ScrollBar'>" +
                    "        <Grid Background='Transparent'>" +
                    "          <Track Name='PART_Track' IsDirectionReversed='True'>" +
                    "            <Track.Thumb>" +
                    "              <Thumb>" +
                    "                <Thumb.Template>" +
                    "                  <ControlTemplate TargetType='Thumb'>" +
                    "                    <Border Background='#3A3A40' CornerRadius='3.5' Margin='1'/>" +
                    "                  </ControlTemplate>" +
                    "                </Thumb.Template>" +
                    "              </Thumb>" +
                    "            </Track.Thumb>" +
                    "          </Track>" +
                    "        </Grid>" +
                    "      </ControlTemplate>" +
                    "    </Setter.Value>" +
                    "  </Setter>" +
                    "</Style>";
                Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = (Style)System.Windows.Markup.XamlReader.Parse(sbXaml);
            }
            catch { }
        }

        private static ControlTemplate MakeCircleButtonTemplate(Brush hoverBrush)
        {
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border), "bd");
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(17));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;
            var trig = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            trig.Setters.Add(new Setter(Border.BackgroundProperty, hoverBrush, "bd"));
            tpl.Triggers.Add(trig);
            return tpl;
        }

        private void BuildLayout()
        {
            var root = new Grid();
            _sidebarCol = new ColumnDefinition { Width = new GridLength(255) };
            root.ColumnDefinitions.Add(_sidebarCol);
            _monitorCol = new ColumnDefinition { Width = new GridLength(0) };
            root.ColumnDefinitions.Add(_monitorCol);
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // === LEFT SIDEBAR ===
            var sideBorder = new Border
            {
                Background = BgSide,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(14, 14, 12, 12)
            };
            _sideBorder = sideBorder;
            Grid.SetColumn(sideBorder, 0);

            var sideGrid = new Grid();
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // header
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // projects label
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(130) }); // projects list
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // chats label
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // chats list
            sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // footer

            var topSide = new StackPanel();
            var logoPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 2, 4, 12) };
            logoPanel.Children.Add(new TextBlock { Text = "⚡  Local AI Agent", FontWeight = FontWeights.SemiBold, FontSize = 14.5, Foreground = Brushes.White });
            topSide.Children.Add(logoPanel);

            var newChatBtn = new Button
            {
                Content = "+  Новый чат",
                Template = MakeStyledButtonTemplate(B("#1b1b20"), B("#26262e"), new CornerRadius(9)),
                BorderBrush = B("#292932"),
                BorderThickness = new Thickness(1),
                Foreground = B("#f4f4f5"),
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(12, 8, 12, 8),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 6),
                FontSize = 13
            };
            newChatBtn.Click += delegate { NewChat(); };
            topSide.Children.Add(newChatBtn);

            var newProjBtn = new Button
            {
                Content = "📁  Новый проект",
                Template = MakeStyledButtonTemplate(B("#1b1b20"), B("#26262e"), new CornerRadius(9)),
                BorderBrush = B("#292932"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 7, 12, 7),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 12),
                Foreground = B("#d4d4d8"),
                FontSize = 13
            };
            newProjBtn.Click += delegate { OpenProjectDialog(); };
            topSide.Children.Add(newProjBtn);
            Grid.SetRow(topSide, 0);
            sideGrid.Children.Add(topSide);

            var lblProj = new TextBlock { Text = "ПРОЕКТЫ", FontSize = 11, Foreground = TextMuted, Margin = new Thickness(6, 0, 6, 4) };
            Grid.SetRow(lblProj, 1);
            sideGrid.Children.Add(lblProj);

            var projScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _projectsPanel = new StackPanel();
            projScroll.Content = _projectsPanel;
            Grid.SetRow(projScroll, 2);
            sideGrid.Children.Add(projScroll);

            var lblChats = new TextBlock { Text = "ЧАТЫ", FontSize = 11, Foreground = TextMuted, Margin = new Thickness(6, 10, 6, 4) };
            Grid.SetRow(lblChats, 3);
            sideGrid.Children.Add(lblChats);

            var chatsWrap = new DockPanel();
            var searchBorder = new Border
            {
                Background = MakeBrush(24, 24, 27),
                BorderBrush = B("#2e2e34"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 0, 0, 8)
            };
            var searchRow = new Grid();
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var magCanvas = new Canvas { Width = 13, Height = 13, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            var magCircle = new Ellipse { Width = 8.5, Height = 8.5, Stroke = B("#71717a"), StrokeThickness = 1.4 };
            Canvas.SetLeft(magCircle, 1); Canvas.SetTop(magCircle, 1);
            var magHandle = new System.Windows.Shapes.Line { X1 = 8, Y1 = 8, X2 = 12, Y2 = 12, Stroke = B("#71717a"), StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            magCanvas.Children.Add(magCircle);
            magCanvas.Children.Add(magHandle);
            Grid.SetColumn(magCanvas, 0);
            searchRow.Children.Add(magCanvas);

            var searchHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
            var searchPh = new TextBlock { Text = "Поиск чатов...", Foreground = MakeBrush(105, 105, 114), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            _chatSearchBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = TextPrimary,
                CaretBrush = Brushes.White,
                FontSize = 12,
                Padding = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _chatSearchBox.TextChanged += delegate
            {
                searchPh.Visibility = string.IsNullOrEmpty(_chatSearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
                RenderChatsSidebar();
            };
            searchHost.Children.Add(_chatSearchBox);
            searchHost.Children.Add(searchPh);
            Grid.SetColumn(searchHost, 1);
            searchRow.Children.Add(searchHost);

            searchBorder.Child = searchRow;
            DockPanel.SetDock(searchBorder, Dock.Top);
            chatsWrap.Children.Add(searchBorder);

            var chatsScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _chatsPanel = new StackPanel();
            chatsScroll.Content = _chatsPanel;
            chatsWrap.Children.Add(chatsScroll);
            Grid.SetRow(chatsWrap, 4);
            sideGrid.Children.Add(chatsWrap);

            var footerBd = new Border { BorderBrush = BorderSubtle, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 0), Margin = new Thickness(0, 8, 0, 0) };
            var footerGrid = new Grid();
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _permBtn = new Button
            {
                Content = MakeDropdownContent("🛡️", "Auto"),
                Template = MakeStyledButtonTemplate(B("#1b1b20"), B("#272730"), new CornerRadius(8)),
                BorderBrush = B("#292932"),
                BorderThickness = new Thickness(1),
                Height = 32,
                Padding = new Thickness(10, 0, 10, 0),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12.5
            };
            _permBtn.Click += ShowPermMenu;
            Grid.SetColumn(_permBtn, 0);
            footerGrid.Children.Add(_permBtn);

            var mcpBtn = new Button
            {
                Content = "🔌",
                ToolTip = "MCP Коннекторы (внешние инструменты)",
                Template = MakeStyledButtonTemplate(B("#1b1b20"), B("#272730"), new CornerRadius(8)),
                BorderBrush = B("#292932"),
                BorderThickness = new Thickness(1),
                Width = 34,
                Height = 32,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 13.5
            };
            mcpBtn.Click += delegate { OpenSettingsDialog(5); };
            Grid.SetColumn(mcpBtn, 1);
            footerGrid.Children.Add(mcpBtn);

            var settingsBtn = new Button
            {
                Content = "⚙",
                ToolTip = "Настройки (контекст, VRAM, сэмплинг, зрение, MCP, промпт)",
                Template = MakeStyledButtonTemplate(B("#1b1b20"), B("#272730"), new CornerRadius(8)),
                BorderBrush = B("#292932"),
                BorderThickness = new Thickness(1),
                Width = 34,
                Height = 32,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 14
            };
            settingsBtn.Click += delegate { OpenSettingsDialog(0); };
            Grid.SetColumn(settingsBtn, 2);
            footerGrid.Children.Add(settingsBtn);

            footerBd.Child = footerGrid;
            Grid.SetRow(footerBd, 5);
            sideGrid.Children.Add(footerBd);

            sideBorder.Child = sideGrid;
            root.Children.Add(sideBorder);

            // === TELEMETRY MONITOR PANEL ===
            _monitorPanel = BuildMonitorPanel();
            _monitorPanel.Visibility = Visibility.Collapsed;
            Grid.SetColumn(_monitorPanel, 1);
            root.Children.Add(_monitorPanel);

            // === RIGHT MAIN AREA ===
            var mainGrid = new Grid();
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // topbar
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // chat
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // input
            Grid.SetColumn(mainGrid, 2);

            // Topbar
            var topBar = new Border { Background = BgTop, BorderBrush = BorderSubtle, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 8, 16, 8) };
            var topDock = new DockPanel();

            var topRight = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(topRight, Dock.Right);

            _blenderWarnBtn = new Button
            {
                Content = "🎨 Blender открыт — сберечь VRAM",
                Visibility = Visibility.Collapsed,
                Height = 28,
                Background = MakeBrush(55, 38, 14),
                BorderBrush = AccentAmber,
                BorderThickness = new Thickness(1),
                Foreground = MakeBrush(251, 191, 36),
                Padding = new Thickness(10, 0, 10, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                FontSize = 11.5
            };
            _blenderWarnBtn.Click += delegate { SwitchPerfMode("blender"); };
            topRight.Children.Add(_blenderWarnBtn);

            var visBd = new Border { Height = 28, Background = B("#16FFFFFF"), BorderBrush = B("#28FFFFFF"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "Нажмите чтобы вкл/выкл зрение (mmproj)" };
            _visionBadge = new TextBlock { Text = "👁 Vision: ...", FontSize = 11.5, Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center };
            visBd.Child = _visionBadge;
            visBd.MouseLeftButtonUp += delegate { ToggleVisionMode(); };
            topRight.Children.Add(visBd);

            var vramBd = new Border { Height = 28, Background = B("#16FFFFFF"), BorderBrush = B("#28FFFFFF"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 0, 10, 0), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            _vramBadge = new TextBlock { Text = "VRAM: ...", FontSize = 11.5, Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center };
            vramBd.Child = _vramBadge;
            topRight.Children.Add(vramBd);

            _perfBtn = new Button
            {
                Content = MakeDropdownContent("⚡", "Макс. скорость"),
                Template = MakeStyledButtonTemplate(B("#1b1b20"), B("#272730"), new CornerRadius(8)),
                BorderBrush = B("#292932"),
                BorderThickness = new Thickness(1),
                Height = 28,
                Padding = new Thickness(10, 0, 10, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 11.5
            };
            _perfBtn.Click += ShowPerfMenu;
            topRight.Children.Add(_perfBtn);

            var trayBtn = new Button
            {
                Content = new Border { Width = 10, Height = 2, Background = B("#d4d4d8"), CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center },
                Template = MakeStyledButtonTemplate(B("#1b1b20"), B("#272730"), new CornerRadius(8)),
                BorderBrush = B("#292932"),
                BorderThickness = new Thickness(1),
                Width = 28,
                Height = 28,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Свернуть в трей (вызов: Alt + Пробел)"
            };
            trayBtn.Click += delegate { Hide(); };
            topRight.Children.Add(trayBtn);
            topDock.Children.Add(topRight);

            var topLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // Sidebar toggle icon (like IDE/Antigravity)
            var sideFill = new Border { Width = 5, Background = B("#e4e4e7"), HorizontalAlignment = HorizontalAlignment.Left };
            var sideIconBox = new Border
            {
                Width = 15,
                Height = 12,
                CornerRadius = new CornerRadius(2.2),
                BorderBrush = B("#e4e4e7"),
                BorderThickness = new Thickness(1.3),
                ClipToBounds = true,
                Child = sideFill
            };
            var sideToggleBtn = new Button
            {
                Width = 28,
                Height = 28,
                Background = Brushes.Transparent,
                Template = MakeCircleButtonTemplate(B("#2a2a30")),
                Content = sideIconBox,
                ToolTip = "Показать / скрыть боковую панель (Ctrl+B)",
                Margin = new Thickness(0, 0, 4, 0),
                Cursor = Cursors.Hand
            };
            Action toggleSidebar = delegate()
            {
                _sidebarVisible = !_sidebarVisible;
                _sidebarCol.Width = new GridLength(_sidebarVisible ? 255 : 0);
                _sideBorder.Visibility = _sidebarVisible ? Visibility.Visible : Visibility.Collapsed;
                sideFill.Background = _sidebarVisible ? B("#e4e4e7") : Brushes.Transparent;
                sideFill.BorderBrush = B("#a1a1aa");
                sideFill.BorderThickness = _sidebarVisible ? new Thickness(0) : new Thickness(0, 0, 1.2, 0);
                sideIconBox.BorderBrush = _sidebarVisible ? B("#e4e4e7") : B("#a1a1aa");
            };
            sideToggleBtn.Click += delegate { toggleSidebar(); };
            topLeft.Children.Add(sideToggleBtn);

            // Monitor panel toggle icon (sparkline inside panel frame)
            var monPulse = new System.Windows.Shapes.Polyline
            {
                Stroke = B("#71717a"),
                StrokeThickness = 1.3,
                StrokeLineJoin = PenLineJoin.Round,
                Points = new PointCollection(new Point[] { new Point(1, 7), new Point(3.5, 7), new Point(5.5, 2.5), new Point(7.5, 8.5), new Point(9.5, 4), new Point(12, 6) })
            };
            var monCanvas = new Canvas { Width = 13, Height = 10 };
            monCanvas.Children.Add(monPulse);
            var monIconBox = new Border
            {
                Width = 15,
                Height = 12,
                CornerRadius = new CornerRadius(2.2),
                BorderBrush = B("#71717a"),
                BorderThickness = new Thickness(1.3),
                Child = monCanvas
            };
            var monToggleBtn = new Button
            {
                Width = 28,
                Height = 28,
                Background = Brushes.Transparent,
                Template = MakeCircleButtonTemplate(B("#2a2a30")),
                Content = monIconBox,
                ToolTip = "Показать / скрыть панель мониторинга (Ctrl+M)",
                Margin = new Thickness(0, 0, 10, 0),
                Cursor = Cursors.Hand
            };
            Action toggleMonitor = delegate()
            {
                _monitorVisible = !_monitorVisible;
                _monitorCol.Width = new GridLength(_monitorVisible ? 285 : 0);
                _monitorPanel.Visibility = _monitorVisible ? Visibility.Visible : Visibility.Collapsed;
                var br = _monitorVisible ? B("#e4e4e7") : B("#71717a");
                monIconBox.BorderBrush = br;
                monPulse.Stroke = br;
            };
            monToggleBtn.Click += delegate { toggleMonitor(); };
            topLeft.Children.Add(monToggleBtn);

            PreviewKeyDown += delegate(object s, KeyEventArgs ke)
            {
                if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    if (ke.Key == Key.B) { toggleSidebar(); ke.Handled = true; }
                    else if (ke.Key == Key.M) { toggleMonitor(); ke.Handled = true; }
                }
            };

            _srvDot = new Ellipse { Width = 8, Height = 8, Fill = AccentAmber, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            _srvStatusText = new TextBlock { Text = "Загрузка модели...", FontSize = 12.5, Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center };
            _projBarText = new TextBlock { Text = "", FontSize = 12.5, Foreground = Brushes.White, Margin = new Thickness(14, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            _projExitBtn = new Button { Content = "✕", Visibility = Visibility.Collapsed, FontSize = 11, Padding = new Thickness(4, 1, 4, 1), Foreground = TextMuted, VerticalAlignment = VerticalAlignment.Center };
            _projExitBtn.Click += delegate { SelectProject(null); };
            topLeft.Children.Add(_srvDot);
            topLeft.Children.Add(_srvStatusText);
            topLeft.Children.Add(_projBarText);
            topLeft.Children.Add(_projExitBtn);
            topDock.Children.Add(topLeft);

            topBar.Child = topDock;
            Grid.SetRow(topBar, 0);
            mainGrid.Children.Add(topBar);

            // Messages ScrollViewer — stretched cleanly across full width
            _chatScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(48, 20, 48, 16)
            };
            _messagesPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
            _chatScroll.Content = _messagesPanel;
            Grid.SetRow(_chatScroll, 1);
            mainGrid.Children.Add(_chatScroll);

            // Input Area — stretched across full width matching chat lane
            var inputOuter = new StackPanel
            {
                Margin = new Thickness(48, 6, 48, 20),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            _attachBar = new Border
            {
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(12, 0, 12, 6),
                Padding = new Thickness(10, 4, 10, 4),
                Background = MakeBrush(30, 41, 59),
                CornerRadius = new CornerRadius(8)
            };
            var attDock = new DockPanel();
            var clearAttBtn = new Button { Content = "✕", Padding = new Thickness(6, 0, 6, 0), Foreground = TextPrimary };
            clearAttBtn.Click += delegate { _attachments.Clear(); UpdateAttachBar(); };
            DockPanel.SetDock(clearAttBtn, Dock.Right);
            _attachText = new TextBlock { FontSize = 12, Foreground = MakeBrush(147, 197, 253), VerticalAlignment = VerticalAlignment.Center };
            attDock.Children.Add(clearAttBtn);
            attDock.Children.Add(_attachText);
            _attachBar.Child = attDock;
            inputOuter.Children.Add(_attachBar);

            var pill = new Border
            {
                Background = B("#14FFFFFF"),
                BorderBrush = B("#2AFFFFFF"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(22),
                Padding = new Thickness(10, 8, 10, 8)
            };
            var pillGrid = new Grid();
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var plusBtn = new Button
            {
                Content = "+",
                Width = 34,
                Height = 34,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Background = MakeBrush(44, 44, 46),
                FontSize = 16,
                Template = MakeCircleButtonTemplate(MakeBrush(62, 62, 66)),
                ToolTip = "Прикрепить файл или скриншот (также работает Ctrl+V)"
            };
            plusBtn.Click += OnAttachClick;
            Grid.SetColumn(plusBtn, 0);
            pillGrid.Children.Add(plusBtn);

            var camCanvas = new Canvas { Width = 16, Height = 14 };
            var camBump = new Border { Width = 6, Height = 2.5, Background = B("#d4d4d8"), CornerRadius = new CornerRadius(1, 1, 0, 0) };
            Canvas.SetLeft(camBump, 5); Canvas.SetTop(camBump, 0);
            var camBody = new Border { Width = 14, Height = 10, CornerRadius = new CornerRadius(2.2), BorderBrush = B("#d4d4d8"), BorderThickness = new Thickness(1.3) };
            Canvas.SetLeft(camBody, 1); Canvas.SetTop(camBody, 2.5);
            var camLens = new Ellipse { Width = 5, Height = 5, Stroke = B("#d4d4d8"), StrokeThickness = 1.2 };
            Canvas.SetLeft(camLens, 5.5); Canvas.SetTop(camLens, 5);
            camCanvas.Children.Add(camBump);
            camCanvas.Children.Add(camBody);
            camCanvas.Children.Add(camLens);

            var camBtn = new Button
            {
                Content = camCanvas,
                Width = 34,
                Height = 34,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                Background = MakeBrush(44, 44, 46),
                Template = MakeCircleButtonTemplate(MakeBrush(62, 62, 66)),
                ToolTip = "Сделать скриншот экрана и прикрепить"
            };
            camBtn.Click += ShowScreenshotMenu;
            Grid.SetColumn(camBtn, 1);
            pillGrid.Children.Add(camBtn);

            var inputBoxHost = new Grid { Margin = new Thickness(12, 2, 10, 2) };
            var placeholderTb = new TextBlock
            {
                Text = "Напишите задачу или вопрос (Ctrl+V — вставить скрин)...",
                Foreground = MakeBrush(115, 115, 120),
                FontSize = 14.5,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _inputBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                FontSize = 14.5,
                AcceptsReturn = false,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 140,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalAlignment = VerticalAlignment.Center
            };
            _inputBox.TextChanged += delegate
            {
                placeholderTb.Visibility = string.IsNullOrEmpty(_inputBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            };
            _inputBox.PreviewKeyDown += OnInputKeyDown;
            inputBoxHost.Children.Add(placeholderTb);
            inputBoxHost.Children.Add(_inputBox);
            Grid.SetColumn(inputBoxHost, 2);
            pillGrid.Children.Add(inputBoxHost);

            _ctxBtn = new Button
            {
                Content = "◔ 0%",
                Padding = new Thickness(9, 5, 9, 5),
                Margin = new Thickness(0, 0, 6, 0),
                Foreground = TextMuted,
                FontSize = 12,
                ToolTip = "Нажмите для подробной статистики токенов и KV-кэша"
            };
            _ctxBtn.Click += ShowCtxDetails;
            Grid.SetColumn(_ctxBtn, 3);
            pillGrid.Children.Add(_ctxBtn);

            _modelBtn = new Button
            {
                Content = "Qwen4 • ...",
                Background = MakeBrush(26, 26, 28),
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 5, 11, 5),
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 12,
                ToolTip = "Выбрать .gguf модель"
            };
            _modelBtn.Click += ShowModelMenu;
            Grid.SetColumn(_modelBtn, 4);
            pillGrid.Children.Add(_modelBtn);

            var effortBtn = new Button
            {
                Content = "💡",
                Width = 34,
                Height = 34,
                Margin = new Thickness(0, 0, 6, 0),
                FontSize = 14,
                Template = MakeCircleButtonTemplate(BgHover),
                ToolTip = "Уровень рассуждения"
            };
            effortBtn.Click += ShowEffortMenu;
            Grid.SetColumn(effortBtn, 5);
            pillGrid.Children.Add(effortBtn);

            _sendBtn = new Button
            {
                Content = "↑",
                Width = 34,
                Height = 34,
                Background = Brushes.White,
                Foreground = MakeBrush(23, 23, 23),
                FontWeight = FontWeights.Bold,
                FontSize = 15,
                Template = MakeCircleButtonTemplate(MakeBrush(225, 225, 230)),
                ToolTip = "Отправить"
            };
            _sendBtn.Click += delegate { OnSendOrStop(); };
            Grid.SetColumn(_sendBtn, 6);
            pillGrid.Children.Add(_sendBtn);

            pill.Child = pillGrid;
            inputOuter.Children.Add(pill);
            Grid.SetRow(inputOuter, 2);
            mainGrid.Children.Add(inputOuter);

            root.Children.Add(mainGrid);
            Content = root;
        }

        private void InitAppState()
        {
            var cfg = Paths.CurrentConfig;
            _effort = cfg.effort ?? "default";
            _permMode = LocalSecurity.NormalizePermissions(cfg.permMode);
            SetPermLabel(_permMode);
            UpdatePerfUI(cfg.perfMode ?? "fast");

            _projects = _engine.LoadProjects();
            if (!string.IsNullOrEmpty(cfg.activeProjectPath))
            {
                foreach (var p in _projects)
                    if (string.Equals(p.path, cfg.activeProjectPath, StringComparison.OrdinalIgnoreCase))
                    { _currentProject = p; break; }
            }
            UpdateProjectBar();
            RenderProjectsSidebar();

            string lastChat = _engine.GetLastChatFile();
            if (!string.IsNullOrEmpty(lastChat)) OpenChat(lastChat);
            else NewChat();

            RefreshModelBadge();
        }

        private void PollEngineStatus()
        {
            Task.Run(delegate()
            {
                var st = _engine.CheckHealth();
                var sys = _engine.GetSysStats();
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    _visionSupported = st.Vision;
                    _srvDot.Fill = st.Ready ? AccentGreen : (string.IsNullOrEmpty(st.Error) ? AccentAmber : MakeBrush(239, 68, 68));
                    _srvStatusText.Text = st.Ready
                        ? "Модель готова (llama.dll)"
                        : (!string.IsNullOrEmpty(st.Error) ? ("Ошибка: " + st.Error) : "Загрузка модели...");
                    _visionBadge.Text = st.Vision ? "👁 Vision: Вкл" : "👁 Vision: UI-дерево";
                    _visionBadge.Foreground = st.Vision ? MakeBrush(134, 239, 172) : TextMuted;
                    if (!string.IsNullOrEmpty(sys.VramText)) _vramBadge.Text = sys.VramText;
                    _blenderWarnBtn.Visibility = (sys.BlenderRunning && _perfMode == "fast") ? Visibility.Visible : Visibility.Collapsed;
                    UpdateMonitorTelemetry(sys, st);
                }));
            });
        }

        private void RefreshModelBadge()
        {
            Task.Run(delegate()
            {
                var models = _engine.GetModels();
                Dispatcher.BeginInvoke(new Action(delegate()
                {
                    foreach (var m in models)
                    {
                        if (m.Active)
                        {
                            _activeModelShort = m.Name.Length > 20 ? m.Name.Substring(0, 20) : m.Name;
                            _activeModelTag = m.Gb + " ГБ";
                            _modelBtn.Content = _activeModelShort + " • " + _activeModelTag;
                            Title = "Local AI Agent";
                            break;
                        }
                    }
                }));
            });
        }

        // === Sidebar & Menus ===
        private void RenderProjectsSidebar()
        {
            _projectsPanel.Children.Clear();
            if (_projects.Count == 0)
            {
                _projectsPanel.Children.Add(new TextBlock { Text = "Нет проектов", FontSize = 12, Foreground = MakeBrush(82, 82, 91), Margin = new Thickness(8, 4, 8, 4) });
                return;
            }
            for (int i = 0; i < _projects.Count; i++)
            {
                var p = _projects[i];
                int idx = i;
                bool active = _currentProject != null && string.Equals(_currentProject.path, p.path, StringComparison.OrdinalIgnoreCase);
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var delBtn = new Button { Content = "✕", FontSize = 11, Foreground = TextMuted, Padding = new Thickness(5, 2, 5, 2) };
                delBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    e.Handled = true;
                    _projects.RemoveAt(idx);
                    if (active) SelectProject(null);
                    _engine.SaveProjects(_projects);
                    RenderProjectsSidebar();
                };
                DockPanel.SetDock(delBtn, Dock.Right);
                var btn = new Button
                {
                    Content = "📁 " + p.name,
                    Background = active ? BgHover : Brushes.Transparent,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(8, 5, 8, 5),
                    FontSize = 12.5
                };
                btn.Click += delegate { SelectProject(p); };
                row.Children.Add(delBtn);
                row.Children.Add(btn);
                _projectsPanel.Children.Add(row);
            }
        }

        private void RenderChatsSidebar()
        {
            _chatsPanel.Children.Clear();
            var titles = _engine.LoadChatTitles();
            string query = _chatSearchBox != null ? (_chatSearchBox.Text ?? "").Trim().ToLowerInvariant() : "";

            foreach (string name in _engine.ListChats())
            {
                string fname = name;
                string title = titles.ContainsKey(fname) && !string.IsNullOrWhiteSpace(titles[fname])
                    ? titles[fname]
                    : fname.Replace("chat_", "").Replace(".json", "");
                if (!string.IsNullOrEmpty(query) && title.ToLowerInvariant().IndexOf(query) < 0 && fname.ToLowerInvariant().IndexOf(query) < 0)
                    continue;

                bool active = string.Equals(fname, _currentChatFile, StringComparison.OrdinalIgnoreCase);
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var delBtn = new Button { Content = "✕", FontSize = 11, Foreground = TextMuted, Padding = new Thickness(5, 2, 5, 2) };
                delBtn.Click += delegate(object s, RoutedEventArgs e)
                {
                    e.Handled = true;
                    _engine.DeleteChat(fname);
                    if (active) NewChat(); else RenderChatsSidebar();
                };
                DockPanel.SetDock(delBtn, Dock.Right);

                var btn = new Button
                {
                    Content = title,
                    Background = active ? BgHover : Brushes.Transparent,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(8, 6, 8, 6),
                    FontSize = 12.5
                };
                btn.Click += delegate { OpenChat(fname); };

                var cm = new ContextMenu();
                var miRen = new MenuItem { Header = "✏️ Переименовать", Background = MakeBrush(28, 28, 30), Foreground = TextPrimary };
                miRen.Click += delegate { OpenRenameChatDialog(fname, title); };
                var miDel = new MenuItem { Header = "🗑 Удалить", Background = MakeBrush(28, 28, 30), Foreground = TextPrimary };
                miDel.Click += delegate { _engine.DeleteChat(fname); if (active) NewChat(); else RenderChatsSidebar(); };
                cm.Items.Add(miRen);
                cm.Items.Add(miDel);
                btn.ContextMenu = cm;

                row.Children.Add(delBtn);
                row.Children.Add(btn);
                _chatsPanel.Children.Add(row);
            }
        }

        private void SelectProject(ProjectEntry p)
        {
            _currentProject = p;
            Paths.CurrentConfig.activeProjectPath = p != null ? p.path : "";
            Paths.SaveConfig();
            UpdateProjectBar();
            RenderProjectsSidebar();
            if (_messages.Count > 0 && GetStr(_messages[0], "role") == "system")
                _messages[0]["content"] = _engine.GetSystemPrompt(_currentProject);
        }

        private void UpdateProjectBar()
        {
            if (_currentProject != null)
            {
                _projBarText.Text = string.Format("📁 {0} ({1})", _currentProject.name, _currentProject.path);
                _projExitBtn.Visibility = Visibility.Visible;
            }
            else
            {
                _projBarText.Text = "";
                _projExitBtn.Visibility = Visibility.Collapsed;
            }
        }

        private void OpenProjectDialog()
        {
            var dlg = new Window
            {
                Title = "Новый проект",
                Width = 460,
                Height = 230,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = MakeBrush(31, 31, 34),
                Foreground = TextPrimary
            };
            var sp = new StackPanel { Margin = new Thickness(18) };
            sp.Children.Add(new TextBlock { Text = "Название проекта:", FontSize = 12.5, Margin = new Thickness(0, 0, 0, 4) });
            var tbName = new TextBox { Background = MakeBrush(20, 20, 22), Foreground = Brushes.White, CaretBrush = Brushes.White, BorderBrush = BorderSubtle, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 10) };
            sp.Children.Add(tbName);
            sp.Children.Add(new TextBlock { Text = "Рабочая папка:", FontSize = 12.5, Margin = new Thickness(0, 0, 0, 4) });
            var pathDock = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var browseBtn = new Button { Content = "Обзор...", Background = MakeBrush(44, 44, 48), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(browseBtn, Dock.Right);
            var tbPath = new TextBox { Background = MakeBrush(20, 20, 22), Foreground = Brushes.White, CaretBrush = Brushes.White, BorderBrush = BorderSubtle, Padding = new Thickness(8, 6, 8, 6) };
            browseBtn.Click += delegate
            {
                using (var fb = new System.Windows.Forms.FolderBrowserDialog())
                {
                    if (fb.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    {
                        tbPath.Text = fb.SelectedPath;
                        if (string.IsNullOrWhiteSpace(tbName.Text))
                            tbName.Text = System.IO.Path.GetFileName(fb.SelectedPath.TrimEnd('\\'));
                    }
                }
            };
            pathDock.Children.Add(browseBtn);
            pathDock.Children.Add(tbPath);
            sp.Children.Add(pathDock);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var okBtn = new Button { Content = "Создать", Background = Brushes.White, Foreground = MakeBrush(23, 23, 23), FontWeight = FontWeights.SemiBold, Padding = new Thickness(14, 6, 14, 6) };
            okBtn.Click += delegate
            {
                if (!string.IsNullOrWhiteSpace(tbName.Text) && !string.IsNullOrWhiteSpace(tbPath.Text))
                {
                    var np = new ProjectEntry { name = tbName.Text.Trim(), path = tbPath.Text.Trim() };
                    _projects.Add(np);
                    _engine.SaveProjects(_projects);
                    SelectProject(np);
                    NewChat();
                    dlg.Close();
                }
            };
            btns.Children.Add(okBtn);
            sp.Children.Add(btns);
            dlg.Content = sp;
            dlg.ShowDialog();
        }

        private void ShowPermMenu(object sender, RoutedEventArgs e)
        {
            var cm = new ContextMenu();
            AddMenuOption(cm, "👁 Request Review (спрашивать всё)", !_turboSession && _permMode == "review", delegate { SetPerm("review"); });
            AddMenuOption(cm, "🔒 Чтение проекта без запроса", !_turboSession && _permMode == "default", delegate { SetPerm("default"); });
            if (_turboSession)
                AddMenuOption(cm, "Отозвать доступ Turbo", false, delegate { _turboSession = false; SetPermLabel(_permMode); });
            else
                AddMenuOption(cm, "⚡ Turbo — полный доступ на сеанс", false, EnableTurboForSession);
            OpenMenuAt(_permBtn, cm);
        }

        private void SetPerm(string mode)
        {
            _turboSession = false;
            _permMode = LocalSecurity.NormalizePermissions(mode);
            SetPermLabel(_permMode);
            Paths.CurrentConfig.permMode = _permMode;
            Paths.SaveConfig();
        }

        private void EnableTurboForSession()
        {
            if (!ShowDarkConfirmDialog("Включить Turbo на этот сеанс?",
                "LocalAI сможет без отдельных подтверждений читать и менять локальные файлы вне проекта, " +
                "выполнять команды PowerShell, открывать программы, делать снимки экрана и управлять мышью и клавиатурой " +
                "с правами вашей учётной записи. Проверьте, что доверяете текущему чату и его вложениям.\n\n" +
                "В меню разрешений можно отозвать Turbo. Режим выключится при выходе из приложения. " +
                "MCP по-прежнему требует подтверждения.",
                "Разрешить на сеанс")) return;
            _turboSession = true;
            SetPermLabel(_permMode);
        }

        private static StackPanel MakeDropdownContent(string icon, string label)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (!string.IsNullOrEmpty(icon))
                sp.Children.Add(new TextBlock { Text = icon, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            sp.Children.Add(new TextBlock { Text = label, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
            var chev = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 0,0 L 3.5,3.5 L 7,0"),
                Stroke = B("#9ca3af"),
                StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(7, 1, 0, 0)
            };
            sp.Children.Add(chev);
            return sp;
        }

        private void SetPermLabel(string mode)
        {
            string icon = _turboSession ? "⚡" : mode == "default" ? "🔒" : "👁";
            string lbl = _turboSession ? "Turbo · сеанс" : mode == "default" ? "Чтение проекта" : "Подтверждать всё";
            _permBtn.Content = MakeDropdownContent(icon, lbl);
        }

        private void ShowPerfMenu(object sender, RoutedEventArgs e)
        {
            var cm = new ContextMenu();
            AddMenuOption(cm, "⚡ Макс. скорость LLM (32K, ~7 ГБ VRAM)", _perfMode == "fast", delegate { SwitchPerfMode("fast"); });
            AddMenuOption(cm, "⚡ Быстрый CUDA 16K (запас VRAM)", _perfMode == "fast16k", delegate { SwitchPerfMode("fast16k"); });
            AddMenuOption(cm, "🎨 Режим Blender / Игры (-3 ГБ VRAM)", _perfMode == "blender", delegate { SwitchPerfMode("blender"); });
            AddMenuOption(cm, "🧠 Только CPU (0 МБ VRAM)", _perfMode == "cpu", delegate { SwitchPerfMode("cpu"); });
            OpenMenuAt(_perfBtn, cm);
        }

        private void UpdatePerfUI(string mode)
        {
            _perfMode = mode;
            _maxCtx = (mode == "fast") ? 32768 : 16384;
            if (mode == "blender") _perfBtn.Content = MakeDropdownContent("🎨", "Режим Blender");
            else if (mode == "cpu") _perfBtn.Content = MakeDropdownContent("🧠", "Только CPU");
            else if (mode == "fast16k") _perfBtn.Content = MakeDropdownContent("⚡", "Быстрый 16K");
            else _perfBtn.Content = MakeDropdownContent("⚡", "Макс. скорость");
            UpdateCtxUI();
        }

        private void SwitchPerfMode(string mode)
        {
            UpdatePerfUI(mode);
            var card = AddStatusCard(string.Format("⏳ Переключаю движок в режим «{0}»...", mode), false);
            Task.Run(delegate()
            {
                string active = _engine.GetActiveLlamaModelPath();
                string err = _engine.StartLlama(active, mode, Paths.CurrentConfig.visionEnabled);
                if (!string.IsNullOrEmpty(err))
                {
                    Dispatcher.BeginInvoke(new Action(delegate() { card.Text = "Ошибка: " + err; }));
                    return;
                }
                WaitModelReady(card, "✓ Режим GPU/CPU применён и модель готова");
            });
        }

        private void ShowModelMenu(object sender, RoutedEventArgs e)
        {
            var models = _engine.GetModels();
            var cm = new ContextMenu();
            if (models.Count == 0)
            {
                cm.Items.Add(new MenuItem { Header = "Нет .gguf моделей в models\\", IsEnabled = false });
            }
            else
            {
                foreach (var m in models)
                {
                    var item = m;
                    string label = string.Format("{0} ({1} ГБ){2}", item.Name, item.Gb, item.HasVision ? "  👁" : "");
                    AddMenuOption(cm, label, item.Active, delegate { SwitchModel(item); });
                }
            }
            cm.Items.Add(new Separator());
            var miOpen = new MenuItem { Header = "📂 Открыть папку models\\", Background = MakeBrush(28, 28, 30), Foreground = TextPrimary };
            miOpen.Click += delegate { DesktopTools.OpenAppVisibly(Paths.ModelsDir, "", Paths.BaseDir); };
            cm.Items.Add(miOpen);
            var miDl = new MenuItem { Header = "⬇ Скачать .gguf с HuggingFace...", Background = MakeBrush(28, 28, 30), Foreground = TextPrimary };
            miDl.Click += delegate { OpenDownloadModelDialog(); };
            cm.Items.Add(miDl);
            OpenMenuAt(_modelBtn, cm);
        }

        private void ToggleVisionMode()
        {
            bool next = !Paths.CurrentConfig.visionEnabled;
            var card = AddStatusCard(next ? "⏳ Включаю модуль зрения (mmproj)..." : "⏳ Отключаю модуль зрения...", false);
            Task.Run(delegate()
            {
                string active = _engine.GetActiveLlamaModelPath();
                string err = _engine.StartLlama(active, _perfMode, next);
                if (!string.IsNullOrEmpty(err))
                {
                    Dispatcher.BeginInvoke(new Action(delegate() { card.Text = "Ошибка: " + err; }));
                    return;
                }
                WaitModelReady(card, next ? "✓ Vision (mmproj) включён" : "✓ Vision отключён");
            });
        }

        private void SwitchModel(ModelEntry m)
        {
            if (m.Active) return;
            var card = AddStatusCard(string.Format("⏳ Загружаю модель {0} ({1} ГБ)...", m.File, m.Gb), false);
            Task.Run(delegate()
            {
                string err = _engine.StartLlama(m.Path, _perfMode, Paths.CurrentConfig.visionEnabled);
                if (!string.IsNullOrEmpty(err))
                {
                    Dispatcher.BeginInvoke(new Action(delegate() { card.Text = "Ошибка: " + err; }));
                    return;
                }
                WaitModelReady(card, string.Format("✓ Модель {0} загружена", m.File));
            });
        }

        private void WaitModelReady(TextBlock card, string okMsg)
        {
            Dispatcher.BeginInvoke(new Action(delegate()
            {
                card.Text = okMsg;
                card.Foreground = MakeBrush(134, 239, 172);
                RefreshModelBadge();
                PollEngineStatus();
            }));
        }

        private void ShowEffortMenu(object sender, RoutedEventArgs e)
        {
            var cm = new ContextMenu();
            AddMenuOption(cm, "По умолчанию", _effort == "default", delegate { SetEffort("default"); });
            AddMenuOption(cm, "Выкл (без рассуждений)", _effort == "off", delegate { SetEffort("off"); });
            AddMenuOption(cm, "Низкий", _effort == "low", delegate { SetEffort("low"); });
            AddMenuOption(cm, "Высокий", _effort == "high", delegate { SetEffort("high"); });
            AddMenuOption(cm, "Очень высокий", _effort == "xhigh", delegate { SetEffort("xhigh"); });
            OpenMenuAt((Button)sender, cm);
        }

        private void SetEffort(string val)
        {
            _effort = val;
            Paths.CurrentConfig.effort = val;
            Paths.SaveConfig();
        }

        private void ShowCtxDetails(object sender, RoutedEventArgs e)
        {
            if (_ctxPopup == null) BuildCtxPopup();
            if (_ctxPopup.IsOpen)
            {
                _ctxPopup.IsOpen = false;
                return;
            }
            UpdateCtxPopupValues();
            _ctxPopup.IsOpen = true;
        }

        private void BuildCtxPopup()
        {
            var card = new Border
            {
                Width = 290,
                Background = MakeBrush(28, 28, 30),
                BorderBrush = MakeBrush(48, 48, 51),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16, 14, 16, 14)
            };
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 24,
                ShadowDepth = 6,
                Opacity = 0.65
            };

            var sp = new StackPanel();
            var topRow = new DockPanel();
            _ctxCountTxt = new TextBlock { Text = "0 / 32,77 тыс.", Foreground = TextMuted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(_ctxCountTxt, Dock.Right);
            topRow.Children.Add(_ctxCountTxt);
            topRow.Children.Add(new TextBlock { Text = "Контекст", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 13 });
            sp.Children.Add(topRow);

            var barBg = new Border { Height = 4, Background = MakeBrush(46, 46, 50), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 8, 0, 6) };
            _ctxBarFill = new Border { Height = 4, Width = 0, Background = Brushes.White, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
            barBg.Child = _ctxBarFill;
            sp.Children.Add(barBg);

            _ctxRemainTxt = new TextBlock { Text = "0% использовано", Foreground = TextMuted, FontSize = 11.5 };
            sp.Children.Add(_ctxRemainTxt);
            sp.Children.Add(new Border { Height = 1, Background = MakeBrush(44, 44, 47), Margin = new Thickness(0, 10, 0, 10) });

            sp.Children.Add(new TextBlock { Text = "Сведения об использовании токенов", Foreground = MakeBrush(212, 212, 216), FontWeight = FontWeights.Medium, FontSize = 12.5 });
            sp.Children.Add(new TextBlock { Text = "ЗА ВСЕ ОБРАЩЕНИЯ", Foreground = MakeBrush(113, 113, 122), FontSize = 10.5, Margin = new Thickness(0, 9, 0, 4) });
            _ctxTotPromptTxt = AddCtxStatRow(sp, "Оценено токенов запроса", false);
            _ctxTotGenTxt = AddCtxStatRow(sp, "Сгенерировано токенов", false);

            sp.Children.Add(new TextBlock { Text = "ПОСЛЕДНЕЕ ОБРАЩЕНИЕ • КЭШ KV", Foreground = MakeBrush(113, 113, 122), FontSize = 10.5, Margin = new Thickness(0, 9, 0, 4) });
            _ctxLastPromptTxt = AddCtxStatRow(sp, "Запрос", false);
            _ctxLastGenTxt = AddCtxStatRow(sp, "Сгенерировано", false);

            sp.Children.Add(new Border { Height = 1, Background = MakeBrush(44, 44, 47), Margin = new Thickness(0, 10, 0, 8) });
            _ctxKvTotalTxt = AddCtxStatRow(sp, "Всего в кэше KV", true);
            _ctxSpeedTxt = AddCtxStatRow(sp, "Средняя скорость", false);

            card.Child = sp;
            _ctxPopup = new System.Windows.Controls.Primitives.Popup
            {
                Child = card,
                PlacementTarget = _ctxBtn,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
                HorizontalOffset = -210,
                VerticalOffset = -10,
                AllowsTransparency = true,
                StaysOpen = false,
                PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.Fade
            };
        }

        private TextBlock AddCtxStatRow(StackPanel parent, string label, bool boldVal)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var valTb = new TextBlock
            {
                Text = "0",
                Foreground = boldVal ? Brushes.White : TextMuted,
                FontWeight = boldVal ? FontWeights.SemiBold : FontWeights.Normal,
                FontSize = 12
            };
            DockPanel.SetDock(valTb, Dock.Right);
            row.Children.Add(valTb);
            row.Children.Add(new TextBlock { Text = label, Foreground = TextMuted, FontSize = 12 });
            parent.Children.Add(row);
            return valTb;
        }

        private void UpdateCtxPopupValues()
        {
            if (_ctxPopup == null) return;
            int kv = _lastPrompt + _lastGen;
            int approx = kv > 0 ? kv : _engine.BuildCleanMessagesForApi(_messages, _visionSupported).Count * 150;
            double pct = Math.Min(100.0, Math.Round((approx / (double)_maxCtx) * 1000.0) / 10.0);
            double remainK = Math.Max(0, (_maxCtx - approx) / 1000.0);

            _ctxCountTxt.Text = string.Format("{0} / {1:0.00} тыс.", approx, _maxCtx / 1000.0);
            _ctxBarFill.Width = Math.Round(256.0 * (pct / 100.0));
            _ctxRemainTxt.Text = string.Format("{0:0.#}% использовано  •  {1:0.00} тыс. осталось", pct, remainK);
            _ctxTotPromptTxt.Text = _totPrompt + " ток";
            _ctxTotGenTxt.Text = _totGen + " ток";
            _ctxLastPromptTxt.Text = _lastPrompt + " ток";
            _ctxLastGenTxt.Text = _lastGen + " ток";
            _ctxKvTotalTxt.Text = kv + " ток";
            _ctxSpeedTxt.Text = string.Format("{0:0.00} т/с", _lastSpeed);
        }

        private void AddMenuOption(ContextMenu cm, string header, bool isChecked, Action onClick)
        {
            var mi = new MenuItem { Header = (isChecked ? "✓  " : "     ") + header, Background = MakeBrush(28, 28, 30), Foreground = TextPrimary };
            mi.Click += delegate { onClick(); };
            cm.Items.Add(mi);
        }

        private void OpenMenuAt(Button target, ContextMenu cm)
        {
            cm.PlacementTarget = target;
            cm.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            cm.IsOpen = true;
        }

        // === Chat Management ===
        private void NewChat()
        {
            _engine.ResetEngineMemory();
            _currentChatFile = "chat_" + DateTime.Now.ToString("yyyy-MM-ddTHH-mm-ss-fff") + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".json";
            _messages = new List<Dictionary<string, object>>
            {
                new Dictionary<string, object> { { "role", "system" }, { "content", _engine.GetSystemPrompt(_currentProject) } }
            };
            _totPrompt = _totGen = _lastPrompt = _lastGen = 0;
            _lastSpeed = 0;
            RenderAllMessages();
            RenderChatsSidebar();
            UpdateCtxUI();
        }

        private void OpenChat(string file)
        {
            List<Dictionary<string, object>> loaded;
            try { loaded = _engine.LoadChat(file); }
            catch
            {
                if (string.IsNullOrEmpty(_currentChatFile)) NewChat();
                AddStatusCard("Чат не удалось открыть. Проверьте файл и профиль Windows.", true);
                return;
            }
            if (loaded.Count == 0)
            {
                NewChat();
                return;
            }
            _engine.ResetEngineMemory();
            _currentChatFile = file;
            _messages = loaded;
            RecalcStats();
            RenderAllMessages();
            RenderChatsSidebar();
        }

        private void RecalcStats()
        {
            _totPrompt = _totGen = _lastPrompt = _lastGen = 0;
            _lastSpeed = 0;
            foreach (var m in _messages)
            {
                var meta = m.ContainsKey("_meta") ? m["_meta"] as Dictionary<string, object> : null;
                if (meta == null) continue;
                int pt = GetInt(meta, "promptTok", 0);
                int gt = GetInt(meta, "genTok", 0);
                if (pt > 0) { _totPrompt += pt; _lastPrompt = pt; }
                if (gt > 0) { _totGen += gt; _lastGen = gt; _lastSpeed = GetDbl(meta, "genTps", _lastSpeed); }
            }
        }

        private void UpdateCtxUI()
        {
            int kv = _lastPrompt + _lastGen;
            if (kv == 0) kv = _engine.BuildCleanMessagesForApi(_messages, _visionSupported).Count * 150;
            double pct = Math.Min(100.0, Math.Round((kv / (double)_maxCtx) * 1000.0) / 10.0);
            _ctxBtn.Content = string.Format("◔ {0:0}%", pct);
        }

        private void SaveChat(bool force)
        {
            if (string.IsNullOrEmpty(_currentChatFile)) return;
            if (!force && (DateTime.UtcNow - _lastSaveTime).TotalMilliseconds < 1500) return;
            _lastSaveTime = DateTime.UtcNow;
            try
            {
                _engine.SaveChatAtomic(_currentChatFile, _messages);
                _chatSaveFailed = false;
                if (force) RenderChatsSidebar();
            }
            catch
            {
                if (!_chatSaveFailed)
                    AddStatusCard("Не удалось сохранить зашифрованный чат. Проверьте доступ к папке и профиль Windows.", true);
                _chatSaveFailed = true;
            }
        }

        // === Rendering Messages ===
        private void RenderAllMessages()
        {
            _messagesPanel.Children.Clear();
            for (int i = 0; i < _messages.Count; i++)
            {
                var m = _messages[i];
                string role = GetStr(m, "role");
                if (role == "user")
                {
                    if (m.ContainsKey("_visionInternal") && Convert.ToBoolean(m["_visionInternal"])) continue;
                    string txt = "";
                    var imgs = new List<string>();
                    object contentObj = m.ContainsKey("content") ? m["content"] : null;
                    if (contentObj is string) txt = (string)contentObj;
                    else if (contentObj is System.Collections.IEnumerable)
                    {
                        foreach (var po in (System.Collections.IEnumerable)contentObj)
                        {
                            var pd = po as Dictionary<string, object>;
                            if (pd == null) continue;
                            if (GetStr(pd, "type") == "text") txt += (txt == "" ? "" : "\n") + GetStr(pd, "text");
                            else if (GetStr(pd, "type") == "image_url")
                            {
                                var iu = pd.ContainsKey("image_url") ? pd["image_url"] as Dictionary<string, object> : null;
                                if (iu != null) imgs.Add(GetStr(iu, "url"));
                            }
                        }
                    }
                    AddUserBubble(txt, imgs, m.ContainsKey("_meta") ? m["_meta"] as Dictionary<string, object> : null, i);
                }
                else if (role == "assistant")
                {
                    if (m.ContainsKey("_activities") && m["_activities"] is System.Collections.IEnumerable)
                    {
                        int sec = GetInt(m, "_actSeconds", 0);
                        var grp = CreateActivityGroup(sec, true);
                        foreach (var ao in (System.Collections.IEnumerable)m["_activities"])
                        {
                            var ad = ao as Dictionary<string, object>;
                            if (ad != null) AddActivityRow(grp, ad);
                        }
                    }
                    string content = GetStr(m, "content");
                    string think = GetStr(m, "reasoning_content");
                    if (!string.IsNullOrEmpty(content) || !string.IsNullOrEmpty(think))
                    {
                        ExtractThink(content, ref think, out content);
                        var ui = AddAssistantBubble(content, think, m.ContainsKey("_meta") ? m["_meta"] as Dictionary<string, object> : null, i);
                        if (string.IsNullOrEmpty(think)) ui.ThinkExpander.Visibility = Visibility.Collapsed;
                    }
                }
            }
            UpdateCtxUI();
            _chatScroll.ScrollToEnd();
        }

        private class AssistantUiRefs
        {
            public Expander ThinkExpander;
            public TextBox ThinkBody;
            public TextBox StreamBox;
            public StackPanel MarkdownHost;
            public TextBlock MetaLine;
        }

        private void AddUserBubble(string text, List<string> imgs, Dictionary<string, object> meta, int msgIndex)
        {
            var outer = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 14), MaxWidth = 680 };
            var bd = new Border
            {
                Background = BgUserBubble,
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14, 10, 14, 10)
            };
            var sp = new StackPanel();
            if (!string.IsNullOrEmpty(text))
            {
                sp.Children.Add(new TextBox
                {
                    Text = text,
                    IsReadOnly = true,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = TextPrimary,
                    FontSize = 14.5,
                    TextWrapping = TextWrapping.Wrap
                });
            }
            if (imgs != null)
            {
                foreach (string src in imgs)
                {
                    var img = CreateThumbnailImage(src, 220, 150);
                    if (img != null) { img.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(img); }
                }
            }
            bd.Child = sp;
            outer.Children.Add(bd);

            var acts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 3, 4, 0) };
            if (meta != null)
            {
                acts.Children.Add(new TextBlock
                {
                    Text = string.Format("{0} ток  •  {1} с  •  {2} т/с   ", GetStr(meta, "promptTok"), GetStr(meta, "promptSec"), GetStr(meta, "promptTps")),
                    FontSize = 11.5,
                    Foreground = TextMuted,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            AddActionIcon(acts, "📋", "Копировать", delegate { try { Clipboard.SetText(text); } catch { } });
            AddActionIcon(acts, "🗑", "Удалить", delegate { DeleteMsg(msgIndex); });
            outer.Children.Add(acts);

            _messagesPanel.Children.Add(outer);
            _chatScroll.ScrollToEnd();
        }

        private AssistantUiRefs AddAssistantBubble(string content, string think, Dictionary<string, object> meta, int msgIndex)
        {
            var outer = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };

            var thinkBody = new TextBox
            {
                Text = think ?? "",
                IsReadOnly = true,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = TextMuted,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Padding = new Thickness(10, 4, 4, 4)
            };
            var thinkWrap = new Border { BorderBrush = MakeBrush(55, 55, 60), BorderThickness = new Thickness(2, 0, 0, 0), Child = thinkBody };
            var thinkExp = new Expander
            {
                Header = new TextBlock { Text = "Рассуждение", Foreground = TextMuted, FontSize = 13 },
                Content = thinkWrap,
                IsExpanded = false,
                Margin = new Thickness(0, 0, 0, 6),
                Visibility = string.IsNullOrEmpty(think) ? Visibility.Collapsed : Visibility.Visible
            };
            outer.Children.Add(thinkExp);

            var streamBox = new TextBox
            {
                Text = "",
                IsReadOnly = true,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = TextPrimary,
                FontSize = 14.5,
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
                Padding = new Thickness(0)
            };
            outer.Children.Add(streamBox);

            var mdHost = new StackPanel();
            MarkdownWpf.Render(mdHost, content);
            outer.Children.Add(mdHost);

            var metaLine = new TextBlock
            {
                Text = FormatAssistantMeta(meta),
                FontSize = 12,
                Foreground = TextMuted,
                Margin = new Thickness(0, 6, 0, 2)
            };
            outer.Children.Add(metaLine);

            var acts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            AddActionIcon(acts, "📋", "Копировать", delegate
            {
                if (msgIndex < _messages.Count) try { Clipboard.SetText(GetStr(_messages[msgIndex], "content")); } catch { }
            });
            AddActionIcon(acts, "🔄", "Перегенерировать", delegate { RegenFrom(msgIndex); });
            AddActionIcon(acts, "🗑", "Удалить", delegate { DeleteMsg(msgIndex); });
            outer.Children.Add(acts);

            _messagesPanel.Children.Add(outer);
            _chatScroll.ScrollToEnd();
            return new AssistantUiRefs { ThinkExpander = thinkExp, ThinkBody = thinkBody, StreamBox = streamBox, MarkdownHost = mdHost, MetaLine = metaLine };
        }

        private string FormatAssistantMeta(Dictionary<string, object> meta)
        {
            string badge = string.Format("{0} ({1})", _activeModelShort, _activeModelTag);
            if (meta == null) return badge;
            return string.Format("{0}   •   {1} токенов   •   {2} с   •   {3} т/с",
                badge, GetStr(meta, "genTok"), GetStr(meta, "genSec"), GetStr(meta, "genTps"));
        }

        private void AddActionIcon(StackPanel host, string icon, string tip, Action click)
        {
            var b = new Button { Content = icon, ToolTip = tip, FontSize = 12, Foreground = TextMuted, Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(0, 0, 4, 0) };
            b.Click += delegate { click(); };
            host.Children.Add(b);
        }

        private Expander CreateActivityGroup(int seconds, bool done)
        {
            var itemsPanel = new StackPanel { Margin = new Thickness(12, 4, 0, 4) };
            var bd = new Border { BorderBrush = BorderSubtle, BorderThickness = new Thickness(1, 0, 0, 0), Child = itemsPanel };
            var exp = new Expander
            {
                Header = new TextBlock
                {
                    Text = done ? string.Format("Выполнено за {0}с", seconds) : string.Format("Выполняю... {0}с", seconds),
                    Foreground = TextMuted,
                    FontSize = 13
                },
                Content = bd,
                IsExpanded = true,
                Margin = new Thickness(0, 0, 0, 8),
                Tag = itemsPanel
            };
            _messagesPanel.Children.Add(exp);
            _chatScroll.ScrollToEnd();
            return exp;
        }

        private void AddActivityRow(Expander grp, Dictionary<string, object> act)
        {
            var panel = grp.Tag as StackPanel;
            if (panel == null) return;

            string name = GetStr(act, "name");
            string target = GetStr(act, "target");
            string output = GetStr(act, "output");
            string imgUrl = GetStr(act, "imageDataUrl");
            var diff = act.ContainsKey("diff") ? act["diff"] as Dictionary<string, object> : null;

            string label = name;
            if (name == "run_command") label = "⚡ Команда: " + (target.Length > 65 ? target.Substring(0, 65) : target);
            else if (name == "open_app") label = "🚀 Открыто: " + target;
            else if (name == "screen_capture") label = "📷 Скриншот экрана (" + (string.IsNullOrEmpty(target) ? "primary" : target) + ")";
            else if (name == "desktop_action") label = "🖱 Действие: " + target;
            else if (name == "write_file")
            {
                string fn = System.IO.Path.GetFileName(target);
                string d = diff != null ? string.Format("  +{0} -{1}", GetStr(diff, "added"), GetStr(diff, "removed")) : "";
                label = "📝 Файл: " + fn + d;
            }
            else if (name == "read_file") label = "📖 Прочитан: " + System.IO.Path.GetFileName(target);
            else if (name == "list_dir") label = "📁 Папка: " + target;

            var rowStack = new StackPanel { Margin = new Thickness(0, 2, 0, 4) };
            var outBox = new Border
            {
                Visibility = Visibility.Collapsed,
                Background = MakeBrush(17, 17, 19),
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(12, 4, 0, 2),
                Child = new TextBox
                {
                    Text = output,
                    IsReadOnly = true,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = TextMuted,
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    MaxHeight = 180,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    TextWrapping = TextWrapping.Wrap
                }
            };

            var headBtn = new Button
            {
                Content = label + "  ›",
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Foreground = TextMuted,
                FontSize = 12.5,
                Padding = new Thickness(4, 2, 6, 2)
            };
            headBtn.Click += delegate
            {
                outBox.Visibility = outBox.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            };
            rowStack.Children.Add(headBtn);
            rowStack.Children.Add(outBox);

            if (!string.IsNullOrEmpty(imgUrl))
            {
                var thumb = CreateThumbnailImage(imgUrl, 280, 160);
                if (thumb != null) { thumb.Margin = new Thickness(12, 4, 0, 2); rowStack.Children.Add(thumb); }
            }

            panel.Children.Add(rowStack);
            _chatScroll.ScrollToEnd();
        }

        private TextBlock AddStatusCard(string text, bool isErr)
        {
            var tb = new TextBlock
            {
                Text = text,
                Foreground = isErr ? MakeBrush(252, 165, 165) : MakeBrush(147, 197, 253),
                FontSize = 12.5
            };
            var bd = new Border
            {
                Background = MakeBrush(29, 29, 31),
                BorderBrush = isErr ? MakeBrush(92, 38, 38) : MakeBrush(46, 59, 82),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 4, 0, 10),
                Child = tb
            };
            _messagesPanel.Children.Add(bd);
            _chatScroll.ScrollToEnd();
            return tb;
        }

        private Image CreateThumbnailImage(string dataUrl, int maxW, int maxH)
        {
            try
            {
                int comma = dataUrl.IndexOf(',');
                if (comma < 0) return null;
                byte[] raw = Convert.FromBase64String(dataUrl.Substring(comma + 1));
                var bmp = new BitmapImage();
                using (var ms = new MemoryStream(raw))
                {
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                }
                var img = new Image
                {
                    Source = bmp,
                    MaxWidth = maxW,
                    MaxHeight = maxH,
                    Stretch = Stretch.Uniform,
                    Cursor = Cursors.Hand,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    ToolTip = "Нажмите для увеличения"
                };
                img.MouseLeftButtonUp += delegate
                {
                    var zw = new Window
                    {
                        Title = "Просмотр скриншота",
                        Width = 1100,
                        Height = 720,
                        Background = Brushes.Black,
                        Owner = this,
                        WindowStartupLocation = WindowStartupLocation.CenterOwner,
                        Content = new Image { Source = bmp, Stretch = Stretch.Uniform }
                    };
                    zw.ShowDialog();
                };
                return img;
            }
            catch { return null; }
        }

        // === Input & Attachments ===
        private void OnAttachClick(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = "Все файлы|*.*|Изображения|*.png;*.jpg;*.jpeg;*.webp" };
            if (dlg.ShowDialog(this) == true) AttachFilePaths(dlg.FileNames);
        }

        private void OnFilesDrop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null) AttachFilePaths(files);
            }
        }

        private void AttachFilePaths(string[] files)
        {
            foreach (string f in files)
            {
                string ext = System.IO.Path.GetExtension(f).ToLowerInvariant();
                if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".webp" || ext == ".bmp")
                {
                    try
                    {
                        byte[] bytes = File.ReadAllBytes(f);
                        string mime = ext == ".png" ? "image/png" : "image/jpeg";
                        _attachments.Add(new AttachedItem { Name = System.IO.Path.GetFileName(f), IsImage = true, DataUrl = "data:" + mime + ";base64," + Convert.ToBase64String(bytes) });
                    }
                    catch { }
                }
                else
                {
                    _attachments.Add(new AttachedItem { Name = f, IsImage = false });
                }
            }
            UpdateAttachBar();
        }

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                OnSendOrStop();
                return;
            }
            if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                if (Clipboard.ContainsImage())
                {
                    try
                    {
                        var bmpSrc = Clipboard.GetImage();
                        if (bmpSrc != null)
                        {
                            var enc = new PngBitmapEncoder();
                            enc.Frames.Add(BitmapFrame.Create(bmpSrc));
                            using (var ms = new MemoryStream())
                            {
                                enc.Save(ms);
                                _attachments.Add(new AttachedItem
                                {
                                    Name = "clipboard_" + DateTime.Now.ToString("HHmmss") + ".png",
                                    IsImage = true,
                                    DataUrl = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray())
                                });
                                UpdateAttachBar();
                            }
                            e.Handled = true;
                        }
                    }
                    catch { }
                }
            }
        }

        private void UpdateAttachBar()
        {
            if (_attachments.Count == 0)
            {
                _attachBar.Visibility = Visibility.Collapsed;
                _attachText.Text = "";
            }
            else
            {
                var names = new List<string>();
                foreach (var a in _attachments) names.Add(System.IO.Path.GetFileName(a.Name));
                _attachText.Text = "Прикреплено: " + string.Join(", ", names.ToArray());
                _attachBar.Visibility = Visibility.Visible;
            }
        }

        // === Generation Loop ===
        private void OnSendOrStop()
        {
            if (_isGenerating)
            {
                if (_genCts != null) _genCts.Cancel();
            }
            else
            {
                SendMessage();
            }
        }

        private async void SendMessage()
        {
            if (_isGenerating) return;
            string text = (_inputBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text) && _attachments.Count == 0) return;

            _inputBox.Text = "";
            object userContent;
            if (_attachments.Count > 0)
            {
                var parts = new List<object>();
                if (!string.IsNullOrEmpty(text)) parts.Add(new Dictionary<string, object> { { "type", "text" }, { "text", text } });
                foreach (var att in _attachments)
                {
                    if (att.IsImage)
                        parts.Add(new Dictionary<string, object> { { "type", "image_url" }, { "image_url", new Dictionary<string, object> { { "url", att.DataUrl } } } });
                    else
                        parts.Add(new Dictionary<string, object> { { "type", "text" }, { "text", "[Прикреплён файл: " + att.Name + "]" } });
                }
                userContent = parts;
                _attachments.Clear();
                UpdateAttachBar();
            }
            else
            {
                userContent = text;
            }

            _messages.Add(new Dictionary<string, object> { { "role", "user" }, { "content", userContent } });
            if (_messages.Count == 2)
            {
                string titleSrc = !string.IsNullOrEmpty(text) ? text : "Скриншот / файл";
                titleSrc = Regex.Replace(titleSrc, @"\s+", " ").Trim();
                if (titleSrc.Length > 34) titleSrc = titleSrc.Substring(0, 34) + "…";
                _engine.SetChatTitle(_currentChatFile, titleSrc);
            }
            SaveChat(true);
            RenderAllMessages();
            await RunCompletionLoopAsync();
        }

        private void DeleteMsg(int idx)
        {
            if (_isGenerating || idx < 0 || idx >= _messages.Count) return;
            _messages.RemoveAt(idx);
            RecalcStats();
            SaveChat(true);
            RenderAllMessages();
        }

        private async void RegenFrom(int idx)
        {
            if (_isGenerating || idx < 0 || idx >= _messages.Count) return;
            _messages.RemoveRange(idx, _messages.Count - idx);
            RecalcStats();
            RenderAllMessages();
            await RunCompletionLoopAsync();
        }

        private void SetGenerating(bool active)
        {
            _isGenerating = active;
            _sendBtn.Content = active ? "■" : "↑";
            _sendBtn.ToolTip = active ? "Остановить генерацию" : "Отправить";
        }

        private async Task RunCompletionLoopAsync()
        {
            SetGenerating(true);
            Expander actGrp = null;
            var actList = new List<object>();
            DateTime actStart = DateTime.UtcNow;
            DispatcherTimer actTimer = null;

            try
            {
                for (int step = 0; step < 30; step++)
                {
                    var cleanMsgs = _engine.BuildCleanMessagesForApi(_messages, _visionSupported);
                    var ui = AddAssistantBubble("", "", null, _messages.Count);
                    ui.ThinkExpander.Visibility = Visibility.Visible;
                    ((TextBlock)ui.ThinkExpander.Header).Text = "Рассуждаю...";

                    var draftMsg = new Dictionary<string, object>
                    {
                        { "role", "assistant" },
                        { "content", "" },
                        { "reasoning_content", "" },
                        { "_partial", true }
                    };
                    _messages.Add(draftMsg);

                    _genCts = new CancellationTokenSource();
                    DateTime lastUiTick = DateTime.MinValue;
                    int streamedBodyLen = 0;
                    int streamedThinkLen = 0;

                    StreamResult sr = await _engine.StreamCompletionAsync(cleanMsgs, _effort, delegate(string curContent, string curReason, StreamResult curStats)
                    {
                        if (curStats.GenTokens > 0 && (DateTime.UtcNow - lastUiTick).TotalMilliseconds < 70) return;
                        lastUiTick = DateTime.UtcNow;
                        Dispatcher.BeginInvoke(new Action(delegate()
                        {
                            string th = curReason;
                            string body = curContent;
                            ExtractThink(curContent, ref th, out body);
                            if (th.Length > streamedThinkLen)
                            {
                                ui.ThinkBody.Text = th;
                                streamedThinkLen = th.Length;
                            }
                            if (!string.IsNullOrEmpty(th) && string.IsNullOrEmpty(body))
                            {
                                ((TextBlock)ui.ThinkExpander.Header).Text = string.Format("Рассуждаю... ({0} симв.)", th.Length);
                            }
                            if (!string.IsNullOrEmpty(body))
                            {
                                ((TextBlock)ui.ThinkExpander.Header).Text = "Рассуждение";
                                ui.MarkdownHost.Visibility = Visibility.Collapsed;
                                ui.StreamBox.Visibility = Visibility.Visible;
                                if (body.Length > streamedBodyLen && body.StartsWith(ui.StreamBox.Text, StringComparison.Ordinal))
                                {
                                    ui.StreamBox.AppendText(body.Substring(streamedBodyLen));
                                }
                                else if (body.Length != streamedBodyLen)
                                {
                                    ui.StreamBox.Text = body;
                                }
                                streamedBodyLen = body.Length;
                            }
                            if (curStats.GenTokens > 0)
                            {
                                ui.MetaLine.Text = string.Format("{0} ({1})   •   {2} ток   •   {3:0.0} с   •   {4:0.00} т/с",
                                    _activeModelShort, _activeModelTag, curStats.GenTokens, curStats.GenMs / 1000.0, curStats.GenTps);
                                UpdateMonitorSpeed(curStats, true);
                            }
                            else if (!string.IsNullOrEmpty(curStats.Phase))
                            {
                                ui.MetaLine.Text = curStats.Phase;
                            }
                            draftMsg["content"] = curContent;
                            draftMsg["reasoning_content"] = curReason;
                            _chatScroll.ScrollToEnd();
                            SaveChat(false);
                        }));
                    }, _genCts.Token);

                    if (!string.IsNullOrEmpty(sr.Error))
                    {
                        string errText = sr.Content + "\n\n> ⚠️ **Ошибка движка:** " + sr.Error;
                        draftMsg["content"] = errText;
                        draftMsg.Remove("_partial");
                        MarkdownWpf.Render(ui.MarkdownHost, errText);
                        SaveChat(true);
                        break;
                    }

                    // Finalize stats
                    _totPrompt += sr.PromptTokens;
                    _totGen += sr.GenTokens;
                    _lastPrompt = sr.PromptTokens;
                    _lastGen = sr.GenTokens;
                    _lastSpeed = sr.GenTps;

                    for (int i = _messages.Count - 1; i >= 0; i--)
                    {
                        if (GetStr(_messages[i], "role") == "user" && !(_messages[i].ContainsKey("_visionInternal") && Convert.ToBoolean(_messages[i]["_visionInternal"])))
                        {
                            _messages[i]["_meta"] = new Dictionary<string, object>
                            {
                                { "promptTok", sr.PromptTokens },
                                { "promptSec", string.Format("{0:0.0}", sr.PromptMs / 1000.0) },
                                { "promptTps", string.Format("{0:0.00}", sr.PromptTps) }
                            };
                            break;
                        }
                    }

                    string finalContent = sr.Content + (sr.Aborted ? "\n\n*(Остановлено пользователем)*" : "");
                    draftMsg["content"] = finalContent;
                    draftMsg["reasoning_content"] = sr.Reasoning;
                    var finalMeta = new Dictionary<string, object>
                    {
                        { "genTok", sr.GenTokens },
                        { "genSec", string.Format("{0:0.0}", sr.GenMs / 1000.0) },
                        { "genTps", string.Format("{0:0.00}", sr.GenTps) }
                    };
                    draftMsg["_meta"] = finalMeta;
                    draftMsg.Remove("_partial");
                    if (!sr.Aborted && sr.ToolCalls.Count > 0) draftMsg["tool_calls"] = sr.ToolCalls;

                    {
                        string th = sr.Reasoning;
                        string bd = finalContent;
                        ExtractThink(finalContent, ref th, out bd);
                        ui.ThinkBody.Text = th;
                        if (string.IsNullOrEmpty(th)) ui.ThinkExpander.Visibility = Visibility.Collapsed;
                        else ((TextBlock)ui.ThinkExpander.Header).Text = "Рассуждение";
                        ui.StreamBox.Visibility = Visibility.Collapsed;
                        ui.MarkdownHost.Visibility = Visibility.Visible;
                        MarkdownWpf.Render(ui.MarkdownHost, bd);
                        ui.MetaLine.Text = FormatAssistantMeta(finalMeta);
                        UpdateMonitorSpeed(sr, false);
                    }
                    SaveChat(true);

                    if (!sr.Aborted && sr.ToolCalls.Count > 0)
                    {
                        if (actGrp == null)
                        {
                            actGrp = CreateActivityGroup(0, false);
                            actStart = DateTime.UtcNow;
                            actTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                            actTimer.Tick += delegate
                            {
                                if (actGrp != null)
                                    ((TextBlock)actGrp.Header).Text = string.Format("Выполняю... {0}с", (int)(DateTime.UtcNow - actStart).TotalSeconds);
                            };
                            actTimer.Start();
                        }

                        string pendingVisionImg = "";
                        foreach (var tc in sr.ToolCalls)
                        {
                            var fn = tc["function"] as Dictionary<string, object>;
                            string name = GetStr(fn, "name");
                            string rawArgs = GetStr(fn, "arguments");
                            Dictionary<string, object> parsedArgs;
                            string parseErr;
                            if (!TryParseToolArgs(rawArgs, out parsedArgs, out parseErr))
                            {
                                _messages.Add(new Dictionary<string, object> { { "role", "tool" }, { "tool_call_id", GetStr(tc, "id") }, { "content", "ERROR: " + parseErr } });
                                SaveChat(true);
                                continue;
                            }

                            string target = BuildTargetLabel(name, parsedArgs);
                            string cwd = _currentProject != null ? _currentProject.path : Paths.WorkspaceDir;
                            string permissionMode = _permMode;
                            bool turboSession = _turboSession;
                            bool allowedByTurbo = turboSession && LocalSecurity.IsTurboTool(name);
                            bool approved = false;
                            string approvedOutsidePath = null;
                            bool outside = false;
                            if (LocalSecurity.IsFileTool(name))
                            {
                                try
                                {
                                    target = LocalSecurity.InspectFilePath(cwd, GetStr(parsedArgs, "path"), out outside);
                                    parsedArgs["path"] = target;
                                }
                                catch (Exception ex)
                                {
                                    _messages.Add(new Dictionary<string, object> { { "role", "tool" }, { "tool_call_id", GetStr(tc, "id") }, { "content", "Файловая операция отклонена: " + ex.Message } });
                                    SaveChat(true);
                                    continue;
                                }
                            }

                            if (!allowedByTurbo && (outside || LocalSecurity.NeedsApproval(permissionMode, name)))
                            {
                                approved = ShowDarkConfirmDialog(
                                    outside ? "Разрешить доступ вне проекта?" : string.Format("Разрешить: {0}?", name),
                                    "Операция: " + name + "\nПапка проекта: " + cwd +
                                    (outside ? "\nПолный путь: " + target : "") +
                                    "\n\n" + Paths.CreateSerializer().Serialize(parsedArgs),
                                    outside ? "Разрешить один раз" : "Выполнить");
                                if (!approved)
                                {
                                    _messages.Add(new Dictionary<string, object> { { "role", "tool" }, { "tool_call_id", GetStr(tc, "id") }, { "content", "Cancelled by user." } });
                                    SaveChat(true);
                                    continue;
                                }
                                if (outside) approvedOutsidePath = target;
                            }

                            if (name == "desktop_action" && DesktopTools.IsFailsafeTriggered())
                            {
                                if (_genCts != null) { try { _genCts.Cancel(); } catch { } }
                                var fsObj = new Dictionary<string, object>
                                {
                                    { "name", name },
                                    { "target", target },
                                    { "output", "Прервано failsafe (нажата Esc или курсор в левом верхнем углу экрана)." },
                                    { "diff", null },
                                    { "imageDataUrl", "" }
                                };
                                actList.Add(fsObj);
                                AddActivityRow(actGrp, fsObj);
                                _messages.Add(new Dictionary<string, object> { { "role", "tool" }, { "tool_call_id", GetStr(tc, "id") }, { "content", "Aborted by failsafe." } });
                                SaveChat(true);
                                break;
                            }

                            var tres = await Task.Run(delegate() { return _engine.ExecuteTool(name, parsedArgs, cwd, approved, permissionMode, approvedOutsidePath, turboSession); });

                            var actObj = new Dictionary<string, object>
                            {
                                { "name", name },
                                { "target", target },
                                { "output", GetStr(tres, "output") },
                                { "diff", tres.ContainsKey("diff") ? tres["diff"] : null },
                                { "imageDataUrl", GetStr(tres, "imageDataUrl") }
                            };
                            actList.Add(actObj);
                            AddActivityRow(actGrp, actObj);
                            _messages.Add(new Dictionary<string, object> { { "role", "tool" }, { "tool_call_id", GetStr(tc, "id") }, { "content", GetStr(tres, "output") } });
                            if (!string.IsNullOrEmpty(GetStr(tres, "imageDataUrl")))
                                pendingVisionImg = GetStr(tres, "imageDataUrl");
                            SaveChat(true);
                        }

                        if (!string.IsNullOrEmpty(pendingVisionImg) && _visionSupported)
                        {
                            _messages.Add(new Dictionary<string, object>
                            {
                                { "role", "user" },
                                { "_visionInternal", true },
                                { "content", new object[] {
                                    new Dictionary<string, object> { { "type", "text" }, { "text", "[Вот снимок экрана для анализа зрения. Назови координаты по жёлтым линейкам на русском и продолжай выполнение задачи.]" } },
                                    new Dictionary<string, object> { { "type", "image_url" }, { "image_url", new Dictionary<string, object> { { "url", pendingVisionImg } } } }
                                } }
                            });
                            SaveChat(true);
                        }
                    }
                    else
                    {
                        if (actTimer != null) { actTimer.Stop(); actTimer = null; }
                        if (actGrp != null && actList.Count > 0)
                        {
                            int sec = Math.Max(1, (int)(DateTime.UtcNow - actStart).TotalSeconds);
                            ((TextBlock)actGrp.Header).Text = string.Format("Выполнено за {0}с", sec);
                            draftMsg["_activities"] = actList;
                            draftMsg["_actSeconds"] = sec;
                        }
                        SaveChat(true);
                        UpdateCtxUI();

                        // Auto-compact if huge
                        int totalLen = Paths.CreateSerializer().Serialize(_engine.BuildCleanMessagesForApi(_messages, false)).Length;
                        if (!sr.Aborted && totalLen > 55000)
                        {
                            var card = AddStatusCard("Контекст заполняется — сохраняю краткую выжимку...", false);
                            try
                            {
                                string summary = await _engine.CompactAsync(_engine.BuildCleanMessagesForApi(_messages, false));
                                _messages = new List<Dictionary<string, object>>
                                {
                                    new Dictionary<string, object> { { "role", "system" }, { "content", _engine.GetSystemPrompt(_currentProject) } },
                                    new Dictionary<string, object> { { "role", "system" }, { "content", "Суть предыдущего диалога:\n\n" + summary } }
                                };
                                SaveChat(true);
                                RenderAllMessages();
                            }
                            catch { card.Text = "Не удалось сжать контекст."; }
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                AddStatusCard("⚠️ Ошибка цикла: " + ex.Message, true);
                SaveChat(true);
            }
            finally
            {
                if (actTimer != null) actTimer.Stop();
                if (_genCts != null) { _genCts.Dispose(); _genCts = null; }
                SetGenerating(false);
            }
        }

        private string BuildTargetLabel(string name, Dictionary<string, object> args)
        {
            if (name == "run_command") return GetStr(args, "command");
            if (name == "open_app") return GetStr(args, "target");
            if (name == "screen_capture") return GetStr(args, "mode");
            if (name == "desktop_action")
            {
                string act = GetStr(args, "action");
                if (args.ContainsKey("x") && args.ContainsKey("y"))
                    return string.Format("{0} ({1},{2})", act, GetStr(args, "x"), GetStr(args, "y"));
                if (!string.IsNullOrEmpty(GetStr(args, "keys"))) return act + " " + GetStr(args, "keys");
                if (!string.IsNullOrEmpty(GetStr(args, "text"))) return act + " \"" + GetStr(args, "text") + "\"";
                return act;
            }
            return GetStr(args, "path");
        }

        private static bool TryParseToolArgs(string raw, out Dictionary<string, object> parsed, out string error)
        {
            parsed = new Dictionary<string, object>();
            error = "";
            if (string.IsNullOrWhiteSpace(raw)) return true;
            var ser = Paths.CreateSerializer();
            try
            {
                parsed = ser.Deserialize<Dictionary<string, object>>(raw) ?? new Dictionary<string, object>();
                return true;
            }
            catch { }
            try
            {
                int s = raw.IndexOf('{');
                int e = raw.LastIndexOf('}');
                if (s >= 0 && e > s)
                {
                    parsed = ser.Deserialize<Dictionary<string, object>>(raw.Substring(s, e - s + 1)) ?? new Dictionary<string, object>();
                    return true;
                }
            }
            catch { }
            error = "Невалидный JSON аргументов: " + (raw.Length > 250 ? raw.Substring(0, 250) : raw);
            return false;
        }

        private static void ExtractThink(string raw, ref string think, out string clean)
        {
            clean = raw ?? "";
            var m = Regex.Match(clean, @"<think>([\s\S]*?)(?:</think>([\s\S]*))?$");
            if (m.Success)
            {
                if (string.IsNullOrEmpty(think)) think = m.Groups[1].Value.Trim();
                clean = m.Groups[2].Success ? m.Groups[2].Value.Trim() : "";
            }
        }

        private bool ShowDarkConfirmDialog(string title, string body, string acceptLabel = "Выполнить")
        {
            bool accepted = false;
            var dlg = new Window
            {
                Title = "Подтверждение действия",
                Width = 480,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = MakeBrush(31, 31, 34),
                Foreground = TextPrimary
            };
            var sp = new StackPanel { Margin = new Thickness(18) };
            sp.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(0, 0, 0, 10) });
            var codeBd = new Border
            {
                Background = MakeBrush(20, 20, 22),
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 14),
                Child = new TextBox
                {
                    Text = body,
                    IsReadOnly = true,
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    Foreground = MakeBrush(147, 197, 253),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 200,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                }
            };
            sp.Children.Add(codeBd);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancelBtn = new Button { Content = "Отмена", Background = MakeBrush(44, 44, 48), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
            cancelBtn.Click += delegate { accepted = false; dlg.Close(); };
            var okBtn = new Button { Content = acceptLabel, Background = Brushes.White, Foreground = MakeBrush(23, 23, 23), FontWeight = FontWeights.SemiBold, Padding = new Thickness(16, 7, 16, 7) };
            okBtn.Click += delegate { accepted = true; dlg.Close(); };
            btns.Children.Add(cancelBtn);
            btns.Children.Add(okBtn);
            sp.Children.Add(btns);
            dlg.Content = sp;
            dlg.ShowDialog();
            return accepted;
        }

        private void SetupTrayIcon()
        {
            if (_trayIcon != null) return;
            try
            {
                System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(32, 32);
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.Clear(System.Drawing.Color.FromArgb(24, 24, 27));
                    using (System.Drawing.Pen pen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(16, 163, 127), 2f))
                        g.DrawEllipse(pen, 2, 2, 28, 28);
                    System.Drawing.Point[] bolt = new System.Drawing.Point[]
                    {
                        new System.Drawing.Point(18, 5),
                        new System.Drawing.Point(9, 17),
                        new System.Drawing.Point(16, 17),
                        new System.Drawing.Point(13, 27),
                        new System.Drawing.Point(23, 14),
                        new System.Drawing.Point(16, 14)
                    };
                    using (System.Drawing.SolidBrush br = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(16, 163, 127)))
                        g.FillPolygon(br, bolt);
                }
                System.Drawing.Icon icon = System.Drawing.Icon.FromHandle(bmp.GetHicon());
                _trayIcon = new System.Windows.Forms.NotifyIcon();
                _trayIcon.Icon = icon;
                _trayIcon.Text = "Local AI Agent (Alt+Space)";
                _trayIcon.Visible = true;
                var menu = new System.Windows.Forms.ContextMenuStrip();
                var miToggle = new System.Windows.Forms.ToolStripMenuItem("Открыть / Скрыть (Alt+Space)");
                miToggle.Click += delegate { Dispatcher.BeginInvoke(new Action(ToggleFromTray)); };
                var miExit = new System.Windows.Forms.ToolStripMenuItem("Выход");
                miExit.Click += delegate { Dispatcher.BeginInvoke(new Action(delegate() { _forceExit = true; Close(); })); };
                menu.Items.Add(miToggle);
                menu.Items.Add(miExit);
                _trayIcon.ContextMenuStrip = menu;
                _trayIcon.DoubleClick += delegate { Dispatcher.BeginInvoke(new Action(ToggleFromTray)); };
            }
            catch { }
        }

        private void ToggleFromTray()
        {
            if (IsVisible && WindowState != WindowState.Minimized)
            {
                Hide();
            }
            else
            {
                Show();
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Activate();
                Topmost = true;
                Topmost = false;
                if (_inputBox != null) _inputBox.Focus();
            }
        }

        private void ShowScreenshotMenu(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu { Background = B("#1e1e21"), BorderBrush = B("#38383f"), BorderThickness = new Thickness(1) };
            Action<string, string> addItem = delegate(string label, string mode)
            {
                var mi = new MenuItem { Header = label, Foreground = B("#ececec"), Padding = new Thickness(10, 6, 10, 6) };
                mi.Click += async delegate
                {
                    bool wasVisible = IsVisible;
                    if (wasVisible) Hide();
                    await Task.Delay(220);
                    Dictionary<string, object> res = null;
                    try
                    {
                        res = await Task.Run(delegate() { return DesktopTools.ScreenCapture(mode, false, 0); });
                    }
                    finally
                    {
                        if (wasVisible) { Show(); Activate(); }
                    }
                    if (res != null && res.ContainsKey("imageDataUrl") && res["imageDataUrl"] != null)
                    {
                        string dataUrl = res["imageDataUrl"].ToString();
                        if (!string.IsNullOrEmpty(dataUrl))
                        {
                            _attachments.Add(new AttachedItem { Name = "screenshot-" + mode + ".jpg", IsImage = true, DataUrl = dataUrl });
                            UpdateAttachBar();
                        }
                    }
                };
                menu.Items.Add(mi);
            };
            addItem("Основной экран", "primary");
            addItem("Второй экран", "secondary");
            addItem("Все экраны", "all");
            menu.PlacementTarget = sender as UIElement;
            menu.IsOpen = true;
        }

        private void OpenRenameChatDialog(string fname, string currentTitle)
        {
            var dlg = new Window
            {
                Title = "Переименовать чат",
                Width = 400,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = B("#18181b"),
                Foreground = B("#ececec"),
                ResizeMode = ResizeMode.NoResize
            };
            var sp = new StackPanel { Margin = new Thickness(18) };
            sp.Children.Add(new TextBlock { Text = "Новое название чата:", Foreground = B("#d4d4d8"), FontSize = 13, Margin = new Thickness(0, 0, 0, 8) });
            var tb = new TextBox
            {
                Text = currentTitle ?? "",
                Background = B("#212124"),
                Foreground = B("#ececec"),
                CaretBrush = B("#ececec"),
                BorderBrush = B("#38383f"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                FontSize = 13
            };
            tb.SelectAll();
            sp.Children.Add(tb);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var cancelBtn = new Button { Content = "Отмена", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0), Background = B("#27272a"), Foreground = B("#d4d4d8"), BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
            cancelBtn.Click += delegate { dlg.Close(); };
            var okBtn = new Button { Content = "Сохранить", Padding = new Thickness(14, 7, 14, 7), Background = B("#10a37f"), Foreground = Brushes.White, BorderThickness = new Thickness(0), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand };
            okBtn.Click += delegate
            {
                _engine.SetChatTitle(fname, tb.Text);
                RenderChatsSidebar();
                dlg.Close();
            };
            tb.KeyDown += delegate(object s, KeyEventArgs ke)
            {
                if (ke.Key == Key.Enter) { _engine.SetChatTitle(fname, tb.Text); RenderChatsSidebar(); dlg.Close(); }
                else if (ke.Key == Key.Escape) { dlg.Close(); }
            };
            btns.Children.Add(cancelBtn);
            btns.Children.Add(okBtn);
            sp.Children.Add(btns);
            dlg.Content = sp;
            dlg.Loaded += delegate { tb.Focus(); };
            dlg.ShowDialog();
        }

        private void OpenDownloadModelDialog()
        {
            var dlg = new Window
            {
                Title = "Скачать модель .gguf",
                Width = 520,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = B("#18181b"),
                Foreground = B("#ececec"),
                ResizeMode = ResizeMode.NoResize
            };
            var sp = new StackPanel { Margin = new Thickness(18) };
            sp.Children.Add(new TextBlock { Text = "Прямая ссылка на .gguf файл (например с HuggingFace):", Foreground = B("#d4d4d8"), FontSize = 13, Margin = new Thickness(0, 0, 0, 8) });
            var urlTb = new TextBox
            {
                Text = "https://huggingface.co/",
                Background = B("#212124"),
                Foreground = B("#ececec"),
                CaretBrush = B("#ececec"),
                BorderBrush = B("#38383f"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 6, 8, 6),
                FontSize = 12
            };
            sp.Children.Add(urlTb);

            sp.Children.Add(new TextBlock { Text = "SHA-256 из источника модели (необязательно)", Margin = new Thickness(0, 8, 0, 4) });
            var hashBox = new TextBox { Background = B("#212124"), Foreground = TextPrimary, Padding = new Thickness(8, 6, 8, 6) };
            sp.Children.Add(hashBox);

            var statusTb = new TextBlock { Text = "Файл сохранится в папку models\\", Foreground = B("#9ca3af"), FontSize = 12, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
            sp.Children.Add(statusTb);

            var pb = new ProgressBar { Height = 8, Minimum = 0, Maximum = 100, Value = 0, Margin = new Thickness(0, 8, 0, 0), Background = B("#27272a"), Foreground = B("#10a37f"), BorderThickness = new Thickness(0) };
            sp.Children.Add(pb);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
            var cancelBtn = new Button { Content = "Закрыть", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0), Background = B("#27272a"), Foreground = B("#d4d4d8"), BorderThickness = new Thickness(0), Cursor = Cursors.Hand };
            var dlBtn = new Button { Content = "Скачать", Padding = new Thickness(14, 7, 14, 7), Background = B("#10a37f"), Foreground = Brushes.White, BorderThickness = new Thickness(0), FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand };

            CancellationTokenSource dlCts = null;
            cancelBtn.Click += delegate
            {
                if (dlCts != null) { try { dlCts.Cancel(); } catch { } }
                dlg.Close();
            };
            dlBtn.Click += async delegate
            {
                Uri url;
                if (!Uri.TryCreate(urlTb.Text.Trim(), UriKind.Absolute, out url) || url.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(url.UserInfo))
                {
                    statusTb.Text = "Укажите HTTPS-ссылку на файл GGUF.";
                    return;
                }
                string expectedHash = hashBox.Text.Trim();
                if (expectedHash.Length > 0 && !Regex.IsMatch(expectedHash, @"\A[0-9a-fA-F]{64}\z"))
                {
                    statusTb.Text = "SHA-256 должен содержать 64 шестнадцатеричных символа.";
                    return;
                }
                string fileName = System.IO.Path.GetFileName(url.LocalPath);
                if (!Regex.IsMatch(fileName, @"\A[\w][\w .-]*\z") ||
                    Regex.IsMatch(fileName, @"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])([.]|$)", RegexOptions.IgnoreCase))
                    fileName = "model.gguf";
                if (!fileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)) fileName += ".gguf";
                if (!Directory.Exists(Paths.ModelsDir)) Directory.CreateDirectory(Paths.ModelsDir);
                string destPath = System.IO.Path.Combine(Paths.ModelsDir, fileName);
                bool replaceExisting = File.Exists(destPath);
                if (replaceExisting && !ShowDarkConfirmDialog("Заменить существующую модель?", destPath)) return;
                string tmpPath = destPath + "." + Guid.NewGuid().ToString("N") + ".part";

                dlBtn.IsEnabled = false;
                urlTb.IsEnabled = false;
                dlCts = new CancellationTokenSource();
                var token = dlCts.Token;

                try
                {
                    await Task.Run(delegate()
                    {
                        using (var resp = LocalSecurity.OpenHttpsDownload(url, token))
                        using (var stream = resp.GetResponseStream())
                        using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536))
                        {
                            long total = resp.ContentLength;
                            byte[] buf = new byte[65536];
                            long downloaded = 0;
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            long lastTick = 0;
                            int read;
                            while ((read = stream.Read(buf, 0, buf.Length)) > 0)
                            {
                                if (token.IsCancellationRequested) throw new OperationCanceledException();
                                fs.Write(buf, 0, read);
                                downloaded += read;
                                long now = sw.ElapsedMilliseconds;
                                if (now - lastTick >= 250)
                                {
                                    lastTick = now;
                                    double mb = downloaded / (1024.0 * 1024.0);
                                    double totMb = total > 0 ? total / (1024.0 * 1024.0) : 0;
                                    double speed = now > 0 ? mb / (now / 1000.0) : 0;
                                    double pct = total > 0 ? (downloaded * 100.0 / total) : 0;
                                    Dispatcher.BeginInvoke(new Action(delegate()
                                    {
                                        pb.Value = pct;
                                        statusTb.Text = total > 0
                                            ? string.Format("{0}: {1:0.0} / {2:0.0} МБ ({3:0.1}%), {4:0.1} МБ/с", fileName, mb, totMb, pct, speed)
                                            : string.Format("{0}: {1:0.0} МБ, {2:0.1} МБ/с", fileName, mb, speed);
                                    }));
                                }
                            }
                        }
                        token.ThrowIfCancellationRequested();
                        using (var downloadedFile = File.OpenRead(tmpPath))
                        {
                            if (downloadedFile.ReadByte() != 'G' || downloadedFile.ReadByte() != 'G' ||
                                downloadedFile.ReadByte() != 'U' || downloadedFile.ReadByte() != 'F')
                                throw new InvalidDataException("Скачанный файл не имеет заголовка GGUF.");
                            if (expectedHash.Length > 0)
                            {
                                downloadedFile.Position = 0;
                                using (var sha = System.Security.Cryptography.SHA256.Create())
                                {
                                    string hash = BitConverter.ToString(sha.ComputeHash(downloadedFile)).Replace("-", "");
                                    if (!string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
                                        throw new InvalidDataException("Контрольная сумма SHA-256 не совпала.");
                                }
                            }
                        }
                        token.ThrowIfCancellationRequested();
                        if (replaceExisting) File.Replace(tmpPath, destPath, null);
                        else File.Move(tmpPath, destPath);
                    }, token);

                    pb.Value = 100;
                    statusTb.Text = "Готово: " + fileName + " сохранён в models\\";
                    statusTb.Foreground = B("#34d399");
                }
                catch (OperationCanceledException)
                {
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                    statusTb.Text = "Загрузка отменена.";
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                    statusTb.Text = "Ошибка загрузки: " + ex.Message;
                    statusTb.Foreground = B("#f87171");
                }
                finally
                {
                    dlCts.Dispose();
                    dlCts = null;
                    dlBtn.IsEnabled = true;
                    urlTb.IsEnabled = true;
                }
            };

            btns.Children.Add(cancelBtn);
            btns.Children.Add(dlBtn);
            sp.Children.Add(btns);
            dlg.Content = sp;
            dlg.ShowDialog();
        }

        private Border BuildMonitorPanel()
        {
            var panel = new Border
            {
                Background = B("#0b0b0d"),
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(14, 14, 14, 12)
            };

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Model header
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Decode speed + sparkline
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // GPU
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // System
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Live log

            var mono = new FontFamily("Consolas");

            // 1. Model Header
            var hdr = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            _monModelName = new TextBlock
            {
                Text = "Local AI",
                Foreground = B("#f4f4f5"),
                FontSize = 15.5,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _monModelSpec = new TextBlock
            {
                Text = "ожидание загрузки...",
                Foreground = B("#71717a"),
                FontFamily = mono,
                FontSize = 10.5,
                Margin = new Thickness(0, 3, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            hdr.Children.Add(_monModelName);
            hdr.Children.Add(_monModelSpec);
            hdr.Children.Add(new Border { Height = 1, Background = B("#1f1f24"), Margin = new Thickness(0, 10, 0, 0) });
            Grid.SetRow(hdr, 0);
            grid.Children.Add(hdr);

            // 2. DECODE SPEED + Sparkline
            var spdBox = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            spdBox.Children.Add(new TextBlock { Text = "DECODE SPEED", Foreground = B("#71717a"), FontFamily = mono, FontSize = 10, Margin = new Thickness(0, 0, 0, 2) });

            var spdLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            _monSpeedVal = new TextBlock { Text = "0.0", Foreground = B("#fafafa"), FontFamily = mono, FontSize = 26, FontWeight = FontWeights.Bold };
            spdLine.Children.Add(_monSpeedVal);
            spdLine.Children.Add(new TextBlock { Text = " tok/s", Foreground = B("#71717a"), FontFamily = mono, FontSize = 11.5, Margin = new Thickness(4, 0, 0, 5) });
            spdBox.Children.Add(spdLine);

            var sparkBorder = new Border
            {
                Height = 46,
                Margin = new Thickness(0, 6, 0, 6),
                BorderBrush = B("#1f1f24"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                ClipToBounds = true
            };
            var sparkCanvas = new Canvas { Width = 252, Height = 44 };
            _monSparkline = new System.Windows.Shapes.Polyline
            {
                Stroke = B("#e4e4e7"),
                StrokeThickness = 1.6,
                StrokeLineJoin = PenLineJoin.Round
            };
            sparkCanvas.Children.Add(_monSparkline);
            sparkBorder.Child = sparkCanvas;
            spdBox.Children.Add(sparkBorder);

            _monGenStats = new TextBlock
            {
                Text = "tokens 0   ttft 0.00s   elapsed 0.0s",
                Foreground = B("#a1a1aa"),
                FontFamily = mono,
                FontSize = 10.5
            };
            spdBox.Children.Add(_monGenStats);
            spdBox.Children.Add(new Border { Height = 1, Background = B("#1f1f24"), Margin = new Thickness(0, 10, 0, 0) });
            Grid.SetRow(spdBox, 1);
            grid.Children.Add(spdBox);

            Func<string, TextBlock, Border, Grid> makeBarRow = delegate(string label, TextBlock valTb, Border fillBd)
            {
                var rg = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                rg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
                rg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                rg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var lbl = new TextBlock { Text = label, Foreground = B("#71717a"), FontFamily = mono, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(lbl, 0);
                rg.Children.Add(lbl);

                var track = new Border { Height = 5, Background = B("#1f1f24"), CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
                fillBd.Height = 5;
                fillBd.HorizontalAlignment = HorizontalAlignment.Left;
                fillBd.CornerRadius = new CornerRadius(2);
                fillBd.Width = 0;
                var wrap = new Grid();
                wrap.Children.Add(fillBd);
                track.Child = wrap;
                Grid.SetColumn(track, 1);
                rg.Children.Add(track);

                valTb.Foreground = B("#e4e4e7");
                valTb.FontFamily = mono;
                valTb.FontSize = 10.5;
                valTb.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(valTb, 2);
                rg.Children.Add(valTb);
                return rg;
            };

            // 3. GPU Section
            var gpuBox = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var gpuHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            gpuHdr.Children.Add(new TextBlock { Text = "GPU", Foreground = B("#71717a"), FontFamily = mono, FontSize = 10 });
            _monGpuName = new TextBlock { Text = "RTX", Foreground = B("#a1a1aa"), FontFamily = mono, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(_monGpuName, Dock.Right);
            gpuHdr.Children.Add(_monGpuName);
            gpuBox.Children.Add(gpuHdr);

            _monGpuVal = new TextBlock { Text = "0%" };
            _monGpuBar = new Border { Background = B("#d4d4d8") };
            gpuBox.Children.Add(makeBarRow("util", _monGpuVal, _monGpuBar));

            _monVramVal = new TextBlock { Text = "0.0/0.0 GB" };
            _monVramBar = new Border { Background = B("#e4e4e7") };
            gpuBox.Children.Add(makeBarRow("vram", _monVramVal, _monVramBar));

            var pwrRow = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            pwrRow.Children.Add(new TextBlock { Text = "power", Foreground = B("#71717a"), FontFamily = mono, FontSize = 10.5 });
            _monPowerVal = new TextBlock { Text = "-- W", Foreground = B("#d4d4d8"), FontFamily = mono, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(_monPowerVal, Dock.Right);
            pwrRow.Children.Add(_monPowerVal);
            gpuBox.Children.Add(pwrRow);

            var tmpRow = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            tmpRow.Children.Add(new TextBlock { Text = "temp", Foreground = B("#71717a"), FontFamily = mono, FontSize = 10.5 });
            _monTempVal = new TextBlock { Text = "--°C", Foreground = B("#d4d4d8"), FontFamily = mono, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(_monTempVal, Dock.Right);
            tmpRow.Children.Add(_monTempVal);
            gpuBox.Children.Add(tmpRow);

            gpuBox.Children.Add(new Border { Height = 1, Background = B("#1f1f24"), Margin = new Thickness(0, 10, 0, 0) });
            Grid.SetRow(gpuBox, 2);
            grid.Children.Add(gpuBox);

            // 4. SYSTEM Section
            var sysBox = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            var sysHdr = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            sysHdr.Children.Add(new TextBlock { Text = "SYSTEM", Foreground = B("#71717a"), FontFamily = mono, FontSize = 10 });
            _monCpuName = new TextBlock { Text = "CPU", Foreground = B("#a1a1aa"), FontFamily = mono, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 175, TextTrimming = TextTrimming.CharacterEllipsis };
            DockPanel.SetDock(_monCpuName, Dock.Right);
            sysHdr.Children.Add(_monCpuName);
            sysBox.Children.Add(sysHdr);

            _monCpuVal = new TextBlock { Text = "0%" };
            _monCpuBar = new Border { Background = B("#a1a1aa") };
            sysBox.Children.Add(makeBarRow("cpu", _monCpuVal, _monCpuBar));

            _monRamVal = new TextBlock { Text = "0.0/0.0 GB" };
            _monRamBar = new Border { Background = B("#d4d4d8") };
            sysBox.Children.Add(makeBarRow("ram", _monRamVal, _monRamBar));

            sysBox.Children.Add(new Border { Height = 1, Background = B("#1f1f24"), Margin = new Thickness(0, 10, 0, 0) });
            Grid.SetRow(sysBox, 3);
            grid.Children.Add(sysBox);

            // 5. ENGINE LOG Section
            var logGrid = new Grid();
            logGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            logGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var logLbl = new TextBlock { Text = "ENGINE LOG", Foreground = B("#71717a"), FontFamily = mono, FontSize = 10, Margin = new Thickness(0, 0, 0, 6) };
            Grid.SetRow(logLbl, 0);
            logGrid.Children.Add(logLbl);

            _monLogBox = new TextBox
            {
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Background = B("#09090b"),
                Foreground = B("#9ca3af"),
                FontFamily = mono,
                FontSize = 10,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(6, 4, 6, 4)
            };
            Grid.SetRow(_monLogBox, 1);
            logGrid.Children.Add(_monLogBox);

            Grid.SetRow(logGrid, 4);
            grid.Children.Add(logGrid);

            panel.Child = grid;
            return panel;
        }

        private void UpdateMonitorSpeed(StreamResult sr, bool addPoint)
        {
            if (_monSpeedVal == null || sr == null) return;
            _monSpeedVal.Text = string.Format("{0:0.0}", sr.GenTps);
            _monGenStats.Text = string.Format("tokens {0}   ttft {1:0.2}s   elapsed {2:0.1}s",
                sr.GenTokens, sr.TtftMs / 1000.0, sr.GenMs / 1000.0);

            if (addPoint && sr.GenTps > 0.1)
            {
                _monSpeedSamples.Add(sr.GenTps);
                if (_monSpeedSamples.Count > 40) _monSpeedSamples.RemoveAt(0);
                RedrawSparkline();
            }
        }

        private void RedrawSparkline()
        {
            if (_monSparkline == null || _monSpeedSamples.Count < 2) return;
            double maxV = 10.0;
            foreach (double v in _monSpeedSamples) if (v > maxV) maxV = v;
            maxV *= 1.12;
            var pts = new PointCollection();
            double w = 250.0;
            double h = 40.0;
            int n = _monSpeedSamples.Count;
            for (int i = 0; i < n; i++)
            {
                double x = (n <= 1) ? w : (i * w / (n - 1));
                double y = h - Math.Max(2.0, (_monSpeedSamples[i] / maxV) * (h - 4.0));
                pts.Add(new Point(x, y));
            }
            _monSparkline.Points = pts;
        }

        private void UpdateMonitorTelemetry(SysStats sys, HealthState st)
        {
            if (_monModelName == null) return;
            var cfg = Paths.CurrentConfig ?? new AppConfig();
            if (!string.IsNullOrEmpty(_activeModelShort)) _monModelName.Text = _activeModelShort;
            int ctxK = (cfg.contextSize >= 512 ? cfg.contextSize : ((_perfMode == "fast") ? 32768 : 16384)) / 1024;
            _monModelSpec.Text = string.Format("{0} · {1}K ctx · kv {2} · {3}",
                string.IsNullOrEmpty(_activeModelTag) ? "gguf" : _activeModelTag,
                ctxK,
                cfg.kvCacheType ?? "q8_0",
                _perfMode);

            if (sys != null)
            {
                _monGpuName.Text = sys.GpuName ?? "GPU";
                _monGpuVal.Text = sys.GpuUtilPct + "%";
                _monGpuBar.Width = Math.Max(0, Math.Min(110.0, 110.0 * sys.GpuUtilPct / 100.0));

                if (sys.VramTotalGb > 0)
                {
                    _monVramVal.Text = string.Format("{0:0.0}/{1:0.0} GB", sys.VramUsedGb, sys.VramTotalGb);
                    _monVramBar.Width = Math.Max(0, Math.Min(110.0, 110.0 * sys.VramUsedGb / sys.VramTotalGb));
                }
                if (sys.PowerLimitW > 0)
                    _monPowerVal.Text = string.Format("{0:0}/{1:0} W", sys.PowerDrawW, sys.PowerLimitW);
                if (sys.GpuTempC > 0)
                    _monTempVal.Text = sys.GpuTempC + "°C";

                _monCpuName.Text = sys.CpuName ?? "CPU";
                _monCpuVal.Text = sys.CpuUtilPct + "%";
                _monCpuBar.Width = Math.Max(0, Math.Min(110.0, 110.0 * sys.CpuUtilPct / 100.0));

                if (sys.RamTotalGb > 0)
                {
                    _monRamVal.Text = string.Format("{0:0.0}/{1:0.0} GB", sys.RamUsedGb, sys.RamTotalGb);
                    _monRamBar.Width = Math.Max(0, Math.Min(110.0, 110.0 * sys.RamUsedGb / sys.RamTotalGb));
                }

                if (sys.Logs != null && sys.Logs.Count > 0)
                {
                    string joined = string.Join("\n", sys.Logs.ToArray());
                    if (joined != _lastLogSnap)
                    {
                        _lastLogSnap = joined;
                        _monLogBox.Text = joined;
                        _monLogBox.ScrollToEnd();
                    }
                }
            }
        }

        private static ControlTemplate MakeStyledButtonTemplate(Brush normalBg, Brush hoverBg, CornerRadius radius)
        {
            var tpl = new ControlTemplate(typeof(Button));
            var bd = new FrameworkElementFactory(typeof(Border), "bd");
            bd.SetValue(Border.BackgroundProperty, normalBg);
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, radius);
            bd.SetValue(Border.ClipToBoundsProperty, true);

            var g = new FrameworkElementFactory(typeof(Grid));
            var sheen = new FrameworkElementFactory(typeof(Border), "sheen");
            sheen.SetValue(FrameworkElement.HeightProperty, 1.0);
            sheen.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
            sheen.SetValue(Border.BackgroundProperty, B("#28FFFFFF"));
            sheen.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 4, 0));
            sheen.SetValue(UIElement.IsHitTestVisibleProperty, false);
            g.AppendChild(sheen);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(PaddingProperty));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty));
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, new TemplateBindingExtension(VerticalContentAlignmentProperty));
            g.AppendChild(cp);

            bd.AppendChild(g);
            tpl.VisualTree = bd;

            var trig = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            trig.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "bd"));
            trig.Setters.Add(new Setter(Border.BackgroundProperty, B("#48FFFFFF"), "sheen"));
            tpl.Triggers.Add(trig);
            var prs = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
            prs.Setters.Add(new Setter(UIElement.OpacityProperty, 0.85, "bd"));
            tpl.Triggers.Add(prs);
            var dis = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            dis.Setters.Add(new Setter(UIElement.OpacityProperty, 0.5));
            tpl.Triggers.Add(dis);
            return tpl;
        }

        private static ControlTemplate MakeDarkTextBoxTemplate()
        {
            var tpl = new ControlTemplate(typeof(TextBox));
            var bd = new FrameworkElementFactory(typeof(Border), "bd");
            bd.SetValue(Border.BackgroundProperty, B("#1b1b1f"));
            bd.SetValue(Border.BorderBrushProperty, B("#2f2f37"));
            bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            bd.SetValue(Border.PaddingProperty, new Thickness(8, 5, 8, 5));
            var sv = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            sv.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(sv);
            tpl.VisualTree = bd;
            var foc = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            foc.Setters.Add(new Setter(Border.BorderBrushProperty, B("#10a37f"), "bd"));
            tpl.Triggers.Add(foc);
            return tpl;
        }

        private static ControlTemplate MakeToggleSwitchTemplate()
        {
            var tpl = new ControlTemplate(typeof(CheckBox));
            var track = new FrameworkElementFactory(typeof(Border), "track");
            track.SetValue(FrameworkElement.WidthProperty, 42.0);
            track.SetValue(FrameworkElement.HeightProperty, 22.0);
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            track.SetValue(Border.BackgroundProperty, B("#383842"));
            track.SetValue(Border.PaddingProperty, new Thickness(3));
            var thumb = new FrameworkElementFactory(typeof(Border), "thumb");
            thumb.SetValue(FrameworkElement.WidthProperty, 16.0);
            thumb.SetValue(FrameworkElement.HeightProperty, 16.0);
            thumb.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            thumb.SetValue(Border.BackgroundProperty, Brushes.White);
            thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            track.AppendChild(thumb);
            tpl.VisualTree = track;

            var chk = new Trigger { Property = System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, Value = true };
            chk.Setters.Add(new Setter(Border.BackgroundProperty, B("#10a37f"), "track"));
            chk.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "thumb"));
            tpl.Triggers.Add(chk);
            return tpl;
        }

        private static void ApplyDarkComboStyle(ComboBox cb)
        {
            var itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, B("#ececec")));
            itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
            var itemTpl = new ControlTemplate(typeof(ComboBoxItem));
            var ibd = new FrameworkElementFactory(typeof(Border), "ibd");
            ibd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            ibd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            ibd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var icp = new FrameworkElementFactory(typeof(ContentPresenter));
            ibd.AppendChild(icp);
            itemTpl.VisualTree = ibd;
            var ihov = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            ihov.Setters.Add(new Setter(Border.BackgroundProperty, B("#2a2a33"), "ibd"));
            itemTpl.Triggers.Add(ihov);
            var isel = new Trigger { Property = ComboBoxItem.IsSelectedProperty, Value = true };
            isel.Setters.Add(new Setter(Border.BackgroundProperty, B("#10a37f"), "ibd"));
            itemTpl.Triggers.Add(isel);
            itemStyle.Setters.Add(new Setter(Control.TemplateProperty, itemTpl));
            cb.ItemContainerStyle = itemStyle;

            var cbTpl = new ControlTemplate(typeof(ComboBox));
            var rootGrid = new FrameworkElementFactory(typeof(Grid));
            var tb = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.ToggleButton), "ToggleButton");
            tb.SetValue(FrameworkElement.FocusableProperty, false);
            tb.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new System.Windows.Data.Binding("IsDropDownOpen") { Mode = System.Windows.Data.BindingMode.TwoWay, RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });

            var tbTpl = new ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton));
            var tbd = new FrameworkElementFactory(typeof(Border), "tbd");
            tbd.SetValue(Border.BackgroundProperty, B("#1b1b1f"));
            tbd.SetValue(Border.BorderBrushProperty, B("#2f2f37"));
            tbd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            tbd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            var tg = new FrameworkElementFactory(typeof(Grid));
            var c1 = new FrameworkElementFactory(typeof(ColumnDefinition)); c1.SetValue(ColumnDefinition.WidthProperty, new GridLength(1, GridUnitType.Star));
            var c2 = new FrameworkElementFactory(typeof(ColumnDefinition)); c2.SetValue(ColumnDefinition.WidthProperty, new GridLength(24));
            tg.AppendChild(c1); tg.AppendChild(c2);
            var arrow = new FrameworkElementFactory(typeof(TextBlock));
            arrow.SetValue(TextBlock.TextProperty, "⌄");
            arrow.SetValue(TextBlock.ForegroundProperty, B("#9ca3af"));
            arrow.SetValue(TextBlock.FontSizeProperty, 13.0);
            arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(Grid.ColumnProperty, 1);
            tg.AppendChild(arrow);
            tbd.AppendChild(tg);
            tbTpl.VisualTree = tbd;
            var thov = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            thov.Setters.Add(new Setter(Border.BorderBrushProperty, B("#4b4b57"), "tbd"));
            tbTpl.Triggers.Add(thov);
            tb.SetValue(Control.TemplateProperty, tbTpl);
            rootGrid.AppendChild(tb);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(UIElement.IsHitTestVisibleProperty, false);
            cp.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 26, 0));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(TextBlock.ForegroundProperty, B("#ececec"));
            rootGrid.AppendChild(cp);

            var pop = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.Popup), "PART_Popup");
            pop.SetValue(System.Windows.Controls.Primitives.Popup.PlacementProperty, System.Windows.Controls.Primitives.PlacementMode.Bottom);
            pop.SetValue(System.Windows.Controls.Primitives.Popup.AllowsTransparencyProperty, true);
            pop.SetValue(FrameworkElement.FocusableProperty, false);
            pop.SetValue(System.Windows.Controls.Primitives.Popup.IsOpenProperty, new TemplateBindingExtension(ComboBox.IsDropDownOpenProperty));
            var pbd = new FrameworkElementFactory(typeof(Border));
            pbd.SetValue(Border.BackgroundProperty, B("#1b1b1f"));
            pbd.SetValue(Border.BorderBrushProperty, B("#2f2f37"));
            pbd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            pbd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            pbd.SetValue(Border.PaddingProperty, new Thickness(4));
            pbd.SetValue(Border.MarginProperty, new Thickness(0, 3, 0, 0));
            pbd.SetBinding(FrameworkElement.MinWidthProperty, new System.Windows.Data.Binding("ActualWidth") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
            var psv = new FrameworkElementFactory(typeof(ScrollViewer));
            psv.SetValue(FrameworkElement.MaxHeightProperty, 220.0);
            var ip = new FrameworkElementFactory(typeof(ItemsPresenter));
            psv.AppendChild(ip);
            pbd.AppendChild(psv);
            pop.AppendChild(pbd);
            rootGrid.AppendChild(pop);

            cbTpl.VisualTree = rootGrid;
            cb.Template = cbTpl;
        }

        private void OpenSettingsDialog(int initialTab)
        {
            var cfg = Paths.CurrentConfig ?? new AppConfig();
            var dlg = new Window
            {
                Title = "Настройки Local AI Agent",
                Width = 880,
                Height = 660,
                MinWidth = 760,
                MinHeight = 540,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = B("#141417"),
                Foreground = B("#ececec")
            };

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var navBorder = new Border
            {
                Background = B("#111114"),
                BorderBrush = B("#242429"),
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(12, 16, 12, 16)
            };
            var navStack = new StackPanel();
            navBorder.Child = navStack;
            Grid.SetColumn(navBorder, 0);
            body.Children.Add(navBorder);

            var contentHost = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(24, 20, 24, 20),
                Background = B("#161619")
            };
            Grid.SetColumn(contentHost, 1);
            body.Children.Add(contentHost);

            Grid.SetRow(body, 0);
            root.Children.Add(body);

            var tbTpl = MakeDarkTextBoxTemplate();
            var swTpl = MakeToggleSwitchTemplate();

            Func<string, string, TextBox> makeTb = delegate(string val, string tip)
            {
                return new TextBox
                {
                    Text = val ?? "",
                    ToolTip = tip,
                    Template = tbTpl,
                    Foreground = B("#ececec"),
                    CaretBrush = Brushes.White,
                    FontSize = 12.5,
                    Height = 32,
                    Width = 175,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
            };

            Func<string[], string, ComboBox> makeCombo = delegate(string[] items, string selected)
            {
                var cb = new ComboBox
                {
                    Foreground = B("#ececec"),
                    FontSize = 12.5,
                    Height = 32,
                    Width = 210,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Cursor = Cursors.Hand
                };
                ApplyDarkComboStyle(cb);
                int selIdx = 0;
                for (int i = 0; i < items.Length; i++)
                {
                    cb.Items.Add(items[i]);
                    if (string.Equals(items[i], selected, StringComparison.OrdinalIgnoreCase)) selIdx = i;
                }
                cb.SelectedIndex = selIdx;
                return cb;
            };

            Func<bool, CheckBox> makeSwitch = delegate(bool isChecked)
            {
                return new CheckBox
                {
                    IsChecked = isChecked,
                    Template = swTpl,
                    Cursor = Cursors.Hand,
                    VerticalAlignment = VerticalAlignment.Center
                };
            };

            Func<string, Brush, Brush, Button> makeBtn = delegate(string text, Brush bg, Brush hov)
            {
                return new Button
                {
                    Content = text,
                    Template = MakeStyledButtonTemplate(bg, hov, new CornerRadius(8)),
                    Foreground = Brushes.White,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(14, 7, 14, 7),
                    FontSize = 12.5,
                    Cursor = Cursors.Hand
                };
            };

            Action<StackPanel, string, string, UIElement> addRow = delegate(StackPanel panel, string title, string hint, UIElement ctrl)
            {
                var row = new Border
                {
                    Background = B("#1c1c20"),
                    BorderBrush = B("#27272e"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(15, 11, 15, 11),
                    Margin = new Thickness(0, 0, 0, 10)
                };
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel { Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(new TextBlock { Text = title, Foreground = B("#f4f4f5"), FontSize = 13, FontWeight = FontWeights.SemiBold });
                if (!string.IsNullOrEmpty(hint))
                    left.Children.Add(new TextBlock { Text = hint, Foreground = B("#9ca3af"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });

                Grid.SetColumn(left, 0);
                g.Children.Add(left);

                var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                right.Children.Add(ctrl);
                Grid.SetColumn(right, 1);
                g.Children.Add(right);

                row.Child = g;
                panel.Children.Add(row);
            };

            Action<StackPanel, string> addHeader = delegate(StackPanel panel, string title)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = title,
                    Foreground = B("#f4f4f5"),
                    FontSize = 17,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 0, 0, 14)
                });
            };

            // === Tab 1: Context & Memory / VRAM ===
            var pMem = new StackPanel();
            addHeader(pMem, "Контекст и выделение памяти (VRAM / RAM)");

            var tbCtx = makeTb(cfg.contextSize.ToString(), "0 = авто (32768 в Fast, 16384 в Blender/CPU)");
            var ctxWrap = new StackPanel { Orientation = Orientation.Horizontal };
            ctxWrap.Children.Add(tbCtx);
            int[] ctxPresets = new int[] { 8192, 16384, 32768, 65536 };
            foreach (int cpv in ctxPresets)
            {
                int valCopy = cpv;
                var chip = makeBtn((cpv / 1024) + "K", B("#26262c"), B("#32323a"));
                chip.Padding = new Thickness(8, 5, 8, 5);
                chip.Margin = new Thickness(5, 0, 0, 0);
                chip.FontSize = 11.5;
                chip.Click += delegate { tbCtx.Text = valCopy.ToString(); };
                ctxWrap.Children.Add(chip);
            }
            addRow(pMem, "Размер контекста (n_ctx)", "0 = Авто (32768). Быстрый выбор пресетом или ввод вручную.", ctxWrap);

            var tbGpuLayers = makeTb(cfg.gpuLayers.ToString(), "-1 = авто");
            addRow(pMem, "Слои на GPU (n_gpu_layers)", "-1 = Авто по режиму/VRAM, 0 = только CPU, 999 = все слои на GPU.", tbGpuLayers);

            var tbMoeBlocks = makeTb(cfg.moeGpuBlocks.ToString(), "-1 = авто");
            addRow(pMem, "MoE-блоки на GPU", "-1 = Авто по свободной VRAM, 0 = все MoE эксперты в RAM, 1..64 = число блоков в VRAM.", tbMoeBlocks);

            var tbVramRes = makeTb(cfg.vramReserveMb.ToString(), "По умолчанию 1400 МБ");
            addRow(pMem, "Резерв VRAM для Windows/игр (МБ)", "Сколько видеопамяти оставлять свободной при автоподборе (по умолчанию 1400 МБ).", tbVramRes);

            var cbKvType = makeCombo(new string[] { "q8_0", "f16", "q4_0" }, cfg.kvCacheType ?? "q8_0");
            addRow(pMem, "Квантизация KV-кэша", "q8_0 экономит ~50% VRAM почти без потерь качества; f16 — максимум точности; q4_0 — максимум экономии.", cbKvType);

            var cbOffloadKqv = makeCombo(new string[] { "auto", "on", "off" }, cfg.offloadKqv ?? "auto");
            addRow(pMem, "Хранить KV-кэш на GPU (offload_kqv)", "auto = на GPU (кроме режима CPU). При нехватке VRAM можно переключить в off.", cbOffloadKqv);

            var chkFlashAttn = makeSwitch(cfg.flashAttn);
            addRow(pMem, "Flash Attention", "Ускоряет обработку длинного контекста и заметно снижает расход VRAM.", chkFlashAttn);

            var tbBatch = makeTb(cfg.nBatch.ToString(), "0 = авто");
            addRow(pMem, "Размер батча (n_batch)", "0 = авто (512 или 1024 в зависимости от режима). Влияет на скорость чтения длинных промптов и файлов.", tbBatch);

            var tbUbatch = makeTb(cfg.nUbatch.ToString(), "0 = авто");
            addRow(pMem, "Микро-батч (n_ubatch)", "0 = авто (128 или 256 в зависимости от режима). Не должен превышать n_batch.", tbUbatch);

            // === Tab 2: CPU & Performance ===
            var pCpu = new StackPanel();
            addHeader(pCpu, "Процессор и производительность");
            var cbPerf = makeCombo(new string[] { "fast", "fast16k", "blender", "cpu" }, cfg.perfMode ?? "fast");
            addRow(pCpu, "Профиль производительности", "fast = макс. скорость, blender = сбережение ~3 ГБ VRAM под 3D/игры, cpu = без видеокарты.", cbPerf);

            var tbThreads = makeTb(cfg.threadsGen.ToString(), "0 = авто (6)");
            addRow(pCpu, "Потоки CPU при генерации (n_threads)", "0 = Авто (6). Оптимально равно числу производительных ядер CPU.", tbThreads);

            var tbThreadsBatch = makeTb(cfg.threadsBatch.ToString(), "0 = авто (10)");
            addRow(pCpu, "Потоки CPU для промпта (n_threads_batch)", "0 = Авто (10). Используется при чтении промпта и работе MoE-слоёв в RAM.", tbThreadsBatch);

            // === Tab 3: Sampling & Generation ===
            var pSamp = new StackPanel();
            addHeader(pSamp, "Параметры генерации и сэмплинга");
            var inv = System.Globalization.CultureInfo.InvariantCulture;

            var cbEffort = makeCombo(new string[] { "default", "low", "xhigh", "off" }, cfg.effort ?? "default");
            addRow(pSamp, "Глубина рассуждений (Thinking)", "default = стандарт, low = кратко, xhigh = глубокий анализ, off = без рассуждений.", cbEffort);

            var tbTemp = makeTb(cfg.temperature < 0 ? "-1" : cfg.temperature.ToString("0.##", inv), "-1 = авто по режиму Thinking");
            addRow(pSamp, "Температура (Temperature)", "-1 = Авто (0.6 / 0.3 / 0.8). 0.0–0.3 для точного кода, 0.7–1.0 для креатива.", tbTemp);

            var tbMaxTok = makeTb(cfg.maxTokens.ToString(), "По умолчанию 8192");
            addRow(pSamp, "Максимум токенов ответа (max_tokens)", "Ограничение длины одного ответа модели (например 4096, 8192, 16384).", tbMaxTok);

            var tbTopK = makeTb(cfg.topK.ToString(), "По умолчанию 20");
            addRow(pSamp, "Top-K", "Количество наиболее вероятных токенов на каждом шаге (рекомендуется 20–40).", tbTopK);

            var tbTopP = makeTb(cfg.topP.ToString("0.##", inv), "По умолчанию 0.95");
            addRow(pSamp, "Top-P (Nucleus sampling)", "Суммарная вероятность отбираемых токенов (0.0–1.0, обычно 0.90–0.95).", tbTopP);

            var tbMinP = makeTb(cfg.minP.ToString("0.##", inv), "По умолчанию 0.05");
            addRow(pSamp, "Min-P", "Отсекает маловероятный мусор относительно лучшего токена (обычно 0.02–0.05).", tbMinP);

            var tbRepPen = makeTb(cfg.repeatPenalty.ToString("0.##", inv), "По умолчанию 1.03");
            addRow(pSamp, "Штраф за повторы (repeat_penalty)", "1.0 = выкл, 1.03–1.10 предотвращает зацикливание текста.", tbRepPen);

            var tbRepLastN = makeTb(cfg.repeatLastN.ToString(), "По умолчанию 64");
            addRow(pSamp, "Окно штрафа повторов (repeat_last_n)", "Сколько последних токенов проверять на повторы (по умолчанию 64).", tbRepLastN);

            var tbSeed = makeTb(cfg.seed.ToString(), "-1 = случайный");
            addRow(pSamp, "Seed", "-1 = случайный каждый запрос. Фиксированное число даёт повторяемые ответы.", tbSeed);

            // === Tab 4: Vision & Computer Use ===
            var pVis = new StackPanel();
            addHeader(pVis, "Компьютерное зрение и управление ПК");
            var chkVision = makeSwitch(cfg.visionEnabled);
            addRow(pVis, "Мультимодальное зрение (mmproj)", "Позволяет модели видеть прикреплённые скриншоты, картинки и экран ПК.", chkVision);

            var tbScrW = makeTb(cfg.screenshotMaxWidth.ToString(), "По умолчанию 1024");
            addRow(pVis, "Макс. ширина скриншота для ИИ (px)", "Меньше размер = быстрее обработка Vision (768, 1024, 1280, 1920).", tbScrW);

            var tbScrQ = makeTb(cfg.screenshotQuality.ToString(), "По умолчанию 75 (30..100)");
            addRow(pVis, "Качество JPEG скриншота (30–100)", "75 — оптимальный баланс чёткости текста и скорости кодирования.", tbScrQ);

            var cbMon = makeCombo(new string[] { "primary", "secondary", "all" }, cfg.defaultMonitor ?? "primary");
            addRow(pVis, "Монитор по умолчанию для ИИ", "Какой экран захватывать, когда агент вызывает screen_capture().", cbMon);

            var chkFailsafe = makeSwitch(cfg.failsafeEnabled);
            addRow(pVis, "Failsafe-защита (Esc / угол экрана)", "Мгновенно прерывает desktop_action при нажатии Esc или наведении курсора в левый верхний угол (0,0).", chkFailsafe);

            var cbPerm = makeCombo(new string[] { "review", "default" }, LocalSecurity.NormalizePermissions(cfg.permMode));
            addRow(pVis, "Режим подтверждения действий", "review — подтверждать всё. default — разрешить чтение и просмотр списка файлов проекта без запроса.", cbPerm);

            // === Tab 5: System Prompt & UI ===
            var pUi = new StackPanel();
            addHeader(pUi, "Системный промпт и интерфейс");

            var chkTrayClose = makeSwitch(cfg.minimizeToTrayOnClose);
            addRow(pUi, "Сворачивать в трей при закрытии", "Крестик окна прячет программу в трей (модель остаётся в VRAM). Выход — через меню трея.", chkTrayClose);

            var chkHotkey = makeSwitch(cfg.globalHotkeyEnabled);
            addRow(pUi, "Вызов окна по Alt + Space", "Быстрый показ/скрытие окна поверх всех программ (применится после перезапуска).", chkHotkey);

            pUi.Children.Add(new TextBlock
            {
                Text = "Дополнительная системная инструкция (добавляется ко всем чатам):",
                Foreground = B("#d4d4d8"),
                FontSize = 12.5,
                Margin = new Thickness(0, 6, 0, 6)
            });
            var tbSysPrompt = new TextBox
            {
                Text = cfg.customSystemPrompt ?? "",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = 140,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Template = tbTpl,
                Foreground = B("#ececec"),
                CaretBrush = Brushes.White,
                FontSize = 12.5
            };
            pUi.Children.Add(tbSysPrompt);

            // === Tab 6: MCP Connectors ===
            var pMcp = new StackPanel();
            addHeader(pMcp, "MCP Коннекторы (Model Context Protocol)");
            pMcp.Children.Add(new TextBlock
            {
                Text = "Подключайте внешние инструменты (Filesystem, Playwright, Blender MCP, GitHub, SQLite, PostgreSQL, Docker, Brave Search, Notion, Slack и свои Stdio/HTTP серверы). Подключённые инструменты автоматически доступны ИИ-агенту.",
                Foreground = B("#9ca3af"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            });

            var mcpListPanel = new StackPanel();
            var mcpConfigs = McpManager.LoadConfigs();

            Action rebuildMcpList = null;
            Action<McpServerConfig, bool> openMcpEditor = delegate(McpServerConfig srcCfg, bool isNew)
            {
                var ed = new Window
                {
                    Title = isNew ? "Добавить MCP коннектор" : ("Редактировать: " + srcCfg.name),
                    Width = 520,
                    SizeToContent = SizeToContent.Height,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Owner = dlg,
                    Background = B("#161619"),
                    Foreground = B("#ececec"),
                    ResizeMode = ResizeMode.NoResize
                };
                var esp = new StackPanel { Margin = new Thickness(18) };
                Func<string, string, TextBox> mkField = delegate(string lbl, string val)
                {
                    esp.Children.Add(new TextBlock { Text = lbl, Foreground = B("#a1a1aa"), FontSize = 11.5, Margin = new Thickness(0, 6, 0, 4) });
                    var t = new TextBox { Text = val ?? "", Template = tbTpl, Foreground = B("#ececec"), CaretBrush = Brushes.White, FontSize = 12.5, Height = 32 };
                    esp.Children.Add(t);
                    return t;
                };
                var eName = mkField("Название", srcCfg.name);
                var eId = mkField("ID (латиницей без пробелов)", srcCfg.id);
                esp.Children.Add(new TextBlock { Text = "Транспорт", Foreground = B("#a1a1aa"), FontSize = 11.5, Margin = new Thickness(0, 6, 0, 4) });
                var eTrans = makeCombo(new string[] { "stdio", "http" }, srcCfg.transport ?? "stdio");
                esp.Children.Add(eTrans);
                var eCmd = mkField("Команда (для stdio: npx, uvx, python, node, exe)", srcCfg.command);
                var eArgs = mkField("Аргументы", srcCfg.args);
                var eUrl = mkField("URL (для http, например http://localhost:3000/mcp)", srcCfg.url);
                esp.Children.Add(new TextBlock { Text = "Переменные окружения (KEY=VALUE по строкам)", Foreground = B("#a1a1aa"), FontSize = 11.5, Margin = new Thickness(0, 6, 0, 4) });
                var eEnv = new TextBox { Text = srcCfg.env ?? "", AcceptsReturn = true, MinHeight = 56, Template = tbTpl, Foreground = B("#ececec"), CaretBrush = Brushes.White, FontSize = 12 };
                esp.Children.Add(eEnv);

                var eBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
                var eCancel = makeBtn("Отмена", B("#27272a"), B("#34343a"));
                eCancel.Margin = new Thickness(0, 0, 8, 0);
                eCancel.Click += delegate { ed.Close(); };
                var eSave = makeBtn("Сохранить и подключить", B("#10a37f"), B("#0e8e6e"));
                eSave.Click += delegate
                {
                    srcCfg.name = string.IsNullOrWhiteSpace(eName.Text) ? "MCP Server" : eName.Text.Trim();
                    srcCfg.id = string.IsNullOrWhiteSpace(eId.Text) ? ("mcp_" + DateTime.Now.Ticks) : eId.Text.Trim();
                    srcCfg.transport = eTrans.SelectedItem != null ? eTrans.SelectedItem.ToString() : "stdio";
                    srcCfg.command = eCmd.Text ?? "";
                    srcCfg.args = eArgs.Text ?? "";
                    srcCfg.url = eUrl.Text ?? "";
                    srcCfg.env = eEnv.Text ?? "";
                    srcCfg.enabled = true;
                    if (isNew) mcpConfigs.Add(srcCfg);
                    McpManager.SaveConfigs(mcpConfigs);
                    ed.Close();
                    Task.Run(delegate()
                    {
                        McpManager.ConnectServer(srcCfg);
                        Dispatcher.BeginInvoke(new Action(delegate() { if (rebuildMcpList != null) rebuildMcpList(); }));
                    });
                    if (rebuildMcpList != null) rebuildMcpList();
                };
                eBtns.Children.Add(eCancel);
                eBtns.Children.Add(eSave);
                esp.Children.Add(eBtns);
                ed.Content = esp;
                ed.ShowDialog();
            };

            pMcp.Children.Add(new TextBlock { Text = "БЫСТРОЕ ДОБАВЛЕНИЕ ИЗ КАТАЛОГА", Foreground = B("#71717a"), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            var presetWrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
            foreach (var pr in McpManager.GetPresets())
            {
                var prCopy = pr;
                var chip = makeBtn("+ " + pr.name, B("#232329"), B("#2f2f38"));
                chip.ToolTip = pr.description;
                chip.Padding = new Thickness(10, 6, 10, 6);
                chip.Margin = new Thickness(0, 0, 6, 6);
                chip.FontSize = 12;
                chip.Click += delegate
                {
                    var clone = new McpServerConfig
                    {
                        id = prCopy.id,
                        name = prCopy.name,
                        category = prCopy.category,
                        description = prCopy.description,
                        transport = prCopy.transport,
                        command = prCopy.command,
                        args = prCopy.args,
                        env = prCopy.env,
                        url = prCopy.url,
                        headers = prCopy.headers,
                        enabled = true
                    };
                    openMcpEditor(clone, true);
                };
                presetWrap.Children.Add(chip);
            }
            var customChip = makeBtn("+ Свой MCP (Stdio / HTTP)", B("#10a37f"), B("#0e8e6e"));
            customChip.Padding = new Thickness(10, 6, 10, 6);
            customChip.Margin = new Thickness(0, 0, 6, 6);
            customChip.FontSize = 12;
            customChip.Click += delegate { openMcpEditor(new McpServerConfig { id = "custom_" + (mcpConfigs.Count + 1), name = "Custom MCP", transport = "stdio" }, true); };
            presetWrap.Children.Add(customChip);
            pMcp.Children.Add(presetWrap);

            pMcp.Children.Add(new TextBlock { Text = "НАСТРОЕННЫЕ СЕРВЕРЫ", Foreground = B("#71717a"), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
            pMcp.Children.Add(mcpListPanel);

            rebuildMcpList = delegate()
            {
                mcpListPanel.Children.Clear();
                if (mcpConfigs.Count == 0)
                {
                    mcpListPanel.Children.Add(new TextBlock { Text = "Пока нет добавленных MCP серверов. Выберите любой коннектор из каталога выше.", Foreground = B("#71717a"), FontSize = 12, Margin = new Thickness(0, 4, 0, 4) });
                    return;
                }
                foreach (var sc in mcpConfigs)
                {
                    var scCopy = sc;
                    var rt = McpManager.GetRuntime(sc.id);
                    bool isConn = rt != null && rt.Connected;
                    string stText = rt != null ? rt.StatusText : (sc.enabled ? "Отключён" : "Выключен");

                    var card = new Border
                    {
                        Background = B("#1c1c20"),
                        BorderBrush = isConn ? B("#1b4d3e") : B("#27272e"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(10),
                        Padding = new Thickness(14, 10, 14, 10),
                        Margin = new Thickness(0, 0, 0, 8)
                    };
                    var cg = new StackPanel();
                    var topR = new DockPanel();

                    var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(acts, Dock.Right);

                    var connBtn = makeBtn(isConn ? "Отключить" : "Подключить", isConn ? B("#2e2426") : B("#10a37f"), isConn ? B("#3f2d30") : B("#0e8e6e"));
                    connBtn.Padding = new Thickness(10, 5, 10, 5);
                    connBtn.FontSize = 11.5;
                    connBtn.Margin = new Thickness(0, 0, 6, 0);
                    connBtn.Click += delegate
                    {
                        if (isConn)
                        {
                            scCopy.enabled = false;
                            McpManager.SaveConfigs(mcpConfigs);
                            McpManager.DisconnectServer(scCopy.id);
                            rebuildMcpList();
                        }
                        else
                        {
                            scCopy.enabled = true;
                            McpManager.SaveConfigs(mcpConfigs);
                            connBtn.Content = "Подключение...";
                            connBtn.IsEnabled = false;
                            Task.Run(delegate()
                            {
                                McpManager.ConnectServer(scCopy);
                                Dispatcher.BeginInvoke(new Action(delegate() { rebuildMcpList(); }));
                            });
                        }
                    };
                    acts.Children.Add(connBtn);

                    var editBtn = makeBtn("✎", B("#27272d"), B("#34343c"));
                    editBtn.Padding = new Thickness(8, 5, 8, 5);
                    editBtn.Margin = new Thickness(0, 0, 6, 0);
                    editBtn.Click += delegate { openMcpEditor(scCopy, false); };
                    acts.Children.Add(editBtn);

                    var delBtn = makeBtn("✕", B("#27272d"), B("#4c2428"));
                    delBtn.Padding = new Thickness(8, 5, 8, 5);
                    delBtn.Click += delegate
                    {
                        McpManager.DisconnectServer(scCopy.id);
                        mcpConfigs.Remove(scCopy);
                        McpManager.SaveConfigs(mcpConfigs);
                        rebuildMcpList();
                    };
                    acts.Children.Add(delBtn);
                    topR.Children.Add(acts);

                    var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                    var titleLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    titleLine.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = isConn ? B("#34d399") : (stText.StartsWith("Ошибка") ? B("#f87171") : B("#71717a")), Margin = new Thickness(0, 0, 8, 0) });
                    titleLine.Children.Add(new TextBlock { Text = sc.name, Foreground = B("#f4f4f5"), FontSize = 13.5, FontWeight = FontWeights.SemiBold });
                    titleLine.Children.Add(new TextBlock { Text = "  ·  " + stText, Foreground = isConn ? B("#34d399") : B("#9ca3af"), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
                    infoStack.Children.Add(titleLine);

                    string cmdPreview = string.Equals(sc.transport, "http", StringComparison.OrdinalIgnoreCase)
                        ? ("HTTP: " + sc.url)
                        : (sc.command + " " + sc.args);
                    infoStack.Children.Add(new TextBlock { Text = cmdPreview, Foreground = B("#71717a"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(16, 2, 10, 0) });
                    topR.Children.Add(infoStack);
                    cg.Children.Add(topR);

                    if (isConn && rt.Tools.Count > 0)
                    {
                        var tNames = new List<string>();
                        foreach (var t in rt.Tools) tNames.Add(t.Name);
                        cg.Children.Add(new TextBlock
                        {
                            Text = "Инструменты: " + string.Join(", ", tNames.ToArray()),
                            Foreground = B("#a1a1aa"),
                            FontSize = 11,
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(16, 6, 0, 0)
                        });
                    }
                    card.Child = cg;
                    mcpListPanel.Children.Add(card);
                }
            };
            rebuildMcpList();

            var pGuide = new StackPanel();
            using (var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("LocalAI.SettingsGuide"))
            {
                if (stream != null)
                {
                    using (var reader = new StreamReader(stream, Encoding.UTF8))
                        MarkdownWpf.Render(pGuide, reader.ReadToEnd());
                }
            }

            // Navigation tabs
            var tabButtons = new List<Button>();
            var panels = new StackPanel[] { pMem, pCpu, pSamp, pVis, pUi, pMcp, pGuide };
            string[] tabTitles = new string[]
            {
                "🧠 Контекст и VRAM",
                "⚡ Процессор (CPU)",
                "🎛️ Генерация",
                "👁️ Зрение и ПК",
                "💬 Промпт и UI",
                "🔌 MCP Коннекторы",
                "Справочник"
            };

            int activeTabIdx = 0;
            Action<int> selectTab = delegate(int idx)
            {
                activeTabIdx = idx;
                contentHost.Content = panels[idx];
                contentHost.ScrollToTop();
                for (int i = 0; i < tabButtons.Count; i++)
                {
                    bool sel = (i == idx);
                    tabButtons[i].Template = MakeStyledButtonTemplate(sel ? B("#25252b") : Brushes.Transparent, sel ? B("#2a2a32") : B("#1c1c21"), new CornerRadius(8));
                    tabButtons[i].Foreground = sel ? Brushes.White : B("#a1a1aa");
                    tabButtons[i].FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal;
                }
            };

            for (int i = 0; i < tabTitles.Length; i++)
            {
                int tabIdx = i;
                var tbBtn = new Button
                {
                    Content = tabTitles[i],
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 0, 4),
                    BorderThickness = new Thickness(0),
                    FontSize = 13,
                    Cursor = Cursors.Hand
                };
                tbBtn.Click += delegate { selectTab(tabIdx); };
                tabButtons.Add(tbBtn);
                navStack.Children.Add(tbBtn);
            }
            selectTab(Math.Max(0, Math.Min(panels.Length - 1, initialTab)));

            // Bottom action bar
            var bottomBar = new Border
            {
                Background = B("#111114"),
                BorderBrush = B("#242429"),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(16, 11, 16, 11)
            };
            var botDock = new DockPanel();

            var resetBtn = makeBtn("↺ Сбросить по умолчанию", B("#232329"), B("#2f2f37"));
            resetBtn.Foreground = B("#d4d4d8");
            DockPanel.SetDock(resetBtn, Dock.Left);
            botDock.Children.Add(resetBtn);

            var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancelBtn = makeBtn("Отмена", B("#232329"), B("#2f2f37"));
            cancelBtn.Foreground = B("#d4d4d8");
            cancelBtn.Margin = new Thickness(0, 0, 8, 0);

            var saveBtn = makeBtn("Сохранить", B("#2c2c34"), B("#383842"));
            saveBtn.FontWeight = FontWeights.SemiBold;
            saveBtn.Margin = new Thickness(0, 0, 8, 0);

            var applyReloadBtn = makeBtn("Сохранить и перезагрузить модель", B("#10a37f"), B("#0e8e6e"));
            applyReloadBtn.FontWeight = FontWeights.SemiBold;

            Func<string, int, int> parseInt = delegate(string s, int defVal)
            {
                int v;
                return int.TryParse((s ?? "").Trim(), out v) ? v : defVal;
            };
            Func<string, double, double> parseDbl = delegate(string s, double defVal)
            {
                double v;
                string norm = (s ?? "").Trim().Replace(',', '.');
                return double.TryParse(norm, System.Globalization.NumberStyles.Float, inv, out v) ? v : defVal;
            };

            Action applyValuesToConfig = delegate()
            {
                cfg.contextSize = parseInt(tbCtx.Text, 0);
                cfg.gpuLayers = parseInt(tbGpuLayers.Text, -1);
                cfg.moeGpuBlocks = parseInt(tbMoeBlocks.Text, -1);
                cfg.vramReserveMb = Math.Max(0, parseInt(tbVramRes.Text, 1400));
                cfg.kvCacheType = cbKvType.SelectedItem != null ? cbKvType.SelectedItem.ToString() : "q8_0";
                cfg.offloadKqv = cbOffloadKqv.SelectedItem != null ? cbOffloadKqv.SelectedItem.ToString() : "auto";
                cfg.flashAttn = chkFlashAttn.IsChecked == true;
                cfg.nBatch = Math.Max(0, parseInt(tbBatch.Text, 0));
                cfg.nUbatch = Math.Max(0, parseInt(tbUbatch.Text, 0));

                cfg.perfMode = cbPerf.SelectedItem != null ? cbPerf.SelectedItem.ToString() : "fast";
                cfg.threadsGen = Math.Max(0, parseInt(tbThreads.Text, 0));
                cfg.threadsBatch = Math.Max(0, parseInt(tbThreadsBatch.Text, 0));

                cfg.effort = cbEffort.SelectedItem != null ? cbEffort.SelectedItem.ToString() : "default";
                cfg.temperature = parseDbl(tbTemp.Text, -1.0);
                cfg.maxTokens = Math.Max(64, parseInt(tbMaxTok.Text, 8192));
                cfg.topK = Math.Max(1, parseInt(tbTopK.Text, 20));
                cfg.topP = parseDbl(tbTopP.Text, 0.95);
                cfg.minP = parseDbl(tbMinP.Text, 0.05);
                cfg.repeatPenalty = parseDbl(tbRepPen.Text, 1.03);
                cfg.repeatLastN = Math.Max(0, parseInt(tbRepLastN.Text, 64));
                cfg.seed = parseInt(tbSeed.Text, -1);

                cfg.visionEnabled = chkVision.IsChecked == true;
                cfg.screenshotMaxWidth = Math.Max(320, parseInt(tbScrW.Text, 1024));
                cfg.screenshotQuality = Math.Max(30, Math.Min(100, parseInt(tbScrQ.Text, 75)));
                cfg.defaultMonitor = cbMon.SelectedItem != null ? cbMon.SelectedItem.ToString() : "primary";
                cfg.failsafeEnabled = chkFailsafe.IsChecked == true;
                cfg.permMode = LocalSecurity.NormalizePermissions(cbPerm.SelectedItem as string);

                cfg.minimizeToTrayOnClose = chkTrayClose.IsChecked == true;
                cfg.globalHotkeyEnabled = chkHotkey.IsChecked == true;
                cfg.customSystemPrompt = tbSysPrompt.Text ?? "";

                Paths.CurrentConfig = cfg;
                Paths.SaveConfig();

                UpdatePerfUI(cfg.perfMode);
                _permMode = cfg.permMode;
                SetPermLabel(_permMode);
            };

            resetBtn.Click += delegate
            {
                var def = new AppConfig();
                tbCtx.Text = def.contextSize.ToString();
                tbGpuLayers.Text = def.gpuLayers.ToString();
                tbMoeBlocks.Text = def.moeGpuBlocks.ToString();
                tbVramRes.Text = def.vramReserveMb.ToString();
                cbKvType.SelectedItem = def.kvCacheType;
                cbOffloadKqv.SelectedItem = def.offloadKqv;
                chkFlashAttn.IsChecked = def.flashAttn;
                tbBatch.Text = def.nBatch.ToString();
                tbUbatch.Text = def.nUbatch.ToString();
                cbPerf.SelectedItem = def.perfMode;
                tbThreads.Text = def.threadsGen.ToString();
                tbThreadsBatch.Text = def.threadsBatch.ToString();
                cbEffort.SelectedItem = def.effort;
                tbTemp.Text = "-1";
                tbMaxTok.Text = def.maxTokens.ToString();
                tbTopK.Text = def.topK.ToString();
                tbTopP.Text = def.topP.ToString("0.##", inv);
                tbMinP.Text = def.minP.ToString("0.##", inv);
                tbRepPen.Text = def.repeatPenalty.ToString("0.##", inv);
                tbRepLastN.Text = def.repeatLastN.ToString();
                tbSeed.Text = def.seed.ToString();
                chkVision.IsChecked = def.visionEnabled;
                tbScrW.Text = def.screenshotMaxWidth.ToString();
                tbScrQ.Text = def.screenshotQuality.ToString();
                cbMon.SelectedItem = def.defaultMonitor;
                chkFailsafe.IsChecked = def.failsafeEnabled;
                cbPerm.SelectedItem = def.permMode;
                chkTrayClose.IsChecked = def.minimizeToTrayOnClose;
                chkHotkey.IsChecked = def.globalHotkeyEnabled;
                tbSysPrompt.Text = def.customSystemPrompt;
            };

            cancelBtn.Click += delegate { dlg.Close(); };
            saveBtn.Click += delegate
            {
                applyValuesToConfig();
                dlg.Close();
            };
            applyReloadBtn.Click += delegate
            {
                applyValuesToConfig();
                dlg.Close();
                SwitchPerfMode(cfg.perfMode);
            };

            rightBtns.Children.Add(cancelBtn);
            rightBtns.Children.Add(saveBtn);
            rightBtns.Children.Add(applyReloadBtn);
            botDock.Children.Add(rightBtns);
            bottomBar.Child = botDock;
            Grid.SetRow(bottomBar, 1);
            root.Children.Add(bottomBar);

            dlg.Content = root;
            dlg.ShowDialog();
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_forceExit && Paths.CurrentConfig != null && Paths.CurrentConfig.minimizeToTrayOnClose)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            if (_genCts != null) { try { _genCts.Cancel(); } catch { } }
            SaveChat(true);
            _statusTimer.Stop();
            try { UnregisterHotKey(new WindowInteropHelper(this).Handle, HOTKEY_ID); } catch { }
            if (_trayIcon != null) { try { _trayIcon.Visible = false; _trayIcon.Dispose(); } catch { } }
            _engine.StopLlama();
        }

        private static BitmapSource CreateAppBitmapSource()
        {
            try
            {
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawEllipse(MakeBrush(24, 24, 28), new Pen(MakeBrush(80, 80, 92), 2), new Point(32, 32), 28, 28);
                    var geo = StreamGeometry.Parse("M 35,12 L 18,35 L 31,35 L 28,52 L 46,29 L 33,29 Z");
                    dc.DrawGeometry(Brushes.White, null, geo);
                }
                var rtb = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                rtb.Freeze();
                return rtb;
            }
            catch { return null; }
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
                if (v is int) return (int)v;
                if (v is double) return (int)Math.Round((double)v);
                if (v is decimal) return (int)Math.Round((decimal)v);
                int r;
                if (int.TryParse(v.ToString(), out r)) return r;
            }
            return def;
        }

        private static double GetDbl(Dictionary<string, object> d, string k, double def)
        {
            object v;
            if (d != null && d.TryGetValue(k, out v) && v != null)
            {
                try { return Convert.ToDouble(v); } catch { }
            }
            return def;
        }
    }
}

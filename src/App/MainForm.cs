using LocalModelStudio.Catalog;
using LocalModelStudio.Domain;
using LocalModelStudio.Downloads;
using LocalModelStudio.Deployment;
using LocalModelStudio.Feasibility;
using LocalModelStudio.Hardware;
using LocalModelStudio.Repair;
using LocalModelStudio.Runtime;
using LocalModelStudio.Benchmarking;
using LocalModelStudio.Diagnostics;
using LocalModelStudio.Automation;
using LocalModelStudio.Updates;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LocalModelStudio.App
{
    internal sealed class MainForm : Form
    {
        private const string AppVersion = AppInfo.Version;
        private const string DefaultProjectGitHubUrl = AppInfo.DefaultGitHubUrl;
        private const string OfficialEngineGitHubUrl = AppInfo.OfficialEngineGitHubUrl;
        private const string HuggingFaceHomeUrl = AppInfo.HuggingFaceHomeUrl;
        private const int WmDpiChanged = 0x02E0;

        private static readonly Color Canvas = Color.FromArgb(245, 246, 248);
        private static readonly Color Surface = Color.FromArgb(255, 255, 255);
        private static readonly Color SurfaceMuted = Color.FromArgb(249, 250, 251);
        private static readonly Color Sidebar = Color.FromArgb(239, 241, 245);
        private static readonly Color SidebarHover = Color.FromArgb(230, 234, 240);
        private static readonly Color Border = Color.FromArgb(223, 226, 231);
        private static readonly Color TextPrimary = Color.FromArgb(24, 26, 31);
        private static readonly Color TextMuted = Color.FromArgb(98, 104, 115);
        private static readonly Color Accent = Color.FromArgb(35, 99, 235);
        private static readonly Color AccentSoft = Color.FromArgb(235, 242, 255);
        private const string BuiltInTemplateText = "GGUF 内置模板（无需导入）";

        private float _dpiScale = 1.0f;
        private bool _updatingLayout;
        private bool _layingOutEnv;
        private int _activeNavIndex;
        private readonly System.Windows.Forms.Timer _resizeDebounceTimer = new System.Windows.Forms.Timer();
        private readonly int[] _lastPageLayoutW = new int[4];
        private readonly int[] _lastPageLayoutH = new int[4];
        private readonly float[] _lastPageLayoutDpi = new float[4];
        private readonly Dictionary<string, bool> _verifiedHashCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<TextBox, string> _autoFitCache = new Dictionary<TextBox, string>();

        private TableLayoutPanel _headerPanel;
        private Panel _sidebarPanel;
        private TableLayoutPanel _sidebarFooterCard;
        private Panel _contentHost;
        private readonly List<NavItemButton> _navButtons = new List<NavItemButton>();
        private readonly List<Panel> _pages = new List<Panel>();

        private readonly WindowsEnvironmentProbe _probe;
        private readonly FeasibilityEvaluator _evaluator;
        private readonly TextBox _headline = SelectableText();
        private readonly TextBox _summary = SelectableText();
        private NvidiaDriverInfo _latestNvidiaDriver;
        private string _planProbePassedKey;
        private string _planProbeFailedKey;
        private string _planProbeFailReason;
        private RepairAction _planProbeFailedAction;
        private bool _planProbeInFlight;
        private bool _driverInstallInFlight;

        private TextBox _sideBackendValue;
        private TextBox _sideServiceValue;

        private Panel _envScrollHost;
        private TableLayoutPanel _envStack;
        private TableLayoutPanel _kpiGrid;
        private TextBox _kpiCpuValue, _kpiCpuSub;
        private TextBox _kpiGpuValue, _kpiGpuSub;
        private TextBox _kpiModelValue, _kpiModelSub;
        private TextBox _kpiReadyValue, _kpiReadySub;
        private TableLayoutPanel _envTableCard;
        private TableLayoutPanel _envRecCard;
        private Button _envRescanButton;
        private Panel _envTableHeader;
        private SelectableLabel _envColHdr0, _envColHdr1, _envColHdr2, _envColHdr3;
        private TableLayoutPanel _envTableContainer;
        private Panel _envRowsHost;
        private readonly List<EnvironmentRowView> _envRows = new List<EnvironmentRowView>();
        private readonly TextBox _recommendation = new TextBox();
        private readonly DataGridView _repairGrid = new DataGridView();
        private readonly TextBox _repairStatus = SelectableText();
        private readonly EnvironmentRepairExecutor _repairExecutor = new EnvironmentRepairExecutor();
        private RepairPlan _repairPlan;

        private Panel _modelsPage;
        private Panel _modelsFilterCard;
        private TableLayoutPanel _modelsFilterGrid;
        private Panel _modelsDownloadCard;
        private FlowLayoutPanel _modelsActionButtons;
        private readonly DataGridView _modelGrid = new DataGridView();
        private readonly DataGridView _installedModelGrid = new DataGridView();
        private readonly DataGridView _downloadedModelGrid = new DataGridView();
        private readonly TextBox _catalogStatus = SelectableText();
        private readonly ProgressBar _downloadProgress = new ProgressBar();
        private readonly TextBox _downloadStatus = SelectableText();
        private readonly TextBox _downloadPath = new TextBox();
        private List<ModelRecommendation> _modelRecommendations = new List<ModelRecommendation>();
        private List<ModelRecommendation> _allModelRecommendations = new List<ModelRecommendation>();
        private readonly List<ModelRecommendation> _localModelRecommendations = new List<ModelRecommendation>();
        private readonly Dictionary<string, string> _downloadedModelPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _availableModelPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _downloadStates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly ComboBox _modelTypeFilter = new ComboBox();
        private readonly TabControl _modelCategoryTabs = new TabControl();
        private TabPage _installedModelsPage, _downloadedModelsPage, _onlineModelsPage;
        private int _modelScanVersion;
        private bool _onlineDiscoveryStarted;
        private bool _discoverInFlight;
        private CancellationTokenSource _downloadCancellation;
        private Button _downloadStartButton;
        private Button _downloadPauseButton;
        private Button _downloadCancelButton;
        private bool _downloadRunning;
        private bool _downloadPauseRequested;
        private bool _downloadCancelRequested;
        private List<ModelEntry> _downloadPausedModels;
        private string _downloadPausedDir;
        private readonly List<string> _downloadActiveTargets = new List<string>();

        private SplitContainer _deploySplit;
        private Panel _deployTopStack;
        private TableLayoutPanel _deployControlCardsGrid;
        private FlowLayoutPanel _deployParamFlow;
        private Panel _deployModePanel;
        private TableLayoutPanel _deploySettingsGrid;
        private Panel _deployConfigCard;
        private Panel _deployActionsCard;
        private Panel _deployLogCard;
        private int _deployConfigHeaderH;
        private int _deployActionsHeaderH;
        private int _lastDeployTotalH;
        private readonly List<FlowLayoutPanel> _deployActionFlows = new List<FlowLayoutPanel>();
        private readonly ManagedLlamaService _managedService = new ManagedLlamaService();
        private readonly System.Windows.Forms.Timer _serviceTimer = new System.Windows.Forms.Timer();
        private TextBox _runtimePath, _modelPath, _templatePath, _instanceId, _serviceLog;
        private ComboBox _deployModelChoice;
        private ComboBox _deployWebUiLanguage;
        private NumericUpDown _deployPort, _deployContext;
        private CheckBox _deployMoe, _deployLan;
        private TextBox _serviceStatus, _deployEndpointBadge;
        private Button _startButton, _stopButton;
        private DeploymentProfile _activeProfile;
        private ManualDeploymentParams _pendingManualParams;
        private bool _autoConfiguring;
        private bool _suppressAutoConfigure;
        private bool _explicitlyClearedDeployment;
        private bool _explicitlyClearedModelLibrary;
        private bool _serviceRefreshInFlight;
        private bool _toolInstallInFlight;
        private Panel _helpScrollHost;
        private Panel _helpStack;
        private TextBox _helpIntroText;
        private TextBox _helpPurposeText;
        private TextBox _helpRepoBox;
        private TextBox _helpUpdateStatus;
        private TextBox _helpEngineStatus;
        private ProgressBar _updateDownloadProgress;
        private CheckBox _autoCheckUpdatesCheck;
        private Button _applyOnlineUpdateButton;
        private Button _headerUpdateButton;
        private string _latestAppReleaseUrl;
        private AppUpdateCheckResult _latestAppRelease;
        private string _lastUpdateCheckError;
        private bool _appUpdateInFlight;
        private bool _lastServiceRunning;
        private int _lastDeploySplitH;
        private float _lastDeploySplitDpi;
        private EnvironmentSnapshot _lastSnapshot;
        private FeasibilityResult _lastFeasibility;
        private string _lastServiceStatusText = "";
        private string _lastServiceLogText = "";
        private string _clearedLogPath = "";
        private long _clearedLogByteOffset;
        private Button _clearServiceLogButton;

        private class SelectableTextBox : TextBox
        {
            protected override void OnTextChanged(EventArgs e)
            {
                base.OnTextChanged(e);
                SelectionStart = 0;
                SelectionLength = 0;
            }
        }

        private sealed class SelectableLabel : SelectableTextBox
        {
            private bool _explicitBackColor;

            public SelectableLabel()
            {
                ReadOnly = true;
                BorderStyle = BorderStyle.None;
                Multiline = false;
                WordWrap = false;
                TabStop = false;
                ShortcutsEnabled = true;
                Cursor = Cursors.IBeam;
                AutoSize = false;
                Margin = new Padding(0);
            }

            public override Color BackColor
            {
                get { return base.BackColor; }
                set
                {
                    if (value != Color.Transparent && value.A == 255)
                    {
                        base.BackColor = value;
                        _explicitBackColor = true;
                    }
                }
            }

            internal void SyncParentBackColor()
            {
                if (!_explicitBackColor && Parent != null && Parent.BackColor != Color.Transparent && Parent.BackColor.A == 255)
                {
                    base.BackColor = Parent.BackColor;
                }
            }

            protected override void OnParentChanged(EventArgs e)
            {
                base.OnParentChanged(e);
                SyncParentBackColor();
                FitToText();
            }

            protected override void OnParentBackColorChanged(EventArgs e)
            {
                base.OnParentBackColorChanged(e);
                SyncParentBackColor();
            }

            protected override void OnTextChanged(EventArgs e)
            {
                base.OnTextChanged(e);
                FitToText();
            }

            protected override void OnFontChanged(EventArgs e)
            {
                base.OnFontChanged(e);
                FitToText();
            }

            public override Size GetPreferredSize(Size proposedSize)
            {
                var maxW = MaximumSize.Width > 0
                    ? MaximumSize.Width
                    : (proposedSize.Width > 0 && proposedSize.Width < int.MaxValue ? proposedSize.Width : int.MaxValue);
                var flags = TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
                var sample = string.IsNullOrEmpty(Text) ? "A" : Text;
                var measured = TextRenderer.MeasureText(sample, Font, new Size(maxW, int.MaxValue), flags);
                var w = Math.Max(8, measured.Width + 6);
                if (maxW < int.MaxValue) w = Math.Min(w, maxW);
                return new Size(w, Math.Max(16, measured.Height + 4));
            }

            private void FitToText()
            {
                if (IsDisposed) return;
                var pref = GetPreferredSize(Size.Empty);
                if (Size != pref) Size = pref;
            }
        }

        private sealed class DownloadedModelOption
        {
            public ModelEntry Model;
            public string Path;
            public string Label;
            public override string ToString() { return string.IsNullOrWhiteSpace(Label) ? Model.DisplayName : Label; }
        }

        private sealed class NavItemButton : Panel
        {
            public int Index;
            public string TitleText;
            public string SubtitleText;
            public bool Selected;
            public bool Hovered;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        public MainForm(WindowsEnvironmentProbe probe, FeasibilityEvaluator evaluator)
        {
            _probe = probe;
            _evaluator = evaluator;
            _dpiScale = MeasureCurrentDpiScale();

            Text = "LocalModel Studio " + AppVersion;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            KeyPreview = true;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Canvas;
            ForeColor = TextPrimary;

            ApplyInitialWindowBounds();
            BuildUi();
            ApplyControlTheme(this);
            EnableTextCopy(this);
            ApplyRoundedTheme(this);
            EnableDoubleBuffering(this);
            ApplyResponsiveMetrics(true);
            SwitchPage(0);

            _resizeDebounceTimer.Interval = 45;
            _resizeDebounceTimer.Tick += (s, e) => { _resizeDebounceTimer.Stop(); ApplyResponsiveMetrics(false); };

            KeyDown += OnFormKeyDown;
            Shown += async (s, e) =>
            {
                ApplyStartupUpdateNotice();
                await ScanAsync();
                if (AppUpdateService.LoadSettings().AutoCheckOnStartup)
                {
                    var ignored = AutoCheckForUpdatesAsync();
                }
            };
            Resize += (s, e) =>
            {
                if (WindowState == FormWindowState.Minimized) return;
                if (WindowState == FormWindowState.Maximized)
                {
                    _resizeDebounceTimer.Stop();
                    ApplyResponsiveMetrics(true);
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((Action)(() => { if (!IsDisposed) ApplyResponsiveMetrics(true); }));
                    }
                }
                else { _resizeDebounceTimer.Stop(); _resizeDebounceTimer.Start(); }
            };
            ResizeEnd += (s, e) => { _resizeDebounceTimer.Stop(); ApplyResponsiveMetrics(false); };
            FormClosed += (s, e) => { _resizeDebounceTimer.Stop(); _serviceTimer.Stop(); _managedService.Dispose(); };

            _serviceTimer.Interval = 1500;
            _serviceTimer.Tick += async (s, e) => await RefreshServiceStatusAsync();
            _serviceTimer.Start();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmDpiChanged)
            {
                var newDpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                if (newDpi >= 96)
                {
                    _dpiScale = newDpi / 96.0f;
                    var suggested = (Rect)Marshal.PtrToStructure(m.LParam, typeof(Rect));
                    MinimumSize = Size.Empty;
                    SetBounds(suggested.Left, suggested.Top, suggested.Right - suggested.Left, suggested.Bottom - suggested.Top);
                    ApplyResponsiveMetrics();
                }
            }
            base.WndProc(ref m);
        }

        private float MeasureCurrentDpiScale()
        {
            try
            {
                using (var g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    return Math.Max(1.0f, g.DpiX / 96.0f);
                }
            }
            catch
            {
                return 1.0f;
            }
        }

        private int S(int logicalPixels)
        {
            return (int)Math.Round(logicalPixels * _dpiScale);
        }

        private Size SSize(int w, int h)
        {
            return new Size(S(w), S(h));
        }

        private Padding SPad(int l, int t, int r, int b)
        {
            return new Padding(S(l), S(t), S(r), S(b));
        }

        private void ApplyInitialWindowBounds()
        {
            var screen = Screen.FromPoint(Cursor.Position);
            var working = screen != null ? screen.WorkingArea : Screen.PrimaryScreen.WorkingArea;
            var targetW = S(1280);
            var targetH = S(860);
            Width = Math.Max(Math.Min(S(760), working.Width - S(16)), Math.Min(targetW, working.Width - S(36)));
            Height = Math.Max(Math.Min(S(540), working.Height - S(16)), Math.Min(targetH, working.Height - S(36)));
            MinimumSize = new Size(Math.Min(S(820), working.Width - S(16)), Math.Min(S(560), working.Height - S(16)));
            StartPosition = FormStartPosition.CenterScreen;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.D1) || keyData == (Keys.Control | Keys.NumPad1)) { SwitchPage(0); return true; }
            if (keyData == (Keys.Control | Keys.D2) || keyData == (Keys.Control | Keys.NumPad2)) { SwitchPage(1); return true; }
            if (keyData == (Keys.Control | Keys.D3) || keyData == (Keys.Control | Keys.NumPad3)) { SwitchPage(2); return true; }
            if (keyData == (Keys.Control | Keys.D4) || keyData == (Keys.Control | Keys.NumPad4)) { SwitchPage(3); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void OnFormKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.D1) { SwitchPage(0); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.D2) { SwitchPage(1); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.D3) { SwitchPage(2); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.D4) { SwitchPage(3); e.Handled = true; }
        }

        private void BuildUi()
        {
            _headerPanel = BuildHeaderBar();
            _sidebarPanel = BuildSidebarPanel();
            _contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Canvas };

            var envPage = BuildEnvironmentPage();
            _modelsPage = BuildModelsPage();
            var deployPage = BuildDeploymentPage();
            var helpPage = BuildHelpPage();
            _pages.Add(envPage);
            _pages.Add(_modelsPage);
            _pages.Add(deployPage);
            _pages.Add(helpPage);
            foreach (var p in _pages)
            {
                p.Dock = DockStyle.Fill;
                p.Visible = false;
                _contentHost.Controls.Add(p);
            }

            Controls.Add(_contentHost);
            Controls.Add(_sidebarPanel);
            Controls.Add(_headerPanel);
        }

        private TableLayoutPanel BuildHeaderBar()
        {
            var row = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Surface,
                Padding = SPad(22, 12, 22, 12),
                Margin = new Padding(0)
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.Paint += (s, e) =>
            {
                using (var pen = new Pen(Border))
                    e.Graphics.DrawLine(pen, 0, row.Height - 1, row.Width, row.Height - 1);
            };

            var textStack = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            textStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var brand = SelectableText();
            brand.Text = "LOCALMODEL STUDIO  ·  当前版本 v" + AppVersion + "  ·  本地大模型智能部署工作台";
            brand.ForeColor = TextMuted;
            brand.Font = new Font(Font.FontFamily, 8F, FontStyle.Bold);
            brand.BackColor = Surface;
            brand.Dock = DockStyle.Top;
            ConfigureAutoWrapTextBox(brand);

            _headline.Text = "准备检测本机环境";
            _headline.Font = new Font(Font.FontFamily, 14F, FontStyle.Bold);
            _headline.ForeColor = TextPrimary;
            _headline.BackColor = Surface;
            _headline.Dock = DockStyle.Top;
            _headline.Margin = SPad(0, 2, 0, 2);
            ConfigureAutoWrapTextBox(_headline);

            _summary.Text = "将只读检查软硬件与环境状态，不修改系统配置。";
            _summary.Font = new Font(Font.FontFamily, 8.75F);
            _summary.ForeColor = TextMuted;
            _summary.BackColor = Surface;
            _summary.Dock = DockStyle.Top;
            ConfigureAutoWrapTextBox(_summary);

            textStack.Controls.Add(brand, 0, 0);
            textStack.Controls.Add(_headline, 0, 1);
            textStack.Controls.Add(_summary, 0, 2);

            _headerUpdateButton = ActionButton("发现新版本 · 立即更新", Color.FromArgb(2, 132, 199), new Func<Task>(OpenHelpAndApplyUpdateAsync));
            _headerUpdateButton.Visible = false;
            _headerUpdateButton.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            _headerUpdateButton.Margin = SPad(12, 4, 0, 0);

            row.Controls.Add(textStack, 0, 0);
            row.Controls.Add(_headerUpdateButton, 1, 0);
            return row;
        }

        private Panel BuildSidebarPanel()
        {
            var sidebar = new Panel
            {
                Dock = DockStyle.Left,
                Width = S(218),
                BackColor = Sidebar,
                Padding = SPad(12, 16, 12, 14)
            };
            sidebar.Paint += (s, e) =>
            {
                using (var pen = new Pen(Border))
                    e.Graphics.DrawLine(pen, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height);
            };

            var sectionLabel = FieldLabel("工作区导航");
            sectionLabel.ForeColor = TextMuted;
            sectionLabel.Font = new Font(Font.FontFamily, 8F, FontStyle.Bold);
            sectionLabel.Dock = DockStyle.Top;
            sectionLabel.Padding = SPad(6, 0, 0, 8);

            var navHost = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = Sidebar,
                Margin = new Padding(0)
            };
            navHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var items = new[]
            {
                new[] { "1. 环境与可行性", "硬件评估 · 修复 · 方案" },
                new[] { "2. 模型与下载", "已安装 · 本地库 · 获取" },
                new[] { "3. 部署与管理", "配置 · 启停 · 监控调优" },
                new[] { "4. 帮助与更新", "项目介绍 · 更新 · GitHub" }
            };
            for (var i = 0; i < items.Length; i++)
            {
                var nav = CreateNavItem(i, items[i][0], items[i][1]);
                nav.Dock = DockStyle.Top;
                _navButtons.Add(nav);
                navHost.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                navHost.Controls.Add(nav, 0, i);
            }

            _sidebarFooterCard = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Surface,
                Padding = SPad(12, 10, 12, 10)
            };
            _sidebarFooterCard.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _sidebarFooterCard.Paint += (s, e) => DrawCardBorder(e.Graphics, _sidebarFooterCard);

            var cardTitle = FieldLabel("运行概览");
            cardTitle.Font = new Font(Font.FontFamily, 8F, FontStyle.Bold);
            cardTitle.ForeColor = TextMuted;
            cardTitle.Dock = DockStyle.Top;

            _sideBackendValue = SelectableText();
            _sideBackendValue.Text = "计划后端：检测中";
            _sideBackendValue.Font = new Font(Font.FontFamily, 8.5F, FontStyle.Bold);
            _sideBackendValue.ForeColor = TextPrimary;
            _sideBackendValue.BackColor = Surface;
            _sideBackendValue.Dock = DockStyle.Top;
            _sideBackendValue.Margin = SPad(0, 4, 0, 2);
            ConfigureAutoWrapTextBox(_sideBackendValue);

            _sideServiceValue = SelectableText();
            _sideServiceValue.Text = "服务状态：尚未加载实例";
            _sideServiceValue.Font = new Font(Font.FontFamily, 8.25F);
            _sideServiceValue.ForeColor = TextMuted;
            _sideServiceValue.BackColor = Surface;
            _sideServiceValue.Dock = DockStyle.Top;
            ConfigureAutoWrapTextBox(_sideServiceValue);

            _sidebarFooterCard.Controls.Add(cardTitle, 0, 0);
            _sidebarFooterCard.Controls.Add(_sideBackendValue, 0, 1);
            _sidebarFooterCard.Controls.Add(_sideServiceValue, 0, 2);

            sidebar.Controls.Add(_sidebarFooterCard);
            sidebar.Controls.Add(navHost);
            sidebar.Controls.Add(sectionLabel);
            return sidebar;
        }

        private NavItemButton CreateNavItem(int index, string title, string subtitle)
        {
            var item = new NavItemButton
            {
                Index = index,
                TitleText = title,
                SubtitleText = subtitle,
                Height = S(62),
                Margin = SPad(0, 0, 0, 6),
                Padding = SPad(0, 0, 0, 6),
                Cursor = Cursors.Hand,
                BackColor = Sidebar
            };
            item.Paint += DrawNavItem;
            item.SizeChanged += (s, e) => item.Invalidate();
            item.MouseEnter += (s, e) => { item.Hovered = true; item.Invalidate(); };
            item.MouseLeave += (s, e) => { item.Hovered = false; item.Invalidate(); };
            item.Click += (s, e) => SwitchPage(index);
            return item;
        }

        private void DrawNavItem(object sender, PaintEventArgs e)
        {
            var item = (NavItemButton)sender;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, item.Width - 1, item.Height - S(6));
            if (rect.Width <= 4 || rect.Height <= 4) return;

            var bg = item.Selected ? Surface : (item.Hovered ? SidebarHover : Sidebar);
            using (var path = CreateRoundRectPath(rect, S(8)))
            using (var brush = new SolidBrush(bg))
            {
                g.FillPath(brush, path);
                if (item.Selected)
                {
                    using (var borderPen = new Pen(Border))
                        g.DrawPath(borderPen, path);
                }
            }

            if (item.Selected)
            {
                using (var accentBrush = new SolidBrush(Accent))
                    g.FillRectangle(accentBrush, rect.Left + S(2), rect.Top + S(10), S(3), rect.Height - S(20));
            }

            var iconRect = new Rectangle(rect.Left + S(14), rect.Top + S(12), S(16), S(16));
            using (var pen = new Pen(item.Selected ? Accent : TextMuted, Math.Max(1.5f, 1.5f * _dpiScale)))
            {
                if (item.Index == 0)
                {
                    g.DrawEllipse(pen, iconRect);
                    g.DrawLine(pen, iconRect.Left + S(4), iconRect.Top + S(8), iconRect.Right - S(4), iconRect.Top + S(8));
                }
                else if (item.Index == 1)
                {
                    g.DrawRectangle(pen, iconRect.Left + S(1), iconRect.Top + S(2), S(13), S(11));
                    g.DrawLine(pen, iconRect.Left + S(4), iconRect.Top + S(6), iconRect.Right - S(4), iconRect.Top + S(6));
                }
                else
                {
                    g.DrawEllipse(pen, iconRect.Left + S(4), iconRect.Top + S(4), S(8), S(8));
                    g.DrawLine(pen, iconRect.Left + S(8), iconRect.Top, iconRect.Left + S(8), iconRect.Top + S(4));
                    g.DrawLine(pen, iconRect.Left + S(8), iconRect.Bottom - S(4), iconRect.Left + S(8), iconRect.Bottom);
                }
            }

            var textX = rect.Left + S(38);
            var textW = Math.Max(S(60), rect.Width - textX - S(8));
            using (var titleFont = new Font(Font, item.Selected ? FontStyle.Bold : FontStyle.Regular))
            using (var subFont = new Font(Font.FontFamily, 7.75F))
            {
                TextRenderer.DrawText(g, item.TitleText, titleFont,
                    new Rectangle(textX, rect.Top + S(8), textW, S(20)),
                    item.Selected ? TextPrimary : TextMuted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                if (item.Width >= S(165))
                {
                    TextRenderer.DrawText(g, item.SubtitleText, subFont,
                        new Rectangle(textX, rect.Top + S(29), textW, S(18)),
                        TextMuted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                }
            }
        }

        private void SwitchPage(int index)
        {
            if (index < 0 || index >= _pages.Count) return;
            _activeNavIndex = index;
            _contentHost.SuspendLayout();
            for (var i = 0; i < _pages.Count; i++)
            {
                _pages[i].Visible = (i == index);
                if (i < _navButtons.Count)
                {
                    _navButtons[i].Selected = (i == index);
                    _navButtons[i].Invalidate();
                }
            }
            _contentHost.ResumeLayout(true);
            ApplyResponsiveMetrics(false);
            if (index == 1 && !_onlineDiscoveryStarted && !_discoverInFlight && _lastSnapshot != null)
            {
                var ignored = DiscoverOnlineModelsAsync(true);
            }
            if (index == 2 && _activeProfile != null)
            {
                var ignored = RefreshServiceStatusAsync();
            }
        }

        private Panel BuildEnvironmentPage()
        {
            var page = new Panel { BackColor = Canvas, Padding = SPad(20, 16, 20, 18) };
            _envStack = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Canvas,
                Margin = new Padding(0)
            };
            _envStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _envStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _envStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _envStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _kpiGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 4,
                RowCount = 1,
                BackColor = Canvas,
                Margin = SPad(0, 0, 0, 8)
            };
            for (var i = 0; i < 4; i++) _kpiGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));

            _kpiGrid.Controls.Add(CreateKpiCard("计算平台与内存", out _kpiCpuValue, out _kpiCpuSub, "等待检测", "CPU 与系统 RAM"), 0, 0);
            _kpiGrid.Controls.Add(CreateKpiCard("显卡与推理后端", out _kpiGpuValue, out _kpiGpuSub, "等待检测", "计划运行时后端"), 1, 0);
            _kpiGrid.Controls.Add(CreateKpiCard("推荐模型上限", out _kpiModelValue, out _kpiModelSub, "等待检测", "含安全内存余量"), 2, 0);
            _kpiGrid.Controls.Add(CreateKpiCard("环境与工具就绪度", out _kpiReadyValue, out _kpiReadySub, "等待检测", "含运行库与磁盘"), 3, 0);

            Panel tableCardBody;
            var envTableActions = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            _envRescanButton = ActionButton("重新扫描", Color.FromArgb(75, 85, 99), new Func<Task>(ScanAsync));
            _envRescanButton.Margin = SPad(0, 2, 8, 2);
            var envRepairAllBtn = ActionButton("一键修复", Color.FromArgb(79, 70, 229), new Func<Task>(RepairAllSafeAsync));
            envRepairAllBtn.Margin = SPad(0, 2, 0, 2);
            envTableActions.Controls.Add(_envRescanButton);
            envTableActions.Controls.Add(envRepairAllBtn);

            // 固定“软硬件与运行环境检测明细”卡片标题栏与表头（滚动条从数据行开始）
            _envTableCard = CreateSectionCard(
                "软硬件与运行环境检测明细",
                "逐项检查系统、显卡、后端、工具链和全盘模型/运行时；存在可处理问题时可直接点击右侧“修复”。",
                envTableActions,
                out tableCardBody,
                false);
            _envTableCard.Dock = DockStyle.Fill;
            _envTableCard.Margin = SPad(0, 0, 0, 10);

            _envTableHeader = new Panel
            {
                Dock = DockStyle.Fill,
                Height = S(38),
                BackColor = SurfaceMuted,
                Margin = new Padding(0)
            };
            _envTableHeader.Paint += (s, e) =>
            {
                using (var pen = new Pen(Border))
                    e.Graphics.DrawLine(pen, 0, _envTableHeader.Height - 1, _envTableHeader.Width, _envTableHeader.Height - 1);
            };
            _envColHdr0 = CreateEnvHeaderLabel("检测项目");
            _envColHdr1 = CreateEnvHeaderLabel("检测结果");
            _envColHdr2 = CreateEnvHeaderLabel("状态");
            _envColHdr3 = CreateEnvHeaderLabel("操作");
            _envTableHeader.Controls.Add(_envColHdr0);
            _envTableHeader.Controls.Add(_envColHdr1);
            _envTableHeader.Controls.Add(_envColHdr2);
            _envTableHeader.Controls.Add(_envColHdr3);

            _envScrollHost = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            _envRowsHost = new Panel
            {
                Location = new Point(0, 0),
                Width = S(600),
                Height = S(200),
                BackColor = Surface
            };
            _envScrollHost.Controls.Add(_envRowsHost);
            _envScrollHost.Resize += (s, e) => LayoutEnvironmentPage();
            _envScrollHost.Scroll += (s, e) => { if (_envScrollHost.IsHandleCreated) _envScrollHost.Invalidate(true); };

            _envTableContainer = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            _envTableContainer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _envTableContainer.RowStyles.Add(new RowStyle(SizeType.Absolute, S(38)));
            _envTableContainer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _envTableContainer.Controls.Add(_envTableHeader, 0, 0);
            _envTableContainer.Controls.Add(_envScrollHost, 0, 1);
            tableCardBody.Controls.Add(_envTableContainer);

            Panel recCardBody;
            _envRecCard = CreateSectionCard(
                "硬件评估结论与配置建议",
                null,
                ActionButton("前往模型与下载 →", Accent, new Action(() => SwitchPage(1))),
                out recCardBody,
                true);

            _recommendation.Dock = DockStyle.Top;
            _recommendation.Multiline = true;
            _recommendation.ReadOnly = true;
            _recommendation.ScrollBars = ScrollBars.Vertical;
            _recommendation.BackColor = SurfaceMuted;
            _recommendation.BorderStyle = BorderStyle.FixedSingle;
            _recommendation.Font = new Font("Microsoft YaHei UI", 9F);
            _recommendation.ForeColor = TextPrimary;
            _recommendation.Height = S(84);
            recCardBody.Controls.Add(_recommendation);
            _envRecCard.Dock = DockStyle.Top;
            _envRecCard.Margin = new Padding(0);

            _envStack.Controls.Add(_kpiGrid, 0, 0);
            _envStack.Controls.Add(_envTableCard, 0, 1);
            _envStack.Controls.Add(_envRecCard, 0, 2);
            _envStack.SizeChanged += (s, e) => LayoutEnvironmentPage();

            page.Controls.Add(_envStack);
            return page;
        }

        private TableLayoutPanel CreateKpiCard(string title, out TextBox valueBox, out TextBox subBox, string initialValue, string initialSub)
        {
            var card = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Surface,
                Padding = SPad(14, 12, 14, 12),
                Margin = SPad(0, 0, 10, 8),
                MinimumSize = SSize(160, 88)
            };
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            card.Paint += (s, e) => DrawCardBorder(e.Graphics, card);

            var titleLbl = FieldLabel(title);
            titleLbl.Font = new Font(Font.FontFamily, 8.25F, FontStyle.Bold);
            titleLbl.ForeColor = TextMuted;
            titleLbl.Dock = DockStyle.Top;

            valueBox = SelectableText();
            valueBox.Text = initialValue;
            valueBox.Font = new Font(Font.FontFamily, 11.5F, FontStyle.Bold);
            valueBox.ForeColor = TextPrimary;
            valueBox.BackColor = Surface;
            valueBox.Dock = DockStyle.Top;
            valueBox.Margin = SPad(0, 4, 0, 2);
            ConfigureAutoWrapTextBox(valueBox);

            subBox = SelectableText();
            subBox.Text = initialSub;
            subBox.Font = new Font(Font.FontFamily, 8.25F);
            subBox.ForeColor = TextMuted;
            subBox.BackColor = Surface;
            subBox.Dock = DockStyle.Top;
            ConfigureAutoWrapTextBox(subBox);

            card.Controls.Add(titleLbl, 0, 0);
            card.Controls.Add(valueBox, 0, 1);
            card.Controls.Add(subBox, 0, 2);
            return card;
        }

        private TableLayoutPanel CreateSectionCard(string title, string description, Control rightHeaderControl, out Panel bodyHost, bool autoSizeBody = false)
        {
            var card = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = autoSizeBody,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Surface,
                Padding = SPad(16, 12, 16, 14),
                Margin = new Padding(0)
            };
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            card.RowStyles.Add(new RowStyle(autoSizeBody ? SizeType.AutoSize : SizeType.Percent, autoSizeBody ? 0 : 100));
            card.Paint += (s, e) => DrawCardBorder(e.Graphics, card);

            var header = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Surface,
                Padding = SPad(0, 0, 0, 8),
                Margin = new Padding(0)
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var titleStack = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Surface,
                Margin = SPad(0, 0, 12, 0)
            };
            titleStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var titleLbl = FieldLabel(title);
            titleLbl.Font = new Font(Font.FontFamily, 10.5F, FontStyle.Bold);
            titleLbl.ForeColor = TextPrimary;
            titleLbl.Dock = DockStyle.Top;

            titleStack.Controls.Add(titleLbl, 0, 0);
            if (!string.IsNullOrEmpty(description))
            {
                var descBox = SelectableText();
                descBox.Text = description;
                descBox.Font = new Font(Font.FontFamily, 8.25F);
                descBox.ForeColor = TextMuted;
                descBox.BackColor = Surface;
                descBox.Dock = DockStyle.Top;
                descBox.Margin = SPad(0, 2, 0, 0);
                ConfigureAutoWrapTextBox(descBox);
                titleStack.Controls.Add(descBox, 0, 1);
            }
            header.Controls.Add(titleStack, 0, 0);

            if (rightHeaderControl != null)
            {
                rightHeaderControl.Anchor = AnchorStyles.Right | AnchorStyles.Top;
                header.Controls.Add(rightHeaderControl, 1, 0);
            }
            else
            {
                header.Controls.Add(new Panel { Width = 1, Height = 1, BackColor = Surface }, 1, 0);
            }

            TableLayoutPanel autoBody = null;
            if (autoSizeBody)
            {
                autoBody = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 1, BackColor = Surface, Margin = new Padding(0), Padding = SPad(0, 4, 0, 0) };
                autoBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                autoBody.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            }
            bodyHost = autoSizeBody
                ? (Panel)autoBody
                : new Panel { Dock = DockStyle.Fill, BackColor = Surface, Margin = new Padding(0), Padding = SPad(0, 4, 0, 0) };
            card.Controls.Add(header, 0, 0);
            card.Controls.Add(bodyHost, 0, 1);
            return card;
        }

        private Panel BuildModelsPage()
        {
            var page = new Panel { BackColor = Canvas, Padding = SPad(20, 16, 20, 18) };

            // Section 1: 模型库路径与类型筛选卡片
            _modelsFilterCard = new Panel
            {
                Dock = DockStyle.Top,
                Height = S(104),
                BackColor = Surface,
                Padding = SPad(16, 10, 16, 10)
            };
            _modelsFilterCard.Paint += (s, e) => DrawCardBorder(e.Graphics, _modelsFilterCard);

            _modelsFilterGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            _modelsFilterGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _modelsFilterGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _modelsFilterGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var pathRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 5,
                RowCount = 1,
                BackColor = Surface,
                Margin = SPad(0, 0, 0, 6)
            };
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pathRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var pathLabel = FieldLabel("模型库路径");
            pathLabel.Font = new Font(Font.FontFamily, 9F, FontStyle.Bold);
            pathLabel.Anchor = AnchorStyles.Left;
            pathLabel.Margin = SPad(0, 0, 10, 0);
            _downloadPath.Text = ModelStorageSettings.Load();
            _downloadPath.Dock = DockStyle.None;
            _downloadPath.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _downloadPath.Margin = SPad(0, 0, 8, 0);
            _downloadPath.Leave += async (s, e) => await ApplyModelLibraryPathAsync();

            var browseBtn = ActionButton("浏览目录", Color.FromArgb(75, 85, 99), new Action(BrowseDownloadDirectory));
            browseBtn.Anchor = AnchorStyles.Left;
            browseBtn.Margin = SPad(0, 2, 6, 2);
            var openDirBtn = ActionButton("打开目录", Color.FromArgb(75, 85, 99), new Action(OpenDownloadDirectory));
            openDirBtn.Anchor = AnchorStyles.Left;
            openDirBtn.Margin = SPad(0, 2, 6, 2);
            var clearDirBtn = ActionButton("清空地址", Color.FromArgb(75, 85, 99), new Func<Task>(ClearDownloadDirectoryAsync));
            clearDirBtn.Anchor = AnchorStyles.Left;
            clearDirBtn.Margin = SPad(0, 2, 0, 2);

            pathRow.Controls.Add(pathLabel, 0, 0);
            pathRow.Controls.Add(_downloadPath, 1, 0);
            pathRow.Controls.Add(browseBtn, 2, 0);
            pathRow.Controls.Add(openDirBtn, 3, 0);
            pathRow.Controls.Add(clearDirBtn, 4, 0);

            var statusAndFilterRow = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 4,
                RowCount = 1,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            statusAndFilterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            statusAndFilterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            statusAndFilterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            statusAndFilterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            statusAndFilterRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _catalogStatus.Text = "等待加载目录与模型清单…";
            _catalogStatus.ForeColor = TextMuted;
            _catalogStatus.BackColor = Surface;
            _catalogStatus.Dock = DockStyle.None;
            _catalogStatus.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _catalogStatus.Margin = SPad(0, 0, 12, 0);
            ConfigureAutoWrapTextBox(_catalogStatus);

            var typeLabel = FieldLabel("类型筛选");
            typeLabel.Font = new Font(Font.FontFamily, 9F, FontStyle.Bold);
            typeLabel.Anchor = AnchorStyles.Left;
            typeLabel.Margin = SPad(0, 2, 8, 0);

            _modelTypeFilter.DropDownStyle = ComboBoxStyle.DropDownList;
            _modelTypeFilter.FlatStyle = FlatStyle.Flat;
            _modelTypeFilter.BackColor = Surface;
            _modelTypeFilter.Width = S(142);
            _modelTypeFilter.Items.AddRange(new object[] { "全部", "指令/对齐", "Uncensored", "推理", "编程", "中文优先" });
            _modelTypeFilter.SelectedIndex = 0;
            _modelTypeFilter.SelectedIndexChanged += (s, e) => ApplyModelTypeFilter();

            var filterBoxHost = new Panel
            {
                Width = S(156),
                Height = S(32),
                BackColor = Surface,
                Anchor = AnchorStyles.Left,
                Margin = SPad(0, 2, 8, 2),
                Cursor = Cursors.Hand
            };
            filterBoxHost.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = CreateRoundRectPath(new Rectangle(0, 0, filterBoxHost.Width - 1, filterBoxHost.Height - 1), S(7)))
                using (var pen = new Pen(Color.FromArgb(196, 200, 208)))
                    e.Graphics.DrawPath(pen, path);
            };
            filterBoxHost.Layout += (s, e) =>
            {
                _modelTypeFilter.Width = Math.Max(S(80), filterBoxHost.Width - S(12));
                _modelTypeFilter.Left = S(6);
                _modelTypeFilter.Top = Math.Max(1, (filterBoxHost.Height - _modelTypeFilter.Height) / 2);
            };
            filterBoxHost.Click += (s, e) => { _modelTypeFilter.Focus(); _modelTypeFilter.DroppedDown = true; };
            filterBoxHost.Controls.Add(_modelTypeFilter);

            var refreshLocalBtn = ActionButton("刷新模型目录", Color.FromArgb(75, 85, 99), new Func<Task>(RefreshOrDiscoverModelsAsync));
            refreshLocalBtn.Anchor = AnchorStyles.Left;
            refreshLocalBtn.Margin = SPad(0, 2, 0, 2);

            statusAndFilterRow.Controls.Add(_catalogStatus, 0, 0);
            statusAndFilterRow.Controls.Add(typeLabel, 1, 0);
            statusAndFilterRow.Controls.Add(filterBoxHost, 2, 0);
            statusAndFilterRow.Controls.Add(refreshLocalBtn, 3, 0);

            _modelsFilterGrid.Controls.Add(pathRow, 0, 0);
            _modelsFilterGrid.Controls.Add(statusAndFilterRow, 0, 1);
            _modelsFilterCard.Controls.Add(_modelsFilterGrid);

            // Section 2: 三分类模型清单
            ConfigureModelInventoryGrid(_installedModelGrid, true, true);
            ConfigureModelInventoryGrid(_downloadedModelGrid, true, false);
            _installedModelGrid.CurrentCellDirtyStateChanged += (s, e) => { if (_installedModelGrid.IsCurrentCellDirty) _installedModelGrid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            _installedModelGrid.CellContentClick += async (s, e) =>
            {
                if (e.RowIndex >= 0 && _installedModelGrid.Columns.Contains("UninstallAction") && e.ColumnIndex == _installedModelGrid.Columns["UninstallAction"].Index)
                {
                    var profile = _installedModelGrid.Rows[e.RowIndex].Tag as DeploymentProfile;
                    if (profile != null) await UninstallInstalledModelsAsync(new List<DeploymentProfile> { profile });
                }
            };
            _installedModelGrid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0 && e.ColumnIndex > 0 && (!_installedModelGrid.Columns.Contains("UninstallAction") || e.ColumnIndex != _installedModelGrid.Columns["UninstallAction"].Index)) UseSelectedLocalModelInDeploy(_installedModelGrid); };
            _downloadedModelGrid.CurrentCellDirtyStateChanged += (s, e) => { if (_downloadedModelGrid.IsCurrentCellDirty) _downloadedModelGrid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            _downloadedModelGrid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0 && e.ColumnIndex > 0) UseSelectedLocalModelInDeploy(_downloadedModelGrid); };

            ConfigureGrid(_modelGrid);
            _modelGrid.ReadOnly = false;
            _modelGrid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            _modelGrid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _modelGrid.ShowCellToolTips = true;
            _modelGrid.DefaultCellStyle.SelectionBackColor = AccentSoft;
            _modelGrid.DefaultCellStyle.SelectionForeColor = TextPrimary;
            _modelGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Selected", HeaderText = "选择", FalseValue = false, TrueValue = true });
            _modelGrid.Columns.Add("Score", "匹配度");
            _modelGrid.Columns.Add("Model", "模型");
            _modelGrid.Columns.Add("Source", "来源级别");
            _modelGrid.Columns.Add("Type", "类型");
            _modelGrid.Columns.Add("Quant", "量化");
            _modelGrid.Columns.Add("Size", "大小");
            _modelGrid.Columns.Add("Download", "下载状态");
            _modelGrid.Columns.Add("Reason", "硬件适配与推荐理由");
            _modelGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            for (var column = 1; column < _modelGrid.Columns.Count; column++) _modelGrid.Columns[column].ReadOnly = true;
            ConfigureSelectAllHeader(_installedModelGrid);
            ConfigureSelectAllHeader(_downloadedModelGrid);
            ConfigureSelectAllHeader(_modelGrid);

            _modelCategoryTabs.Dock = DockStyle.Fill;
            _modelCategoryTabs.Font = new Font(Font.FontFamily, 9.25F, FontStyle.Bold);
            _modelCategoryTabs.Padding = new Point(S(16), S(6));

            var installedHeaderActions = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            var uninstallSelectedBtn = ActionButton("一键卸载选中", Color.FromArgb(220, 38, 38), new Func<Task>(UninstallSelectedInstalledModelsAsync));
            uninstallSelectedBtn.Margin = SPad(0, 0, 8, 0);
            var jumpDeployBtn = ActionButton("跳转到部署页 →", Accent, new Action(() => UseSelectedLocalModelInDeploy(_installedModelGrid)));
            jumpDeployBtn.Margin = new Padding(0);
            installedHeaderActions.Controls.Add(uninstallSelectedBtn);
            installedHeaderActions.Controls.Add(jumpDeployBtn);

            _installedModelsPage = ModelTab("已安装", "已创建部署实例的模型；可勾选批量卸载、点击右侧“卸载/删除”或双击行跳转部署。", _installedModelGrid, installedHeaderActions);
            _downloadedModelsPage = ModelTab("已下载未安装", "仅扫描当前模型库路径及其子目录；选中并点击右侧按钮即可去部署。", _downloadedModelGrid, ActionButton("一键去部署选中模型 →", Accent, new Action(() => UseSelectedLocalModelInDeploy(_downloadedModelGrid))));
            _onlineModelsPage = ModelTab("在线获取", "根据首页硬件方案筛选排序；勾选或点击“选择”列头全选后，点击下方“下载已勾选模型”保存到当前模型库。", _modelGrid, null);
            _modelCategoryTabs.TabPages.AddRange(new[] { _installedModelsPage, _downloadedModelsPage, _onlineModelsPage });
            _modelCategoryTabs.SelectedTab = _onlineModelsPage;
            _modelCategoryTabs.Resize += (s, e) => AdjustAllModelGridColumns();

            // Section 3: 底部紧凑下载与任务进度卡片（显式高度，避免 AutoSize 产生大块留白）
            _modelsDownloadCard = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = S(92),
                BackColor = Surface,
                Padding = SPad(16, 10, 16, 10)
            };
            _modelsDownloadCard.Paint += (s, e) => DrawCardBorder(e.Graphics, _modelsDownloadCard);

            _modelsActionButtons = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            _downloadStartButton = ActionButton("下载已勾选模型", Color.FromArgb(37, 99, 235), async () => await DownloadSelectedModelsAsync());
            _downloadPauseButton = ActionButton("暂停下载", Color.FromArgb(217, 119, 6), new Func<Task>(TogglePauseResumeDownloadAsync));
            _downloadCancelButton = ActionButton("取消下载", Color.FromArgb(220, 38, 38), new Func<Task>(CancelDownloadAsync));

            _downloadProgress.Width = S(168);
            _downloadProgress.Height = S(26);
            _downloadProgress.Margin = SPad(4, 6, 10, 3);

            _modelsActionButtons.Controls.Add(ActionButton("联网刷新推荐", Color.FromArgb(2, 132, 199), new Func<Task>(() => DiscoverOnlineModelsAsync(false))));
            _modelsActionButtons.Controls.Add(_downloadStartButton);
            _modelsActionButtons.Controls.Add(_downloadPauseButton);
            _modelsActionButtons.Controls.Add(_downloadCancelButton);
            _modelsActionButtons.Controls.Add(_downloadProgress);
            _modelsActionButtons.Controls.Add(ActionButton("清理环境/模型", Color.FromArgb(75, 85, 99), new Func<Task>(OpenStandaloneCleanupAsync)));
            UpdateDownloadControlStates();

            _downloadStatus.Text = "尚未开始下载";
            _downloadStatus.BackColor = Surface;
            _downloadStatus.ForeColor = TextMuted;
            _downloadStatus.Dock = DockStyle.None;
            ConfigureAutoWrapTextBox(_downloadStatus);

            _modelsDownloadCard.Controls.Add(_modelsActionButtons);
            _modelsDownloadCard.Controls.Add(_downloadStatus);

            var topSpacer = new Panel { Dock = DockStyle.Top, Height = S(10), BackColor = Canvas };
            var bottomSpacer = new Panel { Dock = DockStyle.Bottom, Height = S(10), BackColor = Canvas };
            page.Controls.Add(_modelCategoryTabs);
            page.Controls.Add(topSpacer);
            page.Controls.Add(_modelsFilterCard);
            page.Controls.Add(bottomSpacer);
            page.Controls.Add(_modelsDownloadCard);

            page.Resize += (s, e) => { if (!_updatingLayout && _activeNavIndex == 1) LayoutModelsPage(); };
            _catalogStatus.TextChanged += (s, e) => { if (!_updatingLayout && _activeNavIndex == 1) LayoutModelsPage(); };
            _downloadStatus.TextChanged += (s, e) => { if (!_updatingLayout && _activeNavIndex == 1) LayoutModelsPage(); };
            return page;
        }

        private TabPage ModelTab(string title, string description, Control content, Control actionButton)
        {
            var page = new TabPage(title) { BackColor = Surface, Padding = SPad(12, 10, 12, 12) };
            var headerBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = actionButton != null ? S(38) : S(28),
                BackColor = Surface,
                Padding = SPad(0, 0, 0, 6)
            };

            var note = SelectableText();
            note.Text = description;
            note.Font = new Font(Font.FontFamily, 8.5F);
            note.ForeColor = TextMuted;
            note.BackColor = Surface;
            note.Location = new Point(0, S(3));
            note.Width = S(600);
            note.Height = S(20);

            Action syncHeader = () =>
            {
                if (actionButton != null && actionButton is FlowLayoutPanel)
                {
                    actionButton.Size = actionButton.GetPreferredSize(Size.Empty);
                }
                var rightW = actionButton != null ? actionButton.Width + S(12) : 0;
                var availW = Math.Max(S(160), headerBar.ClientSize.Width - rightW);
                if (note.Width != availW) note.Width = availW;
                AutoFitTextBox(note);
                var minH = actionButton != null ? Math.Max(actionButton.Height + S(6), note.Height + S(8)) : note.Height + S(8);
                if (headerBar.Height != minH) headerBar.Height = minH;
                if (actionButton != null)
                {
                    actionButton.Left = Math.Max(0, headerBar.ClientSize.Width - actionButton.Width);
                    actionButton.Top = 0;
                }
            };
            headerBar.Controls.Add(note);
            if (actionButton != null) headerBar.Controls.Add(actionButton);
            headerBar.Resize += (s, e) => syncHeader();
            note.TextChanged += (s, e) => syncHeader();
            page.VisibleChanged += (s, e) => { if (page.Visible) syncHeader(); };

            content.Dock = DockStyle.Fill;
            page.Controls.Add(content);
            page.Controls.Add(headerBar);
            return page;
        }

        private void ConfigureModelInventoryGrid(DataGridView grid, bool includeSelectionColumn, bool includeUninstallColumn)
        {
            ConfigureGrid(grid);
            grid.ReadOnly = !includeSelectionColumn;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            if (includeSelectionColumn)
            {
                grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Selected", HeaderText = "选择", FalseValue = false, TrueValue = true });
            }
            grid.Columns.Add("Model", "模型");
            grid.Columns.Add("Quant", "量化");
            grid.Columns.Add("Size", "大小");
            grid.Columns.Add("Path", "绝对路径");
            grid.Columns.Add("State", "状态");
            if (includeUninstallColumn)
            {
                var btnCol = new DataGridViewButtonColumn
                {
                    Name = "UninstallAction",
                    HeaderText = "卸载/删除",
                    Text = "卸载/删除",
                    UseColumnTextForButtonValue = true,
                    FlatStyle = FlatStyle.Flat
                };
                btnCol.DefaultCellStyle.BackColor = Color.FromArgb(254, 242, 242);
                btnCol.DefaultCellStyle.ForeColor = Color.FromArgb(185, 28, 28);
                btnCol.DefaultCellStyle.SelectionBackColor = Color.FromArgb(254, 226, 226);
                btnCol.DefaultCellStyle.SelectionForeColor = Color.FromArgb(153, 27, 27);
                grid.Columns.Add(btnCol);
            }
            if (includeSelectionColumn || includeUninstallColumn)
            {
                for (var col = 0; col < grid.Columns.Count; col++)
                {
                    var name = grid.Columns[col].Name;
                    grid.Columns[col].ReadOnly = !string.Equals(name, "Selected", StringComparison.Ordinal);
                }
            }
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        }

        private Panel BuildDeploymentPage()
        {
            var page = new Panel { BackColor = Canvas, Padding = SPad(20, 16, 20, 18) };
            _deploySplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                FixedPanel = FixedPanel.Panel1,
                BackColor = Canvas,
                SplitterWidth = S(8),
                Panel1MinSize = 0,
                Panel2MinSize = 0
            };

            _deploySplit.Panel1.AutoScroll = true;
            _deploySplit.Panel1.BackColor = Canvas;
            _deployTopStack = new Panel
            {
                Location = new Point(0, 0),
                Width = S(900),
                Height = S(420),
                AutoSize = false,
                BackColor = Canvas
            };

            // Card A: 实例与路径配置
            var settings = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                RowCount = 6,
                BackColor = Surface
            };
            _deploySettingsGrid = settings;
            settings.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            settings.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _deployModelChoice = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            _deployModelChoice.SelectedIndexChanged += async (s, e) => { if (!_suppressAutoConfigure && _deployModelChoice.SelectedItem is DownloadedModelOption) await ConfigureDeploymentAutomaticallyAsync(true); };
            AddDeployRow(settings, 0, "已下载模型", _deployModelChoice, ActionButton("重新生成方案", Color.FromArgb(37, 99, 235), new Func<Task>(AutoConfigureDeploymentAsync)));

            _runtimePath = new TextBox { Dock = DockStyle.Fill };
            AddDeployRow(settings, 1, "llama.cpp 运行时", _runtimePath, new Panel { Width = 1, Height = 1, BackColor = Surface });

            _modelPath = new TextBox { Dock = DockStyle.Fill };
            AddDeployRow(settings, 2, "GGUF 模型文件", _modelPath, new Panel { Width = 1, Height = 1, BackColor = Surface });

            _templatePath = new TextBox { Dock = DockStyle.Fill };
            AddDeployRow(settings, 3, "Chat Template", _templatePath, new Panel { Width = 1, Height = 1, BackColor = Surface });

            // 参数行：实例 ID + 端口 + Context（单层 FlowLayoutPanel，无嵌套）
            _deployParamFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            _instanceId = new TextBox { Text = "", Width = S(136), Margin = SPad(0, 2, 12, 2) };
            _deployPort = new NumericUpDown { Minimum = 1024, Maximum = 65535, Value = 8080, Width = S(72), Margin = SPad(0, 2, 12, 2) };
            _deployContext = new NumericUpDown { Minimum = 2048, Maximum = 262144, Value = 8192, Increment = 1024, ThousandsSeparator = true, Width = S(90), Margin = SPad(0, 2, 0, 2) };

            _deployParamFlow.Controls.Add(InlineCaption("实例 ID"));
            _deployParamFlow.Controls.Add(_instanceId);
            _deployParamFlow.Controls.Add(InlineCaption("端口"));
            _deployParamFlow.Controls.Add(_deployPort);
            _deployParamFlow.Controls.Add(InlineCaption("Context"));
            _deployParamFlow.Controls.Add(_deployContext);
            AddDeployRow(settings, 4, "实例与端口", _deployParamFlow, new Panel { Width = 1, Height = 1, BackColor = Surface });

            // 运行模式行：MoE + LAN + Web 界面语言
            var modeFlow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            _deployModePanel = modeFlow;
            _deployMoe = new CheckBox { Text = "MoE 混合推理", AutoSize = true, Margin = SPad(0, 4, 18, 2) };
            _deployLan = new CheckBox { Text = "允许局域网（默认仅 127.0.0.1）", AutoSize = true, Margin = SPad(0, 4, 18, 2) };
            var webUiGroup = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            var webUiCaption = InlineCaption("Web 界面");
            webUiCaption.Margin = SPad(0, 5, 8, 2);
            _deployWebUiLanguage = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Width = S(178),
                Margin = SPad(0, 1, 0, 2)
            };
            _deployWebUiLanguage.Items.Add("中文界面（内置）");
            _deployWebUiLanguage.Items.Add("原版英文（llama.cpp）");
            _deployWebUiLanguage.SelectedIndex = 0;
            _deployWebUiLanguage.SelectedIndexChanged += (s, e) =>
            {
                if (!_suppressAutoConfigure && _activeProfile != null && _lastServiceRunning)
                {
                    UpdateServiceStatusText("Web 界面选项已切换为“" + (_deployWebUiLanguage.SelectedIndex == 1 ? "原版英文" : "中文界面") + "”，停止并重新启动服务后生效。", TextPrimary);
                }
            };
            webUiGroup.Controls.Add(webUiCaption);
            webUiGroup.Controls.Add(_deployWebUiLanguage);
            modeFlow.Controls.Add(_deployMoe);
            modeFlow.Controls.Add(_deployLan);
            modeFlow.Controls.Add(webUiGroup);
            AddDeployRow(settings, 5, "推理与网络模式", _deployModePanel, new Panel { Width = 1, Height = 1, BackColor = Surface });

            _deployConfigCard = CreateFlatDeployCard(
                "模型与运行配置",
                "选择已下载模型即可自动匹配运行时与最佳参数；如需自定义可在下方调整。",
                ActionButton("一键清空", Color.FromArgb(75, 85, 99), new Func<Task>(ClearDeploymentConfigAsync)),
                settings,
                out _deployConfigHeaderH);

            // Card B: 清晰分组的操作控制面板（服务启停 · 访问网络 · 测试诊断）
            _deployControlCardsGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 3,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            _deployControlCardsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _deployControlCardsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            _startButton = StateButton("启动", new Func<Task>(StartServiceAsync));
            _stopButton = StateButton("停止", new Func<Task>(StopServiceAsync));
            var serviceButtons = new Control[]
            {
                ActionButton("一键部署并启动", Color.FromArgb(2, 132, 199), new Func<Task>(AutoConfigureThenDeployAsync)),
                _startButton,
                _stopButton
            };
            var accessButtons = new Control[]
            {
                ActionButton("打开 Web", Color.FromArgb(79, 70, 229), new Action(OpenManagedWeb)),
                ActionButton("复制 API", Color.FromArgb(75, 85, 99), new Action(CopyManagedApi)),
                ActionButton("检测防火墙", Color.FromArgb(75, 85, 99), new Action(CheckManagedFirewall)),
                ActionButton("修复防火墙", Color.FromArgb(217, 119, 6), new Func<Task>(RepairManagedFirewallAsync))
            };
            var diagButtons = new Control[]
            {
                ActionButton("性能/稳定性测试", Color.FromArgb(2, 132, 199), new Func<Task>(RunBenchmarkAsync)),
                ActionButton("自动调优", Color.FromArgb(124, 58, 237), new Func<Task>(RunTuningAsync)),
                ActionButton("手动配置参数", Color.FromArgb(75, 85, 99), new Func<Task>(OpenManualParametersAsync)),
                ActionButton("导出诊断包", Color.FromArgb(75, 85, 99), new Action(ExportDiagnostics))
            };

            AddActionGroupRow(_deployControlCardsGrid, 0, "服务部署与启停", serviceButtons);
            AddActionGroupRow(_deployControlCardsGrid, 1, "访问与网络安全", accessButtons);
            AddActionGroupRow(_deployControlCardsGrid, 2, "性能测试与诊断", diagButtons);

            _deployActionsCard = CreateFlatDeployCard(
                "操作与控制",
                null,
                null,
                _deployControlCardsGrid,
                out _deployActionsHeaderH);

            _deployTopStack.Controls.Add(_deployActionsCard);
            _deployTopStack.Controls.Add(_deployConfigCard);
            _deploySplit.Panel1.Controls.Add(_deployTopStack);
            _deploySplit.SizeChanged += (s, e) => { if (!_updatingLayout && _activeNavIndex == 2) LayoutDeploymentPage(); };
            _deploySplit.Panel1.Resize += (s, e) => { if (!_updatingLayout && _activeNavIndex == 2) LayoutDeploymentPage(); };

            // Bottom Panel: 扁平化运行状态与实时日志（杜绝嵌套 TableLayoutPanel 导致缩小/启动时日志消失）
            _deployEndpointBadge = SelectableText();
            _deployEndpointBadge.Text = "API: http://127.0.0.1:8080/v1";
            _deployEndpointBadge.Font = new Font("Consolas", 8.75F, FontStyle.Bold);
            _deployEndpointBadge.ForeColor = Accent;
            _deployEndpointBadge.BackColor = AccentSoft;
            _deployEndpointBadge.Padding = SPad(8, 4, 8, 4);
            _deployEndpointBadge.Width = S(240);
            _deployEndpointBadge.Height = S(24);
            _deployEndpointBadge.TextAlign = HorizontalAlignment.Center;

            _deployLogCard = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Surface,
                Padding = SPad(14, 10, 14, 10)
            };
            _deployLogCard.Paint += (s, e) => DrawCardBorder(e.Graphics, _deployLogCard);

            var logHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = S(36),
                BackColor = Surface
            };
            var logTitle = FieldLabel("运行状态与服务日志");
            logTitle.Font = new Font(Font.FontFamily, 10.5F, FontStyle.Bold);
            logTitle.ForeColor = TextPrimary;
            logTitle.Location = new Point(0, S(4));
            _clearServiceLogButton = ActionButton("一键清除日志", Color.FromArgb(75, 85, 99), new Func<Task>(ClearServiceLogAsync));
            _clearServiceLogButton.Height = S(26);
            _clearServiceLogButton.Margin = new Padding(0);
            logHeader.Controls.Add(logTitle);
            logHeader.Controls.Add(_clearServiceLogButton);
            logHeader.Controls.Add(_deployEndpointBadge);
            logHeader.Resize += (s, e) =>
            {
                _deployEndpointBadge.Left = Math.Max(0, logHeader.ClientSize.Width - _deployEndpointBadge.Width);
                _deployEndpointBadge.Top = S(4);
                _clearServiceLogButton.Left = Math.Max(logTitle.Right + S(12), _deployEndpointBadge.Left - _clearServiceLogButton.Width - S(8));
                _clearServiceLogButton.Top = S(3);
            };

            var statusWrap = new Panel
            {
                Dock = DockStyle.Top,
                Height = S(36),
                BackColor = SurfaceMuted,
                Padding = SPad(10, 6, 10, 6)
            };
            statusWrap.Paint += (s, e) => DrawCardBorder(e.Graphics, statusWrap);

            _serviceStatus = SelectableText();
            _serviceStatus.Text = "尚未加载实例";
            _serviceStatus.Font = new Font(Font.FontFamily, 9.25F, FontStyle.Bold);
            _serviceStatus.ForeColor = TextMuted;
            _serviceStatus.BackColor = SurfaceMuted;
            _serviceStatus.Dock = DockStyle.Top;
            ConfigureAutoWrapTextBox(_serviceStatus);
            _serviceStatus.SizeChanged += (s, e) =>
            {
                var targetH = Math.Max(S(34), _serviceStatus.Height + statusWrap.Padding.Vertical + S(4));
                if (statusWrap.Height != targetH) statusWrap.Height = targetH;
            };
            statusWrap.Controls.Add(_serviceStatus);

            var logSpacer = new Panel { Dock = DockStyle.Top, Height = S(6), BackColor = Surface };

            _serviceLog = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                MinimumSize = new Size(0, S(90)),
                BackColor = Color.FromArgb(17, 24, 39),
                ForeColor = Color.Gainsboro,
                Font = new Font("Consolas", 9F),
                BorderStyle = BorderStyle.None
            };

            _deployLogCard.Controls.Add(_serviceLog);
            _deployLogCard.Controls.Add(logSpacer);
            _deployLogCard.Controls.Add(statusWrap);
            _deployLogCard.Controls.Add(logHeader);
            _deploySplit.Panel2.Controls.Add(_deployLogCard);

            page.Controls.Add(_deploySplit);
            UpdateServiceButtons(false);
            return page;
        }

        private Panel BuildHelpPage()
        {
            var page = new Panel { BackColor = Canvas, Padding = SPad(20, 16, 20, 18) };
            _helpScrollHost = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Canvas };
            _helpStack = new Panel
            {
                Location = new Point(0, 0),
                Width = S(900),
                BackColor = Canvas
            };

            // Card 1: 项目功能与目的
            var introCard = CreateHelpCard("关于 LocalModel Studio  ·  当前版本 v" + AppVersion);
            _helpIntroText = SelectableText();
            _helpIntroText.Text = "Windows 本地大模型智能检测、在线检索、可恢复下载、部署与性能调优一体化工作台。";
            _helpIntroText.Font = new Font(Font.FontFamily, 9.5F, FontStyle.Bold);
            _helpIntroText.ForeColor = Accent;
            _helpIntroText.Tag = S(6);

            _helpPurposeText = SelectableText();
            _helpPurposeText.Text =
                "核心功能与设计目的：\r\n" +
                "1. 硬件与环境评估修复：自动识别操作系统、CPU、RAM、NVIDIA CUDA / AMD 与 Intel 显卡、驱动和磁盘余量，并可针对缺失的 Git / Python 自动从官方渠道下载解压便携安装。\r\n" +
                "2. 在线模型检索与管理：从 Hugging Face 实时检索开源 GGUF 并按首页硬件性能排序，支持 4 分段断点续传与 SHA-256 校验；提供“已安装”“已下载未安装”“在线获取”三视图与环境/模型独立清理。\r\n" +
                "3. 零冗余部署与监控调优：复用官方 llama.cpp 运行时与 NTFS 硬链接（不复制、不改动原模型文件），默认仅监听 127.0.0.1 OpenAI 兼容 API，并集成 Web 入口、稳定性压测与自动参数调优。";
            _helpPurposeText.ForeColor = TextPrimary;
            _helpPurposeText.Tag = 0;

            introCard.Controls.Add(_helpIntroText);
            introCard.Controls.Add(_helpPurposeText);

            // Card 2: 软件与引擎更新
            var updateCard = CreateHelpCard("软件更新与版本检查");
            var updateActions = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = Surface,
                Tag = S(6)
            };
            _applyOnlineUpdateButton = ActionButton("立即在线更新", Color.FromArgb(5, 150, 105), new Func<Task>(ApplyOnlineUpdateAsync));
            updateActions.Controls.Add(_applyOnlineUpdateButton);
            updateActions.Controls.Add(ActionButton("打开发布下载页", Color.FromArgb(75, 85, 99), new Action(OpenProjectReleasesPage)));
            updateActions.Controls.Add(ActionButton("检查 llama.cpp 版本", Color.FromArgb(2, 132, 199), new Func<Task>(CheckLlamaCppUpdateAsync)));
            updateActions.Controls.Add(ActionButton("打开本地发布目录", Color.FromArgb(75, 85, 99), new Action(OpenLocalReleaseDirectory)));

            var initialUpdateSettings = AppUpdateService.LoadSettings();
            _autoCheckUpdatesCheck = new CheckBox
            {
                Text = "启动时自动检查 GitHub 新版本并提醒（仅只读查询 Release，不静默重启）",
                Checked = initialUpdateSettings.AutoCheckOnStartup,
                AutoSize = true,
                BackColor = Surface,
                ForeColor = TextPrimary,
                Tag = S(6)
            };
            _autoCheckUpdatesCheck.CheckedChanged += (s, e) =>
            {
                AppUpdateService.SaveSettings(new AppUpdateSettings
                {
                    AutoCheckOnStartup = _autoCheckUpdatesCheck.Checked,
                    GitHubRepoUrl = _helpRepoBox != null ? _helpRepoBox.Text : DefaultProjectGitHubUrl
                });
            };

            _updateDownloadProgress = new ProgressBar
            {
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Height = S(10),
                Visible = false,
                Tag = S(6)
            };

            _helpUpdateStatus = SelectableText();
            _helpUpdateStatus.Text = "当前版本 v" + AppVersion + "。启动时自动检测新版本，点击“立即在线更新”即可完成在线下载、SHA-256 校验与热替换重启。";
            _helpUpdateStatus.ForeColor = TextPrimary;
            _helpUpdateStatus.Tag = S(6);

            _helpEngineStatus = SelectableText();
            _helpEngineStatus.Text = "核心推理引擎：" + OfficialEngineGitHubUrl + "（支持按主机硬件自动获取 CUDA / Vulkan / CPU 官方编译版本）。";
            _helpEngineStatus.ForeColor = TextMuted;
            _helpEngineStatus.Tag = 0;

            updateCard.Controls.Add(updateActions);
            updateCard.Controls.Add(_autoCheckUpdatesCheck);
            updateCard.Controls.Add(_updateDownloadProgress);
            updateCard.Controls.Add(_helpUpdateStatus);
            updateCard.Controls.Add(_helpEngineStatus);

            // Card 3: GitHub 地址与开源链接
            var linksCard = CreateHelpCard("GitHub 仓库与相关开源地址");
            var linksGrid = new TableLayoutPanel
            {
                AutoSize = false,
                ColumnCount = 3,
                RowCount = 3,
                BackColor = Surface,
                Tag = 0
            };
            linksGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            linksGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            linksGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _helpRepoBox = new TextBox { Text = AppUpdateService.LoadRepoUrl(), Dock = DockStyle.None, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = SPad(0, 2, 10, 2) };
            _helpRepoBox.Leave += (s, e) => PersistProjectGitHubUrl(_helpRepoBox.Text);
            AddHelpLinkRow(linksGrid, 0, "项目 GitHub 地址", _helpRepoBox, "打开 GitHub", Accent, OpenConfiguredGitHubUrl);

            AddHelpLinkRow(linksGrid, 1, "llama.cpp 仓库", CreateHelpUrlText(OfficialEngineGitHubUrl), "浏览器打开", Color.FromArgb(75, 85, 99), () => OpenExternalUrl(OfficialEngineGitHubUrl));
            AddHelpLinkRow(linksGrid, 2, "Hugging Face", CreateHelpUrlText(HuggingFaceHomeUrl), "浏览器打开", Color.FromArgb(75, 85, 99), () => OpenExternalUrl(HuggingFaceHomeUrl));

            linksCard.Controls.Add(linksGrid);

            _helpStack.Controls.Add(introCard);
            _helpStack.Controls.Add(updateCard);
            _helpStack.Controls.Add(linksCard);
            _helpScrollHost.Controls.Add(_helpStack);
            _helpScrollHost.Resize += (s, e) => { if (!_updatingLayout && _activeNavIndex == 3) LayoutHelpPage(); };
            page.Controls.Add(_helpScrollHost);
            return page;
        }

        private Panel CreateHelpCard(string title)
        {
            var card = new Panel
            {
                BackColor = Surface
            };
            card.Paint += (s, e) => DrawCardBorder(e.Graphics, card);

            var titleLbl = FieldLabel(title);
            titleLbl.Font = new Font(Font.FontFamily, 10.5F, FontStyle.Bold);
            titleLbl.ForeColor = TextPrimary;
            titleLbl.Tag = S(8);
            card.Controls.Add(titleLbl);
            return card;
        }

        private TextBox CreateHelpUrlText(string url)
        {
            var urlBox = SelectableText();
            urlBox.Text = url;
            urlBox.ForeColor = Accent;
            urlBox.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            urlBox.Margin = SPad(0, 2, 10, 2);
            urlBox.Height = S(22);
            return urlBox;
        }

        private void AddHelpLinkRow(TableLayoutPanel grid, int row, string labelText, Control urlControl, string buttonText, Color buttonColor, Action onOpen)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var lbl = FieldLabel(labelText);
            lbl.Font = new Font(Font.FontFamily, 9F, FontStyle.Bold);
            lbl.Anchor = AnchorStyles.Left;
            lbl.Margin = SPad(0, 0, 12, 0);

            var openBtn = ActionButton(buttonText, buttonColor, onOpen);
            openBtn.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            openBtn.MinimumSize = SSize(104, 32);
            openBtn.Margin = SPad(0, 2, 0, 2);

            grid.Controls.Add(lbl, 0, row);
            grid.Controls.Add(urlControl, 1, row);
            grid.Controls.Add(openBtn, 2, row);
        }

        private void LayoutHelpPage()
        {
            if (_helpScrollHost == null || _helpStack == null || !_helpScrollHost.IsHandleCreated) return;
            var availableW = Math.Max(S(500), _helpScrollHost.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - S(4));
            var padX = S(18);
            var padY = S(14);
            var contentW = Math.Max(S(320), availableW - padX * 2);
            var stackY = 0;

            _helpStack.SuspendLayout();
            foreach (Control card in _helpStack.Controls)
            {
                var cy = padY;
                foreach (Control child in card.Controls)
                {
                    if (!child.Visible) continue;
                    if (child is SelectableLabel || child is Label)
                    {
                        child.MaximumSize = new Size(contentW, 0);
                        child.Location = new Point(padX, cy);
                        child.Size = child.GetPreferredSize(new Size(contentW, 0));
                    }
                    else if (child is CheckBox)
                    {
                        child.MaximumSize = new Size(contentW, 0);
                        var pref = child.GetPreferredSize(new Size(contentW, 0));
                        child.Bounds = new Rectangle(padX, cy, Math.Min(contentW, pref.Width + S(8)), pref.Height);
                    }
                    else if (child is ProgressBar)
                    {
                        child.Bounds = new Rectangle(padX, cy, contentW, S(10));
                    }
                    else if (child is TextBox)
                    {
                        child.Bounds = new Rectangle(padX, cy, contentW, Math.Max(S(22), child.Height));
                        AutoFitTextBox((TextBox)child);
                    }
                    else if (child is FlowLayoutPanel)
                    {
                        var pref = child.GetPreferredSize(new Size(contentW, 0));
                        child.Bounds = new Rectangle(padX, cy, contentW, pref.Height);
                    }
                    else if (child is TableLayoutPanel)
                    {
                        child.MinimumSize = new Size(contentW, 0);
                        child.MaximumSize = new Size(contentW, int.MaxValue);
                        child.Width = contentW;
                        child.PerformLayout();
                        var pref = child.GetPreferredSize(new Size(contentW, 0));
                        child.Bounds = new Rectangle(padX, cy, contentW, Math.Max(S(110), pref.Height));
                    }
                    var gap = child.Tag is int ? (int)child.Tag : S(6);
                    cy = child.Bottom + gap;
                }
                card.Bounds = new Rectangle(0, stackY, availableW, cy + padY);
                stackY = card.Bottom + S(12);
            }
            _helpStack.Size = new Size(availableW, Math.Max(1, stackY - S(12)));
            _helpStack.ResumeLayout(true);
            _helpStack.Invalidate(true);
        }

        private void PersistProjectGitHubUrl(string candidate)
        {
            var saved = AppUpdateService.SaveRepoUrl(candidate);
            if (_helpRepoBox != null && _helpRepoBox.Text != saved) _helpRepoBox.Text = saved;
            if (_autoCheckUpdatesCheck != null)
            {
                AppUpdateService.SaveSettings(new AppUpdateSettings
                {
                    AutoCheckOnStartup = _autoCheckUpdatesCheck.Checked,
                    GitHubRepoUrl = saved
                });
            }
        }

        private void OpenConfiguredGitHubUrl()
        {
            PersistProjectGitHubUrl(_helpRepoBox != null ? _helpRepoBox.Text : DefaultProjectGitHubUrl);
            OpenExternalUrl(_helpRepoBox != null && !string.IsNullOrWhiteSpace(_helpRepoBox.Text) ? _helpRepoBox.Text.Trim() : DefaultProjectGitHubUrl);
        }

        private void OpenProjectReleasesPage()
        {
            if (!string.IsNullOrWhiteSpace(_latestAppReleaseUrl))
            {
                OpenExternalUrl(_latestAppReleaseUrl);
                return;
            }
            var baseUrl = (_helpRepoBox != null && !string.IsNullOrWhiteSpace(_helpRepoBox.Text) ? _helpRepoBox.Text.Trim() : DefaultProjectGitHubUrl).TrimEnd('/');
            OpenExternalUrl(baseUrl + "/releases");
        }

        private void OpenLocalReleaseDirectory()
        {
            var releaseDir = Path.Combine(DeploymentPaths.ProjectRoot, "artifacts", "release");
            var target = Directory.Exists(releaseDir) ? releaseDir : DeploymentPaths.ProjectRoot;
            try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show("无法打开目录：" + ex.Message); }
        }

        private static void OpenExternalUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try
            {
                var uri = new Uri(url.Trim());
                if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return;
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show("无法打开链接：" + ex.Message, "打开链接失败", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        private static async Task<Dictionary<string, object>> FetchLatestGitHubReleaseAsync(string repoSlug)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var handler = new HttpClientHandler { AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate })
            using (var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
                var json = await http.GetStringAsync("https://api.github.com/repos/" + repoSlug + "/releases/latest").ConfigureAwait(false);
                return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 }.DeserializeObject(json) as Dictionary<string, object>;
            }
        }

        private void ApplyStartupUpdateNotice()
        {
            var notice = AppUpdateService.ConsumeStartupUpdateStatus();
            if (notice == null || !notice.HasNotice) return;
            if (_helpUpdateStatus != null)
            {
                _helpUpdateStatus.ForeColor = notice.Succeeded ? Color.FromArgb(22, 128, 92) : Color.FromArgb(185, 28, 28);
                _helpUpdateStatus.Text = notice.Message;
            }
            if (!notice.Succeeded)
            {
                MessageBox.Show(notice.Message, "软件更新提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private async Task AutoCheckForUpdatesAsync()
        {
            try
            {
                var url = _helpRepoBox != null ? _helpRepoBox.Text.Trim() : AppUpdateService.LoadRepoUrl();
                if (string.IsNullOrWhiteSpace(AppUpdateService.ExtractGitHubSlug(url))) return;
                var result = await AppUpdateService.CheckLatestAsync(url, CancellationToken.None);
                if (IsDisposed) return;
                ApplyUpdateCheckResultToUi(result);
            }
            catch
            {
                // 启动后台自动检查失败时不弹窗打扰用户
            }
        }

        private async Task OpenHelpAndApplyUpdateAsync()
        {
            SwitchPage(3);
            await ApplyOnlineUpdateAsync();
        }

        private void ApplyUpdateCheckResultToUi(AppUpdateCheckResult result)
        {
            if (result == null) return;
            _latestAppRelease = result;
            _lastUpdateCheckError = null;
            _latestAppReleaseUrl = result.HtmlUrl;

            if (result.HasUpdate)
            {
                if (_headerUpdateButton != null)
                {
                    _headerUpdateButton.Text = "发现新版本 " + result.ReleaseTag + " · 立即更新";
                    _headerUpdateButton.Visible = true;
                }
                if (_navButtons.Count > 3)
                {
                    _navButtons[3].SubtitleText = "发现新版本 " + result.ReleaseTag + " · 可在线更新";
                    _navButtons[3].Invalidate();
                }
                if (_helpUpdateStatus != null)
                {
                    _helpUpdateStatus.ForeColor = Accent;
                    var sizeText = result.PackageSizeBytes > 0 ? "（安装包 " + (result.PackageSizeBytes / 1048576.0).ToString("0.00") + " MiB）" : "";
                    var notesPreview = "";
                    if (!string.IsNullOrWhiteSpace(result.ReleaseNotes))
                    {
                        var lines = result.ReleaseNotes.Replace("\r\n", "\n").Split('\n');
                        var kept = new List<string>();
                        foreach (var ln in lines)
                        {
                            var t = ln.Trim();
                            if (string.IsNullOrEmpty(t)) continue;
                            kept.Add(t);
                            if (kept.Count >= 4) break;
                        }
                        if (kept.Count > 0) notesPreview = "\r\n更新摘要：\r\n" + string.Join("\r\n", kept);
                    }
                    _helpUpdateStatus.Text = result.Summary + sizeText +
                        (result.CanAutoUpdate ? " 点击“立即在线更新”即可自动下载、校验并重启应用。" : "") +
                        notesPreview;
                }
            }
            else
            {
                if (_headerUpdateButton != null) _headerUpdateButton.Visible = false;
                if (_navButtons.Count > 3)
                {
                    _navButtons[3].SubtitleText = "项目介绍 · 更新 · GitHub";
                    _navButtons[3].Invalidate();
                }
                if (_helpUpdateStatus != null)
                {
                    _helpUpdateStatus.ForeColor = Color.FromArgb(22, 128, 92);
                    _helpUpdateStatus.Text = result.Summary;
                }
            }
            if (_activeNavIndex == 3) LayoutHelpPage();
        }

        private async Task CheckSoftwareUpdateAsync()
        {
            if (_appUpdateInFlight) return;
            var url = _helpRepoBox != null ? _helpRepoBox.Text.Trim() : DefaultProjectGitHubUrl;
            var slug = AppUpdateService.ExtractGitHubSlug(url);
            if (string.IsNullOrWhiteSpace(slug))
            {
                _helpUpdateStatus.ForeColor = Color.FromArgb(185, 28, 28);
                _helpUpdateStatus.Text = "请输入有效的 GitHub 仓库地址（例如 https://github.com/owner/repo）。";
                LayoutHelpPage();
                return;
            }
            PersistProjectGitHubUrl(url);
            _helpUpdateStatus.ForeColor = TextMuted;
            _helpUpdateStatus.Text = "正在向 GitHub 查询 " + slug + " 最新版本…";
            if (_applyOnlineUpdateButton != null) _applyOnlineUpdateButton.Enabled = false;
            try
            {
                var result = await AppUpdateService.CheckLatestAsync(url, CancellationToken.None);
                ApplyUpdateCheckResultToUi(result);
            }
            catch (Exception ex)
            {
                _latestAppRelease = null;
                _lastUpdateCheckError = ex.Message;
                var manifestPath = Path.Combine(DeploymentPaths.ProjectRoot, "artifacts", "release", "release-manifest.json");
                var localHint = "";
                if (File.Exists(manifestPath))
                {
                    try
                    {
                        var mf = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(manifestPath, Encoding.UTF8)) as Dictionary<string, object>;
                        if (mf != null && mf.ContainsKey("version")) localHint = "；当前本地打包版本为 v" + Convert.ToString(mf["version"]);
                    }
                    catch { }
                }
                _helpUpdateStatus.ForeColor = Color.FromArgb(180, 83, 9);
                _helpUpdateStatus.Text = "未能从 " + slug + " 获取在线 Release（" + ex.Message + "）" + localHint + "。如需检查自有 Fork/仓库，请在下方修改并保存项目 GitHub 地址。";
            }
            finally
            {
                if (_applyOnlineUpdateButton != null && !_appUpdateInFlight) _applyOnlineUpdateButton.Enabled = true;
            }
            LayoutHelpPage();
        }

        private async Task ApplyOnlineUpdateAsync()
        {
            if (_appUpdateInFlight) return;
            if (_downloadRunning)
            {
                MessageBox.Show("当前有模型文件正在下载中，请先等待完成或暂停模型下载后再执行软件更新。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (_latestAppRelease == null || !_latestAppRelease.HasUpdate)
            {
                await CheckSoftwareUpdateAsync();
                if (_latestAppRelease == null)
                {
                    MessageBox.Show(
                        "未能获取在线更新信息：" + (string.IsNullOrWhiteSpace(_lastUpdateCheckError) ? "请检查网络或仓库配置。" : _lastUpdateCheckError),
                        "在线更新检查失败",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }
            }

            if (!_latestAppRelease.HasUpdate)
            {
                MessageBox.Show("当前版本 v" + AppVersion + " 已是最新，无需更新。", "软件更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!_latestAppRelease.CanAutoUpdate)
            {
                var openBrowser = MessageBox.Show(
                    "检测到新版本 " + _latestAppRelease.ReleaseTag + "，但该发布缺少可自动校验的 Windows x64 安装包或 SHA-256。\r\n是否打开 GitHub 发布页面手动下载？",
                    "无法自动校验更新",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);
                if (openBrowser == DialogResult.Yes) OpenProjectReleasesPage();
                return;
            }

            var sizeDesc = _latestAppRelease.PackageSizeBytes > 0
                ? (_latestAppRelease.PackageSizeBytes / 1048576.0).ToString("0.00") + " MiB"
                : "未知大小";
            var confirm = MessageBox.Show(
                "准备在线更新 LocalModel Studio：\r\n" +
                "• 当前版本：v" + AppVersion + "\r\n" +
                "• 最新版本：" + _latestAppRelease.ReleaseTag + "\r\n" +
                "• 更新包：" + _latestAppRelease.PackageFileName + "（" + sizeDesc + "）\r\n" +
                "• SHA-256：" + _latestAppRelease.PackageSha256 + "\r\n\r\n" +
                "程序将自动下载并校验完整性，随后备份旧版本、完成热替换并自动重启（不会影响已下载模型、运行时和托管实例）。是否立即更新？",
                "确认在线热更新",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            _appUpdateInFlight = true;
            if (_applyOnlineUpdateButton != null) _applyOnlineUpdateButton.Enabled = false;
            if (_headerUpdateButton != null) _headerUpdateButton.Enabled = false;
            if (_updateDownloadProgress != null)
            {
                _updateDownloadProgress.Value = 0;
                _updateDownloadProgress.Visible = true;
            }
            LayoutHelpPage();

            try
            {
                var progress = new Progress<DownloadProgress>(p =>
                {
                    if (IsDisposed) return;
                    if (_updateDownloadProgress != null)
                        _updateDownloadProgress.Value = Math.Max(0, Math.Min(100, p.Percentage));
                    if (_helpUpdateStatus != null)
                    {
                        var speedMb = p.BytesPerSecond / (1024.0 * 1024.0);
                        _helpUpdateStatus.ForeColor = Accent;
                        _helpUpdateStatus.Text = "正在下载更新包 " + _latestAppRelease.ReleaseTag + "：" + p.Percentage + "%（" +
                            (p.DownloadedBytes / 1048576.0).ToString("0.00") + " / " +
                            (p.TotalBytes > 0 ? (p.TotalBytes / 1048576.0).ToString("0.00") : "?") + " MiB，" +
                            speedMb.ToString("0.00") + " MB/s）";
                    }
                });

                var zipPath = await AppUpdateService.DownloadPackageAsync(_latestAppRelease, progress, CancellationToken.None);
                if (_updateDownloadProgress != null) _updateDownloadProgress.Value = 100;
                if (_helpUpdateStatus != null)
                {
                    _helpUpdateStatus.ForeColor = Color.FromArgb(22, 128, 92);
                    _helpUpdateStatus.Text = "更新包 SHA-256 校验通过，正在启动热更新替换程序并准备重启…";
                }

                AppUpdateService.StageAndLaunchHotUpdate(_latestAppRelease, zipPath);
                Application.Exit();
            }
            catch (Exception ex)
            {
                if (_updateDownloadProgress != null) _updateDownloadProgress.Visible = false;
                if (_helpUpdateStatus != null)
                {
                    _helpUpdateStatus.ForeColor = Color.FromArgb(185, 28, 28);
                    _helpUpdateStatus.Text = "在线更新失败：" + ex.Message;
                }
                LayoutHelpPage();
                MessageBox.Show("在线更新失败：" + ex.Message, "更新失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _appUpdateInFlight = false;
                if (!IsDisposed)
                {
                    if (_applyOnlineUpdateButton != null) _applyOnlineUpdateButton.Enabled = true;
                    if (_headerUpdateButton != null) _headerUpdateButton.Enabled = true;
                }
            }
        }

        private async Task CheckLlamaCppUpdateAsync()
        {
            _helpEngineStatus.ForeColor = TextMuted;
            _helpEngineStatus.Text = "正在检测本地 llama.cpp 版本并查询 ggml-org/llama.cpp 最新官方发布…";
            LayoutHelpPage();
            try
            {
                string localDir, localTag;
                int localBuild;
                DetectLocalLlamaCppVersion(out localDir, out localTag, out localBuild);
                var hasLocal = !string.IsNullOrWhiteSpace(localDir) && File.Exists(Path.Combine(localDir, "llama-server.exe"));
                var localLabel = hasLocal
                    ? (string.IsNullOrWhiteSpace(localTag) ? Path.GetFileName(localDir) : localTag)
                    : "未安装";

                var release = await FetchLatestGitHubReleaseAsync("ggml-org/llama.cpp");
                var remoteTag = release != null && release.ContainsKey("tag_name") ? Convert.ToString(release["tag_name"]).Trim() : "";
                var htmlUrl = release != null && release.ContainsKey("html_url") ? Convert.ToString(release["html_url"]).Trim() : OfficialEngineGitHubUrl + "/releases";
                var published = release != null && release.ContainsKey("published_at") ? Convert.ToString(release["published_at"]).Trim() : "";
                var publishedLine = string.IsNullOrEmpty(published) ? "" : "\r\n• 发布时间：" + published;
                var remoteBuild = ParseLlamaBuildNumber(remoteTag);

                var isNewer = !hasLocal
                    || (remoteBuild > 0 && (localBuild <= 0 || remoteBuild > localBuild))
                    || (remoteBuild <= 0 && !string.IsNullOrEmpty(remoteTag) && !string.Equals(remoteTag, localTag, StringComparison.OrdinalIgnoreCase));

                if (!hasLocal)
                {
                    _helpEngineStatus.ForeColor = Color.FromArgb(180, 83, 9);
                    _helpEngineStatus.Text = "未检测到本地 llama.cpp 运行时，官方最新版本：" + remoteTag + "。";
                    LayoutHelpPage();
                    var installAns = MessageBox.Show(
                        "当前未检测到本地 llama.cpp 运行时。\r\n• 官方最新版本：" + remoteTag + publishedLine + "\r\n\r\n是否立即下载并安装适合当前硬件的官方版本？",
                        "检查 llama.cpp 版本",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Information);
                    if (installAns == DialogResult.Yes)
                    {
                        await UpgradeLlamaCppFromHelpAsync();
                    }
                    return;
                }

                if (isNewer)
                {
                    _helpEngineStatus.ForeColor = Accent;
                    _helpEngineStatus.Text = "发现 llama.cpp 新版本：" + remoteTag + "（当前本地：" + localLabel + "）。";
                    LayoutHelpPage();
                    var upgradeAns = MessageBox.Show(
                        "检测到 llama.cpp 官方新版本！\r\n\r\n• 当前本地版本：" + localLabel + "\r\n• 官方最新版本：" + remoteTag + publishedLine + "\r\n\r\n是否立即下载并升级到最新官方版本？（将校验 SHA-256 并保存到独立 runtimes 目录）",
                        "发现 llama.cpp 新版本",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Information);
                    if (upgradeAns == DialogResult.Yes)
                    {
                        await UpgradeLlamaCppFromHelpAsync();
                    }
                }
                else
                {
                    _helpEngineStatus.ForeColor = Color.FromArgb(22, 128, 92);
                    _helpEngineStatus.Text = "当前本地 llama.cpp（" + localLabel + "）已经是最新版本（官方最新：" + remoteTag + "），无需更新。";
                    LayoutHelpPage();
                    MessageBox.Show(
                        "当前本地 llama.cpp（" + localLabel + "）已经是最新版本，无需更新。\r\n• 官方最新版本：" + remoteTag + publishedLine,
                        "检查 llama.cpp 版本",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                _helpEngineStatus.ForeColor = Color.FromArgb(185, 28, 28);
                _helpEngineStatus.Text = "查询 llama.cpp 官方版本失败：" + ex.Message;
                LayoutHelpPage();
                MessageBox.Show("查询 llama.cpp 版本失败：" + ex.Message, "检查 llama.cpp 版本", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task UpgradeLlamaCppFromHelpAsync()
        {
            try
            {
                if (_lastSnapshot == null) { await ScanAsync(); if (_lastSnapshot == null) throw new InvalidOperationException("尚未完成硬件检测。"); }
                _helpEngineStatus.ForeColor = Accent;
                _helpEngineStatus.Text = "正在下载并校验官方 llama.cpp 运行时…";
                LayoutHelpPage();
                var installer = new OfficialRuntimeInstaller();
                var result = await installer.InstallAsync(_lastSnapshot, (name, percentage) =>
                {
                    if (IsDisposed) return;
                    BeginInvoke(new Action(() =>
                    {
                        if (IsDisposed) return;
                        _helpEngineStatus.ForeColor = Accent;
                        _helpEngineStatus.Text = "正在下载官方 llama.cpp：" + name + "  " + percentage + "%";
                    }));
                }, CancellationToken.None);
                if (_runtimePath != null) _runtimePath.Text = result.RuntimeDirectory;
                _helpEngineStatus.ForeColor = Color.FromArgb(22, 128, 92);
                _helpEngineStatus.Text = "llama.cpp 已升级至最新版本：" + result.ReleaseTag + "（" + result.Backend + "）。";
                LayoutHelpPage();
                MessageBox.Show("已成功下载并安装最新 llama.cpp 运行时：\r\n" + result.RuntimeDirectory + "\r\n版本：" + result.ReleaseTag + "（" + result.Backend + "）", "llama.cpp 升级完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                await ScanAsync();
            }
            catch (Exception ex)
            {
                _helpEngineStatus.ForeColor = Color.FromArgb(185, 28, 28);
                _helpEngineStatus.Text = "llama.cpp 升级失败：" + ex.Message;
                LayoutHelpPage();
                MessageBox.Show("llama.cpp 升级失败：" + ex.Message, "升级失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DetectLocalLlamaCppVersion(out string runtimeDir, out string tag, out int buildNumber)
        {
            runtimeDir = null;
            tag = null;
            buildNumber = 0;

            var candidates = new List<string>();
            Action<string> addCandidate = dir =>
            {
                if (string.IsNullOrWhiteSpace(dir)) return;
                try
                {
                    var full = Path.GetFullPath(dir.Trim());
                    if (Directory.Exists(full) && File.Exists(Path.Combine(full, "llama-server.exe")) && !candidates.Contains(full))
                        candidates.Add(full);
                }
                catch { }
            };

            if (_activeProfile != null) addCandidate(_activeProfile.RuntimeDirectory);
            if (_runtimePath != null) addCandidate(_runtimePath.Text);
            if (_lastSnapshot != null)
            {
                var matched = AutoDeploymentResolver.FindMatchingRuntimeDirectory(new HardwarePlanner().Create(_lastSnapshot), CollectKnownRuntimeHints(_lastSnapshot));
                addCandidate(matched);
                foreach (var d in _lastSnapshot.DiscoveredRuntimes) addCandidate(d);
            }
            if (Directory.Exists(DeploymentPaths.Runtimes))
            {
                foreach (var d in Directory.GetDirectories(DeploymentPaths.Runtimes)) addCandidate(d);
            }

            foreach (var dir in candidates)
            {
                string t;
                int b;
                ReadRuntimeDirectoryVersion(dir, out t, out b);
                if (runtimeDir == null || b > buildNumber)
                {
                    runtimeDir = dir;
                    tag = t;
                    buildNumber = b;
                    if (b > 0 && _activeProfile != null && string.Equals(dir, Path.GetFullPath(_activeProfile.RuntimeDirectory), StringComparison.OrdinalIgnoreCase))
                        break;
                }
            }
        }

        private static void ReadRuntimeDirectoryVersion(string runtimeDir, out string tag, out int buildNumber)
        {
            tag = null;
            buildNumber = 0;
            try
            {
                var sourceTxt = Path.Combine(runtimeDir, "runtime-source.txt");
                if (File.Exists(sourceTxt))
                {
                    var text = File.ReadAllText(sourceTxt, Encoding.UTF8);
                    var m = Regex.Match(text, @"/releases/tag/([^\s\r\n]+)", RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        tag = m.Groups[1].Value.Trim();
                        buildNumber = ParseLlamaBuildNumber(tag);
                        if (buildNumber > 0) return;
                    }
                }
            }
            catch { }

            var folderName = Path.GetFileName(runtimeDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? "";
            var dirMatch = Regex.Match(folderName, @"\b(b\d{3,})\b", RegexOptions.IgnoreCase);
            if (dirMatch.Success)
            {
                tag = dirMatch.Groups[1].Value.ToLowerInvariant();
                buildNumber = ParseLlamaBuildNumber(tag);
                if (buildNumber > 0) return;
            }

            try
            {
                var exe = Path.Combine(runtimeDir, "llama-server.exe");
                using (var proc = Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "--version",
                    WorkingDirectory = AsciiPathHelper.ResolveReadableDirectory(runtimeDir, "runtime"),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }))
                {
                    var stdout = proc.StandardOutput.ReadToEnd();
                    var stderr = proc.StandardError.ReadToEnd();
                    if (!proc.WaitForExit(3000)) { try { proc.Kill(); } catch { } }
                    var combined = stdout + "\n" + stderr;
                    var verMatch = Regex.Match(combined, @"version:\s*(\d+)", RegexOptions.IgnoreCase);
                    if (!verMatch.Success) verMatch = Regex.Match(combined, @"\bb(\d{3,})\b", RegexOptions.IgnoreCase);
                    if (verMatch.Success)
                    {
                        int parsed;
                        if (int.TryParse(verMatch.Groups[1].Value, out parsed) && parsed > 0)
                        {
                            buildNumber = parsed;
                            tag = "b" + parsed;
                        }
                    }
                }
            }
            catch { }
        }

        private static int ParseLlamaBuildNumber(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return 0;
            var m = Regex.Match(tag.Trim(), @"(\d+)");
            int val;
            return m.Success && int.TryParse(m.Groups[1].Value, out val) ? val : 0;
        }

        private void AddActionGroupRow(TableLayoutPanel grid, int row, string caption, Control[] buttons)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var lbl = FieldLabel(caption);
            lbl.Font = new Font(Font.FontFamily, 9F, FontStyle.Bold);
            lbl.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            lbl.Margin = SPad(0, 9, 14, 4);
            grid.Controls.Add(lbl, 0, row);

            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Surface,
                Margin = SPad(0, 1, 0, 3)
            };
            foreach (var button in buttons) flow.Controls.Add(button);
            _deployActionFlows.Add(flow);
            grid.Controls.Add(flow, 1, row);
        }

        private TableLayoutPanel CreateControlGroupCard(string title, string subtitle, Control[] buttons)
        {
            var card = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Surface,
                Padding = SPad(14, 10, 14, 10),
                Margin = SPad(0, 0, 10, 8)
            };
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            card.Paint += (s, e) => DrawCardBorder(e.Graphics, card);

            var titleLbl = FieldLabel(title);
            titleLbl.Font = new Font(Font.FontFamily, 9.5F, FontStyle.Bold);
            titleLbl.ForeColor = TextPrimary;
            titleLbl.Dock = DockStyle.Top;

            var subLbl = SelectableText();
            subLbl.Text = subtitle;
            subLbl.Font = new Font(Font.FontFamily, 8F);
            subLbl.ForeColor = TextMuted;
            subLbl.BackColor = Surface;
            subLbl.Dock = DockStyle.Top;
            subLbl.Margin = SPad(0, 2, 0, 8);
            ConfigureAutoWrapTextBox(subLbl);

            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = Surface,
                Margin = new Padding(0)
            };
            foreach (var button in buttons) flow.Controls.Add(button);

            card.Controls.Add(titleLbl, 0, 0);
            card.Controls.Add(subLbl, 0, 1);
            card.Controls.Add(flow, 0, 2);
            return card;
        }

        private SelectableLabel InlineCaption(string text)
        {
            var lbl = FieldLabel(text);
            lbl.Margin = SPad(0, 7, 6, 0);
            return lbl;
        }

        private Panel CreateFlatDeployCard(string title, string description, Control rightHeaderControl, Control content, out int headerHeight)
        {
            var card = new Panel
            {
                BackColor = Surface,
                Padding = SPad(14, 8, 14, 8),
                AutoSize = false
            };
            card.Paint += (s, e) => DrawCardBorder(e.Graphics, card);

            var hasDesc = !string.IsNullOrEmpty(description);
            headerHeight = hasDesc ? S(42) : S(26);
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = headerHeight,
                BackColor = Surface
            };

            var titleLbl = FieldLabel(title);
            titleLbl.Font = new Font(Font.FontFamily, 10.5F, FontStyle.Bold);
            titleLbl.ForeColor = TextPrimary;
            titleLbl.Location = new Point(0, 0);
            header.Controls.Add(titleLbl);

            if (hasDesc)
            {
                var descLbl = SelectableText();
                descLbl.Text = description;
                descLbl.Multiline = false;
                descLbl.WordWrap = false;
                descLbl.Font = new Font(Font.FontFamily, 8.25F);
                descLbl.ForeColor = TextMuted;
                descLbl.BackColor = Surface;
                descLbl.Location = new Point(0, S(22));
                descLbl.Height = S(20);
                header.Controls.Add(descLbl);
                header.Resize += (s, e) => { descLbl.Width = Math.Max(S(160), header.ClientSize.Width - (rightHeaderControl != null ? rightHeaderControl.Width + S(12) : 0)); };
            }

            if (rightHeaderControl != null)
            {
                rightHeaderControl.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                header.Controls.Add(rightHeaderControl);
                header.Resize += (s, e) => { rightHeaderControl.Left = Math.Max(0, header.ClientSize.Width - rightHeaderControl.Width); rightHeaderControl.Top = 0; };
            }

            content.Dock = DockStyle.Fill;
            card.Controls.Add(content);
            card.Controls.Add(header);
            return card;
        }

        private Control WrapInlineField(string caption, Control input)
        {
            var panel = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Surface,
                Margin = SPad(0, 0, 10, 2)
            };
            var lbl = FieldLabel(caption);
            lbl.Margin = SPad(0, 6, 6, 0);
            panel.Controls.Add(lbl);
            panel.Controls.Add(input);
            return panel;
        }

        private void AddDeployRowSpan(TableLayoutPanel panel, int row, string labelText, Control value)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var lbl = FieldLabel(labelText);
            lbl.Font = new Font(Font.FontFamily, 9F, FontStyle.Bold);
            lbl.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            lbl.Margin = SPad(0, 7, 12, 4);
            panel.Controls.Add(lbl, 0, row);

            value.Margin = SPad(0, 2, 0, 2);
            panel.Controls.Add(value, 1, row);
            panel.SetColumnSpan(value, 2);
        }

        private void AddDeployRow(TableLayoutPanel panel, int row, string labelText, Control value, Control action)
        {
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var lbl = FieldLabel(labelText);
            lbl.Font = new Font(Font.FontFamily, 9F, FontStyle.Bold);
            lbl.Margin = SPad(0, 6, 12, 4);
            panel.Controls.Add(lbl, 0, row);

            if (value.Dock == DockStyle.None) value.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            value.Margin = SPad(0, 2, 8, 2);
            panel.Controls.Add(value, 1, row);

            action.Anchor = AnchorStyles.Left;
            action.Margin = SPad(0, 1, 0, 1);
            panel.Controls.Add(action, 2, row);
        }

        private Panel Spacer(int height)
        {
            return new Panel { Dock = DockStyle.Top, Height = S(height), BackColor = Canvas };
        }

        private void ApplyResponsiveMetrics()
        {
            ApplyResponsiveMetrics(true);
        }

        private void ApplyResponsiveMetrics(bool force)
        {
            if (_updatingLayout || IsDisposed) return;
            _updatingLayout = true;
            try
            {
                if (_sidebarPanel != null)
                {
                    var targetSidebarW = ClientSize.Width >= S(1040) ? S(218) : S(186);
                    if (_sidebarPanel.Width != targetSidebarW) _sidebarPanel.Width = targetSidebarW;
                    if (_sidebarFooterCard != null)
                    {
                        var showFooter = ClientSize.Height >= S(560);
                        if (_sidebarFooterCard.Visible != showFooter) _sidebarFooterCard.Visible = showFooter;
                    }
                }

                if (force)
                {
                    ApplyGridMetrics(_modelGrid);
                    ApplyGridMetrics(_installedModelGrid);
                    ApplyGridMetrics(_downloadedModelGrid);
                }

                var pageIndex = _activeNavIndex;
                var hostW = _contentHost != null ? _contentHost.ClientSize.Width : ClientSize.Width;
                var hostH = _contentHost != null ? _contentHost.ClientSize.Height : ClientSize.Height;
                var needPageLayout = force
                    || _lastPageLayoutW[pageIndex] != hostW
                    || _lastPageLayoutH[pageIndex] != hostH
                    || Math.Abs(_lastPageLayoutDpi[pageIndex] - _dpiScale) > 0.01f;

                if (needPageLayout)
                {
                    if (pageIndex == 0) LayoutEnvironmentPage();
                    else if (pageIndex == 1) LayoutModelsPage();
                    else if (pageIndex == 2) LayoutDeploymentPage();
                    else if (pageIndex == 3) LayoutHelpPage();
                    _lastPageLayoutW[pageIndex] = hostW;
                    _lastPageLayoutH[pageIndex] = hostH;
                    _lastPageLayoutDpi[pageIndex] = _dpiScale;
                }

                AutoFitTextBox(_headline);
                AutoFitTextBox(_summary);
                AutoFitTextBox(_sideBackendValue);
                AutoFitTextBox(_sideServiceValue);
                if (pageIndex == 1)
                {
                    AutoFitTextBox(_catalogStatus);
                    AutoFitTextBox(_downloadStatus);
                }
                else if (pageIndex == 2)
                {
                    AutoFitTextBox(_serviceStatus);
                }
                else if (pageIndex == 3)
                {
                    AutoFitTextBox(_helpIntroText);
                    AutoFitTextBox(_helpPurposeText);
                    AutoFitTextBox(_helpUpdateStatus);
                    AutoFitTextBox(_helpEngineStatus);
                }
            }
            finally
            {
                _updatingLayout = false;
            }
        }

        private void ApplyGridMetrics(DataGridView grid)
        {
            if (grid == null || grid.IsDisposed) return;
            grid.ColumnHeadersHeight = S(38);
            grid.RowTemplate.Height = S(42);
        }

        private void LayoutEnvironmentPage()
        {
            if (_layingOutEnv || _envScrollHost == null || _envStack == null || !_envStack.IsHandleCreated) return;
            _layingOutEnv = true;
            try
            {
                var page = _envStack.Parent as Panel;
                var pageW = page != null && page.ClientSize.Width > 0 ? Math.Max(S(460), page.ClientSize.Width - page.Padding.Horizontal) : Math.Max(S(460), _envStack.ClientSize.Width);
                var pageH = page != null && page.ClientSize.Height > 0 ? Math.Max(S(320), page.ClientSize.Height - page.Padding.Vertical) : Math.Max(S(320), _envStack.ClientSize.Height);

                // Responsive KPI grid: 4 columns on wide screens, 2x2 on narrower screens
                if (_kpiGrid != null)
                {
                    var twoByTwo = pageW < S(780);
                    var targetCols = twoByTwo ? 2 : 4;
                    if (_kpiGrid.ColumnCount != targetCols)
                    {
                        _kpiGrid.SuspendLayout();
                        var cards = new List<Control>();
                        foreach (Control c in _kpiGrid.Controls) cards.Add(c);
                        _kpiGrid.Controls.Clear();
                        _kpiGrid.ColumnStyles.Clear();
                        _kpiGrid.RowStyles.Clear();
                        _kpiGrid.ColumnCount = targetCols;
                        _kpiGrid.RowCount = twoByTwo ? 2 : 1;
                        for (var c = 0; c < targetCols; c++) _kpiGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / targetCols));
                        for (var r = 0; r < _kpiGrid.RowCount; r++) _kpiGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                        for (var i = 0; i < cards.Count; i++)
                        {
                            _kpiGrid.Controls.Add(cards[i], i % targetCols, i / targetCols);
                        }
                        _kpiGrid.ResumeLayout();
                    }
                }

                if (_recommendation != null && _recommendation.IsHandleCreated)
                {
                    var recInnerW = Math.Max(S(240), pageW - S(36));
                    _recommendation.Width = recInnerW;
                    var maxRecH = Math.Max(S(68), Math.Min(S(80), pageH / 6));
                    if (_recommendation.Height != maxRecH) _recommendation.Height = maxRecH;
                    if (_envRecCard != null) _envRecCard.PerformLayout();
                }

                if (page != null)
                {
                    var kpiH = _kpiGrid != null ? _kpiGrid.GetPreferredSize(new Size(pageW, 0)).Height + _kpiGrid.Margin.Vertical : S(110);
                    var recH = _envRecCard != null ? _envRecCard.GetPreferredSize(new Size(pageW, 0)).Height + _envRecCard.Margin.Vertical : S(120);
                    var minTableH = S(220);
                    var needOuterScroll = pageH < kpiH + recH + minTableH;
                    if (needOuterScroll)
                    {
                        var desiredW = Math.Max(S(460), pageW - SystemInformation.VerticalScrollBarWidth - S(4));
                        if (!page.AutoScroll) page.AutoScroll = true;
                        if (_envStack.Dock != DockStyle.Top) _envStack.Dock = DockStyle.Top;
                        var targetH = kpiH + recH + minTableH;
                        if (_envStack.Width != desiredW || _envStack.Height != targetH)
                            _envStack.Size = new Size(desiredW, targetH);
                    }
                    else
                    {
                        if (page.AutoScroll) page.AutoScroll = false;
                        if (_envStack.Dock != DockStyle.Fill) _envStack.Dock = DockStyle.Fill;
                    }
                }

                _envStack.PerformLayout();
                var rowsW = Math.Max(S(460), _envScrollHost.ClientSize.Width > 0 ? _envScrollHost.ClientSize.Width : (pageW - S(34)));
                LayoutEnvironmentRows(rowsW);
                var updatedW = Math.Max(S(460), _envScrollHost.ClientSize.Width);
                if (_envRowsHost != null && Math.Abs(updatedW - _envRowsHost.Width) > 2)
                {
                    LayoutEnvironmentRows(updatedW);
                }
                _envStack.Invalidate(true);
            }
            finally
            {
                _layingOutEnv = false;
            }
        }

        private void LayoutModelsPage()
        {
            if (_modelsPage == null || _modelsFilterCard == null || _modelsDownloadCard == null) return;
            var availableW = Math.Max(S(320), _modelsPage.ClientSize.Width - _modelsPage.Padding.Horizontal);

            if (_modelsFilterGrid != null)
            {
                var filterInnerW = Math.Max(S(240), availableW - _modelsFilterCard.Padding.Horizontal);
                _modelsFilterGrid.Width = filterInnerW;
                AutoFitTextBox(_catalogStatus);
                var filterGridH = _modelsFilterGrid.GetPreferredSize(new Size(filterInnerW, 0)).Height;
                var targetFilterH = filterGridH + _modelsFilterCard.Padding.Vertical + S(2);
                if (_modelsFilterCard.Height != targetFilterH) _modelsFilterCard.Height = targetFilterH;
            }

            if (_modelsActionButtons != null)
            {
                var dlInnerW = Math.Max(S(240), availableW - _modelsDownloadCard.Padding.Horizontal);
                var targetMax = new Size(dlInnerW, int.MaxValue);
                if (_modelsActionButtons.MaximumSize != targetMax) _modelsActionButtons.MaximumSize = targetMax;
                var btnSize = _modelsActionButtons.GetPreferredSize(new Size(dlInnerW, 0));
                var padL = _modelsDownloadCard.Padding.Left;
                var padT = _modelsDownloadCard.Padding.Top;
                var padB = _modelsDownloadCard.Padding.Bottom;
                _modelsActionButtons.Bounds = new Rectangle(padL, padT, dlInnerW, btnSize.Height);
                if (_downloadStatus.Width != dlInnerW) _downloadStatus.Width = dlInnerW;
                AutoFitTextBox(_downloadStatus);
                _downloadStatus.Bounds = new Rectangle(padL, _modelsActionButtons.Bottom + S(6), dlInnerW, _downloadStatus.Height);
                var targetDlH = _downloadStatus.Bottom + padB + S(2);
                if (_modelsDownloadCard.Height != targetDlH) _modelsDownloadCard.Height = targetDlH;
            }

            AdjustAllModelGridColumns();
        }

        private void AdjustAllModelGridColumns()
        {
            AdjustInventoryGridColumns(_installedModelGrid);
            AdjustInventoryGridColumns(_downloadedModelGrid);
            AdjustOnlineModelGridColumns();
        }

        private void AdjustInventoryGridColumns(DataGridView grid)
        {
            if (grid == null || grid.Columns.Count < 5 || grid.ClientSize.Width <= 0) return;
            var hasCheck = grid.Columns.Contains("Selected");
            var hasAction = grid.Columns.Contains("UninstallAction");
            var widths = new List<int>();
            if (hasCheck) widths.Add(S(72));
            var modelIdx = widths.Count;
            widths.Add(S(240));
            widths.Add(S(78));
            widths.Add(S(78));
            var pathIdx = widths.Count;
            widths.Add(S(260));
            widths.Add(S(96));
            if (hasAction) widths.Add(S(96));

            var totalBase = 0;
            foreach (var w in widths) totalBase += w;
            var viewport = grid.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - S(4);
            if (viewport > totalBase)
            {
                var extra = viewport - totalBase;
                widths[modelIdx] += (int)(extra * 0.38);
                widths[pathIdx] += extra - (int)(extra * 0.38);
            }
            grid.Columns[modelIdx].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            for (var i = 0; i < widths.Count && i < grid.Columns.Count; i++) grid.Columns[i].Width = widths[i];
        }

        private void AdjustOnlineModelGridColumns()
        {
            if (_modelGrid == null || _modelGrid.Columns.Count < 9 || _modelGrid.ClientSize.Width <= 0) return;
            var baseWidths = new[] { S(72), S(68), S(215), S(116), S(118), S(86), S(84), S(112), S(420) };
            var totalBase = 0;
            foreach (var w in baseWidths) totalBase += w;
            var viewport = _modelGrid.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - S(4);
            if (viewport > totalBase)
            {
                var extra = viewport - totalBase;
                baseWidths[2] += (int)(extra * 0.22);
                baseWidths[8] += extra - (int)(extra * 0.22);
            }
            for (var i = 0; i < 9; i++) _modelGrid.Columns[i].Width = baseWidths[i];
        }

        private void LayoutDeploymentPage()
        {
            if (_deploySplit == null || _deployTopStack == null) return;
            var p1 = _deploySplit.Panel1;
            if (!p1.Visible || p1.ClientSize.Width <= S(200)) return;

            var availableW = Math.Max(S(460), p1.ClientSize.Width - (p1.VerticalScroll.Visible ? S(8) : SystemInformation.VerticalScrollBarWidth + S(8)));
            var flowLimit = Math.Max(S(260), availableW - S(160));
            var shouldWrap = availableW < S(760);

            _deployTopStack.SuspendLayout();
            if (_deployParamFlow != null)
            {
                if (_deployParamFlow.WrapContents != shouldWrap) _deployParamFlow.WrapContents = shouldWrap;
                var targetMax = shouldWrap ? new Size(flowLimit, int.MaxValue) : Size.Empty;
                if (_deployParamFlow.MaximumSize != targetMax) _deployParamFlow.MaximumSize = targetMax;
            }
            foreach (var flow in _deployActionFlows)
            {
                if (flow.WrapContents != shouldWrap) flow.WrapContents = shouldWrap;
                var targetMax = shouldWrap ? new Size(flowLimit, int.MaxValue) : Size.Empty;
                if (flow.MaximumSize != targetMax) flow.MaximumSize = targetMax;
            }

            var innerW = Math.Max(S(300), availableW - _deployConfigCard.Padding.Horizontal);
            var settingsH = _deploySettingsGrid.GetPreferredSize(new Size(innerW, 0)).Height;
            var configH = _deployConfigHeaderH + settingsH + _deployConfigCard.Padding.Vertical + S(4);
            var actionsGridH = _deployControlCardsGrid.GetPreferredSize(new Size(innerW, 0)).Height;
            var actionsH = _deployActionsHeaderH + actionsGridH + _deployActionsCard.Padding.Vertical + S(4);

            _deployConfigCard.Bounds = new Rectangle(0, 0, availableW, configH);
            _deployActionsCard.Bounds = new Rectangle(0, configH + S(8), availableW, actionsH);
            var totalH = _deployActionsCard.Bottom;
            _deployTopStack.Size = new Size(availableW, totalH);
            _deployTopStack.ResumeLayout(true);

            var splitH = _deploySplit.Height;
            if (splitH > S(240))
            {
                var p1Min = Math.Min(S(140), Math.Max(S(80), splitH / 4));
                var p2Min = Math.Min(Math.Max(S(165), (int)(splitH * 0.28)), Math.Max(S(120), splitH - p1Min - _deploySplit.SplitterWidth));
                var maxTop = Math.Max(p1Min, splitH - p2Min - _deploySplit.SplitterWidth);
                var maxShare = splitH >= S(500) ? 0.74 : 0.68;
                var idealTop = Math.Min((int)(splitH * maxShare), Math.Max(p1Min, totalH + S(6)));
                var clamped = Math.Max(p1Min, Math.Min(idealTop, maxTop));
                var needScroll = totalH + S(2) > clamped;
                var needRebalance = _lastDeploySplitH != splitH
                    || _lastDeployTotalH != totalH
                    || Math.Abs(_lastDeploySplitDpi - _dpiScale) > 0.01f
                    || _deploySplit.Panel2.Height < p2Min
                    || Math.Abs(_deploySplit.SplitterDistance - clamped) > S(2)
                    || p1.AutoScroll != needScroll;

                if (needRebalance)
                {
                    _lastDeploySplitH = splitH;
                    _lastDeployTotalH = totalH;
                    _lastDeploySplitDpi = _dpiScale;
                    try
                    {
                        _deploySplit.Panel1MinSize = 0;
                        _deploySplit.Panel2MinSize = 0;
                        if (p1.AutoScroll != needScroll)
                        {
                            p1.AutoScroll = needScroll;
                        }
                        if (Math.Abs(_deploySplit.SplitterDistance - clamped) > S(2))
                        {
                            _deploySplit.SplitterDistance = clamped;
                        }
                        _deploySplit.Panel1MinSize = p1Min;
                        _deploySplit.Panel2MinSize = p2Min;
                        _deploySplit.Panel1.PerformLayout();
                        _deploySplit.Panel2.PerformLayout();
                        if (_deployLogCard != null) _deployLogCard.PerformLayout();
                    }
                    catch { }
                }
            }
        }

        private async Task ScanAsync()
        {
            if (_envRescanButton != null) _envRescanButton.Enabled = false;
            _headline.Text = "正在检测软硬件环境…";
            _summary.Text = "只读检查进行中。";
            try
            {
                var snapshot = await Task.Run(() => _probe.Capture());
                var result = _evaluator.Evaluate(snapshot);
                var plan = new EnvironmentRepairPlanner().Create(snapshot, result);
                var hasNvidiaGpu = !string.IsNullOrEmpty(snapshot.GpuName) || (snapshot.DisplayAdapterName ?? "").IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0;
                Task<NvidiaDriverInfo> driverTask = null;
                if (hasNvidiaGpu)
                {
                    var gpuQuery = !string.IsNullOrEmpty(snapshot.GpuName) ? snapshot.GpuName : snapshot.DisplayAdapterName;
                    driverTask = NvidiaDriverService.GetLatestWhqlDriverAsync(gpuQuery, CancellationToken.None);
                }

                var inspected = await Task.Run(() =>
                {
                    var list = new List<KeyValuePair<RepairAction, RepairState>>();
                    foreach (var action in plan.Actions)
                    {
                        list.Add(new KeyValuePair<RepairAction, RepairState>(action, _repairExecutor.Inspect(action, snapshot, _activeProfile)));
                    }
                    return list;
                });

                if (driverTask != null)
                {
                    try { _latestNvidiaDriver = await driverTask; }
                    catch { }
                }
                else
                {
                    _latestNvidiaDriver = null;
                }

                Render(snapshot, result, plan, inspected);
                await ApplyDiscoveredHostPathsAsync(snapshot, result);
                if (result.HardwarePlan.AccelerationTentative)
                {
                    var matchedRt = AutoDeploymentResolver.FindMatchingRuntimeDirectory(result.HardwarePlan, CollectKnownRuntimeHints(snapshot));
                    if (!string.IsNullOrEmpty(matchedRt))
                    {
                        var fp = PlanProbeCache.BuildFingerprint(snapshot, result.HardwarePlan, matchedRt);
                        if (PlanProbeCache.LoadMatching(fp) == null)
                        {
                            await RunUnifiedPlanProbeAsync(null, true);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _headline.Text = "环境检测失败";
                _summary.Text = ex.Message;
            }
            finally
            {
                if (_envRescanButton != null) _envRescanButton.Enabled = true;
                ApplyResponsiveMetrics(true);
            }
        }

        private void Render(EnvironmentSnapshot s, FeasibilityResult r, RepairPlan plan, List<KeyValuePair<RepairAction, RepairState>> inspected)
        {
            _lastSnapshot = s;
            _lastFeasibility = r;
            _repairPlan = plan;
            _headline.Text = r.Title;
            _summary.Text = "检测完成：" + s.CapturedAt.ToString("yyyy-MM-dd HH:mm:ss") + "  |  可行性评级：" + r.Level + "  |  计划后端：" + r.HardwarePlan.BackendLabel;

            _envRowsHost.SuspendLayout();
            _envRows.Clear();
            _envRowsHost.Controls.Clear();
            AddEnvironmentRow("操作系统", s.WindowsVersion, "正常", null);
            AddEnvironmentRow("CPU", s.CpuName + " / " + s.LogicalProcessors + " 逻辑线程", "正常", null);
            AddEnvironmentRow("系统内存 (RAM)", s.RamGiB.ToString("0.0") + " GiB", s.RamGiB >= 16 ? "正常" : "不足", null);
            AddEnvironmentRow("显示适配器", string.IsNullOrEmpty(s.DisplayAdapterName) ? "未识别" : s.DisplayAdapterName, "正常", null);
            AddEnvironmentRow("CUDA 计算设备", string.IsNullOrEmpty(s.GpuName) ? "未检测到 NVIDIA CUDA 设备，将使用非 CUDA 后端" : s.GpuName, string.IsNullOrEmpty(s.GpuName) ? "CPU 模式" : "正常", null);
            AddEnvironmentRow("独立显存 (VRAM)", s.VramMiB > 0 ? s.VramMiB + " MiB" : "集显共享内存不计入", s.VramMiB > 0 ? "正常" : "不适用", null);
            AddEnvironmentRow("NVIDIA 驱动 / CUDA", (s.NvidiaDriver ?? "-") + " / " + (s.CudaCompatibility ?? "-"), string.IsNullOrEmpty(s.GpuName) ? "不适用" : "正常", null);
            AddEnvironmentRow("AMD 计算生态", s.AmdComputeDetail ?? "未检测到 AMD GPU（不适用）", string.IsNullOrEmpty(s.AmdComputeStatus) ? "不适用" : s.AmdComputeStatus, null);
            AddEnvironmentRow("Intel 计算生态", s.IntelComputeDetail ?? "未检测到 Intel GPU（不适用）", string.IsNullOrEmpty(s.IntelComputeStatus) ? "不适用" : s.IntelComputeStatus, null);
            AddUnifiedPlanEnvironmentRow(s, r, inspected);
            var discoveredModelText = s.DiscoveredModelDirectories.Count > 0
                ? string.Join("；", s.DiscoveredModelDirectories.GetRange(0, Math.Min(3, s.DiscoveredModelDirectories.Count)).ToArray())
                : (Directory.Exists(DeploymentPaths.Models) ? DeploymentPaths.Models : "未检测到 GGUF 模型目录（可在“模型与下载”页手动指定或在线下载）");
            AddEnvironmentRow("全盘模型目录", discoveredModelText, s.DiscoveredModelDirectories.Count > 0 ? "正常" : "待配置", null);
            AddEnvironmentRow("磁盘可用空间", s.ProjectDrive + "  " + s.FreeDiskGiB.ToString("0.0") + " GiB", s.FreeDiskGiB >= 40 ? "正常" : "不足", s.FreeDiskGiB >= 40 ? null : FindRepair("disk-space"));

            var isNvidiaPlatform = s.HasNvidiaGpu || !string.IsNullOrEmpty(s.GpuName);
            foreach (var tool in s.Tools)
            {
                var id = tool.Key.StartsWith("git", StringComparison.OrdinalIgnoreCase) ? "git"
                    : tool.Key.StartsWith("python", StringComparison.OrdinalIgnoreCase) || tool.Key.StartsWith("py.", StringComparison.OrdinalIgnoreCase) ? "python"
                    : tool.Key.StartsWith("powershell", StringComparison.OrdinalIgnoreCase) ? "powershell"
                    : tool.Key.StartsWith("nvidia", StringComparison.OrdinalIgnoreCase) ? "nvidia-driver" : null;
                var missing = tool.Value == "未找到";
                if (string.Equals(tool.Key, "nvidia-smi.exe", StringComparison.OrdinalIgnoreCase) && missing && !isNvidiaPlatform)
                {
                    AddEnvironmentRow(tool.Key, "非 NVIDIA 平台（不适用）", "不适用", null);
                    continue;
                }
                AddEnvironmentRow(tool.Key, tool.Value, missing ? "缺失" : "正常", missing && id != null ? FindRepair(id) : null);
            }

            var healthyItems = 0;
            var totalTracked = _repairPlan.Actions.Count;
            KeyValuePair<RepairAction, RepairState>? firewallPair = null;
            foreach (var pair in inspected)
            {
                var action = pair.Key;
                var state = pair.Value;
                if (state.IsHealthy) healthyItems++;
                if (action.Id == "runtime-directory" || action.Id == "vc-runtime")
                {
                    AddEnvironmentRow(action.Title, state.Detail, state.Status, state.IsHealthy ? null : action);
                }
                else if (action.Id == "firewall")
                {
                    firewallPair = pair;
                }
            }

            // NVIDIA 驱动状态行（置于防火墙行之前）
            AddNvidiaDriverEnvironmentRow(s);

            // 配置局域网防火墙始终置为最后一行，并提供“重置局域网”按钮
            if (firewallPair.HasValue)
            {
                AddFirewallEnvironmentRow(firewallPair.Value.Key, firewallPair.Value.Value);
            }
            if (_envRows.Count > 0) _envRows[_envRows.Count - 1].IsLast = true;
            _envRowsHost.ResumeLayout(true);
            LayoutEnvironmentRows(Math.Max(S(460), (_envScrollHost != null && _envScrollHost.ClientSize.Width > 0) ? _envScrollHost.ClientSize.Width : Width - S(80)));

            // Update KPI cards & sidebar overview
            _kpiCpuValue.Text = s.RamGiB.ToString("0.0") + " GiB RAM";
            _kpiCpuSub.Text = s.LogicalProcessors + " 线程 · " + (string.IsNullOrWhiteSpace(s.CpuName) ? "CPU" : s.CpuName);
            _kpiGpuValue.Text = r.HardwarePlan.BackendLabel;
            _kpiGpuSub.Text = s.VramMiB > 0 ? "独立 VRAM " + s.VramMiB + " MiB · " + r.HardwarePlan.RuntimeBackend : (string.IsNullOrEmpty(s.DisplayAdapterName) ? "纯 CPU 运行" : s.DisplayAdapterName);
            _kpiModelValue.Text = r.RecommendedModelClass;
            _kpiModelSub.Text = "安全上限 " + r.HardwarePlan.MaximumModelGiB.ToString("0.0") + " GiB · Context " + r.RecommendedContext;
            _kpiReadyValue.Text = healthyItems + " / " + totalTracked + " 项就绪";
            _kpiReadySub.Text = s.ProjectDrive + " 剩余 " + s.FreeDiskGiB.ToString("0.0") + " GiB";
            if (_sideBackendValue != null) _sideBackendValue.Text = "计划后端：" + r.HardwarePlan.BackendLabel;

            var text = new StringBuilder();
            text.AppendLine("【推荐部署方案】");
            text.AppendLine("• 模型规模：" + r.RecommendedModelClass + "    • 推荐量化：" + r.RecommendedQuantization + "    • Context 起点：" + r.RecommendedContext);
            text.AppendLine("• 推理后端：" + r.HardwarePlan.BackendLabel + "（官方 " + r.HardwarePlan.RuntimeBackend + " 运行时）");
            text.AppendLine("• 模型文件安全上限：" + r.HardwarePlan.MaximumModelGiB.ToString("0.0") + " GiB（已为系统与上下文预留 " + r.HardwarePlan.ReservedRamGiB.ToString("0.0") + " GiB RAM）");
            if (r.Reasons.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("【评估依据】");
                foreach (var reason in r.Reasons) text.AppendLine("• " + reason);
            }
            if (r.Repairs.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("【需关注 / 可修复项】");
                foreach (var item in r.Repairs) text.AppendLine("• " + item);
            }
            if (s.Warnings.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("【检测警告】");
                foreach (var item in s.Warnings) text.AppendLine("• " + item);
            }
            _recommendation.Text = text.ToString();
            RenderModelCatalog();
            ApplyResponsiveMetrics();
        }

        private RepairAction FindRepair(string id) { return _repairPlan == null ? null : _repairPlan.Actions.Find(x => x.Id == id); }

        private sealed class EnvironmentActionTag
        {
            public RepairAction PrimaryAction;
            public string PrimaryLabel;
            public bool IsUntestedPlan;
            public bool IsFirewallRow;
            public bool HasPrimaryButton { get { return !string.IsNullOrEmpty(PrimaryLabel); } }
        }

        private List<string> CollectKnownRuntimeHints(EnvironmentSnapshot s)
        {
            var hints = new List<string>();
            if (s != null && s.DiscoveredRuntimes != null) hints.AddRange(s.DiscoveredRuntimes);
            if (_activeProfile != null && !string.IsNullOrWhiteSpace(_activeProfile.RuntimeDirectory)) hints.Add(_activeProfile.RuntimeDirectory);
            if (_runtimePath != null && !string.IsNullOrWhiteSpace(_runtimePath.Text)) hints.Add(_runtimePath.Text.Trim());
            return hints;
        }

        private async Task ApplyDiscoveredHostPathsAsync(EnvironmentSnapshot snapshot, FeasibilityResult result)
        {
            if (snapshot == null || result == null) return;
            var changedLibrary = false;
            var currentLib = (_downloadPath.Text ?? "").Trim();
            var hasValidCurrent = !string.IsNullOrWhiteSpace(currentLib) && DirectoryHasValidGguf(currentLib);
            if (!_explicitlyClearedModelLibrary && !hasValidCurrent && snapshot.DiscoveredModelDirectories.Count > 0)
            {
                _downloadPath.Text = snapshot.DiscoveredModelDirectories[0];
                ModelStorageSettings.Save(_downloadPath.Text);
                changedLibrary = true;
            }
            if (_runtimePath != null && string.IsNullOrWhiteSpace(_runtimePath.Text))
            {
                var matchedRt = AutoDeploymentResolver.FindMatchingRuntimeDirectory(result.HardwarePlan, CollectKnownRuntimeHints(snapshot));
                if (!string.IsNullOrEmpty(matchedRt)) _runtimePath.Text = matchedRt;
            }
            if (changedLibrary || (!_explicitlyClearedModelLibrary && snapshot.DiscoveredModelDirectories.Count > 0))
            {
                await RefreshDownloadedStatesAsync();
            }
        }

        private void AddUnifiedPlanEnvironmentRow(EnvironmentSnapshot s, FeasibilityResult r, List<KeyValuePair<RepairAction, RepairState>> inspected)
        {
            var basePlan = r.HardwarePlan.BackendLabel + " / 官方 " + r.HardwarePlan.RuntimeBackend + " 运行时 / " + (r.HardwarePlan.GpuLayers < 0 ? "自动 GPU offload" : "CPU layers");
            var dirHealthy = true;
            RepairAction dirAction = null;
            foreach (var pair in inspected)
            {
                if (pair.Key.Id == "runtime-directory")
                {
                    dirHealthy = pair.Value.IsHealthy;
                    dirAction = pair.Key;
                    break;
                }
            }

            var runtimeDir = AutoDeploymentResolver.FindMatchingRuntimeDirectory(r.HardwarePlan, CollectKnownRuntimeHints(s));
            var hasRuntime = !string.IsNullOrEmpty(runtimeDir);
            var detail = hasRuntime
                ? basePlan + "\r\n部署路径：" + runtimeDir
                : basePlan + "\r\n预期部署路径：" + DeploymentPaths.Runtimes + "（全盘未检测到匹配运行时）";
            var runtimeKey = (runtimeDir ?? "") + "|" + r.HardwarePlan.Backend;
            var verifiedByProfile = _activeProfile != null && _activeProfile.BackendVerified && string.Equals(_activeProfile.Backend, r.HardwarePlan.Backend.ToString(), StringComparison.OrdinalIgnoreCase);
            var fingerprint = hasRuntime ? PlanProbeCache.BuildFingerprint(s, r.HardwarePlan, runtimeDir) : "";
            var cachedProbe = hasRuntime ? PlanProbeCache.LoadMatching(fingerprint) : null;

            if (!hasRuntime)
            {
                if (!dirHealthy && dirAction != null)
                {
                    AddEnvironmentRow("统一推理方案", detail, "需修复", dirAction);
                    return;
                }
                AddEnvironmentRow("统一推理方案", detail, "需修复", new RepairAction
                {
                    Id = "plan-runtime",
                    Title = "下载匹配官方 llama.cpp 运行时",
                    Description = "未在全盘及 runtimes 目录找到匹配当前硬件方案的 llama.cpp 运行时。",
                    Risk = RepairRisk.Safe,
                    IsRequired = true
                });
                return;
            }
            if (verifiedByProfile || string.Equals(_planProbePassedKey, runtimeKey, StringComparison.OrdinalIgnoreCase) || (cachedProbe != null && cachedProbe.Passed))
            {
                _planProbePassedKey = runtimeKey;
                AddEnvironmentRow("统一推理方案", detail, "正常", null);
                return;
            }
            if (string.Equals(_planProbeFailedKey, runtimeKey, StringComparison.OrdinalIgnoreCase) && _planProbeFailedAction != null)
            {
                var failDetail = string.IsNullOrWhiteSpace(_planProbeFailReason) ? detail : detail + "\r\n实测失败：" + _planProbeFailReason;
                AddEnvironmentRow("统一推理方案", failDetail, "需修复", _planProbeFailedAction);
                return;
            }
            if (cachedProbe != null && !cachedProbe.Passed)
            {
                var actionId = string.IsNullOrWhiteSpace(cachedProbe.FailureActionId) ? "plan-runtime" : cachedProbe.FailureActionId;
                var actionTitle = string.IsNullOrWhiteSpace(cachedProbe.FailureActionTitle) ? "修复统一推理方案" : cachedProbe.FailureActionTitle;
                var cachedAction = new RepairAction
                {
                    Id = actionId,
                    Title = actionTitle,
                    Risk = string.Equals(actionId, "plan-runtime", StringComparison.OrdinalIgnoreCase) ? RepairRisk.Safe : RepairRisk.AdministratorRequired,
                    IsRequired = true
                };
                var failDetail = string.IsNullOrWhiteSpace(cachedProbe.Summary) ? detail : detail + "\r\n实测失败：" + cachedProbe.Summary;
                AddEnvironmentRow("统一推理方案", failDetail, "需修复", cachedAction);
                return;
            }
            if (!r.HardwarePlan.AccelerationTentative)
            {
                AddEnvironmentRow("统一推理方案", detail, "正常", null);
                return;
            }
            AddEnvironmentRow("统一推理方案", detail, "待实测", null, new EnvironmentActionTag { PrimaryLabel = "未实测", IsUntestedPlan = true });
        }

        private void AddNvidiaDriverEnvironmentRow(EnvironmentSnapshot s)
        {
            var hasNvidia = s.HasNvidiaGpu || !string.IsNullOrEmpty(s.GpuName);
            if (!hasNvidia)
            {
                AddEnvironmentRow("NVIDIA 驱动", "当前主机未检测到 NVIDIA 显卡", "不适用", null);
                return;
            }

            var current = (s.NvidiaDriver ?? "").Trim();
            var latest = _latestNvidiaDriver != null ? _latestNvidiaDriver.Version : null;
            if (string.IsNullOrEmpty(current))
            {
                var detail = latest != null ? "未检测到已安装的 NVIDIA 驱动（官方最新 " + latest + "）" : "未检测到已安装的 NVIDIA 驱动";
                AddEnvironmentRow("NVIDIA 驱动", detail, "需修复", new RepairAction
                {
                    Id = "nvidia-driver-install",
                    Title = "下载并安装官方 NVIDIA 驱动",
                    Risk = RepairRisk.AdministratorRequired,
                    IsRequired = true
                }, null, "修复");
                return;
            }

            if (!string.IsNullOrEmpty(latest) && NvidiaDriverService.CompareVersions(latest, current) > 0)
            {
                AddEnvironmentRow("NVIDIA 驱动", "当前版本 " + current + "（官方最新 " + latest + "）", "可更新", new RepairAction
                {
                    Id = "nvidia-driver-update",
                    Title = "更新至官方最新 NVIDIA 驱动 " + latest,
                    Risk = RepairRisk.AdministratorRequired,
                    IsRequired = false
                }, null, "更新");
                return;
            }

            var okText = !string.IsNullOrEmpty(latest)
                ? "当前版本 " + current + "（已是最新 " + latest + "）"
                : "当前版本 " + current;
            AddEnvironmentRow("NVIDIA 驱动", okText, "正常", null);
        }

        private void AddFirewallEnvironmentRow(RepairAction action, RepairState state)
        {
            var repairAction = state.IsHealthy ? null : action;
            var tag = new EnvironmentActionTag
            {
                PrimaryAction = repairAction,
                PrimaryLabel = repairAction != null ? "修复" : "",
                IsFirewallRow = true
            };
            AddEnvironmentRow(action.Title, state.Detail, state.Status, repairAction, tag);
        }

        private sealed class EnvironmentRowView : Panel
        {
            public SelectableLabel NameBox;
            public SelectableTextBox ValueBox;
            public SelectableLabel StatusBox;
            public Panel ActionHost;
            public EnvironmentActionTag TagInfo;
            public bool IsLast;
        }

        private SelectableLabel CreateEnvHeaderLabel(string text)
        {
            return new SelectableLabel
            {
                Text = text,
                Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold),
                ForeColor = TextMuted,
                BackColor = SurfaceMuted
            };
        }

        private Button CreateEnvActionButton(string text, Color back, Color border, Color fore, int width, Func<Task> onClick)
        {
            var btn = new Button
            {
                Text = text,
                Size = new Size(width, S(26)),
                BackColor = back,
                ForeColor = fore,
                Font = new Font(Font.FontFamily, 8.75F, FontStyle.Bold),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Margin = new Padding(0)
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = ControlPaint.Dark(back, 0.03f);
            btn.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = CreateRoundRectPath(new Rectangle(0, 0, btn.Width - 1, btn.Height - 1), S(6)))
                using (var pen = new Pen(border, 1.5f))
                    e.Graphics.DrawPath(pen, path);
            };
            btn.Click += async (s, e) => { await onClick(); };
            return btn;
        }

        private void AddEnvironmentRow(string name, string value, string status, RepairAction action, EnvironmentActionTag customTag = null, string buttonLabelOverride = null)
        {
            var tag = customTag ?? new EnvironmentActionTag
            {
                PrimaryAction = action,
                PrimaryLabel = action != null ? (string.IsNullOrEmpty(buttonLabelOverride) ? "修复" : buttonLabelOverride) : ""
            };

            var row = new EnvironmentRowView
            {
                BackColor = Surface,
                TagInfo = tag
            };
            row.Paint += (s, e) =>
            {
                if (!row.IsLast)
                {
                    using (var pen = new Pen(Border))
                        e.Graphics.DrawLine(pen, 0, row.Height - 1, row.Width, row.Height - 1);
                }
            };

            var nameBox = new SelectableLabel
            {
                Text = name ?? "",
                Font = Font,
                ForeColor = TextPrimary,
                BackColor = Surface
            };

            var valBox = SelectableText();
            valBox.Text = string.IsNullOrEmpty(value) ? "-" : value;
            valBox.Font = Font;
            valBox.ForeColor = TextPrimary;
            valBox.BackColor = Surface;

            var healthy = status == "正常" || status == "监听正常" || status == "已就绪" || status == "已实测" || status == "已配置";
            var warning = status == "按需" || status == "CPU 模式" || status == "不适用" || status == "待实测" || status == "可更新" || status == "未配置（可选）" || status == "实例未启用";
            var statusBox = new SelectableLabel
            {
                Text = status ?? "",
                Font = new Font(Font, FontStyle.Bold),
                ForeColor = healthy ? Color.FromArgb(22, 128, 92) : warning ? Color.FromArgb(180, 83, 9) : Color.FromArgb(185, 28, 28),
                BackColor = Surface
            };

            var actionHost = new Panel { BackColor = Surface };
            row.NameBox = nameBox;
            row.ValueBox = valBox;
            row.StatusBox = statusBox;
            row.ActionHost = actionHost;
            PopulateEnvActionHost(row);

            row.Controls.Add(nameBox);
            row.Controls.Add(valBox);
            row.Controls.Add(statusBox);
            row.Controls.Add(actionHost);
            _envRows.Add(row);
            _envRowsHost.Controls.Add(row);
        }

        private void PopulateEnvActionHost(EnvironmentRowView row)
        {
            if (row == null || row.ActionHost == null) return;
            row.ActionHost.Controls.Clear();
            var tag = row.TagInfo;
            if (tag == null) return;

            var x = 0;
            if (tag.HasPrimaryButton)
            {
                var fill = tag.IsUntestedPlan ? Color.FromArgb(255, 247, 237)
                    : string.Equals(tag.PrimaryLabel, "更新", StringComparison.Ordinal) ? Color.FromArgb(236, 253, 245)
                    : Color.FromArgb(235, 242, 255);
                var border = tag.IsUntestedPlan ? Color.FromArgb(217, 119, 6)
                    : string.Equals(tag.PrimaryLabel, "更新", StringComparison.Ordinal) ? Color.FromArgb(5, 150, 105)
                    : Color.FromArgb(37, 99, 235);
                var w = tag.IsUntestedPlan ? S(72) : (tag.IsFirewallRow ? S(52) : S(64));
                var btn = CreateEnvActionButton(tag.PrimaryLabel, fill, border, border, w, async () =>
                {
                    if (tag.IsUntestedPlan) await RunUnifiedPlanProbeAsync(row);
                    else if (tag.PrimaryAction != null) await HandleEnvironmentActionAsync(tag.PrimaryAction);
                });
                btn.Location = new Point(x, 0);
                row.ActionHost.Controls.Add(btn);
                x += w + S(6);
            }
            if (tag.IsFirewallRow)
            {
                var resetBtn = CreateEnvActionButton("重置局域网", Color.FromArgb(241, 245, 249), Color.FromArgb(100, 116, 139), TextPrimary, S(88), ResetLanFirewallAsync);
                resetBtn.Location = new Point(x, 0);
                row.ActionHost.Controls.Add(resetBtn);
            }
        }

        private void LayoutEnvironmentRows(int tableW)
        {
            if (_envRowsHost == null || _envTableHeader == null) return;
            var width = Math.Max(S(500), tableW);
            var col0W = S(156);
            foreach (var row in _envRows)
            {
                var pref0 = row.NameBox.GetPreferredSize(Size.Empty);
                col0W = Math.Max(col0W, pref0.Width + S(24));
            }
            var col3W = S(168);
            var col2W = S(104);
            var col1W = Math.Max(S(200), width - col0W - col2W - col3W);

            var col1X = col0W + S(4);
            var col2X = col0W + col1W + S(4);
            var col3X = col0W + col1W + col2W + S(6);

            if (_envColHdr0 != null)
            {
                var hy = Math.Max(S(4), (_envTableHeader.Height - _envColHdr0.Height) / 2);
                _envColHdr0.Location = new Point(S(8), hy);
                _envColHdr1.Location = new Point(col1X, hy);
                _envColHdr2.Location = new Point(col2X, hy);
                _envColHdr3.Location = new Point(col3X, hy);
            }

            var y = 0;
            var valTextW = Math.Max(S(140), col1W - S(20));
            _envRowsHost.SuspendLayout();
            foreach (var row in _envRows)
            {
                var measured = TextRenderer.MeasureText(
                    string.IsNullOrEmpty(row.ValueBox.Text) ? "A" : row.ValueBox.Text,
                    row.ValueBox.Font,
                    new Size(valTextW, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
                var valH = Math.Max(S(20), measured.Height + S(4));
                var rowH = Math.Max(S(38), valH + S(14));

                row.Bounds = new Rectangle(0, y, width, rowH);
                row.NameBox.Location = new Point(S(8), Math.Max(S(4), (rowH - row.NameBox.Height) / 2));
                row.ValueBox.Bounds = new Rectangle(col1X, Math.Max(S(4), (rowH - valH) / 2), valTextW, valH);
                row.StatusBox.Location = new Point(col2X, Math.Max(S(4), (rowH - row.StatusBox.Height) / 2));

                var btnTop = Math.Max(S(4), (rowH - S(26)) / 2);
                row.ActionHost.Bounds = new Rectangle(col3X, btnTop, Math.Max(S(100), width - col3X), S(28));
                y += rowH;
            }
            _envRowsHost.Width = width;
            _envRowsHost.Height = Math.Max(S(60), y);
            _envRowsHost.ResumeLayout(true);
            _envRowsHost.Invalidate(true);
        }

        private async Task RunUnifiedPlanProbeAsync(EnvironmentRowView row, bool silent = false)
        {
            if (_planProbeInFlight) return;
            if (_lastSnapshot == null || _lastFeasibility == null) { await ScanAsync(); return; }

            var plan = _lastFeasibility.HardwarePlan;
            var runtimeDir = AutoDeploymentResolver.FindMatchingRuntimeDirectory(plan, CollectKnownRuntimeHints(_lastSnapshot));
            if (string.IsNullOrEmpty(runtimeDir))
            {
                _planProbeFailedKey = "|" + plan.Backend;
                _planProbeFailReason = "未找到匹配官方 llama.cpp 运行时";
                _planProbeFailedAction = new RepairAction { Id = "plan-runtime", Title = "下载匹配官方 llama.cpp 运行时", Risk = RepairRisk.Safe, IsRequired = true };
                await ScanAsync();
                return;
            }

            _planProbeInFlight = true;
            if (row != null && row.StatusBox != null)
            {
                row.StatusBox.Text = "实测中…";
                row.StatusBox.ForeColor = Accent;
            }

            try
            {
                var exePath = Path.Combine(runtimeDir, "llama-server.exe");
                var probe = await Task.Run(() => ProbeRuntimeDevices(exePath, plan.Backend));
                var runtimeKey = runtimeDir + "|" + plan.Backend;
                var fingerprint = PlanProbeCache.BuildFingerprint(_lastSnapshot, plan, runtimeDir);
                if (probe.Passed)
                {
                    _planProbePassedKey = runtimeKey;
                    _planProbeFailedKey = null;
                    _planProbeFailReason = null;
                    _planProbeFailedAction = null;
                    PlanProbeCache.Save(new PlanProbeCacheEntry
                    {
                        Fingerprint = fingerprint,
                        Passed = true,
                        Summary = probe.Summary
                    });
                    UpdatePlanRowUi("正常", "", null, false);
                    if (!silent)
                    {
                        MessageBox.Show("统一推理方案实测通过！\r\n\r\n后端：" + plan.BackendLabel + "\r\n检测输出：" + probe.Summary, "实测通过", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
                else
                {
                    _planProbePassedKey = null;
                    _planProbeFailedKey = runtimeKey;
                    _planProbeFailReason = probe.Summary;
                    _planProbeFailedAction = probe.SuggestedRepair;
                    PlanProbeCache.Save(new PlanProbeCacheEntry
                    {
                        Fingerprint = fingerprint,
                        Passed = false,
                        Summary = probe.Summary,
                        FailureActionId = probe.SuggestedRepair != null ? probe.SuggestedRepair.Id : null,
                        FailureActionTitle = probe.SuggestedRepair != null ? probe.SuggestedRepair.Title : null
                    });
                    UpdatePlanRowUi("需修复", "修复", probe.SuggestedRepair, false);
                    if (!silent)
                    {
                        MessageBox.Show("统一推理方案实测未通过：\r\n" + probe.Summary + "\r\n\r\n请点击该行右侧“修复”按钮进行处理。", "实测未通过", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
            finally
            {
                _planProbeInFlight = false;
            }
        }

        private sealed class PlanProbeOutcome
        {
            public bool Passed;
            public string Summary;
            public RepairAction SuggestedRepair;
        }

        private static PlanProbeOutcome ProbeRuntimeDevices(string exePath, InferenceBackend backend)
        {
            if (!File.Exists(exePath))
            {
                return new PlanProbeOutcome
                {
                    Passed = false,
                    Summary = "未找到 llama-server.exe",
                    SuggestedRepair = new RepairAction { Id = "plan-runtime", Title = "下载匹配官方 llama.cpp 运行时", Risk = RepairRisk.Safe, IsRequired = true }
                };
            }

            string output;
            int code;
            if (!TryRunToolCapture(exePath, "--list-devices", 15000, out code, out output))
            {
                return new PlanProbeOutcome
                {
                    Passed = false,
                    Summary = "无法启动 llama-server.exe",
                    SuggestedRepair = new RepairAction { Id = "plan-runtime", Title = "重新获取官方 llama.cpp 运行时", Risk = RepairRisk.Safe, IsRequired = true }
                };
            }

            if (code != 0 && output.IndexOf("invalid argument", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                TryRunToolCapture(exePath, "--version", 10000, out code, out output);
            }

            if (code == -1073741515 || output.IndexOf("vcruntime", StringComparison.OrdinalIgnoreCase) >= 0 || output.IndexOf("msvcp", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new PlanProbeOutcome
                {
                    Passed = false,
                    Summary = "缺少 Microsoft Visual C++ 运行库（错误码 " + code + "）",
                    SuggestedRepair = new RepairAction { Id = "vc-runtime", Title = "修复 Visual C++ Runtime", Risk = RepairRisk.AdministratorRequired, IsRequired = true }
                };
            }

            if (code != 0)
            {
                var isDriverErr = output.IndexOf("cuda", StringComparison.OrdinalIgnoreCase) >= 0 || output.IndexOf("driver", StringComparison.OrdinalIgnoreCase) >= 0 || output.IndexOf("vulkan", StringComparison.OrdinalIgnoreCase) >= 0;
                return new PlanProbeOutcome
                {
                    Passed = false,
                    Summary = string.IsNullOrWhiteSpace(output) ? "退出码 " + code : FirstImportantLine(output),
                    SuggestedRepair = isDriverErr && backend == InferenceBackend.Cuda
                        ? new RepairAction { Id = "nvidia-driver-update", Title = "更新官方 NVIDIA 驱动", Risk = RepairRisk.AdministratorRequired, IsRequired = true }
                        : new RepairAction { Id = "plan-runtime", Title = "重新获取官方 llama.cpp 运行时", Risk = RepairRisk.Safe, IsRequired = true }
                };
            }

            if (backend == InferenceBackend.Cuda && output.IndexOf("CUDA", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return new PlanProbeOutcome
                {
                    Passed = false,
                    Summary = "llama-server 未识别到可用的 CUDA 设备",
                    SuggestedRepair = new RepairAction { Id = "nvidia-driver-update", Title = "修复/更新 NVIDIA 驱动", Risk = RepairRisk.AdministratorRequired, IsRequired = true }
                };
            }

            if (backend == InferenceBackend.Vulkan && output.IndexOf("Vulkan", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return new PlanProbeOutcome
                {
                    Passed = false,
                    Summary = "llama-server 未识别到可用的 Vulkan 设备",
                    SuggestedRepair = new RepairAction { Id = "plan-runtime", Title = "重新获取官方 llama.cpp 运行时", Risk = RepairRisk.Safe, IsRequired = true }
                };
            }

            return new PlanProbeOutcome { Passed = true, Summary = FirstImportantLine(output) };
        }

        private static bool TryRunToolCapture(string exePath, string arguments, int timeoutMs, out int exitCode, out string output)
        {
            exitCode = -1;
            output = "";
            try
            {
                var psi = new ProcessStartInfo(exePath, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(exePath)
                };
                using (var process = Process.Start(psi))
                {
                    var stdout = process.StandardOutput.ReadToEndAsync();
                    var stderr = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(timeoutMs))
                    {
                        try { process.Kill(); } catch { }
                        output = "设备枚举超时";
                        return true;
                    }
                    exitCode = process.ExitCode;
                    output = (stdout.Result + "\r\n" + stderr.Result).Trim();
                    return true;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return false;
            }
        }

        private static string FirstImportantLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "设备探测正常";
            foreach (var raw in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();
                if (!string.IsNullOrEmpty(line)) return line.Length > 180 ? line.Substring(0, 180) + "..." : line;
            }
            return "设备探测正常";
        }

        private void UpdatePlanRowUi(string status, string actionLabel, RepairAction action, bool isUntested)
        {
            foreach (var row in _envRows)
            {
                if (!string.Equals(row.NameBox.Text, "统一推理方案", StringComparison.Ordinal)) continue;
                var healthy = status == "正常";
                row.StatusBox.Text = status;
                row.StatusBox.ForeColor = healthy ? Color.FromArgb(22, 128, 92) : isUntested ? Color.FromArgb(180, 83, 9) : Color.FromArgb(185, 28, 28);
                row.TagInfo = new EnvironmentActionTag { PrimaryAction = action, PrimaryLabel = actionLabel ?? "", IsUntestedPlan = isUntested };
                PopulateEnvActionHost(row);
                LayoutEnvironmentRows(Math.Max(S(520), _envRowsHost.Width));
                break;
            }
        }

        private async Task HandleEnvironmentActionAsync(RepairAction action)
        {
            if (action.Id == "plan-runtime")
            {
                try
                {
                    await DownloadOfficialRuntimeAsync();
                    _planProbeFailedKey = null;
                    _planProbeFailReason = null;
                    _planProbeFailedAction = null;
                    await ScanAsync();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("获取官方运行时失败：" + ex.Message, "修复失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return;
            }
            if (action.Id == "nvidia-driver-install" || action.Id == "nvidia-driver-update" || action.Id == "nvidia-driver" || action.Id == "driver")
            {
                await InstallOrUpdateNvidiaDriverAsync(action.Id == "nvidia-driver-update");
                return;
            }
            if (action.Id == "vc-runtime")
            {
                await RepairVcRuntimeAsync();
                return;
            }
            var state = _repairExecutor.Inspect(action, _lastSnapshot, _activeProfile);
            if (state.IsHealthy) { MessageBox.Show("当前状态正常，无需修复。"); return; }
            if (action.Id == "git" || action.Id == "python")
            {
                if (_toolInstallInFlight) { MessageBox.Show("当前已有工具正在下载或解压安装，请稍候。"); return; }
                var isGit = action.Id == "git";
                var toolName = isGit ? "Git (MinGit 便携版)" : "Python (Windows embeddable 便携版)";
                var targetDir = Path.Combine(DeploymentPaths.Tools, isGit ? "git" : "python");
                var fallbackUrl = isGit ? "https://git-scm.com/download/win" : "https://www.python.org/downloads/windows/";
                var prompt = "检测到 " + (isGit ? "git.exe" : "python.exe") + " 未安装。\r\n\r\n" +
                    "是否由 LocalModel Studio 从官方来源自动下载、校验并解压安装 " + toolName + "？\r\n" +
                    "安装目录：" + targetDir + "\r\n\r\n" +
                    "• “是”——自动下载解压安装（无需管理员权限，不污染系统 PATH）\r\n" +
                    "• “否”——打开官方安装下载页\r\n" +
                    "• “取消”——暂不操作";
                var answer = MessageBox.Show(prompt, "自动安装 " + toolName, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel) return;
                if (answer == DialogResult.No)
                {
                    Process.Start(new ProcessStartInfo(fallbackUrl) { UseShellExecute = true });
                    return;
                }

                _toolInstallInFlight = true;
                if (_envRescanButton != null) _envRescanButton.Enabled = false;
                var needRescanOnFailure = false;
                try
                {
                    _headline.Text = "正在自动下载并安装 " + toolName + "…";
                    _summary.Text = "正在查询官方最新正式发布…";
                    var installer = new OfficialToolInstaller();
                    Action<string, int> onProgress = (stage, pct) =>
                    {
                        if (!IsDisposed && IsHandleCreated)
                        {
                            BeginInvoke((Action)(() =>
                            {
                                _summary.Text = stage + "（" + pct + "%）";
                            }));
                        }
                    };
                    var installed = isGit
                        ? await installer.InstallGitAsync(onProgress, CancellationToken.None)
                        : await installer.InstallPythonAsync(onProgress, CancellationToken.None);

                    await ScanAsync();
                    MessageBox.Show(
                        toolName + " 已下载解压并安装成功！\r\n\r\n版本：" + installed.Version + "\r\n路径：" + installed.ExecutablePath,
                        "安装成功",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    needRescanOnFailure = true;
                    MessageBox.Show("自动安装失败：" + ex.Message + "\r\n\r\n可点击“否”跳转官方下载页手动安装。", "安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    _toolInstallInFlight = false;
                    if (_envRescanButton != null) _envRescanButton.Enabled = true;
                }
                if (needRescanOnFailure) await ScanAsync();
                return;
            }
            if (action.Id == "firewall") { await RepairManagedFirewallAsync(); await ScanAsync(); return; }
            if (action.Risk == RepairRisk.Safe && state.CanRunNow) { MessageBox.Show(_repairExecutor.ExecuteSafe(action), "修复完成"); await ScanAsync(); return; }
            MessageBox.Show(state.Detail + "\r\n\r\n该项目涉及人工判断、官方安装程序或系统权限，管理器不会静默执行。", "需要人工处理", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private async Task InstallOrUpdateNvidiaDriverAsync(bool isUpdate)
        {
            if (_driverInstallInFlight) { MessageBox.Show("正在下载或安装 NVIDIA 驱动，请稍候。"); return; }
            _driverInstallInFlight = true;
            if (_envRescanButton != null) _envRescanButton.Enabled = false;
            var rescanAfter = true;
            try
            {
                _headline.Text = "正在查询官方 NVIDIA 驱动信息…";
                var gpuQuery = _lastSnapshot != null && !string.IsNullOrEmpty(_lastSnapshot.GpuName)
                    ? _lastSnapshot.GpuName
                    : (_lastSnapshot != null ? _lastSnapshot.DisplayAdapterName : "");
                var info = _latestNvidiaDriver ?? await NvidiaDriverService.GetLatestWhqlDriverAsync(gpuQuery, CancellationToken.None);
                if (info == null)
                    throw new InvalidOperationException("未能从 NVIDIA 官方渠道解析当前显卡的最新 WHQL 驱动。");

                var title = isUpdate ? "更新官方 NVIDIA 驱动" : "下载并安装官方 NVIDIA 驱动";
                var msg = (isUpdate ? "检测到可用的更新版本：" : "将下载并安装官方 NVIDIA WHQL 驱动：") +
                    "\r\n\r\n版本：" + info.Version +
                    (string.IsNullOrEmpty(info.FileSizeText) ? "" : "\r\n大小：" + info.FileSizeText) +
                    "\r\n来源：" + info.DownloadUrl +
                    "\r\n\r\n安装驱动需要系统 UAC 管理员权限，下载与安装完成后将自动重新检测环境。是否继续？";
                if (MessageBox.Show(msg, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    rescanAfter = false;
                    return;
                }

                var installerPath = await NvidiaDriverService.DownloadInstallerAsync(info, (stage, pct) =>
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((Action)(() => { _summary.Text = stage + "（" + pct + "%）"; }));
                    }
                }, CancellationToken.None);

                _headline.Text = "正在启动 NVIDIA 官方安装程序…";
                _summary.Text = "请在弹出的系统安装界面或 UAC 提示中确认安装，完成后将自动重新扫描。";
                using (var process = Process.Start(new ProcessStartInfo(installerPath) { UseShellExecute = true }))
                {
                    if (process != null) await Task.Run(() => process.WaitForExit());
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("NVIDIA 驱动处理失败：" + ex.Message, "驱动安装失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _driverInstallInFlight = false;
                if (_envRescanButton != null) _envRescanButton.Enabled = true;
            }
            if (rescanAfter) await ScanAsync();
        }

        private async Task RepairVcRuntimeAsync()
        {
            var answer = MessageBox.Show(
                "检测到运行库可能缺失 Microsoft Visual C++ x64 Redistributable。\r\n\r\n是否下载并运行微软官方安装包 vc_redist.x64.exe？（需要 UAC 权限，完成后将自动重新检测）",
                "安装 Visual C++ Runtime",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;

            try
            {
                var dir = Path.Combine(DeploymentPaths.ProjectRoot, "downloads", "drivers");
                Directory.CreateDirectory(dir);
                var dest = Path.Combine(dir, "vc_redist.x64.exe");
                using (var downloader = new ResumableDownloader())
                {
                    var reporter = new Progress<DownloadProgress>(p => BeginInvoke((Action)(() => { _summary.Text = "下载 vc_redist.x64.exe（" + p.Percentage + "%）"; })));
                    await downloader.DownloadSignedInstallerAsync(
                        new Uri("https://aka.ms/vs/17/release/vc_redist.x64.exe"),
                        dest,
                        1,
                        "Microsoft",
                        reporter,
                        CancellationToken.None);
                }
                using (var process = Process.Start(new ProcessStartInfo(dest) { UseShellExecute = true }))
                {
                    if (process != null) await Task.Run(() => process.WaitForExit());
                }
                _planProbeFailedKey = null;
                _planProbeFailReason = null;
                _planProbeFailedAction = null;
            }
            catch (Exception ex)
            {
                MessageBox.Show("Visual C++ Runtime 安装失败：" + ex.Message, "修复失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            await ScanAsync();
        }

        private async Task ResetLanFirewallAsync()
        {
            var answer = MessageBox.Show(
                "将通过 UAC 清除 LocalModel Studio 在 Windows 防火墙中创建的所有局域网入站规则，并将当前实例重置为仅监听本机 127.0.0.1。\r\n\r\n是否继续？",
                "重置局域网配置",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;

            try
            {
                await new FirewallManager().ResetLanRulesAsync();
                if (_activeProfile != null && _activeProfile.AllowLan)
                {
                    _activeProfile.AllowLan = false;
                    new DeploymentBuilder().Save(_activeProfile);
                }
                if (_deployLan != null) _deployLan.Checked = false;
                UpdateEndpointBadge();
                MessageBox.Show("已清理局域网防火墙规则并恢复默认本机监听（127.0.0.1）。", "重置局域网完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("重置局域网失败：" + ex.Message, "重置失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            await ScanAsync();
        }

        private void RenderRepairPlan()
        {
            if (_repairGrid.Columns.Count == 0) return;
            _repairGrid.Rows.Clear();
            if (_lastSnapshot == null) return;
            _repairPlan = new EnvironmentRepairPlanner().Create(_lastSnapshot, _lastFeasibility);
            var healthy = 0;
            foreach (var item in _repairPlan.Actions)
            {
                var state = _repairExecutor.Inspect(item, _lastSnapshot, _activeProfile);
                var index = _repairGrid.Rows.Add(item.IsRequired ? "是" : "可选", state.Status, item.Title, RiskText(item.Risk), state.Detail);
                _repairGrid.Rows[index].Tag = item;
                _repairGrid.Rows[index].Cells[1].Style.ForeColor = state.IsHealthy ? Color.FromArgb(5, 150, 105) : Color.FromArgb(220, 38, 38);
                if (state.IsHealthy) healthy++;
            }
            _repairStatus.Text = "检测完成：" + healthy + "/" + _repairPlan.Actions.Count + " 项正常或无需处理";
        }

        private async Task RepairAllSafeAsync()
        {
            if (_lastSnapshot == null) { await ScanAsync(); return; }
            var changed = new List<string>();
            foreach (var action in _repairPlan.Actions)
            {
                var state = _repairExecutor.Inspect(action, _lastSnapshot, _activeProfile);
                if (action.Risk == RepairRisk.Safe && state.CanRunNow)
                {
                    _repairExecutor.ExecuteSafe(action);
                    changed.Add(action.Title);
                }
            }
            await ScanAsync();
            MessageBox.Show(changed.Count == 0 ? "没有需要执行的安全修复项。" : "已完成：\r\n• " + string.Join("\r\n• ", changed), "安全修复", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void RenderModelCatalog()
        {
            if (_lastSnapshot == null) return;
            try
            {
                var path = Path.Combine(DeploymentPaths.ProjectRoot, "catalogs", "models.json");
                var service = new ModelCatalogService();
                var catalog = service.Load(path);
                RenderModelRecommendations(service.Recommend(catalog, _lastSnapshot));
                _catalogStatus.ForeColor = TextMuted;
                _catalogStatus.Text = "已加载 " + catalog.Models.Count + " 个目录条目，根据当前硬件找到 " + _modelRecommendations.Count + " 个可行选项。未经验证的来源不会启用下载。";
                var ignored = RefreshDownloadedStatesAsync();
            }
            catch (Exception ex)
            {
                _allModelRecommendations = new List<ModelRecommendation>();
                _catalogStatus.Text = "基础模型清单不可用，已切换为本地 GGUF 扫描：" + ex.Message;
                _catalogStatus.ForeColor = Color.FromArgb(180, 83, 9);
                var ignored = RefreshDownloadedStatesAsync();
            }
        }

        private void RenderModelRecommendations(List<ModelRecommendation> recommendations)
        {
            _allModelRecommendations = recommendations;
            ApplyModelTypeFilter();
        }

        private static bool IsCatalogPlaceholderOnly(ModelEntry model)
        {
            if (model == null) return true;
            if (model.IsDownloadEnabled || model.RequiresAuthentication) return false;
            if (model.DownloadUrls == null || model.DownloadUrls.Count == 0) return true;
            var url = model.DownloadUrls[0] ?? "";
            return url.StartsWith("catalog-placeholder://", StringComparison.OrdinalIgnoreCase)
                || string.Equals(model.SourceTier, "LocalAudited", StringComparison.OrdinalIgnoreCase);
        }

        private void ApplyModelTypeFilter()
        {
            var selected = _modelTypeFilter.SelectedItem == null ? "全部" : _modelTypeFilter.SelectedItem.ToString();
            var key = selected == "指令/对齐" ? "Aligned" : selected == "推理" ? "Reasoning" : selected == "编程" ? "Coding" : selected == "中文优先" ? "Chinese" : selected;
            var installedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (_installedModelGrid != null)
            {
                foreach (DataGridViewRow r in _installedModelGrid.Rows)
                {
                    var p = r.Tag as DeploymentProfile;
                    if (p != null && !string.IsNullOrWhiteSpace(p.ModelPath))
                        installedFileNames.Add(Path.GetFileName(p.ModelPath));
                }
            }
            var candidates = new List<ModelRecommendation>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in _allModelRecommendations) { var identity = item.Model.FileName ?? item.Model.Id ?? item.Model.DisplayName; if (seen.Add(identity)) candidates.Add(item); }
            foreach (var item in _localModelRecommendations) { var identity = item.Model.FileName ?? item.Model.Id ?? item.Model.DisplayName; if (seen.Add(identity)) candidates.Add(item); }
            candidates = candidates.FindAll(x =>
                !_availableModelPaths.ContainsKey(ModelStateKey(x.Model))
                && (string.IsNullOrWhiteSpace(x.Model.FileName) || !installedFileNames.Contains(x.Model.FileName))
                && !IsCatalogPlaceholderOnly(x.Model));
            _modelRecommendations = key == "全部" ? candidates : candidates.FindAll(x => x.Model.ModelTypes != null && x.Model.ModelTypes.Exists(t => string.Equals(t, key, StringComparison.OrdinalIgnoreCase)));
            _modelGrid.Rows.Clear();
            foreach (var item in _modelRecommendations)
            {
                var stateKey = ModelStateKey(item.Model);
                var available = _availableModelPaths.ContainsKey(stateKey);
                string observed;
                var status = _downloadStates.TryGetValue(stateKey, out observed) ? observed : available ? "已下载" : item.Model.RequiresAuthentication ? "需要登录/许可" : (item.Model.IsDownloadEnabled ? "可下载" : "待完成来源审计");
                var reasonText = string.Join(" ", item.Reasons.ToArray()) + " " + item.Model.CompatibilityNotes;
                var row = _modelGrid.Rows.Add(false, item.Score, item.Model.DisplayName, SourceTierText(item.Model.SourceTier), ModelTypeText(item.Model.ModelTypes), item.Model.Quantization, (item.Model.SizeBytes / 1073741824.0).ToString("0.00") + " GiB", status, reasonText.Trim());
                _modelGrid.Rows[row].Tag = item.Model;
                _modelGrid.Rows[row].Cells[8].ToolTipText = reasonText.Trim();
                if (!item.Model.IsDownloadEnabled || available) _modelGrid.Rows[row].Cells[0].ReadOnly = true;
            }
            if (_onlineModelsPage != null) _onlineModelsPage.Text = "在线获取（" + _modelRecommendations.Count + "）";
            if (candidates.Count > 0) _downloadStatus.Text = "类型筛选：" + selected + "，当前显示 " + _modelRecommendations.Count + " 个模型";
            AdjustOnlineModelGridColumns();
        }

        private static string ModelTypeText(List<string> types)
        {
            if (types == null) return "未分类";
            var names = new List<string>();
            foreach (var type in types)
            {
                if (type == "Aligned") names.Add("指令/对齐");
                else if (type == "Uncensored") names.Add("Uncensored");
                else if (type == "Reasoning") names.Add("推理");
                else if (type == "Coding") names.Add("编程");
                else if (type == "Chinese") names.Add("中文");
            }
            return names.Count == 0 ? "通用" : string.Join("/", names.ToArray());
        }

        private async Task DiscoverOnlineModelsAsync()
        {
            await DiscoverOnlineModelsAsync(false);
        }

        private async Task DiscoverOnlineModelsAsync(bool silentIfOffline)
        {
            if (_discoverInFlight) return;
            if (_lastSnapshot == null) { await ScanAsync(); if (_lastSnapshot == null) return; }
            _discoverInFlight = true;
            _onlineDiscoveryStarted = true;
            _catalogStatus.ForeColor = TextMuted;
            _catalogStatus.Text = "正在从 https://huggingface.co/ 实时搜索开源 GGUF，并按首页硬件性能排序…";
            try
            {
                var local = new ModelCatalogService().Load(Path.Combine(DeploymentPaths.ProjectRoot, "catalogs", "models.json"));
                var discovery = new HuggingFaceDiscoveryService();
                var remote = await discovery.DiscoverAsync(_lastSnapshot);
                var merged = new ModelCatalog();
                foreach (var item in local.Models) merged.Models.Add(item);
                foreach (var item in remote) if (!merged.Models.Exists(x => string.Equals(x.FileName, item.FileName, StringComparison.OrdinalIgnoreCase))) merged.Models.Add(item);
                var recommendations = new ModelCatalogService().Recommend(merged, _lastSnapshot);
                RenderModelRecommendations(recommendations);
                await RefreshDownloadedStatesAsync();
                _catalogStatus.Text = "已从 Hugging Face 搜索发现 " + remote.Count + " 个在线模型，结合首页硬件方案排序共显示 " + _modelRecommendations.Count + " 项。" + (discovery.Errors.Count > 0 ? "（" + discovery.Errors.Count + " 个条目已跳过）" : "");
            }
            catch (Exception ex)
            {
                if (!silentIfOffline)
                {
                    _catalogStatus.Text = "Hugging Face 联网搜索失败，已保留本地目录：" + ex.Message;
                    _catalogStatus.ForeColor = Color.FromArgb(185, 28, 28);
                }
            }
            finally
            {
                _discoverInFlight = false;
            }
        }

        private void ConfigureSelectAllHeader(DataGridView grid)
        {
            if (grid == null || !grid.Columns.Contains("Selected")) return;
            var col = grid.Columns["Selected"];
            col.HeaderText = "选择";
            col.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
            grid.CellPainting += (s, e) =>
            {
                if (e.RowIndex != -1 || e.ColumnIndex != col.Index) return;
                e.PaintBackground(e.CellBounds, false);
                var anyCheckable = false;
                var allChecked = true;
                foreach (DataGridViewRow row in grid.Rows)
                {
                    if (row.Cells[col.Index].ReadOnly) continue;
                    anyCheckable = true;
                    if (!Convert.ToBoolean(row.Cells[col.Index].Value ?? false))
                    {
                        allChecked = false;
                        break;
                    }
                }
                var checkState = !anyCheckable
                    ? System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedDisabled
                    : (allChecked ? System.Windows.Forms.VisualStyles.CheckBoxState.CheckedNormal : System.Windows.Forms.VisualStyles.CheckBoxState.UncheckedNormal);
                var glyph = CheckBoxRenderer.GetGlyphSize(e.Graphics, checkState);
                var gx = e.CellBounds.Left + S(6);
                var gy = e.CellBounds.Top + Math.Max(2, (e.CellBounds.Height - glyph.Height) / 2);
                CheckBoxRenderer.DrawCheckBox(e.Graphics, new Point(gx, gy), checkState);

                var textRect = new Rectangle(gx + glyph.Width + S(4), e.CellBounds.Top, Math.Max(10, e.CellBounds.Right - (gx + glyph.Width + S(4))), e.CellBounds.Height);
                TextRenderer.DrawText(e.Graphics, "选择", grid.ColumnHeadersDefaultCellStyle.Font ?? grid.Font, textRect, grid.ColumnHeadersDefaultCellStyle.ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                e.Handled = true;
            };
            grid.ColumnHeaderMouseClick += (s, e) =>
            {
                if (e.ColumnIndex != col.Index) return;
                if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                grid.EndEdit();
                if (grid.CurrentCell != null && grid.CurrentCell.ColumnIndex == col.Index)
                {
                    grid.CurrentCell = null;
                }
                var anyUnchecked = false;
                foreach (DataGridViewRow row in grid.Rows)
                {
                    if (!row.Cells[col.Index].ReadOnly && !Convert.ToBoolean(row.Cells[col.Index].Value ?? false))
                    {
                        anyUnchecked = true;
                        break;
                    }
                }
                foreach (DataGridViewRow row in grid.Rows)
                {
                    if (!row.Cells[col.Index].ReadOnly) row.Cells[col.Index].Value = anyUnchecked;
                }
                grid.InvalidateColumn(col.Index);
            };
            grid.CellValueChanged += (s, e) => { if (e.ColumnIndex == col.Index) grid.InvalidateCell(col.Index, -1); };
            grid.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (grid.IsCurrentCellDirty && grid.CurrentCell != null && grid.CurrentCell.ColumnIndex == col.Index)
                {
                    grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
                }
            };
        }

        private void UpdateDownloadControlStates()
        {
            var isPaused = _downloadPausedModels != null && _downloadPausedModels.Count > 0 && !_downloadRunning;
            var canStart = !_downloadRunning && !isPaused;
            var canManage = _downloadRunning || isPaused;
            if (_downloadStartButton != null)
            {
                _downloadStartButton.Enabled = canStart;
                _downloadStartButton.BackColor = canStart ? Accent : Color.FromArgb(229, 231, 235);
                _downloadStartButton.ForeColor = canStart ? Color.White : TextMuted;
            }
            if (_downloadPauseButton != null)
            {
                _downloadPauseButton.Enabled = canManage;
                _downloadPauseButton.Text = isPaused ? "继续下载" : "暂停下载";
                _downloadPauseButton.BackColor = !canManage
                    ? Color.FromArgb(229, 231, 235)
                    : (isPaused ? Color.FromArgb(22, 128, 92) : Color.FromArgb(217, 119, 6));
                _downloadPauseButton.ForeColor = canManage ? Color.White : TextMuted;
            }
            if (_downloadCancelButton != null)
            {
                _downloadCancelButton.Enabled = canManage;
                _downloadCancelButton.BackColor = canManage ? Color.FromArgb(185, 28, 28) : Color.FromArgb(229, 231, 235);
                _downloadCancelButton.ForeColor = canManage ? Color.White : TextMuted;
            }
        }

        private async Task TogglePauseResumeDownloadAsync()
        {
            if (_downloadRunning && _downloadCancellation != null)
            {
                _downloadPauseRequested = true;
                _downloadCancelRequested = false;
                if (_downloadPauseButton != null) _downloadPauseButton.Enabled = false;
                _downloadStatus.Text = "正在暂停并保存已下载分片…";
                _downloadCancellation.Cancel();
                return;
            }
            if (!_downloadRunning && _downloadPausedModels != null && _downloadPausedModels.Count > 0 && !string.IsNullOrWhiteSpace(_downloadPausedDir))
            {
                var remaining = new List<ModelEntry>(_downloadPausedModels);
                var dir = _downloadPausedDir;
                _downloadPausedModels = null;
                await RunDownloadQueueAsync(remaining, dir);
            }
        }

        private async Task CancelDownloadAsync()
        {
            if (_downloadRunning && _downloadCancellation != null)
            {
                _downloadCancelRequested = true;
                _downloadPauseRequested = false;
                if (_downloadPauseButton != null) _downloadPauseButton.Enabled = false;
                if (_downloadCancelButton != null) _downloadCancelButton.Enabled = false;
                _downloadStatus.Text = "正在取消下载…";
                _downloadCancellation.Cancel();
                return;
            }
            if (_downloadPausedModels != null && _downloadPausedModels.Count > 0)
            {
                foreach (var target in _downloadActiveTargets) ResumableDownloader.DeletePartialFiles(target);
                _downloadActiveTargets.Clear();
                _downloadPausedModels = null;
                _downloadPausedDir = null;
                _downloadPauseRequested = false;
                _downloadCancelRequested = false;
                _downloadProgress.Value = 0;
                await RefreshDownloadedStatesAsync();
                _downloadStatus.Text = "已取消下载并清理未完成分片";
                UpdateDownloadControlStates();
            }
        }

        private async Task DownloadSelectedModelsAsync()
        {
            if (_downloadRunning || (_downloadPausedModels != null && _downloadPausedModels.Count > 0))
            {
                MessageBox.Show("当前已有下载或暂停中的任务，请点击“继续下载”或“取消下载”。");
                return;
            }
            _modelGrid.EndEdit();
            var selected = new List<ModelEntry>();
            foreach (DataGridViewRow row in _modelGrid.Rows)
                if (Convert.ToBoolean(row.Cells[0].Value ?? false) && row.Tag is ModelEntry) selected.Add((ModelEntry)row.Tag);
            if (selected.Count == 0) { MessageBox.Show("请先勾选至少一个可下载模型。"); return; }
            foreach (var model in selected)
                if (!model.IsDownloadEnabled || model.DownloadUrls == null || model.DownloadUrls.Count == 0) { MessageBox.Show(model.DisplayName + " 尚未完成来源和哈希审计，不能下载。", "下载已禁用", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            string models;
            try { models = Path.GetFullPath(_downloadPath.Text.Trim()); } catch (Exception ex) { MessageBox.Show("下载目录无效：" + ex.Message); return; }
            if (string.IsNullOrWhiteSpace(_downloadPath.Text)) { MessageBox.Show("请选择下载目录。"); return; }
            var required = 0L;
            foreach (var model in selected) if (!File.Exists(Path.Combine(models, model.FileName))) required += model.SizeBytes;
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(models));
                if (drive.AvailableFreeSpace < required + Math.Min(required / 20, 2147483648L))
                {
                    MessageBox.Show("目标磁盘空间不足。需要约 " + (required / 1073741824.0).ToString("0.00") + " GiB，并需保留下载临时空间。", "空间不足", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
            catch (Exception ex) { MessageBox.Show("无法检查目标磁盘空间：" + ex.Message); return; }
            var summary = new StringBuilder();
            foreach (var model in selected) summary.AppendLine("• " + model.DisplayName + "  " + (model.SizeBytes / 1073741824.0).ToString("0.00") + " GiB");
            var answer = MessageBox.Show("将从已验证来源下载 " + selected.Count + " 个模型到：\r\n" + models + "\r\n\r\n" + summary + "\r\n预计新增：" + (required / 1073741824.0).ToString("0.00") + " GiB\r\n\r\n是否继续？",
                "确认模型下载", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;

            _downloadProgress.Value = 0;
            await RunDownloadQueueAsync(selected, models);
        }

        private async Task RunDownloadQueueAsync(List<ModelEntry> queue, string modelsDir)
        {
            _downloadRunning = true;
            _downloadPauseRequested = false;
            _downloadCancelRequested = false;
            _downloadPausedDir = modelsDir;
            _downloadCancellation = new CancellationTokenSource();
            UpdateDownloadControlStates();

            var completed = new List<string>();
            var failed = new List<string>();
            var pausedIndex = -1;
            var cancelledByUser = false;

            try
            {
                _downloadActiveTargets.Clear();
                foreach (var m in queue)
                {
                    if (!string.IsNullOrWhiteSpace(modelsDir) && !string.IsNullOrWhiteSpace(m.FileName))
                        _downloadActiveTargets.Add(Path.Combine(modelsDir, m.FileName));
                }
                Directory.CreateDirectory(modelsDir);
                for (var index = 0; index < queue.Count; index++)
                {
                    var model = queue[index];
                    var destination = Path.Combine(modelsDir, model.FileName);
                    var number = index + 1;
                    var progress = new Progress<DownloadProgress>(p =>
                    {
                        _downloadProgress.Value = Math.Max(0, Math.Min(100, p.Percentage));
                        _downloadStatus.Text = "[" + number + "/" + queue.Count + "] " + model.DisplayName + "  " + p.Percentage + "%  " + (p.BytesPerSecond / 1048576.0).ToString("0.0") + " MiB/s";
                    });
                    try
                    {
                        using (var downloader = new ResumableDownloader())
                            await downloader.DownloadAsync(new DownloadRequest { Source = new Uri(model.DownloadUrls[0]), Destination = destination, Sha256 = model.Sha256, Segments = 4 }, progress, _downloadCancellation.Token);
                        completed.Add(model.DisplayName);
                    }
                    catch (OperationCanceledException)
                    {
                        if (_downloadPauseRequested) pausedIndex = index;
                        else cancelledByUser = true;
                        break;
                    }
                    catch (Exception ex)
                    {
                        failed.Add(model.DisplayName + "：" + ex.Message);
                    }
                }
            }
            finally
            {
                if (_downloadCancellation != null) { _downloadCancellation.Dispose(); _downloadCancellation = null; }
                _downloadRunning = false;
            }

            if (pausedIndex >= 0)
            {
                _downloadPausedModels = queue.GetRange(pausedIndex, queue.Count - pausedIndex);
                UpdateDownloadControlStates();
                await RefreshDownloadedStatesAsync();
                _downloadStatus.Text = "已暂停（已保留断点分片），点击“继续下载”可恢复";
                return;
            }

            if (cancelledByUser || _downloadCancelRequested)
            {
                foreach (var target in _downloadActiveTargets) ResumableDownloader.DeletePartialFiles(target);
                _downloadActiveTargets.Clear();
                _downloadPausedModels = null;
                _downloadPausedDir = null;
                _downloadProgress.Value = 0;
                UpdateDownloadControlStates();
                await RefreshDownloadedStatesAsync();
                _downloadStatus.Text = "已取消下载并清理未完成分片";
                return;
            }

            _downloadActiveTargets.Clear();
            _downloadPausedModels = null;
            _downloadPausedDir = null;
            _downloadProgress.Value = completed.Count == queue.Count ? 100 : 0;
            UpdateDownloadControlStates();
            await RefreshDownloadedStatesAsync();
            _downloadStatus.Text = "批量任务完成：成功 " + completed.Count + "，失败 " + failed.Count;
            var result = new StringBuilder().AppendLine("成功：" + completed.Count).AppendLine("失败：" + failed.Count);
            if (failed.Count > 0) { result.AppendLine(); foreach (var item in failed) result.AppendLine("• " + item); }
            MessageBox.Show(result.ToString(), "批量下载完成", MessageBoxButtons.OK, failed.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        private async void BrowseDownloadDirectory()
        {
            var initial = Directory.Exists(_downloadPath.Text.Trim()) ? _downloadPath.Text.Trim() : "";
            using (var dialog = new FolderBrowserDialog { Description = "选择唯一模型库目录；下载、扫描和部署均以该绝对路径为准", SelectedPath = initial })
                if (dialog.ShowDialog(this) == DialogResult.OK) { _downloadPath.Text = dialog.SelectedPath; await ApplyModelLibraryPathAsync(); }
        }

        private void OpenDownloadDirectory()
        {
            var raw = _downloadPath.Text.Trim();
            if (string.IsNullOrWhiteSpace(raw)) { MessageBox.Show("请先选择或输入模型库路径。"); return; }
            try
            {
                var path = Path.GetFullPath(raw);
                if (!Directory.Exists(path)) Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show("无法打开目录：" + ex.Message); }
        }

        private async Task ClearDownloadDirectoryAsync()
        {
            _explicitlyClearedModelLibrary = true;
            _downloadPath.Text = "";
            await ResetEmptyModelLibraryStateAsync("已清空模型库路径，当前“已下载未安装”列表已清空。");
        }

        private async Task RefreshOrDiscoverModelsAsync()
        {
            _explicitlyClearedModelLibrary = false;
            var raw = _downloadPath.Text.Trim();
            if (string.IsNullOrWhiteSpace(raw) || !DirectoryHasValidGguf(raw))
            {
                _downloadStatus.Text = "正在全盘搜索本地 GGUF 模型文件…";
                var extraDirs = await Task.Run(() => LocalModelStudio.Hardware.HostPathScanner.DiscoverModelDirectories());
                if (_lastSnapshot != null)
                {
                    _lastSnapshot.DiscoveredModelDirectories.Clear();
                    _lastSnapshot.DiscoveredModelDirectories.AddRange(extraDirs);
                }
                if (extraDirs.Count > 0 && (string.IsNullOrWhiteSpace(raw) || !DirectoryHasValidGguf(raw)))
                {
                    _downloadPath.Text = extraDirs[0];
                    ModelStorageSettings.Save(extraDirs[0]);
                }
            }
            await RefreshDownloadedStatesAsync();
        }

        private async Task ResetEmptyModelLibraryStateAsync(string statusMessage)
        {
            Interlocked.Increment(ref _modelScanVersion);
            ModelStorageSettings.Clear();
            _downloadedModelPaths.Clear();
            _availableModelPaths.Clear();
            _downloadStates.Clear();
            _localModelRecommendations.Clear();
            if (_deployModelChoice != null)
            {
                _suppressAutoConfigure = true;
                try
                {
                    _deployModelChoice.BeginUpdate();
                    _deployModelChoice.Items.Clear();
                    _deployModelChoice.SelectedIndex = -1;
                    _deployModelChoice.EndUpdate();
                }
                finally
                {
                    _suppressAutoConfigure = false;
                }
            }
            var profiles = await Task.Run(() => LoadManagedProfilesSafe());
            RenderLocalModelInventory(new List<DownloadedModelOption>(), profiles);
            ApplyModelTypeFilter();
            _downloadStatus.Text = statusMessage;
        }

        private async Task ApplyModelLibraryPathAsync()
        {
            var raw = _downloadPath.Text.Trim();
            if (string.IsNullOrWhiteSpace(raw))
            {
                _explicitlyClearedModelLibrary = true;
                await ResetEmptyModelLibraryStateAsync("已清空模型库路径，当前“已下载未安装”列表已清空。");
                return;
            }
            _explicitlyClearedModelLibrary = false;
            string directory;
            try { directory = Path.GetFullPath(raw); }
            catch (Exception ex) { _downloadStatus.Text = "模型库路径无效：" + ex.Message; return; }
            _downloadPath.Text = directory;
            ModelStorageSettings.Save(directory);
            _downloadedModelPaths.Clear();
            _availableModelPaths.Clear();
            _downloadStates.Clear();
            _localModelRecommendations.Clear();
            ApplyModelTypeFilter();
            await RefreshDownloadedStatesAsync();
        }

        private async Task RefreshDownloadedStatesAsync()
        {
            if (_explicitlyClearedModelLibrary && string.IsNullOrWhiteSpace(_downloadPath.Text.Trim()))
            {
                await ResetEmptyModelLibraryStateAsync("已清空模型库路径，当前“已下载未安装”列表已清空。");
                return;
            }
            var raw = _downloadPath.Text.Trim();
            var discoveredExtraDirs = (_lastSnapshot != null && !_explicitlyClearedModelLibrary)
                ? new List<string>(_lastSnapshot.DiscoveredModelDirectories)
                : new List<string>();
            if (string.IsNullOrWhiteSpace(raw) && discoveredExtraDirs.Count == 0)
            {
                await ResetEmptyModelLibraryStateAsync("模型库路径为空，“已下载未安装”列表已清空。");
                return;
            }
            var scanVersion = Interlocked.Increment(ref _modelScanVersion);
            var directory = "";
            if (!string.IsNullOrWhiteSpace(raw))
            {
                try { directory = Path.GetFullPath(raw); } catch { _downloadStatus.Text = "模型目录无效"; return; }
            }
            else if (discoveredExtraDirs.Count > 0)
            {
                directory = discoveredExtraDirs[0];
                _downloadPath.Text = directory;
                ModelStorageSettings.Save(directory);
            }
            _downloadStatus.Text = "正在检查已下载模型…";

            var catalogSnapshot = new List<ModelRecommendation>(_allModelRecommendations);
            var scanResult = await Task.Run(() =>
            {
                var verifiedPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var availablePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var states = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var localRecommendations = new List<ModelRecommendation>();
                var discoveredPaths = new List<string>();
                if (!string.IsNullOrWhiteSpace(directory)) discoveredPaths.AddRange(EnumerateGgufFilesSafe(directory));
                foreach (var extraDir in discoveredExtraDirs)
                {
                    if (!string.IsNullOrWhiteSpace(extraDir) && !string.Equals(extraDir, directory, StringComparison.OrdinalIgnoreCase))
                        discoveredPaths.AddRange(EnumerateGgufFilesSafe(extraDir));
                }
                var allGgufPaths = new List<string>();
                var seenFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var discoveredPath in discoveredPaths) if (seenFileNames.Add(Path.GetFileName(discoveredPath))) allGgufPaths.Add(discoveredPath);
                var importedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var imported = new List<DownloadedModelOption>();

                foreach (var recommendation in catalogSnapshot)
                {
                    if (scanVersion != _modelScanVersion) return null;
                    var model = recommendation.Model;
                    if (string.IsNullOrWhiteSpace(model.FileName)) continue;
                    var path = allGgufPaths.Find(x => string.Equals(Path.GetFileName(x), model.FileName, StringComparison.OrdinalIgnoreCase));
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    var file = new FileInfo(path);
                    var stateKey = ModelStateKey(model);
                    var hasRealSha = IsRealSha256(model.Sha256);
                    if (model.IsDownloadEnabled && model.SizeBytes > 0 && file.Length != model.SizeBytes) { importedPaths.Add(path); states[stateKey] = "文件不完整"; continue; }
                    if (!hasRealSha || !model.IsDownloadEnabled)
                    {
                        importedPaths.Add(path);
                        states[stateKey] = "本地文件·未校验哈希";
                        if (file.Length > 1024L * 1024L && HasGgufHeader(path))
                        {
                            availablePaths[stateKey] = path;
                            imported.Add(new DownloadedModelOption { Model = model, Path = path, Label = model.DisplayName + "  [本地扫描]" });
                        }
                        continue;
                    }
                    var cacheKey = path + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks + "|" + model.Sha256;
                    bool verifiedOk;
                    bool hasCached;
                    lock (_verifiedHashCache) { hasCached = _verifiedHashCache.TryGetValue(cacheKey, out verifiedOk); }
                    if (!hasCached)
                    {
                        try
                        {
                            HashVerifier.VerifyAsync(path, model.Sha256, CancellationToken.None).GetAwaiter().GetResult();
                            verifiedOk = true;
                        }
                        catch { verifiedOk = false; }
                        lock (_verifiedHashCache) { _verifiedHashCache[cacheKey] = verifiedOk; }
                    }
                    importedPaths.Add(path);
                    if (verifiedOk)
                    {
                        verifiedPaths[stateKey] = path;
                        availablePaths[stateKey] = path;
                        states[stateKey] = "已下载";
                        imported.Add(new DownloadedModelOption { Model = model, Path = path, Label = model.DisplayName + "  [已校验]" });
                    }
                    else
                    {
                        states[stateKey] = "校验失败";
                    }
                }

                foreach (var path in allGgufPaths)
                {
                    if (scanVersion != _modelScanVersion) return null;
                    if (importedPaths.Contains(path) || !HasGgufHeader(path)) continue;
                    var file = new FileInfo(path);
                    if (file.Length <= 1024L * 1024L) continue;
                    var name = Path.GetFileNameWithoutExtension(path);
                    var id = LocalModelId(path);
                    var quant = InferQuantizationFromFileName(name);
                    var local = new ModelEntry
                    {
                        Id = id, DisplayName = name, Family = "Local GGUF", Publisher = "本地文件", SourceTier = "LocalImport",
                        AuditStatus = "LocalFileHeaderVerified", CompatibilityNotes = "本地 GGUF；仅验证 GGUF 文件头，未依据在线目录校验 SHA-256。",
                        Format = "GGUF", Quantization = quant, FileName = file.Name, SizeBytes = file.Length,
                        IsMoe = name.IndexOf("A3B", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("MoE", StringComparison.OrdinalIgnoreCase) >= 0,
                        IsDownloadEnabled = false
                    };
                    var localRecommendation = new ModelRecommendation { Model = local, Score = 70 };
                    localRecommendation.Reasons.Add("全盘扫描或本地目录中发现的有效 GGUF 模型文件。");
                    localRecommendations.Add(localRecommendation);
                    availablePaths[ModelStateKey(local)] = path;
                    states[ModelStateKey(local)] = "已下载·本地导入";
                    imported.Add(new DownloadedModelOption { Model = local, Path = path, Label = name + "  [本地扫描·" + quant + "]" });
                }

                var managedProfiles = LoadManagedProfilesSafe();

                return new { Verified = verifiedPaths, Available = availablePaths, States = states, LocalRecs = localRecommendations, Imported = imported, Profiles = managedProfiles };
            });

            if (scanResult == null || scanVersion != _modelScanVersion) return;
            try { if (!string.Equals(directory, Path.GetFullPath(_downloadPath.Text.Trim()), StringComparison.OrdinalIgnoreCase)) return; }
            catch { return; }

            _downloadedModelPaths.Clear(); foreach (var item in scanResult.Verified) _downloadedModelPaths[item.Key] = item.Value;
            _availableModelPaths.Clear(); foreach (var item in scanResult.Available) _availableModelPaths[item.Key] = item.Value;
            _downloadStates.Clear(); foreach (var item in scanResult.States) _downloadStates[item.Key] = item.Value;
            _localModelRecommendations.Clear(); _localModelRecommendations.AddRange(scanResult.LocalRecs);

            if (_deployModelChoice != null)
            {
                var previousOption = _deployModelChoice.SelectedItem as DownloadedModelOption;
                var previousPath = previousOption != null
                    ? previousOption.Path
                    : (_activeProfile != null && !string.IsNullOrWhiteSpace(_activeProfile.ModelPath)
                        ? _activeProfile.ModelPath
                        : (_modelPath != null ? _modelPath.Text.Trim() : null));
                var listChanged = _deployModelChoice.Items.Count != scanResult.Imported.Count;
                if (!listChanged)
                {
                    for (var i = 0; i < scanResult.Imported.Count; i++)
                    {
                        var existing = _deployModelChoice.Items[i] as DownloadedModelOption;
                        if (existing == null || !string.Equals(existing.Path, scanResult.Imported[i].Path, StringComparison.OrdinalIgnoreCase) || !string.Equals(existing.Label, scanResult.Imported[i].Label, StringComparison.Ordinal))
                        {
                            listChanged = true;
                            break;
                        }
                    }
                }
                if (listChanged)
                {
                    _suppressAutoConfigure = true;
                    try
                    {
                        _deployModelChoice.BeginUpdate();
                        _deployModelChoice.Items.Clear();
                        foreach (var option in scanResult.Imported) _deployModelChoice.Items.Add(option);
                        if (!string.IsNullOrEmpty(previousPath))
                        {
                            for (var i = 0; i < _deployModelChoice.Items.Count; i++)
                            {
                                var opt = _deployModelChoice.Items[i] as DownloadedModelOption;
                                if (opt != null && string.Equals(opt.Path, previousPath, StringComparison.OrdinalIgnoreCase))
                                {
                                    _deployModelChoice.SelectedIndex = i;
                                    break;
                                }
                            }
                        }
                        _deployModelChoice.EndUpdate();
                    }
                    finally
                    {
                        _suppressAutoConfigure = false;
                    }
                }
            }

            RenderLocalModelInventory(scanResult.Imported, scanResult.Profiles);
            ApplyModelTypeFilter();
            if (_activeProfile != null && !string.IsNullOrWhiteSpace(_activeProfile.InstanceDirectory) && !Directory.Exists(_activeProfile.InstanceDirectory))
            {
                _activeProfile = null;
            }
            if (_activeProfile == null && !_explicitlyClearedDeployment && scanResult.Profiles.Count > 0)
            {
                var preferred = FindPreferredExistingProfile(scanResult.Profiles);
                if (preferred != null)
                {
                    _activeProfile = preferred;
                    ApplyProfileFields(preferred);
                    var ignored = RefreshServiceStatusAsync();
                }
            }
            if (_activeProfile != null)
            {
                SyncDeployModelChoiceToPath(_activeProfile.ModelPath, "[已安装实例]");
            }
            _downloadStatus.Text = "已识别 " + scanResult.Imported.Count + " 个不重复的可部署 GGUF，其中 " + _downloadedModelPaths.Count + " 个通过目录哈希校验";
        }

        private void RenderLocalModelInventory(List<DownloadedModelOption> models, List<DeploymentProfile> profiles)
        {
            _installedModelGrid.SuspendLayout();
            _downloadedModelGrid.SuspendLayout();
            _installedModelGrid.Rows.Clear();
            _downloadedModelGrid.Rows.Clear();
            var installedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var installedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string library;
            try { library = Path.GetFullPath(_downloadPath.Text.Trim()); } catch { library = DeploymentPaths.Models; }
            foreach (var profile in profiles)
            {
                var path = Path.GetFullPath(profile.ModelPath);
                installedPaths.Add(path);
                installedNames.Add(Path.GetFileName(profile.ModelPath));
                var file = new FileInfo(path);
                var inLibrary = IsPathWithin(path, library);
                var size = file.Exists ? (file.Length / 1073741824.0).ToString("0.00") + " GiB" : "-";
                var state = !file.Exists ? "模型文件缺失" : inLibrary ? "已安装" : "旧实例·不在当前模型库";
                var row = _installedModelGrid.Rows.Add(false, profile.DisplayName, profile.IsMoe ? "MoE" : "Dense", size, path, state, "卸载/删除");
                _installedModelGrid.Rows[row].Tag = profile;
                _installedModelGrid.Rows[row].Cells[4].ToolTipText = path;
            }
            foreach (var option in models)
            {
                var path = Path.GetFullPath(option.Path);
                var installed = installedPaths.Contains(path) || installedNames.Contains(Path.GetFileName(path));
                if (installed) continue;
                var file = new FileInfo(path);
                var row = _downloadedModelGrid.Rows.Add(false, option.Model.DisplayName, option.Model.Quantization, (file.Length / 1073741824.0).ToString("0.00") + " GiB", path, "待安装");
                _downloadedModelGrid.Rows[row].Tag = option;
                _downloadedModelGrid.Rows[row].Cells[4].ToolTipText = path;
            }
            if (_installedModelsPage != null) _installedModelsPage.Text = "已安装（" + _installedModelGrid.Rows.Count + "）";
            if (_downloadedModelsPage != null) _downloadedModelsPage.Text = "已下载未安装（" + _downloadedModelGrid.Rows.Count + "）";
            AdjustInventoryGridColumns(_installedModelGrid);
            AdjustInventoryGridColumns(_downloadedModelGrid);
            _installedModelGrid.ResumeLayout(true);
            _downloadedModelGrid.ResumeLayout(true);
        }

        private static List<DeploymentProfile> LoadManagedProfilesSafe()
        {
            var managedProfiles = new List<DeploymentProfile>();
            if (!Directory.Exists(DeploymentPaths.Managed)) return managedProfiles;
            foreach (var managedDir in Directory.GetDirectories(DeploymentPaths.Managed))
            {
                try
                {
                    if (!File.Exists(Path.Combine(managedDir, "instance.json"))) continue;
                    var profile = new DeploymentBuilder().Load(managedDir);
                    if (profile != null && !string.IsNullOrWhiteSpace(profile.ModelPath)) managedProfiles.Add(profile);
                }
                catch { }
            }
            return managedProfiles;
        }

        private async Task UninstallSelectedInstalledModelsAsync()
        {
            if (_installedModelGrid == null || _installedModelGrid.Rows.Count == 0)
            {
                MessageBox.Show("当前“已安装”列表中没有可卸载的模型。", "一键卸载", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _installedModelGrid.EndEdit();
            var targets = new List<DeploymentProfile>();
            foreach (DataGridViewRow row in _installedModelGrid.Rows)
            {
                if (Convert.ToBoolean(row.Cells[0].Value ?? false) && row.Tag is DeploymentProfile)
                {
                    targets.Add((DeploymentProfile)row.Tag);
                }
            }
            if (targets.Count == 0 && _installedModelGrid.SelectedCells.Count > 0)
            {
                var selectedRow = _installedModelGrid.Rows[_installedModelGrid.SelectedCells[0].RowIndex];
                if (selectedRow.Tag is DeploymentProfile) targets.Add((DeploymentProfile)selectedRow.Tag);
            }
            if (targets.Count == 0)
            {
                MessageBox.Show("请先勾选或选中至少一个要卸载的已安装模型。", "一键卸载", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            await UninstallInstalledModelsAsync(targets);
        }

        private async Task UninstallInstalledModelsAsync(List<DeploymentProfile> targets)
        {
            if (targets == null || targets.Count == 0) return;
            var allProfiles = await Task.Run(() => LoadManagedProfilesSafe());
            var analysis = ModelUninstaller.Analyze(targets, allProfiles);
            var options = ShowUninstallConfirmDialog(analysis);
            if (options == null) return;

            _downloadStatus.Text = "正在安全停止服务并卸载所选模型…";
            var result = await ModelUninstaller.ExecuteAsync(analysis, options, _managedService);

            if (_activeProfile != null)
            {
                var activeRemoved = false;
                foreach (var removedId in result.RemovedInstanceIds)
                {
                    if (string.Equals(removedId, _activeProfile.InstanceId, StringComparison.OrdinalIgnoreCase))
                    {
                        activeRemoved = true;
                        break;
                    }
                }
                if (activeRemoved)
                {
                    _explicitlyClearedDeployment = true;
                _activeProfile = null;
                _pendingManualParams = null;
                    if (_instanceId != null) _instanceId.Text = "";
                    if (_runtimePath != null) _runtimePath.Text = "";
                    if (_modelPath != null) _modelPath.Text = "";
                    if (_templatePath != null) _templatePath.Text = "";
                    if (_serviceLog != null) _serviceLog.Text = "";
                    UpdateServiceStatusText("已卸载原部署实例；如需运行请重新选择模型。", TextMuted);
                    UpdateEndpointBadge();
                    if (_sideServiceValue != null) _sideServiceValue.Text = "服务状态：尚未加载实例";
                    if (_kpiReadyValue != null) _kpiReadyValue.Text = "可一键生成部署";
                    if (_kpiReadySub != null) _kpiReadySub.Text = "选择模型即可自动生成";
                }
            }

            await RefreshDownloadedStatesAsync();

            var summary = new StringBuilder();
            summary.AppendLine("已完成卸载 " + result.RemovedInstanceIds.Count + " 个已安装模型实例。");
            if (result.RemovedRuntimeDirectories.Count > 0)
                summary.AppendLine("• 已同时清理未被引用的运行时目录：" + result.RemovedRuntimeDirectories.Count + " 个");
            else if (analysis.SharedRuntimeDirectories.Count > 0)
                summary.AppendLine("• 共享 llama.cpp 运行时仍被其他实例使用，已自动保留。");
            if (result.DeletedModelPaths.Count > 0)
                summary.AppendLine("• 已从磁盘删除 GGUF 模型文件：" + result.DeletedModelPaths.Count + " 个");
            else if (analysis.DeletableModelPaths.Count > 0)
                summary.AppendLine("• 原 GGUF 模型文件已安全保留（已移回“已下载未安装”）。");
            if (result.Warnings.Count > 0)
                summary.AppendLine("\r\n提示：\r\n" + string.Join("\r\n", result.Warnings.ToArray()));

            _downloadStatus.Text = "已卸载 " + result.RemovedInstanceIds.Count + " 个模型实例。";
            MessageBox.Show(summary.ToString().Trim(), "卸载完成", MessageBoxButtons.OK, result.Warnings.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        private UninstallOptions ShowUninstallConfirmDialog(UninstallAnalysis analysis)
        {
            using (var dlg = new Form
            {
                Text = "确认卸载已安装模型",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                BackColor = Surface,
                ForeColor = TextPrimary,
                Font = Font,
                ClientSize = SSize(560, 360)
            })
            {
                var panel = new Panel { Dock = DockStyle.Fill, Padding = SPad(20, 16, 20, 16), BackColor = Surface };
                dlg.Controls.Add(panel);

                var title = FieldLabel("准备卸载以下 " + analysis.Targets.Count + " 个模型部署实例：");
                title.Font = new Font(Font.FontFamily, 10.5F, FontStyle.Bold);
                title.BackColor = Surface;
                title.Location = new Point(S(20), S(16));
                panel.Controls.Add(title);

                var detail = new StringBuilder();
                foreach (var t in analysis.Targets)
                {
                    detail.AppendLine("• " + t.DisplayName + "（实例 ID：" + t.InstanceId + "）");
                }
                detail.AppendLine();
                detail.AppendLine("智能环境判断：");
                detail.AppendLine("• 将安全停止相关运行中服务，并删除实例配置与日志记录。");
                if (analysis.ExclusiveRuntimeDirectories.Count > 0)
                {
                    var rtMiB = (analysis.ExclusiveRuntimeBytes / 1048576.0).ToString("0");
                    detail.AppendLine("• 所用 llama.cpp 运行时未再被其他已安装实例引用（" + rtMiB + " MiB），可按需清理。");
                }
                else if (analysis.SharedRuntimeDirectories.Count > 0)
                {
                    detail.AppendLine("• 所用 llama.cpp 运行时仍被其他已安装实例共用，已自动保护保留。");
                }
                else
                {
                    detail.AppendLine("• 未发现需额外清理的受控运行时目录。");
                }

                if (analysis.DeletableModelPaths.Count > 0)
                {
                    var gb = (analysis.DeletableModelBytes / 1073741824.0).ToString("0.00");
                    detail.AppendLine("• 关联 GGUF 权重（" + gb + " GiB）：默认安全保留，卸载后将回到“已下载未安装”。");
                    if (analysis.AnyExternalModelPaths) detail.AppendLine("  注意：其中包含外部模型库目录中的原始文件，建议仅卸载安装记录。");
                }

                var infoBox = new TextBox
                {
                    Multiline = true,
                    ReadOnly = true,
                    BorderStyle = BorderStyle.FixedSingle,
                    BackColor = SurfaceMuted,
                    ForeColor = TextPrimary,
                    ScrollBars = ScrollBars.Vertical,
                    Text = detail.ToString().Trim(),
                    Bounds = new Rectangle(S(20), S(48), S(520), S(156))
                };
                panel.Controls.Add(infoBox);

                var chkRuntime = new CheckBox
                {
                    AutoSize = true,
                    MaximumSize = new Size(S(520), 0),
                    Enabled = analysis.ExclusiveRuntimeDirectories.Count > 0,
                    Checked = false,
                    Text = analysis.ExclusiveRuntimeDirectories.Count > 0
                        ? "同时清理未被引用的 llama.cpp 运行时环境（释放约 " + (analysis.ExclusiveRuntimeBytes / 1048576.0).ToString("0") + " MiB）"
                        : "同时清理未被引用的 llama.cpp 运行时环境（当前不可清理或正被共用）",
                    Location = new Point(S(20), S(214))
                };
                panel.Controls.Add(chkRuntime);
                var chkRuntimeH = chkRuntime.GetPreferredSize(new Size(S(520), 0)).Height;

                var chkModel = new CheckBox
                {
                    AutoSize = true,
                    MaximumSize = new Size(S(520), 0),
                    Enabled = analysis.DeletableModelPaths.Count > 0,
                    Checked = false,
                    Text = analysis.DeletableModelPaths.Count > 0
                        ? "同时永久删除磁盘上的 GGUF 模型文件（" + (analysis.DeletableModelBytes / 1073741824.0).ToString("0.00") + " GiB，慎选）"
                        : "同时删除磁盘上的 GGUF 模型文件（当前文件不存在或被其他实例共用）",
                    Location = new Point(S(20), S(214) + chkRuntimeH + S(10))
                };
                panel.Controls.Add(chkModel);
                var chkModelH = chkModel.GetPreferredSize(new Size(S(520), 0)).Height;

                var footerY = Math.Max(S(296), chkModel.Top + chkModelH + S(16));
                var footer = new FlowLayoutPanel
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    WrapContents = false,
                    BackColor = Surface,
                    Bounds = new Rectangle(S(20), footerY, S(520), S(42))
                };
                var cancelBtn = ActionButton("取消", Color.FromArgb(75, 85, 99), new Action(() => { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); }));
                cancelBtn.Margin = new Padding(0, S(4), 0, 0);
                var confirmBtn = ActionButton("确认卸载", Color.FromArgb(220, 38, 38), new Action(() => { dlg.DialogResult = DialogResult.OK; dlg.Close(); }));
                confirmBtn.Margin = new Padding(0, S(4), S(14), 0);

                footer.Controls.Add(cancelBtn);
                footer.Controls.Add(confirmBtn);
                panel.Controls.Add(footer);
                dlg.ClientSize = new Size(S(560), footer.Bottom + S(16));
                ApplyRoundedTheme(dlg);

                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                return new UninstallOptions { RemoveUnusedRuntime = chkRuntime.Checked, DeleteModelFile = chkModel.Checked };
            }
        }

        private sealed class StandaloneCleanupEntry
        {
            public bool IsRuntime;
            public StandaloneCleanupItem Item;
        }

        private async Task OpenStandaloneCleanupAsync()
        {
            var allProfiles = await Task.Run(() => LoadManagedProfilesSafe());
            var scanDir = _downloadPath != null ? _downloadPath.Text.Trim() : "";
            var ggufPaths = await Task.Run(() =>
            {
                var paths = new List<string>();
                if (!string.IsNullOrWhiteSpace(scanDir) && Directory.Exists(scanDir)) paths.AddRange(EnumerateGgufFilesSafe(Path.GetFullPath(scanDir)));
                if (Directory.Exists(DeploymentPaths.Models))
                {
                    var normModels = Path.GetFullPath(DeploymentPaths.Models);
                    if (string.IsNullOrWhiteSpace(scanDir) || !string.Equals(Path.GetFullPath(scanDir), normModels, StringComparison.OrdinalIgnoreCase))
                        paths.AddRange(EnumerateGgufFilesSafe(normModels));
                }
                return paths;
            });

            var runtimes = ModelUninstaller.InspectRuntimes(allProfiles);
            var models = ModelUninstaller.InspectModels(ggufPaths, allProfiles);
            var selected = ShowStandaloneCleanupDialog(runtimes, models);
            if (selected == null || selected.Count == 0) return;

            var rtTargets = new List<StandaloneCleanupItem>();
            var modelTargets = new List<StandaloneCleanupItem>();
            foreach (var entry in selected)
            {
                if (entry.IsRuntime) rtTargets.Add(entry.Item);
                else modelTargets.Add(entry.Item);
            }

            var confirmText = new StringBuilder();
            confirmText.AppendLine("确定卸载/永久删除以下已勾选的 " + selected.Count + " 项吗？（GGUF 文件删除后不可恢复）");
            confirmText.AppendLine();
            foreach (var rt in rtTargets)
                confirmText.AppendLine("• [运行环境] " + rt.Name + "（" + (rt.SizeBytes / 1048576.0).ToString("0") + " MiB）\r\n  " + rt.FullPath);
            foreach (var m in modelTargets)
                confirmText.AppendLine("• [GGUF 模型] " + m.Name + "（" + (m.SizeBytes / 1073741824.0).ToString("0.00") + " GiB）\r\n  " + m.FullPath);

            var answer = MessageBox.Show(confirmText.ToString().Trim(), "确认删除所选", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes) return;

            var deletedRt = 0;
            var deletedModel = 0;
            var errors = new List<string>();
            foreach (var rt in rtTargets)
            {
                try
                {
                    await Task.Run(() => ModelUninstaller.DeleteStandaloneRuntime(rt.FullPath, allProfiles));
                    deletedRt++;
                    if (_runtimePath != null && !string.IsNullOrWhiteSpace(_runtimePath.Text)
                        && string.Equals(Path.GetFullPath(_runtimePath.Text.Trim()), rt.FullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        _runtimePath.Text = "";
                    }
                }
                catch (Exception ex) { errors.Add(rt.Name + "：" + ex.Message); }
            }
            foreach (var m in modelTargets)
            {
                try
                {
                    await Task.Run(() => ModelUninstaller.DeleteStandaloneModel(m.FullPath, allProfiles));
                    deletedModel++;
                    if (_modelPath != null && !string.IsNullOrWhiteSpace(_modelPath.Text)
                        && string.Equals(Path.GetFullPath(_modelPath.Text.Trim()), m.FullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        _modelPath.Text = "";
                    }
                }
                catch (Exception ex) { errors.Add(m.Name + "：" + ex.Message); }
            }

            if (deletedModel > 0) await RefreshDownloadedStatesAsync();
            var doneMsg = "已清理运行环境 " + deletedRt + " 个、永久删除 GGUF 模型 " + deletedModel + " 个。";
            _downloadStatus.Text = doneMsg;
            if (errors.Count > 0) doneMsg += "\r\n\r\n部分失败：\r\n" + string.Join("\r\n", errors.ToArray());
            MessageBox.Show(doneMsg, "清理结果", MessageBoxButtons.OK, errors.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
        }

        private DataGridView CreateCleanupAreaGrid()
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                ScrollBars = ScrollBars.Both,
                BackgroundColor = Surface,
                BorderStyle = BorderStyle.FixedSingle,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None
            };
            grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Selected", HeaderText = "选择", FalseValue = false, TrueValue = true, Width = S(50) });
            grid.Columns.Add("Name", "名称");
            grid.Columns.Add("Size", "大小");
            grid.Columns.Add("Status", "状态");
            grid.Columns.Add("Path", "完整路径");
            grid.Columns[1].Width = S(176);
            grid.Columns[2].Width = S(82);
            grid.Columns[3].Width = S(170);
            grid.Columns[4].Width = S(310);
            for (var c = 1; c < grid.Columns.Count; c++) grid.Columns[c].ReadOnly = true;
            return grid;
        }

        private Panel WrapCleanupArea(string titleText, DataGridView grid)
        {
            var host = new Panel { Dock = DockStyle.Fill, BackColor = Surface, Padding = new Padding(0) };
            var hdr = new SelectableLabel
            {
                Dock = DockStyle.Top,
                Height = S(24),
                Text = titleText,
                Font = new Font(Font.FontFamily, 9F, FontStyle.Bold),
                ForeColor = TextPrimary,
                BackColor = SurfaceMuted
            };
            host.Controls.Add(grid);
            host.Controls.Add(hdr);
            return host;
        }

        private void PopulateCleanupAreaGrid(DataGridView grid, List<StandaloneCleanupItem> items, bool isRuntime, HashSet<string> checkedKeys)
        {
            grid.Rows.Clear();
            foreach (var item in items)
            {
                var isChecked = item.CanDelete && checkedKeys.Contains(item.FullPath);
                var sizeText = isRuntime
                    ? (item.SizeBytes / 1048576.0).ToString("0") + " MiB"
                    : (item.SizeBytes / 1073741824.0).ToString("0.00") + " GiB";
                var rowIdx = grid.Rows.Add(isChecked, item.Name, sizeText, item.StatusText, item.FullPath);
                var row = grid.Rows[rowIdx];
                row.Tag = new StandaloneCleanupEntry { IsRuntime = isRuntime, Item = item };
                row.Cells[4].ToolTipText = item.FullPath;
                if (!item.CanDelete)
                {
                    row.Cells[0].ReadOnly = true;
                    row.DefaultCellStyle.ForeColor = TextMuted;
                }
            }
            if (grid.Rows.Count > 0)
            {
                grid.ClearSelection();
                grid.Rows[0].Selected = true;
                grid.CurrentCell = grid.Rows[0].Cells[0];
            }
        }

        private List<StandaloneCleanupEntry> ShowStandaloneCleanupDialog(List<StandaloneCleanupItem> runtimes, List<StandaloneCleanupItem> models)
        {
            using (var dlg = new Form
            {
                Text = "独立清理运行环境与 GGUF 模型文件",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                MinimizeBox = false,
                MaximizeBox = false,
                BackColor = Surface,
                ForeColor = TextPrimary,
                Font = Font,
                ClientSize = SSize(820, 560)
            })
            {
                var unusedRtCount = 0;
                foreach (var r in runtimes) if (r.CanDelete) unusedRtCount++;
                var deletableModelCount = 0;
                foreach (var m in models) if (m.CanDelete) deletableModelCount++;

                var hint = FieldLabel("请勾选要显示的清理区域（可多选），并在上方运行环境区与下方模型文件区中勾选具体项目：");
                hint.Font = new Font(Font.FontFamily, 9.5F, FontStyle.Bold);
                hint.BackColor = Surface;
                hint.Location = new Point(S(20), S(16));
                dlg.Controls.Add(hint);

                var chkRuntime = new CheckBox
                {
                    AutoSize = true,
                    Checked = true,
                    Text = "卸载删除 llama.cpp 运行环境（" + unusedRtCount + " 个可删 / 共 " + runtimes.Count + " 个）",
                    Location = new Point(S(20), S(44))
                };
                var chkModel = new CheckBox
                {
                    AutoSize = true,
                    Checked = true,
                    Text = "永久删除磁盘上的 GGUF 模型文件（" + deletableModelCount + " 个可删 / 共 " + models.Count + " 个）",
                    Location = new Point(S(20), S(72))
                };
                dlg.Controls.Add(chkRuntime);
                dlg.Controls.Add(chkModel);

                var split = new SplitContainer
                {
                    Location = new Point(S(20), S(104)),
                    Size = new Size(S(780), S(364)),
                    Orientation = Orientation.Horizontal,
                    SplitterWidth = S(8),
                    BackColor = Border
                };
                var rtGrid = CreateCleanupAreaGrid();
                var modelGrid = CreateCleanupAreaGrid();
                split.Panel1.Controls.Add(WrapCleanupArea("上方区域：llama.cpp 运行环境（" + unusedRtCount + " 个未引用可删 / 共 " + runtimes.Count + " 个）", rtGrid));
                split.Panel2.Controls.Add(WrapCleanupArea("下方区域：GGUF 模型文件（" + deletableModelCount + " 个未安装可删 / 共 " + models.Count + " 个）", modelGrid));
                split.SplitterDistance = S(178);
                dlg.Controls.Add(split);

                var detailLbl = new SelectableLabel
                {
                    ForeColor = TextMuted,
                    BackColor = Surface,
                    Location = new Point(S(20), S(476)),
                    Size = new Size(S(780), S(24))
                };
                dlg.Controls.Add(detailLbl);

                var footer = new FlowLayoutPanel
                {
                    FlowDirection = FlowDirection.RightToLeft,
                    WrapContents = false,
                    BackColor = Surface,
                    Bounds = new Rectangle(S(20), S(504), S(780), S(42))
                };
                var cancelBtn = ActionButton("取消", Color.FromArgb(75, 85, 99), new Action(() => { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); }));
                cancelBtn.Margin = new Padding(0, S(4), 0, 0);
                var deleteBtn = ActionButton("确认删除所选", Color.FromArgb(220, 38, 38), new Action(() => { dlg.DialogResult = DialogResult.OK; dlg.Close(); }));
                deleteBtn.Margin = new Padding(0, S(4), S(14), 0);
                deleteBtn.Enabled = false;
                footer.Controls.Add(cancelBtn);
                footer.Controls.Add(deleteBtn);
                dlg.Controls.Add(footer);

                var checkedRtKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var checkedModelKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                Action updateState = () =>
                {
                    checkedRtKeys.Clear();
                    checkedModelKeys.Clear();
                    if (chkRuntime.Checked)
                    {
                        foreach (DataGridViewRow r in rtGrid.Rows)
                        {
                            var entry = r.Tag as StandaloneCleanupEntry;
                            if (entry != null && entry.Item.CanDelete && Convert.ToBoolean(r.Cells[0].Value ?? false))
                                checkedRtKeys.Add(entry.Item.FullPath);
                        }
                    }
                    if (chkModel.Checked)
                    {
                        foreach (DataGridViewRow r in modelGrid.Rows)
                        {
                            var entry = r.Tag as StandaloneCleanupEntry;
                            if (entry != null && entry.Item.CanDelete && Convert.ToBoolean(r.Cells[0].Value ?? false))
                                checkedModelKeys.Add(entry.Item.FullPath);
                        }
                    }
                    var totalChecked = checkedRtKeys.Count + checkedModelKeys.Count;
                    deleteBtn.Enabled = totalChecked > 0;
                    if (!chkRuntime.Checked && !chkModel.Checked)
                    {
                        detailLbl.Text = "请至少勾选上方一个类别复选框以显示可清理列表。";
                    }
                    else if (totalChecked > 0)
                    {
                        detailLbl.Text = "已勾选：运行环境 " + checkedRtKeys.Count + " 个、GGUF 模型 " + checkedModelKeys.Count + " 个（点击“确认删除所选”执行）";
                    }
                    else
                    {
                        detailLbl.Text = "请在上方运行环境或下方 GGUF 模型列表中勾选需要删除的项目（正被已安装实例引用的项目受保护）。";
                    }
                };

                Action syncPanels = () =>
                {
                    split.Panel1Collapsed = !chkRuntime.Checked;
                    split.Panel2Collapsed = !chkModel.Checked;
                    split.Visible = chkRuntime.Checked || chkModel.Checked;
                    if (chkRuntime.Checked) PopulateCleanupAreaGrid(rtGrid, runtimes, true, checkedRtKeys);
                    else rtGrid.Rows.Clear();
                    if (chkModel.Checked) PopulateCleanupAreaGrid(modelGrid, models, false, checkedModelKeys);
                    else modelGrid.Rows.Clear();
                    updateState();
                };

                rtGrid.CurrentCellDirtyStateChanged += (s, e) => { if (rtGrid.IsCurrentCellDirty) rtGrid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
                rtGrid.CellValueChanged += (s, e) => { if (e.RowIndex >= 0 && e.ColumnIndex == 0) updateState(); };
                modelGrid.CurrentCellDirtyStateChanged += (s, e) => { if (modelGrid.IsCurrentCellDirty) modelGrid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
                modelGrid.CellValueChanged += (s, e) => { if (e.RowIndex >= 0 && e.ColumnIndex == 0) updateState(); };
                chkRuntime.CheckedChanged += (s, e) => syncPanels();
                chkModel.CheckedChanged += (s, e) => syncPanels();

                syncPanels();
                ApplyRoundedTheme(dlg);

                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                rtGrid.EndEdit();
                modelGrid.EndEdit();
                var chosen = new List<StandaloneCleanupEntry>();
                if (chkRuntime.Checked)
                {
                    foreach (DataGridViewRow r in rtGrid.Rows)
                    {
                        var entry = r.Tag as StandaloneCleanupEntry;
                        if (entry != null && entry.Item.CanDelete && Convert.ToBoolean(r.Cells[0].Value ?? false)) chosen.Add(entry);
                    }
                }
                if (chkModel.Checked)
                {
                    foreach (DataGridViewRow r in modelGrid.Rows)
                    {
                        var entry = r.Tag as StandaloneCleanupEntry;
                        if (entry != null && entry.Item.CanDelete && Convert.ToBoolean(r.Cells[0].Value ?? false)) chosen.Add(entry);
                    }
                }
                return chosen;
            }
        }

        private void UseSelectedLocalModelInDeploy(DataGridView grid)
        {
            if (grid == null || grid.Rows.Count == 0) { MessageBox.Show("当前列表中没有模型。"); return; }
            grid.EndEdit();
            DataGridViewRow row = null;
            if (grid.Columns.Contains("Selected"))
            {
                foreach (DataGridViewRow candidate in grid.Rows)
                {
                    if (Convert.ToBoolean(candidate.Cells[0].Value ?? false))
                    {
                        row = candidate;
                        break;
                    }
                }
            }
            if (row == null)
            {
                row = grid.SelectedCells.Count > 0 ? grid.Rows[grid.SelectedCells[0].RowIndex] : grid.Rows[0];
            }
            if (row.Tag is DeploymentProfile)
            {
                var profile = (DeploymentProfile)row.Tag;
                _activeProfile = profile;
                ApplyProfileFields(profile);
                SwitchPage(2);
                return;
            }
            if (row.Tag is DownloadedModelOption)
            {
                var option = (DownloadedModelOption)row.Tag;
                SwitchPage(2);
                _modelPath.Text = option.Path;
                if (_instanceId != null) _instanceId.Text = SuggestInstanceIdForModelPath(option.Path, option.Model);
                for (var i = 0; i < _deployModelChoice.Items.Count; i++)
                {
                    var item = _deployModelChoice.Items[i] as DownloadedModelOption;
                    if (item != null && string.Equals(item.Path, option.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        _deployModelChoice.SelectedIndex = i;
                        return;
                    }
                }
            }
        }

        private static bool HasGgufHeader(string path)
        {
            try { using (var stream = File.OpenRead(path)) { var bytes = new byte[4]; return stream.Read(bytes, 0, 4) == 4 && bytes[0] == (byte)'G' && bytes[1] == (byte)'G' && bytes[2] == (byte)'U' && bytes[3] == (byte)'F'; } } catch { return false; }
        }

        private static string LocalModelId(string pathOrName)
        {
            var rawName = string.IsNullOrWhiteSpace(pathOrName) ? "model" : Path.GetFileNameWithoutExtension(pathOrName);
            var slug = AsciiPathHelper.ToAsciiSlug(rawName, "local-model");
            return "local-" + slug;
        }

        private static string ModelStateKey(ModelEntry model) { return string.IsNullOrWhiteSpace(model.Id) ? (model.FileName ?? "") : model.Id; }

        private static bool IsRealSha256(string sha)
        {
            if (string.IsNullOrWhiteSpace(sha) || sha.Length != 64) return false;
            var allZero = true;
            for (var i = 0; i < sha.Length; i++)
            {
                var c = sha[i];
                var hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return false;
                if (c != '0') allZero = false;
            }
            return !allZero;
        }

        private static string InferQuantizationFromFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "GGUF";
            var upper = name.ToUpperInvariant();
            foreach (var q in new[] { "IQ4_NL", "IQ4_XS", "IQ3_XS", "IQ3_M", "IQ3_S", "IQ2_XXS", "IQ2_XS", "IQ2_M", "Q4_K_M", "Q4_K_P", "Q4_K_S", "Q5_K_M", "Q5_K_L", "Q5_K_S", "Q6_K", "Q8_0", "Q3_K_L", "Q3_K_M", "Q2_K", "BF16", "F16" })
            {
                if (upper.IndexOf(q, StringComparison.Ordinal) >= 0) return q;
            }
            return "GGUF";
        }

        private static bool DirectoryHasValidGguf(string root)
        {
            foreach (var file in EnumerateGgufFilesSafe(root))
            {
                try
                {
                    if (new FileInfo(file).Length > 1024L * 1024L && HasGgufHeader(file)) return true;
                }
                catch { }
            }
            return false;
        }

        private static List<string> EnumerateGgufFilesSafe(string root)
        {
            var files = new List<string>();
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return files;
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0 && files.Count < 10000)
            {
                var current = pending.Pop();
                try
                {
                    foreach (var file in Directory.GetFiles(current, "*.gguf", SearchOption.TopDirectoryOnly))
                    {
                        if (file.IndexOf(".part.", StringComparison.OrdinalIgnoreCase) < 0) files.Add(file);
                    }
                }
                catch { }
                try { foreach (var child in Directory.GetDirectories(current)) { try { if ((new DirectoryInfo(child).Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(child); } catch { } } } catch { }
            }
            return files;
        }

        private async Task AutoConfigureDeploymentAsync() { await ConfigureDeploymentAutomaticallyAsync(false); }

        private async Task<bool> ConfigureDeploymentAutomaticallyAsync(bool quiet = false)
        {
            if (_autoConfiguring) return false;
            if (_lastSnapshot == null) { await ScanAsync(); if (_lastSnapshot == null) return false; }
            var option = _deployModelChoice.SelectedItem as DownloadedModelOption;
            if (option == null)
            {
                if (!quiet) MessageBox.Show("没有可自动部署的已下载模型。请先在“模型与下载”页选择模型库目录。", "自动配置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            try
            {
                _autoConfiguring = true;
                UpdateServiceStatusText("正在验证 GGUF 并选择运行时与模板…", TextMuted);
                AutoDeploymentSelection selection = null;
                var runtimeMissing = false;
                try { selection = await Task.Run(() => new AutoDeploymentResolver().Resolve(option.Model, option.Path, _lastSnapshot)); }
                catch (InvalidOperationException ex)
                {
                    if (ex.Message.IndexOf("llama.cpp 运行时", StringComparison.OrdinalIgnoreCase) < 0) throw;
                    runtimeMissing = true;
                }
                if (runtimeMissing)
                {
                    if (quiet) { UpdateServiceStatusText("尚未安装 llama.cpp 运行时；请点击“获取 / 导入”。", Color.DarkOrange); return false; }
                    var answer = MessageBox.Show("当前主机没有可用的 llama.cpp 运行时。\r\n\r\n是否根据本机硬件自动下载 llama.cpp 官方 Windows 运行时？\r\nNVIDIA 主机约需下载 750–850 MiB，CPU 主机约 30 MiB。下载文件会校验 GitHub 提供的 SHA-256。", "缺少推理运行时", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (answer != DialogResult.Yes) return false;
                    await DownloadOfficialRuntimeAsync();
                    selection = await Task.Run(() => new AutoDeploymentResolver().Resolve(option.Model, option.Path, _lastSnapshot));
                }
                _runtimePath.Text = selection.RuntimeDirectory;
                _modelPath.Text = selection.ModelPath;
                _templatePath.Text = selection.TemplatePath ?? BuiltInTemplateText;
                _deployContext.Value = selection.ContextSize;
                _deployMoe.Checked = selection.IsMoe;
                _instanceId.Text = SuggestInstanceIdForModelPath(selection.ModelPath, option.Model);
                UpdateServiceStatusText("自动方案已就绪：" + selection.Summary + "。创建部署时将自动导入运行时、硬链接 GGUF" + (selection.TemplatePath == null ? "，并使用 GGUF 内置模板。" : "，并复制受控模板。"), TextPrimary);
                return true;
            }
            catch (Exception ex)
            {
                UpdateServiceStatusText("自动方案生成失败：" + ex.Message, Color.FromArgb(185, 28, 28));
                if (!quiet) MessageBox.Show(ex.Message, "自动配置失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally { _autoConfiguring = false; }
        }

        private async Task AutoConfigureThenDeployAsync()
        {
            if (!await ConfigureDeploymentAutomaticallyAsync()) return;
            var previous = _activeProfile;
            await CreateDeploymentAsync(false);
            if (_activeProfile != null && !object.ReferenceEquals(previous, _activeProfile))
            {
                UpdateServiceStatusText("部署配置已创建，正在启动本地服务…", TextPrimary);
                await StartServiceAsync();
            }
        }

        private async Task DownloadOfficialRuntimeAsync()
        {
            if (_lastSnapshot == null) { await ScanAsync(); if (_lastSnapshot == null) throw new InvalidOperationException("尚未完成硬件检测。"); }
            UpdateServiceStatusText("正在查询 llama.cpp 官方发布并选择运行时…", TextPrimary);
            var installer = new OfficialRuntimeInstaller();
            var result = await installer.InstallAsync(_lastSnapshot, (name, percentage) => BeginInvoke(new Action(() => { UpdateServiceStatusText("下载官方运行时：" + name + "  " + percentage + "%", TextPrimary); })), CancellationToken.None);
            _runtimePath.Text = result.RuntimeDirectory;
            UpdateServiceStatusText("官方运行时已下载、校验并导入：" + result.ReleaseTag + " / " + result.Backend, Color.FromArgb(22, 128, 92));
        }

        private string SuggestInstanceIdForModelPath(string modelPath, ModelEntry matched)
        {
            var baseId = matched != null && !string.IsNullOrWhiteSpace(matched.Id) ? matched.Id.Trim() : "";
            if (string.IsNullOrEmpty(baseId) && !string.IsNullOrWhiteSpace(modelPath))
            {
                try
                {
                    var catalogPath = Path.Combine(DeploymentPaths.ProjectRoot, "catalogs", "models.json");
                    if (File.Exists(catalogPath))
                    {
                        var catalog = new ModelCatalogService().Load(catalogPath);
                        var fileName = Path.GetFileName(modelPath);
                        foreach (var entry in catalog.Models)
                        {
                            if (string.Equals(entry.FileName, fileName, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(entry.Id))
                            {
                                baseId = entry.Id.Trim();
                                break;
                            }
                        }
                    }
                }
                catch { }
            }
            if (string.IsNullOrEmpty(baseId) && !string.IsNullOrWhiteSpace(modelPath))
                baseId = LocalModelId(Path.GetFileNameWithoutExtension(modelPath));
            if (string.IsNullOrEmpty(baseId)) baseId = "local-model";
            if (Directory.Exists(Path.Combine(DeploymentPaths.Managed, baseId)))
                baseId += "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            return baseId;
        }

        private async Task CreateDeploymentAsync(bool showCreatedDialog = true)
        {
            if (_lastSnapshot == null) { MessageBox.Show("请先完成环境检测。"); return; }
            try
            {
                var selectedModel = Path.GetFullPath(_modelPath.Text.Trim());
                if (!File.Exists(selectedModel))
                    throw new FileNotFoundException("指定的 GGUF 模型文件不存在。", selectedModel);
                var rawLibrary = _downloadPath.Text.Trim();
                if (string.IsNullOrWhiteSpace(rawLibrary) || !IsPathWithin(selectedModel, Path.GetFullPath(rawLibrary)))
                {
                    var parentDir = Path.GetDirectoryName(selectedModel);
                    if (!string.IsNullOrWhiteSpace(parentDir))
                    {
                        _downloadPath.Text = parentDir;
                        ModelStorageSettings.Save(parentDir);
                    }
                }
                ModelEntry matched = null;
                var catalogPath = Path.Combine(DeploymentPaths.ProjectRoot, "catalogs", "models.json");
                var catalog = new ModelCatalogService().Load(catalogPath);
                foreach (var entry in catalog.Models) if (string.Equals(entry.FileName, Path.GetFileName(_modelPath.Text), StringComparison.OrdinalIgnoreCase)) { matched = entry; break; }
                var resolvedInstanceId = _instanceId != null ? _instanceId.Text.Trim() : "";
                if (string.IsNullOrWhiteSpace(resolvedInstanceId))
                {
                    resolvedInstanceId = SuggestInstanceIdForModelPath(selectedModel, matched);
                    if (_instanceId != null) _instanceId.Text = resolvedInstanceId;
                }
                var request = new DeploymentRequest
                {
                    InstanceId = resolvedInstanceId, DisplayName = resolvedInstanceId, RuntimeSourceDirectory = _runtimePath.Text.Trim(), RuntimeId = RuntimeIdFor(_runtimePath.Text.Trim()),
                    SourceModelPath = _modelPath.Text.Trim(), ModelSha256 = matched == null ? null : matched.Sha256,
                    TemplateSourcePath = string.IsNullOrWhiteSpace(_templatePath.Text) || string.Equals(_templatePath.Text.Trim(), BuiltInTemplateText, StringComparison.Ordinal) ? null : _templatePath.Text.Trim(),
                    IsMoe = matched == null ? _deployMoe.Checked : matched.IsMoe, Port = (int)_deployPort.Value,
                    ContextSize = (int)_deployContext.Value, AllowLan = _deployLan.Checked,
                    WebUiLanguage = SelectedWebUiLanguage()
                };
                UpdateServiceStatusText("正在导入运行时并创建硬链接…", TextPrimary);
                _explicitlyClearedDeployment = false;
                var created = await Task.Run(() => new DeploymentBuilder().Create(request, _lastSnapshot));
                if (_pendingManualParams != null)
                {
                    _pendingManualParams.ApplyTo(created, created.RuntimeDirectory);
                    new DeploymentBuilder().Save(created);
                    _pendingManualParams = null;
                }
                _activeProfile = created;
                UpdateServiceStatusText("已创建实例：" + _activeProfile.InstanceDirectory, Color.FromArgb(22, 128, 92));
                UpdateEndpointBadge();
                RenderRepairPlan();
                await RefreshDownloadedStatesAsync();
                if (showCreatedDialog)
                    MessageBox.Show("部署已创建。实例直接引用模型库中的 GGUF，没有复制、移动或创建模型副本。", "部署完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "创建部署失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private static string RuntimeIdFor(string runtimePath)
        {
            var full = Path.GetFullPath(runtimePath);
            var root = Path.GetFullPath(DeploymentPaths.Runtimes).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? new DirectoryInfo(full).Name : "llama-imported-" + Math.Abs(full.ToLowerInvariant().GetHashCode()).ToString("x8");
        }

        private static bool IsPathWithin(string path, string root)
        {
            var fullPath = Path.GetFullPath(path);
            var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
        }

        private async Task ClearDeploymentConfigAsync()
        {
            if (_activeProfile != null && _lastServiceRunning)
            {
                var answer = MessageBox.Show(
                    "当前实例正在运行，是否先停止服务并清空运行配置？\r\n\r\n“是”——停止服务并清空配置\r\n“否”——保持服务在后台运行，仅清空当前表单\r\n“取消”——不进行操作",
                    "一键清空运行配置",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel) return;
                if (answer == DialogResult.Yes)
                {
                    var profileToStop = _activeProfile;
                    try { await Task.Run(() => _managedService.Stop(profileToStop)); }
                    catch (Exception ex) { MessageBox.Show("停止服务失败：" + ex.Message, "清空中断", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
                }
            }

            _suppressAutoConfigure = true;
            try
            {
                if (_deployModelChoice != null) _deployModelChoice.SelectedIndex = -1;
                if (_runtimePath != null) _runtimePath.Text = "";
                if (_modelPath != null) _modelPath.Text = "";
                if (_templatePath != null) _templatePath.Text = "";
                if (_instanceId != null) _instanceId.Text = "";
                if (_deployPort != null) _deployPort.Value = 8080;
                if (_deployContext != null) _deployContext.Value = 8192;
                if (_deployMoe != null) _deployMoe.Checked = false;
                if (_deployLan != null) _deployLan.Checked = false;
                if (_deployWebUiLanguage != null) _deployWebUiLanguage.SelectedIndex = 0;
                _explicitlyClearedDeployment = true;
                _activeProfile = null;
                _pendingManualParams = null;
                _lastServiceRunning = false;
                _lastServiceLogText = "";
                _clearedLogPath = "";
                _clearedLogByteOffset = 0;
                if (_serviceLog != null) _serviceLog.Clear();
                UpdateServiceStatusText("已清空运行配置，请重新选择模型或填写路径参数。", TextMuted);
                if (_sideServiceValue != null) _sideServiceValue.Text = "服务状态：尚未加载实例";
                UpdateEndpointBadge();
                UpdateServiceButtons(false);
            }
            finally
            {
                _suppressAutoConfigure = false;
            }
        }

        private void SyncDeployModelChoiceToPath(string modelPath, string fallbackLabel)
        {
            if (_deployModelChoice == null || string.IsNullOrWhiteSpace(modelPath)) return;
            var norm = Path.GetFullPath(modelPath.Trim());
            var fileName = Path.GetFileName(norm);
            _suppressAutoConfigure = true;
            try
            {
                for (var i = 0; i < _deployModelChoice.Items.Count; i++)
                {
                    var item = _deployModelChoice.Items[i] as DownloadedModelOption;
                    if (item != null && !string.IsNullOrWhiteSpace(item.Path)
                        && string.Equals(Path.GetFullPath(item.Path), norm, StringComparison.OrdinalIgnoreCase))
                    {
                        if (_deployModelChoice.SelectedIndex != i) _deployModelChoice.SelectedIndex = i;
                        return;
                    }
                }
                for (var i = 0; i < _deployModelChoice.Items.Count; i++)
                {
                    var item = _deployModelChoice.Items[i] as DownloadedModelOption;
                    if (item != null && !string.IsNullOrWhiteSpace(item.Path)
                        && string.Equals(Path.GetFileName(item.Path), fileName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (_deployModelChoice.SelectedIndex != i) _deployModelChoice.SelectedIndex = i;
                        return;
                    }
                }
                var labelName = Path.GetFileNameWithoutExtension(norm);
                var synthetic = new DownloadedModelOption
                {
                    Path = norm,
                    Label = labelName + "  " + (string.IsNullOrWhiteSpace(fallbackLabel) ? "[已安装实例]" : fallbackLabel),
                    Model = new ModelEntry
                    {
                        Id = LocalModelId(labelName),
                        DisplayName = labelName,
                        FileName = fileName
                    }
                };
                var idx = _deployModelChoice.Items.Add(synthetic);
                _deployModelChoice.SelectedIndex = idx;
            }
            finally
            {
                _suppressAutoConfigure = false;
            }
        }

        private string SelectedWebUiLanguage()
        {
            return _deployWebUiLanguage != null && _deployWebUiLanguage.SelectedIndex == 1 ? "en" : "zh-CN";
        }

        private void ApplyProfileFields(DeploymentProfile profile)
        {
            if (profile == null) return;
            _suppressAutoConfigure = true;
            try
            {
                _instanceId.Text = profile.InstanceId;
                _deployPort.Value = profile.Port;
                _deployContext.Value = profile.ContextSize;
                _deployMoe.Checked = profile.IsMoe;
                _deployLan.Checked = profile.AllowLan;
                if (_deployWebUiLanguage != null)
                {
                    _deployWebUiLanguage.SelectedIndex = string.Equals(profile.WebUiLanguage, "en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                }
                _runtimePath.Text = profile.RuntimeDirectory;
                _modelPath.Text = profile.ModelPath;
                _templatePath.Text = profile.TemplatePath ?? BuiltInTemplateText;
            }
            finally
            {
                _suppressAutoConfigure = false;
            }
            SyncDeployModelChoiceToPath(profile.ModelPath, "[已安装实例]");
            UpdateServiceStatusText("已加载实例：" + profile.DisplayName, TextPrimary);
            UpdateEndpointBadge();
            RenderRepairPlan();
        }

        private async Task OpenManualParametersAsync()
        {
            if (_activeProfile == null && !_explicitlyClearedDeployment)
            {
                EnsureActiveProfile();
            }

            var isEditingActive = _activeProfile != null;
            Func<ManualDeploymentParams> defaultsFactory = () => ManualDeploymentParams.CreateRecommendedDefaults(
                _lastSnapshot,
                _activeProfile != null ? _activeProfile.RuntimeDirectory : (_runtimePath != null ? _runtimePath.Text.Trim() : ""),
                _activeProfile != null ? _activeProfile.ModelPath : (_modelPath != null ? _modelPath.Text.Trim() : ""),
                _deployMoe != null && _deployMoe.Checked,
                _deployContext != null ? (int)_deployContext.Value : 8192);

            var initial = isEditingActive
                ? ManualDeploymentParams.FromProfile(_activeProfile)
                : (_pendingManualParams ?? defaultsFactory());

            var targetDesc = isEditingActive
                ? "正在微调当前实例推理参数：" + _activeProfile.DisplayName + "（保存后将直接写入 instance.json）。"
                : "当前尚未创建实例：以下推理参数微调将暂存，并在点击“一键部署并启动”创建实例时自动应用。";

            ManualDeploymentParams edited = null;
            using (var dialog = new ManualParameterDialog(targetDesc, initial, defaultsFactory))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || dialog.ResultParams == null) return;
                edited = dialog.ResultParams;
            }

            _suppressAutoConfigure = true;
            try
            {
                if (_deployContext != null) _deployContext.Value = edited.ContextSize;
                if (_deployMoe != null) _deployMoe.Checked = edited.IsMoe;
            }
            finally { _suppressAutoConfigure = false; }

            if (!isEditingActive)
            {
                _pendingManualParams = edited;
                UpdateServiceStatusText("已暂存手动参数配置：" + edited.FormatPreviewFlags() + "（点击“一键部署并启动”生效）", Accent);
                UpdateEndpointBadge();
                return;
            }

            edited.ApplyTo(_activeProfile, _activeProfile.RuntimeDirectory);
            new DeploymentBuilder().Save(_activeProfile);
            UpdateEndpointBadge();
            RenderRepairPlan();
            UpdateServiceStatusText("已保存手动参数配置：" + edited.FormatPreviewFlags(), Color.FromArgb(22, 128, 92));

            if (_managedService.IsRunning(_activeProfile))
            {
                var restart = MessageBox.Show(
                    "新参数已保存到实例配置，需要重启当前服务才能生效。\r\n是否立即重启实例？",
                    "重启以应用参数",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (restart == DialogResult.Yes)
                {
                    await StopServiceAsync();
                    await StartServiceAsync();
                }
            }
        }

        private DeploymentProfile FindPreferredExistingProfile(List<DeploymentProfile> profiles)
        {
            if (profiles == null || profiles.Count == 0) return null;
            foreach (var p in profiles)
            {
                if (_managedService.IsRunning(p)) return p;
            }
            var targetId = _instanceId != null ? _instanceId.Text.Trim() : "";
            if (!string.IsNullOrEmpty(targetId))
            {
                foreach (var p in profiles)
                {
                    if (string.Equals(p.InstanceId, targetId, StringComparison.OrdinalIgnoreCase)) return p;
                }
            }
            var targetModel = _modelPath != null ? _modelPath.Text.Trim() : "";
            if (!string.IsNullOrEmpty(targetModel))
            {
                foreach (var p in profiles)
                {
                    if (!string.IsNullOrWhiteSpace(p.ModelPath) && string.Equals(Path.GetFullPath(p.ModelPath), Path.GetFullPath(targetModel), StringComparison.OrdinalIgnoreCase))
                        return p;
                }
            }
            DeploymentProfile latest = null;
            foreach (var p in profiles)
            {
                if (latest == null || p.CreatedAt > latest.CreatedAt) latest = p;
            }
            return latest;
        }

        private bool EnsureActiveProfile()
        {
            if (_activeProfile != null && !string.IsNullOrWhiteSpace(_activeProfile.InstanceDirectory) && Directory.Exists(_activeProfile.InstanceDirectory))
                return true;
            _activeProfile = null;
            var profiles = LoadManagedProfilesSafe();
            if (profiles.Count == 0) return false;
            var preferred = FindPreferredExistingProfile(profiles);
            if (preferred == null) return false;
            _explicitlyClearedDeployment = false;
            _activeProfile = preferred;
            ApplyProfileFields(preferred);
            return true;
        }

        private async Task StartServiceAsync()
        {
            if (!EnsureActiveProfile()) { MessageBox.Show("请先创建或加载实例。"); return; }
            SyncDeployModelChoiceToPath(_activeProfile.ModelPath, "[已安装实例]");
            try
            {
                var current = await _managedService.GetStatusAsync(_activeProfile);
                if (current.IsRunning)
                {
                    await RefreshServiceStatusAsync();
                    return;
                }
                var desiredWebLang = SelectedWebUiLanguage();
                if (!string.Equals(_activeProfile.WebUiLanguage, desiredWebLang, StringComparison.OrdinalIgnoreCase))
                {
                    _activeProfile.WebUiLanguage = desiredWebLang;
                    new DeploymentBuilder().Save(_activeProfile);
                }
                _clearedLogPath = "";
                _clearedLogByteOffset = 0;
                var process = _managedService.Start(_activeProfile);
                UpdateServiceStatusText("正在加载模型，PID " + process.Id + "…", Color.DarkOrange);
                process.Dispose();
                var healthy = await _managedService.WaitForHealthyAsync(_activeProfile, TimeSpan.FromMinutes(5));
                var text = healthy
                    ? "● 服务正常  http://127.0.0.1:" + _activeProfile.Port + (string.IsNullOrEmpty(_managedService.LastStartupAdjustment) ? "" : "  自适应：" + _managedService.LastStartupAdjustment)
                    : "● 加载失败，请查看日志";
                UpdateServiceStatusText(text, healthy ? Color.FromArgb(22, 128, 92) : Color.DarkOrange);
                UpdateServiceButtons(healthy);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private async Task StopServiceAsync()
        {
            if (!EnsureActiveProfile()) return;
            try
            {
                var profile = _activeProfile;
                await Task.Run(() => _managedService.Stop(profile));
                UpdateServiceButtons(false);
                await RefreshServiceStatusAsync();
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "停止失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private async Task RunBenchmarkAsync()
        {
            if (!EnsureActiveProfile()) { MessageBox.Show("请先加载实例。"); return; }
            var output = Path.Combine(DeploymentPaths.ProjectRoot, "artifacts", "benchmark-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            try
            {
                UpdateServiceStatusText("正在执行性能与稳定性测试…", TextPrimary);
                var report = await new BenchmarkRunner().RunAsync(_activeProfile);
                BenchmarkReportWriter.Write(report, output);
                MessageBox.Show("测试完成：\r\n" + Path.Combine(output, "benchmark.md"), "性能与稳定性测试", MessageBoxButtons.OK, report.Stable ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "测试失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private async Task RunTuningAsync()
        {
            if (!EnsureActiveProfile()) { MessageBox.Show("请先加载实例。"); return; }
            if (_managedService.IsRunning(_activeProfile))
            {
                var confirm = MessageBox.Show(
                    "自动调优需要依次重启测试不同参数，将暂时停止当前运行中的服务并在调优完成后自动恢复，耗时约 1–3 分钟。\r\n\r\n是否继续？",
                    "自动调优确认",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (confirm != DialogResult.Yes) return;
            }
            var output = Path.Combine(DeploymentPaths.ProjectRoot, "artifacts", "tuning-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Exception tuningError = null;
            TuningReport report = null;
            try
            {
                UpdateServiceStatusText(_activeProfile.IsMoe ? "正在比较 MoE offload 参数，完成后将自动恢复原服务…" : "正在测试不同线程配置，完成后将自动恢复原服务…", TextPrimary);
                report = await new TuningRunner().RunAsync(_activeProfile);
                TuningRunner.Write(report, output);
            }
            catch (Exception ex) { tuningError = ex; }

            await RefreshServiceStatusAsync();
            if (tuningError != null)
            {
                MessageBox.Show(tuningError.Message, "调优失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            var recLine = _activeProfile.IsMoe
                ? "推荐 -ncmoe " + report.RecommendedCpuMoeLayers
                : "推荐线程数 -t " + report.RecommendedThreads;
            MessageBox.Show("调优完成，" + recLine + "。\r\n" + report.Rationale + "\r\n报告：" + Path.Combine(output, "tuning.md"), "自动调优", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ExportDiagnostics()
        {
            if (!EnsureActiveProfile() || _lastSnapshot == null) { MessageBox.Show("请先检测环境并加载实例。"); return; }
            var output = Path.Combine(DeploymentPaths.ProjectRoot, "artifacts", "diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
            try
            {
                DiagnosticBundle.Create(_activeProfile, _lastSnapshot, output, Path.Combine(DeploymentPaths.ProjectRoot, "artifacts"));
                MessageBox.Show("诊断包已生成（不包含模型文件）：\r\n" + output, "诊断包", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private async Task RefreshServiceStatusAsync()
        {
            if (_activeProfile == null || _serviceRefreshInFlight) return;
            _serviceRefreshInFlight = true;
            try
            {
                var profile = _activeProfile;
                var status = await _managedService.GetStatusAsync(profile);
                if (!object.ReferenceEquals(profile, _activeProfile)) return;

                _lastServiceRunning = status.IsRunning;
                if (!status.IsRunning)
                {
                    UpdateServiceStatusText("● 已停止：" + profile.DisplayName, TextMuted);
                    if (_sideServiceValue != null) _sideServiceValue.Text = "服务状态：已停止";
                    UpdateServiceButtons(false);
                }
                else
                {
                    var text = (status.IsHealthy ? "● 运行正常" : "● 正在加载") + "  后端 " + ((profile.Backend ?? "cpu").ToUpperInvariant()) +
                        (profile.BackendVerified ? "（日志已验证）" : "（待验证）") + "  PID " + status.ProcessId +
                        "  CPU " + status.CpuPercent.ToString("0.0") + "%  RAM " + (status.WorkingSetBytes / 1073741824.0).ToString("0.00") + " GiB" +
                        "  GPU " + status.GpuPercent + "%  VRAM " + status.VramUsedMiB + "/" + status.VramTotalMiB + " MiB  " + status.GpuTemperature + "°C  " + status.Uptime.ToString(@"hh\:mm\:ss");
                    UpdateServiceStatusText(text, status.IsHealthy ? Color.FromArgb(22, 128, 92) : Color.DarkOrange);
                    if (_sideServiceValue != null) _sideServiceValue.Text = (status.IsHealthy ? "运行中 :" : "加载中 :") + profile.Port;
                    UpdateServiceButtons(true);
                }
                if (_activeNavIndex == 2 && !string.IsNullOrEmpty(status.LogPath))
                {
                    try
                    {
                        var logPath = status.LogPath;
                        var tail = await Task.Run(() => ReadServiceLogTailSinceClear(logPath));
                        if (tail != null && object.ReferenceEquals(profile, _activeProfile) && !string.Equals(tail, _lastServiceLogText, StringComparison.Ordinal))
                        {
                            _lastServiceLogText = tail;
                            _serviceLog.Text = tail;
                            _serviceLog.SelectionStart = _serviceLog.TextLength;
                            _serviceLog.ScrollToCaret();
                        }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (Exception ex) { UpdateServiceStatusText("状态读取失败：" + ex.Message, Color.FromArgb(185, 28, 28)); }
            finally { _serviceRefreshInFlight = false; }
        }

        private string ReadServiceLogTailSinceClear(string logPath)
        {
            if (string.IsNullOrWhiteSpace(logPath) || !File.Exists(logPath)) return null;
            if (!string.Equals(logPath, _clearedLogPath, StringComparison.OrdinalIgnoreCase))
            {
                return SharedLogReader.ReadTail(logPath, 120);
            }
            var info = new FileInfo(logPath);
            if (info.Length <= _clearedLogByteOffset) return "";
            using (var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                stream.Seek(_clearedLogByteOffset, SeekOrigin.Begin);
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    var text = reader.ReadToEnd();
                    var lines = text.Replace("\r\n", "\n").Split('\n');
                    if (lines.Length <= 120) return text;
                    var start = lines.Length - 120;
                    return string.Join(Environment.NewLine, lines, start, 120);
                }
            }
        }

        private async Task ClearServiceLogAsync()
        {
            _lastServiceLogText = "";
            if (_serviceLog != null) _serviceLog.Clear();

            var profile = _activeProfile;
            if (profile == null) return;

            var status = await _managedService.GetStatusAsync(profile);
            var activeLog = status != null ? status.LogPath : null;
            if (!string.IsNullOrWhiteSpace(activeLog) && File.Exists(activeLog))
            {
                try
                {
                    _clearedLogPath = activeLog;
                    _clearedLogByteOffset = new FileInfo(activeLog).Length;
                }
                catch
                {
                    _clearedLogPath = activeLog;
                    _clearedLogByteOffset = 0;
                }
            }

            // 安全删除不再使用的历史日志文件（跳过正在运行的进程占用文件）
            var deletedCount = await Task.Run(() =>
            {
                var deleted = 0;
                var dirs = new List<string>();
                if (!string.IsNullOrWhiteSpace(profile.InstanceDirectory))
                    dirs.Add(Path.Combine(profile.InstanceDirectory, "logs"));
                if (!string.IsNullOrWhiteSpace(activeLog))
                {
                    var activeDir = Path.GetDirectoryName(activeLog);
                    if (!string.IsNullOrWhiteSpace(activeDir) && !dirs.Contains(activeDir)) dirs.Add(activeDir);
                }
                foreach (var dir in dirs)
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (var file in Directory.GetFiles(dir, "*.log"))
                    {
                        if (!string.IsNullOrWhiteSpace(activeLog) && string.Equals(Path.GetFullPath(file), Path.GetFullPath(activeLog), StringComparison.OrdinalIgnoreCase) && status != null && status.IsRunning)
                            continue;
                        try
                        {
                            File.Delete(file);
                            deleted++;
                            if (!string.IsNullOrWhiteSpace(activeLog) && string.Equals(Path.GetFullPath(file), Path.GetFullPath(activeLog), StringComparison.OrdinalIgnoreCase))
                            {
                                _clearedLogPath = "";
                                _clearedLogByteOffset = 0;
                            }
                        }
                        catch { }
                    }
                }
                return deleted;
            });

            if (deletedCount > 0 || !string.IsNullOrWhiteSpace(activeLog))
            {
                UpdateServiceStatusText("已清空日志显示" + (deletedCount > 0 ? "（并清理 " + deletedCount + " 个历史日志文件）" : "（后续新日志将继续实时输出）"), TextMuted);
            }
        }

        private void UpdateServiceStatusText(string text, Color color)
        {
            if (_serviceStatus == null) return;
            _serviceStatus.ForeColor = color;
            if (!string.Equals(_lastServiceStatusText, text, StringComparison.Ordinal))
            {
                _lastServiceStatusText = text;
                _serviceStatus.Text = text;
            }
        }

        private void UpdateEndpointBadge()
        {
            if (_deployEndpointBadge == null) return;
            _deployEndpointBadge.Text = "API: " + ManagedBaseUrl() + "/v1";
        }

        private void OpenManagedWeb()
        {
            var port = _activeProfile != null
                ? _activeProfile.Port
                : (_deployPort != null ? (int)_deployPort.Value : 8080);
            if (port <= 0) port = 8080;
            try
            {
                Process.Start(new ProcessStartInfo("http://127.0.0.1:" + port + "/") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法打开系统浏览器：" + ex.Message, "打开 Web 失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void CopyManagedApi()
        {
            if (EnsureActiveProfile()) Clipboard.SetText(ManagedBaseUrl() + "/v1");
            else Clipboard.SetText(ManagedBaseUrl() + "/v1");
        }

        private void CheckManagedFirewall()
        {
            if (!EnsureActiveProfile()) { MessageBox.Show("请先加载实例。"); return; }
            var valid = new FirewallManager().IsValid(_activeProfile);
            MessageBox.Show(valid ? "LocalSubnet 防火墙规则正常。" : "规则缺失或与当前端口/程序不匹配。", "防火墙检测", MessageBoxButtons.OK, valid ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        }

        private async Task RepairManagedFirewallAsync()
        {
            if (!EnsureActiveProfile()) { MessageBox.Show("请先加载实例。"); return; }
            var answer = MessageBox.Show("将通过 UAC 仅为当前 llama-server.exe 的 TCP " + _activeProfile.Port + " 创建 LocalSubnet 入站规则。\r\n是否继续？", "修复防火墙", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
            try { await new FirewallManager().RepairAsync(_activeProfile); MessageBox.Show("防火墙规则已修复并校验通过。"); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "防火墙修复失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        private string ManagedBaseUrl()
        {
            if (_activeProfile == null || !_activeProfile.AllowLan) return "http://127.0.0.1:" + (_activeProfile == null ? (_deployPort != null ? (int)_deployPort.Value : 8080) : _activeProfile.Port);
            try
            {
                foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback || adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var properties = adapter.GetIPProperties();
                    var gateway = false;
                    foreach (var item in properties.GatewayAddresses) if (item.Address.AddressFamily == AddressFamily.InterNetwork && !item.Address.Equals(IPAddress.Any)) { gateway = true; break; }
                    if (!gateway) continue;
                    foreach (var item in properties.UnicastAddresses)
                    {
                        var address = item.Address;
                        var bytes = address.GetAddressBytes();
                        if (address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address) && !(bytes[0] == 169 && bytes[1] == 254)) return "http://" + address + ":" + _activeProfile.Port;
                    }
                }
            }
            catch { }
            return "http://127.0.0.1:" + _activeProfile.Port;
        }

        private static string RiskText(RepairRisk risk)
        {
            if (risk == RepairRisk.Safe) return "安全自动";
            if (risk == RepairRisk.ConfirmationRequired) return "需用户确认";
            if (risk == RepairRisk.AdministratorRequired) return "需管理员 / UAC";
            return "仅手动";
        }

        private static string SourceTierText(string tier)
        {
            if (tier == "Official") return "官方发布";
            if (tier == "VerifiedCommunity") return "已验证社区发布";
            if (tier == "LocalImport") return "本地导入";
            return "本地审计";
        }

        private void ConfigureGrid(DataGridView grid)
        {
            grid.Dock = DockStyle.Fill;
            grid.ReadOnly = false;
            grid.EditMode = DataGridViewEditMode.EditOnEnter;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.RowHeadersVisible = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.BackgroundColor = Surface;
            grid.BorderStyle = BorderStyle.None;
            grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            grid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            grid.EnableHeadersVisualStyles = false;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = Border;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersHeight = S(38);
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersDefaultCellStyle.BackColor = SurfaceMuted;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = TextMuted;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
            grid.ColumnHeadersDefaultCellStyle.Padding = SPad(6, 0, 6, 0);
            grid.DefaultCellStyle.BackColor = Surface;
            grid.DefaultCellStyle.ForeColor = TextPrimary;
            grid.DefaultCellStyle.SelectionBackColor = AccentSoft;
            grid.DefaultCellStyle.SelectionForeColor = TextPrimary;
            grid.DefaultCellStyle.Padding = SPad(6, 7, 6, 7);
            grid.ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText;
            grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
            grid.MultiSelect = true;
            grid.RowTemplate.Height = S(42);
            grid.CellBeginEdit += (s, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) { e.Cancel = true; return; }
                var col = grid.Columns[e.ColumnIndex];
                if (col is DataGridViewButtonColumn || string.Equals(col.Name, "Action", StringComparison.OrdinalIgnoreCase))
                {
                    e.Cancel = true;
                }
            };
            grid.EditingControlShowing += (s, e) =>
            {
                var tb = e.Control as TextBox;
                if (tb != null)
                {
                    tb.ReadOnly = true;
                    tb.BorderStyle = BorderStyle.None;
                    tb.ShortcutsEnabled = true;
                    tb.Cursor = Cursors.IBeam;
                    tb.BackColor = grid.DefaultCellStyle.SelectionBackColor;
                    tb.ForeColor = TextPrimary;
                }
            };
        }

        private static SelectableLabel FieldLabel(string text)
        {
            return new SelectableLabel { Text = text, ForeColor = TextPrimary, Anchor = AnchorStyles.Left };
        }

        private static SelectableTextBox SelectableText()
        {
            return new SelectableTextBox { ReadOnly = true, BorderStyle = BorderStyle.None, Multiline = true, WordWrap = true, ShortcutsEnabled = true, TabStop = false, Cursor = Cursors.IBeam, BackColor = Surface, ForeColor = TextPrimary };
        }

        private void ConfigureAutoWrapTextBox(TextBox box)
        {
            if (box == null) return;
            box.TextChanged += (s, e) => AutoFitTextBox(box);
            box.SizeChanged += (s, e) => AutoFitTextBox(box);
            AutoFitTextBox(box);
        }

        private void AutoFitTextBox(TextBox box)
        {
            if (box == null || box.IsDisposed || !box.Multiline) return;
            var width = box.ClientSize.Width > S(24) ? box.ClientSize.Width : S(240);
            var sample = string.IsNullOrEmpty(box.Text) ? "A" : box.Text;
            var cacheKey = width + ":" + sample;
            string cached;
            if (_autoFitCache.TryGetValue(box, out cached) && string.Equals(cached, cacheKey, StringComparison.Ordinal)) return;
            _autoFitCache[box] = cacheKey;
            var measured = TextRenderer.MeasureText(sample, box.Font, new Size(Math.Max(S(40), width - S(2)), int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            var target = Math.Max(S(20), measured.Height + S(6));
            if (Math.Abs(box.Height - target) > 1) box.Height = target;
        }

        private static void EnableDoubleBuffering(Control root)
        {
            var prop = typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (prop == null) return;
            foreach (Control control in root.Controls)
            {
                if ((control is TableLayoutPanel || (control is Panel && !((Panel)control).AutoScroll) || control is FlowLayoutPanel || control is SplitContainer || control is DataGridView))
                {
                    try { prop.SetValue(control, true, null); } catch { }
                }
                EnableDoubleBuffering(control);
            }
        }

        private static void DrawCardBorder(Graphics g, Control card)
        {
            if (card.Width <= 2 || card.Height <= 2) return;
            using (var pen = new Pen(Border))
                g.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        }

        private static GraphicsPath CreateRoundRectPath(Rectangle rectangle, int radius)
        {
            var path = new GraphicsPath();
            var d = Math.Max(2, radius * 2);
            path.AddArc(rectangle.Left, rectangle.Top, d, d, 180, 90);
            path.AddArc(rectangle.Right - d, rectangle.Top, d, d, 270, 90);
            path.AddArc(rectangle.Right - d, rectangle.Bottom - d, d, d, 0, 90);
            path.AddArc(rectangle.Left, rectangle.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void ApplyRoundedTheme(Control root)
        {
            foreach (Control control in root.Controls)
            {
                var btn = control as Button;
                if (btn != null && btn.FlatAppearance.BorderSize == 0)
                {
                    Action apply = () => SetRoundedRegion(btn, S(7));
                    btn.SizeChanged += (s, e) => apply();
                    apply();
                }
                ApplyRoundedTheme(control);
            }
        }

        private static void SetRoundedRegion(Control control, int radius)
        {
            if (control.Width < radius * 2 + 2 || control.Height < radius * 2 + 2) return;
            using (var path = CreateRoundRectPath(new Rectangle(0, 0, control.Width, control.Height), radius))
            {
                var old = control.Region;
                control.Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        private Button StateButton(string text, Func<Task> action)
        {
            var button = new Button
            {
                Text = text, AutoSize = true, Height = S(32), BackColor = Surface, ForeColor = TextPrimary,
                FlatStyle = FlatStyle.Flat, Margin = SPad(0, 3, 6, 3), Padding = SPad(14, 0, 14, 0),
                Cursor = Cursors.Hand, Tag = false
            };
            button.FlatAppearance.BorderSize = 0;
            button.Paint += (s, e) =>
            {
                var selected = (bool)button.Tag;
                var borderColor = selected ? Color.FromArgb(72, 74, 79) : Color.FromArgb(170, 175, 184);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = CreateRoundRectPath(new Rectangle(0, 0, button.Width - 1, button.Height - 1), S(7)))
                using (var pen = new Pen(borderColor))
                    e.Graphics.DrawPath(pen, path);
            };
            button.MouseEnter += (s, e) => { if (!(bool)button.Tag) button.BackColor = Color.FromArgb(238, 239, 241); };
            button.MouseLeave += (s, e) => { if (!(bool)button.Tag) button.BackColor = Surface; };
            button.Click += (s, e) => { var ignored = action(); };
            return button;
        }

        private void UpdateServiceButtons(bool running)
        {
            SetStateButton(_startButton, running);
            SetStateButton(_stopButton, !running);
        }

        private static void SetStateButton(Button button, bool selected)
        {
            if (button == null) return;
            button.Tag = selected;
            button.BackColor = selected ? Color.FromArgb(72, 74, 79) : Surface;
            button.ForeColor = selected ? Color.White : TextPrimary;
            button.Invalidate();
        }

        private static void EnableTextCopy(Control root)
        {
            foreach (Control control in root.Controls)
            {
                var label = control as Label;
                if (label != null)
                {
                    var menu = new ContextMenuStrip();
                    var copy = new ToolStripMenuItem("复制文字");
                    copy.Click += (s, e) => { if (!string.IsNullOrEmpty(label.Text)) Clipboard.SetText(label.Text); };
                    menu.Items.Add(copy);
                    label.ContextMenuStrip = menu;
                    label.Cursor = Cursors.IBeam;
                }
                else if (control is TextBox)
                {
                    var box = (TextBox)control;
                    if (box.ReadOnly)
                    {
                        box.ShortcutsEnabled = true;
                        box.Cursor = Cursors.IBeam;
                        if (box.ContextMenuStrip == null)
                        {
                            var menu = new ContextMenuStrip();
                            var copySel = new ToolStripMenuItem("复制选中文字");
                            copySel.Click += (s, e) => { var t = box.SelectedText; if (!string.IsNullOrEmpty(t)) Clipboard.SetText(t); else if (!string.IsNullOrEmpty(box.Text)) Clipboard.SetText(box.Text); };
                            var copyAll = new ToolStripMenuItem("复制全部文字");
                            copyAll.Click += (s, e) => { if (!string.IsNullOrEmpty(box.Text)) Clipboard.SetText(box.Text); };
                            menu.Items.Add(copySel);
                            menu.Items.Add(copyAll);
                            box.ContextMenuStrip = menu;
                        }
                    }
                }
                EnableTextCopy(control);
            }
        }

        private Button ActionButton(string text, Color color, Action action)
        {
            var neutral = color == Color.FromArgb(75, 85, 99);
            var destructive = color == Color.FromArgb(220, 38, 38);
            var positive = color == Color.FromArgb(5, 150, 105);
            var button = new Button
            {
                Text = text, AutoSize = true, Height = S(32),
                BackColor = neutral ? Surface : (destructive ? Color.FromArgb(185, 28, 28) : positive ? Color.FromArgb(22, 128, 92) : Accent),
                ForeColor = neutral ? TextPrimary : Color.White,
                FlatStyle = FlatStyle.Flat, Margin = SPad(0, 3, 6, 3), Padding = SPad(10, 0, 10, 0), Cursor = Cursors.Hand
            };
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseOverBackColor = neutral ? Color.FromArgb(242, 244, 247) : ControlPaint.Light(button.BackColor, 0.08F);
            if (neutral)
            {
                button.Paint += (s, e) =>
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (var path = CreateRoundRectPath(new Rectangle(0, 0, button.Width - 1, button.Height - 1), S(7)))
                    using (var pen = new Pen(Color.FromArgb(196, 200, 208)))
                        e.Graphics.DrawPath(pen, path);
                };
            }
            button.Click += (s, e) => action();
            return button;
        }

        private Button ActionButton(string text, Color color, Func<Task> action)
        {
            return ActionButton(text, color, () => { var ignored = action(); });
        }

        private static void ApplyControlTheme(Control root)
        {
            foreach (Control control in root.Controls)
            {
                if (control is TextBox && !(control is SelectableTextBox))
                {
                    var text = (TextBox)control;
                    if (!text.Multiline && !text.ReadOnly) { text.BorderStyle = BorderStyle.FixedSingle; text.BackColor = Surface; }
                }
                else if (control is ComboBox || control is NumericUpDown)
                {
                    control.BackColor = Surface;
                }
                ApplyControlTheme(control);
            }
        }
    }
}

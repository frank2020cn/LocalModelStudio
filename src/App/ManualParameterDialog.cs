using LocalModelStudio.Deployment;
using LocalModelStudio.Domain;
using LocalModelStudio.Feasibility;
using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace LocalModelStudio.App
{
    internal sealed class ManualDeploymentParams
    {
        public int ContextSize { get; set; }
        public int Port { get; set; }
        public int Threads { get; set; }
        public int BatchThreads { get; set; }
        public bool IsMoe { get; set; }
        public int CpuMoeLayers { get; set; }
        public int GpuLayers { get; set; }
        public bool FlashAttention { get; set; }
        public string CacheTypeK { get; set; }
        public string CacheTypeV { get; set; }
        public int PromptCacheMiB { get; set; }
        public bool AllowLan { get; set; }
        public string WebUiLanguage { get; set; }
        public string Backend { get; set; }

        public static ManualDeploymentParams FromProfile(DeploymentProfile profile)
        {
            return new ManualDeploymentParams
            {
                ContextSize = Clamp(profile.ContextSize, 2048, 262144),
                Port = Clamp(profile.Port, 1024, 65535),
                Threads = Clamp(profile.Threads, 1, 128),
                BatchThreads = Clamp(profile.BatchThreads, 1, 256),
                IsMoe = profile.IsMoe,
                CpuMoeLayers = Clamp(profile.CpuMoeLayers, 0, 128),
                GpuLayers = profile.GpuLayers.HasValue ? profile.GpuLayers.Value : -1,
                FlashAttention = profile.FlashAttention,
                CacheTypeK = NormalizeKvType(profile.CacheTypeK, "f16"),
                CacheTypeV = NormalizeKvType(profile.CacheTypeV, "f16"),
                PromptCacheMiB = Clamp(profile.PromptCacheMiB, 0, 32768),
                AllowLan = profile.AllowLan,
                WebUiLanguage = string.Equals(profile.WebUiLanguage, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh-CN",
                Backend = string.IsNullOrWhiteSpace(profile.Backend) ? "cpu" : profile.Backend.Trim().ToLowerInvariant()
            };
        }

        public static ManualDeploymentParams CreateRecommendedDefaults(
            EnvironmentSnapshot environment,
            string runtimeDirectory,
            string modelPath,
            bool isMoe,
            int port,
            int contextSize,
            bool allowLan,
            string webUiLanguage)
        {
            var logical = environment != null ? Math.Max(1, environment.LogicalProcessors) : Math.Max(1, Environment.ProcessorCount);
            var plan = new HardwarePlanner().Create(environment ?? new EnvironmentSnapshot { RamGiB = 16, LogicalProcessors = logical });
            var cudaRuntime = !string.IsNullOrWhiteSpace(runtimeDirectory) && File.Exists(Path.Combine(runtimeDirectory, "ggml-cuda.dll"));
            var vulkanRuntime = !string.IsNullOrWhiteSpace(runtimeDirectory) && File.Exists(Path.Combine(runtimeDirectory, "ggml-vulkan.dll"));
            if (string.IsNullOrWhiteSpace(runtimeDirectory))
            {
                cudaRuntime = plan.Backend == InferenceBackend.Cuda;
                vulkanRuntime = plan.Backend == InferenceBackend.Vulkan;
            }
            var accelerated = cudaRuntime || vulkanRuntime;
            var isTestedQwen35B = isMoe
                && !string.IsNullOrWhiteSpace(modelPath)
                && Path.GetFileName(modelPath).IndexOf("Qwen3.6-35B", StringComparison.OrdinalIgnoreCase) >= 0
                && environment != null && environment.VramMiB >= 8192 && environment.RamGiB >= 48;

            return new ManualDeploymentParams
            {
                ContextSize = Clamp(contextSize > 0 ? contextSize : plan.ContextSize, 2048, 262144),
                Port = Clamp(port > 0 ? port : 8080, 1024, 65535),
                Threads = Math.Min(8, logical),
                BatchThreads = Math.Min(16, logical),
                IsMoe = isMoe,
                CpuMoeLayers = isMoe ? (isTestedQwen35B ? 34 : 38) : 0,
                GpuLayers = accelerated ? -1 : 0,
                FlashAttention = cudaRuntime,
                CacheTypeK = NormalizeKvType(plan.CacheTypeK, "f16"),
                CacheTypeV = cudaRuntime ? NormalizeKvType(plan.CacheTypeV, "f16") : "f16",
                PromptCacheMiB = 1024,
                AllowLan = allowLan,
                WebUiLanguage = string.Equals(webUiLanguage, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh-CN",
                Backend = cudaRuntime ? "cuda" : vulkanRuntime ? "vulkan" : "cpu"
            };
        }

        public void ApplyTo(DeploymentProfile profile, string runtimeDirectory)
        {
            if (profile == null) return;
            profile.ContextSize = ContextSize;
            profile.Port = Port;
            profile.Threads = Threads;
            profile.BatchThreads = BatchThreads;
            profile.IsMoe = IsMoe;
            profile.CpuMoeLayers = IsMoe ? CpuMoeLayers : 0;
            profile.GpuLayers = GpuLayers;
            profile.FlashAttention = FlashAttention;
            profile.CacheTypeK = CacheTypeK;
            profile.CacheTypeV = CacheTypeV;
            profile.PromptCacheMiB = PromptCacheMiB;
            profile.AllowLan = AllowLan;
            profile.WebUiLanguage = WebUiLanguage;
            profile.CompatibilityFallback = null;

            if (GpuLayers == 0)
            {
                profile.Backend = "cpu";
            }
            else
            {
                var rt = !string.IsNullOrWhiteSpace(runtimeDirectory) ? runtimeDirectory : profile.RuntimeDirectory;
                var hasCuda = !string.IsNullOrWhiteSpace(rt) && File.Exists(Path.Combine(rt, "ggml-cuda.dll"));
                var hasVulkan = !string.IsNullOrWhiteSpace(rt) && File.Exists(Path.Combine(rt, "ggml-vulkan.dll"));
                profile.Backend = hasCuda ? "cuda" : hasVulkan ? "vulkan" : "cpu";
            }
        }

        public string FormatPreviewFlags()
        {
            var sb = new StringBuilder();
            sb.Append("-c ").Append(ContextSize);
            sb.Append(" -t ").Append(Threads);
            sb.Append(" -tb ").Append(BatchThreads);
            sb.Append(" -ngl ").Append(GpuLayers < 0 ? "all" : GpuLayers.ToString());
            sb.Append(" -fa ").Append(FlashAttention ? "on" : "off");
            sb.Append(" -ctk ").Append(CacheTypeK);
            sb.Append(" -ctv ").Append(CacheTypeV);
            if (IsMoe) sb.Append(" -ncmoe ").Append(CpuMoeLayers);
            sb.Append(" --cache-ram ").Append(PromptCacheMiB);
            sb.Append(" --host ").Append(AllowLan ? "0.0.0.0" : "127.0.0.1");
            sb.Append(" --port ").Append(Port);
            return sb.ToString();
        }

        private static int Clamp(int value, int min, int max)
        {
            return value < min ? min : (value > max ? max : value);
        }

        private static string NormalizeKvType(string value, string fallback)
        {
            if (string.Equals(value, "q8_0", StringComparison.OrdinalIgnoreCase)) return "q8_0";
            if (string.Equals(value, "q4_0", StringComparison.OrdinalIgnoreCase)) return "q4_0";
            if (string.Equals(value, "f16", StringComparison.OrdinalIgnoreCase)) return "f16";
            return fallback;
        }
    }

    internal sealed class ManualParameterDialog : Form
    {
        private readonly Func<ManualDeploymentParams> _defaultsFactory;
        private readonly NumericUpDown _threads;
        private readonly NumericUpDown _batchThreads;
        private readonly ComboBox _gpuMode;
        private readonly NumericUpDown _gpuLayers;
        private readonly CheckBox _isMoe;
        private readonly NumericUpDown _cpuMoeLayers;
        private readonly CheckBox _flashAttention;
        private readonly ComboBox _cacheK;
        private readonly ComboBox _cacheV;
        private readonly NumericUpDown _contextSize;
        private readonly NumericUpDown _promptCacheMiB;
        private readonly NumericUpDown _port;
        private readonly CheckBox _allowLan;
        private readonly ComboBox _webUiLang;
        private readonly TextBox _previewBox;
        private readonly string _baseBackend;
        private bool _updating;

        public ManualDeploymentParams ResultParams { get; private set; }

        public ManualParameterDialog(
            string targetDescription,
            ManualDeploymentParams initial,
            Func<ManualDeploymentParams> defaultsFactory)
        {
            _defaultsFactory = defaultsFactory;
            _baseBackend = initial != null && !string.IsNullOrWhiteSpace(initial.Backend) ? initial.Backend : "cpu";

            Text = "手动配置参数与微调";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.FromArgb(245, 246, 248);
            ForeColor = Color.FromArgb(24, 26, 31);
            ClientSize = new Size(700, 545);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(16, 14, 16, 14),
                BackColor = BackColor
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var headerLbl = new Label
            {
                Text = targetDescription,
                AutoSize = true,
                MaximumSize = new Size(660, 0),
                ForeColor = Color.FromArgb(55, 65, 81),
                Margin = new Padding(0, 0, 0, 10)
            };

            var card = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.White,
                Padding = new Padding(14, 12, 14, 12),
                BorderStyle = BorderStyle.FixedSingle
            };

            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                ColumnCount = 4,
                BackColor = Color.White
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

            _threads = CreateNumeric(1, 128, 1);
            _batchThreads = CreateNumeric(1, 256, 1);
            _gpuMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 148 };
            _gpuMode.Items.AddRange(new object[] { "全部卸载 (-1)", "纯 CPU (0)", "自定义层数" });
            _gpuLayers = CreateNumeric(0, 256, 1);
            _gpuLayers.Width = 72;

            var gpuFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), BackColor = Color.White };
            gpuFlow.Controls.Add(_gpuMode);
            gpuFlow.Controls.Add(_gpuLayers);

            _isMoe = new CheckBox { Text = "启用 MoE 推理", AutoSize = true, Margin = new Padding(0, 4, 8, 4), BackColor = Color.White };
            _cpuMoeLayers = CreateNumeric(0, 128, 1);

            _flashAttention = new CheckBox { Text = "Flash Attention (-fa on)", AutoSize = true, Margin = new Padding(0, 4, 0, 4), BackColor = Color.White };
            _cacheK = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
            _cacheK.Items.AddRange(new object[] { "f16", "q8_0", "q4_0" });
            _cacheV = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
            _cacheV.Items.AddRange(new object[] { "f16", "q8_0", "q4_0" });

            _contextSize = CreateNumeric(2048, 262144, 1024);
            _contextSize.ThousandsSeparator = true;
            _promptCacheMiB = CreateNumeric(0, 32768, 256);
            _promptCacheMiB.ThousandsSeparator = true;
            _port = CreateNumeric(1024, 65535, 1);
            _allowLan = new CheckBox { Text = "允许局域网访问 (0.0.0.0)", AutoSize = true, Margin = new Padding(0, 4, 0, 4), BackColor = Color.White };
            _webUiLang = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 178 };
            _webUiLang.Items.AddRange(new object[] { "中文界面（内置）", "原版英文（llama.cpp）" });

            AddPairRow(grid, 0, "推理线程 (-t)", _threads, "批处理线程 (-tb)", _batchThreads);
            AddSpanRow(grid, 1, "GPU 卸载 (-ngl)", gpuFlow);
            AddPairRow(grid, 2, "MoE 模式", _isMoe, "CPU MoE 层 (-ncmoe)", _cpuMoeLayers);
            AddSpanRow(grid, 3, "注意力加速", _flashAttention);
            AddPairRow(grid, 4, "K Cache (-ctk)", _cacheK, "V Cache (-ctv)", _cacheV);
            AddPairRow(grid, 5, "上下文 (-c)", _contextSize, "Prompt 缓存 (MiB)", _promptCacheMiB);
            AddPairRow(grid, 6, "服务端口 (--port)", _port, "Web 界面", _webUiLang);
            AddSpanRow(grid, 7, "网络监听", _allowLan);

            card.Controls.Add(grid);

            var previewPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 68,
                BackColor = Color.FromArgb(17, 24, 39),
                Padding = new Padding(10, 8, 10, 8),
                Margin = new Padding(0, 10, 0, 10)
            };
            _previewBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(17, 24, 39),
                ForeColor = Color.Gainsboro,
                Font = new Font("Consolas", 8.75F)
            };
            previewPanel.Controls.Add(_previewBox);

            var footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true,
                BackColor = BackColor,
                Margin = new Padding(0)
            };
            var cancelBtn = CreateButton("取消", Color.White, Color.FromArgb(24, 26, 31), () => { DialogResult = DialogResult.Cancel; Close(); });
            var saveBtn = CreateButton("保存并应用", Color.FromArgb(35, 99, 235), Color.White, OnSaveClicked);
            var resetBtn = CreateButton("恢复硬件推荐默认", Color.White, Color.FromArgb(24, 26, 31), OnResetDefaults);
            footer.Controls.Add(cancelBtn);
            footer.Controls.Add(saveBtn);
            footer.Controls.Add(resetBtn);

            root.Controls.Add(headerLbl, 0, 0);
            root.Controls.Add(card, 0, 1);
            root.Controls.Add(previewPanel, 0, 2);
            root.Controls.Add(footer, 0, 3);
            Controls.Add(root);

            WireEvents();
            LoadValues(initial ?? _defaultsFactory());
        }

        private void WireEvents()
        {
            _gpuMode.SelectedIndexChanged += (s, e) =>
            {
                if (_updating) return;
                _gpuLayers.Enabled = _gpuMode.SelectedIndex == 2;
                if (_gpuMode.SelectedIndex == 1) _gpuLayers.Value = 0;
                else if (_gpuMode.SelectedIndex == 2 && _gpuLayers.Value == 0) _gpuLayers.Value = 20;
                UpdatePreview();
            };
            _isMoe.CheckedChanged += (s, e) =>
            {
                if (_updating) return;
                _cpuMoeLayers.Enabled = _isMoe.Checked;
                if (_isMoe.Checked && _cpuMoeLayers.Value == 0) _cpuMoeLayers.Value = 34;
                UpdatePreview();
            };
            EventHandler refresh = (s, e) => { if (!_updating) UpdatePreview(); };
            _threads.ValueChanged += refresh;
            _batchThreads.ValueChanged += refresh;
            _gpuLayers.ValueChanged += refresh;
            _cpuMoeLayers.ValueChanged += refresh;
            _flashAttention.CheckedChanged += refresh;
            _cacheK.SelectedIndexChanged += refresh;
            _cacheV.SelectedIndexChanged += refresh;
            _contextSize.ValueChanged += refresh;
            _promptCacheMiB.ValueChanged += refresh;
            _port.ValueChanged += refresh;
            _allowLan.CheckedChanged += refresh;
            _webUiLang.SelectedIndexChanged += refresh;
        }

        private void LoadValues(ManualDeploymentParams p)
        {
            _updating = true;
            try
            {
                _threads.Value = p.Threads;
                _batchThreads.Value = p.BatchThreads;
                if (p.GpuLayers < 0)
                {
                    _gpuMode.SelectedIndex = 0;
                    _gpuLayers.Value = 0;
                    _gpuLayers.Enabled = false;
                }
                else if (p.GpuLayers == 0)
                {
                    _gpuMode.SelectedIndex = 1;
                    _gpuLayers.Value = 0;
                    _gpuLayers.Enabled = false;
                }
                else
                {
                    _gpuMode.SelectedIndex = 2;
                    _gpuLayers.Value = Math.Min(_gpuLayers.Maximum, p.GpuLayers);
                    _gpuLayers.Enabled = true;
                }
                _isMoe.Checked = p.IsMoe;
                _cpuMoeLayers.Value = p.CpuMoeLayers;
                _cpuMoeLayers.Enabled = p.IsMoe;
                _flashAttention.Checked = p.FlashAttention;
                SelectItem(_cacheK, p.CacheTypeK);
                SelectItem(_cacheV, p.CacheTypeV);
                _contextSize.Value = p.ContextSize;
                _promptCacheMiB.Value = p.PromptCacheMiB;
                _port.Value = p.Port;
                _allowLan.Checked = p.AllowLan;
                _webUiLang.SelectedIndex = string.Equals(p.WebUiLanguage, "en", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            }
            finally { _updating = false; }
            UpdatePreview();
        }

        private ManualDeploymentParams CollectParams()
        {
            var ngl = _gpuMode.SelectedIndex == 0 ? -1 : (_gpuMode.SelectedIndex == 1 ? 0 : (int)_gpuLayers.Value);
            return new ManualDeploymentParams
            {
                Threads = (int)_threads.Value,
                BatchThreads = (int)_batchThreads.Value,
                GpuLayers = ngl,
                IsMoe = _isMoe.Checked,
                CpuMoeLayers = _isMoe.Checked ? (int)_cpuMoeLayers.Value : 0,
                FlashAttention = _flashAttention.Checked,
                CacheTypeK = Convert.ToString(_cacheK.SelectedItem ?? "f16"),
                CacheTypeV = Convert.ToString(_cacheV.SelectedItem ?? "f16"),
                ContextSize = (int)_contextSize.Value,
                PromptCacheMiB = (int)_promptCacheMiB.Value,
                Port = (int)_port.Value,
                AllowLan = _allowLan.Checked,
                WebUiLanguage = _webUiLang.SelectedIndex == 1 ? "en" : "zh-CN",
                Backend = ngl == 0 ? "cpu" : _baseBackend
            };
        }

        private void UpdatePreview()
        {
            _previewBox.Text = "llama-server.exe 参数预览：" + Environment.NewLine + CollectParams().FormatPreviewFlags();
        }

        private void OnResetDefaults()
        {
            if (_defaultsFactory != null) LoadValues(_defaultsFactory());
        }

        private void OnSaveClicked()
        {
            var collected = CollectParams();
            if (!string.Equals(collected.CacheTypeV, "f16", StringComparison.OrdinalIgnoreCase) && !collected.FlashAttention)
            {
                var ans = MessageBox.Show(
                    "量化 V Cache（" + collected.CacheTypeV + "）在 llama.cpp 中需要启用 Flash Attention（-fa on）。\r\n是否自动启用 Flash Attention？",
                    "参数兼容性提示",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (ans != DialogResult.Yes) return;
                collected.FlashAttention = true;
            }
            ResultParams = collected;
            DialogResult = DialogResult.OK;
            Close();
        }

        private static NumericUpDown CreateNumeric(int min, int max, int increment)
        {
            return new NumericUpDown { Minimum = min, Maximum = max, Value = min, Increment = increment, Width = 110, Margin = new Padding(0, 3, 10, 3) };
        }

        private static void AddPairRow(TableLayoutPanel grid, int row, string label1, Control c1, string label2, Control c2)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(MakeCaption(label1), 0, row);
            grid.Controls.Add(c1, 1, row);
            grid.Controls.Add(MakeCaption(label2), 2, row);
            grid.Controls.Add(c2, 3, row);
        }

        private static void AddSpanRow(TableLayoutPanel grid, int row, string label, Control control)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(MakeCaption(label), 0, row);
            grid.Controls.Add(control, 1, row);
            grid.SetColumnSpan(control, 3);
        }

        private static Label MakeCaption(string text)
        {
            return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 7, 10, 5), ForeColor = Color.FromArgb(55, 65, 81) };
        }

        private static void SelectItem(ComboBox box, string value)
        {
            for (var i = 0; i < box.Items.Count; i++)
            {
                if (string.Equals(Convert.ToString(box.Items[i]), value, StringComparison.OrdinalIgnoreCase))
                {
                    box.SelectedIndex = i;
                    return;
                }
            }
            box.SelectedIndex = 0;
        }

        private static Button CreateButton(string text, Color back, Color fore, Action onClick)
        {
            var btn = new Button
            {
                Text = text,
                AutoSize = true,
                Height = 32,
                BackColor = back,
                ForeColor = fore,
                FlatStyle = FlatStyle.Flat,
                Padding = new Padding(12, 0, 12, 0),
                Margin = new Padding(6, 0, 0, 0),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = back == Color.White ? 1 : 0;
            btn.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            btn.Click += (s, e) => onClick();
            return btn;
        }
    }
}

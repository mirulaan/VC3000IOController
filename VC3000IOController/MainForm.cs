using Microsoft.Win32;
using VC3000IOController.Core;
using VC3000IOController.Networking;
using VC3000IOController.Services;
using VC3000IOController.UI;

namespace VC3000IOController;

public sealed class MainForm : Form
{
    private readonly IoCoordinatorService _ioService = new();
    private readonly CameraTriggerSequenceService _cameraSequenceService;
    private readonly TcpIoServer _tcpServer;
    private readonly CameraTriggerIndicatorPanel _indicatorPanel = new();
    private readonly LedIndicator[] _diIndicators = new LedIndicator[IoSnapshot.DiCount];
    private readonly Button[] _doButtons = new Button[IoSnapshot.DoCount];
    private readonly TabControl _tabControl = new()
    {
        Dock = DockStyle.Fill,
        // Bright tab strip (the tab pages keep their own dark background).
        BackColor = Color.FromArgb(240, 243, 248)
    };

    private string[] _diNames = AppSettings.CreateDefaultNames("DI", IoSnapshot.DiCount);
    private string[] _doNames = AppSettings.CreateDefaultNames("DO", IoSnapshot.DoCount);

    // Device Connection Controls (DIDO Settings tab)
    private readonly ComboBox _cbMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 278 };
    private readonly ComboBox _cbComPort = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 95 };
    private readonly Button _btnConnect = new() { Text = "Connect", Width = 100, Height = 28 };
    private readonly CheckBox _chkAutoConnect = new() { Text = "Auto-Conn", AutoSize = true, ForeColor = Color.Silver };
    private readonly CheckBox _chkWinStartup = new() { Text = "Win Startup", Checked = true, AutoSize = true, ForeColor = Color.Silver };
    private readonly Button _btnSaveConfig = new() { Text = "Save Config", Width = 95, Height = 28 };
    private readonly Label _lblDeviceStatus = new() { AutoSize = true, Text = "Disconnected", ForeColor = Color.LightCoral };

    // TCP Server Controls (DIDO Settings tab)
    private readonly TextBox _txtTcpIp = new() { Text = "0.0.0.0", Width = 105 };
    private readonly NumericUpDown _numTcpPort = new() { Minimum = 1, Maximum = 65535, Value = 5000, Width = 70 };
    private readonly Button _btnTcpToggle = new() { Text = "Start TCP", Width = 95, Height = 28 };
    private readonly CheckBox _chkAutoPush = new() { Text = "Push DI", Checked = true, AutoSize = true, ForeColor = Color.White };
    private readonly CheckBox _chkAutoStartTcp = new() { Text = "Auto-TCP", AutoSize = true, ForeColor = Color.Silver };
    private readonly Label _lblTcpClients = new() { AutoSize = true, Text = "Clients: 0", ForeColor = Color.Silver };

    // Camera Trigger Sequence (TCP Client) Controls (DIDO Settings tab)
    private readonly TextBox _txtCamIp = new() { Text = "127.0.0.1", Width = 105 };
    private readonly NumericUpDown _numCamPort = new() { Minimum = 1, Maximum = 65535, Value = 5000, Width = 70 };
    private readonly Button _btnCamSeqToggle = new() { Text = "Start Sequence", Width = 115, Height = 28 };
    private readonly CheckBox _chkAutoSeq = new() { Text = "Auto-Seq", Checked = true, AutoSize = true, ForeColor = Color.Silver };
    private readonly Label _lblCamSeqStatus = new() { AutoSize = true, Text = "Idle | TCP: Disconnected", ForeColor = Color.Silver };

    // DIDO Settings Tab DI / DO Controls
    private readonly Button _btnRefreshDi = new() { Text = "Refresh DI", Width = 90, Height = 26 };
    private readonly ComboBox _cbDiPol = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
    private readonly ComboBox _cbDoPol = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
    private readonly Label _lblSimHint = new() { AutoSize = true, Text = "Tip: Click DI indicators in Simulation mode to trigger inputs.", ForeColor = Color.FromArgb(145, 200, 255), Visible = false };
    private readonly RadioButton _rbToggleMode = new() { Text = "Toggle (ON/OFF)", Checked = true, AutoSize = true, ForeColor = Color.White };
    private readonly RadioButton _rbPulseMode = new() { Text = "Pulse (ms)", AutoSize = true, ForeColor = Color.White };
    private readonly NumericUpDown _numPulseMs = new() { Minimum = 10, Maximum = 30000, Value = 500, Increment = 50, Width = 75 };
    private readonly Button _btnAllOn = new() { Text = "All ON", Width = 80, Height = 26 };
    private readonly Button _btnAllOff = new() { Text = "All OFF", Width = 80, Height = 26 };
    private readonly CheckBox _chkBuzzerEnabled = new() { Text = "NG Buzzer (DO 2)", Checked = true, AutoSize = true, ForeColor = Color.White };
    private readonly NumericUpDown _numBuzzerIntervalMs = new() { Minimum = 50, Maximum = 5000, Value = 200, Increment = 50, Width = 68 };
    private readonly NumericUpDown _numBuzzerDurationMs = new() { Minimum = 200, Maximum = 60000, Value = 5000, Increment = 500, Width = 75 };

    // Version & Config Status Strip
    private readonly ToolStripStatusLabel _lblControlVer = new();
    private readonly ToolStripStatusLabel _lblSdkVer = new();
    private readonly ToolStripStatusLabel _lblDidoSummary = new();
    private readonly ToolStripStatusLabel _lblConfigStatus = new();

    private bool _isLoadingSettings;
    private NotifyIcon? _trayIcon;
    private bool _allowExit;
    private bool _trayHintShown;

    // Log Controls
    private readonly RichTextBox _rtbLog = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BackColor = Color.FromArgb(20, 23, 28),
        ForeColor = Color.FromArgb(215, 222, 232),
        Font = new Font("Consolas", 9f),
        BorderStyle = BorderStyle.None
    };

    public MainForm()
    {
        _tcpServer = new TcpIoServer(_ioService);
        _cameraSequenceService = new CameraTriggerSequenceService(_ioService);

        Text = $"VC3000 Vision Controller {AppVersionInfo.ControlVersion} — 8 DI / 16 DO & TCP Server";
        Icon = TryLoadAppIcon();
        Size = new Size(1120, 790);
        MinimumSize = new Size(1100, 760);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(26, 29, 36);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9f);

        BuildLayout();
        InitializeTrayIcon();
        PopulateOptions();
        LoadSavedSettings();
        WireEvents();
        UpdateUiState(false);
        UpdateResponsiveCommLabels();
        PopulateVersionStatus();
        Shown += (_, _) => ApplyStartupAutomation();
    }

    private void BuildLayout()
    {
        var tabMain = BuildMainTab();
        var tabDido = BuildDidoSettingsTab();

        _tabControl.TabPages.Add(tabMain);
        _tabControl.TabPages.Add(tabDido);

        var statusStrip = new StatusStrip
        {
            BackColor = Color.FromArgb(20, 23, 28),
            ForeColor = Color.Silver,
            SizingGrip = false
        };
        _lblControlVer.ForeColor = Color.FromArgb(130, 210, 255);
        _lblSdkVer.ForeColor = Color.Silver;
        _lblDidoSummary.ForeColor = Color.FromArgb(245, 210, 120);
        _lblConfigStatus.ForeColor = Color.FromArgb(150, 220, 175);
        statusStrip.Items.AddRange(new ToolStripItem[]
        {
            _lblControlVer,
            new ToolStripSeparator(),
            _lblSdkVer,
            new ToolStripSeparator(),
            _lblDidoSummary,
            new ToolStripSeparator(),
            _lblConfigStatus
        });

        Controls.Add(_tabControl);
        Controls.Add(statusStrip);
    }

    private TabPage BuildMainTab()
    {
        var page = new TabPage("Main")
        {
            BackColor = Color.FromArgb(26, 29, 36),
            ForeColor = Color.White,
            Padding = new Padding(6)
        };
        page.Controls.Add(_indicatorPanel);
        return page;
    }

    private TabPage BuildDidoSettingsTab()
    {
        var page = new TabPage("DIDO Settings")
        {
            BackColor = Color.FromArgb(18, 21, 27),
            ForeColor = Color.White,
            Padding = new Padding(8)
        };

        StyleDarkInput(_txtTcpIp);
        StyleDarkInput(_txtCamIp);
        StyleDarkNumeric(_numTcpPort);
        StyleDarkNumeric(_numCamPort);
        StyleDarkNumeric(_numPulseMs);
        StyleDarkNumeric(_numBuzzerIntervalMs);
        StyleDarkNumeric(_numBuzzerDurationMs);
        StyleDarkCombo(_cbMode);
        StyleDarkCombo(_cbComPort);
        _cbDiPol.Items.AddRange(new object[] { "PNP", "NPN" });
        _cbDoPol.Items.AddRange(new object[] { "PNP", "NPN" });
        StyleDarkCombo(_cbDiPol);
        StyleDarkCombo(_cbDoPol);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 138f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 70f));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 30f));

        // 1. Top Panel: Row 0 = Device Connection, Row 1 = Dual Comms (TCP Server | Camera Trigger TCP)
        var topGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0)
        };
        topGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        topGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 72f));
        topGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 66f));

        var devBar = CreateAlignedToolbar(
            MakeLabel("Mode:"), _cbMode,
            MakeLabel("COM:"), _cbComPort,
            StyleActionButton(_btnConnect, Color.FromArgb(41, 128, 185)),
            _chkAutoConnect,
            _chkWinStartup,
            StyleActionButton(_btnSaveConfig, Color.FromArgb(52, 60, 74)),
            _lblDeviceStatus);
        var cardDevice = CreateIndustrialCard("VC3000 DEVICE CONNECTION", devBar, new Padding(0, 0, 0, 6));

        var commSplit = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0)
        };
        commSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        commSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        commSplit.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        _txtTcpIp.Width = 82;
        _numTcpPort.Width = 56;
        _btnTcpToggle.Width = 78;
        var tcpBar = CreateAlignedToolbar(
            MakeLabel("IP:"), _txtTcpIp,
            MakeLabel("Port:"), _numTcpPort,
            StyleActionButton(_btnTcpToggle, Color.FromArgb(39, 174, 96)),
            _chkAutoStartTcp,
            _chkAutoPush,
            _lblTcpClients);
        var cardTcp = CreateIndustrialCard("TCP SERVER (HERCULES)", tcpBar, new Padding(0, 0, 4, 0));

        _txtCamIp.Width = 82;
        _numCamPort.Width = 56;
        _btnCamSeqToggle.Width = 98;
        _lblCamSeqStatus.Text = "Idle";
        var camBar = CreateAlignedToolbar(
            MakeLabel("IP:"), _txtCamIp,
            MakeLabel("Port:"), _numCamPort,
            StyleActionButton(_btnCamSeqToggle, Color.FromArgb(39, 174, 96)),
            _chkAutoSeq,
            _lblCamSeqStatus);
        var cardCam = CreateIndustrialCard("CAMERA TRIGGER (TCP CLIENT)", camBar, new Padding(4, 0, 0, 0));

        commSplit.Controls.Add(cardTcp, 0, 0);
        commSplit.Controls.Add(cardCam, 1, 0);

        topGrid.Controls.Add(cardDevice, 0, 0);
        topGrid.Controls.Add(commSplit, 0, 1);
        root.Controls.Add(topGrid, 0, 0);

        // 2. Middle Split (8 DI left, 16 DO right)
        var ioSplit = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 6, 0, 6)
        };
        ioSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36f));
        ioSplit.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64f));
        ioSplit.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var diLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(6) };
        diLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        diLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        diLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var diToolbar = CreateAlignedToolbar(
            StyleActionButton(_btnRefreshDi, Color.FromArgb(52, 60, 74)),
            MakeLabel("DI Pol:"), _cbDiPol);
        diToolbar.Height = 32;
        diToolbar.Padding = new Padding(4, 0, 4, 0);
        diLayout.Controls.Add(diToolbar, 0, 0);

        var diGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4, Padding = new Padding(2, 6, 2, 2) };
        diGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        diGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        for (int r = 0; r < 4; r++) diGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25f));

        for (int i = 0; i < IoSnapshot.DiCount; i++)
        {
            int channel = i + 1;
            var led = new LedIndicator
            {
                Channel = channel,
                ChannelLabel = _diNames[i],
                Dock = DockStyle.Fill,
                Margin = new Padding(4)
            };
            led.Click += (_, _) => _ioService.ToggleSimulatedInput(channel);
            _diIndicators[i] = led;
            diGrid.Controls.Add(led, i % 2, i / 2);
        }
        diLayout.Controls.Add(diGrid, 0, 1);
        diLayout.Controls.Add(_lblSimHint, 0, 2);
        var cardDi = CreateIndustrialCard("DIGITAL INPUTS (8 DI)", diLayout, new Padding(0, 0, 4, 0));

        var doLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(6) };
        doLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        doLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        doLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        doLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var doToolbar = CreateAlignedToolbar(
            _rbToggleMode,
            _rbPulseMode,
            _numPulseMs,
            StyleActionButton(_btnAllOn, Color.FromArgb(39, 174, 96)),
            StyleActionButton(_btnAllOff, Color.FromArgb(192, 57, 43)),
            MakeLabel("DO Pol:"), _cbDoPol);
        doToolbar.Height = 32;
        doToolbar.Padding = new Padding(4, 0, 4, 0);
        doLayout.Controls.Add(doToolbar, 0, 0);

        var buzzerToolbar = CreateAlignedToolbar(
            _chkBuzzerEnabled,
            MakeLabel("Blink (ms):"),
            _numBuzzerIntervalMs,
            MakeLabel("Duration (ms):"),
            _numBuzzerDurationMs);
        buzzerToolbar.Height = 30;
        buzzerToolbar.Padding = new Padding(4, 0, 4, 0);
        doLayout.Controls.Add(buzzerToolbar, 0, 1);

        var doGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 4, Padding = new Padding(2, 6, 2, 2) };
        for (int c = 0; c < 4; c++) doGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        for (int r = 0; r < 4; r++) doGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25f));

        for (int i = 0; i < IoSnapshot.DoCount; i++)
        {
            int channel = i + 1;
            var btn = new Button
            {
                Text = $"{_doNames[i]}\nOFF",
                Dock = DockStyle.Fill,
                Margin = new Padding(4),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                BackColor = Color.FromArgb(28, 33, 42),
                ForeColor = Color.FromArgb(215, 224, 238),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = Color.FromArgb(58, 66, 80);
            btn.Click += (_, _) => HandleDoButtonClick(channel);
            _doButtons[i] = btn;
            doGrid.Controls.Add(btn, i % 4, i / 4);
        }
        doLayout.Controls.Add(doGrid, 0, 2);
        var cardDo = CreateIndustrialCard("DIGITAL OUTPUTS (16 DO)", doLayout, new Padding(4, 0, 0, 0));

        ioSplit.Controls.Add(cardDi, 0, 0);
        ioSplit.Controls.Add(cardDo, 1, 0);
        root.Controls.Add(ioSplit, 0, 1);

        // 3. Bottom Log Panel
        var logLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(6) };
        logLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        logLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        logLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var logBtnPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(6, 0, 0, 0) };
        var btnClearLog = new Button { Text = "Clear Log", Width = 88, Height = 28 };
        var btnSaveLog = new Button { Text = "Save Log", Width = 88, Height = 28 };
        StyleActionButton(btnClearLog, Color.FromArgb(52, 60, 74));
        StyleActionButton(btnSaveLog, Color.FromArgb(52, 60, 74));
        btnClearLog.Click += (_, _) => _rtbLog.Clear();
        btnSaveLog.Click += (_, _) => SaveLogToFile();
        logBtnPanel.Controls.Add(btnClearLog);
        logBtnPanel.Controls.Add(btnSaveLog);

        logLayout.Controls.Add(_rtbLog, 0, 0);
        logLayout.Controls.Add(logBtnPanel, 1, 0);
        var cardLog = CreateIndustrialCard("COMMUNICATION & EVENT LOG", logLayout, new Padding(0));
        root.Controls.Add(cardLog, 0, 2);

        page.Controls.Add(root);
        return page;
    }

    private void PopulateOptions()
    {
        _cbMode.Items.Add(new ModeItem("Serial IO Board (VC3000)", IoBackendMode.SerialBoard));
        _cbMode.Items.Add(new ModeItem("Mainboard GPIO (Admin)", IoBackendMode.MainboardGpio));
        _cbMode.Items.Add(new ModeItem("Simulation (Virtual IO)", IoBackendMode.Simulation));
        _cbMode.SelectedIndex = 0;

        foreach (string port in GetAvailableComPorts())
        {
            _cbComPort.Items.Add(port);
        }
        _cbComPort.SelectedIndex = 0;
    }

    private void WireEvents()
    {
        _cbMode.SelectedIndexChanged += (_, _) =>
        {
            var mode = GetSelectedMode();
            _cbComPort.Enabled = mode == IoBackendMode.SerialBoard && !_ioService.IsConnected;
            SaveCurrentSettings();
        };

        _cbComPort.SelectedIndexChanged += (_, _) => SaveCurrentSettings();

        _cbDiPol.SelectedIndexChanged += (_, _) =>
        {
            if (_isLoadingSettings) return;
            if (Enum.TryParse<PolarityMode>(_cbDiPol.SelectedItem?.ToString(), out var pol))
            {
                SafeExecute(() => _ioService.SetDiPolarity(pol));
            }
            SaveCurrentSettings();
        };
        _cbDoPol.SelectedIndexChanged += (_, _) =>
        {
            if (_isLoadingSettings) return;
            if (Enum.TryParse<PolarityMode>(_cbDoPol.SelectedItem?.ToString(), out var pol))
            {
                SafeExecute(() => _ioService.SetDoPolarity(pol));
            }
            SaveCurrentSettings();
        };

        _rbToggleMode.CheckedChanged += (_, _) => SaveCurrentSettings();
        _rbPulseMode.CheckedChanged += (_, _) => SaveCurrentSettings();
        AttachAutoMaxClamp(_numPulseMs, _ => SaveCurrentSettings());
        _chkBuzzerEnabled.CheckedChanged += (_, _) =>
        {
            _cameraSequenceService.BuzzerEnabled = _chkBuzzerEnabled.Checked;
            _numBuzzerIntervalMs.Enabled = _chkBuzzerEnabled.Checked;
            _numBuzzerDurationMs.Enabled = _chkBuzzerEnabled.Checked;
            SaveCurrentSettings();
        };
        AttachAutoMaxClamp(_numBuzzerIntervalMs, ms =>
        {
            _cameraSequenceService.BuzzerIntervalMs = ms;
            SaveCurrentSettings();
        });
        AttachAutoMaxClamp(_numBuzzerDurationMs, ms =>
        {
            _cameraSequenceService.BuzzerDurationMs = ms;
            SaveCurrentSettings();
        });
        _txtTcpIp.Leave += (_, _) => SaveCurrentSettings();
        _numTcpPort.ValueChanged += (_, _) => SaveCurrentSettings();
        _chkAutoPush.CheckedChanged += (_, _) => SaveCurrentSettings();
        _chkAutoConnect.CheckedChanged += (_, _) => SaveCurrentSettings();
        _chkWinStartup.CheckedChanged += (_, _) =>
        {
            ApplyWindowsStartupSetting(_chkWinStartup.Checked);
            SaveCurrentSettings();
        };
        _chkAutoStartTcp.CheckedChanged += (_, _) => SaveCurrentSettings();
        _txtCamIp.Leave += (_, _) => SaveCurrentSettings();
        _numCamPort.ValueChanged += (_, _) => SaveCurrentSettings();
        _chkAutoSeq.CheckedChanged += (_, _) => SaveCurrentSettings();

        _btnSaveConfig.Click += (_, _) => SaveCurrentSettings(forceLog: true);
        _btnConnect.Click += (_, _) => ToggleDeviceConnection();
        _btnRefreshDi.Click += (_, _) => SafeExecute(() => _ioService.RefreshNow(logRawDetails: true));
        _btnAllOn.Click += (_, _) => SafeExecute(() => _ioService.SetAllDigitalOutputs(true));
        _btnAllOff.Click += (_, _) => SafeExecute(() => _ioService.SetAllDigitalOutputs(false));
        _btnTcpToggle.Click += (_, _) => ToggleTcpServer();

        _ioService.LogMessage += (_, msg) => AppendLog(msg);
        _ioService.ConnectionStateChanged += (_, connected) => RunOnUi(() => UpdateUiState(connected));
        _ioService.SnapshotUpdated += (_, snap) => RunOnUi(() => RenderSnapshot(snap));
        _ioService.PolarityChanged += (_, _) => RunOnUi(() =>
        {
            // Keep the selectors in sync when polarity changes via TCP or config reload.
            _cbDiPol.SelectedItem = _ioService.DiPolarity.ToString();
            _cbDoPol.SelectedItem = _ioService.DoPolarity.ToString();
            if (_ioService.IsConnected)
            {
                _lblDeviceStatus.Text = _ioService.DeviceInfo;
            }
            UpdateDidoStatusSummary();
        });
        _ioService.DigitalInputChanged += async (_, ev) =>
        {
            if (_chkAutoPush.Checked && _tcpServer.IsRunning)
            {
                string payload = $"EVT:DI{ev.Channel}={(ev.State ? 1 : 0)},MASK={ev.MaskBits}";
                await _tcpServer.BroadcastAsync(payload).ConfigureAwait(false);
            }
        };

        _tcpServer.LogMessage += (_, msg) => AppendLog(msg);
        _tcpServer.ClientCountChanged += (_, count) => RunOnUi(() => _lblTcpClients.Text = $"Clients: {count}");
        SizeChanged += (_, _) => UpdateResponsiveCommLabels();

        _btnCamSeqToggle.Click += (_, _) =>
        {
            if (_cameraSequenceService.IsRunning)
            {
                _cameraSequenceService.Stop();
            }
            else
            {
                SafeExecute(() => _cameraSequenceService.Start(_txtCamIp.Text.Trim(), (int)_numCamPort.Value));
            }
        };

        _cameraSequenceService.LogMessage += (_, msg) => AppendLog(msg);
        _cameraSequenceService.StateChanged += (_, state) => RunOnUi(() =>
        {
            _indicatorPanel.UpdateSequenceState(state);
            _btnCamSeqToggle.Text = state.IsRunning ? "Stop Sequence" : "Start Sequence";
            _btnCamSeqToggle.BackColor = state.IsRunning
                ? Color.FromArgb(192, 57, 43)
                : Color.FromArgb(39, 174, 96);
            _txtCamIp.Enabled = !state.IsRunning;
            _numCamPort.Enabled = !state.IsRunning;
            _lblCamSeqStatus.Text = $"{(state.IsRunning ? state.StepName : "Idle")} | TCP: {(state.TcpConnected ? "Connected" : "Disconnected")}";
            _lblCamSeqStatus.ForeColor = state.TcpConnected ? Color.FromArgb(110, 235, 160) : Color.Silver;
        });

        FormClosing += (_, e) =>
        {
            if (!_allowExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                if (!_trayHintShown)
                {
                    _trayHintShown = true;
                    _trayIcon?.ShowBalloonTip(2500, "VC3000 Vision Controller",
                        "Minimized to system tray. Right-click the tray icon and select Exit to close.", ToolTipIcon.Info);
                }
                return;
            }

            SaveCurrentSettings();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            _cameraSequenceService.Dispose();
            _tcpServer.Dispose();
            _ioService.Dispose();
        };
    }

    private void LoadSavedSettings()
    {
        _isLoadingSettings = true;
        try
        {
            var settings = AppConfigManager.Load();

            for (int i = 0; i < _cbMode.Items.Count; i++)
            {
                if (_cbMode.Items[i] is ModeItem item && item.Mode == settings.BackendMode)
                {
                    _cbMode.SelectedIndex = i;
                    break;
                }
            }

            if (!_cbComPort.Items.Contains(settings.ComPort))
            {
                _cbComPort.Items.Add(settings.ComPort);
            }
            _cbComPort.SelectedItem = settings.ComPort;

            _ioService.PollIntervalMs = settings.PollIntervalMs;
            _ioService.SetDiPolarity(settings.DiPolarity);
            _ioService.SetDoPolarity(settings.DoPolarity);
            _cbDiPol.SelectedItem = settings.DiPolarity.ToString();
            _cbDoPol.SelectedItem = settings.DoPolarity.ToString();

            _rbPulseMode.Checked = settings.DoActionMode == DoActionMode.Pulse;
            _rbToggleMode.Checked = settings.DoActionMode != DoActionMode.Pulse;
            _numPulseMs.Value = Math.Clamp(settings.PulseDurationMs, (int)_numPulseMs.Minimum, (int)_numPulseMs.Maximum);

            _txtTcpIp.Text = settings.TcpListenIp;
            _numTcpPort.Value = Math.Clamp(settings.TcpPort, (int)_numTcpPort.Minimum, (int)_numTcpPort.Maximum);
            _chkAutoPush.Checked = settings.TcpAutoPushDi;
            _chkAutoConnect.Checked = settings.AutoConnectOnStartup;
            _chkWinStartup.Checked = settings.RunOnWindowsStartup;
            ApplyWindowsStartupSetting(settings.RunOnWindowsStartup);
            _chkAutoStartTcp.Checked = settings.AutoStartTcpOnStartup;
            _txtCamIp.Text = settings.CameraIp;
            _numCamPort.Value = Math.Clamp(settings.CameraPort, (int)_numCamPort.Minimum, (int)_numCamPort.Maximum);
            _chkAutoSeq.Checked = settings.AutoStartSequenceOnConnect;
            _chkBuzzerEnabled.Checked = settings.BuzzerEnabled;
            _numBuzzerIntervalMs.Value = Math.Clamp(settings.BuzzerIntervalMs, (int)_numBuzzerIntervalMs.Minimum, (int)_numBuzzerIntervalMs.Maximum);
            _numBuzzerDurationMs.Value = Math.Clamp(settings.BuzzerDurationMs, (int)_numBuzzerDurationMs.Minimum, (int)_numBuzzerDurationMs.Maximum);
            _numBuzzerIntervalMs.Enabled = settings.BuzzerEnabled;
            _numBuzzerDurationMs.Enabled = settings.BuzzerEnabled;
            _cameraSequenceService.BuzzerEnabled = settings.BuzzerEnabled;
            _cameraSequenceService.BuzzerIntervalMs = (int)_numBuzzerIntervalMs.Value;
            _cameraSequenceService.BuzzerDurationMs = (int)_numBuzzerDurationMs.Value;

            _diNames = settings.DiNames;
            _doNames = settings.DoNames;
            ApplyChannelLabelsToUi();

            UpdateDidoStatusSummary();
            _lblConfigStatus.Text = $"Config: {AppVersionInfo.ConfigFileName} (Loaded)";
            AppendLog($"Loaded config: {AppConfigManager.DefaultConfigPath}");
        }
        finally
        {
            _isLoadingSettings = false;
        }
    }

    private void SaveCurrentSettings(bool forceLog = false)
    {
        if (_isLoadingSettings) return;

        try
        {
            var settings = new AppSettings
            {
                BackendMode = GetSelectedMode(),
                ComPort = _cbComPort.SelectedItem?.ToString() ?? "COM1",
                DiPolarity = _ioService.DiPolarity,
                DoPolarity = _ioService.DoPolarity,
                PollIntervalMs = _ioService.PollIntervalMs,
                DoActionMode = _rbPulseMode.Checked ? DoActionMode.Pulse : DoActionMode.Toggle,
                PulseDurationMs = (int)_numPulseMs.Value,
                TcpListenIp = string.IsNullOrWhiteSpace(_txtTcpIp.Text) ? "0.0.0.0" : _txtTcpIp.Text.Trim(),
                TcpPort = (int)_numTcpPort.Value,
                TcpAutoPushDi = _chkAutoPush.Checked,
                AutoConnectOnStartup = _chkAutoConnect.Checked,
                RunOnWindowsStartup = _chkWinStartup.Checked,
                AutoStartTcpOnStartup = _chkAutoStartTcp.Checked,
                CameraIp = string.IsNullOrWhiteSpace(_txtCamIp.Text) ? "127.0.0.1" : _txtCamIp.Text.Trim(),
                CameraPort = (int)_numCamPort.Value,
                AutoStartSequenceOnConnect = _chkAutoSeq.Checked,
                BuzzerEnabled = _chkBuzzerEnabled.Checked,
                BuzzerIntervalMs = (int)_numBuzzerIntervalMs.Value,
                BuzzerDurationMs = (int)_numBuzzerDurationMs.Value,
                DiNames = (string[])_diNames.Clone(),
                DoNames = (string[])_doNames.Clone()
            };

            AppConfigManager.Save(settings);
            _lblConfigStatus.Text = $"Config: {AppVersionInfo.ConfigFileName} (Saved {DateTime.Now:HH:mm:ss})";
            if (forceLog)
            {
                AppendLog($"Saved config to {AppConfigManager.DefaultConfigPath}");
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Save config failed: {ex.Message}");
        }
    }

    private void ApplyChannelLabelsToUi()
    {
        for (int i = 0; i < IoSnapshot.DiCount; i++)
        {
            _diIndicators[i].ChannelLabel = _diNames[i];
        }
        RenderSnapshot(_ioService.GetCurrentSnapshot());
    }

    private void PopulateVersionStatus()
    {
        _lblControlVer.Text = $"Control: {AppVersionInfo.ControlVersion}";
        _lblSdkVer.Text = $"SDK: {AppVersionInfo.GetSdkVersionString()}";
        UpdateDidoStatusSummary();
    }

    private void UpdateDidoStatusSummary()
    {
        _lblDidoSummary.Text = $"DI Pol: {_ioService.DiPolarity} | DO Pol: {_ioService.DoPolarity} | Poll: {_ioService.PollIntervalMs} ms";
    }

    private void ApplyStartupAutomation()
    {
        if (_chkAutoStartTcp.Checked && !_tcpServer.IsRunning)
        {
            ToggleTcpServer();
        }
        if (_chkAutoConnect.Checked && !_ioService.IsConnected)
        {
            ToggleDeviceConnection();
        }
    }

    private void ToggleDeviceConnection()
    {
        if (_ioService.IsConnected)
        {
            _cameraSequenceService.Stop();
            _ioService.Disconnect();
            return;
        }

        var mode = GetSelectedMode();
        var options = new IoConnectionOptions
        {
            ComPort = _cbComPort.SelectedItem?.ToString() ?? "COM1",
            DiPolarity = _ioService.DiPolarity,
            DoPolarity = _ioService.DoPolarity
        };

        try
        {
            _ioService.Connect(mode, options);
        }
        catch (Exception ex)
        {
            AppendLog($"Connect failed: {ex.Message}");
            MessageBox.Show(this, ex.Message, "Connection Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ToggleTcpServer()
    {
        if (_tcpServer.IsRunning)
        {
            _tcpServer.Stop();
            _btnTcpToggle.Text = "Start TCP";
            _btnTcpToggle.BackColor = Color.FromArgb(39, 174, 96);
            _txtTcpIp.Enabled = true;
            _numTcpPort.Enabled = true;
            return;
        }

        try
        {
            _tcpServer.Start(_txtTcpIp.Text.Trim(), (int)_numTcpPort.Value);
            _btnTcpToggle.Text = "Stop TCP";
            _btnTcpToggle.BackColor = Color.FromArgb(192, 57, 43);
            _txtTcpIp.Enabled = false;
            _numTcpPort.Enabled = false;
        }
        catch (Exception ex)
        {
            AppendLog($"TCP start failed: {ex.Message}");
            MessageBox.Show(this, ex.Message, "TCP Server Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void HandleDoButtonClick(int channel)
    {
        SafeExecute(() =>
        {
            if (_rbPulseMode.Checked)
            {
                _ioService.PulseDigitalOutput(channel, (int)_numPulseMs.Value);
            }
            else
            {
                _ioService.ToggleDigitalOutput(channel);
            }
        });
    }

    private void RenderSnapshot(IoSnapshot snapshot)
    {
        for (int i = 0; i < IoSnapshot.DiCount; i++)
        {
            _diIndicators[i].IsActive = snapshot.DigitalInputs[i];
        }

        for (int i = 0; i < IoSnapshot.DoCount; i++)
        {
            bool on = snapshot.DigitalOutputs[i];
            var btn = _doButtons[i];
            btn.Text = $"{_doNames[i]}\n{(on ? "ON" : "OFF")}";
            btn.BackColor = on ? Color.FromArgb(20, 62, 42) : Color.FromArgb(28, 33, 42);
            btn.ForeColor = on ? Color.White : Color.FromArgb(205, 214, 228);
            btn.FlatAppearance.BorderColor = on ? Color.FromArgb(34, 197, 94) : Color.FromArgb(58, 66, 80);
        }

        _indicatorPanel.UpdateIoSnapshot(snapshot);
    }

    private void UpdateUiState(bool connected)
    {
        var mode = GetSelectedMode();
        _cbMode.Enabled = !connected;
        _cbComPort.Enabled = !connected && mode == IoBackendMode.SerialBoard;
        _btnConnect.Text = connected ? "Disconnect" : "Connect";
        _btnConnect.BackColor = connected ? Color.FromArgb(192, 57, 43) : Color.FromArgb(41, 128, 185);
        _lblDeviceStatus.Text = connected ? _ioService.DeviceInfo : "Disconnected";
        _lblDeviceStatus.ForeColor = connected ? Color.FromArgb(110, 235, 160) : Color.LightCoral;

        _btnRefreshDi.Enabled = connected;
        _btnAllOn.Enabled = connected;
        _btnAllOff.Enabled = connected;
        _btnCamSeqToggle.Enabled = connected;
        foreach (var btn in _doButtons)
        {
            btn.Enabled = connected;
        }

        bool simActive = connected && _ioService.CurrentMode == IoBackendMode.Simulation;
        _lblSimHint.Visible = simActive;
        foreach (var led in _diIndicators)
        {
            led.InteractiveHint = simActive;
        }
        _indicatorPanel.UpdateDeviceConnected(connected);
        _indicatorPanel.UpdateIoSnapshot(_ioService.GetCurrentSnapshot());

        if (connected && _chkAutoSeq.Checked && !_cameraSequenceService.IsRunning)
        {
            SafeExecute(() => _cameraSequenceService.Start(_txtCamIp.Text.Trim(), (int)_numCamPort.Value));
        }
    }

    private static Icon TryLoadAppIcon()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                return Icon.ExtractAssociatedIcon(exe) ?? SystemIcons.Application;
            }
        }
        catch
        {
            // Fallback below
        }
        return SystemIcons.Application;
    }

    private void InitializeTrayIcon()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Show Window", null, (_, _) => RestoreFromTray());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) =>
        {
            _allowExit = true;
            Close();
        });

        _trayIcon = new NotifyIcon
        {
            Icon = Icon ?? SystemIcons.Application,
            Text = "VC3000 Vision Controller",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
    }

    private void RestoreFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }
        Activate();
    }

    private void ApplyWindowsStartupSetting(bool enabled)
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath) ||
                !exePath.EndsWith("VC3000IOController.exe", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            if (key == null) return;

            const string appName = "VC3000IOController";
            if (enabled)
            {
                key.SetValue(appName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(appName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Windows startup setting error: {ex.Message}");
        }
    }

    private void UpdateResponsiveCommLabels()
    {
        bool showDetails = WindowState == FormWindowState.Maximized || ClientSize.Width >= 1280;
        _lblTcpClients.Visible = showDetails;
        _lblCamSeqStatus.Visible = showDetails;
    }

    private IoBackendMode GetSelectedMode() =>
        _cbMode.SelectedItem is ModeItem item ? item.Mode : IoBackendMode.SerialBoard;

    private void SafeExecute(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            AppendLog($"Operation error: {ex.Message}");
        }
    }

    private void AppendLog(string message)
    {
        RunOnUi(() =>
        {
            if (_rtbLog.Lines.Length > 500)
            {
                _rtbLog.Clear();
            }
            _rtbLog.AppendText($"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
            _rtbLog.ScrollToCaret();
        });
    }

    private void SaveLogToFile()
    {
        using var sfd = new SaveFileDialog
        {
            Filter = "Text Log (*.txt)|*.txt|All Files (*.*)|*.*",
            FileName = $"VC3000_IO_Log_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
        };
        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            File.WriteAllText(sfd.FileName, _rtbLog.Text);
        }
    }

    private void RunOnUi(Action action)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(action);
        }
        else
        {
            action();
        }
    }

    private void AttachAutoMaxClamp(NumericUpDown numeric, Action<int> onApply)
    {
        numeric.ValueChanged += (_, _) => onApply((int)numeric.Value);
        numeric.Leave += (_, _) =>
        {
            int clamped = Math.Clamp((int)numeric.Value, (int)numeric.Minimum, (int)numeric.Maximum);
            if (numeric.Value != clamped) numeric.Value = clamped;
            onApply(clamped);
        };

        var editBox = numeric.Controls.OfType<TextBox>().FirstOrDefault();
        if (editBox == null) return;

        editBox.TextChanged += (_, _) =>
        {
            if (_isLoadingSettings) return;
            if (long.TryParse(editBox.Text.Trim(), out long typed))
            {
                if (typed > (long)numeric.Maximum)
                {
                    int max = (int)numeric.Maximum;
                    numeric.Value = max;
                    editBox.Text = max.ToString();
                    editBox.SelectionStart = editBox.Text.Length;
                    onApply(max);
                }
                else if (typed >= (long)numeric.Minimum)
                {
                    onApply((int)typed);
                }
            }
        };

        editBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                long typed = long.TryParse(editBox.Text.Trim(), out long parsed) ? parsed : (long)numeric.Value;
                int clamped = (int)Math.Clamp(typed, (long)numeric.Minimum, (long)numeric.Maximum);
                numeric.Value = clamped;
                editBox.Text = clamped.ToString();
                editBox.SelectionStart = editBox.Text.Length;
                onApply(clamped);
            }
        };
    }

    private static string[] GetAvailableComPorts()
    {
        var ports = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
            if (key != null)
            {
                foreach (string valueName in key.GetValueNames())
                {
                    if (key.GetValue(valueName) is string portName && !string.IsNullOrWhiteSpace(portName))
                    {
                        ports.Add(portName.Trim());
                    }
                }
            }
        }
        catch
        {
            // Fallback to COM1..COM12 below
        }

        for (int i = 1; i <= 12; i++)
        {
            ports.Add($"COM{i}");
        }

        return ports.OrderBy(p => int.TryParse(p.AsSpan(3), out int n) ? n : 999).ToArray();
    }

    private static TableLayoutPanel CreateAlignedToolbar(params Control[] controls)
    {
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = controls.Length + 1,
            RowCount = 1,
            Padding = new Padding(8, 2, 8, 2),
            Margin = new Padding(0)
        };
        bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        for (int i = 0; i < controls.Length; i++)
        {
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var c = controls[i];
            c.Anchor = AnchorStyles.Left;
            c.Margin = new Padding(0, 0, 8, 0);
            bar.Controls.Add(c, i, 0);
        }
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        return bar;
    }

    private static Panel CreateIndustrialCard(string title, Control body, Padding margin)
    {
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(68, 78, 96),
            Margin = margin,
            Padding = new Padding(1)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0),
            Padding = new Padding(0),
            BackColor = Color.FromArgb(27, 31, 39)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26f));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var header = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            BackColor = Color.FromArgb(37, 43, 54)
        };
        var lbl = new Label
        {
            Text = title,
            UseMnemonic = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 0, 0),
            Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(210, 220, 235)
        };
        header.Controls.Add(lbl);

        body.Dock = DockStyle.Fill;
        body.Margin = new Padding(0);
        layout.Controls.Add(header, 0, 0);
        layout.Controls.Add(body, 0, 1);
        card.Controls.Add(layout);
        return card;
    }

    private static void StyleDarkInput(TextBox tb)
    {
        tb.BackColor = Color.FromArgb(37, 43, 54);
        tb.ForeColor = Color.White;
        tb.BorderStyle = BorderStyle.FixedSingle;
    }

    private static void StyleDarkNumeric(NumericUpDown num)
    {
        num.BackColor = Color.FromArgb(37, 43, 54);
        num.ForeColor = Color.White;
        num.BorderStyle = BorderStyle.FixedSingle;
    }

    private static void StyleDarkCombo(ComboBox cb)
    {
        cb.BackColor = Color.FromArgb(37, 43, 54);
        cb.ForeColor = Color.White;
        cb.FlatStyle = FlatStyle.Flat;
    }

    private static Label MakeLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        ForeColor = Color.FromArgb(190, 202, 220),
        Margin = new Padding(0)
    };

    private static Button StyleActionButton(Button btn, Color bg)
    {
        btn.FlatStyle = FlatStyle.Flat;
        btn.FlatAppearance.BorderSize = 0;
        btn.BackColor = bg;
        btn.ForeColor = Color.White;
        btn.Cursor = Cursors.Hand;
        return btn;
    }

    private sealed record ModeItem(string DisplayName, IoBackendMode Mode)
    {
        public override string ToString() => DisplayName;
    }
}

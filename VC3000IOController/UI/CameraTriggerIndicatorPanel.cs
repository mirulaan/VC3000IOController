using System.Drawing.Drawing2D;
using VC3000IOController.Core;
using VC3000IOController.Services;

namespace VC3000IOController.UI;

public sealed class CameraTriggerIndicatorPanel : UserControl
{
    private readonly Label _lblTcpBadge = new()
    {
        AutoSize = true,
        Text = "TCP: DISCONNECTED",
        ForeColor = Color.LightCoral,
        Font = new Font("Segoe UI", 9f, FontStyle.Bold),
        Margin = new Padding(4, 4, 12, 4)
    };
    private readonly Label _lblStepBadge = new()
    {
        AutoSize = true,
        Text = "STEP: IDLE",
        ForeColor = Color.FromArgb(145, 200, 255),
        Font = new Font("Segoe UI", 9f, FontStyle.Bold),
        Margin = new Padding(8, 4, 12, 4)
    };
    private readonly Label _lblProcessBadge = new()
    {
        AutoSize = true,
        Text = "Process: --",
        ForeColor = Color.FromArgb(245, 210, 120),
        Font = new Font("Segoe UI", 9f, FontStyle.Bold),
        Margin = new Padding(8, 4, 4, 4)
    };

    private readonly SchematicCanvas _canvas = new() { Dock = DockStyle.Fill };

    public CameraTriggerIndicatorPanel()
    {
        BackColor = Color.FromArgb(26, 29, 36);
        ForeColor = Color.White;
        Dock = DockStyle.Fill;

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var gbTop = new GroupBox
        {
            Text = "Sequence Status",
            Dock = DockStyle.Fill,
            AutoSize = true,
            ForeColor = Color.FromArgb(200, 210, 225),
            Padding = new Padding(8, 4, 8, 4)
        };
        var topFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true
        };
        topFlow.Controls.Add(_lblTcpBadge);
        topFlow.Controls.Add(_lblStepBadge);
        topFlow.Controls.Add(_lblProcessBadge);
        gbTop.Controls.Add(topFlow);

        var gbDiagram = new GroupBox
        {
            Text = "Industrial I/O & Tower Light Monitor (Read-Only)",
            Dock = DockStyle.Fill,
            ForeColor = Color.FromArgb(200, 210, 225),
            Padding = new Padding(8),
            Margin = new Padding(0, 6, 0, 0)
        };
        gbDiagram.Controls.Add(_canvas);

        root.Controls.Add(gbTop, 0, 0);
        root.Controls.Add(gbDiagram, 0, 1);
        Controls.Add(root);
    }

    public void UpdateIoSnapshot(IoSnapshot snapshot)
    {
        _canvas.Di0 = snapshot.DigitalInputs[CameraTriggerSequenceService.DiStartChannel - 1];
        _canvas.Di1 = snapshot.DigitalInputs[CameraTriggerSequenceService.DiRetestChannel - 1];
        _canvas.Di2 = snapshot.DigitalInputs[CameraTriggerSequenceService.DiSensorChannel - 1];

        _canvas.Do0 = snapshot.DigitalOutputs[CameraTriggerSequenceService.DoGreenChannel - 1];
        _canvas.Do2 = snapshot.DigitalOutputs[CameraTriggerSequenceService.DoRedChannel - 1];
        _canvas.Do3 = snapshot.DigitalOutputs[CameraTriggerSequenceService.DoBuzzerChannel - 1];
        _canvas.Invalidate();
    }

    public void UpdateSequenceState(CameraTriggerStateSnapshot state)
    {
        _lblTcpBadge.Text = state.TcpConnected ? "TCP: CONNECTED" : "TCP: DISCONNECTED";
        _lblTcpBadge.ForeColor = state.TcpConnected ? Color.FromArgb(110, 235, 160) : Color.LightCoral;

        _lblStepBadge.Text = state.IsRunning ? $"STEP: {state.StepName.ToUpperInvariant()}" : "STEP: IDLE";

        string proc = state.DebugMessage.StartsWith("debug;", StringComparison.OrdinalIgnoreCase)
            ? state.DebugMessage["debug;".Length..]
            : state.DebugMessage;
        _lblProcessBadge.Text = state.IsRunning && !string.IsNullOrWhiteSpace(proc)
            ? $"Process: {proc}"
            : "Process: --";

        _canvas.SequenceRunning = state.IsRunning;
        _canvas.TcpConnected = state.TcpConnected;
        _canvas.Invalidate();
    }

    public void UpdateDeviceConnected(bool deviceConnected)
    {
        _canvas.DeviceConnected = deviceConnected;
        _canvas.Invalidate();
    }

    private sealed class SchematicCanvas : Panel
    {
        public bool Di0 { get; set; }
        public bool Di1 { get; set; }
        public bool Di2 { get; set; }
        public bool Do0 { get; set; }
        public bool Do2 { get; set; }
        public bool Do3 { get; set; }
        public bool DeviceConnected { get; set; }
        public bool SequenceRunning { get; set; }
        public bool TcpConnected { get; set; }

        public SchematicCanvas()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.FromArgb(18, 21, 27);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            float w = Width;
            float h = Height;
            if (w < 480 || h < 300) return;

            // 1. Subtle engineering HMI grid background
            DrawEngineeringGrid(g, w, h);

            // 2. Compute industrial block layout (All DI on Left, VC3000 Center, All DO on Right)
            float cx = w * 0.50f;
            float vcW = Math.Clamp(w * 0.24f, 230f, 275f);
            float vcH = Math.Clamp(h * 0.72f, 320f, 410f);
            var vcRect = new RectangleF(cx - vcW / 2f, h * 0.12f, vcW, vcH);

            float pbW = 195f;
            float pbH = 148f;
            var pbRect = new RectangleF(Math.Max(28f, vcRect.Left - pbW - 115f), vcRect.Top + 12f, pbW, pbH);

            float senW = 195f;
            float senH = 74f;
            var senRect = new RectangleF(pbRect.Left, pbRect.Bottom + 24f, senW, senH);

            float tlW = 255f;
            float tlH = 185f;
            var tlRect = new RectangleF(Math.Min(w - tlW - 28f, vcRect.Right + 115f), vcRect.Top + (vcH - tlH) * 0.68f, tlW, tlH);

            // 3. Draw VC3000 Industrial Controller Chassis
            DrawControllerChassis(g, vcRect);

            string[] pinNames = { "DI_0", "DI_1", "DI_2", "DO_0", "DO_2", "DO_3" };
            string[] pinTags = { "PB.Start", "PB.Retest", "Sen.Present", "TL.Green", "TL.Red", "TL.Buzzer" };
            bool[] pinStates = { Di0, Di1, Di2, Do0, Do2, Do3 };
            Color[] pinColors =
            {
                Color.FromArgb(56, 189, 248),  // DI_0 Start (Cyan)
                Color.FromArgb(251, 191, 36),  // DI_1 Reset (Amber)
                Color.FromArgb(52, 211, 153),  // DI_2 Sensor (Emerald)
                Color.FromArgb(34, 197, 94),   // DO_0 Green
                Color.FromArgb(239, 68, 68),   // DO_2 Red
                Color.FromArgb(249, 115, 22)   // DO_3 Buzzer
            };

            float headerH = 40f;
            float bodyTop = vcRect.Top + headerH + 12f;
            float rowStep = (vcRect.Height - headerH - 22f) / pinNames.Length;
            var pinY = new float[pinNames.Length];

            using var pinFont = new Font("Consolas", 9.5f, FontStyle.Bold);
            using var tagFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            using var bitFont = new Font("Consolas", 8f, FontStyle.Bold);

            for (int i = 0; i < pinNames.Length; i++)
            {
                float y = bodyTop + i * rowStep + rowStep * 0.5f;
                pinY[i] = y;
                bool active = pinStates[i];
                bool isDo = i >= 3;
                Color c = active ? pinColors[i] : Color.FromArgb(65, 73, 88);

                // Row separator between DI (left) and DO (right)
                if (i == 3)
                {
                    using var sepPen = new Pen(Color.FromArgb(58, 66, 80), 1f) { DashStyle = DashStyle.Dash };
                    g.DrawLine(sepPen, vcRect.Left + 10f, y - rowStep * 0.5f, vcRect.Right - 10f, y - rowStep * 0.5f);
                }

                // Terminal screw / pin marker: DI on Left edge, DO on Right edge
                float termX = isDo ? vcRect.Right - 14f : vcRect.Left + 14f;
                DrawTerminalMarker(g, termX, y, active, c);

                using var txtBrush = new SolidBrush(active ? Color.White : Color.FromArgb(185, 195, 212));
                using var tagBrush = new SolidBrush(active ? pinColors[i] : Color.FromArgb(125, 136, 154));
                using var bitBrush = new SolidBrush(active ? c : Color.FromArgb(110, 120, 138));
                var sfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

                if (!isDo)
                {
                    g.DrawString(pinNames[i], pinFont, txtBrush, vcRect.Left + 28f, y - 8f);
                    g.DrawString(pinTags[i], tagFont, tagBrush, vcRect.Left + 76f, y - 7f);

                    var badgeRect = new RectangleF(vcRect.Right - 44f, y - 9f, 26f, 18f);
                    using var badgeBg = new SolidBrush(active ? Color.FromArgb(40, c) : Color.FromArgb(26, 30, 38));
                    using var badgeBorder = new Pen(active ? c : Color.FromArgb(62, 70, 84), 1f);
                    DrawRoundedRect(g, badgeRect, 4f, badgeBg, badgeBorder);
                    g.DrawString(active ? "1" : "0", bitFont, bitBrush, badgeRect, sfCenter);
                }
                else
                {
                    var badgeRect = new RectangleF(vcRect.Left + 18f, y - 9f, 26f, 18f);
                    using var badgeBg = new SolidBrush(active ? Color.FromArgb(40, c) : Color.FromArgb(26, 30, 38));
                    using var badgeBorder = new Pen(active ? c : Color.FromArgb(62, 70, 84), 1f);
                    DrawRoundedRect(g, badgeRect, 4f, badgeBg, badgeBorder);
                    g.DrawString(active ? "1" : "0", bitFont, bitBrush, badgeRect, sfCenter);

                    var sfRight = new StringFormat { Alignment = StringAlignment.Far };
                    g.DrawString(pinNames[i], pinFont, txtBrush, vcRect.Right - 28f, y - 8f, sfRight);
                    g.DrawString(pinTags[i], tagFont, tagBrush, vcRect.Right - 76f, y - 7f, sfRight);
                }
            }

            // 4. Draw PUSH BUTTON station (top-left, DI_0 & DI_1)
            DrawModuleFrame(g, pbRect, 28f, "PUSH BUTTON STATION", Di0 || Di1, Color.FromArgb(56, 189, 248));
            float btnDiam = 44f;
            var startBtnRect = new RectangleF(pbRect.Left + 22f, pbRect.Top + 38f, btnDiam, btnDiam);
            var resetBtnRect = new RectangleF(pbRect.Left + 22f, pbRect.Top + 94f, btnDiam, btnDiam);

            DrawBeveledPushButtonRow(g, startBtnRect, pbRect.Right - 18f, "START", "DI_0", Di0, pinColors[0]);
            DrawBeveledPushButtonRow(g, resetBtnRect, pbRect.Right - 18f, "RETEST", "DI_1", Di1, pinColors[1]);

            // 5. Draw UNIT PRESENT SENSOR module (bottom-left, DI_2)
            DrawModuleFrame(g, senRect, 26f, "UNIT PRESENT SENSOR", Di2, pinColors[2]);
            var senBody = new RectangleF(senRect.Left + 12f, senRect.Top + 34f, senRect.Width - 24f, 30f);
            using var senBg = new SolidBrush(Di2 ? Color.FromArgb(32, pinColors[2]) : Color.FromArgb(24, 28, 35));
            using var senPen = new Pen(Di2 ? pinColors[2] : Color.FromArgb(56, 64, 78), 1f);
            DrawRoundedRect(g, senBody, 5f, senBg, senPen);

            using var senLed = new SolidBrush(Di2 ? pinColors[2] : Color.FromArgb(56, 63, 76));
            g.FillEllipse(senLed, senBody.Left + 10f, senBody.Top + 9f, 12f, 12f);
            using var senTxtBrush = new SolidBrush(Di2 ? Color.White : Color.FromArgb(185, 195, 210));
            g.DrawString(Di2 ? "PRESENT" : "CLEAR", pinFont, senTxtBrush, senBody.Left + 30f, senBody.Top + 7f);
            var sfSenRight = new StringFormat { Alignment = StringAlignment.Far };
            using var senPinBrush = new SolidBrush(Di2 ? pinColors[2] : Color.FromArgb(110, 120, 138));
            g.DrawString("DI_2", bitFont, senPinBrush, senBody.Right - 8f, senBody.Top + 9f, sfSenRight);

            // 6. Draw TOWER LIGHT + Industrial Andon Stack Graphic (right, DO_0, DO_2, DO_3)
            DrawModuleFrame(g, tlRect, 28f, "TOWER LIGHT (ANDON)", Do0 || Do2 || Do3, Color.FromArgb(34, 197, 94));

            // Labeled status rows on the left side of the Tower Light box (facing DO arrows)
            string[] tlNames = { "GREEN", "RED", "BUZZER" };
            string[] tlPins = { "DO_0", "DO_2", "DO_3" };
            bool[] tlStates = { Do0, Do2, Do3 };
            Color[] tlColors = { pinColors[3], pinColors[4], pinColors[5] };

            float tlRowTop = tlRect.Top + 36f;
            float tlRowStep = (tlRect.Height - 44f) / 3f;
            var tlY = new float[3];

            for (int i = 0; i < 3; i++)
            {
                float y = tlRowTop + i * tlRowStep + tlRowStep * 0.5f;
                tlY[i] = y;
                bool active = tlStates[i];
                Color c = tlColors[i];

                var rowRect = new RectangleF(tlRect.Left + 12f, y - 14f, tlRect.Width - 78f, 28f);
                using var rowBg = new SolidBrush(active ? Color.FromArgb(32, c) : Color.FromArgb(24, 28, 35));
                using var rowBorder = new Pen(active ? c : Color.FromArgb(52, 60, 74), 1f);
                DrawRoundedRect(g, rowRect, 5f, rowBg, rowBorder);

                using var ledBrush = new SolidBrush(active ? c : Color.FromArgb(56, 63, 76));
                g.FillEllipse(ledBrush, rowRect.Left + 10f, y - 5f, 10f, 10f);

                using var lblBrush = new SolidBrush(active ? Color.White : Color.FromArgb(180, 190, 208));
                g.DrawString(tlNames[i], pinFont, lblBrush, rowRect.Left + 26f, y - 8f);

                var sfRight = new StringFormat { Alignment = StringAlignment.Far };
                using var pinLblBrush = new SolidBrush(active ? c : Color.FromArgb(110, 120, 138));
                g.DrawString(active ? "ON" : tlPins[i], bitFont, pinLblBrush, rowRect.Right - 8f, y - 6f, sfRight);
            }

            // Realistic vertical stack light column on the right side of the Tower Light box
            float stackX = tlRect.Right - 52f;
            float stackTop = tlRect.Top + 42f;
            DrawAndonStackColumn(g, stackX, stackTop, 34f, 40f, Do2, Do0, Do3);

            // 7. Curved Bezier signal arrows (DI: Left -> VC3000, DO: VC3000 -> Right)
            Color idleWire = Color.FromArgb(78, 88, 106);

            // START -> DI_0
            DrawCurvedWire(g,
                new PointF(pbRect.Right, startBtnRect.Top + btnDiam / 2f),
                new PointF(vcRect.Left, pinY[0]),
                Di0 ? pinColors[0] : idleWire, Di0);

            // RESET -> DI_1
            DrawCurvedWire(g,
                new PointF(pbRect.Right, resetBtnRect.Top + btnDiam / 2f),
                new PointF(vcRect.Left, pinY[1]),
                Di1 ? pinColors[1] : idleWire, Di1);

            // SENSOR -> DI_2
            DrawCurvedWire(g,
                new PointF(senRect.Right, senBody.Top + senBody.Height / 2f),
                new PointF(vcRect.Left, pinY[2]),
                Di2 ? pinColors[2] : idleWire, Di2);

            // DO_0, DO_2, DO_3 -> TOWER LIGHT
            for (int i = 0; i < 3; i++)
            {
                bool active = pinStates[3 + i];
                DrawCurvedWire(g,
                    new PointF(vcRect.Right, pinY[3 + i]),
                    new PointF(tlRect.Left, tlY[i]),
                    active ? pinColors[3 + i] : idleWire, active);
            }

            // 8. Bottom industrial legend bar
            DrawBottomLegend(g, w, h);
        }

        private static void DrawEngineeringGrid(Graphics g, float w, float h)
        {
            using var gridPen = new Pen(Color.FromArgb(26, 30, 38), 1f);
            for (float x = 24f; x < w; x += 24f)
            {
                g.DrawLine(gridPen, x, 0, x, h);
            }
            for (float y = 24f; y < h; y += 24f)
            {
                g.DrawLine(gridPen, 0, y, w, y);
            }
        }

        private void DrawControllerChassis(Graphics g, RectangleF rect)
        {
            float headerH = 40f;
            using var bg = new SolidBrush(Color.FromArgb(27, 31, 39));
            using var hdr = new SolidBrush(Color.FromArgb(39, 45, 57));
            using var border = new Pen(Color.FromArgb(88, 100, 120), 1.6f);
            using var font = new Font("Segoe UI", 10f, FontStyle.Bold);
            using var subFont = new Font("Consolas", 7.5f, FontStyle.Bold);
            using var txtBrush = new SolidBrush(Color.White);

            DrawRoundedRect(g, rect, 6f, bg, border);
            g.FillRectangle(hdr, rect.Left + 1, rect.Top + 1, rect.Width - 2, headerH);
            g.DrawLine(border, rect.Left, rect.Top + headerH, rect.Right, rect.Top + headerH);

            g.DrawString("VC3000 CONTROLLER", font, txtBrush, rect.Left + 14f, rect.Top + 11f);

            // Chassis RUN / IO status LED on top-right of controller header
            Color runColor = DeviceConnected
                ? (SequenceRunning ? Color.FromArgb(34, 197, 94) : Color.FromArgb(250, 204, 21))
                : Color.FromArgb(95, 105, 122);
            string runText = DeviceConnected ? (SequenceRunning ? "RUN" : "RDY") : "OFF";
            using var ledBrush = new SolidBrush(runColor);
            g.FillEllipse(ledBrush, rect.Right - 52f, rect.Top + 14f, 10f, 10f);
            using var runBrush = new SolidBrush(runColor);
            g.DrawString(runText, subFont, runBrush, rect.Right - 38f, rect.Top + 13f);
        }

        private static void DrawModuleFrame(Graphics g, RectangleF rect, float headerH, string title, bool anyActive, Color accent)
        {
            using var bg = new SolidBrush(Color.FromArgb(27, 31, 39));
            using var hdr = new SolidBrush(Color.FromArgb(37, 43, 54));
            using var border = new Pen(anyActive ? Color.FromArgb(140, accent) : Color.FromArgb(78, 88, 106), 1.4f);
            using var font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            using var txtBrush = new SolidBrush(Color.FromArgb(215, 224, 238));

            DrawRoundedRect(g, rect, 6f, bg, border);
            g.FillRectangle(hdr, rect.Left + 1, rect.Top + 1, rect.Width - 2, headerH);
            g.DrawLine(border, rect.Left, rect.Top + headerH, rect.Right, rect.Top + headerH);

            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(title, font, txtBrush, new RectangleF(rect.Left, rect.Top, rect.Width, headerH), sf);
        }

        private static void DrawBeveledPushButtonRow(Graphics g, RectangleF rect, float textRightX, string label, string pin, bool active, Color activeColor)
        {
            // Outer metallic bezel
            var bezel = new RectangleF(rect.Left - 4f, rect.Top - 4f, rect.Width + 8f, rect.Height + 8f);
            using var bezelBrush = new LinearGradientBrush(bezel, Color.FromArgb(92, 102, 118), Color.FromArgb(42, 48, 58), 45f);
            g.FillEllipse(bezelBrush, bezel);

            if (active)
            {
                using var glow = new SolidBrush(Color.FromArgb(65, activeColor));
                g.FillEllipse(glow, bezel.Left - 4f, bezel.Top - 4f, bezel.Width + 8f, bezel.Height + 8f);
            }

            using var capBrush = new SolidBrush(active ? activeColor : Color.FromArgb(38, 44, 54));
            using var capRing = new Pen(active ? Color.White : Color.FromArgb(110, 122, 142), 1.4f);
            g.FillEllipse(capBrush, rect);
            g.DrawEllipse(capRing, rect);

            using var lblFont = new Font("Segoe UI", 9f, FontStyle.Bold);
            using var txtBrush = new SolidBrush(active ? Color.White : Color.FromArgb(195, 205, 220));
            float cy = rect.Top + rect.Height / 2f;
            g.DrawString(label, lblFont, txtBrush, rect.Right + 16f, cy - 11f);

            using var pinFont = new Font("Consolas", 8f, FontStyle.Bold);
            using var pinBrush = new SolidBrush(active ? activeColor : Color.FromArgb(125, 136, 154));
            g.DrawString($"{pin}  [{(active ? "ON" : "OFF")}]", pinFont, pinBrush, rect.Right + 16f, cy + 4f);
        }

        private static void DrawAndonStackColumn(Graphics g, float x, float top, float w, float segH, bool redOn, bool greenOn, bool buzzerOn)
        {
            // Top cap
            using var capBrush = new SolidBrush(Color.FromArgb(48, 55, 68));
            using var outline = new Pen(Color.FromArgb(88, 98, 116), 1.2f);
            g.FillRectangle(capBrush, x + 2f, top, w - 4f, 8f);
            g.DrawRectangle(outline, x + 2f, top, w - 4f, 8f);

            float y = top + 8f;
            (bool On, Color OnColor, Color OffColor)[] lenses =
            {
                (greenOn, Color.FromArgb(34, 197, 94), Color.FromArgb(24, 56, 38)),
                (redOn, Color.FromArgb(239, 68, 68), Color.FromArgb(68, 28, 30))
            };

            foreach (var (on, onCol, offCol) in lenses)
            {
                var segRect = new RectangleF(x, y, w, segH);
                if (on)
                {
                    using var glow = new SolidBrush(Color.FromArgb(55, onCol));
                    g.FillRectangle(glow, segRect.Left - 4f, segRect.Top - 2f, segRect.Width + 8f, segRect.Height + 4f);
                }
                using var fill = new SolidBrush(on ? onCol : offCol);
                g.FillRectangle(fill, segRect);
                g.DrawRectangle(outline, segRect.Left, segRect.Top, segRect.Width, segRect.Height);

                // Subtle lens reflection highlight
                using var sheen = new SolidBrush(Color.FromArgb(on ? 85 : 30, Color.White));
                g.FillRectangle(sheen, segRect.Left + 4f, segRect.Top + 3f, 6f, segRect.Height - 6f);
                y += segH;
            }

            // Buzzer base module
            var buzzRect = new RectangleF(x - 2f, y + 2f, w + 4f, 28f);
            using var buzzFill = new SolidBrush(buzzerOn ? Color.FromArgb(249, 115, 22) : Color.FromArgb(38, 44, 56));
            g.FillRectangle(buzzFill, buzzRect);
            g.DrawRectangle(outline, buzzRect.Left, buzzRect.Top, buzzRect.Width, buzzRect.Height);

            // Speaker grille lines
            using var grillePen = new Pen(buzzerOn ? Color.White : Color.FromArgb(88, 98, 116), 1.4f);
            for (int k = 0; k < 3; k++)
            {
                float gx = buzzRect.Left + 9f + k * 9f;
                g.DrawLine(grillePen, gx, buzzRect.Top + 6f, gx, buzzRect.Bottom - 6f);
            }

            // Pole mount
            g.FillRectangle(capBrush, x + w / 2f - 4f, buzzRect.Bottom, 8f, 18f);
        }

        private static void DrawTerminalMarker(Graphics g, float cx, float cy, bool active, Color activeColor)
        {
            using var fill = new SolidBrush(active ? activeColor : Color.FromArgb(46, 53, 66));
            using var ring = new Pen(active ? Color.White : Color.FromArgb(100, 112, 132), 1.1f);
            g.FillEllipse(fill, cx - 5f, cy - 5f, 10f, 10f);
            g.DrawEllipse(ring, cx - 5f, cy - 5f, 10f, 10f);
        }

        private static void DrawBottomLegend(Graphics g, float w, float h)
        {
            float y = h - 22f;
            using var font = new Font("Segoe UI", 8f);
            using var txtBrush = new SolidBrush(Color.FromArgb(145, 156, 175));

            using var idleBrush = new SolidBrush(Color.FromArgb(78, 88, 106));
            g.FillEllipse(idleBrush, 16f, y + 3f, 8f, 8f);
            g.DrawString("INACTIVE (0)", font, txtBrush, 28f, y);

            using var activeBrush = new SolidBrush(Color.FromArgb(34, 197, 94));
            g.FillEllipse(activeBrush, 118f, y + 3f, 8f, 8f);
            g.DrawString("ACTIVE (1)", font, txtBrush, 130f, y);

            var sfRight = new StringFormat { Alignment = StringAlignment.Far };
            g.DrawString("READ-ONLY INDUSTRIAL MONITOR  |  CONTROL VIA DIDO SETTINGS OR HARDWARE IO", font, txtBrush, w - 16f, y, sfRight);
        }

        private static void DrawRoundedRect(Graphics g, RectangleF rect, float radius, Brush fill, Pen border)
        {
            using var path = new GraphicsPath();
            float d = radius * 2f;
            path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            g.FillPath(fill, path);
            g.DrawPath(border, path);
        }

        private static void DrawCurvedWire(Graphics g, PointF start, PointF end, Color color, bool active)
        {
            float dx = Math.Abs(end.X - start.X) * 0.55f;
            var c1 = new PointF(start.X + (end.X >= start.X ? dx : -dx), start.Y);
            var c2 = new PointF(end.X - (end.X >= start.X ? dx : -dx), end.Y);

            if (active)
            {
                using var glowPen = new Pen(Color.FromArgb(60, color), 4.5f);
                g.DrawBezier(glowPen, start, c1, c2, end);
            }
            using var pen = new Pen(color, active ? 2.2f : 1.6f);
            using var cap = new AdjustableArrowCap(4.5f, 4.5f, true);
            pen.CustomEndCap = cap;
            g.DrawBezier(pen, start, c1, c2, end);
        }
    }
}

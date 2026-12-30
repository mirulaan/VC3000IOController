using System.Net.Sockets;
using System.Text;
using VC3000IOController.Core;
using VC3000IOController.Devices;
using VC3000IOController.Networking;
using VC3000IOController.Services;
using Xunit;

namespace VC3000IOController.Tests;

public sealed class IoAndTcpTests
{
    [Fact]
    public void ProtocolParser_BasicCommands_WorkWhenDisconnectedAndConnected()
    {
        using var service = new IoCoordinatorService();

        Assert.Equal("OK:PONG", TcpProtocolParser.ExecuteCommand("PING", service));
        Assert.StartsWith("OK:COMMANDS=", TcpProtocolParser.ExecuteCommand("help", service));
        Assert.Equal("ERR:DEVICE_NOT_CONNECTED", TcpProtocolParser.ExecuteCommand("READ_DI", service));
        Assert.Equal("ERR:DEVICE_NOT_CONNECTED", TcpProtocolParser.ExecuteCommand("SET_DO 1 1", service));

        service.Connect(IoBackendMode.Simulation, new IoConnectionOptions());

        Assert.Equal("OK:MODE=SIM,CONN=1,DI=00000000,DO=0000000000000000,DI_POL=PNP,DO_POL=PNP", TcpProtocolParser.ExecuteCommand("STATUS", service));
        Assert.Equal("OK:DI=00000000", TcpProtocolParser.ExecuteCommand("READ_DI", service));
        Assert.Equal("OK:DO1=1", TcpProtocolParser.ExecuteCommand("SET_DO 1 1", service));
        Assert.Equal("OK:DO16=1", TcpProtocolParser.ExecuteCommand("SET_DO 16 1", service));
        Assert.Equal("OK:DO=1000000000000001", TcpProtocolParser.ExecuteCommand("READ_DO", service));
        Assert.Equal("OK:DO16=1", TcpProtocolParser.ExecuteCommand("READ_DO 16", service));
        Assert.Equal("OK:DO_MASK=00FF", TcpProtocolParser.ExecuteCommand("SET_DO_MASK 00FF", service));
        Assert.Equal("OK:DO=1111111100000000", TcpProtocolParser.ExecuteCommand("READ_DO", service));
        Assert.Equal("OK:ALL_DO=0", TcpProtocolParser.ExecuteCommand("ALL_DO 0", service));
        Assert.Equal("OK:DO=0000000000000000", TcpProtocolParser.ExecuteCommand("READ_DO", service));
    }

    [Fact]
    public void ProtocolParser_RejectsInvalidChannelsAndArguments()
    {
        using var service = new IoCoordinatorService();
        service.Connect(IoBackendMode.Simulation, new IoConnectionOptions());

        Assert.StartsWith("ERR:", TcpProtocolParser.ExecuteCommand("READ_DI 0", service));
        Assert.StartsWith("ERR:", TcpProtocolParser.ExecuteCommand("READ_DI 9", service));
        Assert.StartsWith("ERR:", TcpProtocolParser.ExecuteCommand("SET_DO 0 1", service));
        Assert.StartsWith("ERR:", TcpProtocolParser.ExecuteCommand("SET_DO 17 1", service));
        Assert.StartsWith("ERR:", TcpProtocolParser.ExecuteCommand("SET_DO 1 2", service));
        Assert.StartsWith("ERR:", TcpProtocolParser.ExecuteCommand("PULSE_DO 1 5", service));
        Assert.StartsWith("ERR:", TcpProtocolParser.ExecuteCommand("SET_DO_MASK ZZZZ", service));
        Assert.StartsWith("ERR:UNKNOWN_COMMAND", TcpProtocolParser.ExecuteCommand("FOOBAR", service));
    }

    [Fact]
    public void Simulation_ToggleInputAndOutput_UpdatesSnapshot()
    {
        using var service = new IoCoordinatorService();
        service.Connect(IoBackendMode.Simulation, new IoConnectionOptions());

        int changedChannel = 0;
        bool changedState = false;
        service.DigitalInputChanged += (_, e) =>
        {
            changedChannel = e.Channel;
            changedState = e.State;
        };

        service.ToggleSimulatedInput(5);
        Assert.Equal(5, changedChannel);
        Assert.True(changedState);
        Assert.Equal("00001000", service.GetCurrentSnapshot().FormatDiBits());

        service.ToggleDigitalOutput(8);
        Assert.True(service.GetCurrentSnapshot().DigitalOutputs[7]);
        service.ToggleDigitalOutput(8);
        Assert.False(service.GetCurrentSnapshot().DigitalOutputs[7]);
    }

    [Fact]
    public async Task PulseDigitalOutput_TurnsOnAndAutomaticallyResetsAfterDuration()
    {
        using var service = new IoCoordinatorService();
        service.Connect(IoBackendMode.Simulation, new IoConnectionOptions());

        service.PulseDigitalOutput(3, 80);
        Assert.True(service.GetCurrentSnapshot().DigitalOutputs[2]);

        await Task.Delay(250);
        var snap = service.RefreshNow();
        Assert.False(snap.DigitalOutputs[2]);
    }

    [Fact]
    public async Task TcpIoServer_EndToEndHerculesSimulation_ProcessesCommandsAndBroadcastsEvents()
    {
        using var service = new IoCoordinatorService();
        service.Connect(IoBackendMode.Simulation, new IoConnectionOptions());

        using var server = new TcpIoServer(service);
        service.DigitalInputChanged += async (_, ev) =>
        {
            await server.BroadcastAsync($"EVT:DI{ev.Channel}={(ev.State ? 1 : 0)},MASK={ev.MaskBits}");
        };

        server.Start("127.0.0.1", 0);
        Assert.True(server.IsRunning);
        Assert.True(server.BoundPort > 0);

        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", server.BoundPort);
        while (server.ClientCount == 0) await Task.Delay(10);
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" };

        await writer.WriteLineAsync("PING");
        Assert.Equal("OK:PONG", await reader.ReadLineAsync());

        await writer.WriteLineAsync("SET_DO 4 1");
        Assert.Equal("OK:DO4=1", await reader.ReadLineAsync());
        Assert.True(service.GetCurrentSnapshot().DigitalOutputs[3]);

        await writer.WriteLineAsync("READ_DO 4");
        Assert.Equal("OK:DO4=1", await reader.ReadLineAsync());

        // Trigger simulated DI2 and verify unsolicited TCP push event arrives
        service.ToggleSimulatedInput(2);
        string? pushLine = await reader.ReadLineAsync();
        Assert.Equal("EVT:DI2=1,MASK=01000000", pushLine);

        await writer.WriteLineAsync("ALL_DO 0");
        Assert.Equal("OK:ALL_DO=0", await reader.ReadLineAsync());
        Assert.Equal(0, service.GetCurrentSnapshot().GetDoMask());
    }

    [Fact]
    public void IndependentDiAndDoPolarities_OperateIndependently()
    {
        using var service = new IoCoordinatorService();
        service.Connect(IoBackendMode.Simulation, new IoConnectionOptions
        {
            DiPolarity = PolarityMode.PNP,
            DoPolarity = PolarityMode.PNP
        });

        Assert.Equal("00000000", service.GetCurrentSnapshot().FormatDiBits());

        // Switching DI polarity to NPN (Active Low) inverts raw 0s to logical 1s without touching DO polarity
        Assert.Equal("OK:DI_POL=NPN", TcpProtocolParser.ExecuteCommand("SET_POLARITY DI NPN", service));
        Assert.Equal(PolarityMode.NPN, service.DiPolarity);
        Assert.Equal(PolarityMode.PNP, service.DoPolarity);
        Assert.Equal("11111111", service.GetCurrentSnapshot().FormatDiBits());

        // Toggling simulated DI3 (raw 0 -> 1) in NPN mode should read logical 0
        service.ToggleSimulatedInput(3);
        Assert.Equal("11011111", service.GetCurrentSnapshot().FormatDiBits());

        // Switching DO polarity to NPN leaves DI polarity untouched
        Assert.Equal("OK:DO_POL=NPN", TcpProtocolParser.ExecuteCommand("SET_POLARITY DO NPN", service));
        Assert.Equal(PolarityMode.NPN, service.DiPolarity);
        Assert.Equal(PolarityMode.NPN, service.DoPolarity);
        Assert.Equal("OK:MODE=SIM,CONN=1,DI=11011111,DO=0000000000000000,DI_POL=NPN,DO_POL=NPN",
            TcpProtocolParser.ExecuteCommand("STATUS", service));
    }

    [Fact]
    public void SerialController_ActiveAndSteadyValidLevels_MatchPnpAndNpnPolarity()
    {
        Assert.Equal(1u, Vc3000SerialIoController.GetActiveValidLevel(PolarityMode.PNP));
        Assert.Equal(0u, Vc3000SerialIoController.GetActiveValidLevel(PolarityMode.NPN));

        // Steady ON/OFF holds resting output level (!nValidLevel)
        Assert.Equal(1u, Vc3000SerialIoController.GetSteadyValidLevel(PolarityMode.NPN, isOn: true));
        Assert.Equal(0u, Vc3000SerialIoController.GetSteadyValidLevel(PolarityMode.NPN, isOn: false));
        Assert.Equal(0u, Vc3000SerialIoController.GetSteadyValidLevel(PolarityMode.PNP, isOn: true));
        Assert.Equal(1u, Vc3000SerialIoController.GetSteadyValidLevel(PolarityMode.PNP, isOn: false));
    }

    [Fact]
    public void AppConfigManager_SavesAndLoadsAllSettings_AndVersionIsPopulated()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"vc3000_test_{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings
            {
                BackendMode = IoBackendMode.MainboardGpio,
                ComPort = "COM7",
                DiPolarity = PolarityMode.NPN,
                DoPolarity = PolarityMode.NPN,
                PollIntervalMs = 100,
                DoActionMode = DoActionMode.Pulse,
                PulseDurationMs = 750,
                TcpListenIp = "127.0.0.1",
                TcpPort = 6001,
                TcpAutoPushDi = false,
                AutoConnectOnStartup = true,
                AutoStartTcpOnStartup = true
            };

            AppConfigManager.Save(settings, tempPath);
            Assert.True(File.Exists(tempPath));

            var loaded = AppConfigManager.Load(tempPath);
            Assert.Equal(IoBackendMode.MainboardGpio, loaded.BackendMode);
            Assert.Equal("COM7", loaded.ComPort);
            Assert.Equal(PolarityMode.NPN, loaded.DiPolarity);
            Assert.Equal(PolarityMode.NPN, loaded.DoPolarity);
            Assert.Equal(100, loaded.PollIntervalMs);
            Assert.Equal(DoActionMode.Pulse, loaded.DoActionMode);
            Assert.Equal(750, loaded.PulseDurationMs);
            Assert.Equal("127.0.0.1", loaded.TcpListenIp);
            Assert.Equal(6001, loaded.TcpPort);
            Assert.False(loaded.TcpAutoPushDi);
            Assert.True(loaded.AutoConnectOnStartup);
            Assert.True(loaded.AutoStartTcpOnStartup);

            using var service = new IoCoordinatorService();
            string verResp = TcpProtocolParser.ExecuteCommand("VERSION", service);
            Assert.StartsWith("OK:CONTROL=v", verResp);

            // PollIntervalMs clamps values below min and above max
            service.PollIntervalMs = 999999;
            Assert.Equal(IoCoordinatorService.MaxPollIntervalMs, service.PollIntervalMs);
            service.PollIntervalMs = 1;
            Assert.Equal(IoCoordinatorService.MinPollIntervalMs, service.PollIntervalMs);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public async Task FlowRunnerService_ExecutesSequenceAndWaitsForDi()
    {
        using var service = new IoCoordinatorService();
        service.Connect(IoBackendMode.Simulation, new IoConnectionOptions());
        using var flow = new FlowRunnerService(service);

        var config = new FlowSettings
        {
            WaitStartTrigger = false,
            LoopEnabled = false,
            Steps =
            [
                new FlowStep { StepType = FlowStepType.SetDo, Channel = 1, TargetState = true },
                new FlowStep { StepType = FlowStepType.Delay, DurationMs = 30 },
                new FlowStep { StepType = FlowStepType.SetDo, Channel = 1, TargetState = false }
            ]
        };

        var doneTcs = new TaskCompletionSource();
        flow.RunningStateChanged += (_, running) =>
        {
            if (!running) doneTcs.TrySetResult();
        };

        flow.Start(config);
        await Task.WhenAny(doneTcs.Task, Task.Delay(2000));
        Assert.True(doneTcs.Task.IsCompleted);
        Assert.False(service.GetCurrentSnapshot().DigitalOutputs[0]);
    }

    [Fact]
    public async Task FlowRunnerService_TcpOutAndTcpIn_SendsCrlfAndReceivesWithTimeout()
    {
        using var service = new IoCoordinatorService();
        service.Connect(IoBackendMode.Simulation, new IoConnectionOptions());
        using var server = new TcpIoServer(service);
        server.Start("127.0.0.1", 0);

        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", server.BoundPort);
        while (server.ClientCount == 0) await Task.Delay(10);
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" };

        using var flow = new FlowRunnerService(service, server);
        var config = new FlowSettings
        {
            WaitStartTrigger = false,
            LoopEnabled = false,
            Steps =
            [
                new FlowStep { StepType = FlowStepType.TcpOut, Payload = "TRIG_CAM" },
                new FlowStep { StepType = FlowStepType.TcpIn, Payload = "PASS", DurationMs = 2000 },
                new FlowStep { StepType = FlowStepType.SetDo, Channel = 2, TargetState = true }
            ]
        };

        var doneTcs = new TaskCompletionSource();
        flow.RunningStateChanged += (_, running) =>
        {
            if (!running) doneTcs.TrySetResult();
        };

        flow.Start(config);

        string? outbound = await reader.ReadLineAsync();
        Assert.Equal("TRIG_CAM", outbound);

        await writer.WriteLineAsync("PASS");
        await Task.WhenAny(doneTcs.Task, Task.Delay(2000));

        Assert.True(doneTcs.Task.IsCompleted);
        Assert.True(service.GetCurrentSnapshot().DigitalOutputs[1]);
    }

    [Fact]
    public async Task DiLogicEvaluator_AndCheckDiFlowStep_EvaluatesAndReportsError()
    {
        bool[] inputs = [true, true, false, false, false, false, false, false];
        Assert.True(DiLogicEvaluator.Evaluate("DI1 == 1 && DI2 == 1", inputs));
        Assert.True(DiLogicEvaluator.Evaluate("DI1=1 AND DI2=1", inputs));
        Assert.True(DiLogicEvaluator.Evaluate("(DI1 || DI3) && !DI3", inputs));
        Assert.False(DiLogicEvaluator.Evaluate("DI1 == 1 && DI3 == 1", inputs));
        Assert.Throws<FormatException>(() => DiLogicEvaluator.Evaluate("DI9 == 1", inputs));

        using var service = new IoCoordinatorService();
        service.Connect(IoBackendMode.Simulation, new IoConnectionOptions());
        service.ToggleSimulatedInput(1); // DI1=1, DI2=0

        using var flow = new FlowRunnerService(service);
        string? capturedError = null;
        var doneTcs = new TaskCompletionSource();

        flow.FlowError += (_, err) => capturedError = err;
        flow.RunningStateChanged += (_, running) =>
        {
            if (!running) doneTcs.TrySetResult();
        };

        var failConfig = new FlowSettings
        {
            Steps =
            [
                new FlowStep { StepType = FlowStepType.CheckDi, Payload = "DI1 == 1 && DI2 == 1", DurationMs = 0, Note = "Interlock missing" },
                new FlowStep { StepType = FlowStepType.SetDo, Channel = 1, TargetState = true }
            ]
        };

        flow.Start(failConfig);
        await Task.WhenAny(doneTcs.Task, Task.Delay(2000));
        Assert.True(doneTcs.Task.IsCompleted);
        Assert.Contains("Interlock missing", capturedError);
        Assert.False(service.GetCurrentSnapshot().DigitalOutputs[0]); // Next step did NOT run
    }

    [Fact]
    public async Task CameraTriggerSequenceService_ExecutesStFlow_OkAndReset()
    {
        using var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

        using var service = new IoCoordinatorService();
        service.Connect(IoBackendMode.Simulation, new IoConnectionOptions());

        using var seq = new CameraTriggerSequenceService(service);
        seq.Start("127.0.0.1", port);

        using var camClient = await listener.AcceptTcpClientAsync();
        using var stream = camClient.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        using var writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true, NewLine = "\r\n" };

        // Debug message on ready (waiting Sen.Present)
        string? dbg1 = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("debug;waiting Sen.Present", dbg1);

        // Ready: Yellow (DO_1 / ch 2) is removed, so DO_1 stays OFF
        await Task.Delay(100);
        Assert.False(service.GetCurrentSnapshot().DigitalOutputs[1]);

        // Set Sen.Present (DI_2 / ch 3) ON
        service.ToggleSimulatedInput(3);
        string? dbg2 = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("debug;waiting PB.Start", dbg2);

        // Press PB.Start (DI_0 / ch 1)
        service.ToggleSimulatedInput(1);
        string? trig = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("camTrig", trig);

        // Consume debug lines until Result-OK is sent
        await writer.WriteLineAsync("Result-OK");
        await Task.Delay(150);

        // Result-OK: Green (DO_0 / ch 1) ON, Yellow OFF
        var snapOk = service.GetCurrentSnapshot();
        Assert.True(snapOk.DigitalOutputs[0]);
        Assert.False(snapOk.DigitalOutputs[1]);

        // Unit removed: Sen.Present OFF -> resets to Ready (Green OFF, DO_1 remains OFF)
        service.ToggleSimulatedInput(1); // release Start
        service.ToggleSimulatedInput(3); // Sen.Present OFF
        await Task.Delay(150);

        var snapReady = service.GetCurrentSnapshot();
        Assert.False(snapReady.DigitalOutputs[0]);
        Assert.False(snapReady.DigitalOutputs[1]);
    }

    [Fact]
    public async Task CameraTriggerSequenceService_NgBuzzerSettings_RespectsEnabledAndDuration()
    {
        using var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

        using var service = new IoCoordinatorService();
        service.Connect(IoBackendMode.Simulation, new IoConnectionOptions());

        using var seq = new CameraTriggerSequenceService(service)
        {
            BuzzerEnabled = true,
            BuzzerIntervalMs = 80,
            BuzzerDurationMs = 250
        };
        seq.Start("127.0.0.1", port);

        using var camClient = await listener.AcceptTcpClientAsync();
        using var stream = camClient.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        using var writer = new StreamWriter(stream, Encoding.UTF8) { AutoFlush = true, NewLine = "\r\n" };

        await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)); // debug;waiting Sen.Present
        service.ToggleSimulatedInput(3); // Sen.Present ON
        await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)); // debug;waiting PB.Start
        service.ToggleSimulatedInput(1); // PB.Start ON
        string? trig = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal("camTrig", trig);

        await writer.WriteLineAsync("Result-NG");
        await Task.Delay(60);

        // Red (DO_1 / ch 2) ON and Buzzer (DO_2 / ch 3) ON initially
        var snapNg = service.GetCurrentSnapshot();
        Assert.True(snapNg.DigitalOutputs[1]);
        Assert.True(snapNg.DigitalOutputs[2]);

        // After BuzzerDurationMs (250ms), Buzzer turns OFF while Red stays ON
        await Task.Delay(300);
        var snapAfter = service.GetCurrentSnapshot();
        Assert.True(snapAfter.DigitalOutputs[1]);
        Assert.False(snapAfter.DigitalOutputs[2]);
    }

    [Fact]
    public void CameraResult_MatchesBothWireFormats()
    {
        Assert.True(CameraTriggerSequenceService.MatchesResult("Result-OK", "OK"));
        Assert.True(CameraTriggerSequenceService.MatchesResult("Result-NG", "NG"));
        Assert.True(CameraTriggerSequenceService.MatchesResult("Result-Result : OK", "OK"));
        Assert.True(CameraTriggerSequenceService.MatchesResult("Result-Result : NG", "NG"));
        Assert.True(CameraTriggerSequenceService.MatchesResult("Result-Result:NG", "NG"));
        Assert.False(CameraTriggerSequenceService.MatchesResult("Result-Result : NG", "OK"));
        Assert.False(CameraTriggerSequenceService.MatchesResult("Result-Result : OK", "NG"));
        Assert.False(CameraTriggerSequenceService.MatchesResult("debug;waiting TCP reply", "NG"));
    }

    [Fact]
    public void DefaultChannelNames_AreZeroBased()
    {
        var diNames = AppSettings.CreateDefaultNames("DI", IoSnapshot.DiCount);
        var doNames = AppSettings.CreateDefaultNames("DO", IoSnapshot.DoCount);

        Assert.Equal("DI 0", diNames[0]);
        Assert.Equal($"DI {IoSnapshot.DiCount - 1}", diNames[^1]);
        Assert.Equal("DO 0", doNames[0]);
        Assert.Equal($"DO {IoSnapshot.DoCount - 1}", doNames[^1]);
    }

    [Fact]
    public void Config_Load_MigratesLegacyOneBasedDefaultNames_ButKeepsCustomNames()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"vc3000_test_{Guid.NewGuid():N}.json");
        try
        {
            // Raw legacy-style config with 1-based default names (written directly,
            // because AppConfigManager.Save would normalize them away).
            string legacyJson = """
            {
              "DiNames": ["DI 1", "DI 2", "DI 3", "DI 4", "DI 5", "DI 6", "DI 7", "DI 8"],
              "DoNames": ["DO 1", "DO 2", "DO 3", "NG Buzzer", "DO 5", "DO 6", "DO 7", "DO 8",
                          "DO 9", "DO 10", "DO 11", "DO 12", "DO 13", "DO 14", "DO 15", "DO 16"]
            }
            """;
            File.WriteAllText(tempPath, legacyJson);

            var loaded = AppConfigManager.Load(tempPath);

            Assert.Equal("DI 0", loaded.DiNames[0]);
            Assert.Equal($"DI {IoSnapshot.DiCount - 1}", loaded.DiNames[^1]);
            Assert.Equal("DO 0", loaded.DoNames[0]);
            Assert.Equal("DO 14", loaded.DoNames[14]);
            Assert.Equal("NG Buzzer", loaded.DoNames[3]);
        }
        finally
        {
            File.Delete(tempPath);
        }
    }
}

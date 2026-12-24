namespace VC3000IOController.Core;

public enum FlowStepType
{
    SetDo,
    PulseDo,
    WaitDi,
    CheckDi,
    Delay,
    AllDo,
    TcpOut,
    TcpIn
}

public sealed class FlowStep
{
    public FlowStepType StepType { get; set; } = FlowStepType.SetDo;
    public int Channel { get; set; } = 1;
    public bool TargetState { get; set; } = true;
    public int DurationMs { get; set; } = 500;
    public string Payload { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;

    public FlowStep Clone() => new()
    {
        StepType = StepType,
        Channel = Channel,
        TargetState = TargetState,
        DurationMs = DurationMs,
        Payload = Payload,
        Note = Note
    };
}

public sealed class FlowSettings
{
    public bool WaitStartTrigger { get; set; }
    public int StartTriggerDiChannel { get; set; } = 1;
    public bool StartTriggerHigh { get; set; } = true;
    public bool LoopEnabled { get; set; }
    public List<FlowStep> Steps { get; set; } = CreateDefaultSteps();

    public static List<FlowStep> CreateDefaultSteps() =>
    [
        new FlowStep { StepType = FlowStepType.SetDo, Channel = 1, TargetState = true, DurationMs = 0, Note = "Trigger Light / Ready" },
        new FlowStep { StepType = FlowStepType.Delay, Channel = 1, TargetState = true, DurationMs = 100, Note = "Settle 100ms" },
        new FlowStep { StepType = FlowStepType.PulseDo, Channel = 2, TargetState = true, DurationMs = 300, Note = "Camera / Reject Pulse" },
        new FlowStep { StepType = FlowStepType.SetDo, Channel = 1, TargetState = false, DurationMs = 0, Note = "Light OFF" }
    ];
}

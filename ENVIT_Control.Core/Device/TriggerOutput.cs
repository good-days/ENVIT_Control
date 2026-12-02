namespace ENVIT_Control.Core.Device;

/// <summary>What a Trigger Output does with a trigger that arrives while its burst runs.</summary>
public enum RetriggerMode
{
    /// <summary>The trigger is dropped and the running burst completes.</summary>
    Ignore = 0,

    /// <summary>The burst starts again from its delay. The default of the device.</summary>
    Restart = 1,
}

/// <summary>
/// Settings of one Trigger Output (0xA3, Plan section 7.2). On each trigger of its source the output makes
/// <see cref="Burst"/> pulses: the first rises <see cref="Delay"/> after the trigger, each is high for
/// <see cref="Pulse"/>, and they repeat every Delay + Pulse. Times are in the unit of the device, 0.1 us.
/// </summary>
/// <param name="Output">0 = Trigger Output 1, 1 = Trigger Output 2.</param>
/// <param name="On">False: the output stays low.</param>
/// <param name="Source"><see cref="SourceInternal"/>, or trigger input 1 to 32.</param>
/// <param name="Delay">0 to 65535, in 0.1 us.</param>
/// <param name="Pulse">1 to 65535, in 0.1 us.</param>
/// <param name="Burst">Pulses per trigger, 1 to 65535.</param>
public sealed record TriggerOutputSettings(int Output, bool On, int Source, RetriggerMode Retrigger, int Delay, int Pulse, int Burst)
{
    /// <summary>The protocol has two Trigger Outputs.</summary>
    public const int MaxOutputs = 2;

    /// <summary>The internal trigger source, shared by the Trigger Outputs (0xA8).</summary>
    public const int SourceInternal = 0;

    public const int SourceMax = 32;

    public const int DelayMin = 0;

    public const int PulseMin = 1;

    public const int BurstMin = 1;

    /// <summary>Largest delay, pulse and burst: 16 bits on the wire.</summary>
    public const int ValueMax = 65535;

    /// <summary>
    /// Largest delay and pulse the program lets the user set: 1 ms (Plan D32). The device takes up to
    /// <see cref="ValueMax"/>; a larger value it has already is shown, a new one stays within this limit.
    /// </summary>
    public const int TimeLimit = 10_000;

    /// <summary>Ticks of the device in one microsecond.</summary>
    public const int TicksPerMicrosecond = 10;

    /// <summary>Ticks of the device in one second.</summary>
    public const long TicksPerSecond = 10_000_000;

    /// <summary>Time from the trigger to the end of the last pulse, in 0.1 us.</summary>
    public long BurstLength => (long)Burst * (Delay + Pulse);

    /// <summary>True when the device takes the values (the device checks the source it has itself).</summary>
    public bool IsInRange =>
        Source is >= SourceInternal and <= SourceMax
        && Delay is >= DelayMin and <= ValueMax
        && Pulse is >= PulseMin and <= ValueMax
        && Burst is >= BurstMin and <= ValueMax
        && Enum.IsDefined(Retrigger);

    /// <summary>
    /// True when a burst cannot end before the next trigger of a source with this frequency: with
    /// <see cref="RetriggerMode.Restart"/> it starts again and never completes, with
    /// <see cref="RetriggerMode.Ignore"/> triggers are dropped.
    /// </summary>
    public bool OutlastsPeriodOf(InternalTriggerFrequency frequency)
    {
        ArgumentNullException.ThrowIfNull(frequency);
        return frequency.ActualMilliHz > 0 && BurstLength * frequency.ActualMilliHz >= TicksPerSecond * 1000;
    }
}

/// <summary>
/// Counters of one Trigger Output (0xA9). Starts asked for = <see cref="Fire"/> + <see cref="Drop"/>; while no
/// burst runs, Fire = <see cref="Done"/> + <see cref="Restart"/> + <see cref="Abort"/>.
/// </summary>
/// <param name="Output">0 = Trigger Output 1, 1 = Trigger Output 2.</param>
/// <param name="Fire">Bursts started, restarts included.</param>
/// <param name="Drop">Triggers dropped while a burst ran (<see cref="RetriggerMode.Ignore"/>).</param>
/// <param name="Restart">Restarts (<see cref="RetriggerMode.Restart"/>).</param>
/// <param name="Done">Bursts completed.</param>
/// <param name="Late">Late timer handling of the device; it should stay 0.</param>
/// <param name="Abort">Bursts stopped before their end by a set of the Trigger Output.</param>
/// <param name="Busy">True while a burst runs.</param>
public sealed record TriggerOutputCounters(int Output, uint Fire, uint Drop, uint Restart, uint Done, uint Late, uint Abort, bool Busy)
{
    public static TriggerOutputCounters Zero(int output) => new(output, 0, 0, 0, 0, 0, 0, false);
}

/// <summary>
/// Frequency of the internal trigger source (0xA8): one timer for every Trigger Output that uses it. The timer
/// divides a clock by whole numbers, so the frequency it makes can differ from the one set.
/// </summary>
/// <param name="Hz">The frequency set, 1 to 100000 Hz.</param>
/// <param name="ActualMilliHz">The frequency the timer makes, in 1/1000 Hz.</param>
public sealed record InternalTriggerFrequency(int Hz, long ActualMilliHz)
{
    public const int HzMin = 1;

    public const int HzMax = 100_000;

    public double ActualHz => ActualMilliHz / 1000.0;

    /// <summary>True when the timer makes another frequency than the one set.</summary>
    public bool DiffersFromSet => ActualMilliHz != Hz * 1000L;
}

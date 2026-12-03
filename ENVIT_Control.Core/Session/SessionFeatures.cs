using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;

namespace ENVIT_Control.Core.Session;

/// <summary>Tabs of the Configuration Window (Plan section 7.3).</summary>
public enum ConfigurationTab
{
    Network,
    Calibration,
    Update,
    Factory,
    Psu,
    System,
}

/// <summary>
/// What a connection offers. This is the one place that decides it from the mode and the device; the views only
/// use the result (Plan section 5.2, principle 6; sections 6.1, 6.3, 7.2).
/// </summary>
public sealed record SessionFeatures
{
    private static readonly ConfigurationTab[] UserTabs = [ConfigurationTab.Network];

    private static readonly ConfigurationTab[] AdminTabs =
    [
        ConfigurationTab.Network, ConfigurationTab.Calibration, ConfigurationTab.Update,
        ConfigurationTab.Factory, ConfigurationTab.Psu, ConfigurationTab.System,
    ];

    private static readonly ConfigurationTab[] BootloaderTabs = [ConfigurationTab.Update];

    /// <summary>The device has trigger inputs. False: the area is shown dimmed (Plan D23).</summary>
    public bool TriggerInput { get; private init; }

    public bool TriggerOutput { get; private init; }

    /// <summary>The device supports the Continuous mode.</summary>
    public bool Continuous { get; private init; }

    public bool Strobe { get; private init; }

    public bool Sequential { get; private init; }

    /// <summary>Frequency of the internal trigger: both modes, for a device with a Trigger Output (Plan D10 as
    /// changed 2026-12-02).</summary>
    public bool InternalTrigger { get; private init; }

    /// <summary>Retrigger setting of a Trigger Output: Admin Mode only (Plan D33).</summary>
    public bool TriggerOutputRetrigger { get; private init; }

    /// <summary>Trigger State of a Trigger Output (counters, burst lamp, Clear): Admin Mode only (Plan D33). The
    /// counters are read only where they are shown.</summary>
    public bool TriggerOutputState { get; private init; }

    /// <summary>Data Save of the top bar.</summary>
    public bool DataSave { get; private init; }

    /// <summary>Protocol Log: Admin Mode only.</summary>
    public bool ProtocolLog { get; private init; }

    /// <summary>Switch to Korean: Admin Mode only (Plan D17).</summary>
    public bool LanguageSwitch { get; private init; }

    /// <summary>Network tab: the lines that tell what the device uses at this moment and the state of its Ethernet
    /// cable. Admin Mode only (Plan D38).</summary>
    public bool NetworkStatusText { get; private init; }

    /// <summary>Tabs of the Configuration Window, in the order of the screen.</summary>
    public IReadOnlyList<ConfigurationTab> ConfigurationTabs { get; private init; } = [];

    public static SessionFeatures For(AccessMode mode, DeviceState state, DeviceInfo? info)
    {
        bool admin = mode == AccessMode.Admin;
        if (state == DeviceState.Bootloader || info is null)
        {
            // Bootloader: only the firmware update, and only in Admin Mode (Plan D8).
            return new SessionFeatures
            {
                ProtocolLog = admin,
                LanguageSwitch = admin,
                ConfigurationTabs = admin ? BootloaderTabs : [],
            };
        }

        return new SessionFeatures
        {
            TriggerInput = info.TriggerInputs > 0,
            TriggerOutput = info.TriggerOutputs > 0,
            Continuous = info.Supports(OperationMode.Continuous),
            Strobe = info.Supports(OperationMode.Strobe),
            Sequential = info.Supports(OperationMode.Sequential),
            InternalTrigger = info.TriggerOutputs > 0,
            TriggerOutputRetrigger = admin && info.TriggerOutputs > 0,
            TriggerOutputState = admin && info.TriggerOutputs > 0,
            DataSave = true,
            ProtocolLog = admin,
            LanguageSwitch = admin,
            NetworkStatusText = admin,
            ConfigurationTabs = admin ? AdminTabs : UserTabs,
        };
    }
}

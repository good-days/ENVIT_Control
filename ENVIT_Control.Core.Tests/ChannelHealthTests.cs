using ENVIT_Control.Core.Connection;
using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Simulation;

namespace ENVIT_Control.Core.Tests;

/// <summary>PSU state of a channel and the oldest application (Plan D11, section 4.1; Instruction v00.01.04).</summary>
public class ChannelHealthTests
{
    private static DeviceStatus Status(
        uint usable = 0b1111, uint lost = 0, uint error = 0, uint warning = 0, PsuAbnormal abnormal = PsuAbnormal.None,
        bool verifying = false, OutputError[]? errors = null) =>
        new(
            OperationMode.Continuous,
            new OutputState(0, 0, 0, error, warning, errors ?? new OutputError[32]),
            new PsuState(verifying, abnormal == PsuAbnormal.None && !verifying, usable, lost, 0, abnormal));

    [Fact]
    public void Normal_WhenNothingIsReported()
    {
        Assert.Equal(ChannelHealth.Normal, ChannelHealth.Of(Status(), 0));
        Assert.Equal(ChannelHealth.Normal, ChannelHealth.Of(null, 0));      // bootloader: no status
    }

    [Fact]
    public void Error_ForAChannelThatCannotGiveItsOutput()
    {
        var errors = new OutputError[32];
        errors[2] = OutputError.Nack;

        Assert.Equal(new ChannelHealth(ChannelCondition.Error, ChannelIssue.NotUsable), ChannelHealth.Of(Status(usable: 0b1110), 0));
        Assert.Equal(new ChannelHealth(ChannelCondition.Error, ChannelIssue.Lost), ChannelHealth.Of(Status(lost: 0b0010), 1));
        Assert.Equal(
            new ChannelHealth(ChannelCondition.Error, ChannelIssue.WriteError, OutputError.Nack),
            ChannelHealth.Of(Status(error: 0b0100, errors: errors), 2));
        Assert.Equal(ChannelHealth.Normal, ChannelHealth.Of(Status(lost: 0b0010), 0));     // the other channels are not touched
    }

    [Fact]
    public void Warning_ForAModuleWarning()
    {
        Assert.Equal(new ChannelHealth(ChannelCondition.Warning, ChannelIssue.ModuleWarning), ChannelHealth.Of(Status(warning: 0b1000), 3));
    }

    [Fact]
    public void TheMostSeriousCauseWins()
    {
        // Lost before a write error before a warning; the state of the device before all of them.
        DeviceStatus all = Status(lost: 0b0001, error: 0b0001, warning: 0b0001);

        Assert.Equal(ChannelIssue.Lost, ChannelHealth.Of(all, 0).Issue);
        Assert.Equal(ChannelIssue.WriteError, ChannelHealth.Of(Status(error: 0b0001, warning: 0b0001), 0).Issue);
        Assert.Equal(ChannelIssue.DeviceAbnormal, ChannelHealth.Of(all with { Psu = all.Psu with { Abnormal = PsuAbnormal.Bus } }, 0).Issue);
    }

    [Fact]
    public void AbnormalDevice_IsAnErrorOfEveryChannel()
    {
        DeviceStatus status = Status(abnormal: PsuAbnormal.EmergencyStop);

        for (int channel = 0; channel < 4; channel++)
        {
            Assert.Equal(new ChannelHealth(ChannelCondition.Error, ChannelIssue.DeviceAbnormal), ChannelHealth.Of(status, channel));
        }
    }

    [Fact]
    public void RunningVerification_IsAWarningAndHidesWhatIsNotKnownYet()
    {
        // Usable is empty until the verification has ended: that is not "no usable module".
        DeviceStatus status = Status(usable: 0, verifying: true);

        Assert.Equal(new ChannelHealth(ChannelCondition.Warning, ChannelIssue.VerifyRunning), ChannelHealth.Of(status, 0));
    }

    [Fact]
    public void OutputState_ComparesItsErrorListByValue()
    {
        var a = new OutputState(1, 1, 0, 0, 0, new OutputError[32]);
        var b = new OutputState(1, 1, 0, 0, 0, new OutputError[32]);
        var errors = new OutputError[32];
        errors[5] = OutputError.Cml;

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, b with { Errors = errors });
        Assert.Equal(OutputError.Cml, (b with { Errors = errors }).ErrorOf(5));
        Assert.Equal(OutputError.None, a.ErrorOf(40));
        Assert.Equal(new OutputMask(1, 1), a.Outputs);
        Assert.Equal(new OutputMask(3, 1), a.With(new OutputSwitch(1, true, false)).Outputs);
    }

    // ---- oldest application (Plan section 4.1, 6.3) ----

    [Fact]
    public void Application0914_IsRefusedInBothModes()
    {
        var user = SimulatedDevice.Application0914();
        var admin = SimulatedDevice.Application0914();

        ConnectResult userResult = ConnectionSequence.Run(user, AccessMode.User);
        ConnectResult adminResult = ConnectionSequence.Run(admin, AccessMode.Admin, admin.MasterKey);

        Assert.Equal((ConnectStatus.Refused, RefusalReason.UnsupportedFirmware), (userResult.Status, userResult.Refusal));
        Assert.Equal((ConnectStatus.Refused, RefusalReason.FirmwareTooOld), (adminResult.Status, adminResult.Refusal));
        Assert.Equal(new Version(0, 9, 14), adminResult.FirmwareVersion);
        Assert.DoesNotContain("GetOperationMode", user.Calls);
        Assert.Equal("Lock", admin.Calls[^1]);          // Admin Mode: the area is closed again
        Assert.False(admin.Unlocked);
    }

    [Fact]
    public void MinimumFirmware_IsTheVersionWithTheWarningMask()
    {
        Assert.Equal(new Version(0, 9, 15), DeviceInfo.MinimumFirmware);
        Assert.True(ConnectionSequence.Run(SimulatedDevice.Provisioned(), AccessMode.User).IsConnected);
    }
}

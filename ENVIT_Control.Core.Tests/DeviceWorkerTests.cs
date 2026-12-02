using ENVIT_Control.Core.Device;
using ENVIT_Control.Core.Session;
using ENVIT_Control.Core.Simulation;

namespace ENVIT_Control.Core.Tests;

/// <summary>The communication worker (Plan section 5.2 principles 2 and 3, section 5.3; Instruction v00.00.04
/// section 2).</summary>
public class DeviceWorkerTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task RunAsync_RunsOffTheCallingThreadAndReturnsTheAnswer()
    {
        var device = SimulatedDevice.Provisioned();
        using var worker = new DeviceWorker(device);
        int caller = Environment.CurrentManagedThreadId;

        (Version version, int thread) = await worker.RunAsync(d => (d.GetVersion(), Environment.CurrentManagedThreadId)).WaitAsync(Wait);

        Assert.Equal(new Version(0, 9, 15), version);
        Assert.NotEqual(caller, thread);
    }

    [Fact]
    public async Task RunAsync_KeepsTheOrderOfTheRequests()
    {
        var device = SimulatedDevice.Provisioned();
        using var worker = new DeviceWorker(device);
        var order = new List<int>();

        Task[] tasks = [.. Enumerable.Range(0, 20).Select(i => worker.RunAsync(_ => order.Add(i)))];
        await Task.WhenAll(tasks).WaitAsync(Wait);

        Assert.Equal(Enumerable.Range(0, 20), order);
    }

    [Fact]
    public async Task RunAsync_PassesTheFailureToTheCaller()
    {
        var device = SimulatedDevice.Bootloader();
        using var worker = new DeviceWorker(device);

        var ex = await Assert.ThrowsAsync<DeviceException>(() => worker.RunAsync(d => d.GetDeviceInfo()).WaitAsync(Wait));

        Assert.True(ex.IsRejected(RejectCode.UnknownCommand));
        Assert.False(worker.IsLinkLost);
    }

    [Fact]
    public async Task UserRequest_RunsBeforeAPollThatIsDue()
    {
        var device = SimulatedDevice.Provisioned();
        using var worker = new DeviceWorker(device);
        var order = new List<string>();
        using var release = new ManualResetEventSlim();
        using var polled = new ManualResetEventSlim();

        // Hold the worker, let the poll become due, then ask for a user request.
        Task blocker = worker.RunAsync(_ => release.Wait(Wait));
        worker.StartPolling(TimeSpan.FromMilliseconds(1), _ =>
        {
            lock (order)
            {
                order.Add("poll");
            }

            polled.Set();
        });
        await Task.Delay(50);
        Task user = worker.RunAsync(_ =>
        {
            lock (order)
            {
                order.Add("user");
            }
        });
        release.Set();

        await Task.WhenAll(blocker, user).WaitAsync(Wait);
        Assert.True(polled.Wait(Wait));
        worker.StopPolling();

        lock (order)
        {
            Assert.Equal("user", order[0]);
            Assert.Contains("poll", order);
        }
    }

    [Fact]
    public async Task Polling_RunsPeriodicallyUntilStopped()
    {
        var device = SimulatedDevice.Provisioned();
        using var worker = new DeviceWorker(device);
        int count = 0;
        using var three = new ManualResetEventSlim();

        worker.StartPolling(TimeSpan.FromMilliseconds(10), _ =>
        {
            if (Interlocked.Increment(ref count) == 3)
            {
                three.Set();
            }
        });

        Assert.True(three.Wait(Wait));
        worker.StopPolling();
        await worker.RunAsync(_ => { }).WaitAsync(Wait);     // a poll in progress has finished after this
        int stoppedAt = Volatile.Read(ref count);
        await Task.Delay(80);
        Assert.Equal(stoppedAt, Volatile.Read(ref count));
    }

    [Fact]
    public async Task LinkLoss_AfterThreeRequestsWithoutAnswer()
    {
        var device = SimulatedDevice.Provisioned();
        using var worker = new DeviceWorker(device);
        int raised = 0;
        worker.LinkLost += (_, _) => Interlocked.Increment(ref raised);
        device.Responding = false;

        for (int i = 0; i < 2; i++)
        {
            await Assert.ThrowsAsync<DeviceException>(() => worker.RunAsync(d => d.GetVersion()).WaitAsync(Wait));
            Assert.False(worker.IsLinkLost);
        }

        await Assert.ThrowsAsync<DeviceException>(() => worker.RunAsync(d => d.GetVersion()).WaitAsync(Wait));

        Assert.True(worker.IsLinkLost);
        Assert.Equal(1, raised);
        Assert.Equal(3, device.Calls.Count);

        // Later requests fail at once and nothing more is sent.
        var ex = await Assert.ThrowsAsync<DeviceException>(() => worker.RunAsync(d => d.GetVersion()).WaitAsync(Wait));
        Assert.Equal(DeviceFailure.Link, ex.Failure);
        Assert.Equal(3, device.Calls.Count);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task LinkLoss_CountsOnlyRequestsInARow()
    {
        var device = SimulatedDevice.Provisioned();
        using var worker = new DeviceWorker(device);

        for (int round = 0; round < 3; round++)
        {
            device.Responding = false;
            await Assert.ThrowsAsync<DeviceException>(() => worker.RunAsync(d => d.GetVersion()).WaitAsync(Wait));
            await Assert.ThrowsAsync<DeviceException>(() => worker.RunAsync(d => d.GetVersion()).WaitAsync(Wait));
            device.Responding = true;
            await worker.RunAsync(d => d.GetVersion()).WaitAsync(Wait);
        }

        Assert.False(worker.IsLinkLost);
    }

    [Fact]
    public async Task LinkLoss_ARejectionIsAnAnswer()
    {
        var device = SimulatedDevice.Bootloader();
        using var worker = new DeviceWorker(device);

        for (int i = 0; i < 5; i++)
        {
            await Assert.ThrowsAsync<DeviceException>(() => worker.RunAsync(d => d.GetOperationMode()).WaitAsync(Wait));
        }

        Assert.False(worker.IsLinkLost);
    }

    [Fact]
    public void LinkLoss_IsFoundByThePollingAndStopsIt()
    {
        var device = SimulatedDevice.Provisioned();
        using var worker = new DeviceWorker(device);
        using var lost = new ManualResetEventSlim();
        int pollFailures = 0;
        worker.LinkLost += (_, _) => lost.Set();
        worker.PollFailed += (_, _) => Interlocked.Increment(ref pollFailures);
        device.LinkBroken = true;

        worker.StartPolling(TimeSpan.FromMilliseconds(5), d => d.GetVersion());

        Assert.True(lost.Wait(Wait));
        Thread.Sleep(60);
        Assert.Equal(3, device.Calls.Count);     // no poll after the loss
        Assert.Equal(3, Volatile.Read(ref pollFailures));
    }

    [Fact]
    public async Task LinkLoss_FailsTheRequestsThatWait()
    {
        var device = SimulatedDevice.Provisioned();
        using var worker = new DeviceWorker(device, linkLossThreshold: 1);
        using var release = new ManualResetEventSlim();

        Task<Version> first = worker.RunAsync(d =>
        {
            release.Wait(Wait);
            return d.GetVersion();
        });
        Task<Version> waiting = worker.RunAsync(d => d.GetVersion());
        device.Responding = false;
        release.Set();

        Assert.Equal(DeviceFailure.Timeout, (await Assert.ThrowsAsync<DeviceException>(() => first.WaitAsync(Wait))).Failure);
        Assert.Equal(DeviceFailure.Link, (await Assert.ThrowsAsync<DeviceException>(() => waiting.WaitAsync(Wait))).Failure);
        Assert.Single(device.Calls);
    }

    [Fact]
    public async Task Dispose_FailsWaitingRequestsAndRefusesNewOnes()
    {
        var device = SimulatedDevice.Provisioned();
        var worker = new DeviceWorker(device);
        using var release = new ManualResetEventSlim();

        Task blocker = worker.RunAsync(_ => release.Wait(Wait));
        Task<Version> waiting = worker.RunAsync(d => d.GetVersion());
        Task dispose = Task.Run(worker.Dispose);
        await Task.Delay(30);
        release.Set();
        await dispose.WaitAsync(Wait);

        await blocker.WaitAsync(Wait);      // the request in progress finished
        await Assert.ThrowsAsync<DeviceException>(() => waiting.WaitAsync(Wait));
        await Assert.ThrowsAsync<DeviceException>(() => worker.RunAsync(d => d.GetVersion()).WaitAsync(Wait));
        Assert.False(device.IsDisposed);    // the device belongs to the session
        worker.Dispose();
    }
}

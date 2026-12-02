using System.Diagnostics;
using ENVIT_Control.Core.Device;

namespace ENVIT_Control.Core.Session;

/// <summary>
/// The one thread that talks to the device (Plan section 5.2, principles 2 and 3; Instruction v00.00.04 section 2).
/// Requests of the user run in the order they were asked; the polling request runs only while no user request
/// waits. After <see cref="LinkLossThreshold"/> requests in a row ended in a timeout or a link failure the link
/// counts as lost: polling stops and later requests fail at once instead of waiting for a timeout each.
/// Events are raised on the worker thread.
/// </summary>
public sealed class DeviceWorker : IDisposable
{
    public const int DefaultLinkLossThreshold = 3;

    private IControlDevice _device;
    private readonly object _gate = new();
    private readonly Queue<IWork> _queue = new();
    private readonly Thread _thread;

    private Action<IControlDevice>? _poll;
    private TimeSpan _pollInterval;
    private long _nextPoll;
    private int _losses;
    private bool _linkLost;
    private bool _stopping;

    public DeviceWorker(IControlDevice device, int linkLossThreshold = DefaultLinkLossThreshold)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentOutOfRangeException.ThrowIfLessThan(linkLossThreshold, 1);
        _device = device;
        LinkLossThreshold = linkLossThreshold;
        _thread = new Thread(Loop) { IsBackground = true, Name = "ENVIT device worker" };
        _thread.Start();
    }

    /// <summary>Requests in a row without an answer that mean the link is lost.</summary>
    public int LinkLossThreshold { get; }

    /// <summary>Raised once when the link counts as lost.</summary>
    public event EventHandler? LinkLost;

    /// <summary>Raised when the polling request failed. The failure also counts for the link loss.</summary>
    public event EventHandler<Exception>? PollFailed;

    public bool IsLinkLost
    {
        get
        {
            lock (_gate)
            {
                return _linkLost;
            }
        }
    }

    /// <summary>Runs a request of the user on the worker thread. The task fails with the exception of the request,
    /// or with a <see cref="DeviceException"/> (Link) when the link is lost or the worker has stopped.</summary>
    public Task<T> RunAsync<T>(Func<IControlDevice, T> request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var work = new Work<T>(request);
        lock (_gate)
        {
            if (_stopping || _linkLost)
            {
                return Task.FromException<T>(Closed());
            }

            _queue.Enqueue(work);
            Monitor.PulseAll(_gate);
        }

        return work.Task;
    }

    public Task RunAsync(Action<IControlDevice> request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RunAsync(device =>
        {
            request(device);
            return true;
        });
    }

    /// <summary>
    /// From now on the requests go to another device object: the link was opened again (Instruction v00.03.02).
    /// Called from a request while it runs on the worker thread, so no other request is on its way; the caller
    /// disposes the old object. The count of unanswered requests starts again.
    /// </summary>
    public void ReplaceDevice(IControlDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (Thread.CurrentThread != _thread)
        {
            throw new InvalidOperationException("The device is replaced from a request on the worker thread.");
        }

        lock (_gate)
        {
            _device = device;
            _losses = 0;
        }
    }

    /// <summary>
    /// Gives the link up without waiting for unanswered requests: polling stops and requests fail at once.
    /// <see cref="LinkLost"/> is not raised; the caller tells what happened.
    /// </summary>
    public void GiveUp()
    {
        lock (_gate)
        {
            _linkLost = true;
            FailWaiting();
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Starts or replaces the polling request. The first run is one interval from now.</summary>
    public void StartPolling(TimeSpan interval, Action<IControlDevice> poll)
    {
        ArgumentNullException.ThrowIfNull(poll);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        lock (_gate)
        {
            _poll = poll;
            _pollInterval = interval;
            _nextPoll = Stopwatch.GetTimestamp() + ToTicks(interval);
            Monitor.PulseAll(_gate);
        }
    }

    public void StopPolling()
    {
        lock (_gate)
        {
            _poll = null;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Stops the thread. A request in progress finishes first; waiting requests fail. The device is not
    /// disposed here.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_stopping)
            {
                return;
            }

            _stopping = true;
            Monitor.PulseAll(_gate);
        }

        if (Thread.CurrentThread != _thread)
        {
            _thread.Join();
        }
    }

    private static long ToTicks(TimeSpan time) => (long)(time.TotalSeconds * Stopwatch.Frequency);

    private static DeviceException Closed() => new(DeviceFailure.Link, 0, "The link to the device is closed.");

    private void Loop()
    {
        while (true)
        {
            IWork? work = null;
            Action<IControlDevice>? poll = null;
            lock (_gate)
            {
                while (true)
                {
                    if (_stopping)
                    {
                        FailWaiting();
                        return;
                    }

                    if (_queue.Count > 0)
                    {
                        work = _queue.Dequeue();
                        break;
                    }

                    if (_poll is null || _linkLost)
                    {
                        Monitor.Wait(_gate);
                        continue;
                    }

                    long remaining = _nextPoll - Stopwatch.GetTimestamp();
                    if (remaining <= 0)
                    {
                        poll = _poll;
                        _nextPoll = Stopwatch.GetTimestamp() + ToTicks(_pollInterval);
                        break;
                    }

                    Monitor.Wait(_gate, TimeSpan.FromSeconds((double)remaining / Stopwatch.Frequency) + TimeSpan.FromMilliseconds(1));
                }
            }

            if (work is not null)
            {
                // The link state is settled before the caller sees the result.
                Track(work.Run(_device));
                work.Complete();
            }
            else if (poll is not null)
            {
                RunPoll(poll);
            }
        }
    }

    private void RunPoll(Action<IControlDevice> poll)
    {
        Exception? failure = null;
        try
        {
            poll(_device);
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        if (failure is not null)
        {
            PollFailed?.Invoke(this, failure);
        }

        Track(failure);
    }

    /// <summary>Counts requests without an answer. An answer, a NAK included, shows the device is there.</summary>
    private void Track(Exception? failure)
    {
        bool lost = false;
        lock (_gate)
        {
            if (failure is DeviceException { IsLinkLoss: true })
            {
                _losses++;
                if (_losses >= LinkLossThreshold && !_linkLost)
                {
                    _linkLost = true;
                    lost = true;
                    FailWaiting();
                }
            }
            else if (failure is null or DeviceException)
            {
                _losses = 0;
            }
        }

        if (lost)
        {
            LinkLost?.Invoke(this, EventArgs.Empty);
        }
    }

    private void FailWaiting()
    {
        while (_queue.Count > 0)
        {
            _queue.Dequeue().Fail(Closed());
        }
    }

    private interface IWork
    {
        /// <summary>Runs the request and returns its exception, or null. The task is not completed yet.</summary>
        Exception? Run(IControlDevice device);

        /// <summary>Hands the outcome of <see cref="Run"/> to the caller.</summary>
        void Complete();

        void Fail(Exception exception);
    }

    private sealed class Work<T>(Func<IControlDevice, T> request) : IWork
    {
        // Continuations run elsewhere, so a slow caller does not hold the worker thread.
        private readonly TaskCompletionSource<T> _source = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private T? _result;
        private Exception? _failure;

        public Task<T> Task => _source.Task;

        public Exception? Run(IControlDevice device)
        {
            try
            {
                _result = request(device);
            }
            catch (Exception ex)
            {
                _failure = ex;
            }

            return _failure;
        }

        public void Complete()
        {
            if (_failure is not null)
            {
                _source.SetException(_failure);
            }
            else
            {
                _source.SetResult(_result!);
            }
        }

        public void Fail(Exception exception) => _source.SetException(exception);
    }
}

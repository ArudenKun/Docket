using System.ComponentModel;
using System.Runtime.CompilerServices;
using ReactiveUI.Primitives.Disposables;
using Singulink.UI.Tasks;

namespace Docket.Tasks;

public abstract class BusyTaskRunner : ITaskRunner, INotifyPropertyChanged
{
    private sealed class BusyGeneration : IDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly LeasedDisposable _lifetime;
        private IDisposable? _busyScope;

        public BusyGeneration(IDisposable busyScope)
        {
            _busyScope = busyScope;
            _lifetime = new LeasedDisposable(_cts);
        }

        public CancellationToken Token => _cts.Token;

        public IDisposable Lease() => _lifetime.Lease();

        public void Cancel()
        {
            try
            {
                _cts.Cancel();
            }
            catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _busyScope, null)?.Dispose();
            _lifetime.Dispose();
        }
    }

    private readonly TaskRunner _runner;
    private readonly Lock _busyLock = new();
    private BusyGeneration? _currentGeneration;
    private int _activeOperations;
    private string _busyText = string.Empty;

    protected BusyTaskRunner()
    {
        _runner = new TaskRunner(OnRunnerBusyChanged);
        _runner.PropertyChanged += OnRunnerPropertyChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsBusy => _runner.IsBusy;

    public bool HasThreadAccess => _runner.HasThreadAccess;

    public string BusyText => Volatile.Read(ref _busyText);

    public async Task<(bool Success, TResult? Value)> TryRunBusyAsync<TResult>(
        Func<CancellationToken, Task<TResult>> func,
        string busyText = "",
        BusyMode mode = BusyMode.CancelPrevious,
        CancellationToken cancellationToken = default
    )
    {
        BusyGeneration generation;
        BusyGeneration? generationToCancel = null;
        IDisposable lease;

        lock (_busyLock)
        {
            if (mode == BusyMode.IgnoreIfBusy && (_activeOperations > 0 || _runner.IsBusy))
            {
                return (false, default);
            }

            if (mode == BusyMode.CancelPrevious)
            {
                generationToCancel = _currentGeneration;
                _currentGeneration = null;
                _activeOperations = 0;
            }

            _currentGeneration ??= new BusyGeneration(_runner.EnterBusyScope());
            generation = _currentGeneration;
            lease = generation.Lease();
            _activeOperations++;
        }

        CancelGeneration(generationToCancel);

        using (lease)
        using (
            var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                generation.Token,
                cancellationToken
            )
        )
        {
            try
            {
                await UpdateBusyTextAsync(generation, busyText);
                linkedCts.Token.ThrowIfCancellationRequested();
                var result = await func(linkedCts.Token);
                return (true, result);
            }
            catch (OperationCanceledException) when (linkedCts.IsCancellationRequested)
            {
                return (false, default);
            }
            finally
            {
                bool shouldReset;
                BusyGeneration? generationToDispose = null;

                lock (_busyLock)
                {
                    if (ReferenceEquals(_currentGeneration, generation))
                    {
                        _activeOperations--;
                        shouldReset = _activeOperations == 0;
                        if (shouldReset)
                        {
                            _currentGeneration = null;
                            generationToDispose = generation;
                        }
                    }
                    else
                    {
                        shouldReset = false;
                    }
                }

                generationToDispose?.Dispose();

                if (shouldReset)
                {
                    ClearBusyTextIfIdle();
                }
            }
        }
    }

    public void CancelBusy()
    {
        BusyGeneration? generationToCancel;

        lock (_busyLock)
        {
            generationToCancel = _currentGeneration;
            _currentGeneration = null;
            _activeOperations = 0;
        }

        ClearBusyTextIfIdle();
        CancelGeneration(generationToCancel);
    }

    public void RunAndForget(Func<Task> taskFunc) => _runner.RunAndForget(taskFunc);

    public void RunAndForget(Task task) => _runner.RunAndForget(task);

    public void RunAsBusyAndForget(Func<Task> taskFunc) => _runner.RunAsBusyAndForget(taskFunc);

    public void RunAsBusyAndForget(Task task) => _runner.RunAsBusyAndForget(task);

    public Task RunAsBusyAsync(Func<Task> taskFunc) => _runner.RunAsBusyAsync(taskFunc);

    public Task<T> RunAsBusyAsync<T>(Func<Task<T>> taskFunc) => _runner.RunAsBusyAsync(taskFunc);

    public Task<T> RunAsBusyAsync<T>(Task<T> task) => _runner.RunAsBusyAsync(task);

    public Task RunAsBusyAsync(Task task) => _runner.RunAsBusyAsync(task);

    public void Post(Action action) => _runner.Post(action);

    public ValueTask SendAsync(Action action) => _runner.SendAsync(action);

    public ValueTask SendAsync<T>(T state, Action<T> action) => _runner.SendAsync(state, action);

    public ValueTask<TResult> SendAsync<TResult>(Func<TResult> func) => _runner.SendAsync(func);

    public ValueTask<TResult> SendAsync<T, TResult>(T state, Func<T, TResult> func) =>
        _runner.SendAsync(state, func);

    public Task SendAsync(Func<Task> taskFunc) => _runner.SendAsync(taskFunc);

    public Task<TResult> SendAsync<TResult>(Func<Task<TResult>> taskFunc) =>
        _runner.SendAsync(taskFunc);

    public Task WaitForIdleAsync(bool waitForNonBusyTasks = false) =>
        _runner.WaitForIdleAsync(waitForNonBusyTasks);

    private ValueTask UpdateBusyTextAsync(BusyGeneration generation, string busyText) =>
        _runner.SendAsync(() => ApplyBusyText(generation, busyText));

    private void ApplyBusyText(BusyGeneration generation, string busyText)
    {
        bool changed;

        lock (_busyLock)
        {
            if (!ReferenceEquals(_currentGeneration, generation))
                return;

            changed = !string.Equals(
                Volatile.Read(ref _busyText),
                busyText,
                StringComparison.Ordinal
            );
            if (changed)
            {
                Volatile.Write(ref _busyText, busyText);
            }
        }

        if (changed)
        {
            OnPropertyChanged(nameof(BusyText));
        }
    }

    private void ClearBusyTextIfIdle()
    {
        if (_runner.HasThreadAccess)
        {
            ClearBusyTextIfIdleCore();
        }
        else
        {
            _runner.Post(ClearBusyTextIfIdleCore);
        }
    }

    private void ClearBusyTextIfIdleCore()
    {
        bool changed;

        lock (_busyLock)
        {
            if (_currentGeneration is not null)
                return;

            changed = Volatile.Read(ref _busyText).Length != 0;
            if (changed)
            {
                Volatile.Write(ref _busyText, string.Empty);
            }
        }

        if (changed)
        {
            OnPropertyChanged(nameof(BusyText));
        }
    }

    private void OnRunnerBusyChanged(bool isBusy)
    {
        if (!isBusy)
        {
            ClearBusyTextIfIdleCore();
        }
    }

    private void OnRunnerPropertyChanged(object? sender, PropertyChangedEventArgs e) =>
        PropertyChanged?.Invoke(this, e);

    private static void CancelGeneration(BusyGeneration? generation)
    {
        if (generation is null)
            return;

        generation.Cancel();
        generation.Dispose();
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

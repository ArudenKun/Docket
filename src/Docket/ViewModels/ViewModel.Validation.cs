using System.Collections;
using System.ComponentModel;
using System.Globalization;
using AsyncAwaitBestPractices;
using Microsoft.Extensions.Logging;
using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Async;
using ReactiveUI.Primitives.Async.Signals;
using ReactiveUI.Primitives.Disposables;
using Validly;

namespace Docket.ViewModels;

public abstract partial class ViewModel
{
    private static readonly Dictionary<string, string[]> EmptyValidationErrors = new(
        0,
        StringComparer.Ordinal
    );

    private sealed class ValidationRequest
    {
        private ValidationRequest()
        {
            IsCancel = true;
        }

        public ValidationRequest(
            CancellationToken cancellationToken,
            TaskCompletionSource<bool>? completion = null
        )
        {
            CancellationToken = cancellationToken;
            Completion = completion;
        }

        public static ValidationRequest Cancel { get; } = new();

        public bool IsCancel { get; }

        public CancellationToken CancellationToken { get; }

        public TaskCompletionSource<bool>? Completion { get; }
    }

    private readonly record struct ValidationRunResult(
        ValidationRequest Request,
        bool ShouldApply,
        bool IsValid,
        Dictionary<string, string[]> Errors
    )
    {
        public static ValidationRunResult NotApplied(ValidationRequest request) =>
            new(request, false, false, EmptyValidationErrors);
    }

    private readonly Lock _validationLock = new();
    private readonly SerialReplayLatestSignalAsync<ValidationRequest> _validationRequests = new(
        Optional<ValidationRequest>.Empty
    );
    private Dictionary<string, string[]> _validationErrors = EmptyValidationErrors;
    private ValidationRequest? _currentValidation;
    private int _validationPipelineStarted;

    /// <inheritdoc />
    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    /// <inheritdoc />
    public bool HasErrors => Volatile.Read(ref _validationErrors).Count > 0;

    /// <inheritdoc />
    public IEnumerable GetErrors(string? propertyName)
    {
        var key = propertyName ?? string.Empty;
        var errors = Volatile.Read(ref _validationErrors);

        return errors.TryGetValue(key, out var propertyErrors) ? propertyErrors : [];
    }

    private void AttachValidation(MultipleDisposable disposables)
    {
        if (this is not IValidatable)
            return;

        EnsureValidationPipelineStarted();
        PropertyChanged += OnValidationPropertyChanged;
        disposables.Add(new ActionDisposable(DetachValidation));

        RequestValidation();
    }

    private void DetachValidation()
    {
        PropertyChanged -= OnValidationPropertyChanged;

        ValidationRequest? pending;
        lock (_validationLock)
        {
            pending = _currentValidation;
            _currentValidation = null;
            ApplyValidationErrorsCore(EmptyValidationErrors);
        }

        pending?.Completion?.TrySetResult(false);
        PushValidationRequest(ValidationRequest.Cancel);
    }

    private void OnValidationPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (
            string.IsNullOrEmpty(e.PropertyName)
            || e.PropertyName == nameof(HasErrors)
            || e.PropertyName == nameof(IsBusy)
            || e.PropertyName == nameof(BusyText)
        )
        {
            return;
        }

        RequestValidation();
    }

    private void EnsureValidationPipelineStarted()
    {
        if (Interlocked.Exchange(ref _validationPipelineStarted, 1) != 0)
            return;

        SubscribeValidationPipelineAsync()
            .SafeFireAndForget(ex =>
                Logger.LogError(ex, "Validation subscription failed in {Type}", GetType().FullName)
            );
    }

    private async Task SubscribeValidationPipelineAsync()
    {
        var pipeline = _validationRequests.Map(CreateValidationStream).SwitchTo();

        await pipeline.SubscribeAsync(CompleteValidationAsync);
    }

    private IObservableAsync<ValidationRunResult> CreateValidationStream(
        ValidationRequest request
    ) =>
        request.IsCancel
            ? SignalAsync.Empty<ValidationRunResult>()
            : SignalAsync.FromAsync(ct => ValidateRequestAsync(request, ct));

    private void RequestValidation(
        CancellationToken cancellationToken = default,
        TaskCompletionSource<bool>? completion = null
    )
    {
        var request = new ValidationRequest(cancellationToken, completion);
        ValidationRequest? previous;

        lock (_validationLock)
        {
            previous = _currentValidation;
            _currentValidation = request;
        }

        previous?.Completion?.TrySetResult(false);
        PushValidationRequest(request);
    }

    private void PushValidationRequest(ValidationRequest request)
    {
        try
        {
            var pending = _validationRequests.OnNextAsync(request, CancellationToken.None);
            if (!pending.IsCompletedSuccessfully)
            {
                pending
                    .AsTask()
                    .SafeFireAndForget(ex =>
                        Logger.LogError(
                            ex,
                            "Validation trigger failed in {Type}",
                            GetType().FullName
                        )
                    );
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Validation trigger failed in {Type}", GetType().FullName);
        }
    }

    /// <summary>
    /// Validates the current state and updates <see cref="INotifyDataErrorInfo"/> errors.
    /// </summary>
    /// <returns><see langword="true"/> when the view model is valid or does not opt into validation.</returns>
    protected virtual async ValueTask<bool> ValidateViewModelAsync(
        CancellationToken cancellationToken = default
    )
    {
        if (this is not IValidatable)
            return true;

        EnsureValidationPipelineStarted();

        var completion = new TaskCompletionSource<bool>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        RequestValidation(cancellationToken, completion);
        return await completion.Task;
    }

    /// <summary>
    /// Clears all current validation errors.
    /// </summary>
    protected void ClearValidationErrors() => ApplyValidationErrors(EmptyValidationErrors);

    private async ValueTask<ValidationRunResult> ValidateRequestAsync(
        ValidationRequest request,
        CancellationToken switchToken
    )
    {
        if (this is not IValidatable validatable)
            return new ValidationRunResult(request, true, true, EmptyValidationErrors);

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            switchToken,
            request.CancellationToken
        );

        try
        {
            using var result = await validatable.ValidateAsync(ServiceProvider, linkedCts.Token);

            if (linkedCts.IsCancellationRequested)
                return ValidationRunResult.NotApplied(request);

            var errors = CreateValidationErrors(result);
            return new ValidationRunResult(request, true, errors.Count == 0, errors);
        }
        catch (OperationCanceledException) when (linkedCts.IsCancellationRequested)
        {
            return ValidationRunResult.NotApplied(request);
        }
        catch (Exception ex)
        {
            LogException(ex, shouldCatch: true, shouldDisplay: false);
            return ValidationRunResult.NotApplied(request);
        }
    }

    private ValueTask CompleteValidationAsync(ValidationRunResult run, CancellationToken _)
    {
        var applied = false;

        if (run.ShouldApply)
        {
            lock (_validationLock)
            {
                if (ReferenceEquals(_currentValidation, run.Request))
                {
                    ApplyValidationErrorsCore(run.Errors);
                    applied = true;
                }
            }
        }

        run.Request.Completion?.TrySetResult(applied && run.IsValid);
        return ValueTask.CompletedTask;
    }

    private void ApplyValidationErrors(Dictionary<string, string[]> errors)
    {
        lock (_validationLock)
        {
            ApplyValidationErrorsCore(errors);
        }
    }

    private void ApplyValidationErrorsCore(Dictionary<string, string[]> errors)
    {
        var previous = Volatile.Read(ref _validationErrors);
        if (ErrorSetsEqual(previous, errors))
            return;

        var hadErrors = previous.Count > 0;
        var hasErrors = errors.Count > 0;

        Volatile.Write(ref _validationErrors, errors);

        var changedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in previous.Keys)
            changedKeys.Add(key);

        foreach (var key in errors.Keys)
            changedKeys.Add(key);

        foreach (var key in changedKeys)
        {
            previous.TryGetValue(key, out var oldValues);
            errors.TryGetValue(key, out var newValues);

            if (!StringArraysEqual(oldValues, newValues))
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(key));
        }

        if (hadErrors != hasErrors)
            this.RaisePropertyChanged(nameof(HasErrors));
    }

    private static Dictionary<string, string[]> CreateValidationErrors(ValidationResult result)
    {
        var collected = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var propertyResult in result.Properties)
        {
            if (propertyResult.IsSuccess)
                continue;

            var key = NormalizePropertyKey(propertyResult.PropertyPath);
            foreach (var message in propertyResult.Messages)
                AddValidationError(collected, key, FormatValidationMessage(message));
        }

        foreach (var message in result.Global)
            AddValidationError(collected, string.Empty, FormatValidationMessage(message));

        if (collected.Count == 0)
            return EmptyValidationErrors;

        var errors = new Dictionary<string, string[]>(collected.Count, StringComparer.Ordinal);
        foreach (var pair in collected)
            errors.Add(pair.Key, pair.Value.ToArray());

        return errors;
    }

    private static void AddValidationError(
        Dictionary<string, List<string>> errors,
        string key,
        string message
    )
    {
        if (!errors.TryGetValue(key, out var messages))
        {
            messages = [];
            errors.Add(key, messages);
        }

        messages.Add(message);
    }

    private static string NormalizePropertyKey(string? propertyPath)
    {
        if (string.IsNullOrEmpty(propertyPath))
            return string.Empty;

        var separator = propertyPath.IndexOf('/');
        return separator > 0 ? propertyPath[..separator] : propertyPath;
    }

    private static string FormatValidationMessage(ValidationMessage message)
    {
        if (message.Args is not { Length: > 0 })
            return message.Message;

        try
        {
            return string.Format(CultureInfo.CurrentCulture, message.Message, message.Args);
        }
        catch (FormatException)
        {
            return message.Message;
        }
    }

    private static bool ErrorSetsEqual(
        Dictionary<string, string[]> left,
        Dictionary<string, string[]> right
    )
    {
        if (ReferenceEquals(left, right))
            return true;

        if (left.Count != right.Count)
            return false;

        foreach (var pair in left)
        {
            if (
                !right.TryGetValue(pair.Key, out var rightValues)
                || !StringArraysEqual(pair.Value, rightValues)
            )
            {
                return false;
            }
        }

        return true;
    }

    private static bool StringArraysEqual(string[]? left, string[]? right)
    {
        if (ReferenceEquals(left, right))
            return true;

        if (left is null || right is null)
            return false;

        return left.AsSpan().SequenceEqual(right);
    }
}

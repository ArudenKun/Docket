using Avalonia.Input;
using Avalonia.Interactivity;
using ReactiveUI.Primitives.Disposables;
using Volo.Abp.DependencyInjection;

namespace Docket.Authentication;

public sealed class UserActivityMonitor : ISingletonDependency
{
    private readonly TimeProvider _timeProvider;
    private long _lastActivityUtcTicks;

    public UserActivityMonitor(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        _lastActivityUtcTicks = timeProvider.GetUtcNow().UtcTicks;
    }

    public DateTimeOffset LastActivityAt =>
        new(Interlocked.Read(ref _lastActivityUtcTicks), TimeSpan.Zero);

    public void Touch() =>
        Interlocked.Exchange(ref _lastActivityUtcTicks, _timeProvider.GetUtcNow().UtcTicks);

    public TimeSpan GetIdleDuration() => _timeProvider.GetUtcNow() - LastActivityAt;

    public IDisposable Attach(InputElement element)
    {
        ArgumentNullException.ThrowIfNull(element);

        EventHandler<PointerEventArgs> pointerHandler = (_, _) => Touch();
        EventHandler<PointerWheelEventArgs> wheelHandler = (_, _) => Touch();
        EventHandler<KeyEventArgs> keyHandler = (_, _) => Touch();
        EventHandler<TextInputEventArgs> textInputHandler = (_, _) => Touch();

        const RoutingStrategies routingStrategies =
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble;

        element.AddHandler(
            InputElement.PointerMovedEvent,
            pointerHandler,
            routingStrategies,
            handledEventsToo: true
        );
        element.AddHandler(
            InputElement.PointerPressedEvent,
            pointerHandler,
            routingStrategies,
            handledEventsToo: true
        );
        element.AddHandler(
            InputElement.PointerWheelChangedEvent,
            wheelHandler,
            routingStrategies,
            handledEventsToo: true
        );
        element.AddHandler(
            InputElement.KeyDownEvent,
            keyHandler,
            routingStrategies,
            handledEventsToo: true
        );
        element.AddHandler(
            InputElement.TextInputEvent,
            textInputHandler,
            routingStrategies,
            handledEventsToo: true
        );

        return Scope.Create(() =>
        {
            element.RemoveHandler(InputElement.PointerMovedEvent, pointerHandler);
            element.RemoveHandler(InputElement.PointerPressedEvent, pointerHandler);
            element.RemoveHandler(InputElement.PointerWheelChangedEvent, wheelHandler);
            element.RemoveHandler(InputElement.KeyDownEvent, keyHandler);
            element.RemoveHandler(InputElement.TextInputEvent, textInputHandler);
        });
    }
}

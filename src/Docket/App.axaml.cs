using Avalonia;
using Avalonia.Markup.Xaml;

namespace Docket;

public class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
}

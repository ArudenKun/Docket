using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml;
using Avalonia.Media;

namespace Docket;

public class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        if (OperatingSystem.IsWindows())
        {
            // Native popups have separate render roots and do not inherit the window's text options.
            Popup.IsOpenProperty.Changed.AddClassHandler<Popup>(
                (popup, change) =>
                {
                    if (
                        change.GetNewValue<bool>()
                        && TopLevel.GetTopLevel(popup.Child) is PopupRoot root
                    )
                        TextOptions.SetTextRenderingMode(root, TextRenderingMode.Antialias);
                }
            );
        }
    }
}

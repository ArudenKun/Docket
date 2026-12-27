using Alder.Avalonia.Controls;
using AsyncNavigation.Abstractions;
using Docket.Navigation.Regions;
using Docket.ViewModels;
using Splat;

namespace Docket.Framework;

public static class DialogExtensions
{
    extension(Dialog)
    {
        public static async Task<DialogResult> ShowViewAsync<TView>(
            DialogOptions? options = null,
            Action<ViewModel>? onDismiss = null
        )
            where TView : IViewFor
        {
            var viewId = typeof(TView).GetViewId();
            var view = AppLocator.Current.GetService<IView>(viewId.Value);
            var result = await Dialog.ShowModalAsync(view, options);
            onDismiss?.Invoke((ViewModel)view!.DataContext!);
            return result;
        }
    }
}

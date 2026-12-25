using Docket.ViewModels.Pages;
using Docket.Views;

namespace Docket.Navigation;

public static class PageViewRegistry
{
    private static readonly Dictionary<Type, ViewId> ViewIdsByViewModelType = new();

    public static void Register(Type viewModelType, ViewId viewId)
    {
        if (!typeof(PageViewModel).IsAssignableFrom(viewModelType))
            return;

        ViewIdsByViewModelType[viewModelType] = viewId;
    }

    public static bool TryGetViewId(PageViewModel page, out ViewId viewId) =>
        ViewIdsByViewModelType.TryGetValue(page.GetType(), out viewId);
}

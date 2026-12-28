using Docket.ViewModels.Modals;
using Docket.Views;

namespace Docket.Framework;

public static class ModalViewRegistry
{
    private static readonly Dictionary<Type, ViewId> ViewIdsByViewModelType = new();

    public static void Register(Type viewModelType, ViewId viewId)
    {
        if (!typeof(ModalViewModel).IsAssignableFrom(viewModelType))
            return;

        ViewIdsByViewModelType[viewModelType] = viewId;
    }

    public static bool TryGetViewId(Type viewModelType, out ViewId viewId) =>
        ViewIdsByViewModelType.TryGetValue(viewModelType, out viewId);
}

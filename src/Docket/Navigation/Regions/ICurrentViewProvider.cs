using Docket.Views;

namespace Docket.Navigation.Regions;

public interface ICurrentViewProvider
{
    ViewId? CurrentViewId { get; }
}

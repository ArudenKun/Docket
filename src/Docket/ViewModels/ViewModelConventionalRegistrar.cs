using System.Reflection;
using ReactiveUI;
using Volo.Abp.DependencyInjection;

namespace Docket.ViewModels;

public sealed class ViewModelConventionalRegistrar : DefaultConventionalRegistrar
{
    protected override bool IsConventionalRegistrationDisabled(Type type) =>
        !type.IsAssignableTo<ViewModel>() || base.IsConventionalRegistrationDisabled(type);

    protected override List<Type> GetExposedServiceTypes(Type type)
    {
        var exposedServiceTypes = base.GetExposedServiceTypes(type);
        var typeInfo = type.GetTypeInfo();
        var interfaces = typeInfo.ImplementedInterfaces.Where(x =>
            x.IsAssignableTo<IReactiveObject>()
        );
        var viewModelBaseClasses = typeInfo
            .GetBaseClasses(typeof(ReactiveObject))
            .Where(x => x.IsAssignableTo<ViewModel>());

        return [.. exposedServiceTypes.Concat(viewModelBaseClasses).Concat(interfaces).Distinct()];
    }
}

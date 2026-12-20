using Volo.Abp.DependencyInjection;

namespace Docket.Views;

public class ViewConventionalRegistrar : DefaultConventionalRegistrar
{
    protected override bool IsConventionalRegistrationDisabled(Type type)
    {
        return !type.GetInterfaces()
                .Any(x => x.IsGenericType && typeof(IViewFor<>) == x.GetGenericTypeDefinition())
            || base.IsConventionalRegistrationDisabled(type);
    }

    protected override List<Type> GetExposedServiceTypes(Type type)
    {
        var exposedServiceTypes = base.GetExposedServiceTypes(type);
        var viewForInterfaces = type.GetInterfaces()
            .Where(x => x.IsGenericType && typeof(IViewFor<>) == x.GetGenericTypeDefinition());
        return [.. exposedServiceTypes.Union(viewForInterfaces).Distinct()];
    }
}

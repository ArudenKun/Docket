using Volo.Abp.DependencyInjection;

namespace Docket.Tasks;

public sealed class RootTaskRunner : BusyTaskRunner, ISingletonDependency;

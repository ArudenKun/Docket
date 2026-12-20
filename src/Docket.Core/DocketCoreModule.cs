using Volo.Abp.Modularity;
using Volo.Abp.VirtualFileSystem;

namespace Docket.Core;

[DependsOn(typeof(AbpVirtualFileSystemModule))]
public class DocketCoreModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        Configure<AbpVirtualFileSystemOptions>(options =>
        {
            options.FileSets.AddEmbedded<DocketCoreModule>();
        });
    }
}

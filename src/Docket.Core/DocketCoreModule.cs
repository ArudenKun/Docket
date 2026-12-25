using Microsoft.Extensions.DependencyInjection;
using PocketBase.SDK.DependencyInjection;
using Volo.Abp.Modularity;
using Volo.Abp.VirtualFileSystem;

namespace Docket.Core;

[DependsOn(typeof(AbpVirtualFileSystemModule))]
public class DocketCoreModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        var configuration = context.Services.GetConfiguration();

        Configure<AbpVirtualFileSystemOptions>(options =>
        {
            options.FileSets.AddEmbedded<DocketCoreModule>();
        });

        context.Services.AddPocketBase(
            options =>
            {
                var baseUrl = configuration["Api"];
                if (baseUrl.IsNullOrWhiteSpace())
                    throw new ArgumentException("Api url is required");
                options.BaseUrl = baseUrl;
            },
            ServiceLifetime.Singleton
        );
    }
}

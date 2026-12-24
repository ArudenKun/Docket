using PocketBase.SDK.Abstractions;

namespace Docket.Core.PocketBase;

public static class PocketBaseClientExtensions
{
    extension(IPocketBaseClient client)
    {
        public IRecordService SuperUsers =>
            client.Collection(PocketBaseCollections.System.SuperUsers);

        public IRecordService Users => client.Collection(PocketBaseCollections.Users);
    }
}

using Vogen;

namespace Docket.Navigation.Regions;

[ValueObject<string>]
public readonly partial struct RegionId
{
    private const string Group = "regions://Nexus";

    public static readonly RegionId MainWindow = new(Group + "/MainWindow");
    public static readonly RegionId Main = new(Group + "/Main");
}

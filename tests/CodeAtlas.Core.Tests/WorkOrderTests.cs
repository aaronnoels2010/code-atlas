using CodeAtlas.Core;

namespace CodeAtlas.Core.Tests;

public class WorkOrderTests
{
    private static WorkOrder Order(IReadOnlyDictionary<string, string>? disk = null) =>
        disk is null ? new WorkOrder("/r", [], []) : new WorkOrder("/r", [], [], disk);

    [Fact]
    public void ResolvePath_without_map_joins_root_and_path()
    {
        Assert.Equal(Path.Combine("/r", "Lib", "a.cs"), Order().ResolvePath("Lib/a.cs"));
    }

    [Fact]
    public void ResolvePath_uses_disk_name_when_mapped()
    {
        var o = Order(new Dictionary<string, string> { ["Lib/virtual.cs"] = "Lib/real_name.cs" });
        Assert.Equal(Path.Combine("/r", "Lib", "real_name.cs"), o.ResolvePath("Lib/virtual.cs"));
        Assert.Equal(Path.Combine("/r", "Lib", "other.cs"), o.ResolvePath("Lib/other.cs"));
    }

    [Fact]
    public void ResolvePath_uses_the_extra_root_directory_and_disk_names_relative_to_it()
    {
        var disk = new Dictionary<string, string> { ["share/Lib/virtual.cs"] = "Lib/real_name.cs" };
        var o = new WorkOrder("/r", [], [], disk, Roots: new Dictionary<string, string> { ["share"] = "/srv/share" });
        Assert.Equal(Path.Combine("/srv/share", "Lib", "real_name.cs"), o.ResolvePath("share/Lib/virtual.cs"));
        Assert.Equal(Path.Combine("/srv/share", "x.cbl"), o.ResolvePath("share/x.cbl"));
        Assert.Equal(Path.Combine("/r", "shared", "x.cbl"), o.ResolvePath("shared/x.cbl"));
        Assert.True(o.IsInExtraRoot("share/x.cbl"));
        Assert.False(o.IsInExtraRoot("shared/x.cbl"));
    }
}

using CodeAtlas.Core;

namespace CodeAtlas.Core.Tests;

public class AnalyzerSettingsTests
{
    private sealed class Fake : IConfigurableAnalyzer
    {
        public string Id => "fake";
        public string Version => "1";
        public string SettingsKey => "fake";
        public bool CanAnalyze(WorkOrder order) => true;
        public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default) => new([], [], []);
        public SettingsCheck CheckSettings(string settingsJson) => SettingsCheck.Ok(settingsJson);
    }

    [Fact]
    public void WorkOrder_settings_default_to_null_and_old_constructor_calls_compile()
    {
        var order = new WorkOrder("/r", [], [], new Dictionary<string, string>());
        Assert.Null(order.Settings);
        Assert.Null(new WorkOrder("/r", [], []).Settings);
    }

    [Fact]
    public void WorkOrder_carries_settings_by_key()
    {
        var order = new WorkOrder("/r", [], [], null, new Dictionary<string, string> { ["fake"] = "{}" });
        Assert.Equal("{}", order.Settings!["fake"]);
    }

    [Fact]
    public void Ok_carries_the_canonical_json_and_no_problems()
    {
        var check = SettingsCheck.Ok("""{"a":1}""");
        Assert.True(check.IsOk);
        Assert.Equal("""{"a":1}""", check.CanonicalJson);
        Assert.Empty(check.ProblemMessages);
    }

    [Fact]
    public void Problems_carry_the_messages_and_no_canonical_json()
    {
        var check = SettingsCheck.Problems(["one", "two"]);
        Assert.False(check.IsOk);
        Assert.Null(check.CanonicalJson);
        Assert.Equal(["one", "two"], check.ProblemMessages);
    }

    [Fact]
    public void A_configurable_analyzer_is_an_analyzer()
    {
        IAnalyzer a = new Fake();
        Assert.IsAssignableFrom<IConfigurableAnalyzer>(a);
        Assert.Equal("fake", ((IConfigurableAnalyzer)a).SettingsKey);
    }
}

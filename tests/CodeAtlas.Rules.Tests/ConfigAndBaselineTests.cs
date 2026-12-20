using System.Text;

namespace CodeAtlas.Rules.Tests;

public class RulesConfigTests
{
    [Fact]
    public void Empty_config_canonical_json_and_hash_are_deterministic()
    {
        var empty = RulesConfig.Parse("{}");
        Assert.Equal("""{"layerOrder":[],"forbiddenDependencies":[],"disabledRules":[],"thresholds":{"highFanIn":10}}""", empty.Canonical());
        Assert.Matches("^[0-9a-f]{64}$", empty.Hash());
        Assert.Equal(empty.Hash(), RulesConfig.Empty.Hash());
        Assert.Empty(empty.LayerOrder);
        Assert.Empty(empty.ForbiddenDependencies);
        Assert.Empty(empty.DisabledRules);
    }

    [Fact]
    public void Forbidden_and_disabled_order_does_not_change_canonical_json_or_hash_but_layer_order_does()
    {
        var a = RulesConfig.Parse("""
            {"schema":"rules/1","layerOrder":["presentation","application","domain"],
             "forbiddenDependencies":[
               {"from":"b","to":"a","reason":"second"},
               {"from":"a","to":"b"}
             ],
             "disabledRules":["arch.isolated-component","arch.cycle"]}
            """);
        var b = RulesConfig.Parse("""
            {"disabledRules":["arch.cycle","arch.isolated-component"],
             "forbiddenDependencies":[
               {"to":"b","from":"a","reason":""},
               {"reason":"second","to":"a","from":"b"}
             ],
             "layerOrder":["presentation","application","domain"]}
            """);
        Assert.Equal(a.Canonical(), b.Canonical());
        Assert.Equal(a.Hash(), b.Hash());
        Assert.Equal(["a", "b"], a.ForbiddenDependencies.Select(d => d.From).ToArray());
        Assert.Equal(["arch.cycle", "arch.isolated-component"], a.DisabledRules);

        var reordered = RulesConfig.Parse("""
            {"layerOrder":["application","presentation","domain"]}
            """);
        Assert.NotEqual(a.Hash(), reordered.Hash());
    }

    [Theory]
    [InlineData("""{"schema":"rules/2"}""", RulesTexts.ConfigInvalidShapeCode)]
    [InlineData("""{"unknown":1}""", RulesTexts.ConfigUnknownKeyCode)]
    [InlineData("""[]""", RulesTexts.ConfigInvalidShapeCode)]
    [InlineData("""{"layerOrder":"presentation"}""", RulesTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"layerOrder":[1]}""", RulesTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"layerOrder":["a","a"]}""", RulesTexts.ConfigDuplicateLayerCode)]
    [InlineData("""{"layerOrder":[""]}""", RulesTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"forbiddenDependencies":[{"from":"a"}]}""", RulesTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"forbiddenDependencies":[{"from":"a","to":"b","unknown":1}]}""", RulesTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"forbiddenDependencies":[{"from":"layer:","to":"b"}]}""", RulesTexts.ConfigInvalidSelectorCode)]
    [InlineData("""{"forbiddenDependencies":[{"from":"a","to":"b","reason":1}]}""", RulesTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"forbiddenDependencies":[{"from":"a","to":"b"},{"from":"a","to":"b","reason":"again"}]}""", RulesTexts.ConfigDuplicateDependencyCode)]
    [InlineData("""{"disabledRules":["arch.unknown"]}""", RulesTexts.ConfigUnknownRuleCode)]
    [InlineData("""{"disabledRules":["arch.cycle","arch.cycle"]}""", RulesTexts.ConfigDuplicateRuleCode)]
    [InlineData("""{"disabledRules":[1]}""", RulesTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"layerOrder":[]} trailing""", RulesTexts.ConfigInvalidJsonCode)]
    public void Invalid_rules_configs_are_rejected_with_stable_codes(string json, string code)
    {
        var exception = Assert.Throws<RulesConfigException>(() => RulesConfig.Parse(json));
        Assert.Equal(code, exception.Code);
    }

    [Fact]
    public void Load_reads_a_utf8_bom_and_missing_file_is_unreadable()
    {
        var path = Path.Combine(Path.GetTempPath(), "ca-rules-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllBytes(path, [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("""{"disabledRules":["arch.cycle"]}""")]);
            Assert.True(RulesConfig.Load(path).IsRuleDisabled(RulesTexts.RuleCycleId));
        }
        finally
        {
            File.Delete(path);
        }

        var missing = Assert.Throws<RulesConfigException>(() => RulesConfig.Load(path));
        Assert.Equal(RulesTexts.ConfigUnreadableCode, missing.Code);
    }
}

public class BaselineTests
{
    [Fact]
    public void Baseline_entries_are_sorted_and_duplicates_are_rejected()
    {
        var fpA = new string('a', 64);
        var fpB = new string('b', 64);
        var baseline = Baseline.Parse($$"""
            {"schema":"baseline/1","suppressed":[
              {"ruleId":"arch.isolated-component","fingerprint":"{{fpB}}"},
              {"ruleId":"arch.cycle","fingerprint":"{{fpA}}"}
            ]}
            """);
        Assert.Equal(
            [("arch.cycle", fpA), ("arch.isolated-component", fpB)],
            baseline.Suppressed.Select(e => (e.RuleId, e.Fingerprint)).ToArray());

        var duplicate = Assert.Throws<BaselineException>(() => Baseline.Parse($$"""
            {"suppressed":[
              {"ruleId":"arch.cycle","fingerprint":"{{fpA}}"},
              {"ruleId":"arch.cycle","fingerprint":"{{fpA}}"}
            ]}
            """));
        Assert.Equal(RulesTexts.BaselineDuplicateEntryCode, duplicate.Code);
    }

    [Theory]
    [InlineData("""{"suppressed":[]} """, true)]
    [InlineData("""{"schema":"baseline/2","suppressed":[]}""", false)]
    [InlineData("""{"suppressed":{}}""", false)]
    [InlineData("""{}""", false)]
    [InlineData("""{"suppressed":[],"unknown":1}""", false)]
    [InlineData("""{"suppressed":[1]}""", false)]
    [InlineData("""{"suppressed":[{"ruleId":"arch.cycle","fingerprint":"not-a-fingerprint"}]}""", false)]
    [InlineData("""{"suppressed":[{"ruleId":"arch.cycle","fingerprint":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"}]}""", false)]
    [InlineData("""{"suppressed":[{"ruleId":"","fingerprint":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}]}""", false)]
    [InlineData("""{"suppressed":[{"ruleId":"arch.cycle","fingerprint":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","x":1}]}""", false)]
    [InlineData("""{"suppressed":[]} trailing""", false)]
    public void Baseline_validation_accepts_only_valid_shapes(string json, bool valid)
    {
        if (valid)
        {
            Assert.Empty(Baseline.Parse(json).Suppressed);
            return;
        }
        var exception = Assert.Throws<BaselineException>(() => Baseline.Parse(json));
        Assert.StartsWith("rules.baseline-", exception.Code);
    }

    [Fact]
    public void Load_accepts_bom_and_missing_file_is_unreadable()
    {
        var path = Path.Combine(Path.GetTempPath(), "ca-baseline-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllBytes(path, [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes("""{"suppressed":[]}""")]);
            Assert.Empty(Baseline.Load(path).Suppressed);
        }
        finally
        {
            File.Delete(path);
        }
        var missing = Assert.Throws<BaselineException>(() => Baseline.Load(path));
        Assert.Equal(RulesTexts.BaselineUnreadableCode, missing.Code);
    }
}

using FluentAssertions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Evaluation;
using ReLib.Meta.Abstractions.Libraries;

namespace ReLib.Meta.Abstractions.Tests;

/// <summary>Rule evaluation follows Mojang's semantics: start disallowed, walk every rule,
/// last match wins. These cases are taken from the shapes that actually appear in
/// piston-meta version JSON.</summary>
public class RulesEvaluatorTests
{
    private static EvaluationContext Ctx(
        string os, string? arch = "x64", string? osVersion = null, params string[] features) =>
        new()
        {
            OsName = os,
            OsArch = arch,
            OsVersion = osVersion,
            Features = new HashSet<string>(features),
        };

    private static LaunchRule Allow(string? os = null, string? arch = null, string? version = null) =>
        new() { Action = "allow", OsName = os, OsArch = arch, OsVersion = version };

    private static LaunchRule Disallow(string? os = null, string? arch = null, string? version = null) =>
        new() { Action = "disallow", OsName = os, OsArch = arch, OsVersion = version };

    [Fact]
    public void NoRules_Allowed()
    {
        RulesEvaluator.IsAllowed([], Ctx("linux")).Should().BeTrue();
    }

    // ── The shape that first-match-wins gets wrong ──────────────────────────

    [Theory]
    [InlineData("linux", true)]
    [InlineData("windows", true)]
    [InlineData("osx", false)]
    [InlineData("osx-arm64", false)]
    public void BareAllowThenOsDisallow_LastMatchWins(string os, bool expected)
    {
        // [{"action":"allow"},{"action":"disallow","os":{"name":"osx"}}]
        // Mojang's way of saying "everywhere except macOS". A first-match-wins evaluator
        // stops at the bare allow and wrongly includes the library on macOS.
        LaunchRule[] rules = [Allow(), Disallow(os: "osx")];

        RulesEvaluator.IsAllowed(rules, Ctx(os)).Should().Be(expected);
    }

    [Theory]
    [InlineData("osx", true)]
    [InlineData("linux", false)]
    [InlineData("windows", false)]
    public void SingleOsAllow_OnlyThatOs(string os, bool expected)
    {
        RulesEvaluator.IsAllowed([Allow(os: "osx")], Ctx(os)).Should().Be(expected);
    }

    [Fact]
    public void NonEmptyRuleset_NothingMatches_Disallowed()
    {
        // A ruleset that matches nothing excludes the element — the "start from false" half
        // of the Mojang algorithm.
        RulesEvaluator.IsAllowed([Allow(os: "windows")], Ctx("linux")).Should().BeFalse();
    }

    [Fact]
    public void LaterAllowOverridesEarlierDisallow()
    {
        // Order matters in both directions, not just allow-then-disallow.
        LaunchRule[] rules = [Disallow(), Allow(os: "linux")];

        RulesEvaluator.IsAllowed(rules, Ctx("linux")).Should().BeTrue();
        RulesEvaluator.IsAllowed(rules, Ctx("windows")).Should().BeFalse();
    }

    [Fact]
    public void OsxRuleCoversAppleSilicon()
    {
        // "osx" means all macOS; "osx-arm64" means Apple Silicon only.
        RulesEvaluator.IsAllowed([Allow(os: "osx")], Ctx("osx-arm64")).Should().BeTrue();
        RulesEvaluator.IsAllowed([Allow(os: "osx-arm64")], Ctx("osx")).Should().BeFalse();
    }

    // ── Architecture ───────────────────────────────────────────────────────

    [Fact]
    public void ArchConstraint_MustMatch()
    {
        LaunchRule[] rules = [Allow(os: "windows", arch: "x86")];

        RulesEvaluator.IsAllowed(rules, Ctx("windows", arch: "x86")).Should().BeTrue();
        RulesEvaluator.IsAllowed(rules, Ctx("windows", arch: "x64")).Should().BeFalse();
        RulesEvaluator.IsAllowed(rules, Ctx("windows", arch: null)).Should().BeFalse();
    }

    // ── os.version regex ───────────────────────────────────────────────────

    [Fact]
    public void OsVersionRegex_GatesOnVersionString()
    {
        // Mojang gates some Windows natives with {"os":{"name":"windows","version":"^10\\."}}.
        LaunchRule[] rules = [Allow(os: "windows", version: @"^10\.")];

        RulesEvaluator.IsAllowed(rules, Ctx("windows", osVersion: "10.0.19045.0")).Should().BeTrue();
        RulesEvaluator.IsAllowed(rules, Ctx("windows", osVersion: "6.1.7601.0")).Should().BeFalse();
    }

    [Fact]
    public void OsVersionRegex_UnknownContextVersion_DoesNotMatch()
    {
        RulesEvaluator.IsAllowed([Allow(version: @"^10\.")], Ctx("windows")).Should().BeFalse();
    }

    [Fact]
    public void OsVersionRegex_MalformedPattern_DoesNotThrow()
    {
        // Bad remote metadata must narrow the rule, not break the launch.
        LaunchRule[] rules = [Allow(os: "windows", version: "^10\\.(")];

        RulesEvaluator.IsAllowed(rules, Ctx("windows", osVersion: "10.0.19045.0")).Should().BeFalse();
    }

    // ── features map ───────────────────────────────────────────────────────

    [Fact]
    public void FeatureRequiredTrue_NeedsFeatureEnabled()
    {
        LaunchRule rule = new()
        {
            Action = "allow",
            Features = new Dictionary<string, bool> { ["is_demo_user"] = true },
        };

        RulesEvaluator.IsAllowed([rule], Ctx("linux", features: "is_demo_user")).Should().BeTrue();
        RulesEvaluator.IsAllowed([rule], Ctx("linux")).Should().BeFalse();
    }

    [Fact]
    public void FeatureRequiredFalse_NeedsFeatureDisabled()
    {
        // {"features":{"has_custom_resolution":false}} — a polarity the old single-string
        // feature model could not express at all.
        LaunchRule rule = new()
        {
            Action = "allow",
            Features = new Dictionary<string, bool> { ["has_custom_resolution"] = false },
        };

        RulesEvaluator.IsAllowed([rule], Ctx("linux")).Should().BeTrue();
        RulesEvaluator.IsAllowed([rule], Ctx("linux", features: "has_custom_resolution"))
            .Should().BeFalse();
    }

    [Fact]
    public void MultipleFeatures_AllMustHold()
    {
        LaunchRule rule = new()
        {
            Action = "allow",
            Features = new Dictionary<string, bool>
            {
                ["is_quick_play_singleplayer"] = true,
                ["is_demo_user"] = false,
            },
        };

        RulesEvaluator.IsAllowed([rule], Ctx("linux", features: "is_quick_play_singleplayer"))
            .Should().BeTrue();
        RulesEvaluator
            .IsAllowed([rule], Ctx("linux", "x64", null, "is_quick_play_singleplayer", "is_demo_user"))
            .Should().BeFalse();
    }

    // ── consumers ──────────────────────────────────────────────────────────

    [Fact]
    public void FilterLibraries_DropsDisallowedEntries()
    {
        LibraryEntry[] libs =
        [
            new() { Name = "org.lwjgl:lwjgl:3.2.2" },
            new()
            {
                Name = "ca.weblite:java-objc-bridge:1.0.0",
                Rules = [Allow(os: "osx")],
            },
            new()
            {
                Name = "net.java.dev.jna:jna:5.10.0",
                Rules = [Allow(), Disallow(os: "linux")],
            },
        ];

        var kept = RulesEvaluator.FilterLibraries(libs, Ctx("linux")).Select(l => l.Name).ToList();

        kept.Should().Equal("org.lwjgl:lwjgl:3.2.2");
    }

    [Fact]
    public void EvaluateArguments_FlattensOnlyAllowedArguments()
    {
        RuledArgument[] args =
        [
            RuledArgument.FromValues("-Dfoo=bar"),
            new()
            {
                Values = ["-XstartOnFirstThread"],
                Rules = [Allow(os: "osx")],
            },
            new()
            {
                Values = ["--demo"],
                Rules =
                [
                    new LaunchRule
                    {
                        Action = "allow",
                        Features = new Dictionary<string, bool> { ["is_demo_user"] = true },
                    },
                ],
            },
        ];

        RulesEvaluator.EvaluateArguments(args, Ctx("osx")).Should().Equal("-Dfoo=bar", "-XstartOnFirstThread");
        RulesEvaluator.EvaluateArguments(args, Ctx("linux", features: "is_demo_user"))
            .Should().Equal("-Dfoo=bar", "--demo");
    }
}

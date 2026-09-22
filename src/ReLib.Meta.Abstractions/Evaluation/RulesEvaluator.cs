namespace ReLib.Meta.Abstractions.Evaluation;

using System.Text.RegularExpressions;
using Components;
using Libraries;

/// <summary>Evaluates <see cref="LaunchRule"/> against an <see cref="EvaluationContext"/>
/// to determine which libraries and arguments should be included at launch time.
/// Pure string-comparison logic with no OS detection or file I/O.</summary>
public static class RulesEvaluator
{
    /// <summary>Upper bound on a single OS-version regex match. Rule patterns arrive from
    /// remote metadata, so a pathological pattern must not be able to stall a launch.</summary>
    private static readonly TimeSpan OsVersionMatchTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>Evaluate whether a set of rules allows the current platform.
    /// <para>Mojang semantics: evaluation starts <em>disallowed</em>, every rule in the list is
    /// examined in order, and the <b>last</b> matching rule decides. An empty (or absent)
    /// rules list is implicitly allowed.</para>
    /// <para>This ordering is load-bearing. The common Mojang shape
    /// <c>[{allow}, {disallow, os: osx}]</c> means "allow everywhere except macOS": the bare
    /// allow matches every platform, and on macOS the later disallow overrides it. Stopping at
    /// the first match would return <c>allow</c> on macOS too and pull in libraries — LWJGL
    /// natives among them — that Mojang excluded for that platform.</para></summary>
    public static bool IsAllowed(IReadOnlyList<LaunchRule> rules, EvaluationContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);

        if (rules == null || rules.Count == 0)
            return true;

        // Start denied: a non-empty ruleset that matches nothing excludes the element.
        var allowed = false;

        foreach (var rule in rules)
        {
            if (RuleMatches(rule, ctx))
                allowed = string.Equals(rule.Action, "allow", StringComparison.OrdinalIgnoreCase);
        }

        return allowed;
    }

    /// <summary>Filter libraries by evaluating their rules. Libraries with no rules are
    /// always included. Libraries whose rules disallow the current platform are excluded.</summary>
    public static IEnumerable<LibraryEntry> FilterLibraries(
        IEnumerable<LibraryEntry> libraries, EvaluationContext ctx)
    {
        // Validated eagerly: an iterator method defers its body to the first MoveNext, so a
        // null argument would otherwise surface far from the call that made the mistake.
        ArgumentNullException.ThrowIfNull(libraries);
        ArgumentNullException.ThrowIfNull(ctx);
        return FilterLibrariesIterator(libraries, ctx);
    }

    private static IEnumerable<LibraryEntry> FilterLibrariesIterator(
        IEnumerable<LibraryEntry> libraries, EvaluationContext ctx)
    {
        foreach (var lib in libraries)
        {
            if (IsAllowed(lib.Rules, ctx))
                yield return lib;
        }
    }

    /// <summary>Evaluate ruled arguments against the context, returning flat string lists
    /// for each argument whose rules pass (or that has no rules). Arguments with rules
    /// that do not match are excluded entirely.</summary>
    public static IEnumerable<string> EvaluateArguments(
        IEnumerable<RuledArgument> args, EvaluationContext ctx)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(ctx);
        return EvaluateArgumentsIterator(args, ctx);
    }

    private static IEnumerable<string> EvaluateArgumentsIterator(
        IEnumerable<RuledArgument> args, EvaluationContext ctx)
    {
        foreach (var arg in args)
        {
            if (IsAllowed(arg.Rules, ctx))
            {
                foreach (var value in arg.Values)
                    yield return value;
            }
        }
    }

    /// <summary>Check whether a single rule's conditions hold for the given context.
    /// A rule carrying no conditions matches unconditionally — that is the bare
    /// <c>{"action": "allow"}</c> entry Mojang opens most rulesets with.
    /// Matching says only whether the rule <em>applies</em>; the caller reads
    /// <see cref="LaunchRule.Action"/> to learn allow from disallow.</summary>
    private static bool RuleMatches(LaunchRule rule, EvaluationContext ctx)
    {
        // Feature check: every entry in the map must hold. A key mapped to true requires the
        // feature to be enabled; a key mapped to false requires it to be off. Mojang ships
        // both forms (`is_demo_user: true` gates demo args, `has_custom_resolution: false`
        // is used to gate the default-resolution path).
        if (rule.Features is { Count: > 0 })
        {
            foreach (var (feature, required) in rule.Features)
            {
                var enabled = ctx.Features != null && ctx.Features.Contains(feature);
                if (enabled != required)
                    return false;
            }
        }

        // OS check: if the rule specifies an OS, it must match the current OS.
        if (rule.OsName != null)
        {
            if (!Platform.OsNameMatches(rule.OsName, ctx.OsName))
                return false;
        }

        // OS version check: a regex from remote metadata against the machine's version string.
        if (rule.OsVersion != null)
        {
            if (!OsVersionMatches(rule.OsVersion, ctx.OsVersion))
                return false;
        }

        // Arch check: if the rule specifies an architecture, it must match.
        if (rule.OsArch != null)
        {
            if (ctx.OsArch == null ||
                !string.Equals(rule.OsArch, ctx.OsArch, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        // No restrictions → matches everything (a bare allow/disallow that always applies).
        return true;
    }

    /// <summary>Match an OS-version regex from metadata against the context's version string.
    /// An unknown context version, a malformed pattern, or a pattern that exceeds
    /// <see cref="OsVersionMatchTimeout"/> all count as "does not match": bad remote metadata
    /// narrows what a rule covers instead of breaking the launch.</summary>
    private static bool OsVersionMatches(string pattern, string? actualVersion)
    {
        if (string.IsNullOrEmpty(actualVersion))
            return false;

        try
        {
            return Regex.IsMatch(actualVersion, pattern, RegexOptions.None, OsVersionMatchTimeout);
        }
        catch (ArgumentException)
        {
            // Malformed pattern in the metadata.
            return false;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
